Public Class PageHorizonModDetail
    Inherits MyPageRight

    Public ReadOnly Project As HorizonStore.ModProjectInfo
    Private _target As HorizonStore.InstalledBuild
    Private _installing As Boolean
    Private _installJob As LoaderCombo(Of Object)

    Public Shared Sub Open(project As HorizonStore.ModProjectInfo)
        If project Is Nothing Then Return
        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.HorizonModDetail, .Additional = New PageHorizonModDetail(project)})
    End Sub

    Public Sub New(project As HorizonStore.ModProjectInfo)
        InitializeComponent()
        Me.Project = project
        AddHandler BtnOpenSource.Click, Sub() OpenSource()
        AddHandler BtnInstallTarget.Click, Sub()
                                                   ChooseInstallTarget(True)
                                                   ShowProject()
                                               End Sub
        Dim selected = HorizonIntegration.SelectedBuild()
        If selected IsNot Nothing Then
            _target = selected
        Else
            Dim builds = HorizonIntegration.Store.GetInstalledBuilds()
            If builds.Count = 1 Then _target = builds(0)
        End If
        ShowProject()
    End Sub

    Private Sub ChooseInstallTarget(forceChoice As Boolean)
        Dim builds = HorizonIntegration.Store.GetInstalledBuilds()
        If builds.Count = 0 Then _target = Nothing : Return
        If Not forceChoice AndAlso _target IsNot Nothing AndAlso builds.Any(Function(build) String.Equals(build.Tag, _target.Tag, StringComparison.OrdinalIgnoreCase)) Then Return
        If builds.Count = 1 Then _target = builds(0) : Return
        Dim choices As New List(Of IMyRadio)
        For Each build In builds
            choices.Add(New MyRadioBox With {.Text = build.Name & " · " & build.MinecraftVersion})
        Next
        Dim selected = MyMsgBoxSelect(choices, PageDownloadSkin.L("选择安装 Mod 的 Horizon 实例"), PageDownloadSkin.L("确定"), PageDownloadSkin.L("取消"))
        If Not selected.HasValue Then Return
        _target = builds(selected.Value)
    End Sub

    Private Function EnsureTarget() As HorizonStore.InstalledBuild
        If _target IsNot Nothing AndAlso HorizonIntegration.Store.GetInstalledBuild(_target.Tag) IsNot Nothing Then Return _target
        _target = Nothing
        ChooseInstallTarget(True)
        Return _target
    End Function

    Private Sub ShowProject()
        DetailScroll.ScrollToHome()
        LabDetailTitle.Text = Project.Name
        LabDetailSubtitle.Text = String.Join(" · ", Project.Authors)
        Dim meta As New List(Of String)
        If Not String.IsNullOrWhiteSpace(Project.License) Then meta.Add(PageDownloadSkin.L("许可证") & " " & Project.License)
        meta.Add(FormatCount(Project.Downloads) & " " & PageDownloadSkin.L("次下载"))
        If Project.LatestVersion IsNot Nothing Then meta.Add(PageDownloadSkin.L("更新于") & " " & Project.LatestVersion.Published)
        LabDetailMeta.Text = String.Join(" · ", meta)
        PanDetailTags.Children.Clear()
        For Each category In Project.Categories
            AddTagLabel(CategoryLabel(category))
        Next
        Dim cachedIcon = HorizonIntegration.Store.CachedModIconPath(Project.Id)
        If cachedIcon IsNot Nothing Then
            ImgModIcon.Source = cachedIcon
            ImgModIcon.FallbackSource = PathImage & "Icons/NoIcon.png"
        ElseIf String.IsNullOrWhiteSpace(Project.IconUrl) Then
            ImgModIcon.Source = PathImage & "Icons/NoIcon.png"
            ImgModIcon.FallbackSource = Nothing
        Else
            ImgModIcon.Source = Project.IconUrl
            ImgModIcon.FallbackSource = PathImage & "Icons/NoIcon.png"
        End If
        LabDetailDescription.Text = Project.Description
        BtnOpenSource.IsEnabled = IsSafeLink(Project.Source)
        HintDetailNotice.Visibility = If(Project.IsNative, Visibility.Visible, Visibility.Collapsed)
        If Project.IsNative Then
            HintDetailNotice.Text = PageDownloadSkin.L("这是原生 Mod。它需要 Horizon Launcher 的 Rust 构建工具链；JimmCL 当前可以浏览和查看版本，但不能直接安装原生 Mod。请使用 Horizon Launcher 安装，或选择同功能的内容 Mod。")
        End If
        Dim builds = HorizonIntegration.Store.GetInstalledBuilds()
        BtnInstallTarget.Visibility = If(builds.Count > 1, Visibility.Visible, Visibility.Collapsed)
        If _target IsNot Nothing Then
            LabInstallTarget.Text = PageDownloadSkin.L("将安装到：") & _target.Name
        ElseIf builds.Count = 0 Then
            LabInstallTarget.Text = PageDownloadSkin.L("尚未安装 Horizon 版本；安装 Mod 前请先安装一个 Horizon 版本。")
        Else
            LabInstallTarget.Text = PageDownloadSkin.L("尚未选择安装目标；点击「切换实例」选择。")
        End If
        BuildVersionRows(Project)
    End Sub

    Private Shared Function IsSafeLink(Value As String) As Boolean
        Dim Uri As System.Uri = Nothing
        Return System.Uri.TryCreate(Value, UriKind.Absolute, Uri) AndAlso (Uri.Scheme = System.Uri.UriSchemeHttps OrElse Uri.Scheme = System.Uri.UriSchemeHttp)
    End Function

    Private Shared Function IsEnglish() As Boolean
        Return String.Equals(LauncherPresentation.CurrentLanguage(), "en-US", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Function CategoryLabel(Category As String) As String
        If IsEnglish() Then Return Category
        Dim names As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"utility", "实用"}, {"game-mechanics", "游戏机制"}, {"technology", "科技"}, {"adventure", "冒险"},
            {"equipment", "装备与工具"}, {"decoration", "装饰"}, {"storage", "仓储"}, {"food", "食物与烹饪"},
            {"social", "社交"}, {"worldgen", "世界生成"}, {"library", "支持库"}, {"management", "管理"},
            {"transportation", "运输"}, {"magic", "魔法"}, {"mobs", "生物"}, {"optimization", "性能优化"}
        }
        Dim label As String = Nothing
        If names.TryGetValue(Category, label) Then Return label
        Return Category
    End Function

    Private Shared Function FormatCount(Count As Long) As String
        If IsEnglish() Then Return Count.ToString("N0", Globalization.CultureInfo.InvariantCulture)
        If Count > 100000000 Then Return Math.Round(Count / 100000000.0, 2) & " 亿"
        If Count > 100000 Then Return Math.Floor(Count / 10000.0) & " 万"
        Return Count.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Sub AddTagLabel(Text As String)
        Dim BorderTag As New Border With {
            .Background = New MyColor("#11000000"), .Padding = New Thickness(4, 1, 4, 1), .CornerRadius = New CornerRadius(3),
            .Margin = New Thickness(0, 0, 4, 4), .SnapsToDevicePixels = True
        }
        BorderTag.Child = New TextBlock With {.Text = Text, .Foreground = New MyColor("#868686"), .FontSize = 11}
        PanDetailTags.Children.Add(BorderTag)
    End Sub

    Private Sub BuildVersionRows(project As HorizonStore.ModProjectInfo)
        PanDetailVersions.Children.Clear()
        Dim versions = project.Versions.OrderByDescending(Function(value) value.Published).ThenByDescending(Function(value) value.Version).ToList()
        If versions.Count = 0 Then
            PanDetailVersions.Children.Add(New TextBlock With {.Text = PageDownloadSkin.L("没有适用于 Minecraft 26.3 的版本。"), .Foreground = ColorGray3, .Margin = New Thickness(0, 6, 0, 6)})
            Return
        End If
        For Each version In versions
            Dim CurrentVersion = version
            Dim row As New Grid With {.Margin = New Thickness(0, 0, 0, 13)}
            row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim text As New StackPanel With {.Margin = New Thickness(0, 0, 14, 0)}
            text.Children.Add(New TextBlock With {
                .Text = version.Version & "  ·  " & version.Published, .FontSize = 15, .FontWeight = FontWeights.SemiBold,
                .TextTrimming = TextTrimming.CharacterEllipsis
            })
            Dim sourceKind As String = If(version.IsNative, PageDownloadSkin.L("原生 Mod"), PageDownloadSkin.L("内容 Mod"))
            Dim info As String = sourceKind & " · API " & version.Api
            If Not String.IsNullOrWhiteSpace(version.Side) Then info &= " · " & version.Side
            text.Children.Add(New TextBlock With {.Text = info, .Foreground = ColorGray3, .FontSize = 12, .Margin = New Thickness(0, 3, 0, 0)})
            If Not String.IsNullOrWhiteSpace(version.Changelog) Then
                Dim changelog = version.Changelog.Replace(vbCrLf, " ").Replace(vbLf, " ").Trim
                If changelog.Length > 420 Then changelog = changelog.Substring(0, 420) & "…"
                text.Children.Add(New TextBlock With {.Text = changelog, .TextWrapping = TextWrapping.Wrap, .Opacity = 0.75, .FontSize = 12, .Margin = New Thickness(0, 5, 0, 0)})
            End If
            row.Children.Add(text)
            Dim installButton As New MyButton With {
                .MinWidth = 112, .Height = 32, .Padding = New Thickness(13, 0, 13, 0), .VerticalAlignment = VerticalAlignment.Center
            }
            Grid.SetColumn(installButton, 1)
            Dim installed = _target IsNot Nothing AndAlso HorizonIntegration.Store.IsModInstalled(project.Id, version.Version, version.File.Sha256, _target.GameDir)
            If version.IsNative Then
                installButton.Text = PageDownloadSkin.L("需要构建")
                installButton.IsEnabled = False
                installButton.ToolTip = PageDownloadSkin.L("原生 Mod 需要 Horizon Launcher 的 Rust 构建工具链，JimmCL 当前不能直接安装。")
            ElseIf installed Then
                installButton.Text = PageDownloadSkin.L("已安装")
                installButton.IsEnabled = False
            Else
                installButton.Text = PageDownloadSkin.L("安装")
                installButton.ColorType = MyButton.ColorState.Highlight
                AddHandler installButton.Click, Sub(sender, e) InstallVersion(project, CurrentVersion, installButton)
            End If
            row.Children.Add(installButton)
            PanDetailVersions.Children.Add(row)
        Next
    End Sub

    Private Sub InstallVersion(project As HorizonStore.ModProjectInfo, version As HorizonStore.ModVersionInfo, button As MyButton)
        If _installing Then Return
        Dim target = EnsureTarget()
        If target Is Nothing Then
            Hint(PageDownloadSkin.L("请先安装一个 Horizon 版本，再安装 Mod。"), HintType.Red)
            Return
        End If
        If HorizonIntegration.Store.IsModInstalled(project.Id, version.Version, version.File.Sha256, target.GameDir) Then
            ShowProject()
            Return
        End If
        _installing = True
        Dim store = HorizonIntegration.Store
        Dim previousText = button.Text
        button.IsEnabled = False
        button.Text = PageDownloadSkin.L("安装中……")
        Try
            Dim cached = store.ModCachePath(version)
            Dim steps As New List(Of LoaderBase)
            If Not store.IsModCacheValid(version, cached) Then
                steps.Add(New LoaderDownload(PageDownloadSkin.L("下载 Horizon Mod ") & project.Name, New List(Of NetFile) From {
                    New NetFile(New String() {version.File.DownloadUrl}, cached, New FileChecker With {.ActualSize = version.File.Size, .Hash = version.File.Sha256})
                }) With {.ProgressWeight = 10})
            End If
            steps.Add(New LoaderTask(Of Object, Object)(PageDownloadSkin.L("安装 Horizon Mod ") & project.Name, Sub(task)
                                                                                                                      store.InstallModFromArchive(project, version, cached, target.GameDir)
                                                                                                                  End Sub) With {.ProgressWeight = 3})
            Dim job As New LoaderCombo(Of Object)(PageDownloadSkin.L("安装 Horizon Mod：") & project.Name, steps)
            _installJob = job
            job.OnStateChanged = Sub(loader)
                                     If loader.State = LoadState.Loading Then Return
                                     _installing = False
                                     _installJob = Nothing
                                     Select Case loader.State
                                         Case LoadState.Finished
                                             Hint(project.Name & " " & version.Version & " " & PageDownloadSkin.L("已安装到 ") & target.Name, HintType.Green)
                                         Case LoadState.Failed
                                             Logger.Error(loader.Error, "安装 Horizon Mod 失败")
                                             Hint(PageDownloadSkin.L("安装 Horizon Mod 失败：") & loader.Error.GetDisplay(False), HintType.Red)
                                         Case LoadState.Canceled
                                             Hint(PageDownloadSkin.L("已取消安装 Horizon Mod。"), HintType.Blue)
                                     End Select
                                     If IsLoaded Then ShowProject()
                                     If loader.State <> LoadState.Finished AndAlso button.Parent IsNot Nothing Then
                                         button.Text = previousText
                                         button.IsEnabled = True
                                     End If
                                 End Sub
            job.Start()
            LoaderTaskbarAdd(job)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            _installing = False
            _installJob = Nothing
            Logger.Error(ex, "安装 Horizon Mod 失败")
            Hint(PageDownloadSkin.L("安装 Horizon Mod 失败：") & ex.Message, HintType.Red)
            button.Text = previousText
            button.IsEnabled = True
        End Try
    End Sub

    Private Sub OpenSource()
        If Project Is Nothing OrElse Not IsSafeLink(Project.Source) Then Return
        OpenWebsite(Project.Source)
    End Sub

End Class
