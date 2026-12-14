Imports System.Threading
Imports System.Threading.Tasks

Public Class PageLinkMain
    Public Enum LinkStates
        Waiting
        Loading
        Failed
        Finished
    End Enum
    Public Shared LinkState As LinkStates = LinkStates.Waiting
    Private Session As IndependentLinkSession
    Private Operation As CancellationTokenSource
    Private Running As Boolean
    Private InitializedSettings As Boolean
    Private Shared AutoJoinCode As String
    Private Sub OnLoaded() Handles Me.Loaded
        If Not Running AndAlso Session Is Nothing Then
            InitializedSettings = True
            TextNodes.Text = Settings.Get(Of String)("LinkCustomPeer")
        End If
        LauncherPresentation.ApplyTree(Me)
        If AutoJoinCode IsNot Nothing Then
            Dim code = AutoJoinCode : AutoJoinCode = Nothing
            JoinInternal(code)
        End If
    End Sub
    Private Sub CreateRoom() Handles BtnCreate.Click
        Dim port As Integer
        If Not Integer.TryParse(TextPort.Text, port) OrElse port < 1 OrElse port > 65535 Then
            Hint("请输入 1 至 65535 之间的局域网端口", HintType.Red) : Return
        End If
        BeginConnect(IndependentLink.CreateRoom(), port)
    End Sub
    Private Sub JoinRoom() Handles BtnJoin.Click
        JoinInternal(TextInvite.Text)
    End Sub
    Public Sub JoinInternal(code As String)
        Dim room = IndependentLink.ParseRoom(code)
        If room Is Nothing Then
            Hint("邀请码无效，请输入 U/、CE 旧版或原版 PCL 邀请码", HintType.Red) : Return
        End If
        TextInvite.Text = room.Code
        BeginConnect(room, 0)
    End Sub
    Private Async Sub BeginConnect(room As LinkCompatibility.Room, port As Integer)
        If Running OrElse Session IsNot Nothing Then Return
        Dim nodes As String()
        Try
            nodes = IndependentLink.ParseNodes(TextNodes.Text)
        Catch ex As ArgumentException
            Hint(ex.Message, HintType.Red) : Return
        End Try
        Settings.Set("LinkCustomPeer", TextNodes.Text)
        Running = True : LinkState = LinkStates.Loading
        Operation = New CancellationTokenSource()
        Dim current = Operation
        SetBusy(True) : TextResult.Text = "" : BtnCopy.IsEnabled = False
        ShowStatus("准备 EasyTier 引擎中……")
        Try
            ' All disk, HTTP, engine and RPC operations run away from the UI thread.
            Dim folder = Await Task.Run(Function() IndependentLink.EnsureEngineAsync(current.Token))
            current.Token.ThrowIfCancellationRequested()
            Session = New IndependentLinkSession(folder)
            Dim active = Session
            AddHandler active.Status, Sub(text) Dispatcher.BeginInvoke(New Action(Sub()
                                                                                     If Session Is active Then ShowStatus(text)
                                                                                 End Sub))
            AddHandler active.Failed, Sub(text) Dispatcher.BeginInvoke(New Action(Sub()
                                                                                     If Session Is active Then
                                                                                         TryExit(True, False) : ShowStatus(text)
                                                                                     End If
                                                                                 End Sub))
            If port > 0 Then
                Await active.StartHostAsync(room, port, nodes, current.Token)
                TextResult.Text = room.Code
            Else
                Await active.StartGuestAsync(room, nodes, current.Token)
                TextResult.Text = "127.0.0.1:" & active.LocalPort
            End If
            current.Token.ThrowIfCancellationRequested()
            LinkState = LinkStates.Finished : BtnCopy.IsEnabled = True
        Catch ex As OperationCanceledException
            ShowStatus("连接已取消") : LinkState = LinkStates.Waiting
            If Session IsNot Nothing Then Session.Dispose() : Session = Nothing
        Catch ex As Exception
            If Session IsNot Nothing Then Session.Dispose() : Session = Nothing
            LinkState = LinkStates.Failed
            ShowStatus(ex.Message)
            Logger.Warn("[IndependentLink] " & ex.GetType().Name & ": " & ex.Message)
        Finally
            Running = False
            SetBusy(Session IsNot Nothing)
            current.Dispose()
            If Operation Is current Then Operation = Nothing
        End Try
    End Sub
    Private Sub ShowStatus(text As String)
        LabStatus.Text = text
        LauncherPresentation.ApplyTree(LabStatus)
    End Sub
    Private Sub SetBusy(busy As Boolean)
        BtnCreate.IsEnabled = Not busy : BtnJoin.IsEnabled = Not busy
        TextPort.IsEnabled = Not busy : TextInvite.IsEnabled = Not busy : TextNodes.IsEnabled = Not busy
        BtnStop.IsEnabled = busy
    End Sub
    Private Sub PasteCode() Handles BtnPaste.Click
        Try
            If Clipboard.ContainsText() Then TextInvite.Text = Clipboard.GetText()
        Catch ex As Exception
            Hint("无法读取剪贴板，请手动输入邀请码", HintType.Red)
        End Try
    End Sub
    Private Sub CopyResult() Handles BtnCopy.Click
        If TextResult.Text <> "" Then Clipboard.SetText(TextResult.Text)
    End Sub
    Private Sub StopRoom() Handles BtnStop.Click
        TryExit(True, False)
    End Sub
    Public Function TryExit(silent As Boolean, closing As Boolean) As Boolean
        If closing AndAlso Not silent AndAlso Session IsNot Nothing Then
            If MyMsgBox("关闭启动器会断开独立联机，是否继续？", "退出联机", "确定", "取消") = 2 Then Return True
        End If
        If Operation IsNot Nothing Then Operation.Cancel()
        If Session IsNot Nothing Then Session.Dispose() : Session = Nothing
        LinkState = LinkStates.Waiting
        TextResult.Text = "" : BtnCopy.IsEnabled = False
        ' Keep the start buttons disabled until the cancelled operation has unwound.
        SetBusy(Running)
        ShowStatus("已断开")
        Return False
    End Function
    Public Shared Function ValidateCodeFormat(code As String) As String
        Return If(IndependentLink.ParseRoom(code) Is Nothing, "请输入 U/、CE 旧版或原版 PCL 邀请码", Nothing)
    End Function
    Public Shared Sub Join(code As String)
        If LinkState = LinkStates.Loading OrElse LinkState = LinkStates.Finished Then
            Hint("请先断开当前大厅", HintType.Red) : Return
        End If
        If FrmMain.PageCurrent = FormMain.PageType.Link AndAlso FrmLinkMain IsNot Nothing Then
            FrmLinkMain.JoinInternal(code)
        Else
            AutoJoinCode = code
            FrmMain.PageChange(FormMain.PageType.Link, FormMain.PageSubType.LinkMain)
        End If
    End Sub
End Class

