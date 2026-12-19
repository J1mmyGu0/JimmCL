Public Class PageDownloadHorizonMod
    Implements IRefreshable

    Private Const PAGE_SIZE As Integer = 40
    Private ReadOnly CatalogLoader As New LoaderTask(Of Boolean, List(Of HorizonStore.ModProjectInfo))("Horizon Mod List", AddressOf CatalogLoad)
    Private _allProjects As New List(Of HorizonStore.ModProjectInfo)
    Private _filtered As New List(Of HorizonStore.ModProjectInfo)
    Private _page As Integer
    Private _query As String = ""
    Private _category As String = ""
    Private _initialized As Boolean
    Private _detailProject As HorizonStore.ModProjectInfo
    Private _installing As Boolean
    Private _installJob As LoaderCombo(Of Object)

    Private Shared ReadOnly CategoryNames As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
        {"utility", "实用"}, {"game-mechanics", "游戏机制"}, {"technology", "科技"}, {"adventure", "冒险"},
        {"equipment", "装备与工具"}, {"decoration", "装饰"}, {"storage", "仓储"}, {"food", "食物与烹饪"},
        {"social", "社交"}, {"worldgen", "世界生成"}, {"library", "支持库"}, {"management", "管理"},
        {"transportation", "运输"}, {"magic", "魔法"}, {"mobs", "生物"}, {"optimization", "性能优化"}
    }

    Public Sub New()
        InitializeComponent()
        AddHandler BtnSearchRun.Click, Sub(sender, e) StartSearch()
        AddHandler BtnSearchReset.Click, Sub(sender, e) ResetSearch()
        AddHandler BtnPageFirst.Click, Sub(sender, e) SetPage(0)
        AddHandler BtnPageLeft.Click, Sub(sender, e) SetPage(_page - 1)
        AddHandler BtnPageRight.Click, Sub(sender, e) SetPage(_page + 1)
        AddHandler BtnDetailBack.Click, Sub(sender, e) CloseDetail()
        AddHandler BtnOpenSource.Click, Sub(sender, e) OpenSource()
    End Sub

    Private Function CatalogInput() As Boolean
        Return True
    End Function

    Private Sub CatalogLoad(Task As LoaderTask(Of Boolean, List(Of HorizonStore.ModProjectInfo)))
        Task.Output = HorizonIntegration.Store.FetchModCatalog(Task.Input)
    End Sub

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If _initialized Then Return
        _initialized = True
        PageLoaderInit(Load, PanLoad, PanContent, PanAlways, CatalogLoader, AddressOf CatalogLoaded, AddressOf CatalogInput)
    End Sub

    Public Sub ReloadCatalog()
        If _initialized Then CatalogLoader.Start(True, IsForceRestart:=True)
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        ReloadCatalog()
    End Sub

    Private Sub CatalogLoaded(Task As LoaderTask(Of Boolean, List(Of HorizonStore.ModProjectInfo)))
        _allProjects = If(Task.Output, New List(Of HorizonStore.ModProjectInfo))
        PopulateCategories()
        _page = 0
        _query = ""
        _category = ""
        ApplyFilter()
    End Sub

    Private Sub PopulateCategories()
        Dim counts As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each Project In _allProjects
            For Each Category In Project.Categories
                counts(Category) = counts.GetOrDefault(Category) + 1
            Next
        Next
        ComboSearchTag.Items.Clear()
        ComboSearchTag.Items.Add(New MyComboBoxItem With {.Content = "全部", .Tag = "", .IsSelected = True})
        For Each Pair In counts.OrderByDescending(Function(Entry) Entry.Value).ThenBy(Function(Entry) Entry.Key, StringComparer.OrdinalIgnoreCase)
            ComboSearchTag.Items.Add(New MyComboBoxItem With {.Content = CategoryLabel(Pair.Key), .Tag = Pair.Key})
        Next
        ComboSearchTag.SelectedIndex = 0
    End Sub

    Private Shared Function IsEnglish() As Boolean
        Return String.Equals(LauncherPresentation.CurrentLanguage(), "en-US", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Function CategoryLabel(Category As String) As String
        If IsEnglish() Then Return Category
        Dim Label As String = Nothing
        If CategoryNames.TryGetValue(Category, Label) Then Return Label
        Return Category
    End Function

    Private Shared Function FormatCount(Count As Long) As String
        If IsEnglish() Then Return Count.ToString("N0", Globalization.CultureInfo.InvariantCulture)
        If Count > 100000000 Then Return Math.Round(Count / 100000000.0, 2) & " 亿"
        If Count > 100000 Then Return Math.Floor(Count / 10000.0) & " 万"
        Return Count.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Sub StartSearch()
        _query = TextSearchName.Text.Trim
        _category = CStr(TryCast(ComboSearchTag.SelectedItem, MyComboBoxItem)?.Tag)
        _page = 0
        ApplyFilter()
        ListScroll.ScrollToHome()
    End Sub

    Private Sub ResetSearch()
        TextSearchName.Text = ""
        ComboSearchTag.SelectedIndex = 0
        StartSearch()
    End Sub

    Private Function Matches(Project As HorizonStore.ModProjectInfo) As Boolean
        If _category <> "" AndAlso Not Project.Categories.Any(Function(Value) String.Equals(Value, _category, StringComparison.OrdinalIgnoreCase)) Then Return False
        If String.IsNullOrWhiteSpace(_query) Then Return True
        Dim Haystack As String = String.Join(" ", New Object() {Project.Id, Project.Kind, Project.Name, Project.Summary, Project.Description,
            String.Join(" ", Project.Authors), String.Join(" ", Project.Tags), String.Join(" ", Project.Categories), String.Join(" ", Project.Categories.Select(AddressOf CategoryLabel))}).ToLowerInvariant()
        Return _query.Split({" "c, ChrW(9)}, StringSplitOptions.RemoveEmptyEntries).All(Function(Part) Haystack.Contains(Part.ToLowerInvariant()))
    End Function

    Private Sub ApplyFilter()
        _filtered = _allProjects.Where(AddressOf Matches).OrderByDescending(Function(Project) Project.Downloads).ThenBy(Function(Project) Project.Name, StringComparer.OrdinalIgnoreCase).ToList()
        Dim Pages As Integer = Math.Max(1, CInt(Math.Ceiling(_filtered.Count / CDbl(PAGE_SIZE))))
        If _page >= Pages Then _page = Pages - 1
        If _page < 0 Then _page = 0
        PanProjects.Children.Clear()
        If _filtered.Count = 0 Then
            PanProjects.Children.Add(New TextBlock With {
                .Text = PageDownloadSkin.L("没有找到匹配的 Horizon Mod。"), .Margin = New Thickness(12, 18, 12, 18),
                .Foreground = ColorGray3, .HorizontalAlignment = HorizontalAlignment.Center, .FontSize = 13
            })
        Else
            For Each Project In _filtered.Skip(_page * PAGE_SIZE).Take(PAGE_SIZE)
                PanProjects.Children.Add(CreateModRow(Project))
            Next
        End If
        CardPages.Visibility = If(Pages > 1, Visibility.Visible, Visibility.Collapsed)
        LabPage.Text = CStr(_page + 1)
        BtnPageFirst.IsEnabled = _page > 0
        BtnPageLeft.IsEnabled = _page > 0
        BtnPageFirst.Opacity = If(_page > 0, 1, 0.2)
        BtnPageLeft.Opacity = If(_page > 0, 1, 0.2)
        BtnPageRight.IsEnabled = _page + 1 < Pages
        BtnPageRight.Opacity = If(_page + 1 < Pages, 1, 0.2)
        HintError.Visibility = Visibility.Collapsed
        HintModsNotice.Visibility = If(_allProjects.Count = 0, Visibility.Visible, Visibility.Collapsed)
    End Sub

    Private Sub SetPage(Value As Integer)
        Dim Pages As Integer = Math.Max(1, CInt(Math.Ceiling(_filtered.Count / CDbl(PAGE_SIZE))))
        If Value < 0 OrElse Value >= Pages Then Return
        _page = Value
        ApplyFilter()
        ListScroll.ScrollToHome()
    End Sub

    Private Shared Function LatestGame(Project As HorizonStore.ModProjectInfo) As String
        Return If(Project.LatestVersion Is Nothing OrElse String.IsNullOrEmpty(Project.LatestVersion.Game), "26.3", Project.LatestVersion.Game)
    End Function

    Private Function CreateModRow(Project As HorizonStore.ModProjectInfo) As MyResourceItem
        Dim Item As New MyResourceItem With {.Tag = Project}
        Item.Title = Project.Name
        Dim authors = String.Join(" · ", Project.Authors.Where(Function(Author) Not String.IsNullOrWhiteSpace(Author)).Take(2))
        Item.SubTitle = If(authors.Length = 0, "", "  |  " & authors)
        Item.Description = Project.Summary
        Dim DisplayTags As New List(Of String)
        For Each Category In Project.Categories.Take(3)
            DisplayTags.Add(CategoryLabel(Category))
        Next
        Item.Tags = DisplayTags
        Item.LabVersion.Text = PageDownloadSkin.L(If(Project.IsNative, "原生 Mod", "内容 Mod")) & " · Minecraft " & LatestGame(Project)
        Item.LabSource.Text = "Horizon"
        Item.LabTime.Text = If(Project.LatestVersion Is Nothing, "", Project.LatestVersion.Published)
        Item.LabDownload.Text = FormatCount(Project.Downloads)
        If String.IsNullOrWhiteSpace(Project.IconUrl) Then
            Item.PathLogo.Source = PathImage & "Icons/NoIcon.png"
        Else
            Item.PathLogo.Source = Project.IconUrl
            Item.PathLogo.FallbackSource = PathImage & "Icons/NoIcon.png"
        End If
        AddHandler Item.Click, Sub(sender, e) PageHorizonModDetail.Open(Project)
        Return Item
    End Function

    Private Sub AddTagLabel(Text As String)
        Dim BorderTag As New Border With {
            .Background = New MyColor("#11000000"), .Padding = New Thickness(4, 1, 4, 1), .CornerRadius = New CornerRadius(3),
            .Margin = New Thickness(0, 0, 4, 4), .SnapsToDevicePixels = True
        }
        BorderTag.Child = New TextBlock With {.Text = Text, .Foreground = New MyColor("#868686"), .FontSize = 11}
        PanDetailTags.Children.Add(BorderTag)
    End Sub

    Private Sub ShowDetail(Project As HorizonStore.ModProjectInfo)
        _detailProject = Project
        ListScroll.Visibility = Visibility.Collapsed
        DetailScroll.Visibility = Visibility.Visible
        DetailScroll.ScrollToHome()
        LabDetailTitle.Text = Project.Name
        LabDetailSubtitle.Text = String.Join(" · ", Project.Authors)
        Dim Meta As New List(Of String)
        If Not String.IsNullOrWhiteSpace(Project.License) Then Meta.Add(PageDownloadSkin.L("许可证") & " " & Project.License)
        Meta.Add(FormatCount(Project.Downloads) & " " & PageDownloadSkin.L("次下载"))
        If Project.LatestVersion IsNot Nothing Then Meta.Add(PageDownloadSkin.L("更新于") & " " & Project.LatestVersion.Published)
        LabDetailMeta.Text = String.Join(" · ", Meta)
        PanDetailTags.Children.Clear()
        For Each Category In Project.Categories
            AddTagLabel(CategoryLabel(Category))
        Next
        If String.IsNullOrWhiteSpace(Project.IconUrl) Then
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
        BuildVersionRows(Project)
    End Sub

    Private Shared Function IsSafeLink(Value As String) As Boolean
        Dim Uri As System.Uri = Nothing
        Return System.Uri.TryCreate(Value, UriKind.Absolute, Uri) AndAlso (Uri.Scheme = System.Uri.UriSchemeHttps OrElse Uri.Scheme = System.Uri.UriSchemeHttp)
    End Function

    Private Sub BuildVersionRows(Project As HorizonStore.ModProjectInfo)
        PanDetailVersions.Children.Clear()
        Dim Versions = Project.Versions.OrderByDescending(Function(Value) Value.Published).ThenByDescending(Function(Value) Value.Version).ToList()
        If Versions.Count = 0 Then
            PanDetailVersions.Children.Add(New TextBlock With {.Text = PageDownloadSkin.L("没有适用于 Minecraft 26.3 的版本。"), .Foreground = ColorGray3, .Margin = New Thickness(0, 6, 0, 6)})
            Return
        End If
        For Each Version In Versions
            Dim Row As New Grid With {.Margin = New Thickness(0, 0, 0, 13)}
            Row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            Row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim Text As New StackPanel With {.Margin = New Thickness(0, 0, 14, 0)}
            Text.Children.Add(New TextBlock With {
                .Text = Version.Version & "  ·  " & Version.Published, .FontSize = 15, .FontWeight = FontWeights.SemiBold,
                .TextTrimming = TextTrimming.CharacterEllipsis
            })
            Dim SourceKind As String = If(Version.IsNative, PageDownloadSkin.L("原生 Mod"), PageDownloadSkin.L("内容 Mod"))
            Dim Info As String = SourceKind & " · API " & Version.Api
            If Not String.IsNullOrWhiteSpace(Version.Side) Then Info &= " · " & Version.Side
            Text.Children.Add(New TextBlock With {.Text = Info, .Foreground = ColorGray3, .FontSize = 12, .Margin = New Thickness(0, 3, 0, 0)})
            If Not String.IsNullOrWhiteSpace(Version.Changelog) Then
                Dim Changelog = Version.Changelog.Replace(vbCrLf, " ").Replace(vbLf, " ").Trim
                If Changelog.Length > 420 Then Changelog = Changelog.Substring(0, 420) & "…"
                Text.Children.Add(New TextBlock With {.Text = Changelog, .TextWrapping = TextWrapping.Wrap, .Opacity = 0.75, .FontSize = 12, .Margin = New Thickness(0, 5, 0, 0)})
            End If
            Row.Children.Add(Text)
            Dim InstallButton As New MyButton With {
                .MinWidth = 112, .Height = 32, .Padding = New Thickness(13, 0, 13, 0), .VerticalAlignment = VerticalAlignment.Center
            }
            Grid.SetColumn(InstallButton, 1)
            If Version.IsNative Then
                InstallButton.Text = PageDownloadSkin.L("需要构建")
                InstallButton.IsEnabled = False
                InstallButton.ToolTip = PageDownloadSkin.L("原生 Mod 需要 Horizon Launcher 的 Rust 构建工具链，JimmCL 当前不能直接安装。")
            ElseIf HorizonIntegration.Store.IsModInstalled(Project.Id, Version.Version, Version.File.Sha256) Then
                InstallButton.Text = PageDownloadSkin.L("已安装")
                InstallButton.IsEnabled = False
            Else
                InstallButton.Text = PageDownloadSkin.L("安装")
                InstallButton.ColorType = MyButton.ColorState.Highlight
                Dim CurrentVersion = Version
                AddHandler InstallButton.Click, Sub(sender, e) InstallVersion(Project, CurrentVersion, InstallButton)
            End If
            Row.Children.Add(InstallButton)
            PanDetailVersions.Children.Add(Row)
        Next
    End Sub

    Private Sub InstallVersion(Project As HorizonStore.ModProjectInfo, Version As HorizonStore.ModVersionInfo, Button As MyButton)
        If _installing Then Return
        _installing = True
        Dim Store = HorizonIntegration.Store
        Dim PreviousText = Button.Text
        Button.IsEnabled = False
        Button.Text = PageDownloadSkin.L("安装中……")
        Try
            Dim Cached = Store.ModCachePath(Version)
            Dim Steps As New List(Of LoaderBase)
            If Not Store.IsModCacheValid(Version, Cached) Then
                Steps.Add(New LoaderDownload(PageDownloadSkin.L("下载 Horizon Mod ") & Project.Name, New List(Of NetFile) From {
                    New NetFile(New String() {Version.File.DownloadUrl}, Cached, New FileChecker With {.ActualSize = Version.File.Size, .Hash = Version.File.Sha256})
                }) With {.ProgressWeight = 10})
            End If
            Steps.Add(New LoaderTask(Of Object, Object)(PageDownloadSkin.L("安装 Horizon Mod ") & Project.Name, Sub(task)
                                                                                                   Store.InstallModFromArchive(Project, Version, Cached)
                                                                                               End Sub) With {.ProgressWeight = 3})
            Dim Job As New LoaderCombo(Of Object)(PageDownloadSkin.L("安装 Horizon Mod：") & Project.Name, Steps)
            _installJob = Job
            Job.OnStateChanged = Sub(loader)
                                     If loader.State = LoadState.Loading Then Return
                                     _installing = False
                                     _installJob = Nothing
                                     Select Case loader.State
                                         Case LoadState.Finished
                                             Hint(Project.Name & " " & Version.Version & " " & PageDownloadSkin.L("已安装并在 Horizon 中启用。"), HintType.Green)
                                         Case LoadState.Failed
                                             Logger.Error(loader.Error, "安装 Horizon Mod 失败")
                                             Hint(PageDownloadSkin.L("安装 Horizon Mod 失败：") & loader.Error.GetDisplay(False), HintType.Red)
                                         Case LoadState.Canceled
                                             Hint(PageDownloadSkin.L("已取消安装 Horizon Mod。"), HintType.Blue)
                                     End Select
                                     If _detailProject Is Project AndAlso DetailScroll.Visibility = Visibility.Visible Then ShowDetail(Project)
                                     If loader.State <> LoadState.Finished AndAlso Button.Parent IsNot Nothing Then
                                         Button.Text = PreviousText
                                         Button.IsEnabled = True
                                     End If
                                 End Sub
            Job.Start()
            LoaderTaskbarAdd(Job)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            _installing = False
            _installJob = Nothing
            Logger.Error(ex, "安装 Horizon Mod 失败")
            Hint(PageDownloadSkin.L("安装 Horizon Mod 失败：") & ex.Message, HintType.Red)
            Button.Text = PreviousText
            Button.IsEnabled = True
        End Try
    End Sub

    Private Sub CloseDetail()
        DetailScroll.Visibility = Visibility.Collapsed
        ListScroll.Visibility = Visibility.Visible
        ApplyFilter()
        ListScroll.ScrollToHome()
    End Sub

    Private Sub OpenSource()
        If _detailProject Is Nothing OrElse Not IsSafeLink(_detailProject.Source) Then Return
        OpenWebsite(_detailProject.Source)
    End Sub

End Class
