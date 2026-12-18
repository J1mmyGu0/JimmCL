Public Class HorizonVersionList
    Inherits ContentControl

    Private ReadOnly Rows As New StackPanel
    Private ReadOnly Status As TextBlock = PageDownloadLunar.Note("")

    Public Sub New()
        HorizontalContentAlignment = HorizontalAlignment.Stretch
        VerticalContentAlignment = VerticalAlignment.Stretch
        Dim Panel As New StackPanel With {.Margin = New Thickness(25)}
        Dim Body As New StackPanel
        Body.Children.Add(Status)
        Body.Children.Add(Rows)
        Panel.Children.Add(PageDownloadLunar.Card("Horizon 版本", Body))
        Content = PageDownloadLunar.Scroll(Panel)
    End Sub

    Public Sub ReloadBuilds()
        Rows.Children.Clear()
        Dim Builds As List(Of HorizonStore.InstalledBuild)
        Try
            Builds = HorizonIntegration.Store.GetInstalledBuilds()
        Catch ex As Exception
            Logger.Error(ex, "读取 Horizon 已安装版本失败")
            PageDownloadSkin.Message(Status, "读取 Horizon 版本失败，请重试。")
            Status.Visibility = Visibility.Visible
            Return
        End Try
        If Builds.Count = 0 Then
            PageDownloadSkin.Message(Status, "尚未安装 Horizon 版本。请先在资源页的 Horizon 页面下载。")
            Status.Visibility = Visibility.Visible
            Return
        End If
        Status.Visibility = Visibility.Collapsed
        For Each Build In Builds
            Dim Current = Build
            Dim Row As New MyListItem With {
                .Title = Current.Name, .Info = "Minecraft " & Current.MinecraftVersion & " · JimmCL/.horizionminecraft",
                .Tag = Build, .Type = MyListItem.CheckType.Clickable, .MinPaddingRight = 55, .Height = 46,
                .IsScaleAnimationEnabled = False, .Logo = HorizonIntegration.HorizonLogo
            }
            AddHandler Row.Click, Sub(sender, e)
                                      HorizonIntegration.SelectBuild(Current.Tag)
                                      FrmLaunchLeft?.RefreshButtonsUI()
                                      FrmMain.PageBack()
                                  End Sub
            Dim DeleteButton As New MyIconButton With {
                .Logo = Logo.IconButtonDelete, .ToolTip = PageDownloadSkin.L("删除版本"), .LogoScale = 1.0
            }
            AddHandler DeleteButton.Click, Sub() ConfirmDelete(Current)
            Row.Buttons = {DeleteButton}
            Rows.Children.Add(Row)
        Next
    End Sub

    Private Sub ConfirmDelete(Build As HorizonStore.InstalledBuild)
        Dim Caption = PageDownloadSkin.L("确定要删除此 Horizon 版本吗？") & vbCrLf & Build.Name & vbCrLf &
            PageDownloadSkin.L("版本文件和已准备的资源会被删除，存档与 Horizon Mod 会保留。")
        If MyMsgBox(Caption, PageDownloadSkin.L("删除 Horizon 版本"), PageDownloadSkin.L("删除"),
                    PageDownloadSkin.L("取消"), IsWarn:=True) <> 1 Then Return
        Try
            HorizonIntegration.DeleteBuild(Build.Tag)
            Hint(PageDownloadSkin.L("Horizon 版本已删除。"), HintType.Green)
            ReloadBuilds()
            FrmLaunchLeft?.RefreshButtonsUI()
        Catch ex As Exception
            Logger.Error(ex, "删除 Horizon 版本失败")
            Hint(PageDownloadSkin.L("删除 Horizon 版本失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

End Class

''' <summary>
''' Horizon 版本设置：概览与 Mod 管理，沿用 JimmCL 原生页面样式。
''' </summary>
Public Class PageHorizonManage
    Inherits MyPageRight
    Implements IRefreshable

    Public ReadOnly Sidebar As New MyPageLeft
    Public ReadOnly Build As HorizonStore.InstalledBuild
    Private ReadOnly OverviewPanel As New StackPanel With {.Margin = New Thickness(25)}
    Private ReadOnly ModsPanel As New StackPanel With {.Margin = New Thickness(25)}
    Private ReadOnly OverviewScroll As MyScrollViewer
    Private ReadOnly ModsScroll As MyScrollViewer
    Private ReadOnly ModsTab As MyListItem

    Public Shared Sub Open(build As HorizonStore.InstalledBuild)
        If build Is Nothing Then Return
        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.HorizonManage, .Additional = New PageHorizonManage(build)})
    End Sub

    Public Sub New(entry As HorizonStore.InstalledBuild)
        Build = entry
        OverviewScroll = PageDownloadLunar.Scroll(OverviewPanel)
        ModsScroll = PageDownloadLunar.Scroll(ModsPanel)
        Sidebar.Width = 155
        Dim menu As New StackPanel With {.Margin = New Thickness(0, 12, 0, 0)}
        Sidebar.Children.Add(menu)
        Dim overviewTab = Tab(PageDownloadSkin.L("概览"), Logo.InstanceOverview)
        ModsTab = Tab(PageDownloadSkin.L("Mod 管理"), Logo.InstanceMods)
        Dim refresh As New MyIconButton With {.Logo = Logo.IconButtonRefresh, .LogoScale = 0.85, .ToolTip = PageDownloadSkin.L("刷新")}
        AddHandler refresh.Click, Sub()
                                      ModsTab.Checked = True
                                      RefreshMods()
                                  End Sub
        ModsTab.MinPaddingRight = 35
        ModsTab.Buttons = {refresh}
        menu.Children.Add(overviewTab)
        menu.Children.Add(ModsTab)
        AddHandler overviewTab.Check, Sub() ShowOverview()
        AddHandler ModsTab.Check, Sub() ShowMods()
        overviewTab.Checked = True
        AddHandler Loaded, Sub() RefreshActiveTab()
        ShowOverview()
    End Sub

    Private Shared Function Tab(title As String, geometry As String) As MyListItem
        Return New MyListItem With {.Title = title, .Logo = geometry, .Type = MyListItem.CheckType.RadioBox, .Height = 36, .IsScaleAnimationEnabled = False}
    End Function

    Private Sub ShowOverview()
        Child = OverviewScroll
        RefreshOverview()
    End Sub

    Private Sub ShowMods()
        Child = ModsScroll
        RefreshMods()
    End Sub

    Public Sub RefreshActiveTab() Implements IRefreshable.Refresh
        If Child Is ModsScroll Then
            RefreshMods()
        Else
            RefreshOverview()
        End If
    End Sub

    Private Sub RefreshOverview()
        OverviewPanel.Children.Clear()
        Dim Current = HorizonIntegration.Store.GetInstalledBuild(Build.Tag)
        If Current Is Nothing Then
            Dim missing As New StackPanel
            missing.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("这个 Horizon 版本已经不存在。")))
            OverviewPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("版本管理"), missing))
            Return
        End If
        Dim header As New DockPanel With {.LastChildFill = True}
        Dim icon As New Image With {
            .Source = New System.Windows.Media.Imaging.BitmapImage(New Uri(HorizonIntegration.HorizonLogo)),
            .Width = 42, .Height = 42, .Margin = New Thickness(0, 0, 14, 0), .VerticalAlignment = VerticalAlignment.Center
        }
        DockPanel.SetDock(icon, Dock.Left)
        header.Children.Add(icon)
        Dim details As New StackPanel
        details.Children.Add(New TextBlock With {.Text = Current.Name, .FontSize = 17, .FontWeight = FontWeights.SemiBold, .TextTrimming = TextTrimming.CharacterEllipsis})
        details.Children.Add(New TextBlock With {.Text = "Minecraft " & Current.MinecraftVersion & " · JimmCL/.horizionminecraft", .Opacity = 0.65, .Margin = New Thickness(0, 4, 0, 0)})
        header.Children.Add(details)
        Dim summary As New StackPanel
        summary.Children.Add(header)
        summary.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("此版本的文件与已准备好的游戏资源保存在启动器旁的 .horizionminecraft 中，不使用 Java 启动。"), False))
        OverviewPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("Horizon 版本"), summary))

        Dim paths As New StackPanel
        paths.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("版本文件：") & Current.VersionDir, False))
        paths.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("游戏、存档与 Mod：") & HorizonIntegration.Store.GameDir, False))
        OverviewPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("文件位置"), paths))

        Dim actions As New WrapPanel
        Dim openVersion = PageDownloadSkin.Button(PageDownloadSkin.L("打开版本文件夹"), 170)
        AddHandler openVersion.Click, Sub() OpenExplorer(Current.VersionDir)
        Dim openGame = PageDownloadSkin.Button(PageDownloadSkin.L("打开游戏文件夹"), 170)
        AddHandler openGame.Click, Sub()
                                       Directory.CreateDirectory(HorizonIntegration.Store.GameDir)
                                       OpenExplorer(HorizonIntegration.Store.GameDir)
                                   End Sub
        Dim browse = PageDownloadSkin.Button(PageDownloadSkin.L("浏览 Horizion Mod"), 185)
        browse.ColorType = MyButton.ColorState.Highlight
        AddHandler browse.Click, Sub() FrmMain.PageChange(FormMain.PageType.Download, FormMain.PageSubType.DownloadHorizonMod)
        Dim deleteButton = PageDownloadSkin.Button(PageDownloadSkin.L("删除版本"), 140)
        AddHandler deleteButton.Click, Sub() DeleteCurrentBuild(Current)
        actions.Children.Add(openVersion)
        actions.Children.Add(openGame)
        actions.Children.Add(browse)
        actions.Children.Add(deleteButton)
        Dim actionContainer As New StackPanel
        actionContainer.Children.Add(actions)
        OverviewPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("操作"), actionContainer))
    End Sub

    Private Sub RefreshMods()
        ModsPanel.Children.Clear()
        Dim installedMods = HorizonIntegration.Store.GetInstalledMods().Values.OrderBy(Function(value) value.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
        Dim header As New StackPanel
        header.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("在这里启用、禁用或删除已安装的 Horizon Mod。更改会写入 .horizionminecraft 的游戏目录，并在下次启动 Horizon 时生效。")))
        Dim actions As New WrapPanel
        Dim browse = PageDownloadSkin.Button(PageDownloadSkin.L("浏览 Horizion Mod"), 185)
        browse.ColorType = MyButton.ColorState.Highlight
        AddHandler browse.Click, Sub() FrmMain.PageChange(FormMain.PageType.Download, FormMain.PageSubType.DownloadHorizonMod)
        Dim openFolder = PageDownloadSkin.Button(PageDownloadSkin.L("打开 Mod 文件夹"), 170)
        AddHandler openFolder.Click, Sub()
                                         Dim folder = Path.Combine(HorizonIntegration.Store.GameDir, "horizon-mods")
                                         Directory.CreateDirectory(folder)
                                         OpenExplorer(folder)
                                     End Sub
        actions.Children.Add(browse)
        actions.Children.Add(openFolder)
        header.Children.Add(actions)
        ModsPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("已安装 Mod") & " (" & installedMods.Count & ")", header))
        If installedMods.Count = 0 Then
            Dim empty As New StackPanel
            empty.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("还没有安装 Horizon Mod。可以前往 Horizion Mod 页面浏览并安装。")))
            ModsPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("Mod 列表"), empty))
            Return
        End If
        Dim listCard As New MyCard With {.Title = PageDownloadSkin.L("Mod 列表"), .Margin = New Thickness(0, 0, 0, 15)}
        Dim listBody As New StackPanel With {.Margin = New Thickness(12, 38, 12, 10)}
        For Each ModEntry In installedMods
            Dim CurrentMod = ModEntry
            Dim Enabled = HorizonIntegration.Store.IsModEnabled(CurrentMod.Id)
            Dim row As New MyListItem With {
                .Title = CurrentMod.Name, .Tag = CurrentMod, .Logo = Logo.InstanceMods,
                .Info = PageDownloadSkin.L("版本 ") & CurrentMod.Version & " · " & PageDownloadSkin.L(If(Enabled, "已启用", "已禁用")),
                .Height = 46, .Type = MyListItem.CheckType.Clickable, .MinPaddingRight = 104,
                .IsScaleAnimationEnabled = False
            }
            Dim openFile As New MyIconButton With {.Logo = Logo.IconButtonOpen, .LogoScale = 1.0, .ToolTip = PageDownloadSkin.L("打开文件位置")}
            AddHandler openFile.Click, Sub() OpenExplorer(Path.Combine(HorizonIntegration.Store.GameDir, CurrentMod.File.Replace("/"c, "\"c)))
            Dim toggle As New MyIconButton With {
                .Logo = If(Enabled, Logo.IconButtonStop, Logo.IconButtonCheck), .LogoScale = 1.0,
                .ToolTip = PageDownloadSkin.L(If(Enabled, "禁用", "启用"))
            }
            AddHandler toggle.Click, Sub() SetManagedModEnabled(CurrentMod.Id, Not Enabled)
            Dim remove As New MyIconButton With {.Logo = Logo.IconButtonDelete, .LogoScale = 1.0, .ToolTip = PageDownloadSkin.L("删除")}
            AddHandler remove.Click, Sub() DeleteManagedMod(CurrentMod)
            row.Buttons = {openFile, toggle, remove}
            listBody.Children.Add(row)
        Next
        listCard.Children.Add(listBody)
        ModsPanel.Children.Add(listCard)
    End Sub

    Private Sub SetManagedModEnabled(id As String, enabled As Boolean)
        Try
            HorizonIntegration.Store.SetModEnabled(id, enabled)
            Hint(PageDownloadSkin.L(If(enabled, "已启用 Horizon Mod。", "已禁用 Horizon Mod。")), HintType.Green)
            RefreshMods()
        Catch ex As Exception
            Logger.Error(ex, "更新 Horizon Mod 启用状态失败")
            Hint(PageDownloadSkin.L("更新 Horizon Mod 状态失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DeleteManagedMod(entry As HorizonStore.InstalledMod)
        Dim Caption = PageDownloadSkin.L("确定要删除这个 Horizon Mod 吗？") & vbCrLf & entry.Name & " " & entry.Version & vbCrLf &
            PageDownloadSkin.L("Mod 文件会被移除；存档和其他 Mod 不受影响。")
        If MyMsgBox(Caption, PageDownloadSkin.L("删除 Horizon Mod"), PageDownloadSkin.L("删除"),
                    PageDownloadSkin.L("取消"), IsWarn:=True) <> 1 Then Return
        Try
            HorizonIntegration.Store.RemoveMod(entry.Id)
            Hint(PageDownloadSkin.L("Horizon Mod 已删除。"), HintType.Green)
            RefreshMods()
        Catch ex As Exception
            Logger.Error(ex, "删除 Horizon Mod 失败")
            Hint(PageDownloadSkin.L("删除 Horizon Mod 失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DeleteCurrentBuild(current As HorizonStore.InstalledBuild)
        Dim Caption = PageDownloadSkin.L("确定要删除此 Horizon 版本吗？") & vbCrLf & current.Name & vbCrLf &
            PageDownloadSkin.L("版本文件和已准备的资源会被删除，存档与 Horizon Mod 会保留。")
        If MyMsgBox(Caption, PageDownloadSkin.L("删除 Horizon 版本"), PageDownloadSkin.L("删除"),
                    PageDownloadSkin.L("取消"), IsWarn:=True) <> 1 Then Return
        Try
            HorizonIntegration.DeleteBuild(current.Tag)
            Hint(PageDownloadSkin.L("Horizon 版本已删除。"), HintType.Green)
            FrmLaunchLeft?.RefreshButtonsUI()
            FrmMain.PageChange(FormMain.PageType.Launch)
        Catch ex As Exception
            Logger.Error(ex, "删除 Horizon 版本失败")
            Hint(PageDownloadSkin.L("删除 Horizon 版本失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

End Class
