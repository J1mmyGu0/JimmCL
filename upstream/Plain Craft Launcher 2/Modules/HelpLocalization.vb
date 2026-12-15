Imports Newtonsoft.Json.Linq
Imports System.Xml.Linq

' Help resources are shipped independently of compiled UI captions. Keep paths,
' event identifiers, code examples and contributor names unchanged.
Public Module HelpLocalization
    Public Const Revision As String = "jimmcl-help-1.0.9"
    Private ReadOnly ReferencePages As JObject = ReadCatalog("JimmCL.Help.Pages.en.json")
    Private ReadOnly Links As JObject = ReadCatalog("JimmCL.Help.Links.json")
    Private Function ReadCatalog(name As String) As JObject
        Using stream = GetType(HelpLocalization).Assembly.GetManifestResourceStream(name)
            Using reader As New System.IO.StreamReader(stream)
                Return JObject.Parse(reader.ReadToEnd())
            End Using
        End Using
    End Function
    Public Function ResolveUrl(url As String, language As String) As String
        If url.EndsWith("#jimmcl-original", StringComparison.Ordinal) Then Return url.Substring(0, url.Length - "#jimmcl-original".Length)
        If LauncherPresentation.ResolveLanguage(language) <> "en-US" Then Return url
        Dim value = Links(System.Net.WebUtility.UrlDecode(url))
        Return If(value Is Nothing, url, CStr(value))
    End Function
    Public Function ReferenceContent(url As String, language As String) As String
        If LauncherPresentation.ResolveLanguage(language) <> "en-US" Then Return Nothing
        Return CStr(ReferencePages(System.Net.WebUtility.UrlDecode(url))?("xaml"))
    End Function
    Public Function TryOpenReference(url As String) As Boolean
        Dim content = ReferenceContent(url, LauncherPresentation.CurrentLanguage())
        If content Is Nothing Then Return False
        Dim title = CStr(ReferencePages(System.Net.WebUtility.UrlDecode(url))("title"))
        PageOtherHelp.EnterHelpPage(New HelpEntry(title, content))
        Return True
    End Function
    Public Function PrepareXaml(content As String, language As String, builtIn As Boolean) As String
        If Not builtIn Then Return content
        ' Do not inherit PCL's registry backup commands or recommend falsifying
        ' account age. These corrections apply in both display languages.
        content = content.Replace("如果你是 Microsoft 家庭中的一员，请进入 Microsoft 家庭设置查看家庭管理者，并用家庭管理者的账号更改年龄。", "如果账号属于 Microsoft 家庭，请让家庭组织者在 Xbox 隐私与在线安全设置中检查并管理多人游戏权限。")
        content = content.Replace("解决方法：点击下方按钮进入 Microsoft 账户信息设置，并更改个人资料中的年龄，使其大于 18 周岁。再进入 Xbox 隐私和在线安全，选择 Xbox 与 Windows 10 设备在线安全，把 ““您可以加入多人游戏”” 设置为 ““允许””。", "请保持账号出生日期准确。在 Xbox 隐私与在线安全设置中检查““您可以加入多人游戏””；儿童账号的此项权限需要由家庭组织者管理。")
        ' Translation happens before token expansion so examples retain their
        ' context; only caption attributes and prose nodes are changed.
        Dim root = XElement.Parse("<Root xmlns:local=""urn:pcl"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" xmlns:sys=""urn:sys"" xmlns:core=""urn:core"" xmlns:corewpf=""urn:corewpf"">" & content & "</Root>")
        For Each element In root.Descendants()
            For Each attribute In element.Attributes().ToArray()
                If {"Text", "Title", "Info", "Content", "HintText", "ToolTip"}.Contains(attribute.Name.LocalName) Then attribute.Value = LauncherPresentation.Translate(attribute.Value, language)
            Next
            For Each node In element.Nodes().OfType(Of XText)().ToArray()
                If Not String.IsNullOrWhiteSpace(node.Value) Then node.Value = LauncherPresentation.Translate(node.Value.Trim(), language)
            Next
            If language = "en-US" AndAlso element.Name.LocalName = "TextBlock" AndAlso element.Attribute("TextWrapping") Is Nothing Then element.SetAttributeValue("TextWrapping", "Wrap")
        Next
        ' Preserve original namespace prefixes expected by the custom XAML host.
        Return String.Concat(root.Nodes().Select(Function(n) n.ToString(SaveOptions.DisableFormatting))).Replace("xmlns:local=""urn:pcl""", "").Replace("xmlns:sys=""urn:sys""", "").Replace("xmlns:core=""urn:core""", "").Replace("xmlns:corewpf=""urn:corewpf""", "").Replace("HKEY_CURRENT_USER\Software\PCL", "HKEY_CURRENT_USER\Software\JimmCL").Replace("PCLRegBackup.reg", "JimmCLRegBackup.reg")
    End Function
End Module
