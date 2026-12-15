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
