Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.RegularExpressions
Imports System.Threading
Imports Newtonsoft.Json.Linq

''' <summary>Install dedicated servers from Forge and NeoForge's own Maven repositories.</summary>
Public NotInheritable Class JimmForgeServer
    Private Sub New()
    End Sub

    Private Const ForgeMaven As String = "https://maven.minecraftforge.net/"
    Private Const NeoMaven As String = "https://maven.neoforged.net/releases/"
    Private Const NeoVersions As String = "https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/"
    Private Const Receipt As String = ".jimm-forge.json"
#If DESKTOP_PORT Then
    Private Shared ReadOnly ArgumentFile As String = If(OperatingSystem.IsWindows(), "win_args.txt", "unix_args.txt")
#Else
    Private Const ArgumentFile As String = "win_args.txt"
#End If
    Private Shared ReadOnly Client As New HttpClient(New HttpClientHandler With {
        .AllowAutoRedirect = False, .UseCookies = False
    }) With {.Timeout = TimeSpan.FromSeconds(90), .MaxResponseContentBufferSize = 32 * 1024 * 1024}

    Private Shared Function T(zh As String, en As String) As String
        Dim language = LauncherPresentation.CurrentLanguage()
        Return If(language = "en-US", en, LauncherPresentation.Translate(zh, language))
    End Function

    Private Shared Function Fetch(url As String, cancellation As CancellationToken) As Byte()
        Using response = Client.GetAsync(url, cancellation).GetAwaiter().GetResult()
            response.EnsureSuccessStatusCode()
            Return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        End Using
    End Function

    Private Shared Function ReadCatalog(url As String, cancellation As CancellationToken) As JObject
        Return JObject.Parse(Encoding.UTF8.GetString(Fetch(url, cancellation)))
    End Function

    Private Shared Function ForgeBuilds(cancellation As CancellationToken) As Dictionary(Of String, String)
        Dim promos = DirectCast(ReadCatalog("https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json", cancellation)("promos"), JObject)
        Dim result As New Dictionary(Of String, String)
        For Each promotion In promos.Properties()
            Dim entry = Regex.Match(promotion.Name, "\A(1\.(?:18|19|2[0-5])(?:\.\d+)?|2[6-9]\.\d+(?:\.\d+)?)-(recommended|latest)\z")
            If Not entry.Success OrElse Not Regex.IsMatch(CStr(promotion.Value), "\A\d+\.\d+\.\d+\z") Then Continue For
            Dim mc = entry.Groups(1).Value
            If entry.Groups(2).Value = "recommended" OrElse Not result.ContainsKey(mc) Then
                result(mc) = mc & "-" & CStr(promotion.Value)
            End If
        Next
        Return result
    End Function

    Private Shared Function NeoGameVersion(build As String) As String
        ' 1.20.1 used net.neoforged:forge, then 21.1.x corresponds to 1.21.1 and 26.3.0.x to 26.3.
        If Regex.IsMatch(build, "\A1\.20\.1-47\.1\.\d+\z") Then Return "1.20.1"
        Dim entry = Regex.Match(build, "\A(2[0-5]\.\d+|2[6-9]\.\d+\.\d+)\.\d+(?:-beta)?\z")
        If Not entry.Success Then Return Nothing
        Dim mc = entry.Groups(1).Value
        If mc.Count(Function(ch) ch = "."c) = 1 Then mc = "1." & mc
        Return If(mc.EndsWith(".0", StringComparison.Ordinal), mc.Substring(0, mc.Length - 2), mc)
    End Function

    Private Shared Function NeoBuilds(cancellation As CancellationToken) As Dictionary(Of String, String)
        Dim result As New Dictionary(Of String, String)
        For Each artifact In {"neoforge", "forge"}
            For Each token In ReadCatalog(NeoVersions & artifact, cancellation)("versions")
                Dim build = CStr(token)
                Dim mc = NeoGameVersion(build)
                If mc Is Nothing OrElse (mc = "1.20.1") <> (artifact = "forge") Then Continue For
                Dim previous As String = Nothing
                If result.TryGetValue(mc, previous) Then
                    Dim beta = build.EndsWith("-beta", StringComparison.Ordinal)
                    Dim oldBeta = previous.EndsWith("-beta", StringComparison.Ordinal)
                    If beta AndAlso Not oldBeta Then Continue For
                    If beta = oldBeta AndAlso New Version(build.Replace("1.20.1-", "").Split("-"c)(0)) <=
                        New Version(previous.Replace("1.20.1-", "").Split("-"c)(0)) Then Continue For
                End If
                result(mc) = build
            Next
        Next
        Return result
    End Function

    Private Shared Function Catalog(core As String, cancellation As CancellationToken) As Dictionary(Of String, String)
        Select Case core
            Case "NeoForge"
                Return NeoBuilds(cancellation)
            Case "Forge"
                Return ForgeBuilds(cancellation)
            Case Else
                Throw New ArgumentException(NameOf(core))
        End Select
    End Function

    Public Shared Function Versions(core As String) As List(Of String)
        Using timeout As New CancellationTokenSource(TimeSpan.FromSeconds(25))
            Return Catalog(core, timeout.Token).Keys.OrderByDescending(Function(mc) New Version(mc)).ToList()
        End Using
    End Function

    ' Build coordinates exclusively from validated versions, never by running a downloaded script.
    Private Shared Function Coordinate(core As String, version As String, build As String) As String
        If core = "Forge" AndAlso Regex.IsMatch(build, "\A\d+\.\d+(?:\.\d+)?-\d+\.\d+\.\d+\z") AndAlso
           build.StartsWith(version & "-", StringComparison.Ordinal) Then Return "net/minecraftforge/forge/" & build
        If core = "NeoForge" AndAlso Not String.IsNullOrEmpty(version) AndAlso NeoGameVersion(build) = version Then
            Return "net/neoforged/" & If(version = "1.20.1", "forge/", "neoforge/") & build
        End If
        Throw New InvalidDataException(T("服务端加载器版本与游戏版本不匹配。", "The server loader does not match the game version."))
    End Function

    Private Shared Function Digest(data As Byte()) As String
        Using hash = SHA256.Create()
            Return BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    Public Shared Sub Install(core As String, version As String, folder As String, javaExe As String,
                              progress As Action(Of String), cancellation As CancellationToken)
        Dim build As String = Nothing
        progress?.Invoke(T($"正在获取 {core} {version} 的安装信息……", $"Finding a build of {core} for {version}…"))
        If Not Catalog(core, cancellation).TryGetValue(version, build) Then Throw New InvalidOperationException(T($"{core} 暂不支持 Minecraft {version}。", $"{core} is unavailable for Minecraft {version}."))
        Dim coordinatePath = Coordinate(core, version, build)
        Dim artifact = If(core = "Forge" OrElse version = "1.20.1", "forge", "neoforge")
        Dim url = If(core = "Forge", ForgeMaven, NeoMaven) & coordinatePath & "/" & artifact & "-" & build & "-installer.jar"
        progress?.Invoke(T($"正在下载并校验 {core} {build} 安装器……", $"Downloading and verifying the {core} {build} installer…"))
        Dim expected = Encoding.ASCII.GetString(Fetch(url & ".sha256", cancellation)).Trim()
        Dim data = Fetch(url, cancellation)
        If Not String.Equals(Digest(data), expected, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException(T($"{core} 安装器 SHA-256 校验失败。", $"The {core} installer failed SHA-256 verification."))
        cancellation.ThrowIfCancellationRequested()
        Dim installer = "installer-" & Guid.NewGuid().ToString("N") & ".jar"
        Dim installerPath = Path.Combine(folder, installer)
        Try
            Using fileStream As New FileStream(installerPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read)
                fileStream.Write(data, 0, data.Length)
                fileStream.Flush()
                progress?.Invoke(T($"正在安装 {core} {build}……", $"Installing {core} {build}…"))
                RunInstaller(javaExe, folder, installer, progress, cancellation)
            End Using
        Finally
            File.Delete(installerPath)
        End Try
        cancellation.ThrowIfCancellationRequested()
        Dim argsPath = Path.Combine(folder, "libraries", coordinatePath, ArgumentFile)
        If Not File.Exists(argsPath) OrElse New FileInfo(argsPath).Length = 0 Then Throw New InvalidDataException(T($"{core} 安装器未生成启动参数。", $"The {core} installer did not generate launch arguments."))
        Dim info As New JObject From {{"build", build}, {"sha256", Digest(File.ReadAllBytes(argsPath))}}
        File.WriteAllText(Path.Combine(folder, Receipt), info.ToString(), New UTF8Encoding(False))
    End Sub

    Private Shared Sub RunInstaller(javaExe As String, folder As String, installer As String,
                                    progress As Action(Of String), cancellation As CancellationToken)
        Dim start As New ProcessStartInfo(javaExe, "-Djava.awt.headless=true -XX:ActiveProcessorCount=2 -jar " & installer & " --installServer") With {
            .UseShellExecute = False, .WorkingDirectory = folder, .CreateNoWindow = True,
            .RedirectStandardOutput = True, .RedirectStandardError = True
        }
        Using task As New Process With {.StartInfo = start}
            Dim lastLine As String = Nothing
            Dim onLine As DataReceivedEventHandler =
                Sub(sender, evt)
                    If Not String.IsNullOrWhiteSpace(evt.Data) Then Interlocked.Exchange(lastLine, evt.Data.Trim())
                End Sub
            AddHandler task.OutputDataReceived, onLine
            AddHandler task.ErrorDataReceived, onLine
            cancellation.ThrowIfCancellationRequested()
            task.Start()
            Try
                task.BeginOutputReadLine()
                task.BeginErrorReadLine()
                Dim watch = Stopwatch.StartNew()
                Dim reported As String = Nothing
                While Not task.WaitForExit(400)
                    cancellation.ThrowIfCancellationRequested()
                    If watch.Elapsed > TimeSpan.FromMinutes(20) Then Throw New TimeoutException(T("服务端安装超时。", "Server installation timed out."))
                    Dim line = Volatile.Read(lastLine)
                    If line IsNot Nothing AndAlso line <> reported Then
                        reported = line
                        If line.StartsWith("Downloading library from ", StringComparison.OrdinalIgnoreCase) Then
                            Dim name = line.Substring(line.LastIndexOf("/"c) + 1)
                            progress?.Invoke(T("正在下载 ", "Downloading ") & name)
                        ElseIf line.StartsWith("Extracted:", StringComparison.OrdinalIgnoreCase) Then
                            progress?.Invoke(T("正在解压服务端文件……", "Extracting server files…"))
                        ElseIf line.IndexOf("patch", StringComparison.OrdinalIgnoreCase) >= 0 OrElse line.StartsWith("load input zip", StringComparison.OrdinalIgnoreCase) Then
                            progress?.Invoke(T("正在应用服务端补丁……", "Applying server patches…"))
                        End If
                    End If
                End While
                task.WaitForExit()
                If task.ExitCode <> 0 Then Throw New InvalidOperationException(T($"服务端安装失败（{task.ExitCode}）：", $"Server installation failed ({task.ExitCode}). ") & lastLine)
            Finally
                If Not task.HasExited Then
                    Try
                        task.Kill()
                    Catch ex As InvalidOperationException
                        ' It already exited between HasExited and Kill.
                    End Try
                    task.WaitForExit(5000)
                End If
            End Try
        End Using
    End Sub

    Public Shared Function Arguments(core As String, version As String, folder As String) As String
        Dim info = JObject.Parse(File.ReadAllText(Path.Combine(folder, Receipt)))
        Dim relative = "libraries/" & Coordinate(core, version, CStr(info("build"))) & "/" & ArgumentFile
        If Digest(File.ReadAllBytes(Path.Combine(folder, relative))) <> CStr(info("sha256")) Then
            Throw New InvalidDataException(T($"{core} 启动参数文件与安装时不一致。", $"The {core} launch arguments have changed since installation."))
        End If
        Return "@" & relative & " nogui"
    End Function
End Class
