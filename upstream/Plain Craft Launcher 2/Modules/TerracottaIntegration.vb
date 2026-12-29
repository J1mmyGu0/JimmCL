Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text.RegularExpressions

' Terracotta 0.4.2, https://github.com/burningtnt/Terracotta (AGPL-3.0 with IPC exception).
' Use the unmodified official Windows package through its loopback API only.
Public Module TerracottaIntegration
    Public Const CoreVersion As String = "0.4.2"

    Public NotInheritable Class RoomState
        Public Property State As String = "waiting"
        Public Property Index As Long = -1
        Public Property Room As String = ""
        Public Property Address As String = ""
        Public Property Players As String() = Array.Empty(Of String)()
        Public Property ErrorMessage As String = ""
    End Class

    Private ReadOnly Gate As New SemaphoreSlim(1, 1)
    Private ReadOnly Stopping As New CancellationTokenSource()
    Private ReadOnly Downloads As New HttpClient With {.Timeout = TimeSpan.FromSeconds(45), .MaxResponseContentBufferSize = 9 * 1024 * 1024}
    Private ReadOnly LocalApi As New HttpClient(New HttpClientHandler With {
        .AllowAutoRedirect = False, .UseProxy = False, .UseCookies = False
    }) With {.Timeout = TimeSpan.FromSeconds(8), .MaxResponseContentBufferSize = 4 * 1024 * 1024}
    Private Endpoint As String
    Private WorkerDirectory As String
    Private LastState As New RoomState
    Private FailedPolls As Integer

    Private Function T(value As String) As String
        Return LauncherPresentation.Translate(value, LauncherPresentation.CurrentLanguage())
    End Function

    ' Scaffolding codes are little-endian base 34 with a mod-7 check digit rule.
    Public Function NormalizeCode(text As String) As String
        If String.IsNullOrWhiteSpace(text) OrElse text.Length > 4096 Then Return Nothing
        Const alphabet As String = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ"
        For Each found As Match In Regex.Matches(text.ToUpperInvariant(), "U/[A-Z0-9]{4}(?:-[A-Z0-9]{4}){3}")
            Dim code = found.Value.Replace("I"c, "1"c).Replace("O"c, "0"c)
            Dim remainder = 0
            For i = code.Length - 1 To 2 Step -1
                If code(i) <> "-"c Then remainder = (remainder * 34 + alphabet.IndexOf(code(i))) Mod 7
            Next
            If remainder = 0 Then Return code
        Next
        Return Nothing
    End Function

    Public Function HostAsync(player As String, Optional progress As IProgress(Of String) = Nothing,
                              Optional cancellation As CancellationToken = Nothing, Optional port As Integer = 0) As Task(Of RoomState)
        Return StartAsync(Nothing, player, progress, cancellation, port)
    End Function

    Public Function JoinAsync(code As String, player As String, Optional progress As IProgress(Of String) = Nothing,
                              Optional cancellation As CancellationToken = Nothing) As Task(Of RoomState)
        Return StartAsync(If(code, ""), player, progress, cancellation, 0)
    End Function

    Private Async Function StartAsync(invitation As String, player As String, progress As IProgress(Of String),
                                      cancellation As CancellationToken, port As Integer) As Task(Of RoomState)
        Dim route = "/state/scanning?"
        If invitation IsNot Nothing Then
            Dim code = NormalizeCode(invitation)
            If code Is Nothing Then Throw New ArgumentException(T("邀请码无效，请复制完整的陶瓦邀请码。"))
            route = "/state/guesting?room=" & Uri.EscapeDataString(code) & "&"
        End If
        player = If(player, "").Trim()
        If player.Length > 32 OrElse player.Any(Function(ch) Char.IsControl(ch)) Then Throw New ArgumentException(T("联机昵称最多 32 个字符，不能包含控制字符。"))
        If player <> "" Then route &= "player=" & Uri.EscapeDataString(player)
        If port < 0 OrElse port > 65535 Then Throw New ArgumentOutOfRangeException(NameOf(port))
        Using linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, Stopping.Token)
            Await Gate.WaitAsync(linked.Token).ConfigureAwait(False)
            Try
                Return Await Task.Run(Function() BeginSession(route, progress, linked.Token, port), linked.Token).ConfigureAwait(False)
            Finally
                Gate.Release()
            End Try
        End Using
    End Function

    Private Function BeginSession(route As String, progress As IProgress(Of String), token As CancellationToken, port As Integer) As RoomState
        If Endpoint IsNot Nothing Then Throw New InvalidOperationException(T("请先退出当前联机房间。"))
        If port <> 0 Then VerifyMinecraft(port)
        Dim executable = EnsurePackage(progress, token)
        token.ThrowIfCancellationRequested()
        progress?.Report(T("正在启动陶瓦联机……"))
        Try
            StartWorker(executable, token)
            token.ThrowIfCancellationRequested()
            If ReadState().State <> "waiting" Then Throw New InvalidOperationException(T("陶瓦联机尚未就绪，请重试。"))
            Request(route)
            Dim result = ReadState()
            ' The HTTP acknowledgement can precede the asynchronous state transition.
            Dim deadline = Stopwatch.StartNew()
            While result.State = "waiting" AndAlso deadline.ElapsedMilliseconds < 4000
                token.ThrowIfCancellationRequested()
                Thread.Sleep(80)
                result = ReadState()
            End While
            If port <> 0 Then result = SelectServer(port, result, token)
            token.ThrowIfCancellationRequested()
            If result.State = "waiting" Then Throw New InvalidOperationException(T("陶瓦未接受联机请求，请重试。"))
            Return result
        Catch ex As TaskCanceledException When Not token.IsCancellationRequested
            CloseWorker()
            Throw New IOException(T("陶瓦联机启动超时，请重试。"))
        Catch
            CloseWorker()
            Throw
        End Try
    End Function

    Public Async Function PollAsync() As Task(Of RoomState)
        Await Gate.WaitAsync().ConfigureAwait(False)
        Try
            If Endpoint Is Nothing Then Return New RoomState
            Try
                Dim result = Await Task.Run(AddressOf ReadState).ConfigureAwait(False)
                FailedPolls = 0
                Return result
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
                FailedPolls += 1
                If FailedPolls < 5 Then Return LastState
                Throw New IOException(T("与陶瓦联机组件的连接已中断，请退出房间后重试。"))
            End Try
        Finally
            Gate.Release()
        End Try
    End Function

    Public Async Function LeaveAsync() As Task
        Await Gate.WaitAsync().ConfigureAwait(False)
        Try
            Await Task.Run(AddressOf CloseWorker).ConfigureAwait(False)
        Finally
            Gate.Release()
        End Try
    End Function

    Public Sub Shutdown()
        Stopping.Cancel()
        If Not Gate.Wait(2500) Then
            ' A network request can still be in flight while WPF is shutting down.
            ' Do not wait for that request's timeout before notifying our worker.
            StopEndpoint(Endpoint)
            Return
        End If
        Try
            CloseWorker()
        Finally
            Gate.Release()
        End Try
    End Sub

    Private Sub StartWorker(executable As String, token As CancellationToken)
        ' The stock helper reuses any existing instance under TEMP. Isolate it so
        ' closing JimmCL cannot affect another launcher's room or log files.
        WorkerDirectory = Path.Combine(Path.GetTempPath(), "JimmCL-Terracotta-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(WorkerDirectory)
        Dim rendezvous = Path.Combine(WorkerDirectory, "port.json")
        Dim info As New ProcessStartInfo(executable, "--hmcl """ & rendezvous & """") With {
            .WorkingDirectory = Path.GetDirectoryName(executable), .UseShellExecute = False, .CreateNoWindow = True
        }
        info.EnvironmentVariables("TEMP") = WorkerDirectory
        info.EnvironmentVariables("TMP") = WorkerDirectory
#If DESKTOP_PORT Then
        If Not OperatingSystem.IsWindows() Then
            DesktopAdapter.StartUnixRoom.Invoke(info, WorkerDirectory, rendezvous)
        Else
#End If
        Using bootstrap = Process.Start(info)
            If bootstrap Is Nothing Then Throw New IOException(T("陶瓦联机组件意外退出，请重新联机。"))
            Dim startDeadline = Stopwatch.StartNew()
            While Not bootstrap.WaitForExit(100)
                token.ThrowIfCancellationRequested()
                If startDeadline.ElapsedMilliseconds >= 15000 Then
                    Throw New IOException(T("陶瓦联机启动超时，请重试。"))
                End If
            End While
        End Using
#If DESKTOP_PORT Then
        End If
#End If
        Dim ready = Stopwatch.StartNew()
        Dim lockPath = Path.Combine(WorkerDirectory, "terracotta", "terracotta.lock")
        While ready.ElapsedMilliseconds < 5000
            token.ThrowIfCancellationRequested()
            If File.Exists(rendezvous) AndAlso File.Exists(lockPath) Then
                Try
                    Dim data = JObject.Parse(File.ReadAllText(rendezvous))
                    Dim apiPort As Integer
                    If Integer.TryParse(If(data("port")?.ToString(), ""), apiPort) AndAlso apiPort >= 1 AndAlso apiPort <= 65535 Then
                        Endpoint = "http://127.0.0.1:" & apiPort
                        Using deadline = CancellationTokenSource.CreateLinkedTokenSource(token)
                            deadline.CancelAfter(350)
                            Using reply = LocalApi.GetAsync(Endpoint & "/meta", deadline.Token).GetAwaiter().GetResult()
                                reply.EnsureSuccessStatusCode()
                                Dim version = CStr(JObject.Parse(reply.Content.ReadAsStringAsync().GetAwaiter().GetResult())("version"))
                                If If(version, "").TrimStart("v"c) <> CoreVersion Then
                                    Throw New InvalidDataException(T("陶瓦联机组件版本不匹配。"))
                                End If
                                Return
                            End Using
                        End Using
                    End If
                Catch ex As Exception When TypeOf ex Is Newtonsoft.Json.JsonException OrElse
                    TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
                    ' The bootstrap may publish port.json before the listeners are ready.
                End Try
            End If
            Thread.Sleep(75)
        End While
        token.ThrowIfCancellationRequested()
        Throw New IOException(T("陶瓦联机启动超时，请重试。"))
    End Sub

    Private Sub StopEndpoint(address As String)
        If address Is Nothing Then Return
        For Each route In {"/state/ide", "/panic?peaceful=true"}
            Try
                Using timeout As New CancellationTokenSource(1000)
                    Using reply = LocalApi.GetAsync(address & route, timeout.Token).GetAwaiter().GetResult()
                    End Using
                End Using
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
                ' A peaceful exit closes the HTTP connection without a response.
            End Try
        Next
    End Sub

    Private Sub CloseWorker()
        StopEndpoint(Endpoint)
#If DESKTOP_PORT Then
        If Not OperatingSystem.IsWindows() Then DesktopAdapter.StopUnixRoom.Invoke()
#End If
        Endpoint = Nothing
        FailedPolls = 0
        LastState = New RoomState
        If WorkerDirectory Is Nothing Then Return
        Dim ownedDirectory = WorkerDirectory
        WorkerDirectory = Nothing
        For attempt = 1 To 8
            Try
                ' The helper holds this file exclusively for the lifetime of its worker.
                Dim lockPath = Path.Combine(ownedDirectory, "terracotta", "terracotta.lock")
                If File.Exists(lockPath) Then
                    Using probe = File.Open(lockPath, FileMode.Open, FileAccess.Read, FileShare.None)
                    End Using
                End If
                Directory.Delete(ownedDirectory, True)
                Exit For
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Thread.Sleep(60)
            End Try
        Next
    End Sub

    Private Function Request(route As String) As String
        Using response = LocalApi.GetAsync(Endpoint & route).GetAwaiter().GetResult()
            If Not response.IsSuccessStatusCode Then Throw New IOException(T("陶瓦联机请求失败。") & " HTTP " & CInt(response.StatusCode))
            Return response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        End Using
    End Function

    Private Function ReadState() As RoomState
        Dim data = JObject.Parse(Request("/state"))
        Dim result As New RoomState With {.State = CStr(data("state")), .Index = CLng(data("index"))}
        If result.Index <= LastState.Index Then Return LastState
        Select Case result.State
            Case "host-ok", "host-starting", "guest-connecting", "guest-starting"
                result.Room = If(NormalizeCode(CStr(data("room"))), "")
            Case "guest-ok"
                result.Room = LastState.Room
                result.Address = CStr(data("url"))
            Case "exception"
                Select Case CInt(data("type"))
                    Case 0
                        result.ErrorMessage = T("无法连接房主，请确认房间仍然开放。")
                    Case 1
                        result.ErrorMessage = T("与房主的连接已中断。")
                    Case 2, 3
                        result.ErrorMessage = T("联机组件意外退出，请重新联机。")
                    Case 4
                        result.ErrorMessage = T("房主的世界或服务器已关闭。")
                    Case Else
                        result.ErrorMessage = T("陶瓦联机协议异常，请检查双方组件版本。")
                End Select
            Case "waiting", "host-scanning"
            Case Else
                Throw New InvalidDataException(T("无法识别陶瓦联机状态。"))
        End Select
        Dim members = TryCast(data("profiles"), JArray)
        If members IsNot Nothing Then
            result.Players = members.OfType(Of JObject)().Select(Function(p) CStr(p("name"))).ToArray()
        End If
        LastState = result
        Return result
    End Function

    ' Terracotta itself expects this legacy Minecraft status ping from a host.
    Friend Sub VerifyMinecraft(port As Integer)
        Using client As New TcpClient With {.ReceiveTimeout = 2500, .SendTimeout = 2500}
            Try
                client.Connect(IPAddress.Loopback, port)
                Using stream = client.GetStream()
                    stream.WriteByte(&HFE)
                    If stream.ReadByte() = &HFF Then Return
                End Using
            Catch ex As Exception When TypeOf ex Is SocketException OrElse TypeOf ex Is IOException
            End Try
        End Using
        Throw New IOException(T("服务器未响应 Minecraft 状态请求，请等待启动完成并开启服务器状态查询。"))
    End Sub

    Private Function SelectServer(port As Integer, current As RoomState, token As CancellationToken) As RoomState
        ' The API takes no port. Announce the managed server only on loopback,
        ' and never return an invitation for a different LAN world.
        Dim packet = Encoding.ASCII.GetBytes($"[MOTD]JimmCL[/MOTD][AD]{port}[/AD]")
        Dim timer = Stopwatch.StartNew()
        Using udp As New UdpClient(AddressFamily.InterNetwork)
            udp.Connect(IPAddress.Loopback, 4445)
            While current.State = "host-scanning" AndAlso timer.ElapsedMilliseconds < 14000
                token.ThrowIfCancellationRequested()
                udp.Send(packet, packet.Length)
                If token.WaitHandle.WaitOne(300) Then token.ThrowIfCancellationRequested()
                current = ReadState()
            End While
        End Using
        If current.State = "exception" Then Return current
        If current.State = "host-scanning" Then Throw New TimeoutException(T("陶瓦未发现服务器，请确认服务器正在运行。"))
        Dim expected = "Switch to AppState::HostStarting { code: """ & current.Room & """, port: " & port & " }"
        If current.Room = "" OrElse Not Request("/log?fetch=true").Contains(expected) Then
            Throw New InvalidOperationException(T("陶瓦未选中此服务器，请关闭其他局域网世界后重试。"))
        End If
        Return current
    End Function

    Private Function EnsurePackage(progress As IProgress(Of String), token As CancellationToken) As String
#If DESKTOP_PORT Then
        If Not OperatingSystem.IsWindows() Then Return DesktopAdapter.InstallUnixRoom.Invoke(progress, token)
#End If
        Dim arch = If(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432"), Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"))
        Dim arm = String.Equals(arch, "ARM64", StringComparison.OrdinalIgnoreCase)
        If Not arm AndAlso Not String.Equals(arch, "AMD64", StringComparison.OrdinalIgnoreCase) Then
            Throw New PlatformNotSupportedException(T("陶瓦联机需要 64 位 Windows。"))
        End If
        Dim prefix = "terracotta-" & CoreVersion & "-windows-" & If(arm, "arm64", "x86_64")
        Dim archiveHash = If(arm, "acfab0a87a02dedc6dab7c05303186c8907f56f815548b693fb3324358da7d14", "07ebe139e3ca5f74576e58b1a96efe59abdfbe148d3f1a49bfdca8b6f70745f0")
        Dim expected As New Dictionary(Of String, String) From {
            {prefix & ".exe", If(arm, "782c2fa911488d487447694acca6b17fa68304c87023fb6814b83a167fc2845f", "74c10568a7fea9c1d38cf8d2d4ca90baf1517f8e5a26c63d3349db70bc449796")},
            {"VCRUNTIME140.DLL", If(arm, "606ce12f558832ebfd9389dc48c57964ac90eafab72721a083e062afd3688626", "475ab98b7722e965bd38c8fa6ed23502309582ccf294ff1061cb290c7988f0d1")}
        }
#If DESKTOP_PORT Then
        Dim root = Path.Combine(DesktopAdapter.Data, "Terracotta", prefix)
#Else
        Dim root = Path.Combine(Paths.Base, "JimmCL", "Terracotta", prefix)
#End If
        Dim exe = Path.Combine(root, prefix & ".exe")
        If expected.All(Function(item) MatchesFile(Path.Combine(root, item.Key), item.Value)) Then Return exe
        progress?.Report(T("正在下载陶瓦联机组件……"))
        Dim asset = $"/burningtnt/Terracotta/releases/download/v{CoreVersion}/{prefix}-pkg.tar.gz"
        Dim package As Byte() = Nothing
        For Each origin In {"https://github.com", "https://gitee.com"}
            token.ThrowIfCancellationRequested()
            Try
                Using reply = Downloads.GetAsync(origin & asset, token).GetAwaiter().GetResult()
                    If Not reply.IsSuccessStatusCode Then Continue For
                    Dim data = reply.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
                    Using stream As New MemoryStream(data)
                        If Digest(stream) <> archiveHash Then Continue For
                    End Using
                    package = data
                    Exit For
                End Using
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
                token.ThrowIfCancellationRequested()
            End Try
        Next
        If package Is Nothing Then Throw New IOException(T("陶瓦联机组件下载或校验失败，请检查网络后重试。"))
        token.ThrowIfCancellationRequested()
        Directory.CreateDirectory(root)
        Unpack(package, root, expected)
        Return exe
    End Function

    Private Function MatchesFile(filePath As String, expected As String) As Boolean
        If Not File.Exists(filePath) Then Return False
        Using stream = File.OpenRead(filePath)
            Return Digest(stream) = expected
        End Using
    End Function

    Private Function Digest(stream As Stream) As String
        Using hash = SHA256.Create()
            Return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    ' Official tar.gz contains two regular files. Read just those pinned members;
    ' no shell, PATH lookup, admin rights or external archive tool is required.
    Private Sub Unpack(package As Byte(), root As String, expected As Dictionary(Of String, String))
        Using gzip As New GZipStream(New MemoryStream(package), CompressionMode.Decompress), reader As New BinaryReader(gzip)
            While expected.Count > 0
                Dim header = reader.ReadBytes(512)
                If header.Length <> 512 OrElse header(156) <> 48 Then Throw New InvalidDataException()
                Dim name = Encoding.ASCII.GetString(header, 0, 100).TrimEnd(ChrW(0))
                If Not expected.ContainsKey(name) Then Throw New InvalidDataException()
                Dim count = Convert.ToInt32(Encoding.ASCII.GetString(header, 124, 12).Trim(ChrW(0), " "c), 8)
                If count < 1 OrElse count > 12 * 1024 * 1024 Then Throw New InvalidDataException()
                Dim target = Path.Combine(root, name)
                Dim staging = target & "." & Guid.NewGuid().ToString("N") & ".tmp"
                Try
                    File.WriteAllBytes(staging, reader.ReadBytes(count))
                    If Not MatchesFile(staging, expected(name)) Then Throw New InvalidDataException()
                    If File.Exists(target) Then
                        File.Replace(staging, target, Nothing)
                    Else
                        File.Move(staging, target)
                    End If
                Finally
                    File.Delete(staging)
                End Try
                reader.ReadBytes((512 - count Mod 512) Mod 512)
                expected.Remove(name)
            End While
        End Using
    End Sub
End Module
