Public Class PageDataMigration
    Inherits MyPageRight

    Public Sub New()
        Dim panel As New StackPanel With {.Margin = New Thickness(25)}
        Dim card As New MyCard With {.Title = "从 PCL 导入", .Margin = New Thickness(0, 0, 0, 15)}
        Dim body As New StackPanel With {.Margin = New Thickness(25, 40, 25, 20)}
        body.Children.Add(New TextBlock With {.Text = "导入 PCL 的外观、媒体和游戏文件夹路径，保留 JimmCL 已有设置。账号和登录令牌不会导入。", .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 0, 0, 15)})
        Dim input As New MyTextBox With {.Text = Path.Combine(Paths.Base, "PCL"), .HintText = "原 PCL 文件夹", .MinHeight = 28}
        Dim moveGame As New MyCheckBox With {.Text = "将原 PCL 的 .minecraft 移动到 JimmCL/Minecraft", .Margin = New Thickness(0, 12, 0, 0)}
        Dim buttons As New WrapPanel With {.Margin = New Thickness(0, 15, 0, 10)}
        Dim browse As New MyButton With {.Text = "选择文件夹", .Width = 130, .Height = 35, .Margin = New Thickness(0, 0, 10, 8)}
        Dim preview As New MyButton With {.Text = "预览迁移", .Width = 130, .Height = 35, .Margin = New Thickness(0, 0, 10, 8)}
        Dim run As New MyButton With {.Text = "开始迁移", .Width = 130, .Height = 35, .Margin = New Thickness(0, 0, 10, 8)}
        Dim status As New TextBlock With {.TextWrapping = TextWrapping.Wrap}
        AddHandler browse.Click, Sub()
                                     Dim folder = Dialogs.SelectFolder("选择原 PCL 数据文件夹", False).FirstOrDefault
                                     If Not String.IsNullOrWhiteSpace(folder) Then input.Text = folder
                                 End Sub
        Dim execute As Action(Of Boolean) = Async Sub(isPreview)
            body.IsEnabled = False
            Try
                Dim source = Path.GetFullPath(input.Text)
                Dim destination = Path.Combine(LauncherData.DataDirectory, "Minecraft")
                Dim registryFolders As String = Nothing
                ' Registry data describes the local PCL installation. Imported backups use their own Setup.ini.
                If PathUtils.IsSame(source, Path.Combine(Paths.Base, "PCL")) Then
                    registryFolders = TryCast(RegistryUtils.TryRead("HKEY_CURRENT_USER\Software\PCL", "LaunchFolders", ""), String)
                End If
                Dim plan = Await Task.Run(Function() GameFolderMigration.Plan(source, registryFolders))
                Dim notes As New List(Of String)
                Dim requestMove = moveGame.Checked
                If requestMove AndAlso Not isPreview Then
                    If GameFilesInUse() Then
                        status.Text = "请关闭游戏并等待下载或维护任务结束后再移动。"
                        Return
                    End If
                End If
                If requestMove Then
                    Try
                        Await Task.Run(Sub() GameFolderMigration.MoveMinecraft(plan, destination, True))
                    Catch ex As IOException
                        notes.Add(ex.Message)
                        requestMove = False
                    Catch ex As UnauthorizedAccessException
                        notes.Add(ex.Message)
                        requestMove = False
                    End Try
                End If
                If requestMove AndAlso Not isPreview Then
                    Dim question = "原位置：" & plan.MoveSource & vbCrLf & "目标位置：" & destination & vbCrLf &
                        "确认直接移动游戏文件夹？请先关闭其他启动器和游戏。"
                    If MyMsgBox(question, "移动 .minecraft", "移动", "取消", IsWarn:=True) <> 1 Then Return
                End If
                Dim report = Await Task.Run(Function() LauncherData.Import(source, LauncherData.DataDirectory, isPreview))
                If requestMove Then
                    If isPreview Then
                        notes.Add(plan.MoveSource & " → " & destination)
                    Else
                        Try
                            If GameFilesInUse() Then Throw New IOException("请关闭游戏并等待下载或维护任务结束后再移动。")
                            Await Task.Run(Sub() GameFolderMigration.MoveMinecraft(plan, destination, False))
                            If plan.Moved Then notes.Add("已移动到 " & destination)
                        Catch ex As IOException
                            notes.Add("游戏目录未能移动：" & ex.Message)
                        Catch ex As UnauthorizedAccessException
                            notes.Add("游戏目录未能移动：" & ex.Message)
                        End Try
                    End If
                End If
                If Not isPreview Then
                    If Await RefreshImportedData(report, plan) Then
                        notes.Add("已应用导入内容，无需重启。")
                    Else
                        notes.Add("导入已完成，部分内容未能立即应用，请重新启动 JimmCL。")
                    End If
                End If
                If plan.Skipped.Count > 0 Then notes.Add("已跳过不可用的游戏目录：" & String.Join("、", plan.Skipped.Distinct()))
                Dim en = LauncherPresentation.CurrentLanguage() = "en-US"
                Dim counts = If(en, $"{If(isPreview, "Preview", "Imported")}: {report.Copied}; preserved: {report.Preserved}; skipped: {report.Rejected}",
                    $"{If(isPreview, "可导入", "已导入")}：{report.Copied}；保留已有文件：{report.Preserved}；跳过：{report.Rejected}")
                status.Text = String.Join(vbCrLf, {counts}.Concat(notes.Select(Function(note) PageDownloadSkin.L(note))))
            Catch ex As Exception
                status.Text = ex.Message
            Finally
                body.IsEnabled = True
            End Try
        End Sub
        AddHandler preview.Click, Sub() execute(True)
        AddHandler run.Click, Sub() execute(False)
        buttons.Children.Add(browse) : buttons.Children.Add(preview) : buttons.Children.Add(run)
        body.Children.Add(input) : body.Children.Add(moveGame) : body.Children.Add(buttons) : body.Children.Add(status)
        card.Children.Add(body) : panel.Children.Add(card)
        Child = New MyScrollViewer With {.Content = panel, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
        LauncherPresentation.ApplyTree(Me)
    End Sub

    Private Shared Function GameFilesInUse() As Boolean
        Return ModWatcher.HasRunningMinecraft OrElse McLaunchLoader.State = LoadState.Loading OrElse
            McInstanceLock.IsAnyLocked OrElse HasDownloadingTask()
    End Function

    Private Shared Async Function RefreshImportedData(report As LauncherData.ImportReport, plan As GameFolderMigration.Result) As Task(Of Boolean)
        Dim applied = Settings.ReloadImportedPreferences(report.PreferenceKeys)
        Try
            LauncherPresentation.ApplyAll()
            If FrmMain IsNot Nothing AndAlso FrmMain.IsLoaded Then
                If report.PreferenceKeys.Contains("WindowWidth") Then FrmMain.Width = Settings.Get(Of Integer)("WindowWidth")
                If report.PreferenceKeys.Contains("WindowHeight") Then FrmMain.Height = Settings.Get(Of Integer)("WindowHeight")
                If report.Copied > 0 Then
                    FrmMain.ImageTitleLogo.Source = Nothing
                    FrmMain.UpdateBackgroundAndTitleBar()
                    PageSetupUI.BackgroundRefresh(False, True)
                    MusicRefreshPlay(False, True)
                    FrmLaunchRight?.InvalidateImportedHome()
                End If
            End If
        Catch ex As Exception
            applied = False
            Logger.Warn(ex, "应用导入的外观失败")
        End Try
        Try
            Dim switched = GameFolderMigration.ApplyFolders(plan)
            If switched OrElse plan.Folders.Count > 0 Then
                Dim selected = McFolderSelected
                Await Task.Run(
                    Sub()
                        McFolderListLoader.WaitForExitTime(20000, IsForceRestart:=True)
                        If switched Then
                            If Not McFolderList.Any(Function(folder) PathUtils.IsSame(folder.Location, selected)) Then
                                Throw New IOException("未能重新发现导入的游戏目录。")
                            End If
                            LoaderFolderRun(McInstanceListLoader, selected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\", WaitForExit:=True)
                        End If
                    End Sub)
                FrmSelectRight?.ShowMinecraftVersions()
                FrmLaunchRight?.RefreshReplaceArguments()
            End If
        Catch ex As Exception
            applied = False
            Logger.Warn(ex, "刷新导入的游戏目录失败")
        End Try
        Return applied
    End Function
End Class