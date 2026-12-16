Public Module JimmTerms
    Public Const TermsVersion As Integer = 1
    Private Const ResourceTermsVersion As Integer = 1
    Private ReadOnly ResourceTermsLinks As (Label As String, Url As String)() = {
        ("Mojang · Minecraft EULA", "https://www.minecraft.net/en-us/eula"),
        ("Mojang · Minecraft 使用指南", "https://www.minecraft.net/en-us/usage-guidelines"),
        ("Modrinth · 使用条款", "https://modrinth.com/legal/terms/"),
        ("CurseForge · 网站规则", "https://support.curseforge.com/support/solutions/articles/9000197998--curseforge-website-rules"),
        ("CurseForge · Overwolf 平台使用条款", "https://legal.overwolf.com/docs/overwolf/platform/platform-terms-of-use/"),
        ("LittleSkin · 用户服务条款", "https://manual.littleskin.cn/policies/tos")
    }

    Public Function EnsureResourceTermsAccepted(Optional prompt As Func(Of Integer) = Nothing) As Boolean
        If Settings.Get(Of Integer)("SystemJimmResourceTermsVersion") >= ResourceTermsVersion Then Return True
        Dim decision = If(prompt Is Nothing,
            MyMsgBoxWithLinks("JimmCL 提供资源搜索和下载入口。资源由各来源及其创作者提供，JimmCL 不托管或分发这些资源。" & vbCrLf &
                     "进入前，请阅读以下来源的条款，并在使用资源时遵守适用条款及作者的许可证。",
                     "资源使用条款", "已阅读并同意", "不同意", ResourceTermsLinks),
            prompt())
        If decision <> 1 Then Return False
        Settings.Set("SystemJimmResourceTermsVersion", ResourceTermsVersion)
        Return True
    End Function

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
