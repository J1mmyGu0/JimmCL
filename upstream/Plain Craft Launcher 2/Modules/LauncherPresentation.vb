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
    Private ReadOnly TraditionalCultures As String() = {"zh-TW", "zh-HK", "zh-MO", "zh-CHT"}
    Public Function ResolveLanguage(selection As String, Optional displayCulture As CultureInfo = Nothing) As String
        Select Case selection
            Case "zh-CN", "zh-TW", "en-US"
                Return selection
        End Select
        Dim name = If(displayCulture, SystemUiCulture).Name
        If name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) Then
            If name.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0 OrElse TraditionalCultures.Contains(name, StringComparer.OrdinalIgnoreCase) Then Return "zh-TW"
            Return "zh-CN"
        End If
        Return "en-US"
    End Function
    Public Function CurrentLanguage() As String
        Return ResolveLanguage(Settings.Get(Of String)("UiPresentationLanguage"))
    End Function
    Private ReadOnly Originals As New ConditionalWeakTable(Of DependencyObject, Dictionary(Of String, String))
    Private ReadOnly PendingRefresh As New HashSet(Of DependencyObject)
    Private Class CaptionWatch
        Public Descriptor As System.ComponentModel.DependencyPropertyDescriptor
        Public Handler As EventHandler
    End Class
    Private ReadOnly Watches As New ConditionalWeakTable(Of FrameworkElement, CaptionWatch)
    Private ReadOnly TrackedElements As New ConditionalWeakTable(Of FrameworkElement, Object)
    Private Sub OnCaptionLoaded(sender As Object, e As RoutedEventArgs)
        Dim element = TryCast(sender, FrameworkElement)
        If element Is Nothing Then Return
        ApplyElement(element, CurrentLanguage())
        ' Native Loaded/selection handlers can replace captions after this
        ' handler. Refresh the owning page once, after that batch has completed.
        If TypeOf element Is MyPageRight OrElse TypeOf element Is MyPageLeft OrElse TypeOf element Is Window Then
            QueueRefresh(element)
        End If
    End Sub
    Private Sub TrackElement(element As FrameworkElement, isData As Boolean)
        Dim marker As Object = Nothing
        If Not TrackedElements.TryGetValue(element, marker) Then
            TrackedElements.Add(element, New Object)
            ' WPF's Loaded broadcast optimization does not mark an element as
            ' interested when only a base class handler is registered. Actual
            ' instance subscriptions are required for ordinary TextBlocks/items.
            AddHandler element.Loaded, AddressOf OnCaptionLoaded
            AddHandler element.Unloaded, AddressOf OnCaptionUnloaded
        End If
        If element.IsLoaded AndAlso Not isData Then WatchCaption(element)
    End Sub
    Private Sub WatchCaption(element As FrameworkElement)
        If TypeOf element Is TextBox Then Return
        Dim dp = If(TypeOf element Is TextBlock, TextBlock.TextProperty, If(TypeOf element Is ContentControl AndAlso Not TypeOf element Is ComboBox, ContentControl.ContentProperty, Nothing))
        Dim existing As CaptionWatch = Nothing
        If dp Is Nothing OrElse Watches.TryGetValue(element, existing) Then Return
        Dim watch As New CaptionWatch With {.Descriptor = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(dp, element.GetType())}
        watch.Handler = Sub(s, args)
                            If Applying > 0 OrElse Not element.IsLoaded Then Return
                            ' Text can change inside an InlineCollection edit.
                            ' Rewriting it synchronously reenters WPF's text
                            ' container and can terminate the process. Coalesce
                            ' updates after the current text transaction returns.
                            QueueRefresh(element)
                        End Sub
        Watches.Add(element, watch)
        watch.Descriptor.AddValueChanged(element, watch.Handler)
    End Sub
    Private Sub OnCaptionUnloaded(sender As Object, e As RoutedEventArgs)
        Dim element = TryCast(sender, FrameworkElement), watch As CaptionWatch = Nothing
        If element IsNot Nothing AndAlso Watches.TryGetValue(element, watch) Then
            watch.Descriptor.RemoveValueChanged(element, watch.Handler)
            Watches.Remove(element)
        End If
    End Sub
    Public Sub QueueRefresh(element As FrameworkElement)
        If Not Installed OrElse element Is Nothing OrElse Not PendingRefresh.Add(element) Then Return
        element.Dispatcher.BeginInvoke(Windows.Threading.DispatcherPriority.Loaded, New Action(Sub()
            PendingRefresh.Remove(element)
            ApplyTree(element)
        End Sub))
    End Sub
    ' Do not parse the English catalog and build regular expressions at startup for Chinese users.
    Private ReadOnly English As New Lazy(Of Dictionary(Of String, String))(AddressOf LoadEnglish)
    Private Class CaptionTemplate
        Public Prefix As String
        Public Suffix As String
        Public Pattern As Regex
        Public Format As String
    End Class
    Private ReadOnly Templates As New Lazy(Of CaptionTemplate())(AddressOf LoadTemplates)
    Private Function LoadTemplates() As CaptionTemplate()
        Return English.Value.Where(Function(p) Regex.IsMatch(p.Key, "\{\d+\}")).OrderByDescending(Function(p) Regex.Replace(p.Key, "\{\d+\}", "").Length).Select(Function(p)
            Dim pattern = Regex.Escape(p.Key)
            pattern = Regex.Replace(pattern, "\\\{(\d+)}", Function(m) "(?<arg" & m.Groups(1).Value & ">[\s\S]*?)")
            Return New CaptionTemplate With {
                .Prefix = p.Key.Substring(0, p.Key.IndexOf("{"c)),
                .Suffix = p.Key.Substring(p.Key.LastIndexOf("}"c) + 1),
                .Pattern = New Regex("\A" & pattern & "\z", RegexOptions.CultureInvariant),
                .Format = p.Value
            }
        End Function).ToArray()
    End Function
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
        grid.Height = 34
        grid.ColumnDefinitions.Clear() : grid.RowDefinitions.Clear()
        grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        grid.ColumnDefinitions.Add(New ColumnDefinition()) : grid.ColumnDefinitions.Add(New ColumnDefinition())
        grid.RowDefinitions.Add(New RowDefinition())
        For Each radio In grid.Children.OfType(Of MyRadioBox)()
            Dim allowed = radio.Name = "RadioLauncherTheme0" OrElse radio.Name = "RadioLauncherTheme42"
            radio.IsEnabled = allowed : radio.Visibility = If(allowed, Visibility.Visible, Visibility.Collapsed)
            If allowed Then
                Grid.SetRow(radio, 0) : Grid.SetColumn(radio, If(radio.Name = "RadioLauncherTheme0", 1, 2))
            End If
        Next
        For Each label In grid.Children.OfType(Of TextBlock)()
            If Grid.GetRow(label) > 0 Then label.Visibility = Visibility.Collapsed
        Next
    End Sub
    Private Function LoadEnglish() As Dictionary(Of String, String)
        Using stream = GetType(LauncherPresentation).Assembly.GetManifestResourceStream("PCL.Localization.en.json")
            Using reader As New System.IO.StreamReader(stream)
                Dim result = JObject.Parse(reader.ReadToEnd()).Properties().ToDictionary(Function(p) Normalize(p.Name), Function(p) CStr(p.Value), StringComparer.Ordinal)
                Using helpStream = GetType(LauncherPresentation).Assembly.GetManifestResourceStream("JimmCL.Help.en.json")
                    Using helpReader As New System.IO.StreamReader(helpStream)
                        For Each caption As JProperty In JObject.Parse(helpReader.ReadToEnd()).Properties()
                            result(Normalize(caption.Name)) = CStr(caption.Value)
                        Next
                    End Using
                End Using
                Return result
            End Using
        End Using
    End Function
    Private Function Normalize(value As String) As String
        If value.IndexOf("&"c) >= 0 Then value = System.Net.WebUtility.HtmlDecode(value)
        Return If(value.Contains(vbCr), value.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf), value)
    End Function
    ' Called by native caption setters as well as the initial tree pass. This keeps
    ' asynchronous status changes localized without polling or changing user data.
    Public Function Caption(element As FrameworkElement, name As String, value As String) As String
        If Not Installed OrElse value Is Nothing Then Return value
        Return LocalizeCaption(element, name, value, CurrentLanguage())
    End Function
    Private Function LocalizeCaption(element As FrameworkElement, name As String, value As String, language As String) As String
        Dim original = Originals.GetOrCreateValue(element)
        Dim source = value, lastKey = name & ".last", lastValue As String = Nothing
        If original.TryGetValue(lastKey, lastValue) AndAlso lastValue = value Then source = original(name)
        Dim result = Translate(source, language)
        If language = "en-US" Then
            If TypeOf element Is ComboBoxItem AndAlso source = "关闭" Then result = "Disabled"
            If element.Name = "BtnVersion" Then result = "Versions"
            If element.Name = "BtnMore" Then result = "Manage"
        End If
        original(name) = source : original(lastKey) = result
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
        End If
        ApplyAll()
    End Sub
    Private ReadOnly CaptionPrefixes As String() = {"正式版 ", "预发布版 ", "快照版 ", "远古版 ", "未知版本", "可安装 Mod", "常规版本", "不常用版本", "愚人节版本", "收藏夹", "版本设置 - ", "当前版本：", "启动游戏", "正在加载", "全部版本 (", "背景图片（", "背景音乐（"}
    Private ReadOnly BulletChars As Char() = {"•"c, "·"c}
    Private ReadOnly SentenceEnds As Char() = {"。"c, "！"c, "？"c}
    Public Function Translate(text As String, language As String) As String
        language = ResolveLanguage(language)
        If text Is Nothing Then Return text
        If language = "zh-TW" Then
            If text.Length = 0 Then Return text
            'Windows 的繁体转换可能保留「圣」字。
            text = text.Replace("圣诞夜", "聖誕夜")
            Dim target As New System.Text.StringBuilder(text.Length + 1)
            If LCMapStringEx("zh-TW", &H4000000UI, text, -1, target, target.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) > 0 Then Return target.ToString()
            Return text
        End If
        If language <> "en-US" Then Return text
        Dim result As String = Nothing
        Dim catalog = English.Value
        Dim normalized = Normalize(text)
        If catalog.TryGetValue(normalized, result) Then Return result
        Dim trimmed = text.Trim()
        If trimmed.Length <> text.Length AndAlso catalog.TryGetValue(Normalize(trimmed), result) Then Return result
        If text.StartsWith("{") Then Return text
        For Each template In Templates.Value
            ' Templates are anchored. Keep the existing priority, including patterns starting with a placeholder.
            If Not normalized.StartsWith(template.Prefix, StringComparison.Ordinal) Then Continue For
            If Not normalized.EndsWith(template.Suffix, StringComparison.Ordinal) Then Continue For
            Dim match = template.Pattern.Match(normalized)
            If Not match.Success Then Continue For
            Return Regex.Replace(template.Format, "\{(\d+)\}", Function(m) match.Groups("arg" & m.Groups(1).Value).Value)
        Next
        ' Dialogs combine independent sentences and bullet points at runtime.
        ' Translate only catalogued sentences; captured names/paths stay intact.
        If text.Contains(vbLf) Then Return String.Join(vbLf, normalized.Split({vbLf}, StringSplitOptions.None).Select(Function(line) Translate(line, language)))
        If text.IndexOfAny(BulletChars) >= 0 Then
            Dim bullet = Regex.Match(text, "^(\s*[•·]\s*)(.+)$")
            If bullet.Success Then Return bullet.Groups(1).Value & Translate(bullet.Groups(2).Value, language)
        End If
        If text.IndexOfAny(SentenceEnds) >= 0 Then
            Dim sentences = Regex.Split(text, "(?<=[。！？])(?=.)")
            If sentences.Length > 1 Then Return String.Concat(sentences.Select(Function(sentence) Translate(sentence, language)))
        End If
        If text.StartsWith("已选择 ", StringComparison.Ordinal) Then
            Dim selected = Regex.Match(text, "^已选择 (\d+) 个文件$")
            If selected.Success Then Return selected.Groups(1).Value & " files selected"
        End If
        For Each prefix In CaptionPrefixes
            If text.StartsWith(prefix, StringComparison.Ordinal) AndAlso catalog.TryGetValue(prefix.Trim(), result) Then Return result & If(prefix.EndsWith(" "), " ", "") & text.Substring(prefix.Length)
        Next
        Return text
    End Function
    Private Function IsInstanceData(element As FrameworkElement) As Boolean
        Dim current As DependencyObject = element
        While current IsNot Nothing
            Dim item = TryCast(current, MyListItem)
            If item IsNot Nothing AndAlso TypeOf item.Tag Is McInstance Then Return True
            Dim framework = TryCast(current, FrameworkElement)
            If framework IsNot Nothing AndAlso String.Equals(TryCast(framework.Tag, String), "JimmCL.UserData", StringComparison.Ordinal) Then Return True
            Dim export = If(framework Is Nothing, Nothing, TryCast(framework.Tag, ExportOption))
            If export IsNot Nothing AndAlso export.UserContent Then Return True
            If TypeOf current Is MyResourceItem OrElse TypeOf current Is MyLocalModItem Then
                If current Is element OrElse {"LabTitle", "LabSubtitle", "LabTitleRaw", "LabInfo"}.Contains(element.Name) Then Return True
            End If
            current = LogicalTreeHelper.GetParent(current)
        End While
        Return String.Equals(TryCast(element.Tag, String), "JimmCL.UserData", StringComparison.Ordinal) OrElse element.Name = "LabName"
    End Function
    Private Sub TranslateRuns(inlines As Documents.InlineCollection, language As String)
        ' Replacing Run.Text invalidates WPF's live InlineCollection enumerator.
        For Each inline As Documents.Inline In inlines.ToArray()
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
    Private Sub RefreshResourceLanguage(element As FrameworkElement, language As String)
        Dim original = Originals.GetOrCreateValue(element)
        If Not original.ContainsKey("resource.locale") OrElse original("resource.locale") <> language Then
            original("resource.locale") = language
            If TypeOf element Is MyLocalModItem Then CType(element, MyLocalModItem).RefreshLanguage()
            If TypeOf element Is MyResourceItem AndAlso TypeOf element.Tag Is ResourceProject Then
                Dim item = CType(element, MyResourceItem), project = CType(element.Tag, ResourceProject)
                Dim titles = project.GetControlTitle(True)
                item.Title = titles.Title : item.SubTitle = titles.SubTitle : item.Tags = project.Tags
                item.LabTime.Text = If(language = "en-US", project.LastUpdate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringUtils.FormatTimeSpan(project.LastUpdate - Date.Now, True))
                item.LabDownload.Text = If(language = "en-US", project.DownloadCount.ToString("N0", CultureInfo.GetCultureInfo("en-US")),
                    If(project.DownloadCount > 100000000, Math.Round(project.DownloadCount / 100000000, 2) & " 亿",
                    If(project.DownloadCount > 100000, Math.Floor(project.DownloadCount / 10000) & " 万", project.DownloadCount.ToString())))
            End If
        End If
    End Sub

    ' Cache only type metadata. Tags, parent chains, text and fonts can change when controls are reused.
    Private ReadOnly CaptionProperties As New System.Collections.Concurrent.ConcurrentDictionary(Of Type, PropertyInfo())
    Private ReadOnly DescribeCaptions As Func(Of Type, PropertyInfo()) = AddressOf GetCaptionProperties
    Private Function GetCaptionProperties(controlType As Type) As PropertyInfo()
        Dim result As New List(Of PropertyInfo)
        For Each name In {"Text", "Title", "Header", "Content", "ToolTip", "HintText", "Info"}
            ' Selector.Text and editable input are state. Changing them can also clear the selection.
            If (name = "Text" OrElse name = "Content") AndAlso GetType(ComboBox).IsAssignableFrom(controlType) Then Continue For
            If name = "Text" AndAlso GetType(TextBox).IsAssignableFrom(controlType) Then Continue For
            Dim prop = controlType.GetProperty(name, BindingFlags.Public Or BindingFlags.Instance)
            If prop IsNot Nothing AndAlso prop.CanRead AndAlso prop.CanWrite AndAlso prop.GetIndexParameters().Length = 0 Then result.Add(prop)
        Next
        Return result.ToArray()
    End Function
    Private Sub ApplyElement(element As FrameworkElement, language As String)
        If element Is Nothing Then Return
        Dim isData = IsInstanceData(element)
        TrackElement(element, isData)
        If TypeOf element Is MyLocalModItem OrElse TypeOf element Is MyResourceItem Then RefreshResourceLanguage(element, language)
        If element.Name = "PanLauncherTheme" AndAlso TypeOf element Is Grid Then LayoutThemes(CType(element, Grid), language)
        Dim isMotd = String.Equals(TryCast(element.Tag, String), "PCL.MOTD", StringComparison.Ordinal) OrElse element.Name.IndexOf("motd", StringComparison.OrdinalIgnoreCase) >= 0
        Dim block = TryCast(element, TextBlock)
        Dim hasRuns = block IsNot Nothing AndAlso Not isMotd AndAlso Not isData AndAlso block.Inlines.Count > 1
        If hasRuns Then TranslateRuns(block.Inlines, language)
        For Each prop In CaptionProperties.GetOrAdd(element.GetType(), DescribeCaptions)
            Dim name = prop.Name
            If isData AndAlso name <> "ToolTip" Then Continue For
            If (isMotd OrElse hasRuns) AndAlso name = "Text" Then Continue For
            Dim current = TryCast(prop.GetValue(element, Nothing), String)
            If current Is Nothing Then Continue For
            Dim translated = LocalizeCaption(element, name, current, language)
            If current <> translated Then
                Dim descriptor = System.ComponentModel.DependencyPropertyDescriptor.FromName(name, element.GetType(), element.GetType())
                If descriptor IsNot Nothing AndAlso Not descriptor.IsReadOnly AndAlso BindingOperations.IsDataBound(element, descriptor.DependencyProperty) Then
                    element.SetCurrentValue(descriptor.DependencyProperty, translated)
                Else
                    prop.SetValue(element, translated, Nothing)
                End If
            End If
        Next
        Dim fontProperty = If(TypeOf element Is TextBlock, TextBlock.FontFamilyProperty, If(TypeOf element Is Control, Control.FontFamilyProperty, Nothing))
        If fontProperty Is Nothing Then Return
        Dim font = Settings.Get(Of String)(If(isMotd, "UiMotdFont", "UiGlobalFont"))
        Dim original As Dictionary(Of String, String) = Nothing
        If Not String.IsNullOrWhiteSpace(font) Then
            original = Originals.GetOrCreateValue(element)
            If Not original.ContainsKey("font") Then original("font") = If(element.ReadLocalValue(fontProperty) Is DependencyProperty.UnsetValue, "", CType(element.GetValue(fontProperty), FontFamily).Source)
            If CType(element.GetValue(fontProperty), FontFamily).Source <> font Then element.SetCurrentValue(fontProperty, New FontFamily(font))
            original("font.applied") = "yes"
        ElseIf Originals.TryGetValue(element, original) AndAlso original.ContainsKey("font.applied") Then
            If original("font") = "" Then
                element.ClearValue(fontProperty)
            Else
                element.SetCurrentValue(fontProperty, New FontFamily(original("font")))
            End If
            original.Remove("font.applied")
        End If
    End Sub
    Public Sub ApplyTree(node As DependencyObject)
        If node Is Nothing OrElse Not Installed Then Return
        Applying += 1
        Try
            ApplyBranch(node, New HashSet(Of DependencyObject), CurrentLanguage())
        Finally
            Applying -= 1
        End Try
    End Sub
    Private Sub ApplyBranch(node As DependencyObject, visited As HashSet(Of DependencyObject), language As String)
        If node Is Nothing OrElse Not visited.Add(node) Then Return
        ApplyElement(TryCast(node, FrameworkElement), language)
        For Each child In LogicalTreeHelper.GetChildren(node).OfType(Of DependencyObject).ToArray()
            ApplyBranch(child, visited, language)
        Next
        ' Selector items in unopened popups and template visuals are not reliably
        ' part of the logical tree. Never assign ComboBox.Text or SelectedIndex.
        If TypeOf node Is ItemsControl Then
            For Each child In CType(node, ItemsControl).Items.OfType(Of DependencyObject).ToArray()
                ApplyBranch(child, visited, language)
            Next
        End If
        If TypeOf node Is Visual OrElse TypeOf node Is Media3D.Visual3D Then
            For i = 0 To VisualTreeHelper.GetChildrenCount(node) - 1
                ApplyBranch(VisualTreeHelper.GetChild(node, i), visited, language)
            Next
        End If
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
    Public Sub InstallLanguageSettings(panel As StackPanel)
        Dim languageCard As New MyCard With {.Title = "语言", .Name = "PresentationSettings", .Margin = New Thickness(0, 0, 0, 15)}
        Dim languagePanel As New StackPanel With {.Margin = New Thickness(25, 40, 25, 18)}
        Dim language As New MyComboBox With {.Name = "PresentationLanguage", .Height = 28, .Margin = New Thickness(12, 4, 0, 4)}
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
        Dim region As New MyComboBox With {.Name = "PresentationRegion", .Height = 28, .Margin = New Thickness(12, 4, 0, 4)}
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
        panel.Children.Add(languageCard)
        ApplyTree(panel)
    End Sub

    Public Sub InstallSettings(panel As StackPanel)
        If panel.Children.OfType(Of FrameworkElement).Any(Function(e) e.Name = "PresentationFonts") Then Return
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
        panel.Children.Insert(Math.Min(1, panel.Children.Count), fontCard)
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
