Imports System.Diagnostics
Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Net.Sockets
Imports System.Numerics
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

' Original implementation for the original PCL source. U/ and Scaffolding wire
' formats were checked against PCL CE / Terracotta; no CE runtime is used.
Public Module IndependentLink
    Private Const Digits As String = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ"
    ' Community relay operators; see official-port/FEATURES.md for provenance.
    Public Const DefaultNodes As String = "tcp://easytier.weiai.org.cn:11010;tcp://et.sumnight.top:11010;tcp://161.33.207.13:51010"
    Public Function CreateRoom() As LinkCompatibility.Room
        Dim bytes(11) As Byte
        Using rng = RandomNumberGenerator.Create()
            rng.GetBytes(bytes)
        End Using
        bytes(11) = 0
        Dim value = New BigInteger(bytes) Mod BigInteger.Pow(34, 16)
        value -= value Mod 7
        Dim payload As New StringBuilder()
        For i = 0 To 15
            If i > 0 AndAlso i Mod 4 = 0 Then payload.Append("-"c)
            payload.Append(Digits(CInt(value Mod 34))) : value = BigInteger.Divide(value, 34)
        Next
        Return ParseRoom("U/" & payload.ToString())
    End Function
    Public Function ParseRoom(input As String) As LinkCompatibility.Room
        If String.IsNullOrWhiteSpace(input) Then Return Nothing
        Dim found = Regex.Match(input.ToUpperInvariant(), "U/[0-9A-Z]{4}-[0-9A-Z]{4}-[0-9A-Z]{4}-[0-9A-Z]{4}")
        If Not found.Success Then
            Dim legacy = LinkCompatibility.ParseLegacyCE(input)
            If legacy IsNot Nothing Then Return legacy
            Dim original = Regex.Match(input.ToUpperInvariant(), "P[0-9A-F]{4}-[0-9A-Z]{5}-[0-9A-Z]{5}-0[12][0-9A-F]{3}")
            If Not original.Success Then Return Nothing
            Dim originalPort = Convert.ToInt32(original.Value.Substring(1, 4), 16)
            If originalPort = 0 Then Return Nothing
            ' Preserve credentials, but never follow embedded official discovery IDs.
            Return New LinkCompatibility.Room With {.Code = original.Value, .NetworkName = original.Value.Substring(0, 11), .NetworkSecret = original.Value.Substring(12, 5), .Port = originalPort}
        End If
        Dim code = found.Value.Replace("I", "1").Replace("O", "0")
        Dim payload = code.Substring(2), compact = payload.Replace("-", "")
        Dim value As BigInteger = 0
        For i = compact.Length - 1 To 0 Step -1
            Dim digit = Digits.IndexOf(compact(i))
            If digit < 0 Then Return Nothing
            value = value * 34 + digit
        Next
        If value Mod 7 <> 0 Then Return Nothing
        Return New LinkCompatibility.Room With {.Code = code, .NetworkName = "scaffolding-mc-" & payload.Substring(0, 9), .NetworkSecret = payload.Substring(10), .Port = 0}
    End Function
    Public Function ParseNodes(text As String) As String()
        If String.IsNullOrWhiteSpace(text) Then text = DefaultNodes
        Dim result As New List(Of String)
        For Each part In text.Split({";"c, ","c, ChrW(10), ChrW(13)}, StringSplitOptions.RemoveEmptyEntries)
            Dim address = part.Trim(), uri As Uri = Nothing
            If Not Regex.IsMatch(address, "^[A-Za-z0-9.:/\[\]_-]+$") OrElse Not Uri.TryCreate(address, UriKind.Absolute, uri) OrElse
                (uri.Scheme <> "tcp" AndAlso uri.Scheme <> "udp") OrElse uri.Host = "" OrElse uri.Port < 1 OrElse uri.Port > 65535 OrElse uri.UserInfo <> "" OrElse (uri.AbsolutePath <> "" AndAlso uri.AbsolutePath <> "/") Then
                Throw New ArgumentException("节点地址必须为 tcp://主机:端口 或 udp://主机:端口")
            End If
            If Not result.Contains(address) Then result.Add(address)
        Next
        If result.Count = 0 OrElse result.Count > 8 Then Throw New ArgumentException("请填写 1 至 8 个 EasyTier 节点，以分号分隔")
        Return result.ToArray()
    End Function
    Public Function FreePort() As Integer
        Dim listener As New TcpListener(IPAddress.Loopback, 0)
        listener.Start()
        Dim port = CType(listener.LocalEndpoint, IPEndPoint).Port
        listener.Stop() : Return port
    End Function
    Public Async Function EnsureEngineAsync(ct As CancellationToken) As Task(Of String)
        If Not Environment.Is64BitOperatingSystem Then Throw New PlatformNotSupportedException("独立联机目前支持 Windows x64")
        Dim folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCLThemePort", "EasyTier", "2.6.4-x64")
        Dim required = {"easytier-core.exe", "easytier-cli.exe", "Packet.dll"}
        Dim manifest = Path.Combine(folder, "verified.json")
        If File.Exists(manifest) Then
            Try
                Dim hashes = JObject.Parse(File.ReadAllText(manifest))
                If required.All(Function(name) File.Exists(Path.Combine(folder, name)) AndAlso FileHash(Path.Combine(folder, name)) = CStr(hashes(name))) Then Return folder
            Catch
                ' A partial or modified cache is reinstalled from the pinned archive.
            End Try
        End If
        Dim stage = folder & ".install-" & Guid.NewGuid().ToString("N")
        Directory.CreateDirectory(stage)
        Dim zip = Path.Combine(stage, "engine.zip")
        Using http As New HttpClient With {.Timeout = TimeSpan.FromMinutes(3)}
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-OriginalSource-IndependentLink/5")
            Using response = Await http.GetAsync("https://github.com/EasyTier/EasyTier/releases/download/v2.6.4/easytier-windows-x86_64-v2.6.4.zip", HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                response.EnsureSuccessStatusCode()
                Using source = Await response.Content.ReadAsStreamAsync().ConfigureAwait(False), target = File.Create(zip)
                    Await source.CopyToAsync(target, 81920, ct).ConfigureAwait(False)
                End Using
            End Using
        End Using
        ct.ThrowIfCancellationRequested()
        If FileHash(zip) <> CStr(LinkCompatibility.BuildConfiguration()("ZipSha256")) Then Throw New InvalidDataException("EasyTier 下载校验失败，请重试")
        System.IO.Compression.ZipFile.ExtractToDirectory(zip, Path.Combine(stage, "unpacked"))
        Dim engine = Directory.GetFiles(Path.Combine(stage, "unpacked"), "easytier-core.exe", SearchOption.AllDirectories).Single()
        Dim input = Path.GetDirectoryName(engine)
        Directory.CreateDirectory(folder)
        For Each name In {"easytier-core.exe", "easytier-cli.exe", "Packet.dll", "WinDivert64.sys", "wintun.dll"}
            If File.Exists(Path.Combine(input, name)) Then File.Copy(Path.Combine(input, name), Path.Combine(folder, name), True)
        Next
        Dim verified As New JObject()
        For Each name In required : verified(name) = FileHash(Path.Combine(folder, name)) : Next
        File.WriteAllText(manifest, verified.ToString())
        Return folder
    End Function
    Private Function FileHash(file As String) As String
        Using stream = System.IO.File.OpenRead(file), hash = SHA256.Create()
            Return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function
End Module

Public Class IndependentLinkSession
    Implements IDisposable
    Private ReadOnly Folder As String
    Private ReadOnly Gate As New Object
    Private ReadOnly StopToken As New CancellationTokenSource()
    Private Core As Process
    Private Portal As TcpListener
    Private Disposed As Boolean
    Private RpcPort As Integer
    Friend ReadOnly Diagnostic As New System.Collections.Concurrent.ConcurrentQueue(Of String)
    Private GamePort As Integer
    Private HostAddress As String = "10.114.51.41"
    Private ReadOnly MachineId As String = Guid.NewGuid().ToString("N")
    Private ReadOnly Clients As New System.Collections.Concurrent.ConcurrentDictionary(Of TcpClient, Byte)
    Public Property LocalPort As Integer
    Public Property ListenerPort As Integer
    Public Event Status(text As String)
    Public Event Failed(text As String)
    Public Sub New(engineDirectory As String)
        Folder = Path.GetFullPath(engineDirectory)
        If Not File.Exists(Path.Combine(Folder, "easytier-core.exe")) Then Throw New FileNotFoundException("EasyTier engine missing")
    End Sub
    Public Function StartHostAsync(room As LinkCompatibility.Room, port As Integer, nodes As String(), ct As CancellationToken, Optional requireRelay As Boolean = True) As Task
        Return Task.Run(Sub()
                            If port < 1 OrElse port > 65535 Then Throw New ArgumentOutOfRangeException(NameOf(port))
                            GamePort = port
                            Dim controlPort As Integer
                            SyncLock Gate
                                If Disposed Then Throw New OperationCanceledException()
                                Portal = New TcpListener(IPAddress.Loopback, 0) : Portal.Start()
                                controlPort = CType(Portal.LocalEndpoint, IPEndPoint).Port
                            End SyncLock
                            Task.Run(Sub() AcceptControl())
                            StartCore(room, True, controlPort, nodes, ct)
                            If requireRelay Then WaitForPeer(Function(p) True, ct, 25)
                            RaiseEvent Status("房间已创建，请复制邀请码给朋友")
                            MonitorEngine()
                        End Sub, ct)
    End Function
    Public Function StartGuestAsync(room As LinkCompatibility.Room, nodes As String(), ct As CancellationToken) As Task
        Return Task.Run(Sub()
                            StartCore(room, False, 0, nodes, ct)
                            Dim host = WaitForPeer(Function(p) If(CStr(p("ipv4")), "").StartsWith(HostAddress & "/") OrElse CStr(p("ipv4")) = HostAddress, ct, 45)
                            ' Peer routes appear before DHCP has assigned our own virtual IP.
                            ' Forwarding at that point silently drops the first connection.
                            Dim addressTimer = Stopwatch.StartNew()
                            Do
                                ct.ThrowIfCancellationRequested() : StopToken.Token.ThrowIfCancellationRequested()
                                If Not String.IsNullOrWhiteSpace(CStr(JObject.Parse(Cli("node", ct))("ipv4_addr"))) Then Exit Do
                                If addressTimer.Elapsed.TotalSeconds > 20 Then Throw New TimeoutException("EasyTier 未能分配虚拟地址，请更换节点后重试")
                                If ct.WaitHandle.WaitOne(300) Then ct.ThrowIfCancellationRequested()
                            Loop
                            If room.Port > 0 Then
                                GamePort = room.Port
                            Else
                                Dim match = Regex.Match(CStr(host("hostname")), "^scaffolding-mc-server-(\d+)$")
                                Dim controlPort As Integer
                                If Not match.Success OrElse Not Integer.TryParse(match.Groups(1).Value, controlPort) OrElse controlPort < 1 OrElse controlPort > 65535 Then Throw New InvalidDataException("房主没有提供大厅端口")
                                Dim forwarded = AddForward(controlPort, ct)
                                GamePort = RequestGamePort(forwarded, ct)
                            End If
                            LocalPort = AddForward(GamePort, ct)
                            RaiseEvent Status("已连接房主，请在 Minecraft 多人游戏中直接连接 127.0.0.1:" & LocalPort)
                            MonitorEngine()
                        End Sub, ct)
    End Function
    Private Sub StartCore(room As LinkCompatibility.Room, host As Boolean, control As Integer, nodes As String(), ct As CancellationToken)
        ct.ThrowIfCancellationRequested() : StopToken.Token.ThrowIfCancellationRequested()
        HostAddress = If(Regex.IsMatch(room.NetworkName, "^P[0-9A-F]{4}-[0-9A-Z]{5}$"), "10.114.114.114", "10.114.51.41")
        RpcPort = IndependentLink.FreePort()
        If ListenerPort = 0 Then ListenerPort = IndependentLink.FreePort()
        Dim args = "--no-tun --multi-thread --bind-device false --private-mode true --network-name=" & room.NetworkName & " --network-secret=" & room.NetworkSecret &
            " --rpc-portal 127.0.0.1:" & RpcPort & " --listeners tcp://0.0.0.0:" & ListenerPort & " udp://0.0.0.0:" & ListenerPort
        args &= " --stun-servers stun.cloudflare.com:3478 stun.l.google.com:19302 --stun-servers-v6 stun.cloudflare.com:3478"
        If Settings.Get(Of Integer)("LinkLatencyMode") = 1 Then args &= " --latency-first"
        If host Then
            args &= " -i " & HostAddress & " --hostname scaffolding-mc-server-" & control & " --tcp-whitelist " & GamePort & " " & control & " --udp-whitelist " & GamePort
        Else
            args &= " -d --hostname pcl-original-" & Guid.NewGuid().ToString("N") & " --tcp-whitelist 0 --udp-whitelist 0"
        End If
        For Each node In nodes : args &= " -p " & node : Next
        SyncLock Gate
            If Disposed Then Throw New OperationCanceledException()
            Core = New Process With {.StartInfo = New ProcessStartInfo(Path.Combine(Folder, "easytier-core.exe"), args) With {
                .WorkingDirectory = Folder, .UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True}}
            ' Drain output without storing network secrets or flooding PCL logs.
            AddHandler Core.OutputDataReceived, Sub(sender, e) RememberDiagnostic(e.Data)
            AddHandler Core.ErrorDataReceived, Sub(sender, e) RememberDiagnostic(e.Data)
            Core.Start() : Core.BeginOutputReadLine() : Core.BeginErrorReadLine()
        End SyncLock
        RaiseEvent Status("EasyTier 正在连接节点，请稍候……")
    End Sub
    Private Sub RememberDiagnostic(line As String)
        If line Is Nothing Then Return
        Diagnostic.Enqueue(line)
        Dim discarded As String = Nothing
        While Diagnostic.Count > 40 : Diagnostic.TryDequeue(discarded) : End While
    End Sub
    Private Function Cli(arguments As String, ct As CancellationToken) As String
        ct.ThrowIfCancellationRequested() : StopToken.Token.ThrowIfCancellationRequested()
        Using process As New Process With {.StartInfo = New ProcessStartInfo(Path.Combine(Folder, "easytier-cli.exe"), "-o json -p 127.0.0.1:" & RpcPort & " " & arguments) With {
            .WorkingDirectory = Folder, .UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True}}
            process.Start()
            Dim output = process.StandardOutput.ReadToEndAsync(), errors = process.StandardError.ReadToEndAsync()
            Try
                Dim watch = Stopwatch.StartNew()
                While Not process.WaitForExit(100)
                    ct.ThrowIfCancellationRequested() : StopToken.Token.ThrowIfCancellationRequested()
                    If watch.ElapsedMilliseconds > 5000 Then Throw New TimeoutException("EasyTier 控制接口超时")
                End While
                If process.ExitCode <> 0 Then Throw New IOException("EasyTier 控制命令失败")
                Return output.GetAwaiter().GetResult()
            Finally
                If Not process.HasExited Then process.Kill()
            End Try
        End Using
    End Function
    Private Function WaitForPeer(predicate As Func(Of JObject, Boolean), ct As CancellationToken, seconds As Integer) As JObject
        Dim watch = Stopwatch.StartNew()
        While watch.Elapsed.TotalSeconds < seconds
            ct.ThrowIfCancellationRequested() : StopToken.Token.ThrowIfCancellationRequested()
            If Core.HasExited Then Throw New IOException("EasyTier 引擎已退出，请重新安装引擎后重试")
            Try
                Dim peers = JArray.Parse(Cli("peer", ct)).OfType(Of JObject)()
                Dim peer = peers.FirstOrDefault(Function(p) predicate(p))
                If peer IsNot Nothing Then Return peer
            Catch ex As IOException
                ' RPC may not be listening yet during engine startup.
            Catch ex As Newtonsoft.Json.JsonException
            End Try
            If ct.WaitHandle.WaitOne(350) Then ct.ThrowIfCancellationRequested()
        End While
        Throw New TimeoutException("无法连接节点或房主。请确认房主仍在房间，双方节点设置一致；可更换为自己的 EasyTier 节点后重试。")
    End Function
    Private Function AddForward(remotePort As Integer, ct As CancellationToken) As Integer
        Dim port = IndependentLink.FreePort()
        Cli("port-forward add tcp 127.0.0.1:" & port & " " & HostAddress & ":" & remotePort, ct)
        Return port
    End Function
    Private Function RequestGamePort(port As Integer, ct As CancellationToken) As Integer
        Using client As New TcpClient()
            If Not client.ConnectAsync(IPAddress.Loopback, port).Wait(6000, ct) Then Throw New TimeoutException("无法连接大厅控制端口")
            client.ReceiveTimeout = 6000 : client.SendTimeout = 6000
            Using stream = client.GetStream()
                Dim request = Encoding.ASCII.GetBytes("c:server_port")
                stream.WriteByte(CByte(request.Length)) : stream.Write(request, 0, request.Length) : stream.Write(New Byte(3) {}, 0, 4)
                Dim header = ReadExact(stream, 5)
                If header(0) <> 0 OrElse SizeOfBody(header, 1) <> 2 Then Throw New InvalidDataException("大厅返回的游戏端口无效")
                Dim body = ReadExact(stream, 2), result = CInt(body(0)) * 256 + body(1)
                If result = 0 Then Throw New InvalidDataException("房主尚未开放局域网游戏")
                Return result
            End Using
        End Using
    End Function
    Private Sub AcceptControl()
        Try
            While Not StopToken.IsCancellationRequested
                Dim client = Portal.AcceptTcpClient()
                Clients.TryAdd(client, 0)
                Task.Run(Sub() ServeControl(client))
            End While
        Catch ex As SocketException
        Catch ex As ObjectDisposedException
        End Try
    End Sub
    Private Sub ServeControl(client As TcpClient)
        Try
            Using client
                client.ReceiveTimeout = 15000 : client.SendTimeout = 5000
                Using stream = client.GetStream()
                    While Not StopToken.IsCancellationRequested
                        Dim nameLength = stream.ReadByte()
                        If nameLength < 0 Then Return
                        Dim name = Encoding.ASCII.GetString(ReadExact(stream, nameLength))
                        Dim size = SizeOfBody(ReadExact(stream, 4), 0)
                        If size > 65536 Then Return
                        Dim input = ReadExact(stream, size), body As Byte() = {}, status As Byte = 0
                        Select Case name
                            Case "c:server_port" : body = {CByte(GamePort >> 8), CByte(GamePort And 255)}
                            Case "c:ping" : body = input
                            Case "c:protocols" : body = Encoding.ASCII.GetBytes(String.Join(ChrW(0), {"c:ping", "c:protocols", "c:server_port", "c:player_ping", "c:player_profiles_list"}))
                            Case "c:player_ping"
                                Dim profile = JObject.Parse(Encoding.UTF8.GetString(input))
                                If String.IsNullOrWhiteSpace(CStr(profile("machine_id"))) Then status = 32
                            Case "c:player_profiles_list"
                                body = Encoding.UTF8.GetBytes(New JArray(New JObject From {{"name", "PCL Host"}, {"machine_id", MachineId}, {"vendor", "PCL Original Source"}, {"kind", "HOST"}}).ToString())
                            Case Else : status = 1
                        End Select
                        stream.WriteByte(status)
                        stream.Write({CByte((body.Length >> 24) And 255), CByte((body.Length >> 16) And 255), CByte((body.Length >> 8) And 255), CByte(body.Length And 255)}, 0, 4)
                        stream.Write(body, 0, body.Length)
                    End While
                End Using
            End Using
        Catch ex As IOException
        Catch ex As SocketException
        Catch ex As ObjectDisposedException
        Catch ex As Newtonsoft.Json.JsonException
            RememberDiagnostic("Control JSON: " & ex.Message)
        Catch ex As Exception
            RememberDiagnostic("Control: " & ex.ToString())
        Finally
            Dim ignored As Byte : Clients.TryRemove(client, ignored)
        End Try
    End Sub
    Private Shared Function ReadExact(stream As Stream, count As Integer) As Byte()
        If count < 0 OrElse count > 65536 Then Throw New InvalidDataException("Invalid lobby packet length")
        Dim result(count - 1) As Byte, offset = 0
        While offset < count
            Dim read = stream.Read(result, offset, count - offset)
            If read = 0 Then Throw New EndOfStreamException()
            offset += read
        End While
        Return result
    End Function
    Private Shared Function SizeOfBody(data As Byte(), offset As Integer) As Integer
        Dim value = CLng(data(offset)) * 16777216L + CInt(data(offset + 1)) * 65536 + CInt(data(offset + 2)) * 256 + data(offset + 3)
        If value > 65536 Then Throw New InvalidDataException("Invalid lobby packet length")
        Return CInt(value)
    End Function
    Private Sub MonitorEngine()
        Task.Run(Sub()
                     While Not StopToken.Token.WaitHandle.WaitOne(1000)
                         SyncLock Gate
                             If Disposed Then Return
                             If Core.HasExited Then
                                 RaiseEvent Failed("EasyTier 引擎已退出，请重新连接")
                                 Return
                             End If
                         End SyncLock
                     End While
                 End Sub)
    End Sub
    Public Sub Dispose() Implements IDisposable.Dispose
        SyncLock Gate
            If Disposed Then Return
            Disposed = True : StopToken.Cancel()
            If Portal IsNot Nothing Then Portal.Stop()
            For Each client In Clients.Keys : client.Close() : Next
            If Core IsNot Nothing Then
                Try
                    If Not Core.HasExited Then Core.Kill()
                Catch ex As InvalidOperationException
                End Try
            End If
        End SyncLock
    End Sub
End Class
