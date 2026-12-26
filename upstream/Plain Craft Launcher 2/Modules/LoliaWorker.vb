Imports Microsoft.Win32.SafeHandles
Imports System.Runtime.InteropServices
Imports System.Security.Cryptography
Imports System.Text.RegularExpressions

' Only the pinned, unmodified client is run. The panel token is never an argument.
Friend NotInheritable Class LoliaWorker
    Private Sub New()
    End Sub

    Private Const Version As String = "0.71.4"
    Private Const DownloadUrl As String = "https://github.com/Lolia-FRP/lolia-frp/releases/download/v" & Version & "/LoliaFrp_windows_amd64.zip"
    Private Const ArchiveHash As String = "0e7beb3fcd05931b312ba27690859c13fca0d9743ebc242564a58229cb1819e5"
    Private Const ClientHash As String = "54f4fe38ff263771257d03bd46fec69a2f5cfd6ac76666d025236576b6205067"
    Private Const EntryName As String = "frp_LoliaFRP-CLI " & Version & "_windows_amd64/frpc.exe"
    Private Const Template As String = "{{ .Envs.JIMMCL_FRP_CFG }}"
    Private Shared ReadOnly Download As New HttpClient With {.Timeout = TimeSpan.FromSeconds(75), .MaxResponseContentBufferSize = 14985888}
    Private Shared ReadOnly InstallGate As New SemaphoreSlim(1, 1)

    Private Shared Function ValidateConfig(configJson As String, remotePort As Integer) As String
        Try
            ' Full allow-list reconstruction takes place before this boundary.
            If String.IsNullOrWhiteSpace(configJson) OrElse configJson.Length > 24000 OrElse configJson.Contains("{{") Then Throw New InvalidDataException()
            Dim config = JObject.Parse(configJson)
            Dim proxies = DirectCast(config("proxies"), JArray)
            If proxies.Count <> 1 OrElse config("includes") IsNot Nothing OrElse config("visitors") IsNot Nothing OrElse
               config("webServer") IsNot Nothing OrElse config("store") IsNot Nothing OrElse CStr(config("log")("to")) <> "console" Then Throw New InvalidDataException()
            Dim proxy = proxies(0)
            Dim proxyName = CStr(proxy("name"))
            If String.IsNullOrWhiteSpace(proxyName) OrElse proxyName.Any(Function(c) Char.IsControl(c)) OrElse
               CStr(proxy("type")) <> "tcp" OrElse CStr(proxy("localIP")) <> "127.0.0.1" OrElse proxy("plugin") IsNot Nothing OrElse
               CInt(proxy("localPort")) < 1 OrElse CInt(proxy("localPort")) > 65535 OrElse remotePort < 1 OrElse
               remotePort > 65535 OrElse CInt(proxy("remotePort")) <> remotePort Then Throw New InvalidDataException()
            Return proxyName
        Catch
            Throw New InvalidDataException("Lolia 隧道配置不符合单个本机游戏端口的要求。")
        End Try
    End Function

    Public Shared Async Function RunAsync(configJson As String, remotePort As Integer, status As IProgress(Of String),
                                          cancellation As CancellationToken) As Task
        cancellation.ThrowIfCancellationRequested()
        If Not Environment.Is64BitOperatingSystem Then Throw New PlatformNotSupportedException("Lolia 联机需要 64 位 Windows。")
        Dim proxyName = ValidateConfig(configJson, remotePort)
        Dim executable As String
        Try
            executable = Await Task.Run(Function() EnsureClient(cancellation), cancellation).ConfigureAwait(False)
        Catch
            cancellation.ThrowIfCancellationRequested()
            Throw New IOException("Lolia 客户端下载或校验失败，请检查网络与启动器目录。")
        End Try
        Try
            Await Task.Run(Sub() MonitorClient(executable, configJson, proxyName, remotePort, status, cancellation), cancellation).ConfigureAwait(False)
        Catch ex As TimeoutException
            cancellation.ThrowIfCancellationRequested()
            Throw New TimeoutException("启动 Lolia 隧道超时，请检查节点和网络。")
        Catch
            cancellation.ThrowIfCancellationRequested()
            ' Never forward worker output, configuration, paths or inner exceptions to the launcher.
            Throw New IOException("Lolia 隧道启动失败或已断开，请检查节点、隧道状态和端口。")
        End Try
        cancellation.ThrowIfCancellationRequested()
    End Function

    Private Shared Function HashMatches(data As Stream, expected As String) As Boolean
        Using sha = SHA256.Create()
            Return String.Equals(BitConverter.ToString(sha.ComputeHash(data)).Replace("-", ""), expected, StringComparison.OrdinalIgnoreCase)
        End Using
    End Function

    Private Shared Function EnsureClient(token As CancellationToken) As String
        InstallGate.Wait(token)
        Try
