Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Media.Imaging
Imports Newtonsoft.Json.Linq

' Public LittleSkin endpoints only. Account credentials are scoped to Minecraft Services.
Public Class LittleSkinEntry
    Public Property Id As Integer
    Public Property Name As String
    Public Property Author As String
    Public Property AuthorId As Integer
    Public Property Likes As Long
    Public Property Model As String
    Public Property Hash As String
    Public Property IsHd As Boolean
    Public ReadOnly Property SiteUrl As String
        Get
            Return "https://littleskin.cn/skinlib/show/" & Id
        End Get
    End Property
End Class

Public Class LittleSkinPage
    Public Property Entries As New List(Of LittleSkinEntry)
    Public Property HasNext As Boolean
End Class

Public Class LittleSkinService
    Implements IDisposable
    Private ReadOnly Client As HttpClient
    Private ReadOnly Images As New SemaphoreSlim(4)
    Private ReadOnly Cache As New Dictionary(Of String, BitmapSource)
    Private Shared ReadOnly ApplyLock As New SemaphoreSlim(1)
    Public Property AppliedProfile As String
    Public Sub New(Optional handler As HttpMessageHandler = Nothing)
        Client = If(handler Is Nothing, New HttpClient(New HttpClientHandler With {.AllowAutoRedirect = False}), New HttpClient(handler))
        Client.Timeout = TimeSpan.FromSeconds(25)
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("JimmCL/" & JimmBranding.ProductVersion & " LittleSkinPreview")
    End Sub
    Public Shared Function SearchUrl(keyword As String, sort As String, page As Integer) As String
        If sort <> "likes" AndAlso sort <> "time" Then Throw New ArgumentException("Unsupported sort")
        If page < 1 Then Throw New ArgumentOutOfRangeException(NameOf(page))
        Return "https://littleskin.cn/skinlib/list?filter=skin&sort=" & sort & "&page=" & page & "&keyword=" & Uri.EscapeDataString(keyword.Trim())
    End Function
    Public Shared Function ParsePage(json As String) As LittleSkinPage
        Dim root = JObject.Parse(json), result As New LittleSkinPage
        result.HasNext = root("next_page_url") IsNot Nothing AndAlso root("next_page_url").Type <> JTokenType.Null
        For Each item In CType(root("data"), JArray).Take(100)
            Dim model = CStr(item("type"))
            If model <> "alex" AndAlso model <> "steve" Then Continue For
            Dim id = CInt(item("tid"))
            If id < 1 Then Continue For
            result.Entries.Add(New LittleSkinEntry With {.Id = id, .Name = CStr(item("name")), .Author = CStr(item("nickname")), .AuthorId = CInt(item("uploader")), .Likes = CLng(item("likes")), .Model = model})
        Next
        Return result
    End Function
    Private Async Function Send(request As HttpRequestMessage, ct As CancellationToken, Optional limit As Integer = 2097152) As Task(Of Byte())
        Using request
        Using timeout = CancellationTokenSource.CreateLinkedTokenSource(ct)
            timeout.CancelAfter(TimeSpan.FromSeconds(25))
            ct = timeout.Token
            Using response = Await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                If response.StatusCode = Net.HttpStatusCode.Unauthorized Then Throw New UnauthorizedAccessException("Please sign in to Microsoft again.")
                response.EnsureSuccessStatusCode()
                If response.StatusCode = Net.HttpStatusCode.NoContent OrElse response.Content Is Nothing Then Return Array.Empty(Of Byte)()
                If response.Content.Headers.ContentLength.GetValueOrDefault() > limit Then Throw New IO.InvalidDataException("Response is too large.")
                Using stream = Await response.Content.ReadAsStreamAsync().ConfigureAwait(False), output As New IO.MemoryStream
                    Dim buffer(8191) As Byte
                    Do
                        Dim count = Await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(False)
                        If count = 0 Then Exit Do
                        If output.Length + count > limit Then Throw New IO.InvalidDataException("Response is too large.")
                        output.Write(buffer, 0, count)
                    Loop
                    Return output.ToArray()
                End Using
            End Using
        End Using
        End Using
    End Function
    Public Async Function Search(keyword As String, sort As String, page As Integer, ct As CancellationToken) As Task(Of LittleSkinPage)
        Dim bytes = Await Send(New HttpRequestMessage(HttpMethod.Get, SearchUrl(keyword, sort, page)), ct).ConfigureAwait(False)
        Return ParsePage(Text.Encoding.UTF8.GetString(bytes))
    End Function
    Public Async Function Details(entry As LittleSkinEntry, ct As CancellationToken) As Task(Of LittleSkinEntry)
        Dim bytes = Await Send(New HttpRequestMessage(HttpMethod.Get, "https://littleskin.cn/skinlib/info/" & entry.Id), ct).ConfigureAwait(False)
        Dim info = JObject.Parse(Text.Encoding.UTF8.GetString(bytes))
        Dim hash = CStr(info("hash")), model = CStr(info("type"))
        If Not System.Text.RegularExpressions.Regex.IsMatch(If(hash, ""), "\A[a-f0-9]{64}\z") OrElse (model <> "alex" AndAlso model <> "steve") OrElse Not CBool(info("public")) Then Throw New IO.InvalidDataException("This skin is unavailable.")
        Return New LittleSkinEntry With {.Id = entry.Id, .Name = CStr(info("name")), .Author = entry.Author, .AuthorId = CInt(info("uploader")), .Likes = CLng(info("likes")), .Model = model, .Hash = hash, .IsHd = info("hd") IsNot Nothing AndAlso CBool(info("hd"))}
    End Function
    Public Shared Function DecodeImage(bytes As Byte(), Optional preview As Boolean = False) As BitmapSource
        If bytes.Length > 2097152 Then Throw New IO.InvalidDataException("Image file is too large.")
        If bytes.Length >= 24 AndAlso bytes(0) = 137 AndAlso bytes(1) = 80 Then
            Dim width = CLng(bytes(16)) * 16777216 + CLng(bytes(17)) * 65536 + CLng(bytes(18)) * 256 + bytes(19)
            Dim height = CLng(bytes(20)) * 16777216 + CLng(bytes(21)) * 65536 + CLng(bytes(22)) * 256 + bytes(23)
            If width < 1 OrElse height < 1 OrElse width > 4096 OrElse height > 4096 Then Throw New IO.InvalidDataException("Image dimensions are too large.")
        End If
        Using stream As New IO.MemoryStream(bytes)
            Dim image As New BitmapImage
            image.BeginInit()
            If preview Then image.DecodePixelWidth = 640
            image.CacheOption = BitmapCacheOption.OnLoad : image.StreamSource = stream : image.EndInit()
            If image.PixelWidth > 4096 OrElse image.PixelHeight > 4096 Then Throw New IO.InvalidDataException("Image dimensions are too large.")
            image.Freeze() : Return image
        End Using
    End Function
    Public Shared Sub ValidateSkin(bytes As Byte())
        Dim signature As Byte() = {137, 80, 78, 71, 13, 10, 26, 10}
        If bytes.Length < 24 OrElse Not bytes.Take(8).SequenceEqual(signature) Then Throw New IO.InvalidDataException("Not a PNG skin.")
        Dim image = DecodeImage(bytes)
        If image.PixelWidth <> 64 OrElse (image.PixelHeight <> 64 AndAlso image.PixelHeight <> 32) Then Throw New IO.InvalidDataException("Minecraft Java requires a 64 × 64 or 64 × 32 skin. HD skins can only be downloaded.")
    End Sub
    Public Async Function SkinFile(entry As LittleSkinEntry, ct As CancellationToken) As Task(Of Byte())
        If entry.Hash Is Nothing Then entry = Await Details(entry, ct).ConfigureAwait(False)
        If Not System.Text.RegularExpressions.Regex.IsMatch(entry.Hash, "\A[a-f0-9]{64}\z") Then Throw New IO.InvalidDataException("Invalid skin hash.")
        Dim bytes = Await Send(New HttpRequestMessage(HttpMethod.Get, "https://littleskin.cn/textures/" & entry.Hash), ct).ConfigureAwait(False)
        Using sha = Security.Cryptography.SHA256.Create()
            Dim digest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant()
            If digest <> entry.Hash Then Throw New IO.InvalidDataException("Skin checksum does not match LittleSkin metadata.")
        End Using
        Dim signature As Byte() = {137, 80, 78, 71, 13, 10, 26, 10}
        If bytes.Length < 24 OrElse Not bytes.Take(8).SequenceEqual(signature) Then Throw New IO.InvalidDataException("Not a PNG skin.")
        Return bytes
    End Function
    Public Async Function Image(id As Integer, avatar As Boolean, ct As CancellationToken) As Task(Of BitmapSource)
        Dim url = "https://littleskin.cn/" & If(avatar, "avatar/user/", "preview/") & id & "?png=1"
        SyncLock Cache
            If Cache.ContainsKey(url) Then Return Cache(url)
        End SyncLock
        Await Images.WaitAsync(ct).ConfigureAwait(False)
        Try
            Dim data = Await Send(New HttpRequestMessage(HttpMethod.Get, url), ct).ConfigureAwait(False)
            Dim bitmap = DecodeImage(data, Not avatar)
            SyncLock Cache
                If Cache.Count >= 40 Then Cache.Clear()
                Cache(url) = bitmap
            End SyncLock
            Return bitmap
        Finally
            Images.Release()
        End Try
    End Function
    Private Function Auth(method As HttpMethod, path As String, token As String) As HttpRequestMessage
        Dim req As New HttpRequestMessage(method, "https://api.minecraftservices.com/minecraft/" & path)
        req.Headers.Authorization = New AuthenticationHeaderValue("Bearer", token)
        Return req
    End Function
    ' No mutation is sent until both the old PNG and recovery metadata are safely written.
    Public Async Function Apply(entry As LittleSkinEntry, token As String, expectedUuid As String, root As String, ct As CancellationToken, Optional stillSelected As Func(Of Boolean) = Nothing) As Task(Of String)
        If String.IsNullOrWhiteSpace(token) OrElse String.IsNullOrWhiteSpace(expectedUuid) Then Throw New UnauthorizedAccessException("Please sign in to Microsoft first.")
        Dim png = Await SkinFile(entry, ct).ConfigureAwait(False)
        Return Await ApplyLocal(png, entry.Model = "alex", token, expectedUuid, root, ct, stillSelected, entry.SiteUrl).ConfigureAwait(False)
    End Function

    Public Async Function Profile(token As String, uuid As String, ct As CancellationToken) As Task(Of JObject)
        Dim bytes = Await Send(Auth(HttpMethod.Get, "profile", token), ct).ConfigureAwait(False)
        Dim result = JObject.Parse(Text.Encoding.UTF8.GetString(bytes))
        If String.IsNullOrWhiteSpace(uuid) OrElse Not String.Equals(CStr(result("id")), uuid.Replace("-", ""), StringComparison.OrdinalIgnoreCase) Then
            Throw New UnauthorizedAccessException("The selected account has changed.")
        End If
        Return result
    End Function

    Public Async Function ChangeCape(capeId As String, token As String, uuid As String, ct As CancellationToken,
                                     stillSelected As Func(Of Boolean)) As Task
        Dim profile = Await Me.Profile(token, uuid, ct).ConfigureAwait(False)
        If capeId IsNot Nothing AndAlso Not profile("capes").Any(Function(cape) CStr(cape("id")) = capeId) Then
            Throw New UnauthorizedAccessException("This cape does not belong to the account.")
        End If
        ct.ThrowIfCancellationRequested()
        If Not stillSelected() Then Throw New UnauthorizedAccessException("The selected account has changed.")
        Dim req = Auth(If(capeId Is Nothing, HttpMethod.Delete, HttpMethod.Put), "profile/capes/active", token)
        If capeId IsNot Nothing Then
            req.Content = New StringContent(New JObject From {{"capeId", capeId}}.ToString(), Text.Encoding.UTF8, "application/json")
        End If
        Await Send(req, ct).ConfigureAwait(False)
    End Function

    Public Function MinecraftTexture(address As String, ct As CancellationToken) As Task(Of Byte())
        Dim url As New Uri(address)
        If (url.Scheme <> "https" AndAlso url.Scheme <> "http") OrElse url.Host <> "textures.minecraft.net" OrElse
           url.UserInfo <> "" OrElse Not url.AbsolutePath.StartsWith("/texture/", StringComparison.Ordinal) Then
            Throw New IO.InvalidDataException("Unexpected Minecraft texture URL.")
        End If
        Dim secure As New UriBuilder(url) With {.Scheme = "https", .Port = -1}
        Return Send(New HttpRequestMessage(HttpMethod.Get, secure.Uri), ct)
    End Function

    Public Async Function ApplyLocal(nextSkin As Byte(), slim As Boolean, token As String, expectedUuid As String, root As String,
                                     ct As CancellationToken, Optional stillSelected As Func(Of Boolean) = Nothing,
                                     Optional source As String = "wardrobe") As Task(Of String)
        If String.IsNullOrWhiteSpace(token) OrElse String.IsNullOrWhiteSpace(expectedUuid) Then Throw New UnauthorizedAccessException("Please sign in to Microsoft first.")
        Await ApplyLock.WaitAsync(ct).ConfigureAwait(False)
        Try
            ValidateSkin(nextSkin)
            Dim profile = Await Me.Profile(token, expectedUuid, ct).ConfigureAwait(False)
            Dim active = CType(profile("skins"), JArray).FirstOrDefault(Function(s) CStr(s("state")) = "ACTIVE")
            Dim folder = IO.Path.Combine(root, "skins", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") & "-" & Guid.NewGuid().ToString("N").Substring(0, 8))
            IO.Directory.CreateDirectory(folder)
            Dim metadata As New JObject From {{"profileId", expectedUuid}, {"previousSkin", If(active Is Nothing, JValue.CreateNull(), active.DeepClone())}, {"restoreDefault", active Is Nothing}, {"replacement", source}}
            If active IsNot Nothing Then
                Dim old = Await MinecraftTexture(CStr(active("url")), ct).ConfigureAwait(False)
                ValidateSkin(old)
                Using file As New IO.FileStream(IO.Path.Combine(folder, "previous.png"), IO.FileMode.CreateNew, IO.FileAccess.Write, IO.FileShare.None)
                    file.Write(old, 0, old.Length) : file.Flush(True)
                End Using
            End If
            ' A default profile has no custom PNG to back up; record its reset state explicitly.
            Using file As New IO.FileStream(IO.Path.Combine(folder, "restore.json"), IO.FileMode.CreateNew, IO.FileAccess.Write, IO.FileShare.None)
                Dim json = Text.Encoding.UTF8.GetBytes(metadata.ToString())
                file.Write(json, 0, json.Length) : file.Flush(True)
            End Using
            ct.ThrowIfCancellationRequested()
            If stillSelected IsNot Nothing AndAlso Not stillSelected() Then Throw New UnauthorizedAccessException("The selected account changed.")
            Dim upload = Auth(HttpMethod.Post, "profile/skins", token)
            Dim form As New MultipartFormDataContent
            form.Add(New StringContent(If(slim, "slim", "classic")), "variant")
            Dim content As New ByteArrayContent(nextSkin)
            content.Headers.ContentType = New MediaTypeHeaderValue("image/png")
            form.Add(content, "file", "skin.png") : upload.Content = form
            Dim applied = Await Send(upload, ct).ConfigureAwait(False)
            AppliedProfile = Text.Encoding.UTF8.GetString(applied)
            Return folder
        Finally
            ApplyLock.Release()
        End Try
    End Function
    Public Sub Dispose() Implements IDisposable.Dispose
        Client.Dispose()
    End Sub
End Class
