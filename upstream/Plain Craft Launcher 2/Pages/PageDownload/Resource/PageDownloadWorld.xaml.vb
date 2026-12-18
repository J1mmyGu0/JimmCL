Public Class PageDownloadWorld
    Private Shared Function IsValidWorldPathPart(part As String) As Boolean
        Return part.Length > 0 AndAlso Not part.EndsWith(".") AndAlso Not part.EndsWith(" ") AndAlso
            part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 AndAlso
            Not Text.RegularExpressions.Regex.IsMatch(part, "^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³]) *(?:\.|$)", Text.RegularExpressions.RegexOptions.IgnoreCase)
    End Function

    Friend Shared Function InstallArchive(archivePath As String, saves As String, suggestedName As String, cancellation As CancellationToken) As String()
        cancellation.ThrowIfCancellationRequested()
        Directory.CreateDirectory(saves)
        ' Stage on the destination volume so complete worlds can be moved into place atomically.
        Dim staging = Path.Combine(saves, ".jimmcl-world-" & Guid.NewGuid().ToString("N"))
        Dim extracted = Path.Combine(staging, "extracted")
        Directory.CreateDirectory(extracted)
        Try
            Using archive = FileUtils.OpenZip(archivePath, cancellation)
                For Each entry In archive.Entries
                    cancellation.ThrowIfCancellationRequested()
                    Dim name = entry.FullName.Replace("\"c, "/"c)
                    Dim parts = name.TrimEnd("/"c).Split("/"c)
                    For Each part In parts
                        If Not IsValidWorldPathPart(part) Then
                            Throw New InvalidDataException("世界压缩包包含无效的文件路径。")
                        End If
                    Next
                    If parts(0).Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) OrElse name.EndsWith("/") Then Continue For
                    Dim destination = Path.Combine(extracted, Path.Combine(parts))
                    Directory.CreateDirectory(Path.GetDirectoryName(destination))
                    Using input = entry.Open(), output As New FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                        input.CopyToAsync(output, 81920, cancellation).GetAwaiter().GetResult()
                    End Using
                Next
            End Using
            Dim roots = Directory.EnumerateFiles(extracted, "level.dat", SearchOption.AllDirectories).
                Where(Function(file) Path.GetFileName(file).Equals("level.dat", StringComparison.OrdinalIgnoreCase)).
                Select(Function(file) Path.GetDirectoryName(file)).
                OrderBy(Function(folder) folder.Length).ToList()
            If roots.Count = 0 Then Throw New InvalidDataException("压缩包中没有找到包含 level.dat 的 Java 版世界。")
            cancellation.ThrowIfCancellationRequested()
            Dim installed As New List(Of String)
            For Each root In roots
                If roots.Any(Function(parent) root.StartsWith(parent & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) Then Continue For
                Dim name = If(root = extracted, suggestedName, Path.GetFileName(root))
                name = name.TrimEnd("."c, " "c)
                If Not IsValidWorldPathPart(name) Then name = "World"
                Dim candidate = Path.Combine(saves, name)
                Dim suffix = 2
                Do
                    Try
                        Directory.Move(root, candidate)
                        Exit Do
                    Catch ex As IOException When Directory.Exists(candidate) OrElse System.IO.File.Exists(candidate)
                        candidate = Path.Combine(saves, $"{name} ({suffix})")
                        suffix += 1
                    End Try
                Loop
                installed.Add(candidate)
            Next
            Return installed.ToArray()
        Finally
            Try
                Directory.Delete(staging, True)
            Catch ex As IOException
                Logger.Warn(ex, "清理世界安装缓存失败")
            Catch ex As UnauthorizedAccessException
                Logger.Warn(ex, "清理世界安装缓存失败")
            End Try
        End Try
    End Function
End Class
