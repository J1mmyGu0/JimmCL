Imports System.Globalization
Imports System.Reflection
Imports System.Runtime.CompilerServices
Imports System.Runtime.InteropServices
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Media
Imports Newtonsoft.Json.Linq

Public Module LauncherPresentation
    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode)>
    Private Function LCMapStringEx(locale As String, flags As UInteger, source As String, sourceLength As Integer, destination As System.Text.StringBuilder, destinationLength As Integer, version As IntPtr, reserved As IntPtr, sortHandle As IntPtr) As Integer
    End Function
    Private Installed As Boolean
    Private RootWindow As Window
    Private Applying As Integer
    Private ReadOnly SystemCulture As CultureInfo = CultureInfo.CurrentCulture
    Private ReadOnly Originals As New ConditionalWeakTable(Of DependencyObject, Dictionary(Of String, String))
    Private ReadOnly English As Dictionary(Of String, String) = LoadEnglish()
    Private Function LoadEnglish() As Dictionary(Of String, String)
        Using stream = GetType(LauncherPresentation).Assembly.GetManifestResourceStream("PCL.Localization.en.json")
            Using reader As New System.IO.StreamReader(stream)
                Return JObject.Parse(reader.ReadToEnd()).ToObject(Of Dictionary(Of String, String))()
            End Using
        End Using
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
        If text Is Nothing OrElse text.StartsWith("{") Then Return text
        If language = "zh-TW" Then
            If text.Length = 0 Then Return text
            Dim target As New System.Text.StringBuilder(text.Length + 1)
            If LCMapStringEx("zh-TW", &H4000000UI, text, -1, target, target.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) > 0 Then Return target.ToString()
            Return text
        End If
        If language <> "en-US" Then Return text
        Dim result As String = Nothing
        If English.TryGetValue(text, result) Then Return result
        Return text
    End Function
    Private Sub ApplyElement(element As FrameworkElement)
        If element Is Nothing Then Return
        Dim language = Settings.Get(Of String)("UiPresentationLanguage")
        Dim original = Originals.GetOrCreateValue(element)
        Dim isMotd = String.Equals(TryCast(element.Tag, String), "PCL.MOTD", StringComparison.Ordinal) OrElse element.Name.IndexOf("motd", StringComparison.OrdinalIgnoreCase) >= 0
        For Each name In {"Text", "Title", "Header", "Content", "ToolTip", "HintText"}
            ' Selector.Text is state, not a caption. Changing it clears selection and
            ' raises SelectionChanged synchronously (including SelectedIndex = -1).
            If TypeOf element Is ComboBox AndAlso (name = "Text" OrElse name = "Content") Then Continue For
            If (TypeOf element Is TextBox AndAlso name = "Text") OrElse (isMotd AndAlso name = "Text") Then Continue For
            Dim prop = element.GetType().GetProperty(name, BindingFlags.Public Or BindingFlags.Instance)
            If prop Is Nothing OrElse Not prop.CanRead OrElse Not prop.CanWrite OrElse prop.GetIndexParameters().Length <> 0 Then Continue For
            Dim current = TryCast(prop.GetValue(element, Nothing), String)
            If current Is Nothing Then Continue For
            Dim source = current
            If original.ContainsKey(name & ".last") AndAlso original(name & ".last") = current Then source = original(name)
            Dim translated = Translate(source, language)
            original(name) = source : original(name & ".last") = translated
            If current <> translated Then
                Dim descriptor = System.ComponentModel.DependencyPropertyDescriptor.FromName(name, element.GetType(), element.GetType())
                If descriptor IsNot Nothing AndAlso Not descriptor.IsReadOnly Then
                    element.SetCurrentValue(descriptor.DependencyProperty, translated)
                Else
                    prop.SetValue(element, translated, Nothing)
                End If
            End If
        Next
        Dim font = Settings.Get(Of String)(If(isMotd, "UiMotdFont", "UiGlobalFont"))
        Dim family As FontFamily = If(String.IsNullOrWhiteSpace(font), Nothing, New FontFamily(font))
        Dim textElement = TryCast(element, TextBlock)
        If textElement IsNot Nothing Then
            If Not original.ContainsKey("font") Then original("font") = If(textElement.ReadLocalValue(TextBlock.FontFamilyProperty) Is DependencyProperty.UnsetValue, "", textElement.FontFamily.Source)
            If family IsNot Nothing Then
                textElement.SetCurrentValue(TextBlock.FontFamilyProperty, family)
            ElseIf original("font") = "" Then
                textElement.ClearValue(TextBlock.FontFamilyProperty)
            Else
                textElement.SetCurrentValue(TextBlock.FontFamilyProperty, New FontFamily(original("font")))
            End If
        End If
        Dim control = TryCast(element, Control)
        If control IsNot Nothing Then
            If Not original.ContainsKey("font") Then original("font") = If(control.ReadLocalValue(Control.FontFamilyProperty) Is DependencyProperty.UnsetValue, "", control.FontFamily.Source)
            If family IsNot Nothing Then
                control.SetCurrentValue(Control.FontFamilyProperty, family)
            ElseIf original("font") = "" Then
                control.ClearValue(Control.FontFamilyProperty)
            Else
                control.SetCurrentValue(Control.FontFamilyProperty, New FontFamily(original("font")))
            End If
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
        Dim language = Settings.Get(Of String)("UiPresentationLanguage")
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
        rowPanel.Children.Add(New TextBlock With {.Text = label, .Width = 110, .VerticalAlignment = VerticalAlignment.Center})
        rowPanel.Children.Add(control) : panel.Children.Add(rowPanel)
    End Sub
    Public Sub InstallSettings(panel As StackPanel)
        If panel.Children.OfType(Of FrameworkElement).Any(Function(e) e.Name = "PresentationSettings") Then Return
        Dim languageCard As New MyCard With {.Title = "语言", .Name = "PresentationSettings", .Margin = New Thickness(0, 0, 0, 15)}
        Dim languagePanel As New StackPanel With {.Margin = New Thickness(25, 40, 25, 18)}
        Dim language As New MyComboBox With {.Name = "PresentationLanguage", .MinWidth = 240, .Height = 28, .Margin = New Thickness(12, 4, 0, 4)}
        Dim languages = {"zh-CN", "zh-TW", "en-US"}
        For Each caption As String In {"简体中文", "繁體中文", "English"} : language.Items.Add(New MyComboBoxItem With {.Content = caption}) : Next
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
