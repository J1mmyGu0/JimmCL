Public Class PageDownloadLunar
    Inherits MyPageRight

    Friend Const NoMoreLunarPlusUrl As String = "https://github.com/Zyhloh/NoMoreLunarPlus"
    Friend Const NoMoreLunarPlusNotice As String = "NoMoreLunarPlus 由第三方提供。它会修改本机 Lunar Client 启动器，使原程序签名失效。使用前请阅读作者说明，并了解恢复方法。"

    Private ReadOnly Status As New TextBlock With {.TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 0, 0, 12)}
    Private ReadOnly DownloadButton As MyButton = PageDownloadSkin.Button("下载 Lunar Client", 185)
    Private ReadOnly RefreshButton As MyButton = PageDownloadSkin.Button("刷新安装状态", 145)

    Public Sub New()
        Dim panel As New StackPanel With {.Margin = New Thickness(25)}
        Dim header As New StackPanel
        Dim intro As New DockPanel With {.Margin = New Thickness(0, 0, 0, 12)}
        Dim icon As New Image With {.Source = LunarMark, .Width = 36, .Height = 36,
            .VerticalAlignment = VerticalAlignment.Top, .Margin = New Thickness(0, 2, 12, 0)}
        DockPanel.SetDock(icon, Dock.Left)
        intro.Children.Add(icon)
        Dim text As New StackPanel
        Dim description = Note("Lunar Client 是面向 Minecraft Java 版的第三方客户端，内置游戏模组和个性化选项。")
        description.Margin = New Thickness(0, 0, 0, 4)
        text.Children.Add(description)
        Dim instructions = Note("安装后，在启动页的版本选择中打开 Lunar 版本。")
        instructions.Margin = New Thickness(0)
        text.Children.Add(instructions)
        intro.Children.Add(text)
        header.Children.Add(intro)
        header.Children.Add(Status)
        Dim actions As New WrapPanel
        DownloadButton.ColorType = MyButton.ColorState.Highlight
        actions.Children.Add(DownloadButton)
        actions.Children.Add(RefreshButton)
        header.Children.Add(actions)
        panel.Children.Add(Card("Lunar Client", header))

        Dim tools As New StackPanel
        tools.Children.Add(Note("NoMoreLunarPlus 可隐藏 Lunar 启动器内的广告和推广。"))
        Dim viewTool = PageDownloadSkin.Button("查看作者项目", 160)
        viewTool.Name = "NoMoreLunarPlusProject"
        AddHandler viewTool.Click, AddressOf ShowNoMoreLunarPlus
        tools.Children.Add(viewTool)
        panel.Children.Add(Card("NoMoreLunarPlus", tools))
        Child = Scroll(panel)
        AddHandler Loaded, Sub() ReloadCatalog()
        AddHandler DownloadButton.Click, Sub() Install()
        AddHandler RefreshButton.Click, Sub() ReloadCatalog()
    End Sub

    Private Sub ShowNoMoreLunarPlus()
        If MyMsgBox(PageDownloadSkin.L(NoMoreLunarPlusNotice), PageDownloadSkin.L("第三方工具"),
                    PageDownloadSkin.L("我已了解，继续"), PageDownloadSkin.L("取消")) <> 1 Then Return
        OpenWebsite(NoMoreLunarPlusUrl)
    End Sub

    Public Sub ReloadCatalog()
        SetStatus(If(LunarIntegration.FindLauncher() Is Nothing, "未安装 Lunar Client。可以下载官方安装程序。", "已安装 Lunar Client。"))
    End Sub

    Private Async Sub Install()
        If LunarIntegration.FindLauncher() Is Nothing AndAlso
           MyMsgBox("未安装 Lunar Client。是否下载安装？", "安装 Lunar Client", "下载安装", "取消") <> 1 Then Return
        DownloadButton.IsEnabled = False
        RefreshButton.IsEnabled = False
        Hint("正在下载 Lunar Client 安装程序……")
        Try
            Dim installer = Await LunarIntegration.DownloadInstaller()
            Using installerProcess = Process.Start(New ProcessStartInfo(installer) With {.UseShellExecute = True})
            End Using
            Hint("已打开官方安装程序。安装完成后可刷新状态。", HintType.Green)
        Catch
            Hint("Lunar Client 安装程序下载或打开失败，请重试。", HintType.Red)
        Finally
            DownloadButton.IsEnabled = True
            RefreshButton.IsEnabled = True
        End Try
    End Sub

    Private Sub SetStatus(text As String)
        PageDownloadSkin.Message(Status, text)
    End Sub

    Friend Shared Function Note(text As String, Optional translate As Boolean = True) As TextBlock
        Return New TextBlock With {.Text = If(translate, PageDownloadSkin.L(text), text), .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 0, 0, 12)}
    End Function

    Friend Shared Function Card(title As String, content As StackPanel) As MyCard
        Dim cardContainer As New MyCard With {.Title = title, .Margin = New Thickness(0, 0, 0, 15)}
        content.Margin = New Thickness(18, 39, 18, 12)
        cardContainer.Children.Add(content)
        Return cardContainer
    End Function

    Friend Shared Function Scroll(panel As StackPanel) As MyScrollViewer
        Return New MyScrollViewer With {.Content = panel, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
    End Function

    Friend Const LunarBadgePath As String = "F0 M12,2 L22,8 L22,19 L14,22 L14,20 L20,17.6 L20,9.2 L12,4.3 L4,9.2 L4,18 L2,19 L2,8 Z"
    Friend Shared ReadOnly LunarMark As ImageSource = CreateLunarMark()

    Private Shared Function CreateLunarMark() As ImageSource
        ' Lunar’s badge and crescent, with no square background.
        Dim badge = Geometry.Parse(LunarBadgePath)
        Dim crescent = Geometry.Parse("M11,6 C6,7 4,11 4,15 C4,17 3,19 1,20 C6,23 14,23 21,19 C17,19 13,17 11,14 C9,11 9.5,8 11,6 Z")
        Dim mark As New DrawingGroup
        mark.Children.Add(New GeometryDrawing(Brushes.Black, Nothing, badge))
        mark.Children.Add(New GeometryDrawing(Brushes.Black, Nothing, crescent))
        Dim image As New DrawingImage(mark)
        image.Freeze()
        Return image
    End Function
End Class

Public Class LunarVersionList
    Inherits ContentControl

    Private ReadOnly Rows As New StackPanel
    Private ReadOnly StarredRows As New StackPanel
    Private ReadOnly StarredCard As MyCard
    Private ReadOnly Status As TextBlock = PageDownloadLunar.Note("")
    Private Busy As Boolean

    Public Sub New()
        HorizontalContentAlignment = HorizontalAlignment.Stretch
        VerticalContentAlignment = VerticalAlignment.Stretch
        Dim panel As New StackPanel With {.Margin = New Thickness(25)}
        Dim body As New StackPanel
        body.Children.Add(Status)
        body.Children.Add(Rows)
        StarredCard = PageDownloadLunar.Card("收藏夹", StarredRows)
        StarredCard.Visibility = Visibility.Collapsed
        panel.Children.Add(StarredCard)
        panel.Children.Add(PageDownloadLunar.Card("Lunar 版本", body))
        Content = PageDownloadLunar.Scroll(panel)
    End Sub

    Public Async Sub ReloadProfiles()
        If Busy Then Return
        Busy = True
        PageDownloadSkin.Message(Status, "正在读取 Lunar 版本……")
        Dim versions As List(Of LunarIntegration.Profile) = Nothing
        Try
            versions = Await Task.Run(Function() LunarIntegration.ReadProfiles()).ConfigureAwait(False)
        Catch
        End Try
        Await Dispatcher.InvokeAsync(Sub()
                                         Try
                                             Render(versions)
                                         Finally
                                             Busy = False
                                         End Try
                                     End Sub).Task.ConfigureAwait(False)
    End Sub

    Friend Sub Render(versions As List(Of LunarIntegration.Profile), Optional favorites As HashSet(Of Guid) = Nothing)
        Rows.Children.Clear()
        StarredRows.Children.Clear()
        StarredCard.Visibility = Visibility.Collapsed
        Status.Visibility = Visibility.Visible
        If versions Is Nothing Then
            PageDownloadSkin.Message(Status, "无法读取 Lunar 版本，请重新打开版本选择。")
            Return
        End If
        If versions.Count = 0 Then
            PageDownloadSkin.Message(Status, "请先打开 Lunar Client 以初始化版本列表。")
            Return
        End If
        Status.Visibility = Visibility.Collapsed
        If favorites Is Nothing Then favorites = LunarIntegration.FavoriteIds()
        Dim icon = PageDownloadLunar.LunarMark
        For Each profile In versions
            Dim starred = favorites.Contains(profile.Id)
            Dim onFavorite As Action(Of Boolean) =
                Sub(marked)
                    LunarIntegration.SetFavorite(profile.Id, marked)
                    Render(versions)
                End Sub
            Rows.Children.Add(VersionRow(profile, icon, starred, onFavorite))
            If starred Then StarredRows.Children.Add(VersionRow(profile, icon, starred, onFavorite))
        Next
        StarredCard.Visibility = If(StarredRows.Children.Count > 0, Visibility.Visible, Visibility.Collapsed)
    End Sub

    Private Shared Function VersionRow(profile As LunarIntegration.Profile, icon As ImageSource, starred As Boolean,
                                       setFavorite As Action(Of Boolean)) As MyListItem
        Dim row As New MyListItem With {
            .Title = profile.Name, .Info = profile.GameVersion, .Tag = profile,
            .Type = MyListItem.CheckType.Clickable, .MinPaddingRight = 65,
            .Height = 46, .IsScaleAnimationEnabled = False
        }
        UseIcon(row, icon, 23)
        Dim star As New MyIconButton With {
            .Logo = If(starred, Logo.IconButtonLikeFill, Logo.IconButtonLikeLine),
            .ToolTip = PageDownloadSkin.L(If(starred, "取消收藏", "收藏")), .LogoScale = 1.1
        }
        Dim manage As New MyIconButton With {.Logo = Logo.IconButtonSetup, .ToolTip = PageDownloadSkin.L("版本设置"), .LogoScale = 1.05}
        AddHandler star.Click, Sub() setFavorite(Not starred)
        AddHandler manage.Click, Sub() PageLunarManage.Open(profile)
        row.Buttons = {star, manage}
        AddHandler row.Click, Sub()
                                  LunarIntegration.SelectProfile(profile)
                                  HorizonIntegration.SelectBuild(Nothing)
                                  FrmLaunchLeft?.RefreshButtonsUI()
                                  FrmMain.PageBack()
                              End Sub
        Return row
    End Function

    Friend Shared Sub UseIcon(item As MyListItem, source As ImageSource, size As Double)
        If item.PathLogo Is Nothing Then item.Logo = PageDownloadLunar.LunarBadgePath
        Dim original = item.PathLogo
        Dim icon As New Image With {.Source = source, .Width = size, .Height = size, .Stretch = Stretch.Uniform,
            .HorizontalAlignment = HorizontalAlignment.Center, .VerticalAlignment = VerticalAlignment.Center, .IsHitTestVisible = False, .Tag = item}
        Grid.SetColumn(icon, Grid.GetColumn(original))
        Grid.SetRowSpan(icon, Grid.GetRowSpan(original))
        item.Children.Remove(original)
        item.PathLogo = icon
        item.Children.Add(icon)
    End Sub
End Class

Public Class PageLunarManage
    Inherits MyPageRight
    Implements IRefreshable

    Public ReadOnly Sidebar As New MyPageLeft
    Public ReadOnly Profile As LunarIntegration.Profile
    Private ReadOnly Body As New StackPanel With {.Margin = New Thickness(25)}
    Private ReadOnly Overview As New StackPanel
    Private ReadOnly Description As New StackPanel
    Private DefinitionRequested As Boolean
    Private ReadOnly OverviewScroll As MyScrollViewer
    Private ModsPage As PageInstanceMod

    Friend ReadOnly Property ActiveMods As PageInstanceMod
        Get
            Return If(Child Is ModsPage, ModsPage, Nothing)
        End Get
    End Property

    Public Shared Sub Open(profile As LunarIntegration.Profile)
        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.LunarManage, .Additional = New PageLunarManage(profile)})
    End Sub

    Public Sub New(entry As LunarIntegration.Profile)
        Profile = entry
        Sidebar.Width = 155
        Dim menu As New StackPanel With {.Margin = New Thickness(0, 12, 0, 0)}
        Sidebar.Children.Add(menu)
        Dim overviewTab = Tab("概览", Logo.InstanceOverview)
        Dim modsTab = Tab("Mod 管理", Logo.InstanceMods)
        Dim refresh As New MyIconButton With {.Logo = Logo.IconButtonRefresh, .LogoScale = 0.85, .ToolTip = PageDownloadSkin.L("刷新")}
        AddHandler refresh.Click, Sub()
                                      modsTab.Checked = True
                                      ActiveMods?.RefreshLunarMods()
                                  End Sub
        modsTab.MinPaddingRight = 35
        modsTab.Buttons = {refresh}
        menu.Children.Add(overviewTab)
        menu.Children.Add(modsTab)
        overviewTab.Checked = True
        AddHandler overviewTab.Check, Sub() ShowOverview()
        AddHandler modsTab.Check, Sub() ShowMods()
        OverviewScroll = PageDownloadLunar.Scroll(Body)
        Dim header As New DockPanel
        Dim icon As New Image With {.Source = PageDownloadLunar.LunarMark, .Width = 40, .Height = 40, .Margin = New Thickness(0, 0, 14, 0), .VerticalAlignment = VerticalAlignment.Center}
        DockPanel.SetDock(icon, Dock.Left)
        header.Children.Add(icon)
        Dim details As New StackPanel
        details.Children.Add(New TextBlock With {.Text = entry.Name, .FontSize = 17, .TextTrimming = TextTrimming.CharacterEllipsis})
        details.Children.Add(New TextBlock With {.Text = "Minecraft " & entry.GameVersion, .Opacity = 0.7, .Margin = New Thickness(0, 4, 0, 0)})
        header.Children.Add(details)
        Dim summary As New StackPanel
        summary.Children.Add(header)
        Overview.Children.Add(PageDownloadLunar.Card("概览", summary))
        Overview.Children.Add(Description)
        ShowOverview()
        AddHandler Loaded, Sub() LoadDefinition()
    End Sub

    Private Shared Function Tab(title As String, geometry As String) As MyListItem
        Return New MyListItem With {.Title = title, .Logo = geometry, .Type = MyListItem.CheckType.RadioBox, .Height = 36, .IsScaleAnimationEnabled = False}
    End Function

    Private Sub ShowOverview()
        If Not Body.Children.Contains(Overview) Then Body.Children.Add(Overview)
        Child = OverviewScroll
    End Sub

    Private Async Sub LoadDefinition()
        If DefinitionRequested Then Return
        DefinitionRequested = True
        Description.Children.Add(PageDownloadLunar.Note("正在读取 Lunar 官方说明……"))
        Dim definition As (String, String, String, String) = (Nothing, Nothing, Nothing, Nothing)
        Try
            definition = Await LunarIntegration.VersionDefinition(Profile).ConfigureAwait(False)
        Catch
            DefinitionRequested = False
        End Try
        Await Dispatcher.InvokeAsync(Sub()
                                         Description.Children.Clear()
                                         Dim official As New StackPanel
                                         If String.IsNullOrWhiteSpace(definition.Item2) AndAlso String.IsNullOrWhiteSpace(definition.Item4) Then
                                             official.Children.Add(PageDownloadLunar.Note("暂无该版本的 Lunar 官方说明。"))
                                         Else
                                             If Not String.IsNullOrWhiteSpace(definition.Item1) Then official.Children.Add(New TextBlock With {.Text = definition.Item1, .FontWeight = FontWeights.SemiBold, .Margin = New Thickness(0, 0, 0, 7)})
                                             If Not String.IsNullOrWhiteSpace(definition.Item2) Then official.Children.Add(PageDownloadLunar.Note(definition.Item2, False))
                                             If Not String.IsNullOrWhiteSpace(definition.Item3) Then official.Children.Add(New TextBlock With {.Text = definition.Item3, .FontWeight = FontWeights.SemiBold, .Margin = New Thickness(0, 0, 0, 7)})
                                             If Not String.IsNullOrWhiteSpace(definition.Item4) Then official.Children.Add(PageDownloadLunar.Note(definition.Item4, False))
                                         End If
                                         Description.Children.Add(PageDownloadLunar.Card("Lunar 官方版本说明", official))
                                     End Sub).Task.ConfigureAwait(False)
    End Sub

    Private Sub RefreshActiveTab() Implements IRefreshable.Refresh
        If ActiveMods IsNot Nothing Then
            ActiveMods.RefreshLunarMods()
        Else
            DefinitionRequested = False
            Description.Children.Clear()
            LoadDefinition()
        End If
    End Sub

    Private Sub ShowMods()
        If ModsPage Is Nothing Then
            Dim folder = LunarIntegration.ModsFolderFor(Profile)
            If folder Is Nothing Then
                Dim panel As New StackPanel With {.Margin = New Thickness(25)}
                Dim message As New StackPanel
                message.Children.Add(PageDownloadLunar.Note("此 Lunar 档案尚未配置 Mod 文件夹。请先在 Lunar Client 中启动一次。"))
                panel.Children.Add(PageDownloadLunar.Card("Mod 管理", message))
                Child = PageDownloadLunar.Scroll(panel)
                Return
            End If
            ModsPage = New PageInstanceMod(Profile)
        End If
        Child = ModsPage
    End Sub
End Class
