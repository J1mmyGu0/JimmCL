Imports System.Security.Cryptography
Imports System.Net.Http

''' <summary>
''' Horizon 版本与 Horizon Mod 的隔离存储。
''' 所有文件都位于 JimmCL 目录下的 .horizionminecraft，不读写普通 Java 版本的 versions、mods 或存档。
''' </summary>
Public NotInheritable Class HorizonStore

    Public Const ReleasesAddress As String = "https://dl.playhorizon.dev/dist/releases.json"
    Public Const RegistryAddress As String = "https://dl.playhorizon.dev/dist/registry.json"
    Public Const ReleaseBaseAddress As String = "https://dl.playhorizon.dev/{tag}/{file}"
    Public Const RegistryBaseAddress As String = "https://dl.playhorizon.dev/mods/{tag}/{file}"

    Private Shared ReadOnly Client As New HttpClient With {.Timeout = TimeSpan.FromSeconds(90)}
    Private Shared ReadOnly CacheFreshness As TimeSpan = TimeSpan.FromMinutes(10)

    Public ReadOnly Root As String
    Public ReadOnly VersionsDir As String
    Public ReadOnly ResourcesDir As String
    Public ReadOnly GameDir As String
    Public ReadOnly CacheDir As String

    Public Sub New(root As String)
        If String.IsNullOrWhiteSpace(root) Then Throw New ArgumentException("Horizon root is required", NameOf(root))
        Me.Root = Path.GetFullPath(root).TrimEnd("\"c)
        VersionsDir = Path.Combine(Me.Root, "versions")
        ResourcesDir = Path.Combine(Me.Root, "resources")
        GameDir = Path.Combine(Me.Root, "game")
        CacheDir = Path.Combine(Me.Root, "cache")
    End Sub

    Private Shared Function HText(text As String) As String
        Try
            Return LauncherPresentation.Translate(text, LauncherPresentation.CurrentLanguage())
        Catch
            Return text
        End Try
    End Function

#Region "数据类型"

    Public Class ReleaseInfo
        Public Tag As String
        Public Title As String
        Public MinecraftVersion As String
        Public FileName As String
        Public DownloadUrl As String
        Public Sha256 As String
        Public Size As Long
        Public IsLegacy As Boolean
        Public Archived As Boolean
        Friend ChecksumsHash As String
        Public ReadOnly Property CanInstall As Boolean
            Get
                Return Not Archived OrElse (Size > 0 AndAlso Not String.IsNullOrEmpty(Sha256))
            End Get
        End Property
    End Class

    Public Class ModFileInfo
        Public Name As String
        Public DownloadUrl As String
        Public Sha256 As String
        Public Size As Long
    End Class

    Public Class ModVersionInfo
        Public Version As String
        Public Published As String
        Public Changelog As String
        Public Api As String
        Public Game As String
        Public Side As String
        Public IsNative As Boolean
        Public Capabilities As New List(Of String)
        Public File As ModFileInfo
    End Class

    Public Class ModProjectInfo
        Public Id As String
        Public Kind As String
        Public Name As String
        Public Summary As String
        Public Description As String
        Public Authors As New List(Of String)
        Public Owners As New List(Of String)
        Public License As String
        Public Source As String
        Public PageUrl As String
        Public IconUrl As String
        Public Categories As New List(Of String)
        Public Tags As New List(Of String)
        Public Versions As New List(Of ModVersionInfo)
        Public Downloads As Long
        Public Stars As Integer

        Public ReadOnly Property IsNative As Boolean
            Get
                Return String.Equals(Kind, "native-mod", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property

        Public ReadOnly Property LatestVersion As ModVersionInfo
            Get
                Return If(Versions.Count = 0, Nothing, Versions(0))
            End Get
        End Property
    End Class

    Public Class InstalledBuild
        Public Tag As String
        ''' <summary>The release/build this instance was created from; resources are shared by this tag.</summary>
        Public BuildTag As String
        Public Name As String
        Public MinecraftVersion As String
        Public InstalledAtUtc As DateTime
        Public VersionDir As String
        ''' <summary>The isolated game, saves and Mod folder for this instance.</summary>
        Public GameDir As String
    End Class

    Public Class InstalledMod
        Public Id As String
        Public Name As String
        Public Version As String
        Public Sha256 As String
        Public File As String
        Public IconUrl As String
        Public InstalledAtUtc As DateTime
    End Class

    Public Class LaunchPlan
        Public Executable As String
        Public Arguments As String
        Public WorkingDirectory As String
        Public ResourcesDirectory As String
        Public StartedProcess As Process
    End Class

    Public Class LaunchSession
        Public Name As String
        Public Uuid As String
        Public AccessToken As String
        Public UserType As String = "msa"
        Public Xuid As String
    End Class

    Private Class PinnedInputs
        Public LibrariesDir As String
        Public AssetsDir As String
        Public ClientJar As String
    End Class

#End Region

#Region "网络与校验"

    Friend Shared Function DecodeEnvelope(text As String) As JObject
        If String.IsNullOrWhiteSpace(text) Then Throw New InvalidDataException("The Horizon list is empty.")
        Dim envelope = JObject.Parse(text)
        Dim payload = TryCast(envelope("payload"), JValue)
        If payload Is Nothing OrElse Not TypeOf payload.Value Is String Then Throw New InvalidDataException("The Horizon list has no payload.")
        Dim bytes As Byte()
        Try
            bytes = Convert.FromBase64String(CStr(payload.Value))
        Catch ex As FormatException
            Throw New InvalidDataException("The Horizon list payload is not base64.", ex)
        End Try
        Return JObject.Parse(Encoding.UTF8.GetString(bytes))
    End Function

    Private Shared Function FillAddress(baseAddress As String, tag As String, file As String) As String
        If String.IsNullOrWhiteSpace(baseAddress) Then baseAddress = ReleaseBaseAddress
        If Not baseAddress.Contains("{tag}") OrElse Not baseAddress.Contains("{file}") Then baseAddress = ReleaseBaseAddress
        Dim result = baseAddress.Replace("{tag}", Uri.EscapeDataString(tag)).Replace("{file}", Uri.EscapeDataString(file))
        Dim addressUri As New Uri(result, UriKind.Absolute)
        If addressUri.Scheme <> Uri.UriSchemeHttps OrElse Not String.Equals(addressUri.Host, "dl.playhorizon.dev", StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidDataException("Horizon list names an untrusted download host.")
        End If
        Return addressUri.AbsoluteUri
    End Function

    Private Shared Function ReadListBases(payload As JObject) As List(Of String)
        Dim result As New List(Of String)
        Dim bases = TryCast(payload("bases"), JArray)
        If bases IsNot Nothing Then
            For Each item In bases
                Dim text = item.ToString.Trim
                If text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then result.Add(text)
            Next
        End If
        If result.Count = 0 Then result.Add(ReleaseBaseAddress)
        Return result
    End Function

    Private Shared Function GetText(client As HttpClient, address As String, maxBytes As Integer) As String
        Using response = client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult()
            response.EnsureSuccessStatusCode()
            If response.Content.Headers.ContentLength.GetValueOrDefault() > maxBytes Then Throw New InvalidDataException("The Horizon response is too large.")
            Using stream = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
                Using buffer As New IO.MemoryStream
                    Dim chunk(16383) As Byte
                    While True
                        Dim read = stream.Read(chunk, 0, chunk.Length)
                        If read = 0 Then Exit While
                        If buffer.Length + read > maxBytes Then Throw New InvalidDataException("The Horizon response is too large.")
                        buffer.Write(chunk, 0, read)
                    End While
                    Return Encoding.UTF8.GetString(buffer.ToArray())
                End Using
            End Using
        End Using
    End Function

    Private Shared Function Sha256File(path As String) As String
        Using stream As New IO.FileStream(ExtendedPath(path), IO.FileMode.Open, IO.FileAccess.Read, IO.FileShare.Read), hash = SHA256.Create()
            Return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    Private Shared Function Sha1File(path As String) As String
        Using stream As New IO.FileStream(ExtendedPath(path), IO.FileMode.Open, IO.FileAccess.Read, IO.FileShare.Read), hash = SHA1.Create()
            Return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    ''' <summary>
    ''' 下载到临时路径，长度和哈希全部吻合后才交给调用者。
    ''' </summary>
    Friend Shared Function DownloadVerified(client As HttpClient, address As String, destination As String, expectedSize As Long, expectedHash As String, hashName As String, Optional progress As Action(Of Long, Long) = Nothing) As Long
        Dim addressUri As New Uri(address, UriKind.Absolute)
        If addressUri.Scheme <> Uri.UriSchemeHttps AndAlso Not (addressUri.IsLoopback AndAlso addressUri.Scheme = Uri.UriSchemeHttp) Then Throw New InvalidDataException("Horizon downloads must use HTTPS.")
        Directory.CreateDirectory(ExtendedPath(IO.Path.GetDirectoryName(destination)))
        Dim part = destination & ".part"
        Try
            Dim total As Long = 0
            Using response = client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult()
                response.EnsureSuccessStatusCode()
                Dim announced = response.Content.Headers.ContentLength
                If announced.HasValue AndAlso expectedSize >= 0 AndAlso announced.Value <> expectedSize Then Throw New InvalidDataException("Horizon download size does not match the catalog.")
                Using source = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult(), output As New IO.FileStream(ExtendedPath(part), IO.FileMode.Create, IO.FileAccess.Write, IO.FileShare.None, 81920)
                    Dim buffer(81919) As Byte
                    While True
                        Dim read = source.Read(buffer, 0, buffer.Length)
                        If read = 0 Then Exit While
                        total += read
                        If expectedSize >= 0 AndAlso total > expectedSize Then Throw New InvalidDataException("Horizon download is larger than the catalog says.")
                        output.Write(buffer, 0, read)
                        progress?.Invoke(total, expectedSize)
                    End While
                End Using
            End Using
            If expectedSize >= 0 AndAlso total <> expectedSize Then Throw New InvalidDataException("Horizon download is incomplete.")
            Dim actual = If(String.Equals(hashName, "SHA1", StringComparison.OrdinalIgnoreCase), Sha1File(part), Sha256File(part))
            If Not String.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("Horizon download checksum mismatch.")
            If IO.File.Exists(ExtendedPath(destination)) Then IO.File.Delete(ExtendedPath(destination))
            IO.File.Move(ExtendedPath(part), ExtendedPath(destination))
            Return total
        Catch
            Try
                If IO.File.Exists(ExtendedPath(part)) Then IO.File.Delete(ExtendedPath(part))
            Catch
            End Try
            Throw
        End Try
    End Function

    Private Shared Sub WriteTextAtomic(path As String, text As String)
        Directory.CreateDirectory(IO.Path.GetDirectoryName(path))
        Dim part = path & ".tmp"
        IO.File.WriteAllText(part, text, New UTF8Encoding(False))
        If IO.File.Exists(path) Then IO.File.Delete(path)
        IO.File.Move(part, path)
    End Sub

    Private Shared Function IsFresh(path As String) As Boolean
        Try
            Return IO.File.Exists(path) AndAlso Date.UtcNow - IO.File.GetLastWriteTimeUtc(path) < CacheFreshness
        Catch
            Return False
        End Try
    End Function

#End Region

#Region "版本目录"

    Friend Shared Function ParseReleases(payload As JObject) As List(Of ReleaseInfo)
        Dim result As New List(Of ReleaseInfo)
        Dim bases = ReadListBases(payload)
        Dim baseAddress = If(bases.FirstOrDefault(Function(value) value.Contains("{file}")), ReleaseBaseAddress)
        Dim tags = TryCast(payload("tags"), JArray)
        If tags Is Nothing Then Return result
        For Each token In tags.OfType(Of JObject)()
            Dim tag = CStr(token("tag"))
            Dim minecraft = CStr(token("minecraft"))
            If Not ValidTag(tag) OrElse Not ValidTag(minecraft) Then Continue For
            Dim files = TryCast(token("files"), JArray)
            If files Is Nothing Then Continue For
            Dim archive = files.OfType(Of JObject)().FirstOrDefault(Function(file) String.Equals(CStr(file("name")), "horizon-windows-x64.zip", StringComparison.OrdinalIgnoreCase))
            If archive Is Nothing Then
                ' Retired nightlies may list only sdk.json. Never use the SDK as a game package.
                If tag.StartsWith("nightly-", StringComparison.OrdinalIgnoreCase) Then
                    result.Add(New ReleaseInfo With {
                        .Tag = tag, .MinecraftVersion = minecraft, .Title = If(CStr(token("title")), tag),
                        .Archived = True, .IsLegacy = True, .ChecksumsHash = CStr(token("sums"))
                    })
                End If
                Continue For
            End If
            Dim sha = CStr(archive("sha256"))
            Dim size = CLng(Val(archive("size")?.ToString))
            If sha.Length <> 64 OrElse size <= 0 Then Continue For
            Dim title = CStr(token("title"))
            If String.IsNullOrWhiteSpace(title) Then title = tag
            result.Add(New ReleaseInfo With {
                .Tag = tag,
                .Title = title,
                .MinecraftVersion = minecraft,
                .FileName = CStr(archive("name")),
                .DownloadUrl = FillAddress(baseAddress, tag, CStr(archive("name"))),
                .Sha256 = sha.ToLowerInvariant(),
                .Size = size,
                .IsLegacy = title.IndexOf("legacy", StringComparison.OrdinalIgnoreCase) >= 0
            })
        Next
        Return result
    End Function

    Private Function ResolveCatalog(payload As JObject) As List(Of ReleaseInfo)
        Dim releases = ParseReleases(payload)
        Dim downloads = Path.Combine(CacheDir, "downloads")
        If Not Directory.Exists(downloads) Then Return releases
        For Each entry In releases.Where(Function(item) item.Archived)
            Try
                If Not Directory.EnumerateFiles(downloads, entry.Tag & "-*.zip").Any() Then Continue For
                Dim expected = entry.ChecksumsHash
                If String.IsNullOrEmpty(expected) OrElse expected.Length <> 64 OrElse Not expected.All(Function(ch) Uri.IsHexDigit(ch)) Then Continue For
                Dim sumsFile = Path.Combine(downloads, entry.Tag & "-SHA256SUMS")
                Dim sums As String
                If IO.File.Exists(sumsFile) AndAlso Sha256File(sumsFile).Equals(expected, StringComparison.OrdinalIgnoreCase) Then
                    sums = IO.File.ReadAllText(sumsFile)
                Else
                    Using request As New HttpClient With {.Timeout = TimeSpan.FromSeconds(5)}
                        sums = GetText(request, FillAddress(ReleaseBaseAddress, entry.Tag, "SHA256SUMS"), 65536)
                    End Using
                    Using hash = SHA256.Create()
                        Dim actual = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(sums))).Replace("-", "")
                        If Not actual.Equals(expected, StringComparison.OrdinalIgnoreCase) Then Continue For
                    End Using
                    WriteTextAtomic(sumsFile, sums)
                End If
                Dim match = System.Text.RegularExpressions.Regex.Match(sums, "(?m)^([0-9a-fA-F]{64})[ \t]+[*]?horizon-windows-x64\.zip\r?$")
                If Not match.Success Then Continue For
                Dim digest = match.Groups(1).Value.ToLowerInvariant()
                Dim archive = Path.Combine(downloads, entry.Tag & "-" & digest.Substring(0, 12) & ".zip")
                If Not IO.File.Exists(archive) OrElse Sha256File(archive) <> digest Then Continue For
                entry.FileName = "horizon-windows-x64.zip"
                entry.Sha256 = digest
                entry.Size = New IO.FileInfo(archive).Length
            Catch ex As Exception
                ' Offline or invalid cache: keep this row visible without offering an install.
                Logger.Warn(ex, "Horizon archive: " & entry.Tag)
            End Try
        Next
        Return releases
    End Function

    Public Function FetchReleases(Optional force As Boolean = False) As List(Of ReleaseInfo)
        Return FetchCatalog(force).Where(Function(item) Not item.Archived).ToList()
    End Function

    Public Function FetchCatalog(Optional force As Boolean = False) As List(Of ReleaseInfo)
        Dim cache = Path.Combine(CacheDir, "horizon-releases.json")
        If Not force AndAlso IsFresh(cache) Then
            Try
                Return ResolveCatalog(DecodeEnvelope(IO.File.ReadAllText(cache)))
            Catch
            End Try
        End If
        Try
            Dim text = GetText(Client, ReleasesAddress, 1024 * 1024)
            Dim result = ResolveCatalog(DecodeEnvelope(text))
            If result.Count = 0 Then Throw New InvalidDataException("Horizon did not publish any game builds.")
            WriteTextAtomic(cache, text)
            Return result
        Catch ex As Exception
            If Not IO.File.Exists(cache) Then Throw
            Return ResolveCatalog(DecodeEnvelope(IO.File.ReadAllText(cache)))
        End Try
    End Function

    Private Shared Function ValidTag(tag As String) As Boolean
        If String.IsNullOrWhiteSpace(tag) OrElse tag.Length > 96 OrElse tag = "." OrElse tag = ".." Then Return False
        Return tag.All(Function(ch) Char.IsLetterOrDigit(ch) OrElse ch = "."c OrElse ch = "_"c OrElse ch = "-"c)
    End Function

    Private Shared Function ExtendedPath(value As String) As String
        Dim full = Path.GetFullPath(value)
        If Environment.OSVersion.Platform <> PlatformID.Win32NT Then Return full
        If full.StartsWith("\\?\", StringComparison.Ordinal) Then Return full
        If full.StartsWith("\\", StringComparison.Ordinal) Then Return "\\?\UNC\" & full.Substring(2)
        Return "\\?\" & full
    End Function

    Private Function InstalledFolders(Optional searchPattern As String = "*") As IEnumerable(Of String)
        If Not Directory.Exists(VersionsDir) Then Return Enumerable.Empty(Of String)()
        Return Directory.EnumerateDirectories(VersionsDir, searchPattern).
            Where(Function(folder) ValidTag(Path.GetFileName(folder)) AndAlso
                IO.File.Exists(Path.Combine(folder, "horizon-client.exe")) AndAlso
                IO.File.Exists(Path.Combine(folder, "horizon-prepare.exe")) AndAlso
                IO.File.Exists(Path.Combine(folder, "research-lock.json")))
    End Function

    Public Function HasInstalledBuild() As Boolean
        Return InstalledFolders().Any()
    End Function

    Public Function GetInstalledBuilds() As List(Of InstalledBuild)
        Return InstalledFolders().Select(AddressOf ReadInstalledBuild).
            OrderByDescending(Function(build) build.InstalledAtUtc).ThenBy(Function(build) build.Tag, StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Public Function GetInstalledBuild(tag As String) As InstalledBuild
        If Not ValidTag(tag) Then Return Nothing
        Dim folder = InstalledFolders(tag).FirstOrDefault(
            Function(candidate) String.Equals(Path.GetFileName(candidate), tag, StringComparison.OrdinalIgnoreCase))
        Return If(folder Is Nothing, Nothing, ReadInstalledBuild(folder))
    End Function

    Public Function GetInstancesForRelease(buildTag As String) As List(Of InstalledBuild)
        If String.IsNullOrWhiteSpace(buildTag) Then Return New List(Of InstalledBuild)
        Return GetInstalledBuilds().Where(Function(build) String.Equals(build.BuildTag, buildTag, StringComparison.OrdinalIgnoreCase)).ToList()
    End Function

    Public Function GetPrimaryInstanceForRelease(buildTag As String) As InstalledBuild
        Dim matches = GetInstancesForRelease(buildTag)
        Dim primary = matches.FirstOrDefault(Function(build) String.Equals(build.Tag, buildTag, StringComparison.OrdinalIgnoreCase))
        If primary IsNot Nothing Then Return primary
        Return matches.OrderByDescending(Function(build) build.InstalledAtUtc).FirstOrDefault()
    End Function

    Private Function ResolveGameDir(value As String) As String
        If String.IsNullOrWhiteSpace(value) Then Return GameDir
        If IO.Path.IsPathRooted(value) Then Return value
        Return Path.Combine(Root, value.Replace("/"c, "\"c))
    End Function

    Private Function ReadInstalledBuild(folder As String) As InstalledBuild
        Dim tag = Path.GetFileName(folder)
        Dim name = tag
        Dim minecraft = Nothing
        Dim buildTag = tag
        Dim gameDirValue As String = Nothing
        Dim installed = Directory.GetCreationTimeUtc(folder)
        Try
            Dim metaPath = Path.Combine(folder, "jimm-horizon.json")
            If IO.File.Exists(metaPath) Then
                Dim meta = JObject.Parse(IO.File.ReadAllText(metaPath))
                If Not String.IsNullOrWhiteSpace(CStr(meta("name"))) Then name = CStr(meta("name"))
                If Not String.IsNullOrWhiteSpace(CStr(meta("minecraft"))) Then minecraft = CStr(meta("minecraft"))
                Dim recordedBuildTag = CStr(meta("buildTag"))
                If Not String.IsNullOrWhiteSpace(recordedBuildTag) Then buildTag = recordedBuildTag
                gameDirValue = CStr(meta("gameDir"))
                Dim ticks As Long
                If Long.TryParse(CStr(meta("installedAtUtcTicks")), ticks) AndAlso ticks > 0 Then installed = New Date(ticks, DateTimeKind.Utc)
            End If
        Catch
        End Try
        If Not ValidTag(buildTag) Then buildTag = tag
        If String.IsNullOrWhiteSpace(minecraft) Then
            Try
                minecraft = CStr(JObject.Parse(IO.File.ReadAllText(Path.Combine(folder, "research-lock.json")))("minecraft")("version"))
            Catch
            End Try
        End If
        Return New InstalledBuild With {
            .Tag = tag, .BuildTag = buildTag, .Name = name, .MinecraftVersion = If(minecraft, ""),
            .InstalledAtUtc = installed, .VersionDir = folder, .GameDir = ResolveGameDir(gameDirValue)
        }
    End Function

    Public Function SetDisplayName(tag As String, displayName As String) As InstalledBuild
        Dim build = GetInstalledBuild(tag)
        If build Is Nothing Then Throw New InvalidOperationException("The Horizon build is not installed.")
        displayName = If(String.IsNullOrWhiteSpace(displayName), build.Name, displayName.Trim)
        If displayName.Length > 120 Then displayName = displayName.Substring(0, 120)
        Dim metaPath = Path.Combine(build.VersionDir, "jimm-horizon.json")
        Dim meta = If(IO.File.Exists(metaPath), JObject.Parse(IO.File.ReadAllText(metaPath)), New JObject())
        meta("name") = displayName
        meta("tag") = build.Tag
        meta("minecraft") = build.MinecraftVersion
        meta("installedAtUtcTicks") = CStr(build.InstalledAtUtc.Ticks)
        WriteTextAtomic(metaPath, meta.ToString(Newtonsoft.Json.Formatting.Indented))
        build.Name = displayName
        Return build
    End Function

    Private Shared Sub CopyVersionTree(sourceDir As String, destDir As String)
        Dim sourceRoot = ExtendedPath(sourceDir).TrimEnd("\"c)
        Dim destRoot = ExtendedPath(destDir).TrimEnd("\"c)
        Directory.CreateDirectory(destRoot)
        Dim pending As New Stack(Of String)
        pending.Push(sourceRoot)
        While pending.Count > 0
            Dim current = pending.Pop()
            For Each entry In Directory.GetFileSystemEntries(current)
                Dim name = entry.Substring(current.Length).TrimStart("\"c)
                If String.IsNullOrEmpty(name) Then Continue For
                If current = sourceRoot AndAlso (String.Equals(name, "game", StringComparison.OrdinalIgnoreCase) OrElse
                                                 String.Equals(name, "jimm-horizon.json", StringComparison.OrdinalIgnoreCase)) Then Continue For
                Dim target = destRoot & "\" & name
                Dim attributes = IO.File.GetAttributes(entry)
                If (attributes And IO.FileAttributes.Directory) = IO.FileAttributes.Directory Then
                    Directory.CreateDirectory(target)
                    pending.Push(entry)
                Else
                    If Not CreateHardLinkW(target, entry, IntPtr.Zero) Then IO.File.Copy(entry, target, True)
                End If
            Next
        End While
    End Sub

    ''' <summary>
    ''' Creates another instance of the same Horizon build. The binaries are hard-linked when possible,
    ''' while saves, Mods and options get their own isolated game folder.
    ''' </summary>
    Public Function CreateInstance(source As InstalledBuild, Optional displayName As String = Nothing) As InstalledBuild
        Dim origin = If(source Is Nothing, Nothing, GetInstalledBuild(source.Tag))
        If origin Is Nothing Then Throw New InvalidOperationException("The Horizon build is not installed.")
        Dim baseTag = origin.BuildTag
        Dim prefix = If(baseTag.Length > 72, baseTag.Substring(0, 72), baseTag)
        Dim index = 1
        Dim newTag As String
        Do
            newTag = prefix & "-copy-" & index.ToString(Globalization.CultureInfo.InvariantCulture)
            index += 1
        Loop While Directory.Exists(Path.Combine(VersionsDir, newTag)) OrElse IO.File.Exists(Path.Combine(VersionsDir, newTag))
        Dim existing = GetInstalledBuilds()
        Dim chosenName = If(displayName, "").Trim
        If chosenName = "" Then
            Dim baseName = origin.Name.Trim
            Dim suffix = 1
            Do
                chosenName = baseName & " 副本" & If(suffix > 1, " " & suffix.ToString(Globalization.CultureInfo.InvariantCulture), "")
                suffix += 1
            Loop While existing.Any(Function(build) String.Equals(build.Name, chosenName, StringComparison.OrdinalIgnoreCase))
        End If
        If chosenName.Length > 120 Then chosenName = chosenName.Substring(0, 120)
        Dim dest = Path.Combine(VersionsDir, newTag)
        Try
            CopyVersionTree(origin.VersionDir, dest)
            Dim sourceMeta As JObject = Nothing
            Try
                Dim sourceMetaPath = Path.Combine(origin.VersionDir, "jimm-horizon.json")
                If IO.File.Exists(sourceMetaPath) Then sourceMeta = JObject.Parse(IO.File.ReadAllText(sourceMetaPath))
            Catch
            End Try
            Dim gameRelative = "instances/" & newTag & "/game"
            Directory.CreateDirectory(Path.Combine(Root, gameRelative.Replace("/"c, "\"c)))
            Dim meta As New JObject From {
                {"tag", newTag}, {"buildTag", baseTag}, {"name", chosenName},
                {"minecraft", origin.MinecraftVersion}, {"sha256", If(sourceMeta IsNot Nothing, CStr(sourceMeta("sha256")), "")},
                {"archive", If(sourceMeta IsNot Nothing, CStr(sourceMeta("archive")), "horizon-windows-x64.zip")},
                {"gameDir", gameRelative}, {"installedAtUtcTicks", CStr(Date.UtcNow.Ticks)},
                {"copyOf", origin.Tag}
            }
            WriteTextAtomic(Path.Combine(dest, "jimm-horizon.json"), meta.ToString(Newtonsoft.Json.Formatting.Indented))
            Return ReadInstalledBuild(dest)
        Catch
            Try
                If Directory.Exists(ExtendedPath(dest)) Then Directory.Delete(ExtendedPath(dest), True)
            Catch
            End Try
            Throw
        End Try
    End Function

    Public Function DeleteBuild(tag As String) As Boolean
        Dim build = GetInstalledBuild(tag)
        If build Is Nothing Then Return False
        Dim full = IO.Path.GetFullPath(build.VersionDir).TrimEnd("\"c)
        Dim versionsFull = IO.Path.GetFullPath(VersionsDir).TrimEnd("\"c) & "\"
        If Not (full & "\").StartsWith(versionsFull, StringComparison.OrdinalIgnoreCase) OrElse
           Not String.Equals(IO.Path.GetFileName(full), build.Tag, StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidDataException("Refusing to delete a Horizon path outside the isolated versions folder.")
        End If
        Dim staging = Path.Combine(VersionsDir, ".deleting-" & Guid.NewGuid().ToString("N"))
        Try
            IO.Directory.Move(full, staging)
        Catch ex As Exception
            Throw New InvalidOperationException(HText("删除 Horizon 版本失败：") & ex.Message, ex)
        End Try
        Try
            If Directory.Exists(ExtendedPath(staging)) Then Directory.Delete(ExtendedPath(staging), True)
        Catch ex As Exception
            Logger.Warn(ex, "清理 Horizon 版本目录失败：" & staging)
        End Try
        Dim remainingSiblings = GetInstancesForRelease(build.BuildTag)
        If remainingSiblings.Count = 0 Then
            Try
                Dim prepared = Path.Combine(ResourcesDir, build.BuildTag)
                If Directory.Exists(ExtendedPath(prepared)) Then Directory.Delete(ExtendedPath(prepared), True)
            Catch ex As Exception
                Logger.Warn(ex, "清理 Horizon 资源目录失败：" & build.BuildTag)
            End Try
            Try
                Dim downloads = Path.Combine(CacheDir, "downloads")
                If Directory.Exists(downloads) Then
                    For Each archive In Directory.GetFiles(downloads, build.BuildTag & "-*.zip")
                        Try
                            IO.File.Delete(ExtendedPath(archive))
                        Catch
                        End Try
                    Next
                End If
            Catch
            End Try
        End If
        Return True
    End Function

    Public Function ReleaseArchivePath(release As ReleaseInfo) As String
        If release Is Nothing OrElse Not ValidTag(release.Tag) Then Throw New ArgumentException("Invalid Horizon release tag.", NameOf(release))
        If String.IsNullOrWhiteSpace(release.Sha256) OrElse release.Sha256.Length < 12 Then Throw New ArgumentException("Invalid Horizon release checksum.", NameOf(release))
        Return Path.Combine(CacheDir, "downloads", release.Tag & "-" & release.Sha256.Substring(0, 12) & ".zip")
    End Function

    Public Function IsReleaseArchiveValid(release As ReleaseInfo, Optional archivePath As String = Nothing) As Boolean
        Try
            If archivePath Is Nothing Then archivePath = ReleaseArchivePath(release)
            Return IO.File.Exists(archivePath) AndAlso New IO.FileInfo(archivePath).Length = release.Size AndAlso
                String.Equals(Sha256File(archivePath), release.Sha256, StringComparison.OrdinalIgnoreCase)
        Catch
            Return False
        End Try
    End Function

    Public Function InstallRelease(release As ReleaseInfo, Optional displayName As String = Nothing, Optional progress As Action(Of Long, Long) = Nothing) As InstalledBuild
        If release Is Nothing OrElse Not ValidTag(release.Tag) Then Throw New ArgumentException("Invalid Horizon release tag.", NameOf(release))
        Dim existing = GetInstalledBuild(release.Tag)
        If existing IsNot Nothing Then
            If Not String.IsNullOrWhiteSpace(displayName) Then existing = SetDisplayName(existing.Tag, displayName)
            Return existing
        End If
        Directory.CreateDirectory(CacheDir)
        Dim archive = ReleaseArchivePath(release)
        If Not IsReleaseArchiveValid(release, archive) Then
            If release.Archived Then Throw New InvalidDataException(HText("本地安装包不可用，请刷新版本列表。"))
            If IO.File.Exists(archive) Then IO.File.Delete(archive)
            DownloadVerified(Client, release.DownloadUrl, archive, release.Size, release.Sha256, "SHA256", progress)
        End If
        Return InstallReleaseFromArchive(release, archive, displayName)
    End Function

    Public Function InstallReleaseFromArchive(release As ReleaseInfo, archive As String, Optional displayName As String = Nothing) As InstalledBuild
        If release Is Nothing Then Throw New ArgumentNullException(NameOf(release))
        Return InstallReleaseArchiveCore(release, archive, displayName, release.Tag)
    End Function

    ''' <summary>
    ''' Installs the selected release again as another isolated instance. The first instance keeps the release tag;
    ''' repeated installations use &lt;tag&gt;-2, &lt;tag&gt;-3, ... and each gets its own game directory.
    ''' </summary>
    Public Function InstallAnotherReleaseInstance(release As ReleaseInfo, archive As String, Optional displayName As String = Nothing) As InstalledBuild
        If release Is Nothing Then Throw New ArgumentNullException(NameOf(release))
        If GetInstancesForRelease(release.Tag).Count = 0 Then Return InstallReleaseFromArchive(release, archive, displayName)
        Return InstallReleaseArchiveCore(release, archive, displayName, AllocateInstanceTag(release.Tag))
    End Function

    Public Function SuggestInstanceName(release As ReleaseInfo) As String
        If release Is Nothing Then Return ""
        Dim baseName = "Horizon " & release.MinecraftVersion
        Dim existingNames As New HashSet(Of String)(GetInstalledBuilds().Select(Function(build) build.Name), StringComparer.OrdinalIgnoreCase)
        If Not existingNames.Contains(baseName) Then Return baseName
        Dim index = 2
        Do
            Dim suffix = " (" & index.ToString(Globalization.CultureInfo.InvariantCulture) & ")"
            Dim prefix = baseName
            If prefix.Length + suffix.Length > 70 Then prefix = prefix.Substring(0, Math.Max(1, 70 - suffix.Length)).TrimEnd()
            Dim candidate = prefix & suffix
            If Not existingNames.Contains(candidate) Then Return candidate
            index += 1
        Loop
    End Function

    Private Function AllocateInstanceTag(buildTag As String) As String
        If Not ValidTag(buildTag) Then Throw New ArgumentException("Invalid Horizon release tag.", NameOf(buildTag))
        Dim prefix = If(buildTag.Length > 84, buildTag.Substring(0, 84), buildTag)
        Dim index = 2
        Do
            Dim candidate = prefix & "-" & index.ToString(Globalization.CultureInfo.InvariantCulture)
            If Not Directory.Exists(Path.Combine(VersionsDir, candidate)) AndAlso Not IO.File.Exists(Path.Combine(VersionsDir, candidate)) Then Return candidate
            index += 1
        Loop
    End Function

    Private Function InstallReleaseArchiveCore(release As ReleaseInfo, archive As String, displayName As String, instanceTag As String) As InstalledBuild
        If release Is Nothing OrElse Not ValidTag(release.Tag) Then Throw New ArgumentException("Invalid Horizon release tag.", NameOf(release))
        If Not ValidTag(instanceTag) Then Throw New ArgumentException("Invalid Horizon instance tag.", NameOf(instanceTag))
        Dim finalDir = Path.Combine(VersionsDir, instanceTag)
        Dim existing = GetInstalledBuild(instanceTag)
        If existing IsNot Nothing Then
            If Not String.IsNullOrWhiteSpace(displayName) Then existing = SetDisplayName(existing.Tag, displayName)
            Return existing
        End If
        If Not IsReleaseArchiveValid(release, archive) Then Throw New InvalidDataException(HText("Horizon 版本安装包不存在或 SHA-256 校验失败。"))
        Directory.CreateDirectory(VersionsDir)
        Dim staging = Path.Combine(VersionsDir, ".installing-" & Guid.NewGuid().ToString("N"))
        Try
            Directory.CreateDirectory(staging)
            Dim rootFull = Path.GetFullPath(staging).TrimEnd("\"c) & "\"
            Using zip = IO.Compression.ZipFile.OpenRead(archive)
                For Each entry In zip.Entries
                    Dim name = entry.FullName.Replace("/"c, "\"c)
                    If String.IsNullOrEmpty(name) Then Continue For
                    If IO.Path.IsPathRooted(name) OrElse name.Split("\"c).Any(Function(part) part = "..") Then Throw New InvalidDataException("The Horizon archive contains an unsafe path.")
                    Dim target = IO.Path.GetFullPath(IO.Path.Combine(rootFull, name))
                    If Not target.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("The Horizon archive contains an unsafe path.")
                Next
                ' .NET Framework's ZipFile.ExtractToDirectory stops at MAX_PATH. Horizon's
                ' exporter tree goes deeper, so extract through extended-length paths.
                For Each entry In zip.Entries
                    Dim name = entry.FullName.Replace("/"c, "\"c)
                    If String.IsNullOrEmpty(name) Then Continue For
                    Dim target = IO.Path.GetFullPath(IO.Path.Combine(rootFull, name))
                    If name.EndsWith("\"c) Then
                        Directory.CreateDirectory(ExtendedPath(target))
                        Continue For
                    End If
                    Directory.CreateDirectory(ExtendedPath(IO.Path.GetDirectoryName(target)))
                    Using input = entry.Open(), output As New IO.FileStream(ExtendedPath(target), IO.FileMode.Create, IO.FileAccess.Write, IO.FileShare.None, 81920)
                        input.CopyTo(output)
                    End Using
                Next
            End Using
            Dim source = staging
            Dim children = Directory.GetFileSystemEntries(staging)
            If children.Length = 1 AndAlso Directory.Exists(children(0)) Then source = children(0)
            If Not IO.File.Exists(Path.Combine(source, "horizon-client.exe")) OrElse Not IO.File.Exists(Path.Combine(source, "horizon-prepare.exe")) OrElse Not IO.File.Exists(Path.Combine(source, "research-lock.json")) Then
                Throw New InvalidDataException("The Horizon archive does not contain a complete Windows x64 build.")
            End If
            Dim pinnedVersion = JObject.Parse(IO.File.ReadAllText(Path.Combine(source, "research-lock.json"))).SelectToken("minecraft.version")
            If Not String.Equals(CStr(pinnedVersion), release.MinecraftVersion, StringComparison.Ordinal) Then
                Throw New InvalidDataException("Horizon package does not match Minecraft " & release.MinecraftVersion)
            End If
            If Directory.Exists(finalDir) Then Throw New IOException("The Horizon build folder already exists.")
            Directory.Move(source, finalDir)
            If Directory.Exists(staging) Then Directory.Delete(ExtendedPath(staging), True)
            Dim gameRelative = "instances/" & instanceTag & "/game"
            Directory.CreateDirectory(Path.Combine(Root, gameRelative.Replace("/"c, "\"c)))
            Dim meta As New JObject From {
                {"tag", instanceTag}, {"buildTag", release.Tag}, {"name", If(String.IsNullOrWhiteSpace(displayName), SuggestInstanceName(release), displayName.Trim)},
                {"minecraft", release.MinecraftVersion}, {"sha256", release.Sha256}, {"archive", release.FileName},
                {"gameDir", gameRelative}, {"installedAtUtcTicks", CStr(Date.UtcNow.Ticks)}
            }
            WriteTextAtomic(Path.Combine(finalDir, "jimm-horizon.json"), meta.ToString(Newtonsoft.Json.Formatting.Indented))
            Return ReadInstalledBuild(finalDir)
        Catch
            Try
                If Directory.Exists(staging) Then Directory.Delete(ExtendedPath(staging), True)
            Catch
            End Try
            Throw
        End Try
    End Function

#End Region

#Region "Mod 目录"

    Friend Shared Function ParseModCatalog(text As String, Optional revoked As JArray = Nothing) As List(Of ModProjectInfo)
        Dim root = JObject.Parse(text)
        If revoked Is Nothing Then revoked = TryCast(root("revoked"), JArray)
        Dim revokedShas As New Dictionary(Of String, HashSet(Of String))(StringComparer.OrdinalIgnoreCase)
        Dim fullyRevoked As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        If revoked IsNot Nothing Then
            For Each item In revoked.OfType(Of JObject)()
                Dim id = CStr(item("id"))
                Dim sha = CStr(item("sha256"))
                If String.IsNullOrWhiteSpace(id) Then Continue For
                If String.IsNullOrWhiteSpace(sha) Then
                    fullyRevoked.Add(id)
                Else
                    If Not revokedShas.ContainsKey(id) Then revokedShas(id) = New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                    revokedShas(id).Add(sha)
                End If
            Next
        End If
        Dim result As New List(Of ModProjectInfo)
        Dim projects = TryCast(root("projects"), JArray)
        If projects Is Nothing Then Return result
        For Each token In projects.OfType(Of JObject)()
            Dim kind = CStr(token("kind"))
            If Not String.Equals(kind, "mod", StringComparison.OrdinalIgnoreCase) AndAlso Not String.Equals(kind, "native-mod", StringComparison.OrdinalIgnoreCase) Then Continue For
            Dim id = CStr(token("id"))
            If String.IsNullOrWhiteSpace(id) OrElse fullyRevoked.Contains(id) Then Continue For
            Dim project As New ModProjectInfo With {
                .Id = id, .Kind = kind, .Name = CStr(token("name")), .Summary = CStr(token("summary")),
                .Description = CStr(token("description")), .License = CStr(token("license")),
                .Source = CStr(token("source")), .IconUrl = CStr(token("icon")), .PageUrl = "https://playhorizon.dev/mods/" & id,
                .Downloads = CLng(Val(token("downloads")?.ToString)), .Stars = CInt(Val(token("stars")?.ToString))
            }
            For Each field In {"authors", "owners", "categories", "tags"}
                Dim array = TryCast(token(field), JArray)
                If array Is Nothing Then Continue For
                Dim target = If(field = "authors", project.Authors, If(field = "owners", project.Owners, If(field = "categories", project.Categories, project.Tags)))
                For Each value In array
                    Dim textValue = value.ToString
                    If Not String.IsNullOrWhiteSpace(textValue) Then target.Add(textValue)
                Next
            Next
            Dim versions = TryCast(token("versions"), JArray)
            If versions IsNot Nothing Then
                For Each versionToken In versions.OfType(Of JObject)()
                    Dim fileToken = TryCast(versionToken("file"), JObject)
                    If fileToken Is Nothing Then Continue For
                    Dim sha = CStr(fileToken("sha256")).ToLowerInvariant()
                    If revokedShas.ContainsKey(id) AndAlso revokedShas(id).Contains(sha) Then Continue For
                    Dim size = CLng(Val(fileToken("size")?.ToString))
                    Dim url = CStr(fileToken("url"))
                    If sha.Length <> 64 OrElse size <= 0 OrElse String.IsNullOrWhiteSpace(url) Then Continue For
                    Dim game = CStr(versionToken("game"))
                    If Not String.IsNullOrWhiteSpace(game) AndAlso game <> "26.3" Then Continue For
                    Dim api = CStr(versionToken("api"))
                    Dim capabilities As New List(Of String)
                    Dim capabilityTokens = TryCast(versionToken("capabilities"), JArray)
                    If capabilityTokens IsNot Nothing Then
                        For Each capabilityToken In capabilityTokens
                            Dim capability = capabilityToken.ToString
                            If Not String.IsNullOrWhiteSpace(capability) Then capabilities.Add(capability)
                        Next
                    End If
                    Dim versionInfo As New ModVersionInfo With {
                        .Version = CStr(versionToken("version")), .Published = CStr(versionToken("published")),
                        .Changelog = CStr(versionToken("changelog")), .Api = api, .Game = If(String.IsNullOrWhiteSpace(game), "26.3", game),
                        .Side = CStr(versionToken("side")), .IsNative = String.Equals(kind, "native-mod", StringComparison.OrdinalIgnoreCase) OrElse api.StartsWith("native-1/", StringComparison.OrdinalIgnoreCase),
                        .File = New ModFileInfo With {.Name = CStr(fileToken("name")), .DownloadUrl = url, .Sha256 = sha, .Size = size}
                    }
                    versionInfo.Capabilities.AddRange(capabilities)
                    If Not versionInfo.IsNative AndAlso capabilities.Any(Function(capability) Not String.Equals(capability, "registries", StringComparison.OrdinalIgnoreCase)) Then Continue For
                    project.Versions.Add(versionInfo)
                Next
            End If
            If project.Versions.Count > 0 AndAlso Not String.IsNullOrWhiteSpace(project.Name) Then result.Add(project)
        Next
        Return result
    End Function

    Public Function FetchModCatalog(Optional force As Boolean = False) As List(Of ModProjectInfo)
        Dim cache = Path.Combine(CacheDir, "horizon-mods-index.json")
        If Not force AndAlso IsFresh(cache) Then
            Try
                Return ParseModCatalog(IO.File.ReadAllText(cache))
            Catch
            End Try
        End If
        Try
            Dim registryText = GetText(Client, RegistryAddress, 1024 * 1024)
            Dim registry = DecodeEnvelope(registryText)
            Dim index = registry("index")
            Dim sha = CStr(index("sha256"))
            Dim size = CLng(Val(index("size")?.ToString))
            If sha.Length <> 64 OrElse size <= 0 OrElse size > 16 * 1024 * 1024 Then Throw New InvalidDataException("Horizon registry index pin is invalid.")
            Dim bases = ReadListBases(registry)
            Dim baseAddress = If(bases.FirstOrDefault(Function(value) value.Contains("{file}")), RegistryBaseAddress)
            Dim address = FillAddress(baseAddress, "objects", sha)
            ' The registry's own base is https://dl.playhorizon.dev/mods/{tag}/{file}; FillAddress keeps that path.
            If Not address.Contains("/mods/objects/") Then
                address = FillAddress(RegistryBaseAddress, "objects", sha)
            End If
            Using response = Client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult()
                response.EnsureSuccessStatusCode()
                If response.Content.Headers.ContentLength.HasValue AndAlso response.Content.Headers.ContentLength.Value <> size Then Throw New InvalidDataException("Horizon registry index size mismatch.")
                Using source = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult(), memory As New IO.MemoryStream
                    Dim buffer(81919) As Byte
                    While True
                        Dim read = source.Read(buffer, 0, buffer.Length)
                        If read = 0 Then Exit While
                        If memory.Length + read > size Then Throw New InvalidDataException("Horizon registry index is larger than pinned.")
                        memory.Write(buffer, 0, read)
                    End While
                    Dim bytes = memory.ToArray()
                    If bytes.Length <> size Then Throw New InvalidDataException("Horizon registry index size mismatch.")
                    Using hasher = SHA256.Create()
                        Dim actual = BitConverter.ToString(hasher.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant()
                        If Not String.Equals(actual, sha, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("Horizon registry index checksum mismatch.")
                    End Using
                    Dim text = Encoding.UTF8.GetString(bytes)
                    Dim projects = ParseModCatalog(text)
                    WriteTextAtomic(cache, text)
                    Return projects
                End Using
            End Using
        Catch ex As Exception
            If Not IO.File.Exists(cache) Then Throw
            Return ParseModCatalog(IO.File.ReadAllText(cache))
        End Try
    End Function

    Private Function GameDirOf(Optional gameDir As String = Nothing) As String
        If String.IsNullOrWhiteSpace(gameDir) Then Return Me.GameDir
        Return Path.GetFullPath(gameDir)
    End Function

    Private Sub MigrateLegacyModRegistryIfNeeded()
        Try
            Dim legacy = Path.Combine(Root, "installed-mods.json")
            Dim current = Path.Combine(GameDir, "installed-mods.json")
            If IO.File.Exists(legacy) AndAlso Not IO.File.Exists(current) Then
                Directory.CreateDirectory(GameDir)
                IO.File.Move(legacy, current)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "迁移旧版 Horizon Mod 记录失败")
        End Try
    End Sub

    Private Function InstalledModsPath(Optional gameDir As String = Nothing) As String
        Return Path.Combine(GameDirOf(gameDir), "installed-mods.json")
    End Function

    Public Function GetInstalledMods(Optional gameDir As String = Nothing) As Dictionary(Of String, InstalledMod)
        MigrateLegacyModRegistryIfNeeded()
        Dim result As New Dictionary(Of String, InstalledMod)(StringComparer.OrdinalIgnoreCase)
        Try
            Dim path = InstalledModsPath(gameDir)
            If Not IO.File.Exists(path) Then Return result
            Dim root = JObject.Parse(IO.File.ReadAllText(path))
            Dim mods = TryCast(root("mods"), JObject)
            If mods Is Nothing Then Return result
            For Each propertyToken In mods.Properties
                Dim item = TryCast(propertyToken.Value, JObject)
                If item Is Nothing Then Continue For
                Dim installed As New InstalledMod With {
                    .Id = propertyToken.Name, .Name = CStr(item("name")), .Version = CStr(item("version")),
                    .Sha256 = CStr(item("sha256")), .File = CStr(item("file")), .IconUrl = CStr(item("icon"))
                }
                Dim ticks As Long
                If Long.TryParse(CStr(item("installedAtUtcTicks")), ticks) AndAlso ticks > 0 Then installed.InstalledAtUtc = New Date(ticks, DateTimeKind.Utc)
                result(installed.Id) = installed
            Next
        Catch
        End Try
        Return result
    End Function

    Public Function IsModInstalled(projectId As String, version As String, sha256 As String, Optional gameDir As String = Nothing) As Boolean
        Dim item As InstalledMod = Nothing
        If Not GetInstalledMods(gameDir).TryGetValue(projectId, item) Then Return False
        If Not String.Equals(item.Version, version, StringComparison.OrdinalIgnoreCase) Then Return False
        If Not String.Equals(item.Sha256, sha256, StringComparison.OrdinalIgnoreCase) Then Return False
        Return IO.File.Exists(Path.Combine(GameDirOf(gameDir), item.File))
    End Function

    Private Shared Sub EnsureTrustedModUrl(address As String)
        Dim addressUri As New Uri(address, UriKind.Absolute)
        If addressUri.Scheme <> Uri.UriSchemeHttps Then Throw New InvalidDataException("Horizon mod downloads must use HTTPS.")
        Select Case addressUri.Host.ToLowerInvariant()
            Case "github.com"
                If Not addressUri.AbsolutePath.StartsWith("/horizon-rust/horizon-mods/releases/download/", StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("Untrusted Horizon mod download host.")
            Case "objects.githubusercontent.com", "release-assets.githubusercontent.com", "dl.playhorizon.dev"
            Case Else
                Throw New InvalidDataException("Untrusted Horizon mod download host.")
        End Select
    End Sub

    Private Shared Function ValidateModArchive(packagePath As String, project As ModProjectInfo, version As ModVersionInfo) As String
        Try
            Using archive = IO.Compression.ZipFile.OpenRead(packagePath)
                Dim manifestEntry = archive.Entries.FirstOrDefault(Function(packageEntry) String.Equals(packageEntry.FullName, "horizon-mod.toml", StringComparison.OrdinalIgnoreCase))
                If manifestEntry Is Nothing OrElse manifestEntry.Length > 1024 * 1024 Then Throw New InvalidDataException("The downloaded file is not a Horizon mod package.")
                Dim manifest As String
                Using reader As New IO.StreamReader(manifestEntry.Open(), Encoding.UTF8, True)
                    manifest = reader.ReadToEnd()
                End Using
                Dim idMatch = System.Text.RegularExpressions.Regex.Match(manifest, "(?m)^\s*id\s*=\s*""([^""]+)""")
                Dim versionMatch = System.Text.RegularExpressions.Regex.Match(manifest, "(?m)^\s*version\s*=\s*""([^""]+)""")
                If Not idMatch.Success OrElse Not String.Equals(idMatch.Groups(1).Value, project.Id, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("The Horizon mod manifest does not match the registry id.")
                If versionMatch.Success AndAlso Not String.Equals(versionMatch.Groups(1).Value, version.Version, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("The Horizon mod manifest does not match the registry version.")
                Return "Unsigned"
            End Using
        Catch ex As InvalidDataException
            Throw
        Catch ex As Exception
            Throw New InvalidDataException("The downloaded file is not a valid Horizon mod package.", ex)
        End Try
    End Function

    Private Sub UpdateModBrowserRecord(project As ModProjectInfo, version As ModVersionInfo, relativeFile As String, verdict As String, Optional gameDir As String = Nothing)
        Dim recordPath = Path.Combine(GameDirOf(gameDir), "mod-browser.json")
        Dim document As JObject
        Dim entries As JArray
        If IO.File.Exists(recordPath) Then
            document = JObject.Parse(IO.File.ReadAllText(recordPath))
            entries = TryCast(document("entries"), JArray)
            If entries Is Nothing Then entries = New JArray()
        Else
            document = New JObject()
            entries = New JArray()
        End If
        Dim kept As New JArray
        For Each item In entries
            Dim token = TryCast(item, JObject)
            If token Is Nothing Then
                kept.Add(item)
                Continue For
            End If
            If String.Equals(CStr(token("source")), "horizon", StringComparison.OrdinalIgnoreCase) AndAlso String.Equals(CStr(token("project")), project.Id, StringComparison.OrdinalIgnoreCase) Then Continue For
            kept.Add(item)
        Next
        kept.Add(New JObject From {
            {"source", "horizon"}, {"project", project.Id}, {"slug", project.Id}, {"title", project.Name},
            {"kind", "mod"}, {"version", version.Version}, {"number", version.Version}, {"file", relativeFile},
            {"checksum", "SHA-256:" & version.File.Sha256}, {"page", project.PageUrl}, {"dependency", False},
            {"verdict", verdict}, {"skipped", New JArray()}, {"namespaces", New JArray()}, {"required_deps", New JArray()}
        })
        document("entries") = kept
        WriteTextAtomic(recordPath, document.ToString(Newtonsoft.Json.Formatting.Indented))
    End Sub

    Private Shared Function ModListPath(gameDir As String) As String
        Return Path.Combine(gameDir, "horizon-mods.txt")
    End Function

    Private Shared Sub SetModActivation(gameDir As String, id As String, enabled As Boolean)
        Directory.CreateDirectory(gameDir)
        Dim listPath = ModListPath(gameDir)
        Dim lines As New List(Of String)
        If IO.File.Exists(listPath) Then
            For Each line In IO.File.ReadAllLines(listPath)
                If line.TrimStart.StartsWith("mod." & id & ":", StringComparison.OrdinalIgnoreCase) Then Continue For
                lines.Add(line)
            Next
        End If
        lines.Add("mod." & id & ":" & If(enabled, "true", "false"))
        WriteTextAtomic(listPath, String.Join(vbLf, lines) & vbLf)
    End Sub

    Private Shared Sub RemoveModActivation(gameDir As String, id As String)
        Dim listPath = ModListPath(gameDir)
        If Not IO.File.Exists(listPath) Then Return
        Dim lines As New List(Of String)
        For Each line In IO.File.ReadAllLines(listPath)
            If line.TrimStart.StartsWith("mod." & id & ":", StringComparison.OrdinalIgnoreCase) Then Continue For
            lines.Add(line)
        Next
        WriteTextAtomic(listPath, If(lines.Count = 0, "", String.Join(vbLf, lines) & vbLf))
    End Sub

    Private Shared Function ActivateMod(gameDir As String, id As String) As String
        SetModActivation(gameDir, id, True)
        Return ModListPath(gameDir)
    End Function

    Public Function IsModEnabled(id As String, Optional gameDir As String = Nothing) As Boolean
        Dim listPath = ModListPath(GameDirOf(gameDir))
        If Not IO.File.Exists(listPath) Then Return False
        For Each line In IO.File.ReadAllLines(listPath)
            Dim trimmed = line.TrimStart()
            If trimmed.StartsWith("mod." & id & ":", StringComparison.OrdinalIgnoreCase) Then
                Return String.Equals(trimmed.Substring(("mod." & id & ":").Length).Trim(), "true", StringComparison.OrdinalIgnoreCase)
            End If
        Next
        Return False
    End Function

    Public Sub SetModEnabled(id As String, enabled As Boolean, Optional gameDir As String = Nothing)
        Dim installed = GetInstalledMods(gameDir)
        Dim entry As InstalledMod = Nothing
        If Not installed.TryGetValue(id, entry) Then Throw New InvalidOperationException("The Horizon mod is not installed.")
        SetModActivation(GameDirOf(gameDir), entry.Id, enabled)
    End Sub

    Private Sub SaveInstalledMods(installed As Dictionary(Of String, InstalledMod), Optional gameDir As String = Nothing)
        Dim modsObject As New JObject
        For Each pair In installed
            modsObject(pair.Key) = New JObject From {
                {"name", pair.Value.Name}, {"version", pair.Value.Version}, {"sha256", pair.Value.Sha256},
                {"file", pair.Value.File}, {"icon", pair.Value.IconUrl}, {"installedAtUtcTicks", CStr(pair.Value.InstalledAtUtc.Ticks)}
            }
        Next
        Dim document As New JObject From {{"mods", modsObject}}
        WriteTextAtomic(InstalledModsPath(gameDir), document.ToString(Newtonsoft.Json.Formatting.Indented))
    End Sub

    Private Sub RemoveModBrowserRecord(id As String, Optional gameDir As String = Nothing)
        Dim recordPath = Path.Combine(GameDirOf(gameDir), "mod-browser.json")
        If Not IO.File.Exists(recordPath) Then Return
        Dim document As JObject
        Dim entries As JArray
        Try
            document = JObject.Parse(IO.File.ReadAllText(recordPath))
            entries = TryCast(document("entries"), JArray)
        Catch
            Return
        End Try
        If entries Is Nothing Then Return
        Dim kept As New JArray
        For Each item In entries
            Dim token = TryCast(item, JObject)
            If token IsNot Nothing AndAlso String.Equals(CStr(token("source")), "horizon", StringComparison.OrdinalIgnoreCase) AndAlso
               String.Equals(CStr(token("project")), id, StringComparison.OrdinalIgnoreCase) Then Continue For
            kept.Add(item)
        Next
        document("entries") = kept
        WriteTextAtomic(recordPath, document.ToString(Newtonsoft.Json.Formatting.Indented))
    End Sub

    Public Function RemoveMod(id As String, Optional gameDir As String = Nothing) As Boolean
        Dim installed = GetInstalledMods(gameDir)
        Dim entry As InstalledMod = Nothing
        If Not installed.TryGetValue(id, entry) Then Return False
        Dim targetGameDir = GameDirOf(gameDir)
        Dim modsRoot = IO.Path.GetFullPath(Path.Combine(targetGameDir, "horizon-mods")).TrimEnd("\"c) & "\"
        Dim target = IO.Path.GetFullPath(Path.Combine(targetGameDir, entry.File.Replace("/"c, "\"c)))
        If Not target.StartsWith(modsRoot, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("Refusing to delete a Horizon mod outside the isolated mods folder.")
        If IO.File.Exists(ExtendedPath(target)) Then IO.File.Delete(ExtendedPath(target))
        RemoveModActivation(targetGameDir, entry.Id)
        RemoveModBrowserRecord(entry.Id, targetGameDir)
        installed.Remove(entry.Id)
        SaveInstalledMods(installed, targetGameDir)
        Return True
    End Function

    Public Function ModCachePath(version As ModVersionInfo) As String
        If version Is Nothing OrElse version.File Is Nothing Then Throw New ArgumentNullException(NameOf(version))
        If String.IsNullOrWhiteSpace(version.File.Sha256) OrElse version.File.Sha256.Length <> 64 Then Throw New ArgumentException("Invalid Horizon mod checksum.", NameOf(version))
        Return Path.Combine(CacheDir, "downloads", version.File.Sha256.ToLowerInvariant() & ".hmod")
    End Function

    Public Function CachedModIconPath(projectId As String) As String
        If String.IsNullOrWhiteSpace(projectId) OrElse Not System.Text.RegularExpressions.Regex.IsMatch(projectId, "^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$") Then Return Nothing
        Dim iconPath = Path.Combine(CacheDir, "icons", projectId.ToLowerInvariant() & ".png")
        Try
            If IO.File.Exists(iconPath) AndAlso New IO.FileInfo(iconPath).Length > 0 Then Return iconPath
        Catch
        End Try
        Return Nothing
    End Function

    Public Function FetchModIcon(projectId As String, address As String) As String
        If String.IsNullOrWhiteSpace(projectId) OrElse Not System.Text.RegularExpressions.Regex.IsMatch(projectId, "^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$") Then Return Nothing
        Dim cached = CachedModIconPath(projectId)
        If cached IsNot Nothing Then Return cached
        If String.IsNullOrWhiteSpace(address) Then Return Nothing
        Dim iconUri As New Uri(address, UriKind.Absolute)
        If iconUri.Scheme <> Uri.UriSchemeHttps OrElse Not String.Equals(iconUri.Host, "horizon-rust.github.io", StringComparison.OrdinalIgnoreCase) OrElse
           Not iconUri.AbsolutePath.StartsWith("/horizon-mods/icons/", StringComparison.OrdinalIgnoreCase) Then Return Nothing
        Dim folder = Path.Combine(CacheDir, "icons")
        Directory.CreateDirectory(folder)
        Dim target = Path.Combine(folder, projectId.ToLowerInvariant() & ".png")
        Dim part = target & ".part"
        Try
            Using response = Client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult()
                response.EnsureSuccessStatusCode()
                If response.Content.Headers.ContentLength.GetValueOrDefault() > 1024 * 1024 Then Throw New InvalidDataException("The Horizon Mod icon is too large.")
                Using source = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult(), output As New IO.FileStream(ExtendedPath(part), IO.FileMode.Create, IO.FileAccess.Write, IO.FileShare.None)
                    Dim buffer(32767) As Byte
                    Dim total As Integer = 0
                    While True
                        Dim read = source.Read(buffer, 0, buffer.Length)
                        If read = 0 Then Exit While
                        total += read
                        If total > 1024 * 1024 Then Throw New InvalidDataException("The Horizon Mod icon is too large.")
                        output.Write(buffer, 0, read)
                    End While
                    If total = 0 Then Throw New InvalidDataException("The Horizon Mod icon is empty.")
                End Using
            End Using
            If IO.File.Exists(target) Then IO.File.Delete(target)
            IO.File.Move(part, target)
            Return target
        Catch ex As Exception
            Logger.Warn(ex, "获取 Horizon Mod 图标失败：" & projectId)
            Try
                If IO.File.Exists(part) Then IO.File.Delete(part)
            Catch
            End Try
            Return Nothing
        End Try
    End Function

    Public Function IsModCacheValid(version As ModVersionInfo, Optional cachedPath As String = Nothing) As Boolean
        Try
            If cachedPath Is Nothing Then cachedPath = ModCachePath(version)
            Return IO.File.Exists(cachedPath) AndAlso New IO.FileInfo(cachedPath).Length = version.File.Size AndAlso
                String.Equals(Sha256File(cachedPath), version.File.Sha256, StringComparison.OrdinalIgnoreCase)
        Catch
            Return False
        End Try
    End Function

    Private Shared Sub ValidateModInstallInputs(project As ModProjectInfo, version As ModVersionInfo)
        If project Is Nothing OrElse version Is Nothing OrElse version.File Is Nothing Then Throw New ArgumentNullException(NameOf(project))
        If project.IsNative OrElse version.IsNative Then Throw New NotSupportedException("Horizon native mods require Horizon Launcher's Rust build toolchain.")
        If Not String.Equals(project.Kind, "mod", StringComparison.OrdinalIgnoreCase) Then Throw New NotSupportedException("Only Horizon content mods can be installed here.")
        If Not System.Text.RegularExpressions.Regex.IsMatch(project.Id, "^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$") Then Throw New InvalidDataException("Invalid Horizon mod id.")
        If version.File.Name.IndexOfAny(IO.Path.GetInvalidFileNameChars()) >= 0 OrElse version.File.Name.Contains("/") OrElse version.File.Name.Contains("\") Then Throw New InvalidDataException("Invalid Horizon mod file name.")
        EnsureTrustedModUrl(version.File.DownloadUrl)
    End Sub

    Public Function InstallMod(project As ModProjectInfo, version As ModVersionInfo, Optional progress As Action(Of Long, Long) = Nothing, Optional gameDir As String = Nothing) As InstalledMod
        ValidateModInstallInputs(project, version)
        Dim cached = ModCachePath(version)
        If Not IsModCacheValid(version, cached) Then
            If IO.File.Exists(cached) Then IO.File.Delete(cached)
            Directory.CreateDirectory(IO.Path.GetDirectoryName(cached))
            DownloadVerified(Client, version.File.DownloadUrl, cached, version.File.Size, version.File.Sha256, "SHA256", progress)
        End If
        Return InstallModFromArchive(project, version, cached, gameDir)
    End Function

    Public Function InstallModFromArchive(project As ModProjectInfo, version As ModVersionInfo, cached As String, Optional gameDir As String = Nothing) As InstalledMod
        ValidateModInstallInputs(project, version)
        If Not IsModCacheValid(version, cached) Then Throw New InvalidDataException(HText("Horizon Mod 安装包不存在或 SHA-256 校验失败。"))
        Dim targetGameDir = GameDirOf(gameDir)
        Dim modsFolder = Path.Combine(targetGameDir, "horizon-mods")
        Directory.CreateDirectory(modsFolder)
        Dim relativeFile = "horizon-mods/" & project.Id & ".hmod"
        Dim target = Path.Combine(targetGameDir, "horizon-mods", project.Id & ".hmod")
        Dim installed = GetInstalledMods(targetGameDir)
        Dim existing As InstalledMod = Nothing
        installed.TryGetValue(project.Id, existing)
        If IO.File.Exists(target) AndAlso existing Is Nothing Then Throw New IOException("A mod with this id already exists in horizon-mods. Move it away first.")
        Dim verdict = ValidateModArchive(cached, project, version)
        Dim targetPart = target & ".part"
        If IO.File.Exists(targetPart) Then IO.File.Delete(targetPart)
        IO.File.Copy(cached, targetPart)
        If IO.File.Exists(target) Then IO.File.Replace(targetPart, target, Nothing) Else IO.File.Move(targetPart, target)
        ActivateMod(targetGameDir, project.Id)
        UpdateModBrowserRecord(project, version, relativeFile, verdict, targetGameDir)
        Dim entry As New InstalledMod With {
            .Id = project.Id, .Name = project.Name, .Version = version.Version, .Sha256 = version.File.Sha256,
            .File = relativeFile, .IconUrl = project.IconUrl, .InstalledAtUtc = Date.UtcNow
        }
        installed(project.Id) = entry
        SaveInstalledMods(installed, targetGameDir)
        Return entry
    End Function

#End Region

#Region "准备与启动"

    Public Shared Function QuoteArgument(value As String) As String
        If value Is Nothing Then value = ""
        Dim result As New Text.StringBuilder
        result.Append(""""c)
        Dim slashes As Integer = 0
        For Each ch In value
            If ch = "\"c Then
                slashes += 1
            ElseIf ch = """"c Then
                result.Append("\"c, slashes * 2 + 1)
                result.Append(""""c)
                slashes = 0
            Else
                If slashes > 0 Then result.Append("\"c, slashes)
                result.Append(ch)
                slashes = 0
            End If
        Next
        If slashes > 0 Then result.Append("\"c, slashes * 2)
        result.Append(""""c)
        Return result.ToString()
    End Function

    Public Shared Function BuildLaunchArguments(resourcesDir As String, gameDir As String, playerName As String) As String
        Return "--resources " & QuoteArgument(resourcesDir) & " --game-dir " & QuoteArgument(gameDir) &
            " --home " & QuoteArgument(gameDir) & " --name " & QuoteArgument(If(String.IsNullOrWhiteSpace(playerName), "Player", playerName.Trim))
    End Function

    Public Shared Function FindMinecraftBase(requiredVersion As String, Optional extraCandidates As IEnumerable(Of String) = Nothing, Optional acceptedManifestSha1s As IEnumerable(Of String) = Nothing) As String
        Dim candidates As New List(Of String)
        If extraCandidates IsNot Nothing Then candidates.AddRange(extraCandidates.Where(Function(value) Not String.IsNullOrWhiteSpace(value)))
        Try
            If Not String.IsNullOrWhiteSpace(McFolderSelected) Then candidates.Add(McFolderSelected)
        Catch
        End Try
        Try
            candidates.Add(Path.Combine(Paths.Base, ".minecraft"))
        Catch
        End Try
        Try
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft"))
        Catch
        End Try
        Try
            For Each folder In McFolderList
                If folder IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(folder.Location) Then candidates.Add(folder.Location)
            Next
        Catch
        End Try
        Try
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "horizon-launcher", "minecraft"))
        Catch
        End Try
        Dim found As New List(Of Tuple(Of String, Integer))
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim accepted As New HashSet(Of String)(If(acceptedManifestSha1s, Enumerable.Empty(Of String)()), StringComparer.OrdinalIgnoreCase)
        For Each candidate In candidates
            Try
                If String.IsNullOrWhiteSpace(candidate) Then Continue For
                Dim full = Path.GetFullPath(candidate)
                If Not seen.Add(full) Then Continue For
                Dim manifest = Path.Combine(full, "versions", requiredVersion, requiredVersion & ".json")
                If Not IO.File.Exists(manifest) Then Continue For
                If accepted.Count > 0 AndAlso Not accepted.Contains(Sha1File(manifest)) Then Continue For
                Dim score = 1
                If Directory.Exists(Path.Combine(full, "libraries")) Then score += 2
                If Directory.Exists(Path.Combine(full, "assets")) Then score += 2
                If IO.File.Exists(Path.Combine(full, "versions", requiredVersion, requiredVersion & ".jar")) Then score += 1
                found.Add(Tuple.Create(full, score))
            Catch
            End Try
        Next
        Return found.OrderByDescending(Function(item) item.Item2).Select(Function(item) item.Item1).FirstOrDefault()
    End Function

    Public Shared Function FindJavaHome(requiredMajor As Integer) As String
        Try
            Dim javas = Configs.JavaList.Get()
            If javas IsNot Nothing Then
                Dim chosen = javas.FirstOrDefault(Function(java) java.Version IsNot Nothing AndAlso java.Version.Major = requiredMajor AndAlso IO.File.Exists(java.JavaExePath))
                If chosen Is Nothing Then chosen = javas.FirstOrDefault(Function(java) java.Version IsNot Nothing AndAlso java.Version.Major >= requiredMajor AndAlso IO.File.Exists(java.JavaExePath))
                If chosen IsNot Nothing Then
                    Dim parent = IO.Directory.GetParent(chosen.Folder.TrimEnd("\"c))
                    If parent IsNot Nothing AndAlso IO.File.Exists(Path.Combine(parent.FullName, "bin", "java.exe")) Then Return parent.FullName
                End If
            End If
        Catch
        End Try
        Return Nothing
    End Function

    Private Shared Function RunProcess(executable As String, arguments As String, workingDirectory As String, timeoutMilliseconds As Integer) As Tuple(Of Integer, String, String)
        Dim info As New ProcessStartInfo(executable, arguments) With {
            .UseShellExecute = False, .CreateNoWindow = True, .WorkingDirectory = workingDirectory,
            .RedirectStandardOutput = True, .RedirectStandardError = True
        }
        Using process As Process = Process.Start(info)
            Dim outputTask = process.StandardOutput.ReadToEndAsync()
            Dim errorTask = process.StandardError.ReadToEndAsync()
            If Not process.WaitForExit(timeoutMilliseconds) Then
                Try
                    process.Kill()
                Catch
                End Try
                Throw New TimeoutException(HText("Horizon 进程执行超时：") & IO.Path.GetFileName(executable))
            End If
            Dim exitCode As Integer = process.ExitCode
            Dim output As String = outputTask.GetAwaiter().GetResult()
            Dim errors As String = errorTask.GetAwaiter().GetResult()
            Return New Tuple(Of Integer, String, String)(exitCode, output, errors)
        End Using
    End Function

    Private Const MojangRuntimeIndex As String = "https://piston-meta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json"

    Private Shared Function RuntimeFilePath(root As String, relative As String) As String
        Dim segments = relative.Replace("/"c, "\"c).Split("\"c)
        If segments.Any(Function(segment) segment.Length = 0 OrElse segment = "." OrElse segment = ".." OrElse
                         segment.EndsWith(".") OrElse segment.EndsWith(" ") OrElse segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) Then
            Throw New InvalidDataException("Invalid Java runtime path: " & relative)
        End If
        Return Path.Combine(root, String.Join("\", segments))
    End Function

    Friend Shared Function JavaRuns(home As String, major As Integer) As Boolean
        If String.IsNullOrWhiteSpace(home) Then Return False
        Dim binary = Path.Combine(home, "bin", "java.exe")
        If Not IO.File.Exists(binary) Then Return False
        Try
            Dim result = RunProcess(binary, "-version", home, 15000)
            Return result.Item1 = 0 AndAlso System.Text.RegularExpressions.Regex.IsMatch(result.Item2 & result.Item3,
                "(?im)^(?:openjdk|java) version """ & If(major = 8, "(?:1\.)?", "") & major.ToString(Globalization.CultureInfo.InvariantCulture) & "(?:[.\-+_""]|$)")
        Catch ex As Exception When Not ex.IsCanceled()
            Return False
        End Try
    End Function

    Friend Function EnsureManagedJava(major As Integer, component As String, progress As Action(Of String), Optional cancellation As Threading.CancellationToken = Nothing) As String
        cancellation.ThrowIfCancellationRequested()
        Dim runtime = Path.Combine(Root, "runtime", "java-" & major.ToString(Globalization.CultureInfo.InvariantCulture))
        Dim ready = Path.Combine(runtime, ".jimmcl-ready")
        If IO.File.Exists(ready) AndAlso JavaRuns(runtime, major) Then Return runtime
        progress?.Invoke(HText("正在下载 Horizon 所需的 Java 运行时……"))
        Dim catalog = JObject.Parse(GetText(Client, MojangRuntimeIndex, 1024 * 1024))
        Dim entries = CType(catalog("windows-x64"), JObject).Properties().
            Where(Function(entry) entry.Name <> "minecraft-java-exe").
            OrderByDescending(Function(entry) String.Equals(component, entry.Name, StringComparison.Ordinal)).
            SelectMany(Function(entry) entry.Value.OfType(Of JObject)())
        Dim versionPattern = "\A" & major.ToString(Globalization.CultureInfo.InvariantCulture) & "(?:[.\-+_u]|\z)"
        Dim selected = entries.FirstOrDefault(Function(entry) System.Text.RegularExpressions.Regex.IsMatch(
            If(CStr(entry("version")?("name")), ""), versionPattern))
        If selected Is Nothing Then Throw New InvalidOperationException("Mojang does not offer Java " & major & " for Windows x64.")
        Dim info = CType(selected("manifest"), JObject)
        Dim manifestHash = If(CStr(info("sha1")), "")
        If manifestHash.Length <> 40 OrElse Not manifestHash.All(Function(ch) Uri.IsHexDigit(ch)) Then
            Throw New InvalidDataException("Invalid Mojang Java runtime manifest checksum.")
        End If
        Dim manifest = Path.Combine(CacheDir, "java", manifestHash & ".json")
        EnsureMojangDownload(info, manifest, cancellation)
        Dim files = CType(JObject.Parse(IO.File.ReadAllText(manifest))("files"), JObject)
        Dim downloads As New List(Of KeyValuePair(Of String, JObject))
        Dim paths As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each entry In files.Properties()
            Dim destination = RuntimeFilePath(runtime, entry.Name)
            If Not paths.Add(destination) Then Throw New InvalidDataException("Duplicate Java runtime path.")
            Select Case CStr(entry.Value("type"))
                Case "directory"
                    Directory.CreateDirectory(ExtendedPath(destination))
                Case "file"
                    downloads.Add(New KeyValuePair(Of String, JObject)(destination, CType(entry.Value("downloads")("raw"), JObject)))
                Case Else
                    Throw New InvalidDataException("Unsupported entry in the Windows Java runtime manifest.")
            End Select
        Next
        Threading.Tasks.Parallel.ForEach(downloads, New Threading.Tasks.ParallelOptions With {.MaxDegreeOfParallelism = 12, .CancellationToken = cancellation},
            Sub(download) EnsureMojangDownload(download.Value, download.Key, cancellation))
        If Not JavaRuns(runtime, major) Then Throw New InvalidOperationException("Downloaded Java " & major & " could not start.")
        WriteTextAtomic(ready, CStr(info("sha1")))
        Return runtime
    End Function

    Private Sub EnsureMojangDownload(info As JObject, destination As String, cancellation As Threading.CancellationToken)
        cancellation.ThrowIfCancellationRequested()
        Dim sha = CStr(info("sha1"))
        Dim address As New Uri(CStr(info("url")), UriKind.Absolute)
        Dim size = CLng(info("size"))
        If address.Scheme <> Uri.UriSchemeHttps OrElse
            (address.Host <> "piston-data.mojang.com" AndAlso address.Host <> "piston-meta.mojang.com" AndAlso address.Host <> "launcher.mojang.com") OrElse
            sha Is Nothing OrElse sha.Length <> 40 OrElse Not sha.All(Function(ch) Uri.IsHexDigit(ch)) OrElse size < 0 Then
            Throw New InvalidDataException("Invalid Mojang Java runtime download metadata.")
        End If
        EnsurePinnedFile(New List(Of String)(), New String() {}, destination, sha, size, address.AbsoluteUri, cancellation)
    End Sub
    Private Function EnsurePinnedManifest(minecraftVersion As String, lockMinecraft As JObject, Optional onlyCandidate As Boolean = False) As String
        Dim sha = If(CStr(lockMinecraft("manifest_sha1")), "").ToLowerInvariant()
        If sha.Length <> 40 OrElse Not sha.All(Function(ch) Uri.IsHexDigit(ch)) Then Throw New InvalidDataException("Horizon does not specify a valid Minecraft manifest checksum.")
        Dim folder = Path.Combine(CacheDir, "minecraft", minecraftVersion)
        Dim target = Path.Combine(folder, sha & ".json")
        If IO.File.Exists(target) AndAlso String.Equals(Sha1File(target), sha, StringComparison.OrdinalIgnoreCase) Then Return target
        If IO.File.Exists(target) Then IO.File.Delete(target)
        Dim known = Path.Combine(minecraftVersion, minecraftVersion & ".json")
        If Not onlyCandidate Then
            Try
                Dim candidate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "horizon-launcher", "minecraft", "versions", known)
                If IO.File.Exists(candidate) AndAlso String.Equals(Sha1File(candidate), sha, StringComparison.OrdinalIgnoreCase) Then
                    Directory.CreateDirectory(folder)
                    IO.File.Copy(candidate, target, True)
                    Return target
                End If
            Catch
            End Try
        End If
        Dim address = "https://piston-meta.mojang.com/v1/packages/" & sha & "/" & minecraftVersion & ".json"
        DownloadVerified(Client, address, target, -1, sha, "SHA1", Nothing)
        Return target
    End Function

    <Runtime.InteropServices.DllImport("kernel32.dll", CharSet:=Runtime.InteropServices.CharSet.Unicode, SetLastError:=True)>
    Private Shared Function CreateHardLinkW(newName As String, existingName As String, security As IntPtr) As Boolean
    End Function

    Private Shared Function PlaceVerifiedFile(source As String, target As String, sha1 As String, size As Long) As Boolean
        Try
            If IO.File.Exists(ExtendedPath(target)) AndAlso New IO.FileInfo(ExtendedPath(target)).Length = size AndAlso String.Equals(Sha1File(target), sha1, StringComparison.OrdinalIgnoreCase) Then Return True
            If IO.File.Exists(ExtendedPath(target)) Then IO.File.Delete(ExtendedPath(target))
            If Not IO.File.Exists(ExtendedPath(source)) OrElse New IO.FileInfo(ExtendedPath(source)).Length <> size Then Return False
            If Not String.Equals(Sha1File(source), sha1, StringComparison.OrdinalIgnoreCase) Then Return False
            Directory.CreateDirectory(ExtendedPath(IO.Path.GetDirectoryName(target)))
            Try
                If CreateHardLinkW(ExtendedPath(target), ExtendedPath(source), IntPtr.Zero) Then Return True
            Catch
            End Try
            IO.File.Copy(ExtendedPath(source), ExtendedPath(target), True)
            Return True
        Catch
            Return False
        End Try
    End Function

    Private Shared Function KnownMinecraftFolders(candidateBase As String, Optional onlyCandidate As Boolean = False) As List(Of String)
        Dim candidates As New List(Of String)
        If Not String.IsNullOrWhiteSpace(candidateBase) Then candidates.Add(candidateBase)
        If onlyCandidate Then
            Dim only As New List(Of String)
            If Not String.IsNullOrWhiteSpace(candidateBase) Then only.Add(IO.Path.GetFullPath(candidateBase))
            Return only
        End If
        Try
            If Not String.IsNullOrWhiteSpace(McFolderSelected) Then candidates.Add(McFolderSelected)
        Catch
        End Try
        Try
            candidates.Add(IO.Path.Combine(Paths.Base, ".minecraft"))
        Catch
        End Try
        Try
            candidates.Add(IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft"))
        Catch
        End Try
        Try
            For Each folder In McFolderList
                If folder IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(folder.Location) Then candidates.Add(folder.Location)
            Next
        Catch
        End Try
        Try
            candidates.Add(IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "horizon-launcher", "minecraft"))
        Catch
        End Try
        Dim result As New List(Of String)
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each candidate In candidates
            Try
                If String.IsNullOrWhiteSpace(candidate) Then Continue For
                Dim full = IO.Path.GetFullPath(candidate)
                If seen.Add(full) Then result.Add(full)
            Catch
            End Try
        Next
        Return result
    End Function

    Private Function EnsurePinnedFile(roots As List(Of String), relativePaths As String(), target As String, sha1 As String, size As Long, address As String, Optional cancellation As Threading.CancellationToken = Nothing) As String
        If IO.File.Exists(ExtendedPath(target)) AndAlso New IO.FileInfo(ExtendedPath(target)).Length = size AndAlso String.Equals(Sha1File(target), sha1, StringComparison.OrdinalIgnoreCase) Then Return target
        For Each baseFolder In roots
            For Each relative In relativePaths
                Dim source = IO.Path.Combine(baseFolder, relative)
                Try
                    If String.Equals(IO.Path.GetFullPath(source), IO.Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase) Then Continue For
                    If PlaceVerifiedFile(source, target, sha1, size) Then Return target
                Catch
                End Try
            Next
        Next
        For attempt = 1 To 3
            Try
                cancellation.ThrowIfCancellationRequested()
                DownloadVerified(Client, address, target, size, sha1, "SHA1", Sub(received, total) cancellation.ThrowIfCancellationRequested())
                Return target
            Catch ex As Exception When attempt < 3 AndAlso (TypeOf ex Is HttpRequestException OrElse TypeOf ex Is Net.WebException OrElse TypeOf ex Is Threading.Tasks.TaskCanceledException)
                Threading.Thread.Sleep(250 * attempt)
            End Try
        Next
        Throw New IOException("Download failed: " & Path.GetFileName(target))
    End Function

    Private Function PreparePinnedInputs(minecraftVersion As String, manifestPath As String, candidateBase As String, progress As Action(Of String), Optional onlyCandidate As Boolean = False) As PinnedInputs
        Dim manifest = JObject.Parse(IO.File.ReadAllText(manifestPath))
        Dim baseInputs = IO.Path.Combine(CacheDir, "minecraft", minecraftVersion)
        Dim libraries = IO.Path.Combine(baseInputs, "libraries")
        Dim assets = IO.Path.Combine(baseInputs, "assets")
        Dim clientJar = IO.Path.Combine(baseInputs, "client.jar")
        Directory.CreateDirectory(libraries)
        Directory.CreateDirectory(IO.Path.Combine(assets, "indexes"))
        Directory.CreateDirectory(IO.Path.Combine(assets, "objects"))
        Dim roots = KnownMinecraftFolders(candidateBase, onlyCandidate)
        Dim client = TryCast(manifest("downloads")?("client"), JObject)
        If client Is Nothing Then Throw New InvalidDataException("Minecraft " & minecraftVersion & " manifest has no client jar.")
        progress?.Invoke(HText("正在整理 Minecraft ") & minecraftVersion & HText(" 的客户端文件……"))
        Dim clientPaths = New String() {IO.Path.Combine("versions", minecraftVersion, minecraftVersion & ".jar")}
        EnsurePinnedFile(roots, clientPaths, clientJar, CStr(client("sha1")).ToLowerInvariant(), CLng(Val(client("size")?.ToString)), CStr(client("url")))
        progress?.Invoke(HText("正在整理 Minecraft ") & minecraftVersion & HText(" 的游戏支持库（缺失项可能从 Mojang 下载）……"))
        Dim libraryTokens = TryCast(manifest("libraries"), JArray)
        If libraryTokens IsNot Nothing Then
            Dim artifacts = libraryTokens.OfType(Of JObject)().Select(Function(library) TryCast(library("downloads")?("artifact"), JObject)).
                Where(Function(artifact) artifact IsNot Nothing).
                GroupBy(Function(artifact) CStr(artifact("path")), StringComparer.OrdinalIgnoreCase).
                Select(Function(group) group.First()).ToList()
            Threading.Tasks.Parallel.ForEach(artifacts, New Threading.Tasks.ParallelOptions With {.MaxDegreeOfParallelism = 12},
            Sub(artifact)
                Dim rel = CStr(artifact("path")).Replace("/"c, "\"c)
                If String.IsNullOrWhiteSpace(rel) OrElse IO.Path.IsPathRooted(rel) OrElse rel.Split("\"c).Any(Function(part) part = "..") Then Throw New InvalidDataException("Invalid Minecraft library path.")
                Dim target = IO.Path.Combine(libraries, rel)
                Dim candidates = New String() {IO.Path.Combine("libraries", rel)}
                EnsurePinnedFile(roots, candidates, target, CStr(artifact("sha1")).ToLowerInvariant(), CLng(Val(artifact("size")?.ToString)), CStr(artifact("url")))
            End Sub)
        End If
        Dim assetIndex = TryCast(manifest("assetIndex"), JObject)
        If assetIndex Is Nothing Then Throw New InvalidDataException("Minecraft " & minecraftVersion & " manifest has no asset index.")
        Dim assetId = CStr(assetIndex("id"))
        Dim assetRel = assetId & ".json"
        Dim assetIndexPath = IO.Path.Combine(assets, "indexes", assetRel)
        EnsurePinnedFile(roots, New String() {IO.Path.Combine("assets", "indexes", assetRel)}, assetIndexPath,
            CStr(assetIndex("sha1")).ToLowerInvariant(), CLng(Val(assetIndex("size")?.ToString)), CStr(assetIndex("url")))
        Dim assetDocument = JObject.Parse(IO.File.ReadAllText(assetIndexPath))
        Dim objects = TryCast(assetDocument("objects"), JObject)
        If objects IsNot Nothing Then
            progress?.Invoke(HText("正在整理 Minecraft 资源文件（首次会复用已有文件并下载缺失项）……"))
            Dim uniqueObjects = objects.Properties().Select(Function(entry) TryCast(entry.Value, JObject)).
                Where(Function(entry) entry IsNot Nothing).
                GroupBy(Function(entry) CStr(entry("hash")), StringComparer.OrdinalIgnoreCase).
                Select(Function(group) group.First()).ToList()
            Threading.Tasks.Parallel.ForEach(uniqueObjects, New Threading.Tasks.ParallelOptions With {.MaxDegreeOfParallelism = 12},
            Sub(value)
                Dim hash = If(CStr(value("hash")), "").ToLowerInvariant()
                Dim size = CLng(Val(value("size")?.ToString))
                If hash.Length <> 40 OrElse size < 0 OrElse Not hash.All(Function(ch) Uri.IsHexDigit(ch)) Then Throw New InvalidDataException("Invalid Minecraft asset hash or size.")
                Dim rel = IO.Path.Combine(hash.Substring(0, 2), hash)
                Dim target = IO.Path.Combine(assets, "objects", rel)
                Dim address = "https://resources.download.minecraft.net/" & hash.Substring(0, 2) & "/" & hash
                EnsurePinnedFile(roots, New String() {IO.Path.Combine("assets", "objects", rel)}, target, hash, size, address)
            End Sub)
        End If
        Return New PinnedInputs With {.LibrariesDir = libraries, .AssetsDir = assets, .ClientJar = clientJar}
    End Function

    Private Function EnsureServerJar(minecraftBase As String, minecraftVersion As String, Optional manifestOverride As String = Nothing, Optional progress As Action(Of String) = Nothing, Optional onlyCandidate As Boolean = False) As String
        Dim manifestPath = If(String.IsNullOrWhiteSpace(manifestOverride), Path.Combine(minecraftBase, "versions", minecraftVersion, minecraftVersion & ".json"), manifestOverride)
        Dim manifest = JObject.Parse(IO.File.ReadAllText(manifestPath))
        Dim server = TryCast(manifest("downloads")?("server"), JObject)
        If server Is Nothing Then Throw New InvalidDataException("Minecraft " & minecraftVersion & " does not provide a server jar.")
        Dim url = CStr(server("url"))
        Dim sha1 = CStr(server("sha1")).ToLowerInvariant()
        Dim size = CLng(Val(server("size")?.ToString))
        Dim folder = Path.Combine(CacheDir, "server-jars")
        Directory.CreateDirectory(folder)
        Dim target = Path.Combine(folder, minecraftVersion & ".jar")
        If IO.File.Exists(target) AndAlso String.Equals(Sha1File(target), sha1, StringComparison.OrdinalIgnoreCase) Then Return target
        If IO.File.Exists(target) Then IO.File.Delete(target)
        Dim known As New List(Of String)
        Try
            known.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "horizon-launcher", "server-jars", minecraftVersion & ".jar"))
        Catch
        End Try
        For Each candidate In If(onlyCandidate, Enumerable.Empty(Of String)(), known)
            If IO.File.Exists(candidate) AndAlso String.Equals(Sha1File(candidate), sha1, StringComparison.OrdinalIgnoreCase) Then
                IO.File.Copy(candidate, target, True)
                Return target
            End If
        Next
        progress?.Invoke(HText("正在下载 Minecraft ") & minecraftVersion & HText(" 服务端文件……"))
        DownloadVerified(Client, url, target, size, sha1, "SHA1", Nothing)
        Return target
    End Function

    Private Function CheckResources(versionDir As String, resourcesDir As String) As Tuple(Of Integer, String, String)
        Dim binary = Path.Combine(versionDir, "horizon-prepare.exe")
        If Not IO.File.Exists(binary) Then Throw New FileNotFoundException(HText("Horizon 的 horizon-prepare.exe 不存在。"), binary)
        Return RunProcess(binary, "--check --root " & QuoteArgument(versionDir) & " --output " & QuoteArgument(resourcesDir), versionDir, 120000)
    End Function

    Public Function PrepareResources(build As InstalledBuild, Optional minecraftBaseOverride As String = Nothing, Optional javaHomeOverride As String = Nothing, Optional progress As Action(Of String) = Nothing, Optional onlyCandidateBase As Boolean = False) As String
        If build Is Nothing Then Throw New ArgumentNullException(NameOf(build))
        Dim installed = GetInstalledBuild(build.Tag)
        If installed Is Nothing Then Throw New InvalidOperationException(HText("Horizon 版本尚未安装：") & build.Tag)
        Dim versionDir = installed.VersionDir
        Dim resources = Path.Combine(ResourcesDir, installed.BuildTag)
        Dim check = CheckResources(versionDir, resources)
        If check.Item1 = 0 Then Return resources
        Dim minecraftVersion = installed.MinecraftVersion
        If String.IsNullOrWhiteSpace(minecraftVersion) Then minecraftVersion = "26.3"
        Dim lock = JObject.Parse(IO.File.ReadAllText(Path.Combine(versionDir, "research-lock.json")))
        Dim acceptedManifests As New List(Of String)
        Dim lockMinecraft = TryCast(lock("minecraft"), JObject)
        If lockMinecraft IsNot Nothing Then
            Dim primary = CStr(lockMinecraft("manifest_sha1"))
            If Not String.IsNullOrWhiteSpace(primary) Then acceptedManifests.Add(primary)
            Dim acceptedTokens = TryCast(lockMinecraft("accepted_manifest_sha1"), JArray)
            If acceptedTokens IsNot Nothing Then
                For Each item In acceptedTokens
                    Dim value = item.ToString
                    If Not String.IsNullOrWhiteSpace(value) Then acceptedManifests.Add(value)
                Next
            End If
        End If
        If Not ValidTag(minecraftVersion) OrElse lockMinecraft Is Nothing Then
            Throw New InvalidDataException("The Horizon build does not identify its Minecraft dependencies.")
        End If
        Dim minecraftBase = minecraftBaseOverride
        If String.IsNullOrWhiteSpace(minecraftBase) AndAlso Not onlyCandidateBase Then minecraftBase = FindMinecraftBase(minecraftVersion, Nothing, acceptedManifests)
        If String.IsNullOrWhiteSpace(minecraftBase) AndAlso Not onlyCandidateBase Then minecraftBase = FindMinecraftBase(minecraftVersion)
        If String.IsNullOrWhiteSpace(minecraftBase) Then minecraftBase = Path.Combine(CacheDir, "minecraft", minecraftVersion)
        Directory.CreateDirectory(minecraftBase)
        Dim candidateManifest = Path.Combine(minecraftBase, "versions", minecraftVersion, minecraftVersion & ".json")
        Dim manifestPath As String
        If IO.File.Exists(candidateManifest) AndAlso acceptedManifests.Contains(Sha1File(candidateManifest), StringComparer.OrdinalIgnoreCase) Then
            manifestPath = candidateManifest
        Else
            progress?.Invoke(HText("正在下载 Horizon 所需的 Minecraft 版本清单……"))
            manifestPath = EnsurePinnedManifest(minecraftVersion, lockMinecraft, onlyCandidateBase)
        End If
        Dim manifest = JObject.Parse(IO.File.ReadAllText(manifestPath))
        Dim requiredJava = CInt(Val(lockMinecraft("java_major")?.ToString))
        If requiredJava <= 0 Then requiredJava = CInt(Val(manifest("javaVersion")?("majorVersion")?.ToString))
        If requiredJava <= 0 Then requiredJava = 25
        Dim javaHome = javaHomeOverride
        If String.IsNullOrWhiteSpace(javaHome) AndAlso Not onlyCandidateBase Then
            Dim existingJava = FindJavaHome(requiredJava)
            If Not String.IsNullOrWhiteSpace(existingJava) AndAlso JavaRuns(existingJava, requiredJava) Then javaHome = existingJava
        End If
        If String.IsNullOrWhiteSpace(javaHome) Then
            javaHome = EnsureManagedJava(requiredJava, CStr(manifest("javaVersion")?("component")), progress)
        End If
        Dim pinnedInputs = PreparePinnedInputs(minecraftVersion, manifestPath, minecraftBase, progress, onlyCandidateBase)
        Dim jar = EnsureServerJar(minecraftBase, minecraftVersion, manifestPath, progress, onlyCandidateBase)
        progress?.Invoke(HText("正在生成 Horizon 游戏资源……"))
        Dim arguments = "--prepare --complete --root " & QuoteArgument(versionDir) & " --output " & QuoteArgument(resources) &
            " --minecraft-dir " & QuoteArgument(minecraftBase) & " --server-jar " & QuoteArgument(jar) &
            " --version-json " & QuoteArgument(manifestPath) & " --client-jar " & QuoteArgument(pinnedInputs.ClientJar) &
            " --libraries-dir " & QuoteArgument(pinnedInputs.LibrariesDir) & " --assets-dir " & QuoteArgument(pinnedInputs.AssetsDir) &
            " --java-home " & QuoteArgument(javaHome) & " --progress json"
        Dim run = RunProcess(Path.Combine(versionDir, "horizon-prepare.exe"), arguments, versionDir, 15 * 60 * 1000)
        If run.Item1 <> 0 Then
            Dim detail = (run.Item2.Trim & vbCrLf & run.Item3.Trim).Trim
            If detail.Length > 1800 Then detail = detail.Substring(detail.Length - 1800)
            Throw New InvalidOperationException(HText("准备 Horizon 资源失败（退出码 ") & run.Item1 & "）：" & detail)
        End If
        Dim verify = CheckResources(versionDir, resources)
        If verify.Item1 <> 0 Then Throw New InvalidOperationException(HText("Horizon 资源准备后仍未通过检查：") & verify.Item2.Trim)
        Return resources
    End Function

    Public Shared Function BuildSessionJson(session As LaunchSession) As String
        If session Is Nothing OrElse session.UserType <> "msa" Then Throw New InvalidOperationException(HText("Rust 版不支持离线启动"))
        If String.IsNullOrWhiteSpace(session.Name) OrElse String.IsNullOrWhiteSpace(session.Uuid) OrElse
           String.IsNullOrWhiteSpace(session.AccessToken) Then
            Throw New ArgumentException("A Horizon Microsoft session needs a name, UUID and access token.")
        End If
        Dim value As New JObject From {
            {"name", session.Name.Trim()},
            {"uuid", session.Uuid.Replace("-", "").Trim()},
            {"access_token", session.AccessToken.Trim()},
            {"user_type", "msa"}
        }
        If Not String.IsNullOrWhiteSpace(session.Xuid) Then value("xuid") = session.Xuid.Trim()
        Return value.ToString(Newtonsoft.Json.Formatting.None)
    End Function

    Public Function Launch(build As InstalledBuild, Optional minecraftBaseOverride As String = Nothing, Optional javaHomeOverride As String = Nothing, Optional playerNameOverride As String = Nothing, Optional startProcess As Boolean = True, Optional preparedResources As String = Nothing, Optional session As LaunchSession = Nothing) As LaunchPlan
        Dim sessionJson = BuildSessionJson(session)
        Dim installed = If(build Is Nothing, Nothing, GetInstalledBuild(build.Tag))
        If installed Is Nothing Then Throw New InvalidOperationException(HText("Horizon 版本尚未安装。"))
        Dim resources = If(String.IsNullOrWhiteSpace(preparedResources), PrepareResources(installed, minecraftBaseOverride, javaHomeOverride), preparedResources)
        Dim instanceGameDir = installed.GameDir
        Directory.CreateDirectory(instanceGameDir)
        Dim arguments = BuildLaunchArguments(resources, instanceGameDir, session.Name.Trim()) & " --session-stdin"
        Dim plan As New LaunchPlan With {
            .Executable = Path.Combine(installed.VersionDir, "horizon-client.exe"),
            .Arguments = arguments, .WorkingDirectory = instanceGameDir, .ResourcesDirectory = resources
        }
        If Not IO.File.Exists(plan.Executable) Then Throw New FileNotFoundException(HText("Horizon 客户端不存在。"), plan.Executable)
        If startProcess Then
            Dim info As New ProcessStartInfo(plan.Executable, plan.Arguments) With {
                .UseShellExecute = False, .WorkingDirectory = instanceGameDir, .CreateNoWindow = True,
                .RedirectStandardInput = True
            }
            info.EnvironmentVariables("HORIZON_HOME") = instanceGameDir
            plan.StartedProcess = Process.Start(info)
            Try
                Using writer = plan.StartedProcess.StandardInput
                    writer.Write(sessionJson)
                End Using
            Catch
                Try
                    If plan.StartedProcess IsNot Nothing AndAlso Not plan.StartedProcess.HasExited Then plan.StartedProcess.Kill()
                Catch
                End Try
                Throw
            End Try
        End If
        Return plan
    End Function

#End Region

End Class

''' <summary>
''' 启动页与资源页共用的 Horizon 入口。
''' </summary>
Public NotInheritable Class HorizonIntegration
    Public Const RootFolderName As String = ".horizionminecraft"
    Private Const SelectionKey As String = "SystemJimmHorizonVersion"
    Private Const FavoritesKey As String = "SystemJimmHorizonFavorites"
    Private Shared ReadOnly StoreLazy As New Lazy(Of HorizonStore)(Function() New HorizonStore(IO.Path.Combine(Paths.Base, RootFolderName)))
    Private Shared _selected As HorizonStore.InstalledBuild
    Private Shared _selectionLoaded As Boolean
    Private Shared _launchBusy As Boolean
    Private Shared ReadOnly Gate As New Object

    Public Shared ReadOnly Property Store As HorizonStore
        Get
            Return StoreLazy.Value
        End Get
    End Property

    Public Shared Function InstalledBuilds() As List(Of HorizonStore.InstalledBuild)
        Return Store.GetInstalledBuilds()
    End Function

    Public Shared Function FavoriteIds() As HashSet(Of String)
        Dim result As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Try
            For Each value In Settings.Get(Of String)(FavoritesKey).Split("|"c)
                Dim tag = value.Trim
                If tag <> "" Then result.Add(tag)
            Next
        Catch
        End Try
        Return result
    End Function

    Public Shared Function IsFavorite(tag As String) As Boolean
        Return Not String.IsNullOrWhiteSpace(tag) AndAlso FavoriteIds().Contains(tag)
    End Function

    Public Shared Sub SetFavorite(tag As String, favorite As Boolean)
        If String.IsNullOrWhiteSpace(tag) Then Return
        Dim favorites = FavoriteIds()
        If favorite Then favorites.Add(tag) Else favorites.Remove(tag)
        Settings.Set(FavoritesKey, String.Join("|", favorites.OrderBy(Function(value) value, StringComparer.OrdinalIgnoreCase)))
    End Sub

    Public Shared Function SelectedBuild() As HorizonStore.InstalledBuild
        SyncLock Gate
            If _selectionLoaded Then Return _selected
            _selectionLoaded = True
            Try
                Dim saved = Settings.Get(Of String)(SelectionKey)
                If Not String.IsNullOrWhiteSpace(saved) Then _selected = Store.GetInstalledBuild(saved)
            Catch
                _selectionLoaded = False
            End Try
            Return _selected
        End SyncLock
    End Function

    Public Shared Sub SelectBuild(tag As String)
        Dim found = If(String.IsNullOrWhiteSpace(tag), Nothing, Store.GetInstalledBuild(tag))
        SyncLock Gate
            _selected = found
            _selectionLoaded = True
        End SyncLock
        Settings.Set(SelectionKey, If(found Is Nothing, "", found.Tag))
        If found IsNot Nothing Then LunarIntegration.SelectProfile(Nothing)
    End Sub

    Public Shared Sub Invalidate()
        SyncLock Gate
            _selected = Nothing
            _selectionLoaded = False
        End SyncLock
    End Sub

    Public Shared Function DeleteBuild(tag As String) As Boolean
        Dim selected = SelectedBuild()
        Dim wasSelected = selected IsNot Nothing AndAlso String.Equals(selected.Tag, tag, StringComparison.OrdinalIgnoreCase)
        Dim deleted = Store.DeleteBuild(tag)
        If Not deleted Then Return False
        SetFavorite(tag, False)
        SyncLock Gate
            _selected = Nothing
            _selectionLoaded = False
        End SyncLock
        If wasSelected Then Settings.Set(SelectionKey, "")
        Return True
    End Function

    Public Shared Property LaunchBusy As Boolean
        Get
            Return _launchBusy
        End Get
        Set(value As Boolean)
            _launchBusy = value
        End Set
    End Property

    Public Shared ReadOnly Property HorizonLogo As String
        Get
            Return PathImage & "Icons/Horizon.png"
        End Get
    End Property

End Class
