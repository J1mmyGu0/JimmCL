Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Media.Imaging
Imports Newtonsoft.Json.Linq

Public NotInheritable Class Wardrobe
    Private Sub New()
    End Sub
    Private Shared ReadOnly Sync As New Object
    Private Shared ReadOnly Capturing As New Concurrent.ConcurrentDictionary(Of String, Byte)
    Public Shared ReadOnly Property Folder As String
        Get
            Return IO.Path.Combine(LauncherData.DataDirectory, "skins")
        End Get
    End Property

    Public Class SkinItem
        Public File As String
        Public Name As String
        Public Slim As Boolean
        Public Preview As BitmapSource
        Public IsHd As Boolean
    End Class

    Private Shared Function Digest(bytes As Byte()) As String
        Using sha = Security.Cryptography.SHA256.Create()
            Return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    Public Shared Function ReadPng(path As String) As Byte()
        If New IO.FileInfo(path).Length > 2097152 Then Throw New IO.InvalidDataException()
        Return IO.File.ReadAllBytes(path)
    End Function

    Public Shared Sub Save(bytes As Byte(), name As String, slim As Boolean)
        DecodeWardrobePng(bytes)
        SyncLock Sync
            IO.Directory.CreateDirectory(Folder)
            Dim path = IO.Path.Combine(Folder, Digest(bytes) & ".png")
            If IO.File.Exists(path) Then Return
            Dim temp = path & "." & Guid.NewGuid().ToString("N") & ".tmp"
            Try
                IO.File.WriteAllBytes(temp, bytes)
                RenameSkin(path, name, slim)
                IO.File.Move(temp, path)
            Finally
                If IO.File.Exists(temp) Then IO.File.Delete(temp)
            End Try
        End SyncLock
    End Sub

    Public Shared Sub RenameSkin(path As String, name As String, slim As Boolean)
        IO.File.WriteAllText(path & ".json", New JObject From {{"name", name.Trim()}, {"slim", slim}}.ToString())
    End Sub

    Public Shared Function Items(overrideSlim As Boolean?, ct As CancellationToken) As List(Of SkinItem)
        Dim result As New List(Of SkinItem)
        If Not IO.Directory.Exists(Folder) Then Return result
        Dim paths = EnumeratePngs(Folder, ct)
        Dim hashes As New HashSet(Of String)
        For Each path In paths
            ct.ThrowIfCancellationRequested()
            Try
                Dim bytes = ReadPng(path)
                Dim texture = DecodeWardrobePng(bytes)
                If Not hashes.Add(Digest(bytes)) Then Continue For
                Dim name = IO.Path.GetFileNameWithoutExtension(path)
                Dim slim = False
                If IO.File.Exists(path & ".json") Then
                    Dim meta = JObject.Parse(IO.File.ReadAllText(path & ".json"))
                    name = CStr(meta("name")) : slim = CBool(meta("slim"))
                ElseIf name = "previous" AndAlso IO.File.Exists(IO.Path.Combine(IO.Path.GetDirectoryName(path), "restore.json")) Then
                    name = "皮肤备份 " & IO.Path.GetFileName(IO.Path.GetDirectoryName(path))
                    Dim restore = JObject.Parse(IO.File.ReadAllText(IO.Path.Combine(IO.Path.GetDirectoryName(path), "restore.json")))
                    slim = String.Equals(CStr(restore("previousSkin")?("variant")), "SLIM", StringComparison.OrdinalIgnoreCase)
                End If
                result.Add(New SkinItem With {.File = path, .Name = name, .Slim = slim, .Preview = RenderTexture(texture, If(overrideSlim, slim)), .IsHd = texture.PixelWidth <> 64})
            Catch ex As Exception
                ' A damaged PNG or metadata file should not hide the rest of the wardrobe.
            End Try
        Next
        Return result
    End Function

    Private Shared Iterator Function EnumeratePngs(directory As String, ct As CancellationToken) As IEnumerable(Of String)
        ct.ThrowIfCancellationRequested()
        For Each file In IO.Directory.EnumerateFiles(directory, "*.png")
            If (IO.File.GetAttributes(file) And IO.FileAttributes.ReparsePoint) = 0 Then Yield file
        Next
        For Each child In IO.Directory.EnumerateDirectories(directory)
            If (IO.File.GetAttributes(child) And IO.FileAttributes.ReparsePoint) <> 0 Then Continue For
            For Each file In EnumeratePngs(child, ct)
                Yield file
            Next
        Next
    End Function

    Private Shared Function DecodeWardrobePng(bytes As Byte()) As BitmapSource
        If bytes.Length < 8 OrElse Not bytes.Take(8).SequenceEqual(New Byte() {137, 80, 78, 71, 13, 10, 26, 10}) Then
            Throw New IO.InvalidDataException("Expected a PNG skin.")
        End If
        Dim image = LittleSkinService.DecodeImage(bytes)
        If image.PixelWidth Mod 64 <> 0 OrElse (image.PixelHeight <> image.PixelWidth AndAlso image.PixelHeight * 2 <> image.PixelWidth) Then
            Throw New IO.InvalidDataException("Unexpected skin layout.")
        End If
        Return image
    End Function

    Public Shared Function Render(bytes As Byte(), slim As Boolean) As BitmapSource
        Return RenderTexture(DecodeWardrobePng(bytes), slim)
    End Function

    Private Shared Function RenderTexture(bitmap As BitmapSource, slim As Boolean) As BitmapSource
        Dim legacy = bitmap.PixelHeight * 2 = bitmap.PixelWidth
        Dim arm = If(slim AndAlso Not legacy, 3, 4)
        Dim canvas As New SkinCanvas(bitmap)
        For view = 0 To 1
            Dim back = view = 1
            canvas.OffsetX = 4 + view * 24
            ' Draw the far arm first, then the legs and torso, then the near arm and head.
            Part(canvas, 4 - arm, 8, 2, arm, 12, 4, If(back AndAlso Not legacy, 32, 40),
                 If(back AndAlso Not legacy, 48, 16), If(back, 48, 40), If(back, 48, 32), back, Not legacy)
            Part(canvas, 4, 20, 2, 4, 12, 4, If(back AndAlso Not legacy, 16, 0),
                 If(back AndAlso Not legacy, 48, 16), 0, If(back, 48, 32), back, Not legacy)
            Part(canvas, 8, 20, 2, 4, 12, 4, If(back OrElse legacy, 0, 16),
                 If(back OrElse legacy, 16, 48), 0, If(back, 32, 48), back, Not legacy)
            Part(canvas, 4, 8, 2, 8, 12, 4, 16, 16, 16, 32, back, Not legacy)
            Part(canvas, 12, 8, 2, arm, 12, 4, If(back OrElse legacy, 40, 32),
                 If(back OrElse legacy, 16, 48), If(back, 40, 48), If(back, 32, 48), back, Not legacy)
            Part(canvas, 4, 0, 0, 8, 8, 8, 0, 0, 32, 0, back, True, 0.48)
        Next
        Return canvas.ToImage()
    End Function

    Private Shared Sub Part(canvas As SkinCanvas, x As Double, y As Double, z As Double,
                            w As Integer, h As Integer, d As Integer, u As Integer, v As Integer,
                            outerU As Integer, outerV As Integer, back As Boolean, outer As Boolean, Optional inflate As Double = 0.26)
        Box(canvas, x, y, z, w, h, d, u, v, back, 0)
        If outer Then Box(canvas, x, y, z, w, h, d, outerU, outerV, back, inflate)
    End Sub

    Private Shared Sub Box(canvas As SkinCanvas, x As Double, y As Double, z As Double,
                           w As Integer, h As Integer, d As Integer, u As Integer, v As Integer, back As Boolean, grow As Double)
        Dim left = x - grow, top = y - grow, front = z - grow
        Dim sx = (w + 2 * grow) / w, sy = (h + 2 * grow) / h, sz = (d + 2 * grow) / d
        canvas.Face(u + d, v, w, d, left, top, front, 0.87 * sx, 0.27 * sx, 0.58 * sz, -0.31 * sz, back, 1.09)
        canvas.Face(If(back, u, u + d + w), v + d, d, h, x + w + grow, top, front, 0.58 * sz, -0.31 * sz, 0, sy, False, 0.78)
        canvas.Face(If(back, u + 2 * d + w, u + d), v + d, w, h, left, top, front, 0.87 * sx, 0.27 * sx, 0, sy)
    End Sub

    ' Rasterize each projected face using the source texel nearest its pixel centre.
    ' Keeping the alpha blend here prevents WPF from smoothing the skin texture during projection.
    Private NotInheritable Class SkinCanvas
        Private Const Width As Integer = 336
        Private Const Height As Integer = 280
        Private Const Zoom As Double = 7
        Private ReadOnly source As Byte()
        Private ReadOnly stride As Integer
        Private ReadOnly texelScale As Integer
        Private ReadOnly pixels(Width * Height * 4 - 1) As Byte
        Public OffsetX As Double

        Public Sub New(texture As BitmapSource)
            Dim converted As New FormatConvertedBitmap(texture, PixelFormats.Bgra32, Nothing, 0)
            stride = converted.PixelWidth * 4
            texelScale = converted.PixelWidth \ 64
            ReDim source(stride * converted.PixelHeight - 1)
            converted.CopyPixels(source, stride, 0)
        End Sub

        Public Sub Face(u As Integer, v As Integer, w As Integer, h As Integer,
                        x As Double, y As Double, z As Double, ax As Double, ay As Double, bx As Double, by As Double,
                        Optional rotate As Boolean = False, Optional light As Double = 1.0)
            Dim tx = 0.87 * x + 0.58 * z + OffsetX, ty = y + 0.27 * x - 0.31 * z + 5
            Dim det = ax * by - ay * bx
            Dim x1 = tx + w * ax, x2 = tx + h * bx, x3 = x1 + h * bx
            Dim y1 = ty + w * ay, y2 = ty + h * by, y3 = y1 + h * by
            Dim left = Math.Max(0, CInt(Math.Floor(Zoom * Math.Min(Math.Min(tx, x1), Math.Min(x2, x3)))))
            Dim right = Math.Min(Width - 1, CInt(Math.Ceiling(Zoom * Math.Max(Math.Max(tx, x1), Math.Max(x2, x3)))))
            Dim top = Math.Max(0, CInt(Math.Floor(Zoom * Math.Min(Math.Min(ty, y1), Math.Min(y2, y3)))))
            Dim bottom = Math.Min(Height - 1, CInt(Math.Ceiling(Zoom * Math.Max(Math.Max(ty, y1), Math.Max(y2, y3)))))
            For py = top To bottom
                Dim dy = (py + 0.5) / Zoom - ty
                For px = left To right
                    Dim dx = (px + 0.5) / Zoom - tx
                    Dim fx = (dx * by - dy * bx) / det, fy = (dy * ax - dx * ay) / det
                    If fx < 0 OrElse fx >= w OrElse fy < 0 OrElse fy >= h Then Continue For
                    Dim sx = CInt(Math.Floor(fx * texelScale)), sy = CInt(Math.Floor(fy * texelScale))
                    If rotate Then
                        sx = w * texelScale - 1 - sx
                        sy = h * texelScale - 1 - sy
                    End If
                    Dim input = (v * texelScale + sy) * stride + (u * texelScale + sx) * 4
                    Dim alpha = CInt(source(input + 3))
                    If alpha = 0 Then Continue For
                    Dim output = (py * Width + px) * 4
                    For channel = 0 To 2
                        Dim color = Math.Min(255, source(input + channel) * light)
                        pixels(output + channel) = CByte(Math.Min(255, (color * alpha + pixels(output + channel) * (255 - alpha)) / 255))
                    Next
                    pixels(output + 3) = CByte(alpha + CInt(pixels(output + 3)) * (255 - alpha) / 255)
                Next
            Next
        End Sub

        Public Function ToImage() As BitmapSource
            Dim image = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, Nothing, pixels, Width * 4)
            image.Freeze()
            Return image
        End Function
    End Class

    Public Shared Sub CaptureProfile(uuid As String, name As String, json As String)
        Dim id As Guid
        If Not Guid.TryParse(uuid, id) OrElse Not Capturing.TryAdd(uuid, 0) Then Return
        Task.Run(Async Function()
                     Try
                         Dim marker = IO.Path.Combine(Folder, "account-" & id.ToString("N") & ".txt")
                         If IO.File.Exists(marker) Then Return
                         Dim active = TryCast(JObject.Parse(json)("skins"), JArray)?.FirstOrDefault(Function(s) CStr(s("state")) = "ACTIVE")
                         If active IsNot Nothing Then
                             Using service As New LittleSkinService
                                 Dim png = Await service.MinecraftTexture(CStr(active("url")), CancellationToken.None)
                                 Save(png, name, String.Equals(CStr(active("variant")), "SLIM", StringComparison.OrdinalIgnoreCase))
                             End Using
                         End If
                         IO.Directory.CreateDirectory(Folder)
                         IO.File.WriteAllText(marker, "")
                     Catch ex As Exception
                         ' Retry when the same account next logs in if the download failed.
                     Finally
                         Dim removed As Byte
                         Capturing.TryRemove(uuid, removed)
                     End Try
                 End Function)
    End Sub
End Class