#If DESKTOP_PORT Then
            Return DesktopAdapter.InstallLolia.Invoke(token).GetAwaiter().GetResult()
#Else
            Dim root = Path.Combine(Paths.Base, "JimmCL", "LoliaFRP", Version, "amd64")
            Dim executable = Path.Combine(root, "frpc.exe")
            If File.Exists(executable) Then
                Using cached = File.OpenRead(executable)
                    If cached.Length = 18599936 AndAlso HashMatches(cached, ClientHash) Then Return executable
                End Using
            End If
            Directory.CreateDirectory(root)
            Using reply = Download.GetAsync(DownloadUrl, token).GetAwaiter().GetResult()
                reply.EnsureSuccessStatusCode()
                Dim data = reply.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
                Using input As New MemoryStream(data, False)
                    If data.Length <> 14985888 OrElse Not HashMatches(input, ArchiveHash) Then Throw New InvalidDataException()
                    input.Position = 0
                    Using archive As New ZipArchive(input, ZipArchiveMode.Read)
                        Dim entry = archive.GetEntry(EntryName)
                        If entry Is Nothing OrElse entry.Length <> 18599936 Then Throw New InvalidDataException()
                        Dim staged = executable & "." & Guid.NewGuid().ToString("N") & ".tmp"
                        Try
                            Using source = entry.Open(), target As New FileStream(staged, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)
                                source.CopyToAsync(target, 81920, token).GetAwaiter().GetResult()
                                target.Position = 0
                                If Not HashMatches(target, ClientHash) Then Throw New InvalidDataException()
                            End Using
                            token.ThrowIfCancellationRequested()
                            If File.Exists(executable) Then
                                File.Replace(staged, executable, Nothing)
                            Else
                                File.Move(staged, executable)
                            End If
                        Finally
                            File.Delete(staged)
                        End Try
                    End Using
                End Using
            End Using
            Return executable
