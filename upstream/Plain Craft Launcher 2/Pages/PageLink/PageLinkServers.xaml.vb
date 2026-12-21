Imports System.Threading
Imports System.Threading.Tasks
Imports Profile = PCL.JimmServerStore.Profile

Public Class PageLinkServers
    Private ReadOnly RootFolder As String = JimmServerStore.DefaultRoot
    Private ReadOnly Store As New JimmServerStore(RootFolder)
    Private ReadOnly RefreshTimer As New Windows.Threading.DispatcherTimer With {.Interval = TimeSpan.FromSeconds(1)}
    Private ReadOnly Rows As New Dictionary(Of Profile, MyListItem)
    Private Selected As Profile
    Private BoundPage As FormMain.PageStackData
    Private FetchId As Integer
    Private Busy As Boolean
    Private LoadingForm As Boolean
    Private InitializedPage As Boolean
    Private Installing As CancellationTokenSource
    Private Starting As CancellationTokenSource
    Private StartWorker As Task
    Private ReadOnly RunningServers As New Dictionary(Of String, Profile)

    Private Shared Function L(value As String) As String
        Return LauncherPresentation.Translate(value, LauncherPresentation.CurrentLanguage())
    End Function

    Public ReadOnly Property HasWork As Boolean
        Get
            Return Busy OrElse Mappings.Count > 0 OrElse RunningServers.Values.Any(Function(item) Store.IsRunning(item))
        End Get
    End Property

    Public Async Function StopAllAsync() As Task(Of Boolean)
        CancelAccountRequest()
        Dim pending = StartWorker
        If Starting IsNot Nothing Then CancelStart()
        Await StopMappingsAsync()
        If pending IsNot Nothing AndAlso Not pending.IsCompleted Then
            If Await Task.WhenAny(pending, Task.Delay(30000)) IsNot pending Then Return False
        End If
        Return Await Task.Run(Function() Store.StopAll())
    End Function

    Public ReadOnly Property ChangingFiles As Boolean
        Get
            Return Busy AndAlso Starting Is Nothing
        End Get
    End Property

    Friend ReadOnly Property HasLinkTasks As Boolean
        Get
            Return RunningServers.Count > 0 OrElse Mappings.Count > 0
        End Get
    End Property

    Friend Sub AddServerTasks(items As List(Of PageSpeedRight.LinkActivity))
        For Each running In RunningServers.Values
            Dim item = running
            Dim open As Action = Sub() OpenRunningServer(item)
            Dim server As New PageSpeedRight.LinkActivity With {
                .Kind = PageSpeedRight.ActivityKind.Server, .Title = L("服务器") & " · " & item.Name,
                .Info = Description(item), .Open = open}
            If Store.IsReady(item) Then
                server.CopyLabel = L("复制本机地址")
                server.Copy = Sub()
                                  If Store.IsReady(item) Then ClipboardSet("127.0.0.1:" & item.Port)
                              End Sub
            End If
            items.Add(server)
            Dim mapping As Mapping = Nothing
            If Not Mappings.TryGetValue(item.Id, mapping) Then Continue For
            Dim tunnel As New PageSpeedRight.LinkActivity With {
                .Kind = PageSpeedRight.ActivityKind.Tunnel, .Title = L("Lolia 公网映射") & " · " & item.Name,
                .Open = open}
            If mapping.Cancel.IsCancellationRequested Then
                tunnel.Info = L("正在停止映射……")
            ElseIf mapping.Reconnecting Then
                tunnel.Info = L("Lolia 连接中断，正在重新连接……")
            ElseIf Not mapping.Online Then
                tunnel.Info = L("正在准备 Lolia 客户端并连接节点……")
            Else
                tunnel.Info = L("运行中")
                If mapping.Address <> "" Then
                    tunnel.Info &= "  ·  " & mapping.Address
                    tunnel.CopyLabel = L("复制公网地址")
                    tunnel.Copy = Sub()
                                      If Mappings.ContainsKey(item.Id) AndAlso Mappings(item.Id) Is mapping AndAlso
                                          mapping.Online AndAlso Not mapping.Cancel.IsCancellationRequested AndAlso
                                          mapping.Address <> "" Then ClipboardSet(mapping.Address)
                                  End Sub
                End If
            End If
            items.Add(tunnel)
        Next
    End Sub

    Private Sub OpenRunningServer(item As Profile)
        If Not RunningServers.ContainsKey(item.Id) Then Return
        Dim previous = FrmMain.PageStack.FirstOrDefault(Function(entry) entry.Page = FormMain.PageType.ServerManage)
        If previous IsNot Nothing AndAlso DirectCast(previous.Additional, Profile).Id = item.Id Then
            FrmMain.PageChange(previous)
            Return
        End If
        If Busy OrElse (previous IsNot Nothing AndAlso (Selected Is Nothing OrElse HasEdits())) Then
            Hint(L("请先完成当前服务器的设置。"), HintType.Blue)
            Return
        End If
        OpenDetail(item)
    End Sub

    ' The list and the editor share one server store. Switch cards only after the old
    ' page has exited, just before MyPageRight animates the destination cards.
    Private Sub OnEnter() Handles Me.PageEnter
        If Not InitializedPage Then
            InitializedPage = True
            AddHandler RefreshTimer.Tick, AddressOf RefreshState
            AddHandler Store.ServerEnded, AddressOf OnServerEnded
            ServerSummary.Logo = PageLinkLeft.ServerLogo
            BtnRefresh.Logo = Logo.IconButtonRefresh
            BtnLoliaRefresh.Logo = Logo.IconButtonRefresh
        End If
        Dim target = FrmMain.PageCurrent
        If target.Page <> FormMain.PageType.ServerManage Then
            BoundPage = Nothing
            ShowList()
        ElseIf BoundPage IsNot target Then
            BoundPage = target
            Dim item = DirectCast(target.Additional, Profile)
            CardList.Visibility = Visibility.Collapsed
            If String.IsNullOrEmpty(item.Id) Then
                Selected = Nothing
                PanDetail.Visibility = Visibility.Collapsed
                ShowForm(item, True)
            Else
                ShowDetail(item)
            End If
        End If
        RefreshState()
    End Sub

    Private Sub OnLeave() Handles Me.Unloaded
        RefreshTimer.Stop()
    End Sub

    Private Shared Function CoreName(core As String) As String
        Return If(core = "Vanilla", L("原版"), If(core = "Custom", L("自定义 JAR"), core))
    End Function

    Private Function StatusName(item As Profile) As String
        Dim status = If(Store.IsReady(item), "运行中", If(Store.IsStopping(item), "停止中", If(Store.IsRunning(item), "启动中", "已停止")))
        Return L(status)
    End Function

    Private Function Description(item As Profile) As String
        Return StatusName(item) & "  ·  " & CoreName(item.Core) & " " & item.Version & "  ·  127.0.0.1:" & item.Port
    End Function

    Private Sub ShowList()
        CancelAccountRequest()
        FetchId += 1
        Selected = Nothing
        SessionAvailable = SavedSession.Exists()
        RefreshLolia()
        ServerRows.Children.Clear()
        Rows.Clear()
        PanDetail.Visibility = Visibility.Collapsed
        CardForm.Visibility = Visibility.Collapsed
        CardList.Visibility = Visibility.Visible
        PanBack.ScrollToHome()
        Try
            Dim entries = Store.ListServers()
            For Each entry In entries
                Dim item = entry
                Dim row As New MyListItem With {.Type = MyListItem.CheckType.Clickable, .Logo = PageLinkLeft.ServerLogo,
                    .LogoScale = 0.76, .Height = 54, .Title = item.Name, .Info = Description(item)}
                AddHandler row.Click, Sub() OpenDetail(item)
                Rows.Add(item, row)
                ServerRows.Children.Add(row)
            Next
            If entries.Count = 0 Then
                ServerRows.Children.Add(New TextBlock With {.Text = L("还没有服务器"), .Margin = New Thickness(5, 0, 0, 4)})
            End If
        Catch ex As Exception
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub NewServer() Handles BtnNew.Click
        If Busy Then Return
        Try
            Dim item As New Profile With {.Name = L("我的服务器"), .Port = Store.FindAvailablePort()}
            If Rows.Count > 0 Then item.Name &= " " & (Rows.Count + 1)
            OpenDetail(item)
        Catch ex As Exception
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub OpenDetail(item As Profile)
        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.ServerManage, .Additional = item})
    End Sub

    Private Sub ShowDetail(item As Profile)
        Selected = item
        PanDetail.Visibility = Visibility.Visible
        ServerSummary.Title = CoreName(item.Core) & " " & item.Version
        CommandText.Clear()
        ServerLog.Clear()
        Dim canManage = Store.SupportsPlugins(item)
        BtnPlugins.Visibility = If(canManage, Visibility.Visible, Visibility.Collapsed)
        BtnMods.Visibility = If(canManage OrElse {"Fabric", "Forge", "NeoForge"}.Contains(item.Core), Visibility.Visible, Visibility.Collapsed)
        BtnMods.Text = If(canManage, "插件文件夹", "Mod 文件夹")
        ShowForm(item, False)
        OpenSharing(item)
        RefreshState()
    End Sub

    Private Sub ShowForm(item As Profile, creating As Boolean)
        LoadingForm = True
        FetchId += 1
        CardForm.Visibility = Visibility.Visible
        CardForm.Title = L("服务器设置")
        CreateFields.Visibility = If(creating, Visibility.Visible, Visibility.Collapsed)
        EditFields.Visibility = If(creating, Visibility.Collapsed, Visibility.Visible)
        Terms.Visibility = CreateFields.Visibility
        BtnSave.Text = If(creating, "创建并启动", "保存设置")
        AcceptEula.Checked = False
        NameBox.Text = item.Name
        PortBox.Text = item.Port.ToString()
        MemoryBox.Text = item.MemoryMb.ToString()
        PlayersBox.Text = item.MaxPlayers.ToString()
        MotdBox.Text = item.Motd
        JarPath.Clear()
        PvpBox.Checked = item.Pvp
        WhitelistBox.Checked = item.Whitelist
        SelectTag(ModeBox, item.GameMode)
        SelectTag(DifficultyBox, item.Difficulty)
        SelectTag(CoreBox, item.Core)
        SelectTag(ShareMethod, If(item.UseLolia, "lolia", "terracotta"))
        LoadingForm = False
        UpdateCreateHelp()
        SetStatus("")
        PanBack.ScrollToHome()
        If creating Then LoadVersions()
    End Sub

    Private Shared Sub SelectTag(box As MyComboBox, value As String)
        box.SelectedItem = box.Items.OfType(Of MyComboBoxItem)().FirstOrDefault(Function(entry) CStr(entry.Tag) = value)
    End Sub

    Private Shared Function SelectedTag(box As MyComboBox) As String
        Return CStr(DirectCast(box.SelectedItem, MyComboBoxItem)?.Tag)
    End Function

    Private Sub SetStatus(value As String)
        FormStatus.Text = L(value)
        FormStatus.Visibility = If(value = "", Visibility.Collapsed, Visibility.Visible)
    End Sub

    Private Async Sub LoadVersions() Handles CoreBox.SelectionChanged, BtnRefresh.Click
        If LoadingForm OrElse Busy OrElse Selected IsNot Nothing OrElse CoreBox.SelectedIndex < 0 Then Return
        FetchId += 1
        Dim request = FetchId
        Dim core = SelectedTag(CoreBox)
        Dim previous = TryCast(VersionBox.SelectedItem, MyComboBoxItem)?.Content
        JarRow.Visibility = If(core = "Custom", Visibility.Visible, Visibility.Collapsed)
        VersionBox.Items.Clear()
        SetStatus("正在获取可用版本……")
        RefreshState()
        Try
            Dim versions = Await Task.Run(Function() Store.Versions(core))
            If request <> FetchId Then Return
            If versions.Count = 0 Then Throw New InvalidOperationException(L("暂无可用版本，请刷新或切换核心。"))
            For Each version In versions
                VersionBox.Items.Add(New MyComboBoxItem With {.Content = version})
            Next
            VersionBox.SelectedIndex = Math.Max(0, versions.IndexOf(TryCast(previous, String)))
            SetStatus("")
        Catch ex As Exception
            If request = FetchId Then SetStatus(ex.GetBaseException().Message)
        Finally
            If request = FetchId Then RefreshState()
        End Try
    End Sub

    Private Sub ChooseJar() Handles BtnJar.Click
        Dim dialog As New Microsoft.Win32.OpenFileDialog With {.Filter = "Java Archive (*.jar)|*.jar", .CheckFileExists = True}
        If dialog.ShowDialog() = True Then JarPath.Text = dialog.FileName
    End Sub

    Private Function ReadForm() As Profile
        Dim item As New Profile With {.Name = NameBox.Text.Trim(), .Motd = MotdBox.Text,
            .UseLolia = SelectedTag(ShareMethod) = "lolia",
            .Pvp = PvpBox.Checked, .Whitelist = WhitelistBox.Checked, .GameMode = SelectedTag(ModeBox),
            .Difficulty = SelectedTag(DifficultyBox), .Core = SelectedTag(CoreBox)}
        If Not Integer.TryParse(PortBox.Text, item.Port) OrElse Not Integer.TryParse(MemoryBox.Text, item.MemoryMb) OrElse
           Not Integer.TryParse(PlayersBox.Text, item.MaxPlayers) Then Throw New ArgumentException(L("端口、内存和玩家上限必须是整数。"))
        If Selected Is Nothing Then
            item.Version = CStr(DirectCast(VersionBox.SelectedItem, MyComboBoxItem).Content)
            If item.Core = "Custom" Then item.CustomJar = JarPath.Text
        Else
            item.Id = Selected.Id
            item.Core = Selected.Core
            item.Version = Selected.Version
        End If
        Return item
    End Function

    Private Async Sub SaveServer() Handles BtnSave.Click
        If Busy Then Return
        Dim creating = Selected Is Nothing
        If creating AndAlso Not AcceptEula.Checked Then
            SetStatus("请先阅读并同意 Minecraft 最终用户许可协议。")
            Return
        End If
        If creating AndAlso SelectedTag(CoreBox) = "Custom" AndAlso
            MyMsgBox("启动时将运行所选 JAR 文件，请确认你信任它的来源。", "自定义服务端", "继续", "取消", IsWarn:=True) <> 1 Then Return
        Dim created As Profile = Nothing
        Try
            Dim item = ReadForm()
            Busy = True
            If creating Then Installing = New CancellationTokenSource()
            RefreshState()
            If creating Then
                Dim cancel = Installing.Token
                Dim accepted = AcceptEula.Checked
                Dim report As IProgress(Of String) = New Progress(Of String)(
                    Sub(text)
                        If Not cancel.IsCancellationRequested AndAlso Installing IsNot Nothing Then SetStatus(text)
                    End Sub)
                created = Await Task.Run(Function() Store.Create(item, accepted, AddressOf report.Report, cancel))
            Else
                Await Task.Run(Sub() Store.Save(item))
                BoundPage.Additional = item
                Selected = item
                NameBox.Text = item.Name
                PortBox.Text = item.Port.ToString()
                MemoryBox.Text = item.MemoryMb.ToString()
                PlayersBox.Text = item.MaxPlayers.ToString()
                SetStatus("")
                OpenSharing(item)
                If FrmMain.PageCurrent Is BoundPage Then FrmMain.PageNameRefresh()
                Hint(L("服务器设置已保存"), HintType.Green)
            End If
        Catch ex As OperationCanceledException
            SetStatus("已取消创建")
        Catch ex As Exception
            SetStatus(ex.GetBaseException().Message)
        Finally
            Busy = False
            Installing?.Dispose()
            Installing = Nothing
            RefreshState()
        End Try
        If created IsNot Nothing Then
            ' Replace the creation form in place. Back must go to the list, never to the submitted form.
            BoundPage.Additional = created
            Selected = created
            If FrmMain.PageCurrent Is BoundPage AndAlso
                (PageState = PageStates.ContentEnter OrElse PageState = PageStates.ContentStay) Then
                FrmMain.PageNameRefresh()
                BoundPage = Nothing
                PageOnContentExit()
            Else
                ShowDetail(created)
            End If
            ' Opening task management during the transition must not interrupt automatic startup.
            StartServer(created)
        End If
    End Sub

    Private Function HasEdits() As Boolean
        If Selected Is Nothing Then Return False
        Return NameBox.Text <> Selected.Name OrElse MotdBox.Text <> Selected.Motd OrElse
            PortBox.Text <> Selected.Port.ToString() OrElse MemoryBox.Text <> Selected.MemoryMb.ToString() OrElse
            PlayersBox.Text <> Selected.MaxPlayers.ToString() OrElse PvpBox.Checked <> Selected.Pvp OrElse
            WhitelistBox.Checked <> Selected.Whitelist OrElse SelectedTag(ModeBox) <> Selected.GameMode OrElse
            SelectedTag(DifficultyBox) <> Selected.Difficulty OrElse (SelectedTag(ShareMethod) = "lolia") <> Selected.UseLolia
    End Function

    Friend Function CanLeaveServer() As Boolean
        If Busy Then
            Hint(L("请等待当前操作完成或取消后再返回。"), HintType.Blue)
            Return False
        End If
        If HasEdits() AndAlso MyMsgBox("放弃未保存的服务器设置？", "返回列表", "确定", "取消") <> 1 Then Return False
        CancelAccountRequest()
        FetchId += 1
        BoundPage = Nothing
        Return True
    End Function

    Private Sub CancelCreation() Handles BtnCancel.Click
        If Installing Is Nothing Then Return
        Installing.Cancel()
        SetStatus("正在取消……")
        BtnCancel.IsEnabled = False
    End Sub

    Private Sub CancelStart()
        If Starting Is Nothing OrElse Starting.IsCancellationRequested Then Return
        Starting.Cancel()
        ' The process may already be running while the UI continuation is queued.
        Store.StopServer(Selected)
        RefreshState()
    End Sub

    Private Sub ToggleServer() Handles BtnStart.Click
        Dim item = Selected
        If Starting IsNot Nothing Then
            CancelStart()
            Return
        End If
        If Busy OrElse item Is Nothing Then Return
        If Store.IsRunning(item) Then
            CancelMapping(item.Id)
            FrmLinkMain?.ServerStopped(item.Port)
            Store.StopServer(item)
            RefreshState()
            Return
        End If
        If HasEdits() Then
            Hint(L("请先保存设置，再启动服务器"), HintType.Red)
            Return
        End If
        StartServer(item)
    End Sub

    Private Async Sub StartServer(item As Profile)
        Dim pending As New CancellationTokenSource()
        Starting = pending
        Busy = True
        ServerSummary.Info = L("正在启动服务器……")
        SetStatus("")
        RefreshState()
        Try
            Dim report As IProgress(Of String) = New Progress(Of String)(
                Sub(text)
                    If Starting Is pending AndAlso Not pending.IsCancellationRequested AndAlso Selected Is item Then ServerSummary.Info = text
                End Sub)
            StartWorker = Task.Run(Sub() Store.Start(item, AddressOf report.Report, pending.Token))
            Await StartWorker
            RunningServers(item.Id) = item
            PageSpeedRight.RefreshLinkButton()
        Catch ex As OperationCanceledException When pending.IsCancellationRequested
            ' RefreshState restores the server status after cancellation.
        Catch ex As Exception
            Hint(ex.GetBaseException().Message, HintType.Red)
        Finally
            Starting = Nothing
            StartWorker = Nothing
            pending.Dispose()
            Busy = False
            RefreshState()
        End Try
    End Sub

    Private Sub RefreshState()
        If Not InitializedPage Then Return
        For Each item In RunningServers.Values.ToList()
            If Not Store.IsRunning(item) Then
                CancelMapping(item.Id)
                RunningServers.Remove(item.Id)
                PageSpeedRight.RefreshLinkButton()
                FrmLinkMain?.ServerStopped(item.Port)
            End If
        Next
        RefreshTimer.IsEnabled = IsLoaded AndAlso RunningServers.Count > 0
        If CardList.Visibility = Visibility.Visible Then
            For Each pair In Rows
                Dim summary = Description(pair.Key)
                If pair.Value.Info <> summary Then pair.Value.Info = summary
            Next
            Return
        End If
        Dim running = Selected IsNot Nothing AndAlso Store.IsRunning(Selected)
        BtnPlugins.IsEnabled = Not Busy
        Fields.IsEnabled = Not Busy AndAlso Not running
        BtnSave.IsEnabled = Fields.IsEnabled AndAlso (Selected IsNot Nothing OrElse VersionBox.SelectedItem IsNot Nothing)
        BtnCancel.Visibility = If(Installing Is Nothing, Visibility.Collapsed, Visibility.Visible)
        BtnCancel.IsEnabled = Installing IsNot Nothing AndAlso Not Installing.IsCancellationRequested
        If Selected Is Nothing Then Return
        Dim ready = Store.IsReady(Selected)
        Dim preparing = Starting IsNot Nothing
        Dim stopping = Store.IsStopping(Selected) OrElse (preparing AndAlso Starting.IsCancellationRequested)
        BtnStart.IsEnabled = (Not Busy OrElse preparing) AndAlso Not stopping
        Dim label = If(stopping, "停止中", If(preparing, "取消启动", If(running, "停止服务器", "启动服务器")))
        If BtnStart.Text <> L(label) Then BtnStart.Text = label
        Dim color = If(running OrElse preparing, MyButton.ColorState.Red, MyButton.ColorState.Highlight)
        If BtnStart.ColorType <> color Then BtnStart.ColorType = color
        If running Then
            SetStatus("停服后可修改设置")
        ElseIf FormStatus.Text = L("停服后可修改设置") Then
            SetStatus("")
        End If
        BtnArchive.IsEnabled = Not running AndAlso Not Busy
        BtnShare.IsEnabled = ready AndAlso Not Selected.UseLolia
        If Selected.UseLolia Then RefreshLolia()
        BtnSend.IsEnabled = ready
        CommandText.IsEnabled = ready
        If Not Busy Then ServerSummary.Info = StatusName(Selected) & "  ·  127.0.0.1:" & Selected.Port
        If preparing AndAlso stopping Then ServerSummary.Info = L("正在停止服务器……")
        Dim output = Store.LogText(Selected)
        If output.Length = 0 Then output = L("启动服务器后，这里将显示运行日志。")
        If ServerLog.Text <> output Then
            Dim follow = ServerLog.VerticalOffset + ServerLog.ViewportHeight >= ServerLog.ExtentHeight - 2
            ServerLog.Text = output
            If follow Then ServerLog.ScrollToEnd()
        End If
    End Sub

    Private Sub Share() Handles BtnShare.Click
        If Selected Is Nothing OrElse Selected.UseLolia OrElse Not Store.IsReady(Selected) Then Return
        If FrmLinkMain IsNot Nothing AndAlso FrmLinkMain.Active Then
            Hint(L("请先退出当前房间"), HintType.Red)
            Return
        End If
        Dim port = Selected.Port
        FrmMain.PageChange(FormMain.PageType.Link, FormMain.PageSubType.LinkMain)
        If FrmMain.PageCurrent.Page = FormMain.PageType.Link Then FrmLinkMain.Share(port)
    End Sub

    Private Sub CopyAddress() Handles BtnCopy.Click
        ClipboardSet("127.0.0.1:" & Selected.Port)
    End Sub

    Private Sub CommandKey(sender As Object, e As KeyEventArgs) Handles CommandText.KeyDown
        If e.Key = Key.Enter Then
            e.Handled = True
            SendCommand()
        End If
    End Sub

    Private Async Sub SendCommand() Handles BtnSend.Click
        Dim item = Selected
        Dim command = CommandText.Text.Trim()
        If command = "" OrElse item Is Nothing Then Return
        CommandText.Clear()
        Try
            Await Task.Run(Sub() Store.SendCommand(item, command))
        Catch ex As Exception
            If Selected Is item AndAlso CommandText.Text = "" Then CommandText.Text = command
            Hint(ex.GetBaseException().Message, HintType.Red)
        End Try
    End Sub

    Private Sub Browse(sender As Object, e As EventArgs) Handles BtnBrowse.Click, BtnFolder.Click, BtnWorld.Click, BtnMods.Click
        Try
            Dim folder = If(sender Is BtnBrowse, RootFolder, Store.Folder(Selected))
            If sender Is BtnWorld Then folder = IO.Path.Combine(folder, "world")
            If sender Is BtnMods Then folder = If(Selected.Core = "Paper" OrElse Selected.Core = "Custom", Store.PluginFolder(Selected), IO.Path.Combine(folder, "mods"))
            If sender Is BtnWorld AndAlso Not IO.Directory.Exists(folder) Then
                Hint(L("请等待服务器生成世界"), HintType.Red)
                Return
            End If
            IO.Directory.CreateDirectory(folder)
            OpenExplorer(folder)
        Catch ex As Exception
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Async Sub ArchiveServer() Handles BtnArchive.Click
        If Busy OrElse Selected Is Nothing OrElse Store.IsRunning(Selected) Then Return
        Dim item = Selected
        If MyMsgBox(item.Name & vbCrLf & L("服务器与存档将一起移入 Servers 下的 Archive 文件夹。"), "移至回收目录", "移动", "取消", IsWarn:=True) <> 1 Then Return
        Busy = True
        RefreshState()
        Try
            Await Task.Run(Function() Store.Archive(item))
            Busy = False
            Selected = Nothing
            FrmMain.PageChange(FormMain.PageType.Link, FormMain.PageSubType.LinkServers)
        Catch ex As Exception
            Hint(ex.Message, HintType.Red)
        Finally
            Busy = False
            RefreshState()
        End Try
    End Sub
End Class
