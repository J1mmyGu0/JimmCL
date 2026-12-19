''' <summary>
''' Horizon 版本设置：概览、正版登录与 Mod 管理，沿用 JimmCL 原生页面样式。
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
    Private ReadOnly ModsHost As New Grid
    Private ReadOnly ModsTab As MyListItem
    Private ModSelectBar As MyCard
    Private ReadOnly LabModSelect As New TextBlock With {.HorizontalAlignment = HorizontalAlignment.Center, .Margin = New Thickness(10, 8, 10, 0)}
    Private BtnModSelectEnable As MyIconTextButton
    Private BtnModSelectDisable As MyIconTextButton
    Private BtnModSelectDelete As MyIconTextButton
    Private BtnModSelectCancel As MyIconTextButton
    Private ReadOnly SelectedMods As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly ModRows As New Dictionary(Of String, MyListItem)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly ModEnabled As New Dictionary(Of String, Boolean)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly IconPaths As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly IconAttempted As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private _modsGameDir As String
    Private _iconFetching As Boolean
    Private _loggingIn As Boolean

    Public Shared Sub Open(build As HorizonStore.InstalledBuild)
        If build Is Nothing Then Return
        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.HorizonManage, .Additional = New PageHorizonManage(build)})
    End Sub

    Public Sub New(entry As HorizonStore.InstalledBuild)
        Build = entry
        OverviewScroll = PageDownloadLunar.Scroll(OverviewPanel)
        ModsScroll = PageDownloadLunar.Scroll(ModsPanel)
        BuildModSelectBar()
        ModsHost.Children.Add(ModsScroll)
        ModsHost.Children.Add(ModSelectBar)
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

    Private Sub BuildModSelectBar()
        ModSelectBar = New MyCard With {
            .Visibility = Visibility.Collapsed, .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Bottom, .Margin = New Thickness(25, 25, 25, 12)
        }
        Dim content As New StackPanel
        content.Children.Add(LabModSelect)
        Dim actions As New StackPanel With {.Orientation = Orientation.Horizontal, .HorizontalAlignment = HorizontalAlignment.Center, .Margin = New Thickness(8, 6, 8, 8)}
        BtnModSelectEnable = New MyIconTextButton With {.Text = PageDownloadSkin.L("启用"), .Logo = Logo.IconButtonCheck, .Margin = New Thickness(6, 0, 6, 0)}
        BtnModSelectDisable = New MyIconTextButton With {.Text = PageDownloadSkin.L("禁用"), .Logo = Logo.IconButtonStop, .Margin = New Thickness(6, 0, 6, 0)}
        BtnModSelectDelete = New MyIconTextButton With {.Text = PageDownloadSkin.L("删除"), .Logo = Logo.IconButtonDelete, .Margin = New Thickness(6, 0, 6, 0)}
        BtnModSelectCancel = New MyIconTextButton With {.Text = PageDownloadSkin.L("取消选择"), .Logo = Logo.IconButtonCross, .Margin = New Thickness(6, 0, 6, 0)}
        AddHandler BtnModSelectEnable.Click, Sub() SetSelectedModsEnabled(True)
        AddHandler BtnModSelectDisable.Click, Sub() SetSelectedModsEnabled(False)
        AddHandler BtnModSelectDelete.Click, Sub() DeleteSelectedMods()
        AddHandler BtnModSelectCancel.Click, Sub() ClearModSelection()
        actions.Children.Add(BtnModSelectEnable)
        actions.Children.Add(BtnModSelectDisable)
        actions.Children.Add(BtnModSelectDelete)
        actions.Children.Add(BtnModSelectCancel)
        content.Children.Add(actions)
        ModSelectBar.Children.Add(content)
    End Sub

    Private Sub ShowOverview()
        Child = OverviewScroll
        RefreshOverview()
    End Sub

    Private Sub ShowMods()
        Child = ModsHost
        RefreshMods()
    End Sub

    Public Sub RefreshActiveTab() Implements IRefreshable.Refresh
        If Child Is ModsHost Then
            RefreshMods()
        Else
            RefreshOverview()
        End If
    End Sub

    Private Shared Function CachedMicrosoftName() As String
        Try
            If Settings.Get(Of String)("CacheMsV2Access") <> "" AndAlso Settings.Get(Of String)("CacheMsV2Name") <> "" Then Return Settings.Get(Of String)("CacheMsV2Name")
        Catch
        End Try
        Return Nothing
    End Function

    Private Shared Function MicrosoftLoginEnabled() As Boolean
        Try
            Return Settings.Get(Of McLoginType)("LoginType") = McLoginType.Ms
        Catch
            Return False
        End Try
    End Function

    Private Shared Function CurrentOfflineName() As String
        Try
            Dim name = McLoginName()
            If Not String.IsNullOrWhiteSpace(name) Then Return name
        Catch
        End Try
        Return "Player"
    End Function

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
        details.Children.Add(New TextBlock With {.Text = "Minecraft " & Current.MinecraftVersion & " · " & If(Current.BuildTag <> Current.Tag, Current.BuildTag, "JimmCL/.horizionminecraft"), .Opacity = 0.65, .Margin = New Thickness(0, 4, 0, 0)})
        header.Children.Add(details)
        Dim summary As New StackPanel
        summary.Children.Add(header)
        summary.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("此实例的文件与已准备好的游戏资源保存在启动器旁的 .horizionminecraft 中，独立存档与 Mod 位于该实例的 game 文件夹；不通过 Java 启动。"), False))
        OverviewPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("Horizon 版本"), summary))

        ' Microsoft login card
        Dim loginPanel As New StackPanel
        Dim cachedMs = CachedMicrosoftName()
        Dim msEnabled = MicrosoftLoginEnabled()
        Dim statusText As String
        If msEnabled AndAlso cachedMs IsNot Nothing Then
            statusText = PageDownloadSkin.L("正版登录已启用：") & cachedMs & "。" & PageDownloadSkin.L("启动 Horizon 时会自动刷新 Microsoft 会话，并通过标准输入交给游戏。")
        ElseIf cachedMs IsNot Nothing Then
            statusText = PageDownloadSkin.L("当前为离线启动（") & CurrentOfflineName() & PageDownloadSkin.L("）。已保存 Microsoft 账号：") & cachedMs & "。"
        Else
            statusText = PageDownloadSkin.L("当前为离线启动（") & CurrentOfflineName() & PageDownloadSkin.L("）。尚未登录 Microsoft 账号。")
        End If
        loginPanel.Children.Add(PageDownloadLunar.Note(statusText, False))
        Dim loginActions As New WrapPanel
        If cachedMs Is Nothing Then
            Dim loginButton = PageDownloadSkin.Button(PageDownloadSkin.L(If(_loggingIn, "正在登录……", "正版登录")), 150)
            loginButton.ColorType = MyButton.ColorState.Highlight
            loginButton.IsEnabled = Not _loggingIn
            AddHandler loginButton.Click, Sub() StartMicrosoftLogin()
            loginActions.Children.Add(loginButton)
        ElseIf Not msEnabled Then
            Dim useButton = PageDownloadSkin.Button(PageDownloadSkin.L("使用正版登录"), 165)
            useButton.ColorType = MyButton.ColorState.Highlight
            AddHandler useButton.Click, Sub() UseMicrosoftLogin()
            loginActions.Children.Add(useButton)
            Dim againButton = PageDownloadSkin.Button(PageDownloadSkin.L("切换 Microsoft 账号"), 185)
            againButton.IsEnabled = Not _loggingIn
            AddHandler againButton.Click, Sub() StartMicrosoftLogin()
            loginActions.Children.Add(againButton)
        Else
            Dim againButton = PageDownloadSkin.Button(PageDownloadSkin.L(If(_loggingIn, "正在登录……", "重新登录")), 150)
            againButton.IsEnabled = Not _loggingIn
            AddHandler againButton.Click, Sub() StartMicrosoftLogin()
            loginActions.Children.Add(againButton)
            Dim offlineButton = PageDownloadSkin.Button(PageDownloadSkin.L("改用离线启动"), 150)
            AddHandler offlineButton.Click, Sub() UseOfflineLogin()
            loginActions.Children.Add(offlineButton)
        End If
        If loginActions.Children.Count > 0 Then loginPanel.Children.Add(loginActions)
        OverviewPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("正版登录"), loginPanel))

        Dim paths As New StackPanel
        paths.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("版本文件：") & Current.VersionDir, False))
        paths.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("游戏、存档与 Mod：") & Current.GameDir, False))
        OverviewPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("文件位置"), paths))

        Dim actions As New WrapPanel
        Dim renameButton = PageDownloadSkin.Button(PageDownloadSkin.L("修改版本名"), 150)
        AddHandler renameButton.Click, Sub() RenameCurrentBuild(Current)
        Dim favorite = HorizonIntegration.IsFavorite(Current.Tag)
        Dim favoriteButton = PageDownloadSkin.Button(PageDownloadSkin.L(If(favorite, "取消收藏", "收藏版本")), 140)
        AddHandler favoriteButton.Click, Sub() ToggleFavorite(Current)
        Dim createButton = PageDownloadSkin.Button(PageDownloadSkin.L("创建同版本实例"), 185)
        createButton.ColorType = MyButton.ColorState.Highlight
        AddHandler createButton.Click, Sub() CreateSameVersionInstance(Current)
        Dim openVersion = PageDownloadSkin.Button(PageDownloadSkin.L("打开版本文件夹"), 160)
        AddHandler openVersion.Click, Sub() OpenExplorer(Current.VersionDir)
        Dim openGame = PageDownloadSkin.Button(PageDownloadSkin.L("打开游戏文件夹"), 160)
        AddHandler openGame.Click, Sub()
                                       Directory.CreateDirectory(Current.GameDir)
                                       OpenExplorer(Current.GameDir)
                                   End Sub
        Dim browse = PageDownloadSkin.Button(PageDownloadSkin.L("浏览 Horizion Mod"), 175)
        AddHandler browse.Click, Sub() FrmMain.PageChange(FormMain.PageType.Download, FormMain.PageSubType.DownloadHorizonMod)
        Dim deleteButton = PageDownloadSkin.Button(PageDownloadSkin.L("删除版本"), 130)
        AddHandler deleteButton.Click, Sub() DeleteCurrentBuild(Current)
        actions.Children.Add(renameButton)
        actions.Children.Add(favoriteButton)
        actions.Children.Add(createButton)
        actions.Children.Add(openVersion)
        actions.Children.Add(openGame)
        actions.Children.Add(browse)
        actions.Children.Add(deleteButton)
        Dim actionContainer As New StackPanel
        actionContainer.Children.Add(actions)
        OverviewPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("操作"), actionContainer))
    End Sub

    Private Sub RenameCurrentBuild(current As HorizonStore.InstalledBuild)
        Try
            Dim NewName As String = MyMsgBoxInput(PageDownloadSkin.L("修改版本名"), "", current.Name,
                New ObjectModel.Collection(Of Validate), PageDownloadSkin.L("输入新的版本名"))
            If String.IsNullOrWhiteSpace(NewName) Then Return
            HorizonIntegration.Store.SetDisplayName(current.Tag, NewName.Trim)
            HorizonIntegration.Invalidate()
            FrmLaunchLeft?.RefreshButtonsUI()
            Hint(PageDownloadSkin.L("版本名已修改。"), HintType.Green)
            RefreshOverview()
        Catch ex As Exception
            Logger.Error(ex, "修改 Horizon 版本名失败")
            Hint(PageDownloadSkin.L("修改版本名失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub ToggleFavorite(current As HorizonStore.InstalledBuild)
        HorizonIntegration.SetFavorite(current.Tag, Not HorizonIntegration.IsFavorite(current.Tag))
        RefreshOverview()
    End Sub

    Private Sub CreateSameVersionInstance(current As HorizonStore.InstalledBuild)
        Try
            Dim created = HorizonIntegration.Store.CreateInstance(current)
            HorizonIntegration.SelectBuild(created.Tag)
            FrmLaunchLeft?.RefreshButtonsUI()
            Hint(PageDownloadSkin.L("已创建同版本实例：") & created.Name, HintType.Green)
            FrmMain.PageStack.Clear()
            PageHorizonManage.Open(created)
        Catch ex As Exception
            Logger.Error(ex, "创建 Horizon 同版本实例失败")
            Hint(PageDownloadSkin.L("创建同版本实例失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub UseMicrosoftLogin()
        Try
            Settings.Set("LoginType", CInt(McLoginType.Ms))
            If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshPage(False, True)
            FrmLaunchLeft?.RefreshButtonsUI()
            Hint(PageDownloadSkin.L("Horizon 将使用 Microsoft 正版账号启动。"), HintType.Green)
            RefreshOverview()
        Catch ex As Exception
            Logger.Error(ex, "切换 Horizon 正版登录失败")
            Hint(PageDownloadSkin.L("切换正版登录失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub UseOfflineLogin()
        Try
            Settings.Set("LoginType", CInt(McLoginType.Legacy))
            If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshPage(False, True)
            FrmLaunchLeft?.RefreshButtonsUI()
            Hint(PageDownloadSkin.L("Horizon 将使用离线名字启动。"), HintType.Green)
            RefreshOverview()
        Catch ex As Exception
            Logger.Error(ex, "切换 Horizon 离线登录失败")
            Hint(PageDownloadSkin.L("切换离线登录失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub StartMicrosoftLogin()
        If _loggingIn Then Return
        _loggingIn = True
        RefreshOverview()
        RunInNewThread(
        Sub()
            Try
                McLoginMsLoader.Start(New McLoginMs, IsForceRestart:=True)
                Do While McLoginMsLoader.State = LoadState.Loading
                    Thread.Sleep(50)
                Loop
                If McLoginMsLoader.State = LoadState.Canceled Then
                    RunInUi(Sub()
                                _loggingIn = False
                                Hint(PageDownloadSkin.L("已取消正版登录。"), HintType.Blue)
                                RefreshOverview()
                            End Sub)
                    Return
                End If
                If McLoginMsLoader.State <> LoadState.Finished Then
                    Dim reason = If(McLoginMsLoader.Error IsNot Nothing, McLoginMsLoader.Error.Message, PageDownloadSkin.L("未知错误"))
                    Throw New Exception(reason)
                End If
                RunInUi(Sub()
                            Settings.Set("LoginType", CInt(McLoginType.Ms))
                            If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshPage(False, True)
                            FrmLaunchLeft?.RefreshButtonsUI()
                            _loggingIn = False
                            Hint(PageDownloadSkin.L("正版登录成功。"), HintType.Green)
                            RefreshOverview()
                        End Sub)
            Catch ex As Exception
                Logger.Error(ex, "Horizon 正版登录失败")
                RunInUi(Sub()
                            _loggingIn = False
                            Hint(PageDownloadSkin.L("正版登录失败：") & ex.Message, HintType.Red)
                            RefreshOverview()
                        End Sub)
            End Try
        End Sub, "Horizon Microsoft Login")
    End Sub

    Private Sub RefreshMods()
        ModsPanel.Children.Clear()
        ModRows.Clear()
        ModEnabled.Clear()
        Dim Current = HorizonIntegration.Store.GetInstalledBuild(Build.Tag)
        If Current Is Nothing Then
            ModSelectBar.Visibility = Visibility.Collapsed
            ModsPanel.Margin = New Thickness(25)
            Dim missing As New StackPanel
            missing.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("这个 Horizon 版本已经不存在。")))
            ModsPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("Mod 管理"), missing))
            Return
        End If
        _modsGameDir = Current.GameDir
        Dim installedMods = HorizonIntegration.Store.GetInstalledMods(_modsGameDir).Values.OrderBy(Function(value) value.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
        For Each id In SelectedMods.Where(Function(value) Not installedMods.Any(Function(item) String.Equals(item.Id, value, StringComparison.OrdinalIgnoreCase))).ToList()
            SelectedMods.Remove(id)
        Next
        Dim header As New StackPanel
        header.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("在这里启用、禁用或删除已安装的 Horizon Mod。更改会写入该实例独立的游戏目录，并在下次启动 Horizon 时生效。")))
        Dim actions As New WrapPanel
        Dim browse = PageDownloadSkin.Button(PageDownloadSkin.L("浏览 Horizion Mod"), 175)
        browse.ColorType = MyButton.ColorState.Highlight
        AddHandler browse.Click, Sub() FrmMain.PageChange(FormMain.PageType.Download, FormMain.PageSubType.DownloadHorizonMod)
        Dim openFolder = PageDownloadSkin.Button(PageDownloadSkin.L("打开 Mod 文件夹"), 160)
        AddHandler openFolder.Click, Sub() OpenModsFolder()
        actions.Children.Add(browse)
        actions.Children.Add(openFolder)
        If installedMods.Count > 0 Then
            Dim selectAll = PageDownloadSkin.Button(PageDownloadSkin.L("全选"), 110)
            AddHandler selectAll.Click, Sub() SelectAllMods()
            actions.Children.Add(selectAll)
        End If
        header.Children.Add(actions)
        ModsPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("已安装 Mod") & " (" & installedMods.Count & ")", header))
        If installedMods.Count = 0 Then
            ModSelectBar.Visibility = Visibility.Collapsed
            ModsPanel.Margin = New Thickness(25)
            Dim empty As New StackPanel
            empty.Children.Add(PageDownloadLunar.Note(PageDownloadSkin.L("还没有安装 Horizon Mod。可以前往 Horizion Mod 页面浏览并安装。")))
            ModsPanel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("Mod 列表"), empty))
            Return
        End If
        Dim listCard As New MyCard With {.Title = PageDownloadSkin.L("Mod 列表"), .Margin = New Thickness(0, 0, 0, 15)}
        Dim listBody As New StackPanel With {.Margin = New Thickness(12, 38, 12, 10)}
        For Each ModEntry In installedMods
            Dim CurrentMod = ModEntry
            Dim Enabled = HorizonIntegration.Store.IsModEnabled(CurrentMod.Id, _modsGameDir)
            ModEnabled(CurrentMod.Id) = Enabled
            Dim Icon As String = Nothing
            If IconPaths.TryGetValue(CurrentMod.Id, Icon) AndAlso Not IO.File.Exists(Icon) Then Icon = Nothing
            If Icon Is Nothing Then Icon = HorizonIntegration.Store.CachedModIconPath(CurrentMod.Id)
            If Icon IsNot Nothing Then IconPaths(CurrentMod.Id) = Icon
            Dim row As New MyListItem With {
                .Title = CurrentMod.Name, .Tag = CurrentMod,
                .Logo = If(Icon, Logo.InstanceMods),
                .Info = PageDownloadSkin.L("版本 ") & CurrentMod.Version & " · " & PageDownloadSkin.L(If(Enabled, "已启用", "已禁用")),
                .Height = 46, .Type = MyListItem.CheckType.CheckBox, .MinPaddingRight = 46,
                .IsScaleAnimationEnabled = False
            }
            row.Checked = SelectedMods.Contains(CurrentMod.Id)
            ModRows(CurrentMod.Id) = row
            AddHandler row.Changed, Sub(sender, e)
                                        If row.Checked Then SelectedMods.Add(CurrentMod.Id) Else SelectedMods.Remove(CurrentMod.Id)
                                        UpdateModSelectionUi()
                                    End Sub
            Dim openFile As New MyIconButton With {.Logo = Logo.IconButtonOpen, .LogoScale = 1.0, .ToolTip = PageDownloadSkin.L("打开文件位置")}
            AddHandler openFile.Click, Sub() OpenExplorer(Path.Combine(_modsGameDir, CurrentMod.File.Replace("/"c, "\"c)))
            row.Buttons = {openFile}
            listBody.Children.Add(row)
        Next
        listCard.Children.Add(listBody)
        ModsPanel.Children.Add(listCard)
        UpdateModSelectionUi()
        StartMissingIconFetch(installedMods)
    End Sub

    Private Sub UpdateModSelectionUi()
        Dim active = SelectedMods.Where(Function(id) ModEnabled.ContainsKey(id)).ToList()
        If active.Count = 0 Then
            ModSelectBar.Visibility = Visibility.Collapsed
            ModsPanel.Margin = New Thickness(25)
            Return
        End If
        Dim anyEnabled = active.Any(Function(id) ModEnabled(id))
        Dim anyDisabled = active.Any(Function(id) Not ModEnabled(id))
        LabModSelect.Text = PageDownloadSkin.L("已选择 {0} 个 Mod").Replace("{0}", active.Count.ToString(Globalization.CultureInfo.InvariantCulture))
        BtnModSelectEnable.IsEnabled = anyDisabled
        BtnModSelectDisable.IsEnabled = anyEnabled
        BtnModSelectDelete.IsEnabled = True
        ModSelectBar.Visibility = Visibility.Visible
        ModsPanel.Margin = New Thickness(25, 25, 25, 104)
    End Sub

    Private Sub ClearModSelection()
        For Each row In ModRows.Values.ToList()
            If row.Checked Then row.Checked = False
        Next
        SelectedMods.Clear()
        UpdateModSelectionUi()
    End Sub

    Private Sub SelectAllMods()
        For Each row In ModRows.Values
            If Not row.Checked Then row.Checked = True
        Next
        UpdateModSelectionUi()
    End Sub

    Private Sub SetSelectedModsEnabled(enabled As Boolean)
        Dim ids = SelectedMods.Where(Function(id) ModEnabled.ContainsKey(id)).ToList()
        If ids.Count = 0 Then Return
        Try
            For Each id In ids
                HorizonIntegration.Store.SetModEnabled(id, enabled, _modsGameDir)
            Next
            Hint(PageDownloadSkin.L(If(enabled, "已启用选中的 Horizon Mod。", "已禁用选中的 Horizon Mod。")), HintType.Green)
            SelectedMods.Clear()
            RefreshMods()
        Catch ex As Exception
            Logger.Error(ex, "批量更新 Horizon Mod 状态失败")
            Hint(PageDownloadSkin.L("更新 Horizon Mod 状态失败：") & ex.Message, HintType.Red)
            RefreshMods()
        End Try
    End Sub

    Private Sub DeleteSelectedMods()
        Dim ids = SelectedMods.Where(Function(id) ModEnabled.ContainsKey(id)).ToList()
        If ids.Count = 0 Then Return
        Dim Caption = PageDownloadSkin.L("确定要删除选中的 {0} 个 Horizon Mod 吗？").Replace("{0}", ids.Count.ToString(Globalization.CultureInfo.InvariantCulture)) & vbCrLf &
            PageDownloadSkin.L("Mod 文件会被移除；存档和其他 Mod 不受影响。")
        If MyMsgBox(Caption, PageDownloadSkin.L("删除 Horizon Mod"), PageDownloadSkin.L("删除"),
                    PageDownloadSkin.L("取消"), IsWarn:=True) <> 1 Then Return
        Dim removed = 0
        Dim lastError As Exception = Nothing
        Try
            For Each id In ids
                Try
                    If HorizonIntegration.Store.RemoveMod(id, _modsGameDir) Then removed += 1
                Catch ex As Exception
                    lastError = ex
                    Logger.Error(ex, "删除 Horizon Mod 失败：" & id)
                End Try
            Next
            SelectedMods.Clear()
            RefreshMods()
            If removed > 0 Then Hint(PageDownloadSkin.L("Horizon Mod 已删除。"), HintType.Green)
            If lastError IsNot Nothing Then Hint(PageDownloadSkin.L("删除 Horizon Mod 失败：") & lastError.Message, HintType.Red)
        Catch ex As Exception
            Logger.Error(ex, "批量删除 Horizon Mod 失败")
            Hint(PageDownloadSkin.L("删除 Horizon Mod 失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub OpenModsFolder()
        Dim folder = Path.Combine(_modsGameDir, "horizon-mods")
        Directory.CreateDirectory(folder)
        OpenExplorer(folder)
    End Sub

    Private Async Sub StartMissingIconFetch(mods As List(Of HorizonStore.InstalledMod))
        If _iconFetching Then Return
        Dim missing = mods.Where(Function(item) Not IconPaths.ContainsKey(item.Id) AndAlso Not IconAttempted.Contains(item.Id)).ToList()
        If missing.Count = 0 Then Return
        _iconFetching = True
        For Each item In missing
            IconAttempted.Add(item.Id)
        Next
        Try
            Dim catalog As List(Of HorizonStore.ModProjectInfo) = Nothing
            Try
                catalog = Await Task.Run(Function() HorizonIntegration.Store.FetchModCatalog(False))
            Catch
            End Try
            Dim catalogIcons As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            If catalog IsNot Nothing Then
                For Each project In catalog
                    If Not String.IsNullOrWhiteSpace(project.IconUrl) Then catalogIcons(project.Id) = project.IconUrl
                Next
            End If
            For Each item In missing
                Dim url = item.IconUrl
                If String.IsNullOrWhiteSpace(url) Then catalogIcons.TryGetValue(item.Id, url)
                If String.IsNullOrWhiteSpace(url) Then Continue For
                Dim resolved = Await Task.Run(Function() HorizonIntegration.Store.FetchModIcon(item.Id, url))
                If Not String.IsNullOrWhiteSpace(resolved) Then IconPaths(item.Id) = resolved
            Next
        Finally
            _iconFetching = False
        End Try
        If Child Is ModsHost Then RefreshMods()
    End Sub

    Private Sub DeleteCurrentBuild(current As HorizonStore.InstalledBuild)
        Dim Caption = PageDownloadSkin.L("确定要删除此 Horizon 版本吗？") & vbCrLf & current.Name & vbCrLf &
            PageDownloadSkin.L("版本文件会被删除，此实例使用的存档与 Mod 仍保留在独立的 game 文件夹中。")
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
