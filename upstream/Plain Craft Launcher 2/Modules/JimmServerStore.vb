Imports System.IO.Compression
Imports System.Net.Http
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text.RegularExpressions
Imports System.Threading
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>One local Java server per directory. Never use a display name or imported path as a workspace.</summary>
Public NotInheritable Class JimmServerStore
    ''' <summary>Raised on the process waiter after the server has exited and all session locks are released.</summary>
    Public Event ServerEnded(id As String)
    Public Shared Property PreferredPluginServerId As String
    Public Shared Event PluginInstalled()

    Public Shared Sub NotifyPluginInstalled()
        RaiseEvent PluginInstalled()
    End Sub

    Public Class Profile
        Public Property Id As String
        Public Property Name As String
        Public Property Core As String = "Vanilla"
        Public Property Version As String
        Public Property Port As Integer = 25565
        Public Property MemoryMb As Integer = 2048
        Public Property MaxPlayers As Integer = 20
        Public Property Motd As String = "A Minecraft Server"
        Public Property GameMode As String = "survival"
        Public Property Difficulty As String = "normal"
        Public Property Pvp As Boolean = True
        Public Property Whitelist As Boolean
        Public Property OnlineMode As Boolean = True
        Public Property LevelName As String = "world"
        Public Property ResourcePack As String = ""
        Public Property ResourcePackSha1 As String = ""
        Public Property RequireResourcePack As Boolean
        Public Property ViewDistance As Integer = 10
        Public Property SimulationDistance As Integer = 10
        Public Property SpawnProtection As Integer = 16
        Public Property AllowFlight As Boolean
        Public Property UseLolia As Boolean = False
        Public Property LastStartedUtc As DateTime?
        <JsonIgnore> Public Property CustomJar As String
        Public Property JavaMajor As Integer
        Public Property JarSha256 As String
    End Class

    Private Const Catalog As String = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json"
    Private Const FabricApi As String = "https://meta.fabricmc.net/v2/versions/"
    Private Const PaperApi As String = "https://fill.papermc.io/v3/projects/paper"
    Private Const ProfileFile As String = "jimmcl-server.json"
    Private Shared ReadOnly Utf8 As New UTF8Encoding(False)
    Private Shared ReadOnly Client As HttpClient = CreateClient()
    Private Shared ReadOnly RuntimeGate As New SemaphoreSlim(1, 1)
    Private ReadOnly Root As String
    Private ReadOnly Sessions As New ConcurrentDictionary(Of String, Session)
    Private ReadOnly CatalogGate As New Object
    Private CatalogData As JObject
    Private CatalogTime As DateTime

    Public Shared ReadOnly Property DefaultRoot As String
        Get
            Return Path.Combine(DesktopAdapter.Data, "Servers")
        End Get
    End Property

    Public Sub New(root As String)
        If String.IsNullOrWhiteSpace(root) Then Throw New ArgumentNullException(NameOf(root))
        Me.Root = Path.GetFullPath(root)
    End Sub

    Private Shared Function T(message As String) As String
        Return LauncherPresentation.Translate(message, LauncherPresentation.CurrentLanguage())
    End Function

    Private Shared Function CreateClient() As HttpClient
        Dim result As New HttpClient(New HttpClientHandler With {.AllowAutoRedirect = False, .UseCookies = False}) With {
            .Timeout = TimeSpan.FromSeconds(90), .MaxResponseContentBufferSize = 16 * 1024 * 1024}
        result.DefaultRequestHeaders.UserAgent.ParseAdd("JimmCL/" & JimmBranding.ProductVersion & " (" & JimmBranding.RepositoryUrl & ")")
        Return result
    End Function

    Private Shared Function RequestBytes(address As String, cancel As CancellationToken) As Byte()
        Using response = Client.GetAsync(address, cancel).GetAwaiter().GetResult()
            response.EnsureSuccessStatusCode()
            Return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        End Using
    End Function

    Private Shared Function RequestJson(address As String, cancel As CancellationToken) As JToken
        Return JToken.Parse(Utf8.GetString(RequestBytes(address, cancel)))
    End Function

    Private Function Releases(cancel As CancellationToken) As List(Of JObject)
        Dim snapshot As JObject
        SyncLock CatalogGate
            If CatalogData Is Nothing OrElse DateTime.UtcNow.Subtract(CatalogTime).TotalMinutes >= 15 Then
                CatalogData = DirectCast(RequestJson(Catalog, cancel), JObject)
                CatalogTime = DateTime.UtcNow
            End If
            snapshot = CatalogData
        End SyncLock
        Return snapshot("versions").OfType(Of JObject)().Where(Function(v) CStr(v("type")) = "release" AndAlso
            Regex.IsMatch(CStr(v("id")), "^\d+\.\d+(?:\.\d+)?$") AndAlso New System.Version(CStr(v("id"))) >= New System.Version(1, 8)).ToList()
    End Function

    Public Function Versions(core As String) As List(Of String)
        Dim available As IEnumerable(Of String) = Releases(CancellationToken.None).Select(Function(r) CStr(r("id")))
        Select Case core
            Case "Fabric"
                Dim supported = RequestJson(FabricApi & "game/intermediary", CancellationToken.None).Select(Function(v) CStr(v("version")))
                available = available.Intersect(supported)
            Case "Paper"
                available = available.Intersect(StablePaperVersions()).
                    Where(Function(v) New System.Version(v) >= New System.Version(1, 17))
            Case "Forge", "NeoForge"
                available = available.Intersect(JimmForgeServer.Versions(core))
            Case "Vanilla", "Custom"
            Case Else
                Throw New ArgumentException(T("不支持此服务器核心。"))
        End Select
        Return available.ToList()
    End Function

    ' The plain list includes snapshots and alpha-only releases. Ask for one stable build
    ' per MC version in a single request rather than making one call per version.
    Private Shared Function StablePaperVersions() As List(Of String)
        Const query As String = "query Stable($cursor:String){project(key:""paper""){versions(first:100,after:$cursor,orderBy:{direction:DESC}){" &
            "pageInfo{hasNextPage endCursor} edges{node{key builds(filterBy:{channels:[STABLE]},first:1){edges{node{number}}}}}}}}"
        Dim cursor As String = Nothing
        Dim versions As New List(Of String)
        Do
            Dim payload = JsonConvert.SerializeObject(New With {.query = query, .variables = New With {.cursor = cursor}})
            Using content As New StringContent(payload, Utf8, "application/json"),
                  response = Client.PostAsync("https://fill.papermc.io/graphql", content).GetAwaiter().GetResult()
                response.EnsureSuccessStatusCode()
                Dim reply = JObject.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult())
                Dim page = reply.SelectToken("data.project.versions")
                If page Is Nothing OrElse reply("errors") IsNot Nothing Then Throw New InvalidDataException(T("无法读取 Paper 稳定版列表。"))
                For Each edge In page("edges")
                    Dim row = edge("node")
                    If row("builds")("edges").Any() Then versions.Add(CStr(row("key")))
                Next
                If Not CBool(page("pageInfo")("hasNextPage")) Then Exit Do
                Dim nextCursor = CStr(page("pageInfo")("endCursor"))
                If String.IsNullOrEmpty(nextCursor) OrElse nextCursor = cursor Then Throw New InvalidDataException(T("无法读取 Paper 稳定版列表。"))
                cursor = nextCursor
            End Using
        Loop
        Return versions
    End Function

    Private Shared Function ValidateId(item As Profile) As String
        If item Is Nothing OrElse Not Regex.IsMatch(If(item.Id, ""), "\A[a-f0-9]{32}\z") Then Throw New InvalidDataException(T("服务器编号无效。"))
        Return item.Id
    End Function

    Public Function Folder(item As Profile) As String
        Dim result = Path.Combine(Root, ValidateId(item))
        If Directory.Exists(result) AndAlso (File.GetAttributes(result) And FileAttributes.ReparsePoint) <> 0 Then Throw New IOException(T("服务器目录不能是链接。"))
        Return result
    End Function

    Private Shared Sub Validate(item As Profile)
        If String.IsNullOrWhiteSpace(item.Name) OrElse item.Name.Length > 80 OrElse item.Name.Any(Function(c) Char.IsControl(c)) Then Throw New ArgumentException(T("请输入有效的服务器名称。"))
        If Not Regex.IsMatch(If(item.Version, ""), "\A\d+\.\d+(?:\.\d+)?\z") OrElse
            Not {"Vanilla", "Fabric", "Paper", "Custom", "Forge", "NeoForge"}.Contains(item.Core) Then Throw New ArgumentException(T("请选择服务器核心和游戏版本。"))
        If item.Port < 1 OrElse item.Port > 65535 Then Throw New ArgumentException(T("端口范围为 1 至 65535。"))
        If item.MemoryMb < 512 OrElse item.MemoryMb > 1048576 Then Throw New ArgumentException(T("内存至少需要 512 MB。"))
        If item.MaxPlayers < 1 OrElse item.MaxPlayers > 10000 Then Throw New ArgumentException(T("人数上限范围为 1 至 10000。"))
        If Not {"survival", "creative", "adventure", "spectator"}.Contains(item.GameMode) OrElse
            Not {"peaceful", "easy", "normal", "hard"}.Contains(item.Difficulty) Then Throw New ArgumentException(T("请选择有效的游戏模式和难度。"))
        If item.Motd Is Nothing OrElse item.Motd.Length > 256 OrElse item.Motd.Any(Function(c) Char.IsControl(c)) Then Throw New ArgumentException(T("服务器描述需要是单行文本，最多 256 个字符。"))
    End Sub

    Private Function ReadProfile(item As Profile) As Profile
        Dim folderPath = Folder(item)
        Dim loaded = JsonConvert.DeserializeObject(Of Profile)(File.ReadAllText(Path.Combine(folderPath, ProfileFile), Utf8))
        If loaded Is Nothing OrElse loaded.Id <> item.Id Then Throw New InvalidDataException(T("服务器配置与目录不匹配。"))
        Validate(loaded)
        ' Imported and manually edited servers can predate the UI fields.
        ' Only read here. The game also updates this file when starting.
        ReadSettings(loaded, Path.Combine(folderPath, "server.properties"))
        Return loaded
    End Function

    Public Function ListServers() As List(Of Profile)
        Dim result As New List(Of Profile)
        If Not Directory.Exists(Root) Then Return result
        For Each folderPath In Directory.EnumerateDirectories(Root)
            Dim id = Path.GetFileName(folderPath)
            If Not Regex.IsMatch(id, "\A[a-f0-9]{32}\z") Then Continue For
            Try
                result.Add(ReadProfile(New Profile With {.Id = id}))
            Catch ex As Exception When TypeOf ex Is IO.IOException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidDataException
                ' An invalid profile must not hide the other worlds, and must not be rewritten.
                Trace.WriteLine("JimmCL server " & id & ": " & ex.Message)
            End Try
        Next
        Return result.OrderBy(Function(item) item.Name).ToList()
    End Function

    Public Function SupportsPlugins(item As Profile) As Boolean
        If item.Core <> "Paper" AndAlso item.Core <> "Custom" Then Return False
        Dim dir As New DirectoryInfo(Path.Combine(Folder(item), "plugins"))
        If Not dir.Exists Then Return item.Core = "Paper" AndAlso Not File.Exists(dir.FullName)
        Return (dir.Attributes And FileAttributes.ReparsePoint) = 0
    End Function

    Public Function PluginServers() As List(Of Profile)
        Return ListServers().Where(AddressOf SupportsPlugins).OrderByDescending(Function(p) p.LastStartedUtc).ToList()
    End Function

    Public Function PluginFolder(item As Profile) As String
        Dim actual = ReadProfile(item)
        If actual.Version <> item.Version OrElse actual.Core <> item.Core OrElse Not SupportsPlugins(actual) Then
            Throw New InvalidOperationException(T("服务器配置已更改，请重新选择。"))
        End If
        Dim dir = Directory.CreateDirectory(Path.Combine(Folder(actual), "plugins"))
        If (dir.Attributes And FileAttributes.ReparsePoint) <> 0 Then Throw New IOException(T("服务器目录不能是链接。"))
        Return dir.FullName
    End Function

    ' Only a confirmed start counts. Editing a profile or downloading elsewhere must not change the target.
    Public Function PluginDownloadFolder(ByRef serverName As String, Optional candidates As List(Of Profile) = Nothing,
                                         Optional preferredId As String = Nothing) As String
        serverName = Nothing
        Dim latest = If(candidates, PluginServers()).FirstOrDefault(Function(p) p.Id = preferredId OrElse p.LastStartedUtc.HasValue)
        If latest Is Nothing Then Return Nothing
        Dim folderPath = PluginFolder(latest)
        serverName = latest.Name
        Return folderPath
    End Function

    Private Shared Function Available(port As Integer) As Boolean
        Dim listener As New TcpListener(IPAddress.Loopback, port)
        Try
            listener.ExclusiveAddressUse = True
            listener.Start()
            Return True
        Catch ex As SocketException
            Return False
        Finally
            listener.Stop()
        End Try
    End Function

    Public Function FindAvailablePort(Optional first As Integer = 25565) As Integer
        Dim used As New HashSet(Of Integer)(ListServers().Select(Function(item) item.Port))
        For port = Math.Max(1, first) To 65535
            If Not used.Contains(port) AndAlso Available(port) Then Return port
        Next
        Throw New IOException(T("未找到可用端口。"))
    End Function

    Private Shared Sub CheckPort(port As Integer)
        If Not Available(port) Then Throw New IOException(T("端口已被占用，请更换端口。") & " (" & port & ")")
    End Sub

    Private Shared Sub WriteAtomic(target As String, contents As String)
        Dim temp = target & "." & Guid.NewGuid().ToString("N") & ".tmp"
        Try
            File.WriteAllText(temp, contents, Utf8)
            If File.Exists(target) Then
                File.Replace(temp, target, Nothing)
            Else
                File.Move(temp, target)
            End If
        Finally
            If File.Exists(temp) Then File.Delete(temp)
        End Try
    End Sub

    ' server.properties uses Java Properties escaping, including in older ISO-8859-1 releases.
    Private Shared Function EscapeMotd(text As String) As String
        Dim output As New StringBuilder()
        For Each c In text
            If AscW(c) > 126 OrElse c = "\"c OrElse c = " "c Then
                output.Append("\u").Append(AscW(c).ToString("x4"))
            Else
                output.Append(c)
            End If
        Next
        Return output.ToString()
    End Function

    Private Shared Sub ValidateSettings(item As Profile)
        Dim name = item.LevelName
        If String.IsNullOrWhiteSpace(name) OrElse name <> name.Trim() OrElse name.EndsWith(".") OrElse
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 OrElse name.IndexOfAny("/\:*?""<>|".ToCharArray()) >= 0 OrElse
            name.Any(Function(c) Char.IsControl(c)) Then Throw New ArgumentException(T("存档名称必须是单个文件夹名。"))
        If item.ViewDistance < 2 OrElse item.ViewDistance > 32 OrElse item.SimulationDistance < 2 OrElse item.SimulationDistance > 32 Then
            Throw New ArgumentException(T("视距和模拟距离须为 2 至 32 个区块。"))
        End If
        If item.SpawnProtection < 0 OrElse item.SpawnProtection > 33554432 Then Throw New ArgumentException(T("出生点保护范围无效。"))
        Dim address As Uri = Nothing
        If Not String.IsNullOrEmpty(item.ResourcePack) Then
            If Not Uri.TryCreate(item.ResourcePack, UriKind.Absolute, address) OrElse address.Scheme <> Uri.UriSchemeHttps OrElse
                String.IsNullOrEmpty(address.Host) OrElse address.UserInfo <> "" OrElse item.ResourcePack.Any(Function(c) Char.IsWhiteSpace(c) OrElse Char.IsControl(c)) Then
                Throw New ArgumentException(T("请填写有效的 HTTPS 资源包直链。"))
            End If
        ElseIf item.RequireResourcePack OrElse Not String.IsNullOrEmpty(item.ResourcePackSha1) Then
            Throw New ArgumentException(T("请先填写资源包地址。"))
        End If
        If Not String.IsNullOrEmpty(item.ResourcePackSha1) AndAlso Not Regex.IsMatch(item.ResourcePackSha1, "\A[0-9a-fA-F]{40}\z") Then
            Throw New ArgumentException(T("资源包 SHA-1 应为 40 位十六进制字符。"))
        End If
    End Sub

    Private Shared Function UnescapeSetting(value As String) As String
        Return Regex.Replace(value, "\\(?:u([0-9a-fA-F]{4})|(.))",
            Function(m As Match)
                If m.Groups(1).Success Then Return ChrW(Convert.ToInt32(m.Groups(1).Value, 16)).ToString()
                Select Case m.Groups(2).Value
                    Case "n" : Return vbLf
                    Case "r" : Return vbCr
                    Case "t" : Return vbTab
                    Case "f" : Return ChrW(12).ToString()
                    Case Else : Return m.Groups(2).Value
                End Select
            End Function)
    End Function

    ' Preserve the original physical lines of unknown keys, including comments
    ' and continued values. For known keys Java uses the last definition.
    Private Shared Iterator Function PropertyEntries(target As String) As IEnumerable(Of (Key As String, Value As String, Raw As String))
        If Not File.Exists(target) Then Return
        If (File.GetAttributes(target) And FileAttributes.ReparsePoint) <> 0 Then Throw New IOException(T("服务器目录不能是链接。"))
        Dim lines = File.ReadAllLines(target, Utf8)
        Dim whitespace = {" "c, ChrW(9), ChrW(12)}
        For i = 0 To lines.Length - 1
            Dim first = i
            Dim line = lines(i).TrimStart(whitespace)
            If line.Length = 0 OrElse line.StartsWith("#") OrElse line.StartsWith("!") Then
                Yield ("", "", lines(i))
                Continue For
            End If
            While i < lines.Length - 1 AndAlso (line.Length - line.TrimEnd("\"c).Length) Mod 2 = 1
                i += 1
                line = line.Substring(0, line.Length - 1) & lines(i).TrimStart(whitespace)
            End While
            Dim pair = Regex.Match(line, "^([\w-]+)(?:[ \t\f]*[=:][ \t\f]*|[ \t\f]+|$)(.*)$")
            Yield (pair.Groups(1).Value, pair.Groups(2).Value, String.Join(vbCrLf, lines, first, i - first + 1))
        Next
    End Function

    Private Shared Sub ReadSettings(item As Profile, target As String)
        For Each entry In PropertyEntries(target)
            Dim value = UnescapeSetting(entry.Value)
            Dim number As Integer
            Dim flag As Boolean
            Select Case entry.Key
                Case "level-name"
                    item.LevelName = If(value.Length = 0, "world", value)
                Case "resource-pack"
                    item.ResourcePack = value
                Case "resource-pack-sha1"
                    item.ResourcePackSha1 = value
                Case "require-resource-pack"
                    If Boolean.TryParse(value, flag) Then item.RequireResourcePack = flag
                Case "online-mode"
                    If Boolean.TryParse(value, flag) Then item.OnlineMode = flag
                Case "allow-flight"
                    If Boolean.TryParse(value, flag) Then item.AllowFlight = flag
                Case "view-distance"
                    If Integer.TryParse(value, number) Then item.ViewDistance = number
                Case "simulation-distance"
                    If Integer.TryParse(value, number) Then item.SimulationDistance = number
                Case "spawn-protection"
                    If Integer.TryParse(value, number) Then item.SpawnProtection = number
                Case "pvp"
                    If Boolean.TryParse(value, flag) Then item.Pvp = flag
                Case "white-list"
                    If Boolean.TryParse(value, flag) Then item.Whitelist = flag
                Case "motd"
                    item.Motd = value
                Case "max-players"
                    If Integer.TryParse(value, number) AndAlso number > 0 AndAlso number <= 10000 Then item.MaxPlayers = number
                Case "server-port"
                    If Integer.TryParse(value, number) AndAlso number > 0 AndAlso number < 65536 Then item.Port = number
                Case "gamemode", "difficulty"
                    Dim options = If(entry.Key = "gamemode", {"survival", "creative", "adventure", "spectator"}, {"peaceful", "easy", "normal", "hard"})
                    If Integer.TryParse(value, number) AndAlso number >= 0 AndAlso number < options.Length Then value = options(number)
                    If Not options.Contains(value) Then Continue For
                    If entry.Key = "gamemode" Then item.GameMode = value Else item.Difficulty = value
            End Select
        Next
    End Sub

    Private Shared Sub WriteSettings(item As Profile, folderPath As String)
        Dim properties As New Dictionary(Of String, String) From {
            {"server-ip", "127.0.0.1"}, {"server-port", item.Port.ToString()}, {"online-mode", item.OnlineMode.ToString().ToLowerInvariant()}, {"enable-status", "true"},
            {"max-players", item.MaxPlayers.ToString()}, {"gamemode", item.GameMode}, {"difficulty", item.Difficulty},
            {"motd", EscapeMotd(item.Motd)}, {"pvp", item.Pvp.ToString().ToLowerInvariant()},
            {"white-list", item.Whitelist.ToString().ToLowerInvariant()},
            {"level-name", EscapeMotd(item.LevelName)}, {"view-distance", item.ViewDistance.ToString()},
            {"simulation-distance", item.SimulationDistance.ToString()}, {"spawn-protection", item.SpawnProtection.ToString()},
            {"allow-flight", item.AllowFlight.ToString().ToLowerInvariant()},
            {"resource-pack", EscapeMotd(If(item.ResourcePack, ""))}, {"resource-pack-sha1", If(item.ResourcePackSha1, "")},
            {"require-resource-pack", item.RequireResourcePack.ToString().ToLowerInvariant()}}
        If New System.Version(item.Version) < New System.Version(1, 13) Then
            properties("gamemode") = Array.IndexOf({"survival", "creative", "adventure", "spectator"}, item.GameMode).ToString()
            properties("difficulty") = Array.IndexOf({"peaceful", "easy", "normal", "hard"}, item.Difficulty).ToString()
        End If
        Dim target = Path.Combine(folderPath, "server.properties")
        Dim lines As New List(Of String)
        For Each entry In PropertyEntries(target)
            If Not properties.ContainsKey(entry.Key) Then lines.Add(entry.Raw)
        Next
        lines.AddRange(properties.Select(Function(entry) entry.Key & "=" & entry.Value))
        WriteAtomic(target, String.Join(vbCrLf, lines) & vbCrLf)
        WriteProfile(item, folderPath)
    End Sub

    Private Shared Sub WriteProfile(item As Profile, folderPath As String)
        WriteAtomic(Path.Combine(folderPath, ProfileFile), JsonConvert.SerializeObject(item, Formatting.Indented))
    End Sub

    ' Keep an exclusive handle outside the world directory across start, saves and archiving.
    Private Function Lease(item As Profile) As FileStream
        Return New FileStream(Path.Combine(Root, "." & ValidateId(item) & ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)
    End Function

    Public Function LockForWorldChange(item As Profile) As IDisposable
        Dim guard = Lease(item)
        Try
            Dim active = ReadProfile(item)
            If active.Core <> item.Core OrElse active.Version <> item.Version OrElse Not String.Equals(active.LevelName, item.LevelName, StringComparison.Ordinal) Then
                Throw New InvalidOperationException(T("存档目录已更改，请重新打开服务器管理。"))
            End If
            Return guard
        Catch
            guard.Dispose()
            Throw
        End Try
    End Function

    Public Sub Save(item As Profile)
        Validate(item)
        ValidateSettings(item)
        Using guard = Lease(item)
            Dim original = ReadProfile(item)
            If original.Core <> item.Core OrElse original.Version <> item.Version Then Throw New InvalidOperationException(T("请为不同核心或版本新建服务器。"))
            If Not String.Equals(item.LevelName, original.LevelName, StringComparison.Ordinal) Then
                Throw New InvalidOperationException(T("存档目录已更改，请重新打开服务器管理。"))
            End If
            If item.Port <> original.Port Then CheckPort(item.Port)
            item.JavaMajor = original.JavaMajor
            item.JarSha256 = original.JarSha256
            item.LastStartedUtc = original.LastStartedUtc
            WriteSettings(item, Folder(item))
        End Using
    End Sub

    Public Function Archive(item As Profile) As String
        Using guard = Lease(item)
            ReadProfile(item)
            Dim dest = Path.Combine(Root, "Archive", item.Id)
            Directory.CreateDirectory(Path.GetDirectoryName(dest))
            Directory.Move(Folder(item), dest)
            Dim completed As Session = Nothing
            Sessions.TryRemove(item.Id, completed)
            Return dest
        End Using
    End Function

    Private Shared Function Sha256(path As String) As String
        Using stream = File.OpenRead(path), algorithm = Security.Cryptography.SHA256.Create()
            Return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    Private Shared Function TrustedDownload(address As String, ParamArray hosts As String()) As String
        Dim remote As New Uri(address, UriKind.Absolute)
        If remote.Scheme <> Uri.UriSchemeHttps OrElse Not remote.IsDefaultPort OrElse Not hosts.Contains(remote.Host) OrElse
            remote.UserInfo <> "" Then Throw New InvalidDataException(T("服务端下载地址无效。"))
        Return remote.AbsoluteUri
    End Function

    Private Function Metadata(version As String, cancel As CancellationToken) As JObject
        Dim entry = Releases(cancel).FirstOrDefault(Function(r) CStr(r("id")) = version)
        If entry Is Nothing Then Throw New InvalidDataException(T("没有找到对应的 Minecraft 正式版。"))
        Dim bytes = RequestBytes(TrustedDownload(CStr(entry("url")), "piston-meta.mojang.com", "launchermeta.mojang.com"), cancel)
        Using sha = SHA1.Create()
            Dim digest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "")
            If Not digest.Equals(CStr(entry("sha1")), StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException(T("Minecraft 版本清单校验失败。"))
        End Using
        Return JObject.Parse(Utf8.GetString(bytes))
    End Function

    Private Function EnsureJava(item As Profile, progress As Action(Of String), cancel As CancellationToken) As String
        Dim major = item.JavaMajor
        If major < 8 OrElse major > 99 Then Throw New InvalidDataException(T("Java 版本无效。"))
        progress?.Invoke(T("正在检查 Java 运行环境……"))
        RuntimeGate.Wait(cancel)
        Try
            Return DesktopAdapter.ResolveJava.Invoke(major, progress, cancel)
        Finally
            RuntimeGate.Release()
        End Try
    End Function

    Private Shared Function FabricJar(version As String, cancel As CancellationToken) As Byte()
        Dim loaders = RequestJson(FabricApi & "loader/" & version, cancel)
        Dim loader = loaders.Select(Function(v) v("loader")).FirstOrDefault(Function(v) CBool(v("stable")))
        Dim installer = RequestJson(FabricApi & "installer", cancel).FirstOrDefault(Function(v) CBool(v("stable")))
        If loader Is Nothing OrElse installer Is Nothing Then Throw New InvalidDataException(T("此版本没有稳定的 Fabric 服务端。"))
        Dim address = FabricApi & "loader/" & version & "/" & Uri.EscapeDataString(CStr(loader("version"))) & "/" &
            Uri.EscapeDataString(CStr(installer("version"))) & "/server/jar"
        Return RequestBytes(address, cancel)
    End Function

    Private Shared Sub InstallJar(item As Profile, folderPath As String, metadata As JObject, progress As Action(Of String), cancel As CancellationToken)
        Dim target = Path.Combine(folderPath, "server.jar")
        Dim percent As Integer = -1
        Dim report As Action(Of Long, Long) =
            Sub(received, total)
                cancel.ThrowIfCancellationRequested()
                If total <= 0 Then Return
                Dim current = CInt(100L * received \ total)
                If current = percent Then Return
                percent = current
                progress?.Invoke(T("正在下载服务端……") & " " & current & "%")
            End Sub
        Select Case item.Core
            Case "Fabric"
                ' Fabric Meta produces a launcher on demand and does not publish a separate hash.
                File.WriteAllBytes(target, FabricJar(item.Version, cancel))
                Directory.CreateDirectory(Path.Combine(folderPath, "mods"))
            Case "Paper"
                Dim builds = RequestJson(PaperApi & "/versions/" & item.Version & "/builds", cancel)
                Dim release = builds.FirstOrDefault(Function(v) CStr(v("channel")) = "STABLE" AndAlso v("downloads")?("server:default") IsNot Nothing)
                If release Is Nothing Then Throw New InvalidDataException(T("此版本没有稳定的 Paper 服务端，请选择其他版本。"))
                Dim artifact = release("downloads")("server:default")
                Dim url = TrustedDownload(CStr(artifact("url")), "fill-data.papermc.io", "fill.papermc.io")
                HorizonStore.DownloadVerified(Client, url, target, CLng(artifact("size")), CStr(artifact("checksums")("sha256")), "SHA256", report)
            Case "Vanilla"
                Dim artifact = metadata("downloads")?("server")
                If artifact Is Nothing Then Throw New InvalidDataException(T("此游戏版本没有官方服务端。"))
                Dim url = TrustedDownload(CStr(artifact("url")), "piston-data.mojang.com", "launcher.mojang.com")
                HorizonStore.DownloadVerified(Client, url, target, CLng(artifact("size")), CStr(artifact("sha1")), "SHA1", report)
            Case "Custom"
                If String.IsNullOrWhiteSpace(item.CustomJar) OrElse Not item.CustomJar.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) OrElse
                    Not File.Exists(item.CustomJar) Then Throw New FileNotFoundException(T("请选择可独立运行的服务端 JAR 文件。"))
                File.Copy(item.CustomJar, target)
            Case Else
                Throw New InvalidOperationException(T("不支持此服务器核心。"))
        End Select
        cancel.ThrowIfCancellationRequested()
        Using stream = File.OpenRead(target), archive As New ZipArchive(stream, ZipArchiveMode.Read)
            Dim manifest = archive.GetEntry("META-INF/MANIFEST.MF")
            If manifest Is Nothing OrElse manifest.Length > 1024 * 1024 Then Throw New InvalidDataException(T("无效的服务端 JAR 文件。"))
            Using reader As New StreamReader(manifest.Open(), Utf8)
                If Not Regex.IsMatch(reader.ReadToEnd(), "(?im)^Main-Class:\s*\S+") Then Throw New InvalidDataException(T("请选择可独立运行的服务端 JAR 文件。"))
            End Using
        End Using
        item.JarSha256 = Sha256(target)
    End Sub

    Public Function Create(profile As Profile, acceptEula As Boolean, Optional progress As Action(Of String) = Nothing,
                           Optional cancellation As CancellationToken = Nothing) As Profile
        If Not acceptEula Then Throw New InvalidOperationException(T("请先阅读并同意 Minecraft 最终用户许可协议。"))
        cancellation.ThrowIfCancellationRequested()
        Validate(profile)
        ValidateSettings(profile)
        CheckPort(profile.Port)
        Dim item = JsonConvert.DeserializeObject(Of Profile)(JsonConvert.SerializeObject(profile))
        item.CustomJar = profile.CustomJar
        item.LastStartedUtc = Nothing
        item.Id = Guid.NewGuid().ToString("N")
        progress?.Invoke(T("正在获取服务端信息……"))
        Dim details = Metadata(item.Version, cancellation)
        item.JavaMajor = If(CType(details("javaVersion")?("majorVersion"), Integer?), 8)
        If item.Core = "Paper" Then
            If New System.Version(item.Version) < New System.Version(1, 17) Then Throw New InvalidDataException(T("请选择 Minecraft 1.17 或更新版本。"))
            item.JavaMajor = Math.Max(item.JavaMajor, If(New System.Version(item.Version) >= New System.Version(1, 20), 21, 17))
        End If
        Dim java = EnsureJava(item, progress, cancellation)
        cancellation.ThrowIfCancellationRequested()
        Dim pending = Path.Combine(Root, ".creating-" & item.Id)
        Directory.CreateDirectory(pending)
        Try
            progress?.Invoke(T("正在准备服务端……"))
            If item.Core = "Forge" OrElse item.Core = "NeoForge" Then
                JimmForgeServer.Install(item.Core, item.Version, pending, java, progress, cancellation)
            Else
                InstallJar(item, pending, details, progress, cancellation)
            End If
            cancellation.ThrowIfCancellationRequested()
            CheckPort(item.Port)
            WriteSettings(item, pending)
            WriteAtomic(Path.Combine(pending, "eula.txt"), "eula=true" & vbCrLf)
            Directory.Move(pending, Folder(item))
            item.CustomJar = Nothing
            Return item
        Finally
            ' Only this invocation's unpublished, generated staging directory is disposable.
            If Directory.Exists(pending) Then
                Try
                    Directory.Delete(pending, True)
                Catch ex As IOException
                    Trace.WriteLine(ex.Message)
                Catch ex As UnauthorizedAccessException
                    Trace.WriteLine(ex.Message)
                End Try
            End If
        End Try
    End Function

    ' Paperclip downloads the original jar before Minecraft can read the console.
    ' Prepare that dependency here so Stop can interrupt even a stalled response.
    Private Shared Sub PreparePaper(folder As String, version As String, client As HttpClient, cancel As CancellationToken, progress As Action(Of String))
        cancel.ThrowIfCancellationRequested()
        Dim fields As String()
        Using archive = ZipFile.OpenRead(Path.Combine(folder, "server.jar"))
            Dim entry = archive.GetEntry("META-INF/download-context")
            If entry Is Nothing Then Return
            If entry.Length > 4096 Then Throw New InvalidDataException(T("服务端下载地址无效。"))
            Using reader As New StreamReader(entry.Open(), Utf8)
                fields = reader.ReadToEnd().Trim().Split(ControlChars.Tab)
            End Using
        End Using
        If fields.Length <> 3 OrElse Not Regex.IsMatch(fields(0), "\A[0-9A-Fa-f]{64}\z") OrElse
            fields(2) <> "mojang_" & version & ".jar" OrElse Path.GetFileName(fields(2)) <> fields(2) Then
            Throw New InvalidDataException(T("服务端下载地址无效。"))
        End If
        Dim address = TrustedDownload(fields(1), "piston-data.mojang.com", "launcher.mojang.com")
        Dim cache = Directory.CreateDirectory(Path.Combine(folder, "cache"))
        Dim target = Path.Combine(cache.FullName, fields(2))
        If (cache.Attributes And FileAttributes.ReparsePoint) <> 0 OrElse
            (File.Exists(target) AndAlso (File.GetAttributes(target) And FileAttributes.ReparsePoint) <> 0) Then
            Throw New IOException(T("服务器目录不能是链接。"))
        End If
        If File.Exists(target) AndAlso Sha256(target).Equals(fields(0), StringComparison.OrdinalIgnoreCase) Then Return
        Dim part = target & "." & Guid.NewGuid().ToString("N") & ".part"
        progress?.Invoke(T("正在下载 Paper 所需的原版服务端……"))
        Using timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel)
            Try
                timeout.CancelAfter(45000)
                Using response = client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token).GetAwaiter().GetResult()
                    response.EnsureSuccessStatusCode()
                    Dim size = response.Content.Headers.ContentLength.GetValueOrDefault()
                    Using source = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult(),
                          interrupt = timeout.Token.Register(Sub() source.Dispose()),
                          output As New FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                        Dim buffer(81919) As Byte
                        Dim lastPercent As Integer = -1
                        Do
                            Dim count = source.ReadAsync(buffer, 0, buffer.Length, timeout.Token).GetAwaiter().GetResult()
                            If count = 0 Then Exit Do
                            timeout.CancelAfter(45000)
                            output.Write(buffer, 0, count)
                            If size > 0 Then
                                Dim percent = CInt(100L * output.Length \ size)
                                If percent <> lastPercent Then progress?.Invoke(T("正在下载 Paper 所需的原版服务端……") & " " & percent & "%")
                                lastPercent = percent
                            End If
                        Loop
                    End Using
                End Using
                timeout.Token.ThrowIfCancellationRequested()
                If Not Sha256(part).Equals(fields(0), StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException(T("原版服务端文件校验失败，请重试。"))
                cancel.ThrowIfCancellationRequested()
                If File.Exists(target) Then
                    File.Replace(part, target, Nothing)
                Else
                    File.Move(part, target)
                End If
            Catch ex As Exception When timeout.IsCancellationRequested
                cancel.ThrowIfCancellationRequested()
                Throw New TimeoutException(T("下载原版服务端超时，请重试。"), ex)
            Finally
                If File.Exists(part) Then File.Delete(part)
            End Try
        End Using
    End Sub

    Private NotInheritable Class Session
        Public ReadOnly Finished As New ManualResetEventSlim(False)
        Public ReadOnly Cancel As New CancellationTokenSource()
        Public ReadOnly Lines As New Queue(Of String)
        Public Snapshot As String
        Public ReadOnly InputGate As New Object()
        Public Child As Process
        Public OnReady As Action
        Public Ready As Boolean
        Public Stopping As Boolean
        Public PaperDownloadLine As String
        Public Downloading As Boolean
        Public SentReadyStop As Boolean

        Public Sub Append(line As String)
            If line Is Nothing Then Return
            Dim firstReady As Boolean = False
            SyncLock Me
                If PaperDownloadLine IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(line) Then
                    Downloading = line.Trim() = PaperDownloadLine
                    ' Only the very first bootstrap phase is cancellable, never later server output.
                    If Not Downloading Then PaperDownloadLine = Nothing
                End If
                If Not Ready AndAlso Regex.IsMatch(line, "(?:^|:\s+)Done \([^)]+\)!") Then
                    Ready = True
                    firstReady = True
                End If
                If line.Length > 4096 Then line = line.Substring(0, 4096) & "…"
                Snapshot = Nothing
                Lines.Enqueue(line)
                While Lines.Count > 300
                    Lines.Dequeue()
                End While
            End SyncLock
            If firstReady Then
                If Stopping Then
                    QueueStop(Me)
                Else
                    OnReady?.Invoke()
                End If
            End If
        End Sub

        Public Sub WriteCommand(command As String)
            Dim bytes = Utf8.GetBytes(command & vbLf)
            SyncLock InputGate
                If Child Is Nothing OrElse Child.HasExited Then Throw New InvalidOperationException(T("服务器尚未启动。"))
                Dim stream = Child.StandardInput.BaseStream
                stream.Write(bytes, 0, bytes.Length)
                stream.Flush()
            End SyncLock
        End Sub
    End Class

    Private Function Lookup(item As Profile) As Session
        Dim current As Session = Nothing
        Sessions.TryGetValue(ValidateId(item), current)
        Return current
    End Function

    Public Function IsRunning(item As Profile) As Boolean
        Dim current = Lookup(item)
        Return current IsNot Nothing AndAlso Not current.Finished.IsSet
    End Function

    Public Function IsStopping(item As Profile) As Boolean
        Dim current = Lookup(item)
        If current Is Nothing Then Return False
        SyncLock current
            Return current.Stopping AndAlso Not current.Finished.IsSet
        End SyncLock
    End Function

    Public Function IsReady(item As Profile) As Boolean
        Dim current = Lookup(item)
        If current Is Nothing Then Return False
        SyncLock current
            Return current.Ready AndAlso Not current.Stopping AndAlso Not current.Finished.IsSet
        End SyncLock
    End Function

    Public Function LogText(item As Profile) As String
        Dim current = Lookup(item)
        If current Is Nothing Then Return ""
        SyncLock current
            If current.Snapshot Is Nothing Then current.Snapshot = String.Join(vbCrLf, current.Lines)
            Return current.Snapshot
        End SyncLock
    End Function

    Private Shared Function StartServerProcess(child As Process) As Boolean
        child.StartInfo.StandardInputEncoding = Utf8
        Return child.Start()
    End Function

    Private Sub Launch(item As Profile, folderPath As String, java As String, arguments As String, current As Session, guard As FileStream)
        Dim serverId = item.Id
        Dim info As New ProcessStartInfo(java, "-Dfile.encoding=UTF-8 -Dstdout.encoding=UTF-8 -Dstderr.encoding=UTF-8 -Xmx" & item.MemoryMb & "M " & arguments) With {
            .WorkingDirectory = folderPath, .CreateNoWindow = True, .UseShellExecute = False,
            .RedirectStandardOutput = True, .RedirectStandardError = True, .RedirectStandardInput = True,
            .StandardOutputEncoding = Utf8, .StandardErrorEncoding = Utf8}
        Dim child As New Process With {.StartInfo = info}
        If item.Core = "Paper" Then current.PaperDownloadLine = "Downloading mojang_" & item.Version & ".jar"
        ' Keep launch order even if a slower server finishes loading after a newer one.
        Dim started = DateTime.UtcNow
        current.OnReady =
            Sub()
                Try
                    item.LastStartedUtc = started
                    WriteProfile(item, folderPath)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    Trace.WriteLine("JimmCL server start history: " & ex.Message)
                End Try
            End Sub
        AddHandler child.OutputDataReceived, Sub(sender, e) current.Append(e.Data)
        AddHandler child.ErrorDataReceived, Sub(sender, e) current.Append(e.Data)
        Try
            SyncLock current
                If current.Stopping Then Throw New OperationCanceledException()
                current.Cancel.Token.ThrowIfCancellationRequested()
                If Not StartServerProcess(child) Then Throw New IOException(T("无法启动服务器进程。"))
                current.Child = child
            End SyncLock
        Catch
            child.Dispose()
            Throw
        End Try
        Try
            child.BeginOutputReadLine()
            child.BeginErrorReadLine()
        Catch ex As InvalidOperationException
            current.Append(ex.Message)
        End Try
        ' WaitForExit without a timeout also drains any pending async console lines.
        Threading.Tasks.Task.Run(
            Sub()
                Try
                    child.WaitForExit()
                    current.Append(T("服务器已退出，退出代码：") & child.ExitCode)
                Finally
                    SyncLock current.InputGate
                        current.Child = Nothing
                        child.Dispose()
                    End SyncLock
                    guard.Dispose()
                    current.Finished.Set()
                    RaiseEvent ServerEnded(serverId)
                End Try
            End Sub)
    End Sub

    Public Sub Start(profile As Profile, Optional progress As Action(Of String) = Nothing, Optional cancellation As CancellationToken = Nothing)
        cancellation.ThrowIfCancellationRequested()
        Dim guard = Lease(profile)
        Dim current As New Session
        Sessions(profile.Id) = current
        Dim registration = cancellation.Register(Sub() RequestStop(current))
        Try
            cancellation.ThrowIfCancellationRequested()
            Dim item = ReadProfile(profile)
            Dim folderPath = Folder(item)
            CheckPort(item.Port)
            Dim eula = Path.Combine(folderPath, "eula.txt")
            If Not File.Exists(eula) OrElse File.ReadAllLines(eula).Select(Function(line) line.Trim()).
                LastOrDefault(Function(line) line.StartsWith("eula=", StringComparison.Ordinal)) <> "eula=true" Then
                Throw New InvalidOperationException(T("请先阅读并同意 Minecraft 最终用户许可协议。"))
            End If
            Dim arguments As String
            If item.Core = "Forge" OrElse item.Core = "NeoForge" Then
                arguments = JimmForgeServer.Arguments(item.Core, item.Version, folderPath)
            Else
                If Not String.Equals(Sha256(Path.Combine(folderPath, "server.jar")), item.JarSha256, StringComparison.OrdinalIgnoreCase) Then
                    Throw New InvalidDataException(T("服务端核心文件已更改，请检查服务器目录。"))
                End If
                arguments = "-jar server.jar nogui"
            End If
            If item.Core = "Paper" Then PreparePaper(folderPath, item.Version, Client, current.Cancel.Token, progress)
            Dim java = EnsureJava(item, progress, current.Cancel.Token)
            CheckPort(item.Port)
            current.Cancel.Token.ThrowIfCancellationRequested()
            current.Append(T("正在启动服务器……"))
            Launch(item, folderPath, java, arguments, current, guard)
        Catch ex As Exception
            current.Append(If(TypeOf ex Is OperationCanceledException, T("已取消启动！"), ex.Message))
            guard.Dispose()
            current.Finished.Set()
            Throw
        Finally
            registration.Dispose()
        End Try
    End Sub

    Public Sub SendCommand(profile As Profile, command As String)
        If String.IsNullOrWhiteSpace(command) OrElse command.Any(Function(c) Char.IsControl(c)) OrElse command.Length > 2048 Then
            Throw New ArgumentException(T("请输入一行服务器命令。"))
        End If
        Dim current = Lookup(profile)
        If current Is Nothing OrElse Not IsReady(profile) Then Throw New InvalidOperationException(T("请等服务器启动完成。"))
        command = command.Trim().TrimStart("/"c)
        If command.Equals("stop", StringComparison.OrdinalIgnoreCase) Then
            StopServer(profile)
            Return
        End If
        current.WriteCommand(command)
    End Sub

    Private Shared Sub RequestStop(current As Session)
        Dim hasChild As Boolean
        SyncLock current
            If current.Finished.IsSet OrElse current.Stopping Then Return
            current.Stopping = True
            hasChild = current.Child IsNot Nothing
        End SyncLock
        ' A cancellation callback may close a blocked network stream. Never do that on the UI thread.
        Threading.Tasks.Task.Run(Sub() current.Cancel.Cancel())
        If Not hasChild Then Return
        QueueStop(current)
        ' Some Paperclip builds still perform the initial download themselves. Only abort
        ' the specific child while its first and last output is that exact download notice.
        Threading.Tasks.Task.Delay(1500).ContinueWith(
            Sub(ignored)
                SyncLock current.InputGate
                    SyncLock current
                        If current.Finished.IsSet OrElse Not current.Stopping OrElse current.Ready OrElse
                           Not current.Downloading OrElse current.Child Is Nothing Then Return
                        Try
                            If Not current.Child.HasExited Then current.Child.Kill()
                        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ComponentModel.Win32Exception
                            current.Stopping = False
                            current.Append(ex.Message)
                        End Try
                    End SyncLock
                End SyncLock
            End Sub, Threading.Tasks.TaskScheduler.Default)
    End Sub

    Private Shared Sub QueueStop(current As Session)
        Threading.Tasks.Task.Run(
            Sub()
                Dim ready As Boolean
                SyncLock current
                    If current.Finished.IsSet OrElse Not current.Stopping OrElse current.SentReadyStop Then Return
                    ready = current.Ready
                    If ready Then current.SentReadyStop = True
                End SyncLock
                Try
                    current.WriteCommand("stop")
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidOperationException
                    SyncLock current
                        If current.Finished.IsSet Then Return
                        If ready Then
                            current.Stopping = False
                            current.SentReadyStop = False
                        End If
                        current.Append(ex.Message)
                    End SyncLock
                End Try
            End Sub)
    End Sub

    Public Sub StopServer(profile As Profile)
        Dim current = Lookup(profile)
        If current IsNot Nothing Then RequestStop(current)
    End Sub

    Public Function StopAll(Optional waitMilliseconds As Integer = 30000) As Boolean
        Dim active = Sessions.Values.Where(Function(s) Not s.Finished.IsSet).ToList()
        Dim timer = Stopwatch.StartNew()
        For Each current In active
            RequestStop(current)
        Next
        For Each current In active
            If Not current.Finished.Wait(Math.Max(0, waitMilliseconds - CInt(timer.ElapsedMilliseconds))) Then Return False
        Next
        Return True
    End Function
End Class
