Public Class PageLinkLeft
    Inherits MyPageLeft

    Private ReadOnly Rooms As MyListItem
    Private ReadOnly Servers As MyListItem
    Private Selecting As Boolean
    Public Property PageID As FormMain.PageSubType = FormMain.PageSubType.LinkMain
    Public Const ServerLogo As String = "M3,2 H21 Q23,2 23,4 V9 Q23,11 21,11 H3 Q1,11 1,9 V4 Q1,2 3,2Z M3,4 V9 H21 V4 Z M5,5.5 H7 V7.5 H5 Z M10,5.5 H18 V7.5 H10 Z M3,13 H21 Q23,13 23,15 V20 Q23,22 21,22 H3 Q1,22 1,20 V15 Q1,13 3,13 Z M3,15 V20 H21 V15 Z M5,16.5 H7 V18.5 H5 Z M10,16.5 H18 V18.5 H10 Z"

    Public Const RoomLogo As String = "M512 817c-48.601 0-88-39.399-88-88s39.399-88 88-88 88 39.399 88 88-39.399 88-88 88zM237.671 565.74C308.335 474.58 397.369 429 504.774 429c118.433 0 214.225 55.421 287.377 166.264l-53.407 30.369c-13.84 7.87-31.362 4.367-41.114-8.219-50.291-64.911-114.577-97.367-192.856-97.367-86.851 0-156.835 40.318-209.95 120.953l-47.995-28.02c-15.263-8.91-20.412-28.507-11.502-43.77a32 32 0 0 1 2.344-3.47zM107.691 419.47C205.24 278.491 337.805 208 505.379 208c178.77 0 317.694 80.224 416.772 240.672l-56.54 31.73c-13.686 7.68-30.922 4.303-40.697-7.975C735.581 360.213 629.07 303.009 505.38 300.815 373.997 298.485 261.637 362.88 168.3 494l-50.116-28.505c-15.362-8.738-20.732-28.275-11.994-43.637a32 32 0 0 1 1.5-2.387z"

    Public Sub New()
        Dim menu As New StackPanel With {.Margin = New Thickness(0, 12, 0, 0)}
        Children.Add(menu)
        Rooms = MakeTab("联机", RoomLogo)
        Rooms.LogoScale = 0.77
        Servers = MakeTab("服务器", ServerLogo)
        menu.Children.Add(Rooms)
        menu.Children.Add(Servers)
        Rooms.Checked = True
        AddHandler Rooms.Check, Sub() Navigate(FormMain.PageSubType.LinkMain)
        AddHandler Servers.Check, Sub() Navigate(FormMain.PageSubType.LinkServers)
    End Sub

    Private Shared Function MakeTab(title As String, icon As String) As MyListItem
        Return New MyListItem With {.Title = title, .Logo = icon, .Height = 36, .MinPaddingRight = 35,
            .IsScaleAnimationEnabled = False, .Type = MyListItem.CheckType.RadioBox}
    End Function

    Public Function PageGet(Optional id As FormMain.PageSubType = -1) As MyPageRight
        If id = -1 Then id = PageID
        Selecting = True
        Try
            PageID = id
            If id = FormMain.PageSubType.LinkServers Then
                Servers.Checked = True
                If FrmLinkServers Is Nothing Then FrmLinkServers = New PageLinkServers
                Return FrmLinkServers
            End If
            Rooms.Checked = True
            If FrmLinkMain Is Nothing Then FrmLinkMain = New PageLinkMain
            Return FrmLinkMain
        Finally
            Selecting = False
        End Try
    End Function

    Public Sub Navigate(id As FormMain.PageSubType)
        If Selecting OrElse PageID = id Then Return
        PageChangeRun(PageGet(id))
    End Sub

    Private Shared Sub PageChangeRun(Target As MyPageRight)
        AniStop("FrmMain PageChangeRight") '停止主页面的右页面切换动画，防止它与本动画一起触发多次 PageOnEnter
        If Target.Parent IsNot Nothing Then Target.SetValue(ContentPresenter.ContentProperty, Nothing)
        FrmMain.PageRight = Target
        CType(FrmMain.PanMainRight.Child, MyPageRight).PageOnExit()
        AniStart({
            AaCode(Sub()
                       CType(FrmMain.PanMainRight.Child, MyPageRight).PageOnForceExit()
                       FrmMain.PanMainRight.Child = FrmMain.PageRight
                       FrmMain.PageRight.Opacity = 0
                   End Sub, 130),
            AaCode(Sub()
                       '延迟触发页面通用动画，以使得在 Loaded 事件中加载的控件得以处理
                       FrmMain.PageRight.Opacity = 1
                       FrmMain.PageRight.PageOnEnter()
                   End Sub, 30, True)
        }, "PageLeft PageChange")
    End Sub

End Class
