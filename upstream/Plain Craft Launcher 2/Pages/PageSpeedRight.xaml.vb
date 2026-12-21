Public Class PageSpeedRight

    Private Sub Init() Handles Me.Loaded
        PanBack.ScrollToHome()
    End Sub

    ' Persistent sessions have no download progress. Keep them outside LoaderTaskbar
    ' so they neither hold up other downloads nor participate in download cancellation.
    Friend Shared ReadOnly Property HasLinkTasks As Boolean
        Get
            Return (FrmLinkMain IsNot Nothing AndAlso FrmLinkMain.Active) OrElse
                (FrmLinkServers IsNot Nothing AndAlso FrmLinkServers.HasLinkTasks)
        End Get
    End Property

    Friend Enum ActivityKind
        Room
        Server
        Tunnel
    End Enum

    Friend NotInheritable Class LinkActivity
        Public Kind As ActivityKind
        Public Title As String
        Public Info As String
        Public Open As Action
        Public CopyLabel As String
        Public Copy As Action
    End Class

    Friend Shared Function CurrentLinks() As List(Of LinkActivity)
        Dim items As New List(Of LinkActivity)
        FrmLinkMain?.AddRoomTask(items)
        FrmLinkServers?.AddServerTasks(items)
        Return items
    End Function

    Friend Shared Sub RefreshLinkButton()
        Dim button = FrmMain?.BtnExtraDownload
        If button Is Nothing Then Return
        Dim language = LauncherPresentation.CurrentLanguage()
        Dim lines As New List(Of String) From {LauncherPresentation.Translate("任务管理", language)}
        For Each group In CurrentLinks().GroupBy(Function(item) item.Kind)
            Dim label = If(group.Key = ActivityKind.Room, "陶瓦房间", If(group.Key = ActivityKind.Server, "服务器", "Lolia 公网映射"))
            lines.Add(LauncherPresentation.Translate(label, language) & "  ·  " & group.Count())
        Next
        button.ToolTip = String.Join(vbCrLf, lines)
        button.ShowRefresh()
    End Sub

    Private Const TunnelLogo As String = "F1 M12,1 A11,11 0 1 1 12,23 A11,11 0 1 1 12,1 Z M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 Z M1,11 H23 V13 H1 Z M12,1 C19,4 19,20 12,23 C5,20 5,4 12,1 Z M12,3 C8,6 8,18 12,21 C16,18 16,6 12,3 Z"

    Private Function CreateLinkRow() As DockPanel
        Dim panel As New DockPanel()
        Dim copy As New MyTextButton With {.VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(12, 0, 0, 0)}
        DockPanel.SetDock(copy, Dock.Right)
        Dim row As New MyListItem With {.Height = 54, .Type = MyListItem.CheckType.Clickable,
            .LogoScale = 0.74, .IsScaleAnimationEnabled = False}
        AddHandler row.Click, Sub() DirectCast(panel.Tag, LinkActivity).Open.Invoke()
        AddHandler copy.Click, Sub() DirectCast(panel.Tag, LinkActivity).Copy?.Invoke()
        panel.Children.Add(copy)
        panel.Children.Add(row)
        Return panel
    End Function

    Friend Sub UpdateLinks(items As List(Of LinkActivity))
        ' Reuse the controls during the normal task watcher tick to retain hover/press state.
        While PanLinks.Children.Count > items.Count
            PanLinks.Children.RemoveAt(PanLinks.Children.Count - 1)
        End While
        For i = 0 To items.Count - 1
            Dim item = items(i)
            If i = PanLinks.Children.Count Then PanLinks.Children.Add(CreateLinkRow())
            Dim panel = DirectCast(PanLinks.Children(i), DockPanel)
            Dim copy = DirectCast(panel.Children(0), MyTextButton)
            Dim row = DirectCast(panel.Children(1), MyListItem)
            panel.Tag = item
            Select Case item.Kind
                Case ActivityKind.Room
                    row.Logo = PageLinkLeft.RoomLogo
                Case ActivityKind.Server
                    row.Logo = PageLinkLeft.ServerLogo
                Case ActivityKind.Tunnel
                    row.Logo = TunnelLogo
            End Select
            If row.Title <> item.Title Then row.Title = item.Title
            If row.Info <> item.Info Then row.Info = item.Info
            copy.Visibility = If(item.Copy Is Nothing, Visibility.Collapsed, Visibility.Visible)
            If item.Copy IsNot Nothing AndAlso copy.Text <> item.CopyLabel Then copy.Text = item.CopyLabel
        Next
        If items.Count > 0 AndAlso CardLinks.Visibility <> Visibility.Visible Then CardLinks.Opacity = 1
        CardLinks.Visibility = If(items.Count = 0, Visibility.Collapsed, Visibility.Visible)
    End Sub

    Private Sub ReleaseLinks() Handles Me.Unloaded
        PanLinks.Children.Clear()
        CardLinks.Visibility = Visibility.Collapsed
    End Sub

End Class
