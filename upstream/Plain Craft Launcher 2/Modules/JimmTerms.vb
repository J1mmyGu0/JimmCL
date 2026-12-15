Public Module JimmTerms
    Public Const TermsVersion As Integer = 1
    Public Const OriginalTermsUrl As String = "https://shimo.im/docs/rGrd8pY8xWkt6ryW"
    Public Class ConsentPrompt
        Public Text As String
        Public Title As String
        Public AcceptLabel As String
        Public RejectLabel As String
        Public OriginalTermsLabel As String
    End Class
    Public Function GetText(language As String) As String
        language = LauncherPresentation.ResolveLanguage(language)
        Dim name = If(language = "en-US", "JimmCL.Terms.en.txt", "JimmCL.Terms.zh-CN.txt")
        Dim result = ReadDocument(name)
        Return If(language = "zh-TW", LauncherPresentation.Translate(result, language), result)
    End Function
    Public Function ReadDocument(name As String) As String
        Using stream = GetType(JimmTerms).Assembly.GetManifestResourceStream(name)
            If stream Is Nothing Then Throw New IO.FileNotFoundException("Missing bundled terms: " & name)
            Using reader As New IO.StreamReader(stream)
                Return reader.ReadToEnd()
            End Using
        End Using
    End Function
    Public Function NeedsAcceptance(acceptedVersion As Integer) As Boolean
        Return acceptedVersion < TermsVersion
    End Function
    Public Function CreatePrompt(language As String) As ConsentPrompt
        language = LauncherPresentation.ResolveLanguage(language)
        Dim en = language = "en-US"
        Return New ConsentPrompt With {
            .Text = GetText(language),
            .Title = If(en, "JimmCL terms and upstream agreement", "JimmCL 使用条款与上游协议"),
            .AcceptLabel = If(en, "Accept and continue", "同意并继续"),
            .RejectLabel = If(en, "Decline and exit", "拒绝并退出"),
            .OriginalTermsLabel = If(en, "Read PCL terms", "查看 PCL 原协议")}
    End Function
    Private Function ShowPrompt(request As ConsentPrompt) As Integer
        Return MyMsgBox(request.Text, request.Title, request.AcceptLabel, request.RejectLabel, request.OriginalTermsLabel,
            Button3Action:=Sub() OpenWebsite(OriginalTermsUrl))
    End Function
    Public Function EnsureAccepted(Optional prompt As Func(Of ConsentPrompt, Integer) = Nothing) As Boolean
        If Not NeedsAcceptance(Settings.Get(Of Integer)("SystemJimmTermsVersion")) Then Return True
        Dim request = CreatePrompt(Settings.Get(Of String)("UiPresentationLanguage"))
        Dim decision = If(prompt Is Nothing, ShowPrompt(request), prompt(request))
        ' Closing or declining the prompt must never fall through to startup.
        If decision <> 1 Then Return False
        Settings.Set("SystemEulaVersion", 2)
        Settings.Set("SystemJimmTermsVersion", TermsVersion)
        Return True
    End Function
End Module
