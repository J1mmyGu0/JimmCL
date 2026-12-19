Imports Microsoft.Win32
Imports System.Text.RegularExpressions

' Launcher-owned data is separate even when users deliberately share game files.
Public Module LauncherData
    Public Const DataName As String = "JimmCL"
    Public Const SingletonName As String = "JimmCL_SingletonMutex"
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
        Friend ReadOnly PreferenceKeys As New List(Of String)
    End Class
    Private Function IsLink(file As String) As Boolean
        Return (System.IO.File.GetAttributes(file) And FileAttributes.ReparsePoint) <> 0
    End Function
    Public Function Import(sourceDirectory As String, targetDirectory As String, preview As Boolean) As ImportReport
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
        report.PreferenceKeys.AddRange(additions.Select(Function(pair) pair.Key))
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
        Return report
    End Function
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
                If Directory.Exists(old) AndAlso Not IsLink(old) Then Import(old, DataDirectory, False)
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

Friend Module GameFolderMigration
    Friend Class Result
        Friend Selected As String
        Friend ReadOnly Folders As New List(Of KeyValuePair(Of String, String))
        Friend ReadOnly Skipped As New List(Of String)
        Friend MoveSource As String
        Friend Moved As Boolean
    End Class

    Private Function ResolvePath(value As String, programFolder As String) As String
        If String.IsNullOrWhiteSpace(value) Then Return Nothing
        Dim raw = value.Trim()
        If raw.StartsWith("$", StringComparison.Ordinal) Then
            raw = Path.Combine(programFolder, raw.Substring(1).TrimStart("\"c, "/"c))
        ElseIf Not System.Text.RegularExpressions.Regex.IsMatch(raw, "\A(?:[A-Za-z]:[\\/]|\\\\)") Then
            Return Nothing
        End If
        Try
            Return PathUtils.AddSlashSuffix(PathUtils.ForCompare(raw))
        Catch ex As ArgumentException
            Return Nothing
        Catch ex As IOException
            Return Nothing
        End Try
    End Function

    Friend Function Plan(source As String, localRegistryFolders As String) As Result
        Dim result As New Result
        Dim programFolder = Path.GetDirectoryName(Path.GetFullPath(source).TrimEnd("\"c, "/"c))
        If programFolder Is Nothing Then Throw New IOException("请选择原 PCL 数据文件夹。")
        Dim ini = Path.Combine(source, "Setup.ini")
        If IO.File.Exists(ini) Then
            For Each line In IO.File.ReadLines(ini)
                Dim separator = line.IndexOfAny({":"c, "="c})
                If separator < 0 OrElse Not String.Equals(line.Substring(0, separator).Trim(), "LaunchFolderSelect", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim raw = line.Substring(separator + 1)
                result.Selected = ResolvePath(raw, programFolder)
                If result.Selected Is Nothing OrElse Not Directory.Exists(result.Selected) Then
                    If Not String.IsNullOrWhiteSpace(raw) Then result.Skipped.Add(raw.Trim())
                    result.Selected = Nothing
                End If
                Exit For
            Next
        End If
        For Each entry In If(localRegistryFolders, "").Split("|"c)
            Dim separator = entry.IndexOf(">"c)
            If separator <= 0 Then Continue For
            Dim name = entry.Substring(0, separator).Trim()
            Dim folder = ResolvePath(entry.Substring(separator + 1), programFolder)
            If folder IsNot Nothing AndAlso Directory.Exists(folder) Then
                If Not result.Folders.Any(Function(item) PathUtils.IsSame(item.Value, folder)) Then
                    result.Folders.Add(New KeyValuePair(Of String, String)(name, folder))
                End If
            Else
                result.Skipped.Add(entry.Substring(separator + 1))
            End If
        Next
        Dim sibling = Path.Combine(programFolder, ".minecraft")
        If result.Selected IsNot Nothing AndAlso String.Equals(Path.GetFileName(result.Selected.TrimEnd("\"c)), ".minecraft", StringComparison.OrdinalIgnoreCase) Then
            result.MoveSource = result.Selected.TrimEnd("\"c)
        ElseIf Directory.Exists(sibling) Then
            result.MoveSource = sibling
            If result.Selected Is Nothing Then result.Selected = PathUtils.AddSlashSuffix(sibling)
        End If
        Return result
    End Function

    Private Sub RequireOrdinaryAncestors(path As String)
        Dim current = path
        While current IsNot Nothing
            If Directory.Exists(current) AndAlso (IO.File.GetAttributes(current) And FileAttributes.ReparsePoint) <> 0 Then
                Throw New IOException("不能移动符号链接、目录联接或其中的游戏文件夹。")
            End If
            current = IO.Path.GetDirectoryName(current)
        End While
    End Sub

    Friend Sub MoveMinecraft(result As Result, destination As String, preview As Boolean)
        If result.MoveSource Is Nothing Then Throw New IOException("未找到原 PCL 的 .minecraft 文件夹。")
        Dim source = Path.GetFullPath(result.MoveSource).TrimEnd("\"c)
        destination = Path.GetFullPath(destination).TrimEnd("\"c)
        If PathUtils.IsSame(source, destination) Then Return
        If destination.StartsWith(source & "\", StringComparison.OrdinalIgnoreCase) OrElse
           source.StartsWith(destination & "\", StringComparison.OrdinalIgnoreCase) Then Throw New IOException("源游戏目录和目标游戏目录不能互相包含。")
        If Not PathUtils.IsSame(Path.GetPathRoot(source), Path.GetPathRoot(destination)) Then
            Throw New IOException("源目录和目标目录不在同一个盘，无法直接移动。已保留原游戏目录。")
        End If
        RequireOrdinaryAncestors(source)
        RequireOrdinaryAncestors(destination)
        If Not Directory.Exists(source) Then Throw New DirectoryNotFoundException(source)
        If IO.File.Exists(destination) Then Throw New IOException("目标位置已有文件，已跳过移动。")
        Dim placeholder = Path.Combine(destination, "versions")
        Dim profile = Path.Combine(destination, "launcher_profiles.json")
        Dim hasDefaultProfile As Boolean
        If Directory.Exists(destination) Then
            hasDefaultProfile = IO.File.Exists(profile) AndAlso IsDefaultProfile(profile)
            If Directory.EnumerateFileSystemEntries(destination).Any(Function(entry) Not PathUtils.IsSame(entry, placeholder) AndAlso
                    Not (hasDefaultProfile AndAlso PathUtils.IsSame(entry, profile))) OrElse
               (IO.File.Exists(placeholder)) OrElse
               (Directory.Exists(placeholder) AndAlso ((IO.File.GetAttributes(placeholder) And FileAttributes.ReparsePoint) <> 0 OrElse
                   Directory.EnumerateFileSystemEntries(placeholder).Any())) Then
                Throw New IOException("JimmCL/Minecraft 已有游戏数据，已保留两边的文件。")
            End If
        End If
        If preview Then Return
        Directory.CreateDirectory(Path.GetDirectoryName(destination))
        Dim staging = destination & ".empty-" & Guid.NewGuid().ToString("N")
        Dim staged As Boolean
        If Directory.Exists(destination) Then
            Directory.Move(destination, staging)
            staged = True
        End If
        Try
            If staged Then
                Dim stagedVersions = Path.Combine(staging, "versions")
                Dim stagedProfile = Path.Combine(staging, "launcher_profiles.json")
                If Directory.EnumerateFileSystemEntries(staging).Any(Function(entry) Not PathUtils.IsSame(entry, stagedVersions) AndAlso
                        Not (hasDefaultProfile AndAlso PathUtils.IsSame(entry, stagedProfile))) OrElse
                    (IO.File.Exists(stagedVersions)) OrElse
                    (Directory.Exists(stagedVersions) AndAlso ((IO.File.GetAttributes(stagedVersions) And FileAttributes.ReparsePoint) <> 0 OrElse Directory.EnumerateFileSystemEntries(stagedVersions).Any())) OrElse
                    (hasDefaultProfile AndAlso IO.File.Exists(stagedProfile) AndAlso Not IsDefaultProfile(stagedProfile)) Then
                    Throw New IOException("JimmCL/Minecraft 在移动前发生了变化，已停止。")
                End If
            End If
            Directory.Move(source, destination)
        Catch
            If staged AndAlso Not Directory.Exists(destination) AndAlso Not IO.File.Exists(destination) Then Directory.Move(staging, destination)
            Throw
        End Try
        result.Moved = True
        result.Selected = PathUtils.AddSlashSuffix(destination)
        If staged Then
            Try
                Dim emptyVersions = Path.Combine(staging, "versions")
                If Directory.Exists(emptyVersions) Then Directory.Delete(emptyVersions)
                Dim oldProfile = Path.Combine(staging, "launcher_profiles.json")
                If hasDefaultProfile AndAlso IO.File.Exists(oldProfile) AndAlso IsDefaultProfile(oldProfile) Then IO.File.Delete(oldProfile)
                Directory.Delete(staging)
            Catch ex As IOException
                Logger.Warn(ex, "已保留迁移期间有变化的占位目录")
            Catch ex As UnauthorizedAccessException
                Logger.Warn(ex, "无法清理旧占位目录")
            End Try
        End If
    End Sub

    Private Function IsDefaultProfile(path As String) As Boolean
        If (IO.File.GetAttributes(path) And FileAttributes.ReparsePoint) <> 0 OrElse New FileInfo(path).Length > 4096 Then Return False
        Try
            Dim json = Newtonsoft.Json.Linq.JObject.Parse(IO.File.ReadAllText(path))
            Dim profiles = TryCast(json("profiles"), Newtonsoft.Json.Linq.JObject)
            Dim profile = TryCast(profiles?("JimmCL"), Newtonsoft.Json.Linq.JObject)
            Return profiles IsNot Nothing AndAlso profiles.Count = 1 AndAlso profile IsNot Nothing AndAlso
                profile("name")?.ToString() = "JimmCL" AndAlso
                profile("type")?.ToString() = "latest-release" AndAlso profile("lastVersionId")?.ToString() = "latest-release" AndAlso
                json("clientToken")?.ToString() = "23323323323323323323323323323333" AndAlso
                profile.Properties().All(Function(field) {"name", "type", "created", "lastUsed", "lastVersionId", "icon"}.Contains(field.Name)) AndAlso
                json.Properties().All(Function(field) {"profiles", "selectedProfile", "clientToken"}.Contains(field.Name))
        Catch ex As Newtonsoft.Json.JsonException
            Return False
        End Try
    End Function

    Friend Function ApplyFolders(result As Result) As Boolean
        Dim entries = Settings.Get(Of String)("LaunchFolders").Split(New Char() {"|"c}, StringSplitOptions.RemoveEmptyEntries).ToList()
        If result.Moved Then
            entries.RemoveAll(Function(entry) PathUtils.IsSame(ResolvePath(entry.AfterFirst(">"), Paths.Base), result.MoveSource))
        End If
        Dim ownGame = Path.Combine(LauncherData.DataDirectory, "Minecraft")
        Dim selected = result.Selected
        Dim folders = New List(Of KeyValuePair(Of String, String))(result.Folders)
        If selected IsNot Nothing Then folders.Add(New KeyValuePair(Of String, String)("PCL", selected))
        For Each folder In folders
            If PathUtils.IsSame(folder.Value, ownGame) OrElse
               (result.Moved AndAlso PathUtils.IsSame(folder.Value, result.MoveSource)) OrElse
               entries.Any(Function(entry) PathUtils.IsSame(ResolvePath(entry.AfterFirst(">"), Paths.Base), folder.Value)) Then Continue For
            Try
                CheckPermissionWithException(folder.Value)
                entries.Add(folder.Key & ">" & folder.Value)
            Catch ex As Exception
                result.Skipped.Add(folder.Value)
                If PathUtils.IsSame(selected, folder.Value) Then selected = Nothing
            End Try
        Next
        Settings.Set("LaunchFolders", String.Join("|", entries))
        If selected IsNot Nothing Then
            HorizonIntegration.SelectBuild(Nothing)
            LunarIntegration.SelectProfile(Nothing)
            McFolderSelected = selected
        End If
        Return selected IsNot Nothing
    End Function
End Module