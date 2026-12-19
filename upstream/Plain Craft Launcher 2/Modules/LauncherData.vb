Imports Microsoft.Win32
Imports System.Text.RegularExpressions

' Launcher-owned data is separate even when users deliberately share game files.
Public Module LauncherData
    Public Const DataName As String = "JimmCL"
    Public Const SingletonName As String = "JimmCL_SingletonMutex"
    Private Const PCLRegistryFolder As String = "HKEY_CURRENT_USER\Software\PCL"
    Private Const PCLDebugRegistryFolder As String = "HKEY_CURRENT_USER\Software\PCLDebug"
    Private Const JimmRegistryFolder As String = "HKEY_CURRENT_USER\Software\JimmCL"
    Public ReadOnly Property DataDirectory As String
        Get
            Return Path.Combine(Paths.Base, DataName)
        End Get
    End Property
    Public Function IsPortablePreference(key As String) As Boolean
        If key.IndexOfAny(New Char() {ChrW(0), ":"c, "="c}) >= 0 Then Return False
        Return key.StartsWith("Ui", StringComparison.Ordinal) OrElse key = "WindowWidth" OrElse key = "WindowHeight" OrElse
            {"LaunchRamType", "LaunchRamCustom", "LaunchArgumentIndie", "LaunchArgumentIndieV2", "LaunchArgumentWindowType", "LaunchArgumentWindowWidth", "LaunchArgumentWindowHeight"}.Contains(key)
    End Function
    Private Function ReadPreferences(file As String) As Dictionary(Of String, String)
        Dim result As New Dictionary(Of String, String)(StringComparer.Ordinal)
        If Not System.IO.File.Exists(file) Then Return result
        For Each line In System.IO.File.ReadAllLines(file)
            Dim split = line.IndexOf(":"c)
            If split < 1 Then split = line.IndexOf("="c)
            If split < 1 Then Continue For
            Dim key = line.Substring(0, split).Trim()
            If IsPortablePreference(key) Then result(key) = line.Substring(split + 1)
        Next
        Return result
    End Function
    Public Class ImportReport
        Public Copied As Integer
        Public Preserved As Integer
        Public Rejected As Integer
        ' Game folder paths migrated from PCL.
        Public FoldersImported As Integer
        Public FoldersPreserved As Integer
        Public FoldersRejected As Integer
    End Class
    Private Function IsLink(file As String) As Boolean
        Return (System.IO.File.GetAttributes(file) And FileAttributes.ReparsePoint) <> 0
    End Function
    Public Function Import(sourceDirectory As String, targetDirectory As String, preview As Boolean) As ImportReport
        Return ImportCore(sourceDirectory, targetDirectory, preview, {PCLRegistryFolder, PCLDebugRegistryFolder}, JimmRegistryFolder, True)
    End Function
    ''' <summary>
    ''' Import PCL data. The registry roots are parameters so tests can use isolated
    ''' keys; production code passes the live PCL and JimmCL locations.
    ''' </summary>
    Friend Function ImportCore(sourceDirectory As String, targetDirectory As String, preview As Boolean,
                               pclRegistryFolders As String(), ownRegistryFolder As String, importGameFolders As Boolean) As ImportReport
        Dim source = Path.GetFullPath(sourceDirectory).TrimEnd(Path.DirectorySeparatorChar)
        Dim target = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar)
        If Not Directory.Exists(source) OrElse IsLink(source) Then Throw New IOException("Select a regular PCL data folder.")
        If String.Equals(source, target, StringComparison.OrdinalIgnoreCase) OrElse target.StartsWith(source & "\", StringComparison.OrdinalIgnoreCase) OrElse source.StartsWith(target & "\", StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Source and destination must be separate folders.")
        Dim ancestor = target
        While ancestor IsNot Nothing
            If Directory.Exists(ancestor) AndAlso IsLink(ancestor) Then Throw New IOException("Destination links are not supported.")
            ancestor = Path.GetDirectoryName(ancestor)
        End While
        For Each settingsFile In {Path.Combine(source, "Setup.ini"), Path.Combine(target, "Setup.ini")}
            If System.IO.File.Exists(settingsFile) AndAlso IsLink(settingsFile) Then Throw New IOException("Settings links are not supported.")
        Next
        Dim report As New ImportReport
        ' Only a known settings subset is imported; no refresh tokens, accounts,
        ' passwords, instance paths, commands, caches, logs or downloaded programs.
        Dim existing = ReadPreferences(Path.Combine(target, "Setup.ini"))
        Dim additions = ReadPreferences(Path.Combine(source, "Setup.ini")).Where(Function(p) Not existing.ContainsKey(p.Key)).ToArray()
        report.Copied += additions.Length
        If Not preview AndAlso additions.Length > 0 Then
            Directory.CreateDirectory(target)
            Dim iniPath = Path.Combine(target, "Setup.ini")
            If System.IO.File.Exists(iniPath) Then
                Dim text = System.IO.File.ReadAllText(iniPath)
                If text.Length > 0 AndAlso Not text.EndsWith(vbLf) Then System.IO.File.AppendAllText(iniPath, vbCrLf)
            End If
            System.IO.File.AppendAllLines(Path.Combine(target, "Setup.ini"), additions.Select(Function(p) p.Key & ":" & p.Value.Replace(source & "\", target & "\")), New System.Text.UTF8Encoding(False))
        End If
        Dim pending As New Stack(Of String)
        For Each folder In {"Pictures", "Musics"}
            Dim full = Path.Combine(source, folder)
            If Directory.Exists(full) Then pending.Push(full)
        Next
        While pending.Count > 0
            Dim current = pending.Pop()
            If IsLink(current) Then
                report.Rejected += 1 : Continue While
            End If
            For Each child In Directory.GetDirectories(current) : pending.Push(child) : Next
            For Each file In Directory.GetFiles(current)
                If IsLink(file) OrElse Not {".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".mp3", ".wav", ".ogg", ".flac"}.Contains(Path.GetExtension(file).ToLowerInvariant()) Then
                    report.Rejected += 1 : Continue For
                End If
                Dim destination = Path.Combine(target, file.Substring(source.Length + 1))
                If System.IO.File.Exists(destination) Then
                    report.Preserved += 1 : Continue For
                End If
                If Not preview Then
                    ' Recheck every destination ancestor before creating anything.
                    Dim parent = Path.GetDirectoryName(destination)
                    Dim check = parent
                    While check IsNot Nothing AndAlso check.Length >= target.Length
                        If Directory.Exists(check) AndAlso IsLink(check) Then Throw New IOException("Destination links are not supported.")
                        check = Path.GetDirectoryName(check)
                    End While
                    Directory.CreateDirectory(parent)
                    System.IO.File.Copy(file, destination, False)
                End If
                report.Copied += 1
            Next
        End While
        For Each name In {"Logo.png", "Custom.xaml", "hints.txt"}
            Dim file = Path.Combine(source, name), destination = Path.Combine(target, name)
            If Not System.IO.File.Exists(file) Then Continue For
            If IsLink(file) Then
                report.Rejected += 1 : Continue For
            End If
            If System.IO.File.Exists(destination) Then
                report.Preserved += 1 : Continue For
            End If
            If Not preview Then
                Directory.CreateDirectory(target) : System.IO.File.Copy(file, destination, False)
            End If
            report.Copied += 1
        Next
        If importGameFolders Then ImportPCLGameFolders(source, target, preview, pclRegistryFolders, ownRegistryFolder, report)
        Return report
    End Function

    ''' <summary>
    ''' Import PCL's game folder paths: LaunchFolderSelect lives in the PCL data
    ''' folder's Setup.ini and LaunchFolders in HKCU\Software\PCL. "$" in a stored
    ''' path stands for the PCL program folder, which is the parent of the selected
    ''' PCL data folder. Existing JimmCL folders and names are preserved; only new
    ''' and available folders are appended. Invalid or unavailable folders are
    ''' reported without failing the rest of the migration.
    ''' </summary>
    Private Sub ImportPCLGameFolders(source As String, target As String, preview As Boolean,
                                     pclRegistryFolders As String(), ownRegistryFolder As String, report As ImportReport)
        Try
            Dim parent = Path.GetDirectoryName(source)
            Dim pclBase = PathUtils.AddSlashSuffix(If(String.IsNullOrEmpty(parent), source, parent))

            ' Existing JimmCL list: keep every raw entry and its name, including
            ' entries JimmCL itself would reject, so nothing is lost.
            Dim existingRaw = TryCast(RegistryUtils.TryRead(ownRegistryFolder, "LaunchFolders", Nothing), String)
            If existingRaw Is Nothing Then existingRaw = ""
            Dim merged As New List(Of String)
            Dim existingPaths As New List(Of String)
            For Each entry In existingRaw.Split(New Char() {"|"c}, StringSplitOptions.RemoveEmptyEntries)
                merged.Add(entry)
                Dim existingName As String = Nothing
                Dim path = ParseFolderEntry(entry, Paths.Base, existingName)
                If path IsNot Nothing Then existingPaths.Add(path)
            Next
            Dim changed As Boolean = False

            ' PCL stores its folder list in the registry; open-source builds use
            ' the PCLDebug key, so both are tried before giving up.
            Dim pclRaw As String = Nothing
            For Each registryFolder In pclRegistryFolders
                Dim value = TryCast(RegistryUtils.TryRead(registryFolder, "LaunchFolders", Nothing), String)
                If Not String.IsNullOrEmpty(value) Then
                    pclRaw = value
                    Exit For
                End If
            Next

            ' PCL's currently selected folder.
            Dim selected = ResolveFolderPath(ReadIniValue(Path.Combine(source, "Setup.ini"), "LaunchFolderSelect"), pclBase)
            If selected IsNot Nothing AndAlso Not Directory.Exists(selected) Then
                report.FoldersRejected += 1
                Logger.Warn($"PCL 的当前游戏文件夹不可用，已保留 JimmCL 的设置：{selected}")
                selected = Nothing
            End If

            Dim pclFolders As New List(Of KeyValuePair(Of String, String))
            If Not String.IsNullOrEmpty(pclRaw) Then
                For Each entry In pclRaw.Split(New Char() {"|"c}, StringSplitOptions.RemoveEmptyEntries)
                    Dim name As String = Nothing
                    Dim path = ParseFolderEntry(entry, pclBase, name)
                    If path Is Nothing Then
                        report.FoldersRejected += 1
                        Logger.Warn($"无效的 PCL 游戏文件夹记录：{entry}")
                    ElseIf Not Directory.Exists(path) Then
                        report.FoldersRejected += 1
                        Logger.Warn($"PCL 的游戏文件夹不可用，已跳过：{path}")
                    Else
                        pclFolders.Add(New KeyValuePair(Of String, String)(name, path))
                    End If
                Next
            End If

            For Each folder In pclFolders
                If existingPaths.Any(Function(p) PathUtils.IsSame(p, folder.Value)) Then
                    report.FoldersPreserved += 1
                Else
                    merged.Add(folder.Key & ">" & folder.Value)
                    existingPaths.Add(folder.Value)
                    report.FoldersImported += 1
                    changed = True
                End If
            Next

            ' JimmCL only keeps a selection that is also present in its folder
            ' list, so add the selected folder unless JimmCL finds it automatically.
            If selected IsNot Nothing AndAlso Not IsAutomaticMinecraftFolder(selected) AndAlso
               Not existingPaths.Any(Function(p) PathUtils.IsSame(p, selected)) Then
                Dim name As String = Nothing
                For Each folder In pclFolders
                    If PathUtils.IsSame(folder.Value, selected) Then
                        name = folder.Key
                        Exit For
                    End If
                Next
                If String.IsNullOrEmpty(name) Then name = DefaultFolderName(selected)
                merged.Add(name & ">" & selected)
                existingPaths.Add(selected)
                report.FoldersImported += 1
                changed = True
            End If

            If preview Then Return
            If changed Then RegistryUtils.Write(ownRegistryFolder, "LaunchFolders", String.Join("|", merged))
            If selected IsNot Nothing Then
                ' Store "$" for the JimmCL program folder so the selection survives
                ' moving the launcher, matching SetMcFolder.
                SetIniValue(Path.Combine(target, "Setup.ini"), "LaunchFolderSelect", selected.Replace(Paths.Base, "$"))
            End If
        Catch ex As Exception
            Logger.Warn(ex, "导入 PCL 游戏文件夹路径失败；其余迁移结果不受影响")
        End Try
    End Sub

    ''' <summary>
    ''' Resolve a PCL folder path ("$" = PCL program folder) to a comparable
    ''' absolute path ending with "\"; returns Nothing for empty or invalid paths.
    ''' </summary>
    Private Function ResolveFolderPath(value As String, baseFolder As String) As String
        If String.IsNullOrWhiteSpace(value) Then Return Nothing
        Try
            Return PathUtils.AddSlashSuffix(PathUtils.ForCompare(value.Trim().Replace("$", baseFolder)))
        Catch ex As Exception
            Return Nothing
        End Try
    End Function

    Private Function ParseFolderEntry(entry As String, baseFolder As String, ByRef name As String) As String
        name = Nothing
        If entry Is Nothing OrElse Not entry.Contains(">") Then Return Nothing
        name = entry.BeforeFirst(">").Trim()
        Dim path = ResolveFolderPath(entry.AfterFirst(">").Trim(), baseFolder)
        If path Is Nothing Then Return Nothing
        name = name.Replace("|", "").Trim()
        If name.Length = 0 Then name = DefaultFolderName(path)
        Return path
    End Function

    Private Function DefaultFolderName(folder As String) As String
        Dim trimmed = folder.TrimEnd("\"c, "/"c)
        Dim name = PathUtils.GetLastPart(trimmed)
        If String.Equals(name, ".minecraft", StringComparison.OrdinalIgnoreCase) Then
            Dim parent = PathUtils.RemoveLastPart(trimmed)
            If Not parent.EndsWithF(":") Then name = PathUtils.GetLastPart(parent)
        End If
        name = name.Replace(">", "").Replace("|", "").Trim()
        If name.Length = 0 Then name = "PCL"
        If name.Length > 30 Then name = name.Substring(0, 30)
        Return name
    End Function

    ''' <summary>
    ''' Mirrors McFolderListLoadSub's automatic folders. JimmCL finds these without
    ''' an entry in LaunchFolders, so a migrated selection pointing at one of them
    ''' does not need to be renamed or added to the list.
    ''' </summary>
    Private Function IsAutomaticMinecraftFolder(folder As String) As Boolean
        Try
            If PathUtils.IsSame(folder, Path.Combine(Paths.Base, "JimmCL", "Minecraft") & "\") Then Return True
            If Directory.Exists(Paths.Base & "versions\") AndAlso PathUtils.IsSame(folder, Paths.Base) Then Return True
            For Each child In Directory.GetDirectories(Paths.Base)
                If (String.Equals(Path.GetFileName(child), ".minecraft", StringComparison.OrdinalIgnoreCase) OrElse
                    Directory.Exists(Path.Combine(child, "versions"))) AndAlso PathUtils.IsSame(folder, child) Then Return True
            Next
            Dim mojang = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft") & "\"
            If Directory.Exists(mojang & "versions\") AndAlso PathUtils.IsSame(folder, mojang) Then Return True
        Catch ex As Exception
            ' Best effort only; an unreadable program folder means the folder is
            ' added to the explicit list instead.
        End Try
        Return False
    End Function

    Private Function ReadIniValue(file As String, key As String) As String
        If Not System.IO.File.Exists(file) Then Return Nothing
        For Each line In System.IO.File.ReadAllLines(file)
            Dim split = line.IndexOf(":"c)
            If split < 1 Then split = line.IndexOf("="c)
            If split < 1 Then Continue For
            If line.Substring(0, split).Trim() = key Then Return line.Substring(split + 1)
        Next
        Return Nothing
    End Function

    Private Sub SetIniValue(file As String, key As String, value As String)
        Dim lines As New List(Of String)
        If System.IO.File.Exists(file) Then lines.AddRange(System.IO.File.ReadAllLines(file))
        Dim found As Boolean = False
        For i = 0 To lines.Count - 1
            Dim split = lines(i).IndexOf(":"c)
            If split < 1 Then split = lines(i).IndexOf("="c)
            If split < 1 Then Continue For
            If lines(i).Substring(0, split).Trim() = key Then
                lines(i) = key & ":" & value
                found = True
                Exit For
            End If
        Next
        If Not found Then lines.Add(key & ":" & value)
        Directory.CreateDirectory(Path.GetDirectoryName(file))
        System.IO.File.WriteAllLines(file, lines, New System.Text.UTF8Encoding(False))
    End Sub

    Private ReadOnly InstanceMigrationLock As New Object
    Public Sub ImportInstanceMetadata(instanceDirectory As String)
        ' Copy legacy launcher metadata once when an existing game is explicitly
        ' selected. Never write the PCL side, game files or shared credentials.
        SyncLock InstanceMigrationLock
            Dim source = Path.Combine(instanceDirectory, "PCL"), target = Path.Combine(instanceDirectory, DataName)
            If Not Directory.Exists(source) OrElse IsLink(source) OrElse Directory.Exists(target) Then Return
            If IsLink(instanceDirectory) Then Return
            Try
                Dim result As New List(Of String)
                Dim ini = Path.Combine(source, "Setup.ini")
                If System.IO.File.Exists(ini) AndAlso Not IsLink(ini) Then
                    For Each line In System.IO.File.ReadAllLines(ini)
                        Dim split = line.IndexOf(":"c)
                        If split < 1 Then Continue For
                        Dim key = line.Substring(0, split)
                        If {"CustomInfo", "Logo", "LogoCustom", "IsStar", "DisplayType", "State", "Info", "ReleaseTime"}.Contains(key) OrElse
                            (key.StartsWith("Version", StringComparison.Ordinal) AndAlso Not Regex.IsMatch(key, "Run|Auth|Nide|Server|Token|Pass|Account", RegexOptions.IgnoreCase)) Then
                            result.Add(line.Replace(source & "\", target & "\").Replace("PCL\Logo.png", "JimmCL\Logo.png"))
                        End If
                    Next
                End If
                Directory.CreateDirectory(target)
                System.IO.File.WriteAllLines(Path.Combine(target, "Setup.ini"), result, New System.Text.UTF8Encoding(False))
                Dim logo = Path.Combine(source, "Logo.png")
                If System.IO.File.Exists(logo) AndAlso Not IsLink(logo) Then System.IO.File.Copy(logo, Path.Combine(target, "Logo.png"), False)
                Dim config = Path.Combine(source, "config.json")
                If System.IO.File.Exists(config) AndAlso Not IsLink(config) Then
                    Dim old = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(config))
                    Dim own As New Newtonsoft.Json.Linq.JObject
                    For Each name In {"MinecraftInstallManifest", "InstanceMigratedJava", "InstanceForcedJava"}
                        If old(name) IsNot Nothing Then own(name) = old(name).DeepClone()
                    Next
                    System.IO.File.WriteAllText(Path.Combine(target, "config.json"), own.ToString())
                End If
            Catch ex As IOException
                Logger.Warn(ex, "导入旧实例管理设置失败；原数据保持不变")
            Catch ex As UnauthorizedAccessException
                Logger.Warn(ex, "无权复制旧实例管理设置；原数据保持不变")
            Catch ex As Newtonsoft.Json.JsonException
                Logger.Warn(ex, "旧实例管理配置格式无效；原数据保持不变")
            End Try
        End SyncLock
    End Sub
    Public Sub Initialize()
        ' Upgrade the former JimmCL identity once, without sharing authentication.
        Dim marker = Path.Combine(DataDirectory, "independent-v1.txt")
        If System.IO.File.Exists(marker) Then Return
        Directory.CreateDirectory(DataDirectory)
        Try
        Using legacy = Registry.CurrentUser.OpenSubKey("Software\PCLThemePortV2"), own = Registry.CurrentUser.CreateSubKey("Software\JimmCL")
            If legacy IsNot Nothing Then
                For Each name In legacy.GetValueNames()
                    If IsPortablePreference(name) AndAlso own.GetValue(name) Is Nothing Then own.SetValue(name, legacy.GetValue(name), legacy.GetValueKind(name))
                Next
                Dim old = Path.Combine(Paths.Base, "PCL")
                ' Identity upgrade copied the old launcher data only; game folder
                ' paths are migrated through the explicit PCL import page.
                If Directory.Exists(old) AndAlso Not IsLink(old) Then ImportCore(old, DataDirectory, False, Nothing, JimmRegistryFolder, False)
            End If
        End Using
        Catch ex As IOException
            ' A running older launcher may be writing a file. Continue with the
            ' independent defaults; the user can retry through Data migration.
        Catch ex As UnauthorizedAccessException
        End Try
        System.IO.File.WriteAllText(marker, "JimmCL stores accounts independently. Sign in again; PCL data is unchanged.")
    End Sub
End Module
