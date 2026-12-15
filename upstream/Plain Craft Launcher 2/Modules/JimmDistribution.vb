Public Module JimmDistribution
    Public Const PackagedExecutableName As String = "JimmCL.exe"
    Public Const IssuesUrl As String = "https://github.com/J1mmyGu0/JimmCL/issues"
    Public Sub CopyLauncherForExport(launcherPath As String, outputDirectory As String)
        IO.Directory.CreateDirectory(outputDirectory)
        IO.File.Copy(launcherPath, IO.Path.Combine(outputDirectory, PackagedExecutableName), True)
        IO.File.WriteAllText(IO.Path.Combine(outputDirectory, "JimmCL-TERMS.txt"), JimmTerms.GetText("zh-CN") & vbCrLf & vbCrLf & JimmTerms.GetText("en-US"), New System.Text.UTF8Encoding(False))
        IO.File.WriteAllText(IO.Path.Combine(outputDirectory, "THIRD-PARTY-NOTICES.txt"), JimmTerms.ReadDocument("JimmCL.UpstreamLicence.txt"), New System.Text.UTF8Encoding(False))
    End Sub
    Public Function RedirectFeedbackUrl(value As String) As String
        Dim address As Uri = Nothing
        If Not Uri.TryCreate(value, UriKind.Absolute, address) Then Return value
        If Not {"github.com", "www.github.com"}.Contains(address.Host, StringComparer.OrdinalIgnoreCase) Then Return value
        Dim parts = address.GetComponents(UriComponents.Path, UriFormat.Unescaped).Split(New Char() {"/"c}, StringSplitOptions.RemoveEmptyEntries)
        If parts.Length >= 3 AndAlso String.Equals(parts(0), "Meloong-Git", StringComparison.OrdinalIgnoreCase) AndAlso
            String.Equals(parts(1), "PCL", StringComparison.OrdinalIgnoreCase) AndAlso
            {"issues", "pull", "pulls", "compare"}.Contains(parts(2), StringComparer.OrdinalIgnoreCase) Then Return IssuesUrl
        Return value
    End Function
End Module