#End If
        Finally
            InstallGate.Release()
        End Try
    End Function

    ' The CLI reads -c twice (INI detection, then parsing). Its Go template
    ' expands once in the child process. Keep this exact template locked through exit.
    Private Shared Function OpenTemplate(pathName As String) As FileStream
        Dim stream As New FileStream(pathName, FileMode.CreateNew, FileAccess.Write, FileShare.Read)
        Try
            Dim bytes = Encoding.ASCII.GetBytes(Template)
            stream.Write(bytes, 0, bytes.Length)
            stream.Flush(True)
            Return stream
        Catch
            stream.Dispose()
            Throw
        End Try
    End Function

    Private Shared Function WorkerInfo(executable As String, templatePath As String, configJson As String) As ProcessStartInfo
        Dim info As New ProcessStartInfo(executable, "-c " & Path.GetFileName(templatePath)) With {
            .WorkingDirectory = Path.GetDirectoryName(executable), .CreateNoWindow = True, .UseShellExecute = False,
            .RedirectStandardOutput = True, .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8, .StandardErrorEncoding = Encoding.UTF8
        }
        info.EnvironmentVariables.Clear()
        For Each key In {"SystemRoot", "WINDIR", "PROGRAMDATA", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA"}
            Dim value = Environment.GetEnvironmentVariable(key)
            If Not String.IsNullOrEmpty(value) Then info.EnvironmentVariables(key) = value
        Next
        info.EnvironmentVariables("JIMMCL_FRP_CFG") = configJson
        Return info
    End Function

    Private Shared Function ParseEvent(line As String, proxyName As String, remotePort As Integer) As String
        If String.IsNullOrEmpty(line) OrElse line.Length > 4096 Then Return Nothing
        Dim marker = "[" & proxyName & "] "
        If line.EndsWith(marker & "成功启动隧道", StringComparison.Ordinal) Then Return "online"
        If line.Contains(marker & "启动失败:") OrElse line.Contains("登录服务器失败:") Then Return "failed"
        If line.EndsWith("尝试连接到服务器...", StringComparison.Ordinal) OrElse line.Contains("连接服务器错误:") Then Return "connecting"
        Dim prefix = marker & "您可通过 "
        Const suffix As String = " 访问您的服务"
        Dim start = line.IndexOf(prefix, StringComparison.Ordinal)
        If start < 0 OrElse Not line.EndsWith(suffix, StringComparison.Ordinal) Then Return Nothing
        start += prefix.Length
        Dim length = line.Length - suffix.Length - start
        If length < 3 OrElse length > 260 Then Return Nothing
        Dim address = line.Substring(start, length)
        Dim sep = address.LastIndexOf(":"c)
        If sep <= 0 OrElse address.Substring(sep + 1) <> remotePort.ToString(Globalization.CultureInfo.InvariantCulture) Then Return Nothing
        Dim host = address.Substring(0, sep)
        Dim ip As IPAddress = Nothing
        If host.Contains(":") Then
            If Not Regex.IsMatch(host, "\A(?:\[[0-9a-fA-F:.]+\]|[0-9a-fA-F:.]+)\z") OrElse
                Not IPAddress.TryParse(host.Trim("["c, "]"c), ip) Then Return Nothing
            host = "[" & ip.ToString() & "]"
        ElseIf host.Length > 253 OrElse Not Regex.IsMatch(host, "\A[A-Za-z0-9.-]+\z") Then
            Return Nothing
        ElseIf Regex.IsMatch(host, "\A[0-9.]+\z") Then
            If Not IPAddress.TryParse(host, ip) OrElse ip.ToString() <> host Then Return Nothing
        ElseIf host.Split("."c).Any(Function(label) label.Length < 1 OrElse label.Length > 63 OrElse
                                       label.StartsWith("-") OrElse label.EndsWith("-")) Then
            Return Nothing
        End If
        Return "address=" & host & ":" & remotePort
    End Function

    ' frpc retries transient failures after a successful login. A new attempt
    ' during the same outage must not extend the reconnect deadline.
    Friend NotInheritable Class ConnectionState
        Private ready As Boolean
        Private ReadOnly watch As Stopwatch = Stopwatch.StartNew()

        Public Function WaitMilliseconds() As Integer
            If ready Then Return Timeout.Infinite
            Dim remaining = 45000L - watch.ElapsedMilliseconds
            If remaining <= 0 Then Throw New TimeoutException()
            Return CInt(remaining)
        End Function

        Public Function Accept(value As String) As String
            Select Case value
                Case "failed", "exited"
                    Throw New IOException()
                Case "connecting"
                    If Not ready Then Return Nothing
                    ready = False
                    watch.Restart()
                    Return "reconnecting"
                Case "online"
                    ready = True
            End Select
            Return If(ready, value, Nothing)
        End Function
    End Class

    Private Shared Sub MonitorClient(executable As String, configJson As String, proxyName As String, remotePort As Integer,
                                     status As IProgress(Of String), token As CancellationToken)
        Dim templatePath = Path.Combine(Path.GetDirectoryName(executable), Guid.NewGuid().ToString("N") & ".json")
        Try
            Using binary = File.OpenRead(executable), config = OpenTemplate(templatePath), job = CreateWorkerJob(),
                  worker As New Process With {.StartInfo = WorkerInfo(executable, templatePath, configJson), .EnableRaisingEvents = True},
                  events As New System.Collections.Concurrent.BlockingCollection(Of String)(16)
#If DESKTOP_PORT Then
                If Not HashMatches(binary, DesktopAdapter.LoliaDigest.Invoke()) Then Throw New InvalidDataException()
#Else
                If Not HashMatches(binary, ClientHash) Then Throw New InvalidDataException()
#End If
                Dim publish As Action(Of String) =
                    Sub(value)
                        If value Is Nothing Then Return
                        Try
                            events.TryAdd(value)
                        Catch ex As ObjectDisposedException
                            ' A final stream callback may arrive after cancellation.
                        End Try
                    End Sub
                Dim handleLine As DataReceivedEventHandler = Sub(sender, e) publish(ParseEvent(e.Data, proxyName, remotePort))
                AddHandler worker.OutputDataReceived, handleLine
                AddHandler worker.ErrorDataReceived, handleLine
                AddHandler worker.Exited, Sub(sender, e) publish("exited")
                token.ThrowIfCancellationRequested()
                If Not worker.Start() Then Throw New IOException()
                Try
                    worker.StartInfo.EnvironmentVariables.Remove("JIMMCL_FRP_CFG")
                    If job IsNot Nothing AndAlso Not AssignProcessToJobObject(job, worker.Handle) Then Throw New IOException()
                    worker.BeginOutputReadLine()
                    worker.BeginErrorReadLine()
                    Dim connection As New ConnectionState()
                    Do
                        Dim value As String = Nothing
                        If Not events.TryTake(value, connection.WaitMilliseconds(), token) Then Throw New TimeoutException()
                        If worker.HasExited Then Throw New IOException()
                        Dim update = connection.Accept(value)
                        If update IsNot Nothing Then status?.Report(update)
                    Loop
                Finally
                    If Not worker.HasExited Then
                        Try
                            worker.Kill()
                        Catch ex As InvalidOperationException
                        End Try
                    End If
                    worker.WaitForExit(2000)
                End Try
            End Using
        Finally
            File.Delete(templatePath)
        End Try
    End Sub

    ' The job is owned by this launcher, never by a global frpc process name.
    ' Closing its last handle also terminates the child on unexpected app exit.
    <StructLayout(LayoutKind.Sequential)>
    Private Structure JobLimits
        Public ProcessTime, JobTime As Long
        Public Flags As UInteger
        Public MinWorkingSet, MaxWorkingSet As UIntPtr
        Public ActiveProcesses As UInteger
        Public Affinity As UIntPtr
        Public PriorityClass, SchedulingClass As UInteger
        Public ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes As ULong
        Public ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory As UIntPtr
    End Structure

    <DllImport("kernel32.dll", EntryPoint:="CreateJobObjectW", CharSet:=CharSet.Unicode)>
    Private Shared Function CreateJobObject(attributes As IntPtr, name As String) As SafeFileHandle
    End Function
    <DllImport("kernel32.dll")>
    Private Shared Function SetInformationJobObject(job As SafeFileHandle, kind As Integer, ByRef limits As JobLimits, size As Integer) As Boolean
    End Function
    <DllImport("kernel32.dll")>
    Private Shared Function AssignProcessToJobObject(job As SafeFileHandle, processHandle As IntPtr) As Boolean
    End Function

    Private Shared Function CreateWorkerJob() As SafeFileHandle
#If DESKTOP_PORT Then
        If Not OperatingSystem.IsWindows() Then Return Nothing
#End If
        Dim job = CreateJobObject(IntPtr.Zero, Nothing)
        Const ExtendedLimitInformation = 9
        Const KillOnJobClose As UInteger = &H2000UI
        Dim limits As New JobLimits With {.Flags = KillOnJobClose}
        If job.IsInvalid OrElse Not SetInformationJobObject(job, ExtendedLimitInformation, limits, Marshal.SizeOf(limits)) Then
            job.Dispose()
            Throw New IOException()
        End If
        Return job
    End Function
End Class
