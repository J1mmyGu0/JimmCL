Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports System.Runtime.InteropServices
Imports System.Security.Principal
Imports Newtonsoft.Json.Linq

' Adapted to the original PCL toolbox's behavior. Original author: 龙腾猫跃.
Public Module ToolboxServices
    Private ReadOnly CaveMessages As String() = LoadCave()
    Private Function LoadCave() As String()
        Using stream = GetType(ToolboxServices).Assembly.GetManifestResourceStream("PCL.Toolbox.Cave.json"), reader As New StreamReader(stream)
            Return JObject.Parse(reader.ReadToEnd())("messages").ToObject(Of String())()
        End Using
    End Function
    Public Function GetCaveMessages() As String()
        Return CType(CaveMessages.Clone(), String())
    End Function
    Public Function Fortune(day As DateTime, identity As String) As Integer
        ' Date-only, culture-independent, stable across program restarts.
        Using hash = SHA256.Create()
            Dim data = hash.ComputeHash(Encoding.UTF8.GetBytes("JimmCL/Fortune/" & day.ToString("yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture) & "/" & identity))
            Return CInt(BitConverter.ToUInt32(data, 0) Mod 101UI)
        End Using
    End Function
    Public Function GetHintFromFile(file As String) As String
        If IO.File.Exists(file) Then
            Dim info As New FileInfo(file)
            If info.Length <= 1024 * 1024 Then
                Dim lines = IO.File.ReadAllLines(file).Where(Function(line) Not String.IsNullOrWhiteSpace(line)).ToArray()
                If lines.Length > 0 Then Return RandomOne(lines)
            End If
        End If
        Return Nothing
    End Function
    Public Function SuggestedFileName(url As String) As String
        Dim uri As Uri = Nothing
        If Not Uri.TryCreate(url, UriKind.Absolute, uri) Then Return ""
        Dim name = Uri.UnescapeDataString(uri.AbsolutePath.Split("/"c).LastOrDefault())
        For Each ch In Path.GetInvalidFileNameChars() : name = name.Replace(ch, "_"c) : Next
        Return If(name = "." OrElse name = "..", "", name)
    End Function
    Public Function CreateDownload(url As String, fileName As String, folder As String) As LoaderDownload
        Dim uri As Uri = Nothing
        If Not Uri.TryCreate(url, UriKind.Absolute, uri) OrElse (uri.Scheme <> "https" AndAlso uri.Scheme <> "http") Then Throw New ArgumentException("下载地址必须是 HTTP 或 HTTPS 链接")
        If String.IsNullOrWhiteSpace(fileName) OrElse fileName <> Path.GetFileName(fileName) OrElse fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 OrElse fileName = "." OrElse fileName = ".." Then Throw New ArgumentException("文件名无效")
        Dim validator As New ValidateFileName With {.UseMinecraftCharCheck = False, .RequireParentFolderExists = False}
        If validator.Validate(fileName) <> "" Then Throw New ArgumentException("文件名无效")
        Dim fullFolder = Path.GetFullPath(folder)
        Dim target = Path.Combine(fullFolder, fileName)
        If File.Exists(target) Then Throw New IOException("目标文件已存在，请换一个文件名或保存位置")
        Directory.CreateDirectory(fullFolder)
        Return New LoaderDownload("自定义下载：" & fileName, New List(Of NetFile) From {New NetFile({uri.AbsoluteUri}, target, Nothing, SimulateBrowserHeaders:=True)})
    End Function

    Public Class CleanupFile
        Public Root As String
        Public Path As String
        Public Length As Long
        Public Modified As DateTime
    End Class
    Private Function IsProtected(root As String, file As String) As Boolean
        Dim relative = Path.GetFullPath(file).Substring(Path.GetFullPath(root).TrimEnd("\"c).Length).TrimStart("\"c)
        Dim parts = relative.Split("\"c)
        Return parts.Any(Function(part) {"saves", "mods", "config", "screenshots", "resourcepacks", "shaderpacks", "PCL", "JimmCL", "Setup.ini", "accounts.json", "launcher_accounts.json"}.Contains(part, StringComparer.OrdinalIgnoreCase))
    End Function
    Public Function IsSafeChild(root As String, child As String) As Boolean
        Try
            Dim base = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            Dim target = Path.GetFullPath(child)
            If base = Path.GetPathRoot(base).TrimEnd(Path.DirectorySeparatorChar) OrElse Not target.StartsWith(base & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) Then Return False
            Dim current = target
            While current IsNot Nothing
                If (File.Exists(current) OrElse Directory.Exists(current)) AndAlso (File.GetAttributes(current) And FileAttributes.ReparsePoint) <> 0 Then Return False
                current = Path.GetDirectoryName(current)
            End While
            Return True
        Catch
            Return False
        End Try
    End Function
    Private Function SafeFiles(root As String, directory As String) As List(Of String)
        Dim result As New List(Of String), pending As New Stack(Of String)
        If Not IsSafeChild(root, directory) OrElse Not IO.Directory.Exists(directory) Then Return result
        pending.Push(directory)
        While pending.Count > 0
            Dim current = pending.Pop()
            If Not IsSafeChild(root, current) Then Continue While
            Try
                result.AddRange(IO.Directory.EnumerateFiles(current).Where(Function(file) IsSafeChild(root, file)))
                For Each subdir In IO.Directory.EnumerateDirectories(current)
                    If IsSafeChild(root, subdir) Then pending.Push(subdir)
                Next
            Catch ex As UnauthorizedAccessException
            Catch ex As IOException
            End Try
        End While
        Return result
    End Function
    Public Function BuildCleanupPlan(gameFolders As IEnumerable(Of String), cacheFolder As String) As List(Of CleanupFile)
        Dim result As New Dictionary(Of String, CleanupFile)(StringComparer.OrdinalIgnoreCase)
        Dim addFile As Action(Of String, String) =
            Sub(root, file)
                If Not IsSafeChild(root, file) OrElse IsProtected(root, file) Then Return
                Try
                    Dim info As New FileInfo(file)
                    If info.Exists Then result(info.FullName) = New CleanupFile With {.Root = root, .Path = info.FullName, .Length = info.Length, .Modified = info.LastWriteTimeUtc}
                Catch ex As IOException
                Catch ex As UnauthorizedAccessException
                End Try
            End Sub
        For Each entry In gameFolders.Distinct(StringComparer.OrdinalIgnoreCase)
            If String.IsNullOrWhiteSpace(entry) Then Continue For
            Dim root = Path.GetFullPath(entry)
            If Not Directory.Exists(root) Then Continue For
            Dim instances As New List(Of String) From {root}
            Dim versions = Path.Combine(root, "versions")
            If IsSafeChild(root, versions) AndAlso Directory.Exists(versions) Then
                instances.AddRange(Directory.EnumerateDirectories(versions).Where(Function(dir) IsSafeChild(root, dir)))
            End If
            For Each instance In instances
                For Each name In {"logs", "crash-reports", "debug", ".mixin.out"}
                    For Each file In SafeFiles(root, Path.Combine(instance, name))
                        Dim extension = Path.GetExtension(file).ToLowerInvariant()
                        If {".log", ".gz", ".txt", ".zip", ".class", ".java", ".json", ".html", ".csv"}.Contains(extension) Then addFile(root, file)
                    Next
                Next
                For Each file In Directory.EnumerateFiles(instance)
                    Dim name = Path.GetFileName(file)
                    If name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) OrElse (name.StartsWith("hs_err_pid", StringComparison.OrdinalIgnoreCase) AndAlso name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) OrElse name = "WailaErrorOutput.txt" Then addFile(root, file)
                Next
            Next
        Next
        If Not String.IsNullOrWhiteSpace(cacheFolder) Then
            Dim root = Path.GetFullPath(cacheFolder)
            For Each name In {"Download", "Cache\Images", "Cache\Background"}
                For Each file In SafeFiles(root, Path.Combine(root, name))
                    If IO.File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-1) Then addFile(root, file)
                Next
            Next
        End If
        Return result.Values.OrderBy(Function(file) file.Path, StringComparer.OrdinalIgnoreCase).ToList()
    End Function
    Public Function ExecuteCleanup(plan As IEnumerable(Of CleanupFile), recycle As Action(Of String)) As Long
        Dim bytes As Long = 0
        For Each entry In plan
            ' Revalidate at execution, including changes after the preview was shown.
            If Not IsSafeChild(entry.Root, entry.Path) OrElse IsProtected(entry.Root, entry.Path) Then Continue For
            Try
                Dim current As New FileInfo(entry.Path)
                If Not current.Exists OrElse current.Length <> entry.Length OrElse current.LastWriteTimeUtc <> entry.Modified Then Continue For
                Using probe = File.Open(entry.Path, FileMode.Open, FileAccess.Read, FileShare.None)
                End Using
                recycle(entry.Path)
                bytes += entry.Length
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        Next
        Return bytes
    End Function
    Public Function IsAdministrator() As Boolean
        Using identity = WindowsIdentity.GetCurrent()
            Return New WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)
        End Using
    End Function
    Public Function ApplySurprise(target As FrameworkElement, kind As Integer) As Action
        Dim oldTransform = target.RenderTransform, oldOrigin = target.RenderTransformOrigin
        target.RenderTransformOrigin = New Point(0.5, 0.5)
        Select Case kind
            Case 0 : target.RenderTransform = New Media.ScaleTransform(-1, 1)
            Case 1 : target.RenderTransform = New Media.ScaleTransform(1, -1)
            Case 2 : target.RenderTransform = New Media.ScaleTransform(-1, -1)
            Case 3 : target.RenderTransform = New Media.RotateTransform(8)
            Case Else : target.RenderTransform = New Media.ScaleTransform(0.82, 0.82)
        End Select
        Dim restored As Boolean
        Return Sub()
                   If restored Then Return
                   restored = True
                   target.RenderTransform = oldTransform : target.RenderTransformOrigin = oldOrigin
               End Sub
    End Function
    <StructLayout(LayoutKind.Sequential, Pack:=1)>
    Private Structure PrivilegeToken
        Public Count As Integer
        Public Luid As Long
        Public Attributes As Integer
    End Structure
    <DllImport("advapi32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Function LookupPrivilegeValue(system As String, name As String, ByRef luid As Long) As Boolean
    End Function
    <DllImport("advapi32.dll", SetLastError:=True)>
    Private Function AdjustTokenPrivileges(token As IntPtr, disableAll As Boolean, ByRef state As PrivilegeToken, size As Integer, ByRef previous As PrivilegeToken, ByRef returned As Integer) As Boolean
    End Function
    <DllImport("ntdll.dll")>
    Private Function NtSetSystemInformation(infoClass As Integer, ByRef command As Integer, size As Integer) As Integer
    End Function
    ' The transaction seam also lets the isolated host test failure cleanup without
    ' purging the user's working sets or requesting elevated rights.
    Public Sub RunMemoryOperations(acquire As Func(Of Action), operation As Action(Of Integer))
        Dim restore = acquire()
        Try
            For Each instruction As Integer In {2, 3, 4} : operation(instruction) : Next
        Finally
            restore()
        End Try
    End Sub
    Public Sub OptimizeSystemMemory()
        If Not IsAdministrator() Then Throw New UnauthorizedAccessException("内存优化需要管理员权限")
        RunMemoryOperations(
            Function()
                Dim identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query Or TokenAccessLevels.AdjustPrivileges)
                Dim requested As New PrivilegeToken With {.Count = 1, .Attributes = 2}, previous As New PrivilegeToken, length As Integer
                If Not LookupPrivilegeValue(Nothing, "SeProfileSingleProcessPrivilege", requested.Luid) OrElse Not AdjustTokenPrivileges(identity.Token, False, requested, Marshal.SizeOf(previous), previous, length) OrElse Marshal.GetLastWin32Error() <> 0 Then
                    identity.Dispose() : Throw New System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "获取内存优化权限失败")
                End If
                Return Sub()
                           Try
                               Dim discarded As New PrivilegeToken, returned As Integer
                               AdjustTokenPrivileges(identity.Token, False, previous, Marshal.SizeOf(discarded), discarded, returned)
                           Finally
                               identity.Dispose()
                           End Try
                       End Sub
            End Function,
            Sub(command)
                Dim status = NtSetSystemInformation(80, command, 4)
                If status <> 0 Then Throw New InvalidOperationException("内存优化操作失败：0x" & status.ToString("X8"))
            End Sub)
    End Sub
End Module
