' Offline by default. --verify downloads the pinned package and invokes only
' "frpc verify -c <template>" on fictitious values. Never connects to a node.
Public Module Paths
    Public ReadOnly Base As String = AppDomain.CurrentDomain.BaseDirectory
End Module

Public Module WorkerChecks
    Private Function InvokePrivate(name As String, ParamArray values As Object()) As Object
        Return GetType(LoliaWorker).GetMethod(name, Reflection.BindingFlags.NonPublic Or Reflection.BindingFlags.Static).Invoke(Nothing, values)
    End Function

    Private Sub Check(condition As Boolean, label As String)
        If Not condition Then Throw New Exception(label)
        Console.WriteLine("PASS " & label)
    End Sub

    Private Function Parse(line As String) As String
        Return CStr(InvokePrivate("ParseEvent", "INFO <client/control.go:194> [fixture] " & line, "fixture", 25570))
    End Function

    Public Sub Main(args As String())
        If args.Contains("--job-child") Then
            Thread.Sleep(10000)
            Return
        End If
        Check(Parse("成功启动隧道") = "online", "Proxy confirmation")
        Check(Parse("您可通过 game.example.org:25570 访问您的服务") = "address=game.example.org:25570", "TCP address")
        Check(Parse("您可通过 [2001:db8::1]:25570 访问您的服务") = "address=[2001:db8::1]:25570", "IPv6 address")
        Check(Parse("您可通过 game.example.org:25571 访问您的服务") Is Nothing, "Unexpected port rejected")
        Check(Parse("您可通过 abc@example.org:25570 访问您的服务") Is Nothing, "Credential-shaped text rejected")
        Check(Parse("启动失败: sensitive error") = "failed", "Forward only the failure code")
        Dim connection As New LoliaWorker.ConnectionState()
        Check(connection.Accept(Parse("尝试连接到服务器...")) Is Nothing AndAlso
              connection.Accept(Parse("成功启动隧道")) = "online" AndAlso connection.WaitMilliseconds() = Timeout.Infinite, "Initial connection")
        Check(connection.Accept(Parse("尝试连接到服务器...")) = "reconnecting" AndAlso
              connection.Accept(Parse("连接服务器错误: private")) Is Nothing AndAlso
              connection.Accept(Parse("您可通过 game.example.org:25570 访问您的服务")) Is Nothing AndAlso
              connection.WaitMilliseconds() > 0, "Bounded reconnect hides stale addresses")
        Check(connection.Accept(Parse("成功启动隧道")) = "online" AndAlso connection.WaitMilliseconds() = Timeout.Infinite, "Reconnect succeeds")
        For Each failure In {Parse("登录服务器失败: private"), Parse("启动失败: private"), "exited"}
            Try
                connection.Accept(failure)
                Throw New Exception("Expected terminal failure")
            Catch ex As IOException
                Check(Not ex.Message.Contains("private"), "Terminal failure")
            End Try
        Next
        Dim toml = String.Join(vbLf, {
            "serverAddr = 'node.example.invalid'", "serverPort = 7000", "user = 'tester'",
            "auth.method = 'token'", "auth.token = 'dummy-only'", "metadatas.token = 'dummy-metadata'",
            "transport.tls.enable = true", "transport.protocol = 'tcp'", "log.to = './untrusted.log'",
            "[[proxies]]", "name = 'fixture'", "type = 'tcp'", "localIP = '127.0.0.1'",
            "localPort = 25565", "remotePort = 25570", "transport.useEncryption = true",
            "transport.useCompression = false"
        })
        Dim fake = LoliaTunnel.BuildConfig(toml, 25565, 25570)
        ' The dashboard's original FRPC template uses [metadatas] without [auth].
        Const name As String = "12345678abcdef0012345678abcdef00"
        Dim panel = String.Join(vbCrLf, {
            "serverAddr = 'node.example.invalid'", "serverPort = 7000", "user = '12345'",
            "[transport]", "protocol = 'tcp'", "[metadatas]", "token = 'dummy-metadata'",
            "[[proxies]]", "name = '" & name & "'", "type = 'tcp'", "localIP = '127.0.0.1'",
            "localPort = 25565", "remotePort = 25570", "[proxies.transport]",
            "bandwidthLimit = '10MB'", "bandwidthLimitMode = 'server'"
        })
        Dim panelJson = LoliaTunnel.BuildConfig(panel, 25565, 25570)
        Dim parsed = JObject.Parse(panelJson)
        Check(CStr(InvokePrivate("ValidateConfig", panelJson, 25570)) = name AndAlso
              parsed("auth") Is Nothing AndAlso CStr(parsed("user")) = "12345" AndAlso
              CStr(parsed("metadatas")("token")) = "dummy-metadata" AndAlso
              CBool(parsed("transport")("tls")("enable")), "Metadata-only panel configuration")
        Dim settings = parsed("proxies")(0)("transport")
        Check(CStr(settings("bandwidthLimit")) = "10MB" AndAlso CStr(settings("bandwidthLimitMode")) = "server", "Panel rate limit preserved")
        Dim legacy = JObject.Parse(LoliaTunnel.BuildConfig(toml.Replace("metadatas.token = 'dummy-metadata'", ""), 25565, 25570))
        Check(CStr(legacy("auth")("token")) = "dummy-only" AndAlso legacy("metadatas") Is Nothing, "Legacy token only")
        Check(CStr(JObject.Parse(fake)("auth")("token")) = "dummy-only" AndAlso
              CStr(JObject.Parse(fake)("metadatas")("token")) = "dummy-metadata", "Separate token fields")
        For Each bad In {toml.Replace("25565", "25566"), toml.Replace("25570", "25571"),
                         panel.Replace("dummy-metadata", "   "), panel.Replace("token = 'dummy-metadata'", ""),
                         panel.Replace("10MB", "invalid"), panel.Replace("'server'", "'other'"),
                         panel & vbLf & "proxyProtocolVersion = 'v2'",
                         toml.Replace("127.0.0.1", "192.168.1.2"), toml.Replace("type = 'tcp'", "type = 'udp'"),
                         toml & vbLf & "[[proxies]]", toml & vbLf & "name = 'second'",
                         toml.Replace("dummy-only", "{{ .Envs.DUMMY }}"), toml.Replace("tls.enable = true", "tls.enable = false")}
            Dim rejected As Boolean = False
            Try
                LoliaTunnel.BuildConfig(bad, 25565, 25570)
            Catch ex As InvalidDataException
                rejected = ex.InnerException Is Nothing AndAlso Not ex.Message.Contains("dummy")
            End Try
            Check(rejected, "Rejected incompatible or mismatched tunnel without exposing settings")
        Next
        Check(CStr(InvokePrivate("ValidateConfig", fake, 25570)) = "fixture" AndAlso Not fake.Contains("untrusted.log"), "Panel configuration reconstructed")
        For Each bad In {fake.Replace("127.0.0.1", "0.0.0.0"), fake.Replace("tcp", "udp"), fake.Replace("console", "file"), fake.Replace("fixture", "{{ .Envs.TEST }}")}
            Dim rejected As Boolean = False
            Try
                InvokePrivate("ValidateConfig", bad, 25570)
            Catch ex As Reflection.TargetInvocationException
                rejected = TypeOf ex.InnerException Is InvalidDataException AndAlso Not ex.InnerException.Message.Contains("dummy-only")
            End Try
            Check(rejected, "Invalid client config rejected")
        Next
        Using current = Process.GetCurrentProcess(), child = Process.Start(New ProcessStartInfo(current.MainModule.FileName, "--job-child") With {.UseShellExecute = False, .CreateNoWindow = True})
            Using job = DirectCast(InvokePrivate("CreateWorkerJob"), Microsoft.Win32.SafeHandles.SafeFileHandle)
                Check(CBool(InvokePrivate("AssignProcessToJobObject", job, child.Handle)), "Private process job")
            End Using
            Check(child.WaitForExit(3000), "Job closure terminated the test child")
        End Using
        If Not args.Contains("--verify") Then Return
        Dim executable = CStr(InvokePrivate("EnsureClient", CancellationToken.None))
        Dim templatePath = Path.Combine(Path.GetDirectoryName(executable), Guid.NewGuid().ToString("N") & ".json")
        Try
            Using binary = File.OpenRead(executable), template = DirectCast(InvokePrivate("OpenTemplate", templatePath), FileStream)
                Dim info = DirectCast(InvokePrivate("WorkerInfo", executable, templatePath, fake), ProcessStartInfo)
                Check(Not info.Arguments.Contains("dummy-only") AndAlso Not Environment.GetEnvironmentVariables().Contains("JIMMCL_FRP_CFG"), "Scoped configuration")
                Using reader As New StreamReader(File.Open(templatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    Check(reader.ReadToEnd() = "{{ .Envs.JIMMCL_FRP_CFG }}", "Template contains no credential")
                End Using
                Dim locked As Boolean = False
                Try
                    File.WriteAllText(templatePath, "")
                Catch ex As IOException
                    locked = True
                End Try
                Check(locked, "Locked template")
                For Each sample In {fake, panelJson}
                    info = DirectCast(InvokePrivate("WorkerInfo", executable, templatePath, sample), ProcessStartInfo)
                    info.Arguments = "verify " & info.Arguments
                    Using worker = Process.Start(info)
                        Dim output = worker.StandardOutput.ReadToEnd()
                        Check(worker.WaitForExit(5000) AndAlso worker.ExitCode = 0 AndAlso output.Contains("syntax is ok"), "Official frpc verified synthetic settings")
                    End Using
                Next
            End Using
        Finally
            File.Delete(templatePath)
        End Try
    End Sub
End Module
