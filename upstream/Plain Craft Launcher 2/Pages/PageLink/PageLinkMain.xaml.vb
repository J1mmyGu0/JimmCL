Imports System.Threading
Imports System.Threading.Tasks

Public Class PageLinkMain
    Private Current As CancellationTokenSource
    Private ClosingApp As Boolean
    Private HostedPort As Integer
    Private LastError As String

    Public ReadOnly Property Active As Boolean
        Get
            Return Current IsNot Nothing
        End Get
    End Property

    Friend Sub AddRoomTask(items As List(Of PageSpeedRight.LinkActivity))
        If Not Active Then Return
        Dim operation = Current
        Dim activity As New PageSpeedRight.LinkActivity With {
            .Kind = PageSpeedRight.ActivityKind.Room, .Title = L("陶瓦房间"), .Info = LabStatus.Text,
            .Open = Sub() FrmMain.PageChange(FormMain.PageType.Link, FormMain.PageSubType.LinkMain)}
        If Not operation.IsCancellationRequested AndAlso PanResult.Visibility = Visibility.Visible AndAlso TextResult.Text <> "" Then
            activity.CopyLabel = BtnCopy.Text
            activity.Copy = Sub()
                                If Current Is operation AndAlso Not operation.IsCancellationRequested AndAlso
                                    PanResult.Visibility = Visibility.Visible Then CopyResult()
                            End Sub
        End If
        items.Add(activity)
    End Sub

    Private Shared Function L(value As String) As String
        Return LauncherPresentation.Translate(value, LauncherPresentation.CurrentLanguage())
    End Function

    Private Sub LoadRoom() Handles Me.Loaded
        If Not Active Then TextPlayer.Text = Settings.Get(Of String)("LinkPlayerName")
        PanBack.ScrollToHome()
    End Sub

    Private Sub ShowRoomPanels() Handles Me.PageEnter
        ' 在退出动画结束后根据最新状态选卡片，避免快速取消时短暂显示已结束的房间。
        PanIdle.Visibility = If(Active, Visibility.Collapsed, Visibility.Visible)
        CardSession.Visibility = If(Active, Visibility.Visible, Visibility.Collapsed)
    End Sub

    Private Sub SwitchRoomPanels()
        ' 从服务器页发起联机或在后台断开时，由下次 PageEnter 直接展示对应状态。
        If PageState = PageStates.ContentEnter OrElse PageState = PageStates.ContentStay Then PageOnContentExit()
    End Sub

    Private Sub JoinRoom() Handles BtnJoin.Click
        Dim code = TerracottaIntegration.NormalizeCode(TextInvite.Text)
        If code Is Nothing Then
            Hint(L("房间码无效，请重新复制好友的邀请消息"), HintType.Red)
            Return
        End If
        TextInvite.Text = code
        BeginConnect(code, 0)
    End Sub

    Private Sub InviteKey(sender As Object, e As KeyEventArgs) Handles TextInvite.KeyDown
        If e.Key = Key.Enter Then
            e.Handled = True
            JoinRoom()
        End If
    End Sub

    Private Sub PasteCode() Handles BtnPaste.Click
        Try
            TextInvite.Text = Clipboard.GetText().Trim()
        Catch ex As Exception
            Hint(L("无法读取剪贴板，请手动输入邀请码"), HintType.Red)
        End Try
    End Sub

    Private Sub OpenServers() Handles BtnServers.Click
        FrmLinkLeft.Navigate(FormMain.PageSubType.LinkServers)
    End Sub

    Private Sub CreateRoom() Handles BtnCreate.Click
        BeginConnect(Nothing, 0)
    End Sub

    Public Sub Share(port As Integer)
        If Active Then
            Hint(L("请先退出当前房间"), HintType.Red)
            Return
        End If
        TextPlayer.Text = Settings.Get(Of String)("LinkPlayerName")
        BeginConnect(Nothing, port)
    End Sub

    Public Sub ServerStopped(port As Integer)
        If port > 0 AndAlso HostedPort = port Then StopRoom()
    End Sub

    Private Async Sub BeginConnect(code As String, port As Integer)
        If Active OrElse ClosingApp Then Return
        Dim player = TextPlayer.Text.Trim()
        Settings.Set("LinkPlayerName", player)
        Dim operation As New CancellationTokenSource
        Current = operation
        HostedPort = port
        LastError = Nothing
        PanResult.Visibility = Visibility.Collapsed
        LabPlayers.Visibility = Visibility.Collapsed
        TextPlayer.IsEnabled = False
        BtnStop.IsEnabled = True
        BtnStop.Text = "取消"
        LabStatus.Text = L("正在准备陶瓦联机……")
        SwitchRoomPanels()
        PageSpeedRight.RefreshLinkButton()
        Dim report As IProgress(Of String) = New Progress(Of String)(
            Sub(message)
                If Current Is operation AndAlso Not operation.IsCancellationRequested Then LabStatus.Text = L(message)
            End Sub)
        Try
            Dim status As TerracottaIntegration.RoomState
            If code Is Nothing Then
                status = Await TerracottaIntegration.HostAsync(player, report, operation.Token, port)
            Else
                status = Await TerracottaIntegration.JoinAsync(code, player, report, operation.Token)
            End If
            Do
                operation.Token.ThrowIfCancellationRequested()
                ShowRoom(status)
                Await Task.Delay(1000, operation.Token)
                status = Await TerracottaIntegration.PollAsync()
            Loop
        Catch ex As OperationCanceledException When operation.IsCancellationRequested
        Catch ex As Exception
            If Not operation.IsCancellationRequested Then LastError = ex.GetBaseException().Message
        End Try
        Try
            If Not ClosingApp Then Await TerracottaIntegration.LeaveAsync()
        Catch ex As Exception
            If Not ClosingApp AndAlso LastError Is Nothing Then LastError = ex.Message
        Finally
            Current = Nothing
            PageSpeedRight.RefreshLinkButton()
            operation.Dispose()
            HostedPort = 0
            SwitchRoomPanels()
            TextPlayer.IsEnabled = True
            TextResult.Clear()
            LabPlayers.Text = ""
            LabTip.Text = L(If(LastError, "首次连接会自动下载并校验陶瓦联机。联机期间请保持启动器运行。"))
            If LastError IsNot Nothing Then Hint(L(LastError), HintType.Red)
        End Try
    End Sub

    Private Sub ShowRoom(status As TerracottaIntegration.RoomState)
        Dim message As String
        Select Case status.State
            Case "host-scanning"
                message = If(HostedPort = 0, "正在寻找局域网世界，请在游戏中选择「对局域网开放」。", "正在连接本机服务器……")
            Case "host-starting"
                message = "已找到世界，正在创建房间……"
            Case "guest-connecting", "guest-starting"
                message = "正在连接房主……"
            Case "host-ok", "guest-ok"
                Dim hosting = status.State = "host-ok"
                message = If(hosting, "房间已创建，将房间码发给好友即可加入。", "已加入房间，在游戏的「多人游戏」中选择局域网世界，或使用下方地址直接连接。")
                Dim result = If(hosting, status.Room, status.Address)
                If TextResult.Text <> result Then TextResult.Text = result
                PanResult.Visibility = If(String.IsNullOrEmpty(result), Visibility.Collapsed, Visibility.Visible)
                BtnCopy.Text = If(hosting, "复制房间码", "复制地址")
                BtnStop.Text = If(hosting, "关闭房间", "退出房间")
                Dim names = If(status.Players, Array.Empty(Of String)())
                LabPlayers.Visibility = If(names.Length > 0, Visibility.Visible, Visibility.Collapsed)
                Dim members = L("房间成员") & "  ·  " & String.Join("  /  ", names)
                If LabPlayers.Text <> members Then LabPlayers.Text = members
            Case Else
                Throw New InvalidOperationException(If(String.IsNullOrWhiteSpace(status.ErrorMessage), "房间已断开，请重新连接。", status.ErrorMessage))
        End Select
        If Not status.State.EndsWith("-ok") Then
            PanResult.Visibility = Visibility.Collapsed
            LabPlayers.Visibility = Visibility.Collapsed
        End If
        LabStatus.Text = L(message)
    End Sub

    Private Sub CopyResult() Handles BtnCopy.Click
        If TextResult.Text <> "" Then ClipboardSet(TextResult.Text)
    End Sub

    Private Sub StopRoom() Handles BtnStop.Click
        BtnStop.IsEnabled = False
        LabStatus.Text = L("正在断开连接……")
        Current?.Cancel()
    End Sub

    Public Function ShutdownAsync() As Task
        ClosingApp = True
        Current?.Cancel()
        Return Task.Run(AddressOf TerracottaIntegration.Shutdown)
    End Function
End Class
