Imports Microsoft.Win32
Imports System.Runtime.InteropServices
Imports System.Text.RegularExpressions
Imports System.Security.Cryptography

Public NotInheritable Class LunarIntegration
    Private Sub New()
    End Sub

    Private Const CatalogUrl As String = "https://api.lunarclientprod.com/launcher/metadata/versions/lunar?branch=master"
    Private Const InstallerFeed As String = "https://launcherupdates.lunarclientcdn.com/latest-ow.yml"
    Private Const SelectionKey As String = "SystemJimmLunarProfile"
    Private Shared CachedSelection As Profile
    Private Shared SelectionLoaded As Boolean
    Private Shared ReadOnly Client As New HttpClient With {.Timeout = TimeSpan.FromSeconds(12)}
    Private Shared ReadOnly VersionPattern As New Regex("^\d+\.\d+[0-9A-Za-z._-]{0,45}$")

    Public NotInheritable Class Profile
        Public ReadOnly Id As Guid
        Public ReadOnly Name As String
        Public ReadOnly GameVersion As String
        Public ReadOnly ModuleId As String
        Public ReadOnly ModsRoot As String

        Public Sub New(id As Guid, name As String, gameVersion As String, moduleId As String, modsDirectory As String)
            Me.Id = id
            Me.Name = If(String.IsNullOrWhiteSpace(name), gameVersion, name)
            Me.GameVersion = gameVersion
            Me.ModuleId = moduleId
            Me.ModsRoot = modsDirectory
        End Sub
    End Class

    Public Shared Function FindLauncher() As String
        Using registration = Registry.CurrentUser.OpenSubKey("Software\Classes\lunarclient\shell\open\command")
            Dim command = TryCast(registration?.GetValue(Nothing), String)
            If Not String.IsNullOrEmpty(command) Then
                Dim registered = Regex.Match(command, "^\s*""([^""]+)""")
                If registered.Success Then
                    Dim candidate = Environment.ExpandEnvironmentVariables(registered.Groups(1).Value)
                    If IO.Path.IsPathRooted(candidate) AndAlso IO.Path.GetFileName(candidate).Equals("Lunar Client.exe", StringComparison.OrdinalIgnoreCase) AndAlso File.Exists(candidate) Then Return candidate
                End If
            End If
        End Using
        Dim defaultPath = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Lunar Client", "Lunar Client.exe")
        Return If(File.Exists(defaultPath), defaultPath, Nothing)
    End Function

    Public Shared Function SelectedProfile() As Profile
        If SelectionLoaded Then Return CachedSelection
        SelectionLoaded = True
        Dim id As Guid
        If Guid.TryParse(Settings.Get(Of String)(SelectionKey), id) AndAlso FindLauncher() IsNot Nothing Then
            Try
                CachedSelection = ReadProfiles().FirstOrDefault(Function(item) item.Id = id)
            Catch ex As IOException
                SelectionLoaded = False
            End Try
        End If
        Return CachedSelection
    End Function

    Private Const FavoritesKey As String = "SystemJimmLunarFavorites"

    Friend Shared Function ParseFavorites(value As String) As HashSet(Of Guid)
        Dim favorites As New HashSet(Of Guid)
        For Each item In If(value, "").Split("|"c)
            Dim id As Guid
            If Guid.TryParseExact(item, "D", id) Then favorites.Add(id)
        Next
        Return favorites
    End Function

    Friend Shared Function FavoriteIds() As HashSet(Of Guid)
        Return ParseFavorites(Settings.Get(Of String)(FavoritesKey))
    End Function

    Friend Shared Sub SetFavorite(id As Guid, favorite As Boolean)
        Dim favorites = FavoriteIds()
        If favorite Then
            favorites.Add(id)
        Else
            favorites.Remove(id)
        End If
        Settings.Set(FavoritesKey, String.Join("|", favorites.Select(Function(value) value.ToString("D")).OrderBy(Function(value) value, StringComparer.Ordinal)))
    End Sub

    Friend Shared Function ModLoaderFor(profile As Profile) As ModLoaders
        Dim loader = If(profile?.ModuleId, "").ToLowerInvariant()
        If loader.StartsWith("vanilla-", StringComparison.Ordinal) Then loader = loader.Substring("vanilla-".Length)
        Select Case loader
            Case "fabric" : Return ModLoaders.Fabric
            Case "forge" : Return ModLoaders.Forge
            Case "neoforge" : Return ModLoaders.NeoForge
            Case Else : Return ModLoaders.None
        End Select
    End Function

    Friend Shared Function ModsFolderFor(profile As Profile) As String
        Dim folder = profile?.ModsRoot
        If String.IsNullOrWhiteSpace(folder) Then Return Nothing
        Try
            Dim root = IO.Path.GetPathRoot(folder)
            If String.IsNullOrEmpty(root) OrElse root.Length < 3 Then Return Nothing
            If Not VersionPattern.IsMatch(profile.GameVersion) Then Return Nothing
            Dim loader = If(profile.ModuleId, "").ToLowerInvariant()
            If loader.StartsWith("vanilla-", StringComparison.Ordinal) Then loader = loader.Substring("vanilla-".Length)
            Select Case loader
                Case "fabric", "forge", "neoforge", "quilt"
                Case Else
                    loader = "ichor"
            End Select
            ' Lunar stores the root in SQLite but scans the loader and exact version subfolder.
            Return IO.Path.Combine(IO.Path.GetFullPath(folder), loader & "-" & profile.GameVersion)
        Catch ex As ArgumentException
            Return Nothing
        Catch ex As NotSupportedException
            Return Nothing
        End Try
    End Function

    Public Shared Sub SelectProfile(profile As Profile)
        CachedSelection = profile
        SelectionLoaded = True
        Settings.Set(SelectionKey, If(profile?.Id.ToString("D"), ""))
    End Sub

    Public Shared Async Function VersionDefinition(profile As Profile) As Task(Of (String, String, String, String))
        Dim catalog = JObject.Parse(Await Client.GetStringAsync(CatalogUrl).ConfigureAwait(False))
        For Each group In catalog("versions").OfType(Of JObject)()
            Dim version = group("subversions").OfType(Of JObject)().FirstOrDefault(Function(entry) CStr(entry("id")) = profile.GameVersion)
            If version Is Nothing Then Continue For
            Dim lunarModule = version("modules").OfType(Of JObject)().FirstOrDefault(Function(entry) CStr(entry("id")) = profile.ModuleId)
            Return (CStr(group("name")), CStr(group("description")), CStr(lunarModule?("name")), CStr(lunarModule?("description")))
        Next
        Return (Nothing, Nothing, Nothing, Nothing)
    End Function

    Public Shared Function InstallerInfo(manifest As String) As (Uri, Byte())
        Dim file = Regex.Match(manifest, "(?m)^path:[ \t]+(Lunar Client v[0-9]+\.[0-9]+\.[0-9]+-ow\.exe)[ \t]*\r?$")
        Dim sha = Regex.Match(manifest, "(?m)^sha512:[ \t]+([A-Za-z0-9+/]{86}==)[ \t]*\r?$")
        If Not file.Success OrElse Not sha.Success Then Throw New InvalidDataException("Unsupported Lunar installer manifest")
        Return (New Uri(New Uri(InstallerFeed), Uri.EscapeDataString(file.Groups(1).Value)), Convert.FromBase64String(sha.Groups(1).Value))
    End Function

    Public Shared Async Function DownloadInstaller() As Task(Of String)
        Dim info = InstallerInfo(Await Client.GetStringAsync(InstallerFeed).ConfigureAwait(False))
        Using timeout As New CancellationTokenSource(TimeSpan.FromMinutes(5)),
              response = Await Client.GetAsync(info.Item1, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(False)
            response.EnsureSuccessStatusCode()
            Const maxBytes As Long = 256L * 1024 * 1024
            If response.RequestMessage.RequestUri.Scheme <> "https" OrElse
                (response.RequestMessage.RequestUri.Host <> "launcherupdates.lunarclientcdn.com" AndAlso
                 response.RequestMessage.RequestUri.Host <> "launcher-releases.lunarclientprod.com") OrElse
                response.Content.Headers.ContentLength.GetValueOrDefault() > maxBytes Then Throw New InvalidDataException("Invalid Lunar installer response")
            Dim folder = IO.Path.Combine(IO.Path.GetTempPath(), "JimmCL-Lunar-" & Guid.NewGuid().ToString("N"))
            Directory.CreateDirectory(folder)
            Dim target = IO.Path.Combine(folder, "Lunar Client Installer.exe")
            Try
                Using source = Await response.Content.ReadAsStreamAsync().ConfigureAwait(False),
                      destination As New FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                    Dim buffer(65535) As Byte, total As Long
                    While True
                        Dim count = Await source.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(False)
                        If count = 0 Then Exit While
                        total += count
                        If total > maxBytes Then Throw New InvalidDataException("Lunar installer is too large")
                        Await destination.WriteAsync(buffer, 0, count, timeout.Token).ConfigureAwait(False)
                    End While
                End Using
                Using source = File.OpenRead(target), sha = SHA512.Create()
                    If Not sha.ComputeHash(source).SequenceEqual(info.Item2) Then Throw New InvalidDataException("Lunar installer SHA-512 mismatch")
                End Using
                Return target
            Catch
                If File.Exists(target) Then File.Delete(target)
                Directory.Delete(folder)
                Throw
            End Try
        End Using
    End Function

    Public Shared Function ReadProfiles(Optional dbPath As String = Nothing) As List(Of Profile)
        If dbPath Is Nothing Then
            dbPath = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".lunarclient", "db", "profiles.db")
        End If
        Dim result As New List(Of Profile)
        If Not File.Exists(dbPath) Then Return result

        Dim db As IntPtr, statement As IntPtr
        Try
            If sqlite3_open_v2(Utf8(dbPath), db, 1, IntPtr.Zero) <> 0 Then Throw New IOException("Could not read Lunar profiles")
            sqlite3_busy_timeout(db, 1500)
            Const query As String = "SELECT id, name, game_version, lunar_module, mods_directory FROM profiles WHERE type = 'lunar' AND temporary_of IS NULL ORDER BY last_played_at DESC, name COLLATE NOCASE LIMIT 300"
            If sqlite3_prepare_v2(db, Utf8(query), -1, statement, IntPtr.Zero) <> 0 Then Throw New IOException("Unsupported Lunar profile database")
            Dim status = sqlite3_step(statement)
            While status = 100
                Dim id As Guid, version = Column(statement, 2)
                If Guid.TryParseExact(Column(statement, 0), "D", id) AndAlso version IsNot Nothing AndAlso VersionPattern.IsMatch(version) Then
                    result.Add(New Profile(id, Column(statement, 1), version, Column(statement, 3), Column(statement, 4)))
                End If
                status = sqlite3_step(statement)
            End While
            If status <> 101 Then Throw New IOException("Lunar profile database is busy")
        Finally
            If statement <> IntPtr.Zero Then sqlite3_finalize(statement)
            If db <> IntPtr.Zero Then sqlite3_close(db)
        End Try
        Return result
    End Function

    Public Shared Function LaunchArguments(id As Guid) As String
        Return "--launch=" & id.ToString("D") & " --show-window"
    End Function

    Public Shared Sub StartProfile(exe As String, id As Guid)
        StartLauncher(exe, LaunchArguments(id))
    End Sub

    Public Shared Sub OpenVersions(exe As String)
        StartLauncher(exe, "-- ""lunarclient://switch-route?route=%2Fversions%2Flunar""")
    End Sub

    Public Shared Sub OpenProfileMods(exe As String, id As Guid)
        Dim route = Uri.EscapeDataString("/versions/lunar/" & id.ToString("D") & "/mods")
        StartLauncher(exe, "-- ""lunarclient://switch-route?route=" & route & """")
    End Sub

    Private Shared Sub StartLauncher(exe As String, args As String)
        If String.IsNullOrEmpty(exe) OrElse Not File.Exists(exe) Then Throw New FileNotFoundException("Lunar Client is not installed")
        Using launched = Process.Start(New ProcessStartInfo(exe, args) With {.UseShellExecute = False, .WorkingDirectory = IO.Path.GetDirectoryName(exe)})
        End Using
    End Sub

    Private Shared Function Utf8(value As String) As Byte()
        Return Encoding.UTF8.GetBytes(value & ChrW(0))
    End Function

    Private Shared Function Column(statement As IntPtr, index As Integer) As String
        Return Marshal.PtrToStringUni(sqlite3_column_text16(statement, index))
    End Function

    <DllImport("winsqlite3.dll", CallingConvention:=CallingConvention.Cdecl)>
    Private Shared Function sqlite3_open_v2(filename As Byte(), ByRef db As IntPtr, flags As Integer, vfs As IntPtr) As Integer
    End Function
    <DllImport("winsqlite3.dll", CallingConvention:=CallingConvention.Cdecl)>
    Private Shared Function sqlite3_busy_timeout(db As IntPtr, milliseconds As Integer) As Integer
    End Function
    <DllImport("winsqlite3.dll", CallingConvention:=CallingConvention.Cdecl)>
    Private Shared Function sqlite3_prepare_v2(db As IntPtr, sql As Byte(), size As Integer, ByRef statement As IntPtr, tail As IntPtr) As Integer
    End Function
    <DllImport("winsqlite3.dll", CallingConvention:=CallingConvention.Cdecl)>
    Private Shared Function sqlite3_step(statement As IntPtr) As Integer
    End Function
    <DllImport("winsqlite3.dll", CallingConvention:=CallingConvention.Cdecl)>
    Private Shared Function sqlite3_column_text16(statement As IntPtr, index As Integer) As IntPtr
    End Function
    <DllImport("winsqlite3.dll", CallingConvention:=CallingConvention.Cdecl)>
    Private Shared Function sqlite3_finalize(statement As IntPtr) As Integer
    End Function
    <DllImport("winsqlite3.dll", CallingConvention:=CallingConvention.Cdecl)>
    Private Shared Function sqlite3_close(db As IntPtr) As Integer
    End Function
End Class
