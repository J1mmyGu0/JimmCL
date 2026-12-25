' Product identity is separate from upstream assembly identity and storage paths.
Public Module JimmBranding
    Public Const ProductName As String = "JimmCL"
    Public Const ShortName As String = ProductName
    Public Const ProductVersion As String = "1.3.007b"
    Public Const UpstreamVersion As String = "2.99.1.1"
    Public Const VersionLabel As String = ProductVersion & " (PCL " & UpstreamVersion & ")"
    Public Const WindowTitle As String = ProductName & " " & VersionLabel
    Public Const Developer As String = "叶满径"
    Public Const OriginalAuthor As String = "龙腾猫跃"
    Public Const RepositoryUrl As String = "https://github.com/J1mmyGu0/JimmCL"
End Module

