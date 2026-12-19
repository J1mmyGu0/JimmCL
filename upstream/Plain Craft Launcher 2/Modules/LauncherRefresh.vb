' Applies launcher data imported from PCL to the running launcher without a restart.
Public Module LauncherRefresh

    ''' <summary>
    ''' 重新读取导入后的设置与文件（外观、语言、字体、背景图片、背景音乐、
    ''' 自定义主页、标题图片与游戏文件夹），并在运行中的启动器里立即生效。
    ''' </summary>
    Public Sub ApplyImportedChanges()
        Try
            ' 迁移直接写入 Setup.ini 与注册表，Settings.ReloadAll 会丢弃缓存后重读
            Settings.ReloadAll()
            ' 界面语言、区域、字体与各控件文案
            LauncherPresentation.ApplyAll()
            ' 窗口相关的媒体与列表只在主窗口已加载时刷新
            If FrmMain IsNot Nothing AndAlso FrmMain.IsLoaded Then
                ' 导入了 PCL 的窗口大小
                Try
                    FrmMain.Width = Settings.Get(Of Integer)("WindowWidth")
                    FrmMain.Height = Settings.Get(Of Integer)("WindowHeight")
                Catch ex As Exception
                    Logger.Warn(ex, "应用导入的窗口大小失败")
                End Try
                ' 让导入或替换后的 Logo.png（以及它的移除）重新从磁盘加载
                FrmMain.ImageTitleLogo.Source = Nothing
                FrmMain.UpdateBackgroundAndTitleBar()
                PageSetupUI.BackgroundRefresh(False, True)
                MusicRefreshPlay(False, True)
                FrmLaunchRight?.RefreshReplaceArguments()
                ' 迁移后可能出现的 PCL 游戏文件夹列表与当前选择
                Dim Selected = Settings.Get(Of String)("LaunchFolderSelect")
                If Not String.IsNullOrEmpty(Selected) Then McFolderSelected = Selected
                McFolderListLoader.Start(IsForceRestart:=True)
            End If
        Catch ex As Exception
            Logger.Error(ex, "热更新导入的数据失败")
        End Try
    End Sub

End Module
