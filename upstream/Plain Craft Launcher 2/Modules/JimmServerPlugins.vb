' Only inspect metadata at the root of a jar. Never extract entries or load the plugin.
Public NotInheritable Class JimmServerPlugins
    Private Const DisabledSuffix As String = ".disabled"
    Private Const MetadataLimit As Integer = 128 * 1024

    Private Sub New()
    End Sub

    Public Class Entry
        Public Property FileName As String
        Public Property Name As String
        Public Property Version As String = ""
        Public Property Author As String = ""
        Public Property Description As String = ""
        Public Property Enabled As Boolean
    End Class

    Private Shared Function CheckedFolder(folder As String, Optional create As Boolean = False) As String
        If String.IsNullOrWhiteSpace(folder) OrElse Not Path.IsPathRooted(folder) Then Throw New ArgumentException(NameOf(folder))
        Dim dir As New DirectoryInfo(folder)
        If dir.Parent Is Nothing OrElse Not dir.Name.Equals("plugins", StringComparison.OrdinalIgnoreCase) Then Throw New ArgumentException(NameOf(folder))
        If Not dir.Parent.Exists Then Throw New DirectoryNotFoundException(dir.Parent.FullName)
        If (dir.Parent.Attributes And FileAttributes.ReparsePoint) <> 0 Then Throw New IOException(dir.Parent.FullName)
        If create AndAlso Not dir.Exists Then dir.Create()
        dir.Refresh()
        If dir.Exists AndAlso (dir.Attributes And FileAttributes.ReparsePoint) <> 0 Then Throw New IOException(dir.FullName)
        Return dir.FullName
    End Function

    Private Shared Function IsJar(fileName As String) As Boolean
        Return Not String.IsNullOrWhiteSpace(fileName) AndAlso fileName.IndexOfAny(Path.GetInvalidFileNameChars()) = -1 AndAlso
            fileName.Length > 4 AndAlso fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Function EnabledName(fileName As String) As String
        If fileName IsNot Nothing AndAlso fileName.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase) Then
            fileName = fileName.Substring(0, fileName.Length - DisabledSuffix.Length)
        End If
        If Not IsJar(fileName) Then Return Nothing
        Return fileName
    End Function

    Private Shared Function CheckedFile(folder As String, item As Entry) As String
        If item Is Nothing OrElse EnabledName(item.FileName) Is Nothing Then Throw New ArgumentException(NameOf(item))
        Dim target = Path.Combine(CheckedFolder(folder), item.FileName)
        If (File.GetAttributes(target) And (FileAttributes.Directory Or FileAttributes.ReparsePoint)) <> 0 Then Throw New IOException(target)
        Return target
    End Function

    Public Shared Function List(folder As String) As List(Of Entry)
        Dim root = CheckedFolder(folder)
        Dim result As New List(Of Entry)
        If Not Directory.Exists(root) Then Return result
        For Each jar In New DirectoryInfo(root).EnumerateFiles()
            Dim baseName = EnabledName(jar.Name)
            If baseName Is Nothing OrElse (jar.Attributes And FileAttributes.ReparsePoint) <> 0 Then Continue For
            Dim item As New Entry With {.FileName = jar.Name, .Enabled = baseName = jar.Name, .Name = Path.GetFileNameWithoutExtension(baseName)}
            Try
                ReadMetadata(jar.FullName, item)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is IOException OrElse
                TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is ArgumentException
                ' Keep broken or locked jars visible so they can still be disabled or removed.
            End Try
            result.Add(item)
        Next
        Return result.OrderBy(Function(p) p.Name, StringComparer.CurrentCultureIgnoreCase).
            ThenBy(Function(p) p.FileName, StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Friend Shared Sub ValidateArchive(filePath As String)
        ReadMetadata(filePath, Nothing)
    End Sub

    Private Shared Sub ReadMetadata(filePath As String, item As Entry)
        Using archive = ZipFile.OpenRead(filePath)
            Dim descriptor = If(archive.GetEntry("paper-plugin.yml"), archive.GetEntry("plugin.yml"))
            If descriptor Is Nothing OrElse descriptor.Length < 1 OrElse descriptor.Length > MetadataLimit Then
                Throw New InvalidDataException("未找到有效的 plugin.yml 或 paper-plugin.yml。")
            End If
            ' Bound the actual decompressed text even if the recorded size is incorrect.
            Using reader As New StreamReader(descriptor.Open(), Encoding.UTF8, True)
                Dim buffer(MetadataLimit) As Char
                Dim count = reader.ReadBlock(buffer, 0, buffer.Length)
                If count > MetadataLimit OrElse count = 0 Then Throw New InvalidDataException(descriptor.FullName)
                If item IsNot Nothing Then ParseMetadata(New String(buffer, 0, count), item)
            End Using
        End Using
    End Sub

    ' A small display-only subset of YAML. Ignore nested configuration, tags and aliases.
    Private Shared Function Scalar(text As String) As String
        Dim value = text.Trim()
        If value.StartsWith("""") OrElse value.StartsWith("'") Then
            Dim endQuote = value.LastIndexOf(value(0))
            If endQuote > 0 Then Return value.Substring(1, endQuote - 1).Replace("''", "'")
        End If
        Dim comment = value.IndexOf(" #", StringComparison.Ordinal)
        If comment >= 0 Then value = value.Substring(0, comment).TrimEnd()
        Return value
    End Function

    Private Shared Sub ParseMetadata(text As String, item As Entry)
        Dim authors As New List(Of String)
        Dim inAuthors = False
        For Each line In text.Split({ControlChars.Cr, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
            Dim trimmed = line.TrimStart()
            If trimmed.Length = 0 OrElse trimmed.StartsWith("#") Then Continue For
            If inAuthors AndAlso trimmed.StartsWith("- ") Then
                authors.Add(Scalar(trimmed.Substring(2)))
                Continue For
            End If
            If Char.IsWhiteSpace(line(0)) Then Continue For
            inAuthors = False
            Dim separator = line.IndexOf(":"c)
            If separator <= 0 Then Continue For
            Dim value = Scalar(line.Substring(separator + 1))
            Select Case line.Substring(0, separator).Trim().ToLowerInvariant()
                Case "name"
                    If value <> "" Then item.Name = value
                Case "version"
                    item.Version = value
                Case "description"
                    item.Description = value
                Case "author"
                    authors.Add(value)
                Case "authors"
                    inAuthors = value = ""
                    For Each author In value.Trim("["c, "]"c).Split(","c)
                        authors.Add(Scalar(author))
                    Next
            End Select
        Next
        item.Author = String.Join(", ", authors.Where(Function(a) a <> "").Distinct())
    End Sub

    Public Shared Sub SetEnabled(folder As String, item As Entry, enabled As Boolean)
        Dim source = CheckedFile(folder, item)
        Dim baseName = EnabledName(item.FileName)
        If (baseName = item.FileName) = enabled Then Return
        Dim newName = If(enabled, baseName, baseName & DisabledSuffix)
        ' File.Move deliberately fails on conflict. Never replace another copy.
        File.Move(source, Path.Combine(Path.GetDirectoryName(source), newName))
        item.FileName = newName
        item.Enabled = enabled
    End Sub

    Public Shared Sub Remove(folder As String, item As Entry)
        Dim target = CheckedFile(folder, item)
        FileIO.FileSystem.DeleteFile(target, FileIO.UIOption.OnlyErrorDialogs, FileIO.RecycleOption.SendToRecycleBin, FileIO.UICancelOption.ThrowException)
    End Sub

    Public Shared Sub Install(folder As String, source As String)
        Dim fileName = Path.GetFileName(source)
        If Not IsJar(fileName) Then Throw New InvalidDataException("请选择服务端插件 JAR 文件。")
        If (File.GetAttributes(source) And (FileAttributes.Directory Or FileAttributes.ReparsePoint)) <> 0 Then Throw New IOException(source)
        Dim root = CheckedFolder(folder, True)
        Dim target = Path.Combine(root, fileName)
        If File.Exists(target) OrElse File.Exists(target & DisabledSuffix) Then Throw New IOException("已有同名插件：" & fileName)
        Dim pending = Path.Combine(root, Guid.NewGuid().ToString("N") & ".tmp")
        Dim created = False
        Try
            Using input = File.OpenRead(source), output As New FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                created = True
                input.CopyTo(output)
            End Using
            ValidateArchive(pending)
            If File.Exists(target & DisabledSuffix) Then Throw New IOException("已有同名插件：" & fileName)
            File.Move(pending, target)
            created = False
        Finally
            If created Then File.Delete(pending)
        End Try
    End Sub
End Class
