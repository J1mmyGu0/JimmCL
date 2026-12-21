Imports System.Threading
Imports System.Threading.Tasks
Imports Profile = PCL.JimmServerStore.Profile

Partial Public Class PageLinkServers
    Private Const VerificationPage As String = "https://dash.lolia.link/oauth/device"
    Private Const Dashboard As String = "https://dash.lolia.link/dash/tunnel"
    Private Account As LoliaAccount
    Private ReadOnly SavedSession As New LoliaAccount.LocalSession()
    Private SessionAvailable As Boolean
    Private SigningOut As Boolean
    Private AccountRequest As CancellationTokenSource
    Private AccountNotice As String = ""
    Private ReadOnly Mappings As New Dictionary(Of String, Mapping)()

    Private NotInheritable Class Mapping
        Public ReadOnly Cancel As New CancellationTokenSource()
        Public Property Running As Task
        Public Property Address As String = ""
        Public Property Online As Boolean
        Public Property Reconnecting As Boolean
        Public Property Tunnel As LoliaAccount.Tunnel
    End Class

    Private Sub UpdateCreateHelp() Handles ShareMethod.SelectionChanged
        If LoadingForm OrElse CreateHelp Is Nothing Then Return
        CreateHelp.Text = L(If(SelectedTag(ShareMethod) = "lolia",
            "自动准备服务端和 Java。开服后登录自己的 Lolia 账号，选择隧道并启动映射。默认开启正版验证。",
            "自动准备服务端和 Java。默认开启正版验证，好友可以通过陶瓦房间加入。"))
    End Sub

    Private Sub OpenSharing(item As Profile)
        CancelAccountRequest()
        BtnShare.Visibility = If(item.UseLolia, Visibility.Collapsed, Visibility.Visible)
        CardLolia.Visibility = If(item.UseLolia, Visibility.Visible, Visibility.Collapsed)
        LoliaTunnels.Items.Clear()
        AccountNotice = ""
        If Not item.UseLolia Then Return
        SessionAvailable = SavedSession.Exists()
        Dim current As Mapping = Nothing
        If Mappings.TryGetValue(item.Id, current) Then
            AddTunnel(current.Tunnel)
            LoliaTunnels.SelectedIndex = 0
        ElseIf Account IsNot Nothing OrElse SessionAvailable Then
            FetchTunnels()
        End If
        RefreshLolia()
    End Sub

    Private Sub AddTunnel(tunnel As LoliaAccount.Tunnel)
        LoliaTunnels.Items.Add(New MyComboBoxItem With {.Content = tunnel.Label, .Tag = tunnel})
    End Sub

    Private Sub CancelAccountRequest()
        Dim pending = AccountRequest
        AccountRequest = Nothing
        LoliaCode.Clear()
        pending?.Cancel()
    End Sub

    Private Sub ManageTunnels() Handles BtnLoliaDashboard.Click
        OpenWebsite(Dashboard)
    End Sub

    Private Sub OpenVerification() Handles BtnLoliaVerify.Click
        If AccountRequest IsNot Nothing AndAlso LoliaCode.Text <> "" Then OpenWebsite(VerificationPage)
    End Sub

    ' Do not copy the device_code used for polling or any access token.
    Private Shared Function DeviceCodeData(code As String) As System.Windows.DataObject
        Dim data As New System.Windows.DataObject()
        data.SetText(code, TextDataFormat.UnicodeText)
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", New IO.MemoryStream(New Byte() {1}))
        Return data
    End Function

    Private Sub CopyDeviceCode() Handles BtnLoliaCodeCopy.Click
        If AccountRequest Is Nothing OrElse LoliaCode.Text = "" OrElse Account IsNot Nothing Then Return
        Try
            System.Windows.Clipboard.SetDataObject(DeviceCodeData(LoliaCode.Text), True)
            AccountNotice = L("设备码已复制。请在 Lolia 官网粘贴并核对，请勿发给他人。")
        Catch
            AccountNotice = L("自动复制失败，请手动复制设备码并在 Lolia 官网核对。")
        End Try
        RefreshLolia()
    End Sub

    Private Sub ChangeAccount() Handles BtnLoliaAccount.Click
        If SigningOut OrElse Account IsNot Nothing Then Return
        If AccountRequest IsNot Nothing Then
            CancelAccountRequest()
            AccountNotice = ""
            RefreshLolia()
        Else
            FetchTunnels(Not SessionAvailable)
        End If
    End Sub

    Private Async Sub LogoutLolia() Handles BtnLoliaLogout.Click, BtnLoliaListLogout.Click
        If SigningOut Then Return
        If Mappings.Count > 0 AndAlso MyMsgBox("退出账号会停止当前账号的所有 Lolia 映射，游戏服务器将继续运行。", "退出 Lolia", "退出登录", "取消") <> 1 Then Return
        SigningOut = True
        Try
            ClearAccount("")
            Await StopMappingsAsync()
        Finally
            SigningOut = False
            RefreshLolia()
        End Try
    End Sub

    Private Async Sub FetchTunnels(Optional login As Boolean = False)
        Dim item = Selected
        If SigningOut OrElse item Is Nothing OrElse Not item.UseLolia OrElse AccountRequest IsNot Nothing OrElse Mappings.ContainsKey(item.Id) Then Return
        If Not login AndAlso Account Is Nothing AndAlso Not SessionAvailable Then Return
        Dim req As New CancellationTokenSource()
        AccountRequest = req
        Dim previous = TryCast(TryCast(LoliaTunnels.SelectedItem, MyComboBoxItem)?.Tag, LoliaAccount.Tunnel)
        LoliaTunnels.Items.Clear()
        AccountNotice = L(If(login, "正在请求设备码……", If(Account Is Nothing, "正在恢复 Lolia 登录……", "正在获取可用隧道……")))
        RefreshLolia()
        Try
            If login Then
                Dim progress As New Progress(Of String)(
                    Sub(code)
                        If AccountRequest IsNot req OrElse Selected IsNot item OrElse Account IsNot Nothing Then Return
                        LoliaCode.Text = code
                        CopyDeviceCode()
                        OpenVerification()
                    End Sub)
                Dim authorized = Await LoliaAccount.LoginAsync(progress, req.Token)
                If AccountRequest IsNot req OrElse Selected IsNot item Then Return
                Account = authorized
                SessionAvailable = SavedSession.TrySave(authorized)
                If Not SessionAvailable Then Hint(L("无法在本机保存 Lolia 登录信息，本次仍可使用。"), HintType.Red)
            ElseIf Account Is Nothing Then
                Dim restored = Await SavedSession.RestoreAsync(req.Token)
                If AccountRequest IsNot req OrElse Selected IsNot item Then Return
                Account = restored
                If restored Is Nothing Then
                    SessionAvailable = False
                    AccountNotice = ""
                    Return
                End If
            End If
            LoliaCode.Clear()
            AccountNotice = L("正在获取可用隧道……")
            RefreshLolia()
            Dim tunnels = Await Account.ListAsync(item.Port, req.Token)
            If AccountRequest IsNot req OrElse Selected IsNot item Then Return
            For Each entry In tunnels
                AddTunnel(entry)
                If entry.Name = previous?.Name Then LoliaTunnels.SelectedIndex = LoliaTunnels.Items.Count - 1
            Next
            If tunnels.Count = 1 Then LoliaTunnels.SelectedIndex = 0
            AccountNotice = ""
        Catch ex As OperationCanceledException When req.IsCancellationRequested
        Catch ex As UnauthorizedAccessException
            If AccountRequest Is req Then ExpireAccount()
        Catch ex As Exception
            If AccountRequest Is req Then AccountNotice = L(ex.Message)
        Finally
            If AccountRequest Is req Then
                AccountRequest = Nothing
                LoliaCode.Clear()
                RefreshLolia()
            End If
            req.Dispose()
        End Try
    End Sub

    Private Sub RefreshTunnelList() Handles BtnLoliaRefresh.Click
        FetchTunnels()
    End Sub

    Private Sub ExpireAccount()
        ClearAccount(L("Lolia 授权已失效，请重新登录。"))
    End Sub

    Private Sub ClearAccount(notice As String)
        CancelAccountRequest()
        Account = Nothing
        SessionAvailable = Not SavedSession.Forget()
        AccountNotice = notice
        If SessionAvailable Then
            AccountNotice = L("无法删除本机的 Lolia 登录信息，请再次点击退出登录。")
            Hint(AccountNotice, HintType.Red)
        End If
        For Each current In Mappings.Values.ToArray()
            current.Cancel.Cancel()
        Next
        LoliaTunnels.Items.Clear()
        LoliaAddress.Clear()
        RefreshLolia()
    End Sub

    Private Sub RefreshLolia() Handles LoliaTunnels.SelectionChanged
        Dim logged = Account IsNot Nothing
        Dim showLogout = If(logged OrElse SessionAvailable, Visibility.Visible, Visibility.Collapsed)
        BtnLoliaListLogout.Visibility = showLogout
        BtnLoliaListLogout.IsEnabled = Not SigningOut
        If Selected Is Nothing OrElse Not Selected.UseLolia OrElse LoliaNotice Is Nothing Then Return
        Dim current As Mapping = Nothing
        Dim active = Mappings.TryGetValue(Selected.Id, current)
        Dim pending = AccountRequest IsNot Nothing
        Dim ready = Store.IsReady(Selected)
        Dim message = AccountNotice
        Dim address As String = ""
        LoliaIdentity.Text = If(logged, L("当前账号") & " · " & Account.UserName, L("未登录 Lolia"))
        LoliaCodeRow.Visibility = If(LoliaCode.Text <> "", Visibility.Visible, Visibility.Collapsed)
        LoliaTunnelRow.Visibility = If(logged, Visibility.Visible, Visibility.Collapsed)
        LoliaTunnels.IsEnabled = Not active AndAlso Not pending AndAlso LoliaTunnels.Items.Count > 0
        BtnLoliaRefresh.IsEnabled = Not active AndAlso Not pending
        BtnLoliaLogout.Visibility = showLogout
        BtnLoliaLogout.IsEnabled = Not SigningOut
        BtnLoliaAccount.Visibility = If(logged, Visibility.Collapsed, Visibility.Visible)
        BtnLoliaAccount.IsEnabled = Not SigningOut
        Dim accountLabel = If(pending, "取消", If(SessionAvailable, "重试登录", "登录 Lolia"))
        If BtnLoliaAccount.Text <> L(accountLabel) Then BtnLoliaAccount.Text = accountLabel
        Dim accountColor = If(pending, MyButton.ColorState.Normal, MyButton.ColorState.Highlight)
        If BtnLoliaAccount.ColorType <> accountColor Then BtnLoliaAccount.ColorType = accountColor
        If active Then
            If current.Cancel.IsCancellationRequested Then
                message = L("正在停止映射……")
            ElseIf current.Reconnecting Then
                message = L("Lolia 连接中断，正在重新连接……")
            ElseIf Not current.Online Then
                message = L("正在准备 Lolia 客户端并连接节点……")
            Else
                address = current.Address
                message = L(If(address = "", "映射已启动，请在「管理隧道」中查看公网地址。", "映射已启动，将下方地址发给好友即可。"))
            End If
        ElseIf logged AndAlso message = "" Then
            If LoliaTunnels.Items.Count = 0 Then
                message = String.Format(L("请在「管理隧道」中创建指向 {0} 的 TCP 隧道，关闭代理协议，然后刷新。"), "127.0.0.1:" & Selected.Port)
            ElseIf Not ready Then
                message = L("服务器启动完成后即可开启映射。")
            ElseIf LoliaTunnels.SelectedIndex < 0 Then
                message = L("请选择要使用的 TCP 隧道。")
            End If
        End If
        LoliaNotice.Text = message
        LoliaNotice.Visibility = If(message = "", Visibility.Collapsed, Visibility.Visible)
        If LoliaAddress.Text <> address Then LoliaAddress.Text = address
        LoliaAddress.Visibility = If(address = "", Visibility.Collapsed, Visibility.Visible)
        BtnLoliaCopy.Visibility = LoliaAddress.Visibility
        BtnLoliaMap.Visibility = If(logged, Visibility.Visible, Visibility.Collapsed)
        BtnLoliaMap.IsEnabled = If(active, Not current.Cancel.IsCancellationRequested, Not pending AndAlso Not Busy AndAlso ready AndAlso LoliaTunnels.SelectedIndex >= 0)
        Dim mapLabel = If(active, "停止映射", "启动映射")
        If BtnLoliaMap.Text <> L(mapLabel) Then BtnLoliaMap.Text = mapLabel
        Dim mapColor = If(active, MyButton.ColorState.Red, MyButton.ColorState.Highlight)
        If BtnLoliaMap.ColorType <> mapColor Then BtnLoliaMap.ColorType = mapColor
    End Sub

    Private Sub CopyLoliaAddress() Handles BtnLoliaCopy.Click
        If LoliaAddress.Text <> "" Then ClipboardSet(LoliaAddress.Text)
    End Sub

    Private Sub ToggleMapping() Handles BtnLoliaMap.Click
        Dim item = Selected
        If item Is Nothing OrElse Not item.UseLolia Then Return
        If Mappings.ContainsKey(item.Id) Then
            CancelMapping(item.Id)
            RefreshLolia()
            Return
        End If
        If Account Is Nothing OrElse Busy OrElse AccountRequest IsNot Nothing OrElse Not Store.IsReady(item) Then Return
        Dim tunnel = TryCast(TryCast(LoliaTunnels.SelectedItem, MyComboBoxItem)?.Tag, LoliaAccount.Tunnel)
        If tunnel Is Nothing Then Return
        AccountNotice = ""
        Dim current As New Mapping With {.Tunnel = tunnel}
        Mappings.Add(item.Id, current)
        PageSpeedRight.RefreshLinkButton()
        current.Running = MapServerAsync(item, current, Account)
        RefreshLolia()
    End Sub

    Private Async Function MapServerAsync(item As Profile, current As Mapping, owner As LoliaAccount) As Task
        Dim token = current.Cancel.Token
        Try
            Dim config = Await owner.ConfigAsync(current.Tunnel, token)
            token.ThrowIfCancellationRequested()
            Dim json = LoliaTunnel.BuildConfig(config, item.Port, current.Tunnel.RemotePort)
            Await Task.Run(Sub() TerracottaIntegration.VerifyMinecraft(item.Port), token)
            token.ThrowIfCancellationRequested()
            If Account IsNot owner OrElse Not Store.IsReady(item) Then Return
            Dim progress As New Progress(Of String)(
                Sub(state)
                    Dim running As Mapping = Nothing
                    If token.IsCancellationRequested OrElse Not Mappings.TryGetValue(item.Id, running) OrElse running IsNot current Then Return
                    If state = "reconnecting" Then
                        current.Online = False
                        current.Reconnecting = True
                        current.Address = ""
                    ElseIf state = "online" Then
                        current.Online = True
                        current.Reconnecting = False
                        current.Address = current.Tunnel.PublicAddress
                    ElseIf current.Online AndAlso current.Address = "" AndAlso state.StartsWith("address=", StringComparison.Ordinal) Then
                        current.Address = state.Substring(8)
                    End If
                    If Selected?.Id = item.Id Then RefreshLolia()
                End Sub)
            Await LoliaWorker.RunAsync(json, current.Tunnel.RemotePort, progress, token)
        Catch ex As OperationCanceledException When token.IsCancellationRequested
        Catch ex As UnauthorizedAccessException
            If Account Is owner Then ExpireAccount()
        Catch ex As Exception
            If Not token.IsCancellationRequested Then
                If Selected?.Id = item.Id Then
                    AccountNotice = L(ex.Message)
                Else
                    Hint(item.Name & " · " & L("Lolia 映射已中断"), HintType.Red)
                End If
            End If
        Finally
            Mappings.Remove(item.Id)
            PageSpeedRight.RefreshLinkButton()
            current.Cancel.Dispose()
            If Selected?.Id = item.Id Then RefreshLolia()
        End Try
    End Function

    Private Sub CancelMapping(id As String)
        Dim current As Mapping = Nothing
        If Mappings.TryGetValue(id, current) Then current.Cancel.Cancel()
    End Sub

    Private Async Function StopMappingsAsync() As Task
        Dim active = Mappings.Values.ToArray()
        For Each current In active
            current.Cancel.Cancel()
        Next
        Await Task.WhenAll(active.Select(Function(current) current.Running))
    End Function

    Private Sub OnServerEnded(id As String)
        If Dispatcher.HasShutdownStarted Then Return
        Dispatcher.BeginInvoke(New Action(
            Sub()
                Dim running As Profile = Nothing
                If RunningServers.TryGetValue(id, running) AndAlso Store.IsRunning(running) Then Return
                CancelMapping(id)
                RefreshState()
            End Sub))
    End Sub
End Class
