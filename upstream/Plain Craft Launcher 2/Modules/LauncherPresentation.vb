Imports System.Globalization
Imports System.Reflection
Imports System.Runtime.CompilerServices
Imports System.Runtime.InteropServices
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Media
Imports System.Windows.Data
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json.Linq

Public Module LauncherPresentation
    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode)>
    Private Function LCMapStringEx(locale As String, flags As UInteger, source As String, sourceLength As Integer, destination As System.Text.StringBuilder, destinationLength As Integer, version As IntPtr, reserved As IntPtr, sortHandle As IntPtr) As Integer
    End Function
    Private Installed As Boolean
    Private RootWindow As Window
    Private Applying As Integer
    Private ReadOnly SystemCulture As CultureInfo = CultureInfo.CurrentCulture
    Private ReadOnly SystemUiCulture As CultureInfo = CultureInfo.CurrentUICulture
    Public Function ResolveLanguage(selection As String, Optional displayCulture As CultureInfo = Nothing) As String
        If {"zh-CN", "zh-TW", "en-US"}.Contains(selection) Then Return selection
        Dim name = If(displayCulture, SystemUiCulture).Name
        If name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) Then
            If name.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0 OrElse {"zh-TW", "zh-HK", "zh-MO", "zh-CHT"}.Contains(name, StringComparer.OrdinalIgnoreCase) Then Return "zh-TW"
            Return "zh-CN"
        End If
        Return "en-US"
    End Function
    Public Function CurrentLanguage() As String
        Return ResolveLanguage(Settings.Get(Of String)("UiPresentationLanguage"))
    End Function
    Private ReadOnly Originals As New ConditionalWeakTable(Of DependencyObject, Dictionary(Of String, String))
    Private ReadOnly English As Dictionary(Of String, String) = LoadEnglish()
    Private Class ThemeLayout
        Public ReadOnly Columns As ColumnDefinition()
        Public ReadOnly Rows As RowDefinition()
        Public ReadOnly Positions As New Dictionary(Of UIElement, Integer())
        Public ReadOnly Height As Double
        Public Sub New(grid As Grid)
            Columns = grid.ColumnDefinitions.ToArray() : Rows = grid.RowDefinitions.ToArray() : Height = grid.Height
            For Each child As UIElement In grid.Children : Positions(child) = {Grid.GetRow(child), Grid.GetColumn(child)} : Next
        End Sub
    End Class
    Private ReadOnly ThemeLayouts As New ConditionalWeakTable(Of Grid, ThemeLayout)
    Private Sub LayoutThemes(grid As Grid, language As String)
        Dim layout = ThemeLayouts.GetValue(grid, Function(g) New ThemeLayout(g))
        grid.ColumnDefinitions.Clear() : grid.RowDefinitions.Clear()
        If language = "en-US" Then
            grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            For i = 1 To 3 : grid.ColumnDefinitions.Add(New ColumnDefinition()) : Next
            For i = 1 To 6 : grid.RowDefinitions.Add(New RowDefinition With {.Height = New GridLength(38)}) : Next
            grid.Height = 228
            Dim radios = grid.Children.OfType(Of MyRadioBox).Where(Function(r) Regex.IsMatch(r.Name, "^RadioLauncherTheme[0-9]+$")).OrderBy(Function(r) If(r.Name = "RadioLauncherTheme42", 42, Integer.Parse(r.Name.Substring("RadioLauncherTheme".Length)))).ToArray()
            For i = 0 To radios.Length - 1 : Grid.SetRow(radios(i), i \ 3) : Grid.SetColumn(radios(i), i Mod 3 + 1) : Next
        Else
            For Each column In layout.Columns : grid.ColumnDefinitions.Add(column) : Next
            For Each definition As RowDefinition In layout.Rows : grid.RowDefinitions.Add(definition) : Next
            For Each pair In layout.Positions : Grid.SetRow(pair.Key, pair.Value(0)) : Grid.SetColumn(pair.Key, pair.Value(1)) : Next
            grid.Height = layout.Height
        End If
    End Sub
    Private Function LoadEnglish() As Dictionary(Of String, String)
        Using stream = GetType(LauncherPresentation).Assembly.GetManifestResourceStream("PCL.Localization.en.json")
            Using reader As New System.IO.StreamReader(stream)
                Return JObject.Parse(reader.ReadToEnd()).Properties().ToDictionary(Function(p) Normalize(p.Name), Function(p) CStr(p.Value), StringComparer.Ordinal)
            End Using
        End Using
    End Function
    Private Function Normalize(value As String) As String
        Return System.Net.WebUtility.HtmlDecode(value).Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
    End Function
    ' Called by native caption setters as well as the initial tree pass. This keeps
    ' asynchronous status changes localized without polling or changing user data.
    Public Function Caption(element As FrameworkElement, name As String, value As String) As String
        If Not Installed OrElse value Is Nothing Then Return value
        Dim original = Originals.GetOrCreateValue(element)
        Dim source = value
        If original.ContainsKey(name & ".last") AndAlso original(name & ".last") = value Then source = original(name)
        Dim result = Translate(source, CurrentLanguage())
        If CurrentLanguage() = "en-US" Then
            If element.Name = "BtnVersion" Then result = "Versions"
            If element.Name = "BtnMore" Then result = "Manage"
        End If
        original(name) = source : original(name & ".last") = result
        Return result
    End Function
    Public Sub Initialize(window As Window)
        RootWindow = window
        If Not Settings.Get(Of Boolean)("Source4LinkEnabled") Then
            Settings.Set("UiHiddenPageLink", False)
            Settings.Set("UiHiddenSetupLink", False)
            Settings.Set("Source4LinkEnabled", True)
        End If
        If Not Installed Then
            Installed = True
            EventManager.RegisterClassHandler(GetType(FrameworkElement), FrameworkElement.LoadedEvent,
                New RoutedEventHandler(Sub(sender, e) ApplyElement(TryCast(sender, FrameworkElement))))
        End If
        ApplyAll()
    End Sub
    Public Function Translate(text As String, language As String) As String
        language = ResolveLanguage(language)
        If text Is Nothing OrElse text.StartsWith("{") Then Return text
        If language = "zh-TW" Then
            If text.Length = 0 Then Return text
            Dim target As New System.Text.StringBuilder(text.Length + 1)
            If LCMapStringEx("zh-TW", &H4000000UI, text, -1, target, target.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) > 0 Then Return target.ToString()
            Return text
        End If
        If language <> "en-US" Then Return text
        Dim result As String = Nothing
        If English.TryGetValue(Normalize(text), result) Then Return result
        If English.TryGetValue(Normalize(text.Trim()), result) Then Return result
        Dim selected = Regex.Match(text, "^已选择 (\d+) 个文件$")
        If selected.Success Then Return selected.Groups(1).Value & " files selected"
        For Each prefix In {"正式版 ", "预发布版 ", "快照版 ", "远古版 ", "未知版本", "可安装 Mod", "常规版本", "不常用版本", "愚人节版本", "收藏夹", "版本设置 - ", "当前版本：", "启动游戏", "正在加载", "全部版本 (", "背景图片（", "背景音乐（"}
            If text.StartsWith(prefix, StringComparison.Ordinal) AndAlso English.TryGetValue(prefix.Trim(), result) Then Return result & If(prefix.EndsWith(" "), " ", "") & text.Substring(prefix.Length)
        Next
        Return text
    End Function
    Private Function IsInstanceData(element As FrameworkElement) As Boolean
        Dim current As DependencyObject = element
        While current IsNot Nothing
            Dim item = TryCast(current, MyListItem)
            If item IsNot Nothing AndAlso TypeOf item.Tag Is McInstance Then Return True
            current = LogicalTreeHelper.GetParent(current)
        End While
        Return String.Equals(TryCast(element.Tag, String), "JimmCL.UserData", StringComparison.Ordinal) OrElse element.Name = "LabCave" OrElse element.Name = "LabName"
    End Function
    Private Sub TranslateRuns(inlines As Documents.InlineCollection, language As String)
        For Each inline As Documents.Inline In inlines
            If TypeOf inline Is Documents.Run Then
                Dim run = CType(inline, Documents.Run)
                Dim saved = Originals.GetOrCreateValue(run)
                Dim source = run.Text
                If saved.ContainsKey("Text.last") AndAlso saved("Text.last") = source Then source = saved("Text")
                Dim translated = Translate(source, language)
                saved("Text") = source : saved("Text.last") = translated
                If run.Text <> translated Then run.SetCurrentValue(Documents.Run.TextProperty, translated)
            ElseIf TypeOf inline Is Documents.Span Then
                TranslateRuns(CType(inline, Documents.Span).Inlines, language)
            End If
        Next
    End Sub
    Private Sub ApplyElement(element As FrameworkElement)
        If element Is Nothing Then Return
        Dim language = CurrentLanguage()
        Dim original = Originals.GetOrCreateValue(element)
        If element.Name = "PanLauncherTheme" AndAlso TypeOf element Is Grid Then LayoutThemes(CType(element, Grid), language)
        Dim isMotd = String.Equals(TryCast(element.Tag, String), "PCL.MOTD", StringComparison.Ordinal) OrElse element.Name.IndexOf("motd", StringComparison.OrdinalIgnoreCase) >= 0
        If TypeOf element Is TextBlock AndAlso Not isMotd AndAlso Not IsInstanceData(element) AndAlso CType(element, TextBlock).Inlines.Count > 1 Then TranslateRuns(CType(element, TextBlock).Inlines, language)
        For Each name In {"Text", "Title", "Header", "Content", "ToolTip", "HintText", "Info"}
            ' Selector.Text is state, not a caption. Changing it clears selection and
            ' raises SelectionChanged synchronously (including SelectedIndex = -1).
            If TypeOf element Is ComboBox AndAlso (name = "Text" OrElse name = "Content") Then Continue For
            If (TypeOf element Is TextBox AndAlso name = "Text") OrElse (isMotd AndAlso name = "Text") Then Continue For
            If IsInstanceData(element) AndAlso name <> "ToolTip" Then Continue For
            If TypeOf element Is TextBlock AndAlso CType(element, TextBlock).Inlines.Count > 1 AndAlso name = "Text" Then Continue For
            Dim prop = element.GetType().GetProperty(name, BindingFlags.Public Or BindingFlags.Instance)
            If prop Is Nothing OrElse Not prop.CanRead OrElse Not prop.CanWrite OrElse prop.GetIndexParameters().Length <> 0 Then Continue For
            Dim current = TryCast(prop.GetValue(element, Nothing), String)
            If current Is Nothing Then Continue For
            Dim translated = Caption(element, name, current)
            If current <> translated Then
                Dim descriptor = System.ComponentModel.DependencyPropertyDescriptor.FromName(name, element.GetType(), element.GetType())
                If descriptor IsNot Nothing AndAlso Not descriptor.IsReadOnly AndAlso BindingOperations.IsDataBound(element, descriptor.DependencyProperty) Then
                    element.SetCurrentValue(descriptor.DependencyProperty, translated)
                Else
                    prop.SetValue(element, translated, Nothing)
                End If
            End If
        Next
        Dim font = Settings.Get(Of String)(If(isMotd, "UiMotdFont", "UiGlobalFont"))
        Dim fontProperty = If(TypeOf element Is TextBlock, TextBlock.FontFamilyProperty, If(TypeOf element Is Control, Control.FontFamilyProperty, Nothing))
        If fontProperty Is Nothing Then Return
        If Not String.IsNullOrWhiteSpace(font) Then
            If Not original.ContainsKey("font") Then original("font") = If(element.ReadLocalValue(fontProperty) Is DependencyProperty.UnsetValue, "", CType(element.GetValue(fontProperty), FontFamily).Source)
            If CType(element.GetValue(fontProperty), FontFamily).Source <> font Then element.SetCurrentValue(fontProperty, New FontFamily(font))
            original("font.applied") = "yes"
        ElseIf original.ContainsKey("font.applied") Then
            If original("font") = "" Then
                element.ClearValue(fontProperty)
            Else
                element.SetCurrentValue(fontProperty, New FontFamily(original("font")))
            End If
            original.Remove("font.applied")
        End If
    End Sub
    Public Sub ApplyTree(node As DependencyObject)
        If node Is Nothing Then Return
        Applying += 1
        Try
            ApplyElement(TryCast(node, FrameworkElement))
            For Each child In LogicalTreeHelper.GetChildren(node).OfType(Of DependencyObject).ToArray()
                ApplyTree(child)
            Next
        Finally
            Applying -= 1
        End Try
    End Sub
    Public Sub ApplyAll()
        Dim language = CurrentLanguage()
        Dim region = Settings.Get(Of String)("UiPresentationRegion")
        Dim culture = If(region = "system", SystemCulture, CultureInfo.GetCultureInfo(region))
        System.Threading.Thread.CurrentThread.CurrentCulture = culture
        CultureInfo.DefaultThreadCurrentCulture = culture
        System.Threading.Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo(language)
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(language)
        If RootWindow IsNot Nothing Then
            RootWindow.Language = System.Windows.Markup.XmlLanguage.GetLanguage(culture.Name)
            ApplyTree(RootWindow)
        End If
    End Sub
    Private Function MakeCombo(values As IEnumerable(Of String), key As String, Optional defaultLabel As String = "默认") As MyComboBox
        Dim combo As New MyComboBox With {.Name = key, .MinWidth = 240, .Height = 28, .Margin = New Thickness(12, 4, 0, 4)}
        combo.Items.Add(New MyComboBoxItem With {.Content = defaultLabel, .Tag = ""})
        For Each value In values
            combo.Items.Add(New MyComboBoxItem With {.Content = value, .Tag = value})
        Next
        Dim saved = Settings.Get(Of String)(key)
        combo.SelectedItem = combo.Items.OfType(Of MyComboBoxItem).FirstOrDefault(Function(item) CStr(item.Tag) = saved)
        If combo.SelectedIndex < 0 Then combo.SelectedIndex = 0
        AddHandler combo.SelectionChanged, Sub()
                                              If Applying > 0 OrElse combo.SelectedIndex < 0 Then Return
                                              Settings.Set(key, CStr(CType(combo.SelectedItem, MyComboBoxItem).Tag))
                                              ApplyAll()
                                              ApplyTree(combo.Parent)
                                          End Sub
        Return combo
    End Function
    Private Sub Row(panel As Panel, label As String, control As FrameworkElement)
        Dim rowPanel As New DockPanel With {.LastChildFill = True, .Margin = New Thickness(0, 4, 0, 4)}
        rowPanel.Children.Add(New TextBlock With {.Text = label, .Width = 110, .TextWrapping = TextWrapping.Wrap, .VerticalAlignment = VerticalAlignment.Center})
        rowPanel.Children.Add(control) : panel.Children.Add(rowPanel)
    End Sub
    Public Sub InstallSettings(panel As StackPanel)
        If panel.Children.OfType(Of FrameworkElement).Any(Function(e) e.Name = "PresentationSettings") Then Return
        Dim languageCard As New MyCard With {.Title = "语言", .Name = "PresentationSettings", .Margin = New Thickness(0, 0, 0, 15)}
        Dim languagePanel As New StackPanel With {.Margin = New Thickness(25, 40, 25, 18)}
        Dim language As New MyComboBox With {.Name = "PresentationLanguage", .MinWidth = 240, .Height = 28, .Margin = New Thickness(12, 4, 0, 4)}
        Dim languages = {"system", "zh-CN", "zh-TW", "en-US"}
        For Each caption As String In {"跟随系统语言", "简体中文", "繁體中文", "English"} : language.Items.Add(New MyComboBoxItem With {.Content = caption}) : Next
        language.SelectedIndex = Array.IndexOf(languages, Settings.Get(Of String)("UiPresentationLanguage"))
        If language.SelectedIndex < 0 Then language.SelectedIndex = 0
        AddHandler language.SelectionChanged, Sub()
                                                 If Applying > 0 OrElse language.SelectedIndex < 0 OrElse language.SelectedIndex >= languages.Length Then Return
                                                 Settings.Set("UiPresentationLanguage", languages(language.SelectedIndex))
                                                 ApplyAll() : ApplyTree(panel)
                                             End Sub
        Row(languagePanel, "界面语言", language)
        Dim region As New MyComboBox With {.Name = "PresentationRegion", .MinWidth = 240, .Height = 28, .Margin = New Thickness(12, 4, 0, 4)}
        Dim regions = {"system", "zh-CN", "zh-TW", "en-US", "en-GB"}
        For Each caption As String In {"跟随系统区域格式", "中国大陆", "台灣", "United States", "United Kingdom"} : region.Items.Add(New MyComboBoxItem With {.Content = caption}) : Next
        region.SelectedIndex = Array.IndexOf(regions, Settings.Get(Of String)("UiPresentationRegion"))
        If region.SelectedIndex < 0 Then region.SelectedIndex = 0
        AddHandler region.SelectionChanged, Sub()
                                              If Applying > 0 OrElse region.SelectedIndex < 0 OrElse region.SelectedIndex >= regions.Length Then Return
                                              Settings.Set("UiPresentationRegion", regions(region.SelectedIndex))
                                              ApplyAll() : ApplyTree(panel)
                                          End Sub
        Row(languagePanel, "区域格式", region)
        languageCard.Children.Add(languagePanel)
        Dim fontCard As New MyCard With {.Title = "字体", .Name = "PresentationFonts", .Margin = New Thickness(0, 0, 0, 15)}
        Dim fontsPanel As New StackPanel With {.Margin = New Thickness(25, 40, 25, 18)}
        Dim fonts = System.Windows.Media.Fonts.SystemFontFamilies.Select(Function(f) f.Source).Distinct().OrderBy(Function(f) f, StringComparer.CurrentCultureIgnoreCase).ToArray()
        Row(fontsPanel, "全局字体", MakeCombo(fonts, "UiGlobalFont"))
        Row(fontsPanel, "MOTD 字体", MakeCombo(fonts, "UiMotdFont"))
        Dim motdPreview As New TextBlock With {.Text = "MOTD preview: A Minecraft Server · 欢迎加入", .Tag = "PCL.MOTD", .Margin = New Thickness(0, 12, 0, 0), .TextWrapping = TextWrapping.Wrap}
        fontsPanel.Children.Add(motdPreview)
        Dim address As New MyTextBox With {.Text = "localhost:25565", .MinWidth = 200, .Height = 28, .Margin = New Thickness(0, 12, 0, 8)}
        Dim query As New MyButton With {.Text = "读取服务器 MOTD", .Height = 35, .Width = 190, .HorizontalAlignment = HorizontalAlignment.Left}
        AddHandler query.Click, Async Sub()
                                   Dim endpoint = address.Text
                                   query.IsEnabled = False
                                   Try
                                       motdPreview.Text = Await System.Threading.Tasks.Task.Run(Function() QueryMotd(endpoint))
                                   Catch ex As Exception
                                       motdPreview.Text = ex.Message
                                   Finally
                                       query.IsEnabled = True
                                   End Try
                               End Sub
        fontsPanel.Children.Add(address) : fontsPanel.Children.Add(query)
        fontCard.Children.Add(fontsPanel)
        panel.Children.Insert(Math.Min(1, panel.Children.Count), languageCard) : panel.Children.Insert(Math.Min(2, panel.Children.Count), fontCard)
        ApplyTree(panel)
    End Sub
    Private Sub WriteVarInt(stream As System.IO.Stream, value As Integer)
        Do
            Dim part = value And &H7F
            value = value >> 7
            stream.WriteByte(CByte(part Or If(value > 0, &H80, 0)))
        Loop While value > 0
    End Sub
    Private Function ReadVarInt(stream As System.IO.Stream) As Integer
        Dim result = 0
        For index = 0 To 4
            Dim part = stream.ReadByte()
            If part < 0 Then Throw New System.IO.EndOfStreamException()
            result = result Or ((part And &H7F) << (index * 7))
            If (part And &H80) = 0 Then Return result
        Next
        Throw New System.IO.InvalidDataException("Invalid Minecraft packet")
    End Function
    Public Function QueryMotd(address As String) As String
        Dim target As Uri = Nothing
        If Not Uri.TryCreate("tcp://" & address.Trim(), UriKind.Absolute, target) OrElse target.Host = "" OrElse target.UserInfo <> "" Then Throw New ArgumentException("Invalid server address")
        Dim port = If(target.Port < 0, 25565, target.Port)
        If port < 1 OrElse port > 65535 Then Throw New ArgumentException("Invalid server port")
        Using client As New System.Net.Sockets.TcpClient()
            If Not client.ConnectAsync(target.DnsSafeHost, port).Wait(5000) Then Throw New TimeoutException("Server connection timed out")
            Using stream = client.GetStream()
                stream.ReadTimeout = 5000 : stream.WriteTimeout = 5000
                Using handshake As New System.IO.MemoryStream()
                    WriteVarInt(handshake, 0) : WriteVarInt(handshake, 767)
                    Dim host = System.Text.Encoding.UTF8.GetBytes(target.Host)
                    WriteVarInt(handshake, host.Length) : handshake.Write(host, 0, host.Length)
                    handshake.WriteByte(CByte(port >> 8)) : handshake.WriteByte(CByte(port And &HFF)) : WriteVarInt(handshake, 1)
                    WriteVarInt(stream, CInt(handshake.Length)) : handshake.Position = 0 : handshake.CopyTo(stream)
                End Using
                stream.Write(New Byte() {1, 0}, 0, 2)
                Dim packetLength = ReadVarInt(stream)
                If packetLength < 2 OrElse packetLength > 1024 * 1024 Then Throw New System.IO.InvalidDataException("Invalid status packet length")
                Dim packet(packetLength - 1) As Byte
                Dim offset = 0
                While offset < packet.Length
                    Dim count = stream.Read(packet, offset, packet.Length - offset)
                    If count = 0 Then Throw New System.IO.EndOfStreamException()
                    offset += count
                End While
                Using data As New System.IO.MemoryStream(packet)
                    If ReadVarInt(data) <> 0 Then Throw New System.IO.InvalidDataException("Unexpected status response")
                    Dim length = ReadVarInt(data)
                    If length < 0 OrElse length > data.Length - data.Position Then Throw New System.IO.InvalidDataException("Invalid status JSON length")
                    Dim json(length - 1) As Byte : data.Read(json, 0, length)
                    Dim status = JObject.Parse(System.Text.Encoding.UTF8.GetString(json))
                    Return MotdText(status("description"))
                End Using
            End Using
        End Using
    End Function
    Private Function MotdText(value As JToken) As String
        If value Is Nothing Then Return ""
        If value.Type = JTokenType.String Then Return CStr(value)
        If value.Type = JTokenType.Array Then Return String.Concat(value.Select(Function(child) MotdText(child)))
        Return CStr(value("text")) & If(value("extra") Is Nothing, "", MotdText(value("extra")))
    End Function
End Module
