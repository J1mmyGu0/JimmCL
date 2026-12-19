Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Threading
Imports Microsoft.VisualBasic.FileIO

' Original PCL toolbox UI/behavior adapted for JimmCL. Original author: 龙腾猫跃.
Public Class PageOtherTest
    Private InitializedOnce As Boolean
    Private Shared MemoryRunning As Integer
    Private Shared CleanupRunning As Integer
    Private RestoreEffect As Action
    Private EffectTimer As DispatcherTimer
    Private Sub MeLoaded() Handles Me.Loaded
        If Not InitializedOnce Then
            InitializedOnce = True
            Dim folder = Settings.Get(Of String)("CacheDownloadFolder")
            TextDownloadFolder.Text = If(String.IsNullOrWhiteSpace(folder), Path.Combine(Paths.Base, "JimmCL", "MyDownload"), folder)
            TextDownloadFolder.Validate() : TextDownloadName.Validate() : TextDownloadUrl.Validate()
        End If
        StartButtonRefresh()
        LauncherPresentation.ApplyTree(Me)
    End Sub
    Private Sub StartButtonRefresh()
        If BtnDownloadStart Is Nothing OrElse TextDownloadFolder Is Nothing OrElse TextDownloadUrl Is Nothing OrElse TextDownloadName Is Nothing Then Return
        BtnDownloadStart.IsEnabled = TextDownloadFolder.IsValidated AndAlso TextDownloadUrl.IsValidated AndAlso TextDownloadName.IsValidated
        BtnDownloadOpen.IsEnabled = TextDownloadFolder.IsValidated
    End Sub
    Private Sub FolderChanged() Handles TextDownloadFolder.TextChanged
        If Not InitializedOnce Then Return
        Settings.Set("CacheDownloadFolder", TextDownloadFolder.Text)
        CType(TextDownloadName.ValidateRules.First(), ValidateFileName).ParentFolder = TextDownloadFolder.Text
        TextDownloadFolder.Validate() : TextDownloadName.Validate() : StartButtonRefresh()
    End Sub
    Private Sub DownloadInputChanged() Handles TextDownloadUrl.TextChanged, TextDownloadName.TextChanged
        If Not InitializedOnce Then Return
        If TextDownloadName.Text = "" AndAlso TextDownloadUrl.Text <> "" Then TextDownloadName.Text = ToolboxServices.SuggestedFileName(TextDownloadUrl.Text)
        TextDownloadUrl.Validate() : TextDownloadName.Validate() : StartButtonRefresh()
    End Sub
    Private Sub UrlEnter(sender As Object, e As KeyEventArgs) Handles TextDownloadUrl.KeyDown
        If e.Key = Key.Enter AndAlso BtnDownloadStart.IsEnabled Then StartDownloadButton()
    End Sub
    Private Sub StartDownloadButton() Handles BtnDownloadStart.Click
        StartCustomDownload(TextDownloadUrl.Text, TextDownloadName.Text, TextDownloadFolder.Text)
    End Sub
    Private Sub SelectDownloadFolder() Handles BtnDownloadSelect.Click
        Dim folder = Dialogs.SelectFolder("选择目标文件夹", False).FirstOrDefault()
        If folder IsNot Nothing Then TextDownloadFolder.Text = folder
    End Sub
    Private Sub OpenDownloadFolder() Handles BtnDownloadOpen.Click
        Try
            Dim folder = Path.GetFullPath(TextDownloadFolder.Text)
            Directory.CreateDirectory(folder) : StartProcess(folder)
        Catch ex As Exception
            Hint("打开下载文件夹失败：" & ex.Message, HintType.Red)
        End Try
    End Sub
    Public Shared Sub StartCustomDownload(url As String, fileName As String, Optional folder As String = Nothing)
        Try
            If String.IsNullOrWhiteSpace(folder) Then
                Dim chosen As String = Nothing
                RunInUiWait(Sub() chosen = Dialogs.SaveFile("选择文件保存位置", fileName, Nothing, Nothing))
                If chosen Is Nothing Then Return
                fileName = Path.GetFileName(chosen) : folder = Path.GetDirectoryName(chosen)
            End If
            Dim task = ToolboxServices.CreateDownload(url, fileName, folder)
            Dim combo As New LoaderCombo(Of Integer)("自定义下载：" & fileName, {task})
            combo.OnStateChanged = Sub(loader)
                                       Select Case loader.State
                                           Case LoadState.Finished : Hint("文件下载完成：" & fileName, HintType.Green)
                                           Case LoadState.Failed : Hint("文件下载失败：" & loader.Error.Message, HintType.Red)
                                           Case LoadState.Canceled : Hint("文件下载已取消")
                                       End Select
                                   End Sub
            combo.Start()
            LoaderTaskbarAdd(combo)
            RunInUi(Sub()
                        If FrmMain IsNot Nothing Then
                            FrmMain.BtnExtraDownload.ShowRefresh() : FrmMain.BtnExtraDownload.Ribble()
                        End If
                    End Sub)
        Catch ex As Exception
            Hint("开始自定义下载失败：" & ex.Message, HintType.Red)
        End Try
    End Sub
    Private Sub FortuneButton() Handles BtnJrrp.Click
        Jrrp()
    End Sub
    Public Shared Sub Jrrp()
        Dim score = ToolboxServices.Fortune(DateTime.Now, Identify)
        Dim message = If(score = 100, "满分！", If(score >= 80, "今天运气不错！", If(score >= 40, "平常心就好。", "只是个娱乐小游戏，明天再试试！")))
        MyMsgBox("你今天的人品值是：" & score & " / 100" & vbCrLf & message, "今日人品 · " & DateTime.Now.ToString("yyyy-MM-dd"), "我知道了")
    End Sub
    Private Sub MemoryButton() Handles BtnMemory.Click
        Task.Run(Sub() MemoryOptimize(True))
    End Sub
    Public Shared Sub MemoryOptimize(showHint As Boolean)
        If Interlocked.CompareExchange(MemoryRunning, 1, 0) <> 0 Then
            If showHint Then Hint("内存优化尚未结束，请稍等")
            Return
        End If
        Try
            Dim before = My.Computer.Info.AvailablePhysicalMemory
            If showHint Then Hint("正在进行内存优化……")
            If ToolboxServices.IsAdministrator() Then
                MemoryOptimizeInternal(showHint)
            Else
                ' Retain the original --memory helper, only invoked by an explicit
                ' toolbox click or the user's existing pre-launch memory setting.
                If RunAsAdmin("--memory") < 0 Then Throw New InvalidOperationException("管理员内存优化未完成")
            End If
            Dim after = My.Computer.Info.AvailablePhysicalMemory
            If showHint Then Hint("内存优化完成，可用内存 " & Math.Round(after / 1024.0 / 1024.0) & " MB（变化 " & Math.Round((CDbl(after) - CDbl(before)) / 1024.0 / 1024.0) & " MB）", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "内存优化未完成")
            If showHint Then Hint("内存优化未完成：" & ex.Message, HintType.Red)
        Finally
            Interlocked.Exchange(MemoryRunning, 0)
        End Try
    End Sub
    Public Shared Sub MemoryOptimizeInternal(showHint As Boolean)
        ToolboxServices.OptimizeSystemMemory()
    End Sub
    Private Sub ClearButton() Handles BtnClear.Click
        RubbishClear()
    End Sub
    Public Shared Sub RubbishClear()
        If Interlocked.CompareExchange(CleanupRunning, 1, 0) <> 0 Then
            Hint("清理任务尚未结束") : Return
        End If
        Task.Run(Sub()
                     Try
                         If ModWatcher.HasRunningMinecraft OrElse McLaunchLoader.State = LoadState.Loading OrElse HasDownloadingTask() Then
                             Hint("请先关闭游戏并等待下载任务完成，再清理游戏垃圾") : Return
                         End If
                         Dim roots = McFolderList.Select(Function(folder) folder.Location).ToList()
                         If Not String.IsNullOrWhiteSpace(McFolderSelected) Then roots.Add(McFolderSelected)
                         Dim plan = ToolboxServices.BuildCleanupPlan(roots, PathTemp)
                         If plan.Count = 0 Then Hint("没有找到需要清理的游戏日志或临时下载缓存") : Return
                         Dim accepted As Boolean
                         Dim total = plan.Sum(Function(file) file.Length)
                         RunInUiWait(Sub() accepted = MyMsgBox("将把 " & plan.Count & " 个日志 / 缓存文件移到回收站，共约 " & Math.Round(total / 1024.0 / 1024.0, 2) & " MB。" & vbCrLf & vbCrLf & String.Join(vbCrLf, plan.Take(6).Select(Function(file) file.Path)) & If(plan.Count > 6, vbCrLf & "……", "") & vbCrLf & vbCrLf & "不处理存档、Mod、配置、截图或账号文件。是否继续？", "清理游戏垃圾", "移到回收站", "取消") = 1)
                         If Not accepted Then Return
                         ' Recheck after the confirmation in case a launch started.
                         If ModWatcher.HasRunningMinecraft OrElse McLaunchLoader.State = LoadState.Loading OrElse HasDownloadingTask() Then
                             Hint("游戏或下载已开始，已取消本次清理") : Return
                         End If
                         Dim cleaned = ToolboxServices.ExecuteCleanup(plan, Sub(file) FileSystem.DeleteFile(file, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException))
                         Hint("清理完成，已移到回收站约 " & Math.Round(cleaned / 1024.0 / 1024.0, 2) & " MB；被占用或已变化的文件会跳过", HintType.Green)
                     Catch ex As Exception
                         Logger.Warn(ex, "清理游戏垃圾失败")
                         Hint("清理未完成：" & ex.Message, HintType.Red)
                     Finally
                         Interlocked.Exchange(CleanupRunning, 0)
                     End Try
                 End Sub)
    End Sub
    Private IsCaveEnabled As Boolean = True
    Private Sub CaveClick(sender As Object, e As MouseButtonEventArgs) Handles CardCave.MouseLeftButtonUp
        If e.Handled Then Return
        If Not IsCaveEnabled Then Return
        Dim NewText As String = GetRandomCave()
        Dim OldText As String = LabCave.Text
        LabCave.Tag = "JimmCL.UserData"
        LabCave.Text = NewText
        IsCaveEnabled = False
        ' Original PCL typing effect: opacity flickers, then the new text appears
        ' one letter at a time (60 ms per character, 400 ms delay), then re-enable.
        AniStart(CaveAnimation(), "Cave", False)
        LabCave.Text = OldText
    End Sub
    Public Function CaveAnimation() As AniData()
        Return {AaOpacity(LabCave, -1, 5, 0), AaOpacity(LabCave, 1, 5, 30), AaOpacity(LabCave, -1, 5, 70), AaOpacity(LabCave, 0.9, 5, 85), AaOpacity(LabCave, -1, 5, 125), AaOpacity(LabCave, 0.8, 5, 145), AaOpacity(LabCave, -1, 5, 165), AaOpacity(LabCave, 0.7, 5, 195), AaOpacity(LabCave, -1, 5, 210), AaOpacity(LabCave, 0.5, 5, 235), AaOpacity(LabCave, -1, 5, 250), AaOpacity(LabCave, 1, 1, 400, After:=True), AaTextAppear(LabCave, Hide:=False, TimePerText:=True, Time:=60, Delay:=400, Ease:=Nothing, After:=False), AaCode(Sub() IsCaveEnabled = True, Delay:=0, After:=True)}
    End Function
    Public Shared Function GetRandomCave() As String
        Return RandomOne(ToolboxServices.GetCaveMessages()).Replace("\n", vbCrLf)
    End Function
    Public Shared Function GetRandomHint() As String
        Try
            Dim hint = ToolboxServices.GetHintFromFile(Path.Combine(Paths.Base, "JimmCL", "hints.txt"))
            If hint IsNot Nothing Then Return hint
        Catch ex As Exception
            Logger.Warn(ex, "读取自定义启动提示失败")
        End Try
        Return GetRandomPresetHint()
    End Function
    Public Shared Function GetRandomPresetHint() As String
        Return RandomOne({"在版本选择页面，右键版本也能进入实例设置。", "拖入 Mod 或整合包文件即可安装。", "在实例设置中可以单独选择 Java 和调整内存。", "世界存档很重要，记得定期备份。", "下载页还可以搜索世界和服务端插件。", "在个性化中可以分别设置全局字体和 MOTD 字体。", "联机页可以填写自己的 EasyTier 节点。", "双方使用相同的节点设置，才能发现彼此的大厅。", "在 JimmCL 文件夹下新建 hints.txt，可自定义启动时的提示。", "自定义下载支持 HTTP 和 HTTPS 链接。", "百宝箱清理的文件会移到回收站。", "今日人品只是一项娱乐功能。", "JimmCL 的原版 PCL 作者是龙腾猫跃。", "通过关于页可以打开 JimmCL 仓库并检查更新。", "切换界面语言不会改动你的游戏设置。", "内存优化不一定提高游戏帧率，效果取决于当前系统状态。"})
    End Function
    Private Sub Surprise() Handles BtnClick.Click
        If RestoreEffect IsNot Nothing Then StopSurprise() : Return
        Dim target As FrameworkElement = If(FrmMain Is Nothing, CType(PanBack, FrameworkElement), FrmMain.PanBack)
        RestoreEffect = ToolboxServices.ApplySurprise(target, RandomInteger(0, 4))
        BtnClick.Text = "恢复界面"
        EffectTimer = New DispatcherTimer With {.Interval = TimeSpan.FromSeconds(4)}
        AddHandler EffectTimer.Tick, Sub() StopSurprise()
        EffectTimer.Start()
    End Sub
    Private Sub StopSurprise() Handles Me.Unloaded
        If EffectTimer IsNot Nothing Then EffectTimer.Stop() : EffectTimer = Nothing
        If RestoreEffect IsNot Nothing Then RestoreEffect() : RestoreEffect = Nothing
        If BtnClick IsNot Nothing Then BtnClick.Text = "千万别点"
    End Sub
    Private Sub EscapeSurprise(sender As Object, e As KeyEventArgs) Handles Me.PreviewKeyDown
        If e.Key = Key.Escape AndAlso RestoreEffect IsNot Nothing Then StopSurprise() : e.Handled = True
    End Sub
End Class
