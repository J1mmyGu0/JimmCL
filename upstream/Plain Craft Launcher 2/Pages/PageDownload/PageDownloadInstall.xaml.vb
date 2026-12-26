Public Class PageDownloadInstall

    Private ReadOnly _HorizonMode As Boolean
    Private _HorizonRelease As HorizonStore.ReleaseInfo
    Private _HorizonInstalling As Boolean
    Private _HorizonInstallJob As LoaderCombo(Of Object)
    Private ReadOnly HorizonReleaseLoader As New LoaderTask(Of Boolean, List(Of HorizonStore.ReleaseInfo))("Horizon Release List", AddressOf HorizonReleaseLoad)
    Private ReadOnly HorizonReleases As New List(Of HorizonStore.ReleaseInfo)

    Public Sub New()
        Me.New(False)
    End Sub

    Public Sub New(HorizonMode As Boolean)
        _HorizonMode = HorizonMode
        InitializeComponent()
        If _HorizonMode Then
            AddHandler PanMinecraftSelect.MouseLeftButtonUp, Sub(sender, e)
                                                                 If Not IsInSelectPage Then Return
                                                                 e.Handled = True
                                                                 ExitSelectPage()
                                                             End Sub
        End If
    End Sub

    Private Sub HorizonReleaseLoad(Task As LoaderTask(Of Boolean, List(Of HorizonStore.ReleaseInfo)))
        Task.Output = HorizonIntegration.Store.FetchCatalog(Task.Input)
    End Sub

    Public Sub HorizonReload()
        If _HorizonMode Then HorizonReleaseLoader.Start(True, IsForceRestart:=True)
    End Sub

    Public Sub ControlInit()
        DisabledPageAnimControls.Add(BtnStart)
        If _HorizonMode Then
            LoadMinecraft.State = HorizonReleaseLoader
            CardMinecraft.Visibility = Visibility.Visible
            CardMinecraft.Title = "Horizon"
            For Each HiddenCard In {CardOptiFine, CardLiteLoader, CardForge, CardNeoForge, CardFabric, CardQuilt, CardLegacyFabric, CardCleanroom, CardFabricApi, CardOptiFabric}
                HiddenCard.Visibility = Visibility.Collapsed
            Next
            For Each HiddenHint In {HintFabricAPI, HintOptiFabric, HintOptiFabricOld, HintModOptiFine}
                HiddenHint.Visibility = Visibility.Collapsed
            Next
            Return
        End If
        LoadOptiFine.State = DlOptiFineListLoader
        LoadLiteLoader.State = DlLiteLoaderListLoader
        LoadFabric.State = DlFabricListLoader
        LoadFabricApi.State = DlFabricApiLoader
        LoadNeoForge.State = DlNeoForgeListLoader
        LoadOptiFabric.State = DlOptiFabricLoader
        LoadQuilt.State = DlQuiltListLoader
        LoadLegacyFabric.State = DlLegacyFabricListLoader
        LoadCleanroom.State = DlCleanroomListLoader

        McDownloadForgeRecommendedRefresh()
    End Sub

    Public Overridable Sub LoaderInit() Handles Me.Initialized
        ControlInit()
        If _HorizonMode Then
            PageLoaderInit(LoadMinecraft, PanLoad, PanAllBack, Nothing, HorizonReleaseLoader, AddressOf LoadHorizon_OnFinish)
            Return
        End If
        PageLoaderInit(LoadMinecraft, PanLoad, PanAllBack, Nothing, DlClientListLoader, AddressOf LoadMinecraft_OnFinish)
    End Sub

    Private IsLoad As Boolean = False
    Public Overridable Sub Init() Handles Me.Loaded
        If _HorizonMode Then
            If IsLoad Then ExitSelectPage()
            IsLoad = True
            PanBack.ScrollToHome()
            TextSelectName.ValidateRules = New ObjectModel.Collection(Of Validate) From {New ValidateNullOrWhiteSpace, New ValidateLength(1, 70)}
            TextSelectName.Validate()
            Return
        End If
        If IsLoad Then
            IsSelectNameEdited = False
            ExitSelectPage()
            If DlClientListLoader.State = LoadState.Finished Then TrySelectWaitingVersion()
        End If
        IsLoad = True
        PanBack.ScrollToHome()
        DlOptiFineListLoader.Start()
        DlLiteLoaderListLoader.Start()
        DlFabricListLoader.Start()
        DlQuiltListLoader.Start()
        DlLegacyFabricListLoader.Start()
        DlCleanroomListLoader.Start()
        DlNeoForgeListLoader.Start()

        '重载预览
        TextSelectName.ValidateRules = New ObjectModel.Collection(Of Validate) From {New ValidateFolderName(McFolderSelected & "versions")}
        TextSelectName.Validate()
        ReloadSelected()
    End Sub

#Region "页面切换"

    '页面切换动画
    Public IsInSelectPage As Boolean = False

    ''' <summary>
    ''' 选择页面 UI 初始化。
    ''' </summary>
    Public Sub PrepareSelectPage()
        IsInSelectPage = True
        PanInner.Margin = New Thickness(25, 10, 25, 40)
        PanSelect.Visibility = Visibility.Visible
        PanSelect.IsHitTestVisible = True
        PanMinecraft.IsHitTestVisible = False
        PanBack.IsHitTestVisible = False
        PanBack.ScrollToHome()

        DisabledPageAnimControls.Remove(BtnStart)
        BtnStart.Show = True
        For Each Card In {CardOptiFine, CardLiteLoader, CardForge, CardNeoForge, CardFabric, CardQuilt, CardLegacyFabric, CardCleanroom, CardFabricApi, CardOptiFabric}
            Card.IsSwapped = True
        Next

        '如果在选择页面按了刷新键，选择页的东西可能会由于动画被隐藏，但不会由于加载结束而再次显示，因此这里需要手动恢复
        For Each Control In GetAllAnimControls(PanSelect)
            Control.Opacity = 1
            If Control.RenderTransform Is Nothing OrElse TypeOf Control.RenderTransform Is TranslateTransform Then
                Control.RenderTransform = New TranslateTransform
            End If
        Next
    End Sub

    Private Sub EnterSelectPage()
        If IsInSelectPage Then Return
        AutoSelectedFabricApi = False
        AutoSelectedOptiFabric = False
        PrepareSelectPage()

        '启动 Forge 加载
        If McVersion.IsStandardFormat(VanillaName) Then
            Dim ForgeLoader = New LoaderTask(Of String, List(Of DlForgeVersionEntry))("DlForgeVersion " & VanillaName, AddressOf DlForgeVersionMain)
            LoadForge.State = ForgeLoader
            ForgeLoader.Start(VanillaName)
        End If

        '启动 Fabric API、OptiFabric 加载
        DlFabricApiLoader.Start()
        DlOptiFabricLoader.Start()

        AniStart({
            AaOpacity(PanMinecraft, -PanMinecraft.Opacity, 70, 10),
            AaTranslateX(PanMinecraft, -50 - CType(PanMinecraft.RenderTransform, TranslateTransform).X, 90, 10),
            AaCode(
            Sub()
                PanBack.ScrollToHome()
                ReloadComponentLists()
                PanMinecraft.Visibility = Visibility.Collapsed
            End Sub, After:=True),
            AaOpacity(PanSelect, 1 - PanSelect.Opacity, 70, 100),
            AaTranslateX(PanSelect, -CType(PanSelect.RenderTransform, TranslateTransform).X, 160, 100, Ease:=New AniEaseOutFluent(AniEasePower.ExtraStrong)),
            AaCode(Sub() PanBack.IsHitTestVisible = True,, True)
        }, "FrmDownloadInstall SelectPageSwitch", True)
    End Sub

    Public Sub ReloadComponentLists()
        TextSelectName.Validate()
        OptiFine_Loaded()
        LiteLoader_Loaded()
        Forge_Loaded()
        NeoForge_Loaded()
        Fabric_Loaded()
        Quilt_Loaded()
        LegacyFabric_Loaded()
        Cleanroom_Loaded()
        FabricApi_Loaded()
        OptiFabric_Loaded()
        ReloadSelected()
    End Sub

    Public Sub ExitSelectPage() Handles BtnBack.Click
        If Not IsInSelectPage Then Return
        IsInSelectPage = False

        PanInner.Margin = New Thickness(25, 10, 25, 25)

        DisabledPageAnimControls.Add(BtnStart)
        BtnStart.Show = False
        ClearSelected() '清除已选择项
        PanMinecraft.Visibility = Visibility.Visible
        PanSelect.IsHitTestVisible = False
        PanMinecraft.IsHitTestVisible = True
        PanBack.IsHitTestVisible = False
        PanBack.ScrollToHome()

        AniStart({
            AaOpacity(PanSelect, -PanSelect.Opacity, 70, 10),
            AaTranslateX(PanSelect, 50 - CType(PanSelect.RenderTransform, TranslateTransform).X, 90, 10),
            AaCode(Sub() PanBack.ScrollToHome(), After:=True),
            AaOpacity(PanMinecraft, 1 - PanMinecraft.Opacity, 70, 100),
            AaTranslateX(PanMinecraft, -CType(PanMinecraft.RenderTransform, TranslateTransform).X, 160, 100, Ease:=New AniEaseOutFluent(AniEasePower.ExtraStrong)),
            AaCode(
            Sub()
                PanSelect.Visibility = Visibility.Collapsed
                PanBack.IsHitTestVisible = True
            End Sub,, True)
        }, "FrmDownloadInstall SelectPageSwitch")
    End Sub
    Public Overridable Sub MinecraftSelected(sender As MyListItem, e As MouseButtonEventArgs)
        VanillaName = sender.Title
        VanillaData = sender.Tag
        VanillaIcon = sender.Logo
        LabMinecraftVersion.Text = VanillaName
        EnterSelectPage()
    End Sub

#End Region

#Region "选择"

    'Minecraft
    Public VanillaName As String
    Public VanillaData As JObject
    Public VanillaIcon As String
    Private ReadOnly Property VanillaDrop As Integer
        Get
            Return McVersion.VersionToDrop(VanillaName)
        End Get
    End Property

    '附加组件
    Public SelectedOptiFine As DlOptiFineListEntry = Nothing
    Public SelectedLiteLoader As DlLiteLoaderListEntry = Nothing
    Public SelectedForge As DlForgeVersionEntry = Nothing
    Public SelectedNeoForge As DlNeoForgeListEntry = Nothing
    Public SelectedFabric As String = Nothing
    Public SelectedQuilt As String = Nothing
    Public SelectedLegacyFabric As String = Nothing
    Public SelectedCleanroom As DlCleanroomListEntry = Nothing
    Public SelectedFabricApi As ResourceVersion = Nothing
    Public SelectedOptiFabric As ResourceVersion = Nothing

    ''' <summary>
    ''' 重载已选择的项目的显示。
    ''' </summary>
    Public Overridable Sub ReloadSelected() Handles CardOptiFine.Swap, LoadOptiFine.StateChanged, CardForge.Swap, LoadForge.StateChanged, CardNeoForge.Swap, LoadNeoForge.StateChanged, CardFabric.Swap, LoadFabric.StateChanged, CardQuilt.Swap, LoadQuilt.StateChanged, CardLegacyFabric.Swap, LoadLegacyFabric.StateChanged, CardCleanroom.Swap, LoadCleanroom.StateChanged, CardFabricApi.Swap, LoadFabricApi.StateChanged, CardOptiFabric.Swap, LoadOptiFabric.StateChanged, CardLiteLoader.Swap, LoadLiteLoader.StateChanged
        Static Ongoing As Boolean = False '#3742 中，LoadOptiFineGetError 会初始化 LoadOptiFine，触发事件 LoadOptiFine.StateChanged，导致再次调用 SelectReload
        If VanillaName Is Nothing OrElse Ongoing Then Return
        Ongoing = True
        If _HorizonMode Then
            SelectNameUpdate()
            ImgLogo.Source = GetSelectLogo()
            ImgMinecraft.Source = VanillaIcon
            LabMinecraftVersion.Text = VanillaName
            CardMinecraft.Visibility = Visibility.Visible
            For Each HiddenCard In {CardOptiFine, CardLiteLoader, CardForge, CardNeoForge, CardFabric, CardQuilt, CardLegacyFabric, CardCleanroom, CardFabricApi, CardOptiFabric}
                HiddenCard.Visibility = Visibility.Collapsed
            Next
            For Each HiddenHint In {HintFabricAPI, HintOptiFabric, HintOptiFabricOld, HintModOptiFine}
                HiddenHint.Visibility = Visibility.Collapsed
            Next
            Ongoing = False
            Return
        End If
        '主预览
        SelectNameUpdate()
        ImgLogo.Source = GetSelectLogo()
        ImgMinecraft.Source = VanillaIcon
        'OptiFine
        Dim OptiFineError As String = LoadOptiFineGetError()
        CardOptiFine.MainSwap.Visibility = If(OptiFineError Is Nothing, Visibility.Visible, Visibility.Collapsed)
        If OptiFineError IsNot Nothing Then CardOptiFine.IsSwapped = True '例如在同时展开卡片时选择了不兼容项则强制折叠
        SetPanelVisibility(PanOptiFineInfo, CardOptiFine.IsSwapped)
        If SelectedOptiFine Is Nothing Then
            BtnOptiFineClear.Visibility = Visibility.Collapsed
            ImgOptiFine.Visibility = Visibility.Collapsed
            LabOptiFine.Text = If(OptiFineError, "可以添加")
            LabOptiFine.Foreground = ColorGray4
        Else
            BtnOptiFineClear.Visibility = Visibility.Visible
            ImgOptiFine.Visibility = Visibility.Visible
            LabOptiFine.Text = SelectedOptiFine.DisplayName.Replace(VanillaName & " ", "")
            LabOptiFine.Foreground = ColorGray1
        End If
        'LiteLoader
        If VanillaDrop >= 130 Then
            CardLiteLoader.Visibility = Visibility.Collapsed
        Else
            CardLiteLoader.Visibility = Visibility.Visible
            Dim LiteLoaderError As String = LoadLiteLoaderGetError()
            CardLiteLoader.MainSwap.Visibility = If(LiteLoaderError Is Nothing, Visibility.Visible, Visibility.Collapsed)
            If LiteLoaderError IsNot Nothing Then CardLiteLoader.IsSwapped = True '例如在同时展开卡片时选择了不兼容项则强制折叠
            SetPanelVisibility(PanLiteLoaderInfo, CardLiteLoader.IsSwapped)
            If SelectedLiteLoader Is Nothing Then
                BtnLiteLoaderClear.Visibility = Visibility.Collapsed
                ImgLiteLoader.Visibility = Visibility.Collapsed
                LabLiteLoader.Text = If(LiteLoaderError, "可以添加")
                LabLiteLoader.Foreground = ColorGray4
            Else
                BtnLiteLoaderClear.Visibility = Visibility.Visible
                ImgLiteLoader.Visibility = Visibility.Visible
                LabLiteLoader.Text = SelectedLiteLoader.Inherit
                LabLiteLoader.Foreground = ColorGray1
            End If
        End If
        'Forge
        If Not McVersion.IsStandardFormat(VanillaName) Then
            CardForge.Visibility = Visibility.Collapsed
        Else
            CardForge.Visibility = Visibility.Visible
            Dim ForgeError As String = LoadForgeGetError()
            CardForge.MainSwap.Visibility = If(ForgeError Is Nothing, Visibility.Visible, Visibility.Collapsed)
            If ForgeError IsNot Nothing Then CardForge.IsSwapped = True
            SetPanelVisibility(PanForgeInfo, CardForge.IsSwapped)
            If SelectedForge Is Nothing Then
                BtnForgeClear.Visibility = Visibility.Collapsed
                ImgForge.Visibility = Visibility.Collapsed
                LabForge.Text = If(ForgeError, "可以添加")
                LabForge.Foreground = ColorGray4
            Else
                BtnForgeClear.Visibility = Visibility.Visible
                ImgForge.Visibility = Visibility.Visible
                LabForge.Text = SelectedForge.VersionName
                LabForge.Foreground = ColorGray1
            End If
        End If
        'NeoForge
        If VanillaData("releaseTime").ToObject(Of Date) < New Date(2023, 6, 11) Then '匹配 1.20.1+ 与一些愚人节版本
            CardNeoForge.Visibility = Visibility.Collapsed
        Else
            CardNeoForge.Visibility = Visibility.Visible
            Dim NeoForgeError As String = LoadNeoForgeGetError()
            CardNeoForge.MainSwap.Visibility = If(NeoForgeError Is Nothing, Visibility.Visible, Visibility.Collapsed)
            If NeoForgeError IsNot Nothing Then CardNeoForge.IsSwapped = True
            SetPanelVisibility(PanNeoForgeInfo, CardNeoForge.IsSwapped)
            If SelectedNeoForge Is Nothing Then
                BtnNeoForgeClear.Visibility = Visibility.Collapsed
                ImgNeoForge.Visibility = Visibility.Collapsed
                LabNeoForge.Text = If(NeoForgeError, "可以添加")
                LabNeoForge.Foreground = ColorGray4
            Else
                BtnNeoForgeClear.Visibility = Visibility.Visible
                ImgNeoForge.Visibility = Visibility.Visible
                LabNeoForge.Text = SelectedNeoForge.VersionName
                LabNeoForge.Foreground = ColorGray1
            End If
        End If
        'Fabric
        If VanillaDrop <= 130 Then
            CardFabric.Visibility = Visibility.Collapsed
        Else
            CardFabric.Visibility = Visibility.Visible
            Dim FabricError As String = LoadFabricGetError()
            CardFabric.MainSwap.Visibility = If(FabricError Is Nothing, Visibility.Visible, Visibility.Collapsed)
            If FabricError IsNot Nothing Then CardFabric.IsSwapped = True
            SetPanelVisibility(PanFabricInfo, CardFabric.IsSwapped)
            If SelectedFabric Is Nothing Then
                BtnFabricClear.Visibility = Visibility.Collapsed
                ImgFabric.Visibility = Visibility.Collapsed
                LabFabric.Text = If(FabricError, "可以添加")
                LabFabric.Foreground = ColorGray4
            Else
                BtnFabricClear.Visibility = Visibility.Visible
                ImgFabric.Visibility = Visibility.Visible
                LabFabric.Text = SelectedFabric.Replace("+build", "")
                LabFabric.Foreground = ColorGray1
            End If
        End If
        'Quilt
        CardQuilt.Visibility = Visibility.Visible
        Dim QuiltError As String = LoadQuiltGetError()
        CardQuilt.MainSwap.Visibility = If(QuiltError Is Nothing, Visibility.Visible, Visibility.Collapsed)
        If QuiltError IsNot Nothing Then CardQuilt.IsSwapped = True
        SetPanelVisibility(PanQuiltInfo, CardQuilt.IsSwapped)
        If SelectedQuilt Is Nothing Then
            BtnQuiltClear.Visibility = Visibility.Collapsed
            ImgQuilt.Visibility = Visibility.Collapsed
            LabQuilt.Text = If(QuiltError, "可以添加")
            LabQuilt.Foreground = ColorGray4
        Else
            BtnQuiltClear.Visibility = Visibility.Visible
            ImgQuilt.Visibility = Visibility.Visible
            LabQuilt.Text = SelectedQuilt
            LabQuilt.Foreground = ColorGray1
        End If
        'LegacyFabric
        CardLegacyFabric.Visibility = Visibility.Visible
        Dim LegacyFabricError As String = LoadLegacyFabricGetError()
        CardLegacyFabric.MainSwap.Visibility = If(LegacyFabricError Is Nothing, Visibility.Visible, Visibility.Collapsed)
        If LegacyFabricError IsNot Nothing Then CardLegacyFabric.IsSwapped = True
        SetPanelVisibility(PanLegacyFabricInfo, CardLegacyFabric.IsSwapped)
        If SelectedLegacyFabric Is Nothing Then
            BtnLegacyFabricClear.Visibility = Visibility.Collapsed
            ImgLegacyFabric.Visibility = Visibility.Collapsed
            LabLegacyFabric.Text = If(LegacyFabricError, "可以添加")
            LabLegacyFabric.Foreground = ColorGray4
        Else
            BtnLegacyFabricClear.Visibility = Visibility.Visible
            ImgLegacyFabric.Visibility = Visibility.Visible
            LabLegacyFabric.Text = SelectedLegacyFabric
            LabLegacyFabric.Foreground = ColorGray1
        End If
        'Cleanroom
        CardCleanroom.Visibility = Visibility.Visible
        Dim CleanroomError As String = LoadCleanroomGetError()
        CardCleanroom.MainSwap.Visibility = If(CleanroomError Is Nothing, Visibility.Visible, Visibility.Collapsed)
        If CleanroomError IsNot Nothing Then CardCleanroom.IsSwapped = True
        SetPanelVisibility(PanCleanroomInfo, CardCleanroom.IsSwapped)
        If SelectedCleanroom Is Nothing Then
            BtnCleanroomClear.Visibility = Visibility.Collapsed
            ImgCleanroom.Visibility = Visibility.Collapsed
            LabCleanroom.Text = If(CleanroomError, "可以添加")
            LabCleanroom.Foreground = ColorGray4
        Else
            BtnCleanroomClear.Visibility = Visibility.Visible
            ImgCleanroom.Visibility = Visibility.Visible
            LabCleanroom.Text = SelectedCleanroom.VersionName
            LabCleanroom.Foreground = ColorGray1
        End If
        'FabricApi
        If SelectedFabric Is Nothing Then
            CardFabricApi.Visibility = Visibility.Collapsed
        Else
            CardFabricApi.Visibility = Visibility.Visible
            Dim FabricApiError As String = LoadFabricApiGetError()
            CardFabricApi.MainSwap.Visibility = If(FabricApiError Is Nothing, Visibility.Visible, Visibility.Collapsed)
            If FabricApiError IsNot Nothing OrElse SelectedFabric Is Nothing Then CardFabricApi.IsSwapped = True
            SetPanelVisibility(PanFabricApiInfo, CardFabricApi.IsSwapped)
            If SelectedFabricApi Is Nothing Then
                BtnFabricApiClear.Visibility = Visibility.Collapsed
                ImgFabricApi.Visibility = Visibility.Collapsed
                LabFabricApi.Text = If(FabricApiError, "可以添加")
                LabFabricApi.Foreground = ColorGray4
            Else
                BtnFabricApiClear.Visibility = Visibility.Visible
                ImgFabricApi.Visibility = Visibility.Visible
                LabFabricApi.Text = SelectedFabricApi.Display.Split("]")(1).Replace("Fabric API ", "").Replace(" build ", ".").Split("+").First.Trim
                LabFabricApi.Foreground = ColorGray1
            End If
        End If
        'OptiFabric
        If SelectedFabric Is Nothing OrElse SelectedOptiFine Is Nothing Then
            CardOptiFabric.Visibility = Visibility.Collapsed
        Else
            CardOptiFabric.Visibility = Visibility.Visible
            Dim OptiFabricError As String = LoadOptiFabricGetError()
            CardOptiFabric.MainSwap.Visibility = If(OptiFabricError Is Nothing, Visibility.Visible, Visibility.Collapsed)
            If OptiFabricError IsNot Nothing OrElse SelectedFabric Is Nothing Then CardOptiFabric.IsSwapped = True
            SetPanelVisibility(PanOptiFabricInfo, CardOptiFabric.IsSwapped)
            If SelectedOptiFabric Is Nothing Then
                BtnOptiFabricClear.Visibility = Visibility.Collapsed
                ImgOptiFabric.Visibility = Visibility.Collapsed
                LabOptiFabric.Text = If(OptiFabricError, "可以添加")
                LabOptiFabric.Foreground = ColorGray4
            Else
                BtnOptiFabricClear.Visibility = Visibility.Visible
                ImgOptiFabric.Visibility = Visibility.Visible
                LabOptiFabric.Text = SelectedOptiFabric.Display.Lower.Replace("optifabric-", "").Replace(".jar", "").Trim.TrimStart("v")
                LabOptiFabric.Foreground = ColorGray1
            End If
        End If
        '主警告
        If SelectedFabric IsNot Nothing AndAlso SelectedFabricApi Is Nothing Then
            HintFabricAPI.Visibility = Visibility.Visible
        Else
            HintFabricAPI.Visibility = Visibility.Collapsed
        End If
        If SelectedFabric IsNot Nothing AndAlso SelectedOptiFine IsNot Nothing AndAlso SelectedOptiFabric Is Nothing Then
            If VanillaDrop >= 140 AndAlso VanillaDrop <= 150 Then
                HintOptiFabric.Visibility = Visibility.Collapsed
                HintOptiFabricOld.Visibility = Visibility.Visible
            Else
                HintOptiFabric.Visibility = Visibility.Visible
                HintOptiFabricOld.Visibility = Visibility.Collapsed
            End If
        Else
            HintOptiFabric.Visibility = Visibility.Collapsed
            HintOptiFabricOld.Visibility = Visibility.Collapsed
        End If
        If VanillaDrop >= 160 AndAlso SelectedOptiFine IsNot Nothing AndAlso
           (SelectedForge IsNot Nothing OrElse SelectedFabric IsNot Nothing) Then
            HintModOptiFine.Visibility = Visibility.Visible
        Else
            HintModOptiFine.Visibility = Visibility.Collapsed
        End If
        '结束
        Ongoing = False
    End Sub
    ''' <summary>
    ''' 清空已选择的项目。
    ''' </summary>
    Public Sub ClearSelected()
        VanillaName = Nothing
        VanillaData = Nothing
        VanillaIcon = Nothing
        SelectedOptiFine = Nothing
        SelectedLiteLoader = Nothing
        SelectedForge = Nothing
        SelectedNeoForge = Nothing
        SelectedFabric = Nothing
        SelectedQuilt = Nothing
        SelectedLegacyFabric = Nothing
        SelectedCleanroom = Nothing
        SelectedFabricApi = Nothing
        SelectedOptiFabric = Nothing
        For Each ClearButton In {BtnOptiFineClear, BtnLiteLoaderClear, BtnForgeClear, BtnNeoForgeClear,
                                 BtnFabricClear, BtnQuiltClear, BtnLegacyFabricClear, BtnCleanroomClear, BtnFabricApiClear, BtnOptiFabricClear}
            ClearButton.Visibility = Visibility.Collapsed
        Next
    End Sub
    '信息栏动画
    Private Sub SetPanelVisibility(Panel As Grid, IsVisible As Boolean)
        If Panel.Tag = IsVisible.ToString Then Return
        Panel.Tag = IsVisible.ToString
        If IsVisible Then
            AniStart({
                AaTranslateY(Panel, -CType(Panel.RenderTransform, TranslateTransform).Y, 150, Ease:=New AniEaseOutFluent),
                AaOpacity(Panel, 1 - Panel.Opacity, 60)
            }, "PageDownloadInstall Visibility " & Panel.Name)
        Else
            AniStart({
                AaTranslateY(Panel, 6 - CType(Panel.RenderTransform, TranslateTransform).Y, 60),
                AaOpacity(Panel, -Panel.Opacity, 60)
            }, "PageDownloadInstall Visibility " & Panel.Name)
        End If
    End Sub

    ''' <summary>
    ''' 获取版本图标。
    ''' </summary>
    Public Overridable Function GetSelectLogo() As String
        If _HorizonMode Then Return HorizonIntegration.HorizonLogo
        If SelectedFabric IsNot Nothing Then
            Return "pack://application:,,,/images/Blocks/Fabric.png"
        ElseIf SelectedForge IsNot Nothing Then
            Return "pack://application:,,,/images/Blocks/Anvil.png"
        ElseIf SelectedNeoForge IsNot Nothing Then
            Return "pack://application:,,,/images/Blocks/NeoForge.png"
        ElseIf SelectedLiteLoader IsNot Nothing Then
            Return "pack://application:,,,/images/Blocks/Egg.png"
        ElseIf SelectedOptiFine IsNot Nothing Then
            Return "pack://application:,,,/images/Blocks/GrassPath.png"
        Else
            Return VanillaIcon
        End If
    End Function

    '版本名处理
    ''' <summary>
    ''' 获取默认版本名。
    ''' </summary>
    Public Function GetSelectName() As String
        If _HorizonMode Then
            If _HorizonRelease Is Nothing Then Return ""
            Return HorizonIntegration.Store.SuggestInstanceName(_HorizonRelease)
        End If
        Dim Name As String = VanillaName
        If SelectedFabric IsNot Nothing Then Name += "-Fabric " & SelectedFabric.BeforeFirst("+")
        If SelectedForge IsNot Nothing Then Name += "-Forge_" & SelectedForge.VersionName
        If SelectedNeoForge IsNot Nothing Then Name += "-NeoForge_" & SelectedNeoForge.VersionName.BeforeFirst("+")
        If SelectedLiteLoader IsNot Nothing Then Name += "-LiteLoader"
        If SelectedOptiFine IsNot Nothing Then Name += "-OptiFine_" & SelectedOptiFine.DisplayName.Replace(VanillaName & " ", "").Replace(" ", "_")
        Return Name
    End Function
    Public IsSelectNameEdited As Boolean = False
    Private Sub SelectNameUpdate()
        If IsSelectNameEdited Then Return
        TextSelectName.Text = GetSelectName()
        IsSelectNameEdited = False
    End Sub
    Private Sub TextSelectName_TextChanged(sender As Object, e As TextChangedEventArgs) Handles TextSelectName.TextChanged
        IsSelectNameEdited = True
    End Sub
    Private Sub TextSelectName_ValidateChanged(sender As Object, e As EventArgs) Handles TextSelectName.ValidateChanged
        BtnStart.IsEnabled = TextSelectName.IsValidated
        HintSelectName.Text = TextSelectName.ValidateResult
        HintSelectName.Visibility = If(TextSelectName.IsValidated, Visibility.Collapsed, Visibility.Visible)
    End Sub

#End Region

#Region "加载器"
    Public MinecraftVersions As JArray
    Private Sub LoadMinecraft_OnFinish()
        MinecraftVersions = CType(DlClientListLoader.Output.Value("versions").DeepClone(), JArray)
        ShowMinecraftVersionList()
        TrySelectWaitingVersion() '自动选择版本
    End Sub

    Private Sub LoadHorizon_OnFinish()
        HorizonReleases.Clear()
        If HorizonReleaseLoader.Output IsNot Nothing Then HorizonReleases.AddRange(HorizonReleaseLoader.Output)
        ShowHorizonVersionList()
    End Sub

    Private Function HorizonVersionItem(Release As HorizonStore.ReleaseInfo, Instances As ILookup(Of String, HorizonStore.InstalledBuild)) As MyVirtualizingElement(Of MyListItem)
        Return New MyVirtualizingElement(Of MyListItem)(
            Function()
                Dim Matches = Instances(Release.Tag)
                Dim Installed = Matches.FirstOrDefault(Function(Build) String.Equals(Build.Tag, Release.Tag, StringComparison.OrdinalIgnoreCase))
                If Installed Is Nothing Then Installed = Matches.FirstOrDefault()
                Dim Info = "Minecraft " & Release.MinecraftVersion & " · " & Math.Round(Release.Size / 1048576, 1) & " MB"
                If Release.Archived Then
                    Info = "Minecraft " & Release.MinecraftVersion & " · " &
                        PageDownloadSkin.L(If(Release.CanInstall, "可从本地缓存安装", "暂无 Windows 下载"))
                End If
                If Installed IsNot Nothing Then Info = PageDownloadSkin.L("已安装") & If(Matches.Count() > 1, " (" & Matches.Count() & ")", "") & " · " & Info
                Dim Item As New MyListItem With {
                    .Logo = HorizonIntegration.HorizonLogo, .SnapsToDevicePixels = True, .Title = Release.Title,
                    .Info = Info, .Height = 46, .Type = MyListItem.CheckType.Clickable, .Tag = Release
                }
                If Release.CanInstall Then
                    AddHandler Item.Click, Sub(Sender, Args) HorizonSelected(Item, Args)
                Else
                    Item.Type = MyListItem.CheckType.None
                    Item.Opacity = 0.65
                End If
                If Installed IsNot Nothing Then
                    Item.MinPaddingRight = 55
                    Dim DeleteButton As New MyIconButton With {
                        .Logo = Logo.IconButtonDelete, .ToolTip = PageDownloadSkin.L("删除版本"), .LogoScale = 1.0
                    }
                    AddHandler DeleteButton.Click, Sub() DeleteInstalledHorizonRelease(Installed)
                    Item.Buttons = {DeleteButton}
                End If
                Return Item
            End Function) With {.Height = 46}
    End Function

    Private Sub DeleteInstalledHorizonRelease(Installed As HorizonStore.InstalledBuild)
        Dim Caption = PageDownloadSkin.L("确定要删除此 Horizon 版本吗？") & vbCrLf & Installed.Name & vbCrLf &
            PageDownloadSkin.L("版本文件和已准备的资源会被删除，存档与 Horizon Mod 会保留。")
        If MyMsgBox(Caption, PageDownloadSkin.L("删除 Horizon 版本"), PageDownloadSkin.L("删除"),
                    PageDownloadSkin.L("取消"), IsWarn:=True) <> 1 Then Return
        Try
            HorizonIntegration.DeleteBuild(Installed.Tag)
            Hint(PageDownloadSkin.L("Horizon 版本已删除。"), HintType.Green)
            If _HorizonRelease IsNot Nothing AndAlso String.Equals(_HorizonRelease.Tag, Installed.Tag, StringComparison.OrdinalIgnoreCase) Then
                _HorizonRelease = Nothing
                If IsInSelectPage Then ExitSelectPage()
            End If
            HorizonReleaseLoader.Start(True, IsForceRestart:=True)
            FrmLaunchLeft?.RefreshButtonsUI()
        Catch ex As Exception
            Logger.Error(ex, "删除 Horizon 版本失败")
            Hint(PageDownloadSkin.L("删除 Horizon 版本失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub ShowHorizonVersionList()
        ExitSelectPage()
        Try
            PanMinecraft.Children.Clear()
            If HorizonReleases.Count = 0 Then
                PanMinecraft.Children.Add(New MyHint With {.Text = "当前没有可用的 Horizon 版本。", .Theme = MyHint.Themes.Yellow, .Margin = New Thickness(0, 15, 0, 15)})
                Return
            End If
            Dim InstalledByRelease = HorizonIntegration.Store.GetInstalledBuilds().
                ToLookup(Function(Build) Build.BuildTag, StringComparer.OrdinalIgnoreCase)
            Dim LatestCard As New MyCard With {.Title = "最新版本", .Margin = New Thickness(0, 15, 0, 15)}
            Dim LatestStack As New StackPanel With {.Margin = New Thickness(20, MyCard.SwapedHeight, 18, 0), .VerticalAlignment = VerticalAlignment.Top, .RenderTransform = New TranslateTransform(0, 0)}
            LatestCard.Children.Add(LatestStack)
            LatestCard.SwapControl = LatestStack
            LatestCard.SetContentBuilder({HorizonReleases(0)}, Function(Release) HorizonVersionItem(Release, InstalledByRelease))
            LatestCard.BuildContent()
            PanMinecraft.Children.Add(LatestCard)
            If HorizonReleases.Count > 1 Then
                Dim OthersCard As New MyCard With {.Title = "其他 Horizon 版本", .Margin = New Thickness(0, 0, 0, 15)}
                Dim OthersStack As New StackPanel With {.Margin = New Thickness(20, MyCard.SwapedHeight, 18, 0), .VerticalAlignment = VerticalAlignment.Top, .RenderTransform = New TranslateTransform(0, 0)}
                OthersCard.Children.Add(OthersStack)
                OthersCard.SwapControl = OthersStack
                OthersCard.SetContentBuilder(HorizonReleases.Skip(1).ToList(), Function(Release) HorizonVersionItem(Release, InstalledByRelease))
                OthersCard.BuildContent()
                PanMinecraft.Children.Add(OthersCard)
            End If
        Catch ex As Exception
            Logger.Error(ex, "可视化 Horizon 版本列表出错")
        End Try
    End Sub

    Private Sub HorizonSelected(sender As MyListItem, e As MouseButtonEventArgs)
        Dim selected = TryCast(sender.Tag, HorizonStore.ReleaseInfo)
        If selected Is Nothing OrElse Not selected.CanInstall OrElse _HorizonInstalling Then Return
        _HorizonRelease = selected
        PopulateHorizonGames()
        VanillaName = _HorizonRelease.Title
        VanillaData = Nothing
        VanillaIcon = HorizonIntegration.HorizonLogo
        LabMinecraftVersion.Text = _HorizonRelease.Title
        EnterHorizonSelectPage()
    End Sub

    Private Sub PopulateHorizonGames()
        CardHorizonGame.IsSwapped = True
        PanHorizonGames.Children.Clear()
        For Each targets In HorizonReleases.Where(Function(build) build.CanInstall).OrderBy(Function(build) build.Archived).GroupBy(Function(build) build.MinecraftVersion)
            ' Keep the chosen nightly when switching back. Other versions default to their newest build.
            Dim target = If(targets.Key = _HorizonRelease.MinecraftVersion, _HorizonRelease, targets.First())
            Dim item As New MyListItem With {
                .Title = target.MinecraftVersion, .Info = target.Title, .Tag = target,
                .Type = MyListItem.CheckType.Clickable, .Height = 46, .Logo = HorizonIntegration.HorizonLogo
            }
            AddHandler item.Click, AddressOf HorizonGameSelected
            PanHorizonGames.Children.Add(item)
        Next
        CardHorizonGame.Visibility = Visibility.Visible
        RefreshHorizonGameHeader()
    End Sub

    Private Sub RefreshHorizonGameHeader() Handles CardHorizonGame.Swap
        If _HorizonRelease Is Nothing Then Return
        LabHorizonGame.Text = _HorizonRelease.MinecraftVersion
        BtnStart.Text = PageDownloadSkin.L(If(_HorizonRelease.Archived, "从本地安装", "开始下载"))
        SetPanelVisibility(PanHorizonGameInfo, CardHorizonGame.IsSwapped)
    End Sub

    Private Sub HorizonGameSelected(sender As Object, e As MouseButtonEventArgs)
        If _HorizonInstalling Then Return
        _HorizonRelease = DirectCast(DirectCast(sender, MyListItem).Tag, HorizonStore.ReleaseInfo)
        VanillaName = _HorizonRelease.Title
        CardHorizonGame.IsSwapped = True
        RefreshHorizonGameHeader()
        ReloadSelected()
    End Sub

    Private Sub EnterHorizonSelectPage()
        If _HorizonRelease Is Nothing Then Return
        AutoSelectedFabricApi = False
        AutoSelectedOptiFabric = False
        PrepareSelectPage()
        RefreshHorizonGameHeader()
        TextSelectName.Text = HorizonIntegration.Store.SuggestInstanceName(_HorizonRelease)
        PanMinecraftInfo.Margin = New Thickness(100, 11, 35, 0)
        IsSelectNameEdited = False
        ReloadSelected()
        AniStart({
            AaOpacity(PanMinecraft, -PanMinecraft.Opacity, 70, 10),
            AaTranslateX(PanMinecraft, -50 - CType(PanMinecraft.RenderTransform, TranslateTransform).X, 90, 10),
            AaCode(Sub()
                       PanBack.ScrollToHome()
                       PanMinecraft.Visibility = Visibility.Collapsed
                   End Sub, After:=True),
            AaOpacity(PanSelect, 1 - PanSelect.Opacity, 70, 100),
            AaTranslateX(PanSelect, -CType(PanSelect.RenderTransform, TranslateTransform).X, 160, 100, Ease:=New AniEaseOutFluent(AniEasePower.ExtraStrong)),
            AaCode(Sub() PanBack.IsHitTestVisible = True,, True)
        }, "FrmDownloadInstall SelectPageSwitch", True)
    End Sub

    '结果数据化
    Public Overridable Sub ShowMinecraftVersionList()
        ExitSelectPage() '返回
        Try
            Dim Dict As New Dictionary(Of String, List(Of JObject)) From {
                {"正式版", New List(Of JObject)}, {"预览版", New List(Of JObject)}, {"远古版", New List(Of JObject)}, {"愚人节版", New List(Of JObject)}
            }
            For Each Version As JObject In MinecraftVersions
                '确定分类
                Dim Type As String = Version("type")
                Select Case Type
                    Case "release"
                        Type = "正式版"
                    Case "snapshot"
                        Type = "预览版"
                        'Mojang 误分类
                        If Version("id").ToString.StartsWithF("1.") AndAlso
                            Not Version("id").ToString.Lower.Contains("combat") AndAlso
                            Not Version("id").ToString.Lower.Contains("rc") AndAlso
                            Not Version("id").ToString.Lower.Contains("experimental") AndAlso
                            Not Version("id").ToString.Lower.Contains("pre") Then
                            Type = "正式版"
                            Version("type") = "release"
                        End If
                        '愚人节版本
                        Select Case Version("id").ToString.Lower
                            Case "20w14infinite", "20w14∞"
                                Type = "愚人节版"
                                Version("id") = "20w14∞"
                                Version("type") = "special"
                                Version.Add("lore", GetMcFoolName(Version("id")))
                            Case "3d shareware v1.34", "1.rv-pre1", "15w14a", "2.0", "22w13oneblockatatime", "23w13a_or_b", "24w14potato", "25w14craftmine", "26w14a"
                                Type = "愚人节版"
                                Version("type") = "special"
                                Version.Add("lore", GetMcFoolName(Version("id")))
                            Case Else '4/1 自动视作愚人节版
                                Dim ReleaseDate = Version("releaseTime").Value(Of Date).ToUniversalTime().AddHours(2)
                                If ReleaseDate.Month = 4 AndAlso ReleaseDate.Day = 1 Then
                                    Type = "愚人节版"
                                    Version("type") = "special"
                                End If
                        End Select
                    Case "special"
                        '已被处理的愚人节版
                        Type = "愚人节版"
                    Case Else
                        Type = "远古版"
                End Select
                '加入辞典
                Dict(Type).Add(Version)
            Next
            '排序
            For Each Pair In Dict.ToList
                Dict(Pair.Key) = Pair.Value.OrderByDescending(Function(j) j("releaseTime").Value(Of Date)).ToList
            Next
            '清空当前
            PanMinecraft.Children.Clear()
            '添加最新版本
            Dim CardInfo As New MyCard With {.Title = "最新版本", .Margin = New Thickness(0, 15, 0, 15)}
            Dim PinnedVersions As New List(Of JObject)
            Dim Release As JObject = Dict("正式版")(0).DeepClone()
            Release("lore") = "最新正式版，发布于 " & Release("releaseTime").Value(Of Date).ToString("yyyy'/'MM'/'dd HH':'mm")
            PinnedVersions.Add(Release)
            If Dict("正式版")(0)("releaseTime").Value(Of Date) < Dict("预览版")(0)("releaseTime").Value(Of Date) Then
                Dim Snapshot As JObject = Dict("预览版")(0).DeepClone()
                Snapshot("lore") = "最新预览版，发布于 " & Snapshot("releaseTime").Value(Of Date).ToString("yyyy'/'MM'/'dd HH':'mm")
                PinnedVersions.Add(Snapshot)
            End If
            Dim PanInfo As New StackPanel With {.Margin = New Thickness(20, MyCard.SwapedHeight, 18, 0), .VerticalAlignment = VerticalAlignment.Top, .RenderTransform = New TranslateTransform(0, 0)}
            CardInfo.Children.Add(PanInfo)
            CardInfo.SwapControl = PanInfo
            CardInfo.SetContentBuilder(PinnedVersions, '使用 Lambda 转发点击事件，避免 #535
                Function(Version) McDownloadListItem(Version, Sub(sender, e) MinecraftSelected(sender, e), False))
            CardInfo.BuildContent()
            PanMinecraft.Children.Insert(0, CardInfo)
            '添加其他版本
            For Each Pair As KeyValuePair(Of String, List(Of JObject)) In Dict
                If Not Pair.Value.Any() Then Continue For
                '增加卡片
                Dim NewCard As New MyCard With {.Title = Pair.Key, .Margin = New Thickness(0, 0, 0, 15)}
                Dim NewStack As New StackPanel With {.Margin = New Thickness(20, MyCard.SwapedHeight, 18, 0), .VerticalAlignment = VerticalAlignment.Top, .RenderTransform = New TranslateTransform(0, 0)}
                NewCard.Children.Add(NewStack)
                NewCard.SwapControl = NewStack
                NewCard.SetContentBuilder(Pair.Value,
                    Function(Version) McDownloadListItem(Version, Sub(sender, e) MinecraftSelected(sender, e), False))
                NewCard.IsSwapped = True
                PanMinecraft.Children.Add(NewCard)
            Next
        Catch ex As Exception
            Logger.Error(ex, "可视化安装版本列表出错")
        End Try
    End Sub
    Private Sub TrySelectWaitingVersion()
        If VersionWaitingSelect Is Nothing Then Return
        For Each Version As JObject In MinecraftVersions
            If Version("id").ToString <> VersionWaitingSelect Then Continue For
            Logger.Info($"自动选择 MC 版本：{VersionWaitingSelect}")
            MinecraftSelected(McDownloadListItem(Version, Nothing, False).Init(), Nothing)
            VersionWaitingSelect = Nothing
            Return
        Next
    End Sub

    ''' <summary>
    ''' 当 MC 版本列表加载完时，立即自动选择的版本。用于外部调用。
    ''' </summary>
    Public Shared VersionWaitingSelect As String = Nothing

#End Region

#Region "OptiFine 列表"

    ''' <summary>
    ''' 获取 OptiFine 的加载异常信息。若正常则返回 Nothing。
    ''' </summary>
    Public Function LoadOptiFineGetError() As String
        If SelectedNeoForge IsNot Nothing Then Return "与 NeoForge 不兼容"
        '检查 Forge 1.13 - 1.14.3：全部不兼容
        If SelectedForge IsNot Nothing AndAlso
            McUtils.CompareVersionGE(VanillaName, "1.13") AndAlso McUtils.CompareVersionGE("1.14.3", VanillaName) Then
            Return "与 Forge 不兼容"
        End If
        '检查 Fabric 1.20.5+：全部不兼容
        If SelectedFabric IsNot Nothing AndAlso
            McUtils.CompareVersion(VanillaName, "1.20.4") > 0 Then
            Return "与 Fabric 不兼容"
        End If
        '检查 Loader
        If GetLoaderError(LoadOptiFine) IsNot Nothing Then Return GetLoaderError(LoadOptiFine)
        '检查 Forge 版本
        Dim HasAny As Boolean = False
        Dim HasRequiredVersion As Boolean = False
        For Each OptiFineVersion As DlOptiFineListEntry In DlOptiFineListLoader.Output.Value
            If Not OptiFineVersion.DisplayName.StartsWithF(VanillaName & " ") Then Continue For '不是同一个大版本
            HasAny = True
            If SelectedForge Is Nothing Then Return Nothing '未选择 Forge
            If IsOptiFineSuitForForge(OptiFineVersion, SelectedForge) Then Return Nothing '该版本可用
            If OptiFineVersion.RequiredForgeVersion IsNot Nothing Then HasRequiredVersion = True
        Next
        If Not HasAny Then
            Return "无"
        ElseIf HasRequiredVersion Then
            Return "仅兼容特定版本的 Forge"
        Else
            Return "与 Forge 不兼容"
        End If
    End Function

    '检查某个 OptiFine 是否与某个 Forge 兼容
    Public Shared Function IsOptiFineSuitForForge(OptiFine As DlOptiFineListEntry, Forge As DlForgeVersionEntry) As Boolean
        If Forge.Inherit <> OptiFine.Inherit Then Return False '不是同一个大版本
        If OptiFine.RequiredForgeVersion Is Nothing Then Return False '不兼容 Forge
        If String.IsNullOrWhiteSpace(OptiFine.RequiredForgeVersion) Then Return True '#4183
        If OptiFine.RequiredForgeVersion.Contains(".") Then 'XX.X.XXX
            Return McUtils.CompareVersion(Forge.Version.ToString, OptiFine.RequiredForgeVersion) = 0
        Else 'XXXX
            Return Forge.Version.Revision = OptiFine.RequiredForgeVersion
        End If
    End Function

    '限制展开
    Private Sub CardOptiFine_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardOptiFine.PreviewSwap
        If LoadOptiFineGetError() IsNot Nothing Then e.Handled = True
    End Sub

    ''' <summary>
    ''' 尝试重新可视化 OptiFine 版本列表。
    ''' </summary>
    Private Sub OptiFine_Loaded() Handles LoadOptiFine.StateChanged
        Try
            If DlOptiFineListLoader.State <> LoadState.Finished Then Return

            '获取版本列表
            Dim Versions As New List(Of DlOptiFineListEntry)
            For Each Version As DlOptiFineListEntry In DlOptiFineListLoader.Output.Value
                If SelectedForge IsNot Nothing AndAlso Not IsOptiFineSuitForForge(Version, SelectedForge) Then Continue For
                If Version.DisplayName.StartsWithF(VanillaName & " ") Then Versions.Add(Version)
            Next
            If Not Versions.Any() Then Return
            '排序
            Versions = Versions.SortByComparison(
            Function(Left As DlOptiFineListEntry, Right As DlOptiFineListEntry) As Boolean
                If Not Left.IsPreview AndAlso Right.IsPreview Then Return True
                If Left.IsPreview AndAlso Not Right.IsPreview Then Return False
                Return McUtils.CompareVersionGE(Left.DisplayName, Right.DisplayName)
            End Function)
            '可视化
            PanOptiFine.Children.Clear()
            For Each Version In Versions
                PanOptiFine.Children.Add(OptiFineDownloadListItem(Version, AddressOf OptiFine_Selected, False))
            Next
        Catch ex As Exception
            Logger.Error(ex, "可视化 OptiFine 安装版本列表出错")
        End Try
    End Sub

    '选择与清除
    Private Sub OptiFine_Selected(sender As MyListItem, e As EventArgs)
        SelectedOptiFine = sender.Tag
        If SelectedForge IsNot Nothing AndAlso Not IsOptiFineSuitForForge(SelectedOptiFine, SelectedForge) Then SelectedForge = Nothing
        OptiFabric_Loaded()
        Forge_Loaded()
        NeoForge_Loaded()
        CardOptiFine.IsSwapped = True
        ReloadSelected()
    End Sub
    Private Sub OptiFine_Clear(sender As Object, e As EventArgs) Handles BtnOptiFineClear.Click
        SelectedOptiFine = Nothing
        SelectedOptiFabric = Nothing
        BtnOptiFabricClear.Visibility = Visibility.Collapsed
        AutoSelectedOptiFabric = False
        CardOptiFine.IsSwapped = True
        Forge_Loaded()
        NeoForge_Loaded()
        ReloadSelected()
    End Sub

#End Region

#Region "LiteLoader 列表"

    ''' <summary>
    ''' 获取 LiteLoader 的加载异常信息。若正常则返回 Nothing。
    ''' </summary>
    Public Function LoadLiteLoaderGetError() As String
        '检查 Loader
        If GetLoaderError(LoadLiteLoader) IsNot Nothing Then Return GetLoaderError(LoadLiteLoader)
        '检查版本
        Return If(DlLiteLoaderListLoader.Output.Value.Any(Function(v) v.Inherit = VanillaName), Nothing, "无")
    End Function

    '限制展开
    Private Sub CardLiteLoader_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardLiteLoader.PreviewSwap
        If LoadLiteLoaderGetError() IsNot Nothing Then e.Handled = True
    End Sub

    ''' <summary>
    ''' 尝试重新可视化 LiteLoader 版本列表。
    ''' </summary>
    Private Sub LiteLoader_Loaded() Handles LoadLiteLoader.StateChanged
        Try
            If DlLiteLoaderListLoader.State <> LoadState.Finished Then Return
            '获取版本列表
            Dim Versions As New List(Of DlLiteLoaderListEntry)
            For Each Version As DlLiteLoaderListEntry In DlLiteLoaderListLoader.Output.Value
                If Version.Inherit = VanillaName Then Versions.Add(Version)
            Next
            If Not Versions.Any() Then Return
            '可视化
            PanLiteLoader.Children.Clear()
            For Each Version In Versions
                PanLiteLoader.Children.Add(LiteLoaderDownloadListItem(Version, AddressOf LiteLoader_Selected, False))
            Next
        Catch ex As Exception
            Logger.Error(ex, "可视化 LiteLoader 安装版本列表出错")
        End Try
    End Sub

    '选择与清除
    Private Sub LiteLoader_Selected(sender As MyListItem, e As EventArgs)
        SelectedLiteLoader = sender.Tag
        CardLiteLoader.IsSwapped = True
        ReloadSelected()
    End Sub
    Private Sub LiteLoader_Clear(sender As Object, e As EventArgs) Handles BtnLiteLoaderClear.Click
        SelectedLiteLoader = Nothing
        CardLiteLoader.IsSwapped = True
        ReloadSelected()
    End Sub

#End Region

#Region "Forge 列表"

    ''' <summary>
    ''' 获取 Forge 的加载异常信息。若正常则返回 Nothing。
    ''' </summary>
    Public Function LoadForgeGetError() As String
        If McUtils.CompareVersionGE("1.5.1", VanillaName) AndAlso McUtils.CompareVersionGE(VanillaName, "1.1") Then Return "无"
        '检查其它加载器互斥
        If SelectedNeoForge IsNot Nothing Then Return "与 NeoForge 不兼容"
        If SelectedFabric IsNot Nothing Then Return "与 Fabric 不兼容"
        If SelectedQuilt IsNot Nothing Then Return "与 Quilt 不兼容"
        If SelectedLegacyFabric IsNot Nothing Then Return "与 Legacy Fabric 不兼容"
        If SelectedCleanroom IsNot Nothing Then Return "与 Cleanroom 不兼容"
        '检查 Loader
        If GetLoaderError(LoadForge) IsNot Nothing Then Return GetLoaderError(LoadForge)
        Dim Loader As LoaderTask(Of String, List(Of DlForgeVersionEntry)) = LoadForge.State
        If VanillaName <> Loader.Input Then Return "获取中……"
        '检查版本
        For Each Version In Loader.Output
            If Version.Category = "universal" OrElse Version.Category = "client" Then Continue For '跳过无法自动安装的版本
            If SelectedOptiFine IsNot Nothing AndAlso
                McUtils.CompareVersionGE(VanillaName, "1.13") AndAlso McUtils.CompareVersionGE("1.14.3", VanillaName) Then
                Return "与 OptiFine 不兼容" '1.13 ~ 1.14.3 OptiFine 检查
            End If
            If SelectedOptiFine IsNot Nothing AndAlso Not IsOptiFineSuitForForge(SelectedOptiFine, Version) Then Continue For
            Return Nothing
        Next
        Return "与 OptiFine 不兼容"
    End Function

    '限制展开
    Private Sub CardForge_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardForge.PreviewSwap
        If LoadForgeGetError() IsNot Nothing Then e.Handled = True
    End Sub

    ''' <summary>
    ''' 尝试重新可视化 Forge 版本列表。
    ''' </summary>
    Private Sub Forge_Loaded() Handles LoadForge.StateChanged
        Try
            If Not LoadForge.State.IsLoader Then Return
            Dim Loader As LoaderTask(Of String, List(Of DlForgeVersionEntry)) = LoadForge.State
            If VanillaName <> Loader.Input Then Return
            If Loader.State <> LoadState.Finished Then Return
            '获取要显示的版本
            Dim Versions = Loader.Output.ToList '复制数组，以免 Output 在实例化后变空
            If Not Loader.Output.Any() Then Return
            PanForge.Children.Clear()
            Versions = Versions.Where(
            Function(v)
                If v.Category = "universal" OrElse v.Category = "client" Then Return False '跳过无法自动安装的版本
                If SelectedOptiFine IsNot Nothing AndAlso Not IsOptiFineSuitForForge(SelectedOptiFine, v) Then Return False
                Return True
            End Function).OrderByDescending(Function(v) v).ToList()
            ForgeDownloadListItemPreload(PanForge, Versions, AddressOf Forge_Selected, False)
            For Each Version In Versions
                PanForge.Children.Add(ForgeDownloadListItem(Version, AddressOf Forge_Selected, False))
            Next
        Catch ex As Exception
            Logger.Error(ex, "可视化 Forge 安装版本列表出错")
        End Try
    End Sub

    '选择与清除
    Private Sub Forge_Selected(sender As MyListItem, e As EventArgs)
        SelectedForge = sender.Tag
        CardForge.IsSwapped = True
        If SelectedOptiFine IsNot Nothing AndAlso Not IsOptiFineSuitForForge(SelectedOptiFine, SelectedForge) Then SelectedOptiFine = Nothing
        OptiFine_Loaded()
        ReloadSelected()
    End Sub
    Private Sub Forge_Clear(sender As Object, e As EventArgs) Handles BtnForgeClear.Click
        SelectedForge = Nothing
        CardForge.IsSwapped = True
        OptiFine_Loaded()
        ReloadSelected()
    End Sub

#End Region

#Region "NeoForge 列表"

    ''' <summary>
    ''' 获取 NeoForge 的加载异常信息。若正常则返回 Nothing。
    ''' </summary>
    Public Function LoadNeoForgeGetError() As String
        If SelectedOptiFine IsNot Nothing Then Return "与 OptiFine 不兼容"
        If SelectedForge IsNot Nothing Then Return "与 Forge 不兼容"
        If SelectedFabric IsNot Nothing Then Return "与 Fabric 不兼容"
        If SelectedQuilt IsNot Nothing Then Return "与 Quilt 不兼容"
        If SelectedLegacyFabric IsNot Nothing Then Return "与 Legacy Fabric 不兼容"
        If SelectedCleanroom IsNot Nothing Then Return "与 Cleanroom 不兼容"
        '检查 Loader
        If GetLoaderError(LoadNeoForge) IsNot Nothing Then Return GetLoaderError(LoadNeoForge)
        '检查版本
        Return If(DlNeoForgeListLoader.Output.Value.Any(Function(v) v.Inherit = VanillaName), Nothing, "无")
    End Function

    '限制展开
    Private Sub CardNeoForge_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardNeoForge.PreviewSwap
        If LoadNeoForgeGetError() IsNot Nothing Then e.Handled = True
    End Sub

    ''' <summary>
    ''' 尝试重新可视化 NeoForge 版本列表。
    ''' </summary>
    Private Sub NeoForge_Loaded() Handles LoadNeoForge.StateChanged
        Try
            '获取版本列表
            If DlNeoForgeListLoader.State <> LoadState.Finished Then Return
            Dim Versions = DlNeoForgeListLoader.Output.Value.Where(Function(v) v.Inherit = VanillaName).ToList
            If Not Versions.Any() Then Return
            '可视化
            PanNeoForge.Children.Clear()
            NeoForgeDownloadListItemPreload(PanNeoForge, Versions, AddressOf NeoForge_Selected, False)
            For Each Version In Versions
                PanNeoForge.Children.Add(NeoForgeDownloadListItem(Version, AddressOf NeoForge_Selected, False))
            Next
        Catch ex As Exception
            Logger.Error(ex, "可视化 NeoForge 安装版本列表出错")
        End Try
    End Sub

    '选择与清除
    Private Sub NeoForge_Selected(sender As MyListItem, e As EventArgs)
        SelectedNeoForge = sender.Tag
        CardNeoForge.IsSwapped = True
        OptiFine_Loaded()
        ReloadSelected()
    End Sub
    Private Sub NeoForge_Clear(sender As Object, e As EventArgs) Handles BtnNeoForgeClear.Click
        SelectedNeoForge = Nothing
        CardNeoForge.IsSwapped = True
        OptiFine_Loaded()
        ReloadSelected()
    End Sub

#End Region

#Region "Fabric 列表"

    ''' <summary>
    ''' 获取 Fabric 的加载异常信息。若正常则返回 Nothing。
    ''' </summary>
    Public Function LoadFabricGetError() As String
        'Fabric 与其它加载器互斥（Quilt 基于 Fabric，Cleanroom/Legacy Fabric 也会造成安装配置冲突）
        If SelectedQuilt IsNot Nothing Then Return "与 Quilt 不兼容"
        If SelectedLegacyFabric IsNot Nothing Then Return "与 Legacy Fabric 不兼容"
        If SelectedCleanroom IsNot Nothing Then Return "与 Cleanroom 不兼容"
        If SelectedForge IsNot Nothing Then Return "与 Forge 不兼容"
        If SelectedNeoForge IsNot Nothing Then Return "与 NeoForge 不兼容"
        '检查 OptiFine 1.20.5+：没有 OptiFabric 故全部不兼容
        If SelectedOptiFine IsNot Nothing AndAlso McUtils.CompareVersionGE(VanillaName, "1.20.5") Then Return "与 OptiFine 不兼容"
        '检查 Loader
        If GetLoaderError(LoadFabric) IsNot Nothing Then Return GetLoaderError(LoadFabric)
        '检查版本
        For Each Version As JObject In DlFabricListLoader.Output.Value("game")
            If Version("version").ToString = VanillaName.Replace("∞", "infinite").Replace("Combat Test 7c", "1.16_combat-3") Then
                Return Nothing
            End If
        Next
        Return "无"
    End Function

    '限制展开
    Private Sub CardFabric_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardFabric.PreviewSwap
        If LoadFabricGetError() IsNot Nothing Then e.Handled = True
    End Sub

    ''' <summary>
    ''' 尝试重新可视化 Fabric 版本列表。
    ''' </summary>
    Private Sub Fabric_Loaded() Handles LoadFabric.StateChanged
        Try
            If DlFabricListLoader.State <> LoadState.Finished Then Return
            '获取版本列表
            Dim Versions As JArray = DlFabricListLoader.Output.Value("loader")
            If Not Versions.Any() Then Return
            '可视化
            PanFabric.Children.Clear()
            CardFabric.SwapControl = PanFabric
            CardFabric.SetContentBuilder(Versions.OfType(Of JObject),
                Function(Version) FabricDownloadListItem(Version, AddressOf Fabric_Selected))
            If Not CardFabric.IsSwapped Then CardFabric.BuildContent()
        Catch ex As Exception
            Logger.Error(ex, "可视化 Fabric 安装版本列表出错")
        End Try
    End Sub

    '选择与清除
    Public Sub Fabric_Selected(sender As MyListItem, e As EventArgs)
        SelectedFabric = sender.Tag("version").ToString
        FabricApi_Loaded()
        OptiFabric_Loaded()
        CardFabric.IsSwapped = True
        ReloadSelected()
    End Sub
    Private Sub Fabric_Clear(sender As Object, e As EventArgs) Handles BtnFabricClear.Click
        SelectedFabric = Nothing
        SelectedFabricApi = Nothing
        BtnFabricApiClear.Visibility = Visibility.Collapsed
        AutoSelectedFabricApi = False
        SelectedOptiFabric = Nothing
        BtnOptiFabricClear.Visibility = Visibility.Collapsed
        AutoSelectedOptiFabric = False
        CardFabric.IsSwapped = True
        ReloadSelected()
    End Sub

#End Region

#Region "Quilt / Legacy Fabric / Cleanroom 列表"

    ''' <summary>对加载器版本号做可比较的排序键（数字段左补零；预发布后缀置于正式版之后）。</summary>
    Private Function LoaderVersionSortKey(VersionText As String) As String
        Dim Key As String = ""
        For Each Part In VersionText.BeforeFirst("-").Split("."c)
            Dim Number As Integer = 0
            Integer.TryParse(Part, Number)
            Key &= Number.ToString("D6") & "."
        Next
        Return Key & If(VersionText.Contains("-"), "0" & VersionText.AfterFirst("-"), "1")
    End Function

    ''' <summary>给 Quilt / Legacy Fabric 的 loader 列表补充 stable 标记并按新到旧排序（正式版在前）。</summary>
    Private Function LoaderEntryList(Versions As JArray) As List(Of JObject)
        Dim Entries As New List(Of JObject)
        For Each Version In Versions.OfType(Of JObject)()
            Dim Entry = CType(Version.DeepClone(), JObject)
            Dim Text As String = Entry("version").ToString()
            If Entry("stable") Is Nothing Then
                Entry("stable") = Not (Text.ContainsIgnoreCase("alpha") OrElse Text.ContainsIgnoreCase("beta") OrElse Text.ContainsIgnoreCase("rc"))
            End If
            Entries.Add(Entry)
        Next
        Return Entries.OrderByDescending(Function(Entry) Entry("stable").ToObject(Of Boolean)).
                       ThenByDescending(Function(Entry) LoaderVersionSortKey(Entry("version").ToString())).ToList()
    End Function

    ' Quilt
    Public Function LoadQuiltGetError() As String
        If SelectedFabric IsNot Nothing Then Return "与 Fabric 不兼容"
        If SelectedLegacyFabric IsNot Nothing Then Return "与 Legacy Fabric 不兼容"
        If SelectedForge IsNot Nothing Then Return "与 Forge 不兼容"
        If SelectedNeoForge IsNot Nothing Then Return "与 NeoForge 不兼容"
        If SelectedCleanroom IsNot Nothing Then Return "与 Cleanroom 不兼容"
        If GetLoaderError(LoadQuilt) IsNot Nothing Then Return GetLoaderError(LoadQuilt)
        For Each Version As JObject In DlQuiltListLoader.Output.Value(Of JArray)("game")
            If Version("version").ToString = VanillaName.Replace("∞", "infinite").Replace("Combat Test 7c", "1.16_combat-3") Then Return Nothing
        Next
        Return "无"
    End Function

    Private Sub CardQuilt_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardQuilt.PreviewSwap
        If LoadQuiltGetError() IsNot Nothing Then e.Handled = True
    End Sub

    Private Sub Quilt_Loaded() Handles LoadQuilt.StateChanged
        Try
            If DlQuiltListLoader.State <> LoadState.Finished Then Return
            Dim Versions As JArray = DlQuiltListLoader.Output("loader")
            If Not Versions.Any() Then Return
            PanQuilt.Children.Clear()
            CardQuilt.SwapControl = PanQuilt
            CardQuilt.SetContentBuilder(LoaderEntryList(Versions), Function(Version) FabricDownloadListItem(Version, AddressOf Quilt_Selected))
            If Not CardQuilt.IsSwapped Then CardQuilt.BuildContent()
        Catch ex As Exception
            Logger.Error(ex, "可视化 Quilt 安装版本列表出错")
        End Try
    End Sub

    Public Sub Quilt_Selected(sender As MyListItem, e As EventArgs)
        SelectedQuilt = sender.Tag("version").ToString
        CardQuilt.IsSwapped = True
        ReloadSelected()
    End Sub
    Private Sub Quilt_Clear(sender As Object, e As RoutedEventArgs) Handles BtnQuiltClear.Click
        SelectedQuilt = Nothing
        CardQuilt.IsSwapped = True
        ReloadSelected()
    End Sub

    ' Legacy Fabric
    Public Function LoadLegacyFabricGetError() As String
        If SelectedFabric IsNot Nothing Then Return "与 Fabric 不兼容"
        If SelectedQuilt IsNot Nothing Then Return "与 Quilt 不兼容"
        If SelectedForge IsNot Nothing Then Return "与 Forge 不兼容"
        If SelectedNeoForge IsNot Nothing Then Return "与 NeoForge 不兼容"
        If SelectedCleanroom IsNot Nothing Then Return "与 Cleanroom 不兼容"
        If GetLoaderError(LoadLegacyFabric) IsNot Nothing Then Return GetLoaderError(LoadLegacyFabric)
        For Each Version As JObject In DlLegacyFabricListLoader.Output.Value(Of JArray)("game")
            If Version("version").ToString = VanillaName.Replace("∞", "infinite").Replace("Combat Test 7c", "1.16_combat-3") Then Return Nothing
        Next
        Return "无"
    End Function

    Private Sub CardLegacyFabric_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardLegacyFabric.PreviewSwap
        If LoadLegacyFabricGetError() IsNot Nothing Then e.Handled = True
    End Sub

    Private Sub LegacyFabric_Loaded() Handles LoadLegacyFabric.StateChanged
        Try
            If DlLegacyFabricListLoader.State <> LoadState.Finished Then Return
            Dim Versions As JArray = DlLegacyFabricListLoader.Output("loader")
            If Not Versions.Any() Then Return
            PanLegacyFabric.Children.Clear()
            CardLegacyFabric.SwapControl = PanLegacyFabric
            CardLegacyFabric.SetContentBuilder(LoaderEntryList(Versions), Function(Version) FabricDownloadListItem(Version, AddressOf LegacyFabric_Selected))
            If Not CardLegacyFabric.IsSwapped Then CardLegacyFabric.BuildContent()
        Catch ex As Exception
            Logger.Error(ex, "可视化 Legacy Fabric 安装版本列表出错")
        End Try
    End Sub

    Public Sub LegacyFabric_Selected(sender As MyListItem, e As EventArgs)
        SelectedLegacyFabric = sender.Tag("version").ToString
        CardLegacyFabric.IsSwapped = True
        ReloadSelected()
    End Sub
    Private Sub LegacyFabric_Clear(sender As Object, e As RoutedEventArgs) Handles BtnLegacyFabricClear.Click
        SelectedLegacyFabric = Nothing
        CardLegacyFabric.IsSwapped = True
        ReloadSelected()
    End Sub

    ' Cleanroom
    Public Function LoadCleanroomGetError() As String
        If VanillaName IsNot Nothing AndAlso VanillaName <> CleanroomMinecraftVersion Then Return "仅支持 " & CleanroomMinecraftVersion
        If SelectedForge IsNot Nothing Then Return "与 Forge 不兼容"
        If SelectedNeoForge IsNot Nothing Then Return "与 NeoForge 不兼容"
        If SelectedFabric IsNot Nothing Then Return "与 Fabric 不兼容"
        If SelectedQuilt IsNot Nothing Then Return "与 Quilt 不兼容"
        If SelectedLegacyFabric IsNot Nothing Then Return "与 Legacy Fabric 不兼容"
        If GetLoaderError(LoadCleanroom) IsNot Nothing Then Return GetLoaderError(LoadCleanroom)
        Return Nothing
    End Function

    Private Sub CardCleanroom_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardCleanroom.PreviewSwap
        If LoadCleanroomGetError() IsNot Nothing Then e.Handled = True
    End Sub

    Private Sub Cleanroom_Loaded() Handles LoadCleanroom.StateChanged
        Try
            If DlCleanroomListLoader.State <> LoadState.Finished Then Return
            Dim Versions = DlCleanroomListLoader.Output
            If Versions Is Nothing OrElse Not Versions.Any() Then Return
            PanCleanroom.Children.Clear()
            CardCleanroom.SwapControl = PanCleanroom
            CardCleanroom.SetContentBuilder(Versions, Function(Entry) CleanroomDownloadListItem(Entry, AddressOf Cleanroom_Selected))
            If Not CardCleanroom.IsSwapped Then CardCleanroom.BuildContent()
        Catch ex As Exception
            Logger.Error(ex, "可视化 Cleanroom 安装版本列表出错")
        End Try
    End Sub

    Public Sub Cleanroom_Selected(sender As MyListItem, e As EventArgs)
        SelectedCleanroom = CType(sender.Tag, DlCleanroomListEntry)
        CardCleanroom.IsSwapped = True
        ReloadSelected()
    End Sub
    Private Sub Cleanroom_Clear(sender As Object, e As RoutedEventArgs) Handles BtnCleanroomClear.Click
        SelectedCleanroom = Nothing
        CardCleanroom.IsSwapped = True
        ReloadSelected()
    End Sub

#End Region

#Region "Fabric API 列表"

    ''' <summary>
    ''' 判断某 Fabric API 是否适配指定的原版版本。
    ''' </summary>
    Public Shared Function IsFabricApiCompatible(FabricApi As ResourceVersion, MinecraftVersion As String) As Boolean
        Dim FabricApiName = FabricApi.Display
        Try
            If FabricApiName Is Nothing OrElse MinecraftVersion Is Nothing Then Return False
            FabricApiName = FabricApiName.Lower
            Dim TargetName = MinecraftVersion.Replace("∞", "infinite").Replace("Combat Test 7c", "1.16_combat-3").Lower
            If FabricApi.GameVersions?.Contains(TargetName) Then Return True
            If FabricApiName.StartsWithF("[" & TargetName & "]") Then Return True
            If Not FabricApiName.Contains("]") Then Return False
            '直接的判断（例如 1.18.1/22w03a、26.1.x）
            For Each Part As String In FabricApiName.BeforeFirst("]").TrimStart("[").Split("/")
                If TargetName.RegexCheck("^" & StringUtils.RegexEscape(Part).Replace("\.x", "(\.[0-9]+)?") & "$") Then Return True
            Next
            If Not FabricApiName.Contains("/") Then Return False
            '将版本名分割语素（例如 1.16.4/5）
            Dim Lefts = FabricApiName.BeforeFirst("]").RegexSearch("[a-z/]+|[0-9/]+").ToList
            Dim Rights = TargetName.BeforeFirst("]").RegexSearch("[a-z/]+|[0-9/]+").ToList
            '对每段进行判断
            Dim i As Integer = 0
            While True
                '两边均缺失，感觉是一个东西
                If Lefts.Count - 1 < i AndAlso Rights.Count - 1 < i Then Return True
                '确定两边是否一致
                Dim LeftValue As String = If(Lefts.Count - 1 < i, "-1", Lefts(i))
                Dim RightValue As String = If(Rights.Count - 1 < i, "-1", Rights(i))
                If Not LeftValue.Contains("/") Then
                    If LeftValue <> RightValue Then Return False
                Else
                    '左边存在斜杠
                    If Not LeftValue.Contains(RightValue) Then Return False
                End If
                i += 1
            End While
            Return True
        Catch ex As Exception
            Logger.Warn(ex, $"判断 Fabric API 版本适配性出错（{FabricApiName}, {MinecraftVersion}）")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 获取 FabricApi 的加载异常信息。若正常则返回 Nothing。
    ''' </summary>
    Public Function LoadFabricApiGetError() As String
        '检查 Loader
        If GetLoaderError(LoadFabricApi) IsNot Nothing Then Return GetLoaderError(LoadFabricApi)
        If DlFabricApiLoader.Output Is Nothing Then Return If(SelectedFabric Is Nothing, "需要安装 Fabric", "获取中……")
        '检查版本
        If DlFabricApiLoader.Output.Any(Function(f) IsFabricApiCompatible(f, VanillaName)) Then
            Return If(SelectedFabric Is Nothing, "需要安装 Fabric", Nothing)
        Else
            Return "无"
        End If
    End Function

    '限制展开
    Private Sub CardFabricApi_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardFabricApi.PreviewSwap
        If LoadFabricApiGetError() IsNot Nothing Then e.Handled = True
    End Sub

    Public AutoSelectedFabricApi As Boolean = False
    ''' <summary>
    ''' 尝试重新可视化 FabricApi 版本列表。
    ''' </summary>
    Private Sub FabricApi_Loaded() Handles LoadFabricApi.StateChanged
        Try
            If DlFabricApiLoader.State <> LoadState.Finished Then Return
            If VanillaName Is Nothing OrElse SelectedFabric Is Nothing Then Return
            '获取版本列表
            Dim Versions As New List(Of ResourceVersion)
            For Each Version In DlFabricApiLoader.Output
                If IsFabricApiCompatible(Version, VanillaName) Then
                    If Not Version.Display.StartsWithF("[") Then
                        Logger.Warn($"已特判修改 Fabric API 显示名：{Version.Display}")
                        Version.Display = "[" & VanillaName & "] " & Version.Display
                    End If
                    Versions.Add(Version)
                End If
            Next
            If Not Versions.Any() Then Return
            Versions = Versions.OrderByDescending(Function(v) v.ReleaseDate).ToList
            '可视化
            PanFabricApi.Children.Clear()
            For Each Version In Versions
                PanFabricApi.Children.Add(FabricApiDownloadListItem(Version, AddressOf FabricApi_Selected))
            Next
            '自动选择 Fabric API
            If Not AutoSelectedFabricApi Then
                AutoSelectedFabricApi = True
                Dim Item As MyListItem = MyVirtualizingElement.TryInit(PanFabricApi.Children(0))
                Logger.Info($"已自动选择 Fabric API：{Item.Title}")
                FabricApi_Selected(Item, Nothing)
            End If
        Catch ex As Exception
            Logger.Error(ex, "可视化 Fabric API 安装版本列表出错")
        End Try
    End Sub

    '选择与清除
    Private Sub FabricApi_Selected(sender As MyListItem, e As EventArgs)
        SelectedFabricApi = sender.Tag
        CardFabricApi.IsSwapped = True
        ReloadSelected()
    End Sub
    Private Sub FabricApi_Clear(sender As Object, e As EventArgs) Handles BtnFabricApiClear.Click
        SelectedFabricApi = Nothing
        CardFabricApi.IsSwapped = True
        ReloadSelected()
    End Sub

#End Region

#Region "OptiFabric 列表"

    ''' <summary>
    ''' 判断某 OptiFabric 是否适配指定的原版版本。
    ''' </summary>
    Public Shared Function IsOptiFabricCompatible(ModFile As ResourceVersion, MinecraftVersion As String) As Boolean
        Try
            If MinecraftVersion Is Nothing Then Return False
            Return ModFile.GameVersions.Contains(MinecraftVersion)
        Catch ex As Exception
            Logger.Warn(ex, $"判断 OptiFabric 版本适配性出错（{MinecraftVersion}）")
            Return False
        End Try
    End Function

    Public AutoSelectedOptiFabric As Boolean = False
    ''' <summary>
    ''' 获取 OptiFabric 的加载异常信息。若正常则返回 Nothing。
    ''' </summary>
    Public Function LoadOptiFabricGetError() As String
        If VanillaDrop >= 140 AndAlso VanillaDrop <= 150 Then Return "不兼容老版本 Fabric，请手动下载 OptiFabric Origins"
        '检查 Loader
        If GetLoaderError(LoadOptiFabric) IsNot Nothing Then Return GetLoaderError(LoadOptiFabric)
        '检查版本
        If DlOptiFabricLoader.Output Is Nothing Then
            If SelectedFabric Is Nothing AndAlso SelectedOptiFine Is Nothing Then Return "需要安装 OptiFine 与 Fabric"
            If SelectedFabric Is Nothing Then Return "需要安装 Fabric"
            If SelectedOptiFine Is Nothing Then Return "需要安装 OptiFine"
            Return "获取中……"
        End If
        For Each Version In DlOptiFabricLoader.Output
            If Not IsOptiFabricCompatible(Version, VanillaName) Then Continue For '2135#
            If SelectedFabric Is Nothing AndAlso SelectedOptiFine Is Nothing Then Return "需要安装 OptiFine 与 Fabric"
            If SelectedFabric Is Nothing Then Return "需要安装 Fabric"
            If SelectedOptiFine Is Nothing Then Return "需要安装 OptiFine"
            Return Nothing '通过检查
        Next
        Return "无"
    End Function

    '限制展开
    Private Sub CardOptiFabric_PreviewSwap(sender As Object, e As RouteEventArgs) Handles CardOptiFabric.PreviewSwap
        If LoadOptiFabricGetError() IsNot Nothing Then e.Handled = True
    End Sub

    ''' <summary>
    ''' 尝试重新可视化 OptiFabric 版本列表。
    ''' </summary>
    Private Sub OptiFabric_Loaded() Handles LoadOptiFabric.StateChanged
        Try
            If DlOptiFabricLoader.State <> LoadState.Finished Then Return
            If VanillaName Is Nothing OrElse SelectedFabric Is Nothing OrElse SelectedOptiFine Is Nothing Then Return
            '获取版本列表
            Dim Versions As New List(Of ResourceVersion)
            For Each Version In DlOptiFabricLoader.Output
                If IsOptiFabricCompatible(Version, VanillaName) Then Versions.Add(Version)
            Next
            If Not Versions.Any() Then Return
            '排序
            Versions = Versions.OrderByDescending(Function(v) v.ReleaseDate).ToList
            '可视化
            PanOptiFabric.Children.Clear()
            For Each Version In Versions
                PanOptiFabric.Children.Add(OptiFabricDownloadListItem(Version, AddressOf OptiFabric_Selected))
            Next
            '自动选择 OptiFabric
            If AutoSelectedOptiFabric OrElse VanillaDrop >= 140 AndAlso VanillaDrop <= 150 Then Return '1.14~15 不自动选择
            AutoSelectedOptiFabric = True
            Dim Item As MyListItem = MyVirtualizingElement.TryInit(PanOptiFabric.Children(0))
            Logger.Info($"已自动选择 OptiFabric：{Item.Title}")
            OptiFabric_Selected(Item, Nothing)
        Catch ex As Exception
            Logger.Error(ex, "可视化 OptiFabric 安装版本列表出错")
        End Try
    End Sub

    '选择与清除
    Private Sub OptiFabric_Selected(sender As MyListItem, e As EventArgs)
        SelectedOptiFabric = sender.Tag
        CardOptiFabric.IsSwapped = True
        ReloadSelected()
    End Sub
    Private Sub OptiFabric_Clear(sender As Object, e As EventArgs) Handles BtnOptiFabricClear.Click
        SelectedOptiFabric = Nothing
        CardOptiFabric.IsSwapped = True
        ReloadSelected()
    End Sub

#End Region

#Region "安装"

    ''' <summary>
    ''' 获取当前选择的组件信息。
    ''' </summary>
    Public Function GetSelectedComponents() As McComponents
        Dim Components As New McComponents(
            minecraftVersion:=VanillaName,
            optiFineEntry:=If(SelectedOptiFine Is Nothing, Nothing, JObject.FromObject(SelectedOptiFine)),
            forgeVersion:=SelectedForge?.VersionName,
            neoForgeVersion:=SelectedNeoForge?.VersionName,
            fabricVersion:=SelectedFabric,
            fabricApiVersion:=If(SelectedFabricApi?.Version, If(SelectedFabricApi?.Id, SelectedFabricApi?.Display)),
            optiFabricVersion:=If(SelectedOptiFabric?.Version, If(SelectedOptiFabric?.Id, SelectedOptiFabric?.Display)),
            liteLoaderVersion:=SelectedLiteLoader?.JsonToken?("version").ToString())
        If SelectedQuilt IsNot Nothing Then Components.ModLoaderVersions(ModLoaders.Quilt) = SelectedQuilt
        If SelectedLegacyFabric IsNot Nothing Then Components.ModLoaderVersions(ModLoaders.LegacyFabric) = SelectedLegacyFabric
        If SelectedCleanroom IsNot Nothing Then Components.ModLoaderVersions(ModLoaders.Cleanroom) = SelectedCleanroom.VersionName
        Return Components
    End Function

    Private Sub TextSelectName_KeyDown(sender As Object, e As KeyEventArgs) Handles TextSelectName.KeyDown
        If e.Key = Key.Enter AndAlso IsInSelectPage AndAlso BtnStart.IsEnabled Then BtnStart_Click()
    End Sub
    Private Sub BtnStart_Click() Handles BtnStart.Click
        If _HorizonMode Then
            HorizonStart()
            Return
        End If
        '提交安装申请
        Dim InstanceName As String = TextSelectName.Text
        Dim Request As New McInstallRequest With {
            .NewInstanceName = InstanceName,
            .InstanceFolder = $"{McFolderSelected}versions\{InstanceName}\",
            .Components = GetSelectedComponents(),
            .MinecraftJson = VanillaData("url").ToString,
            .ForgeEntry = SelectedForge,
            .NeoForgeEntry = SelectedNeoForge,
            .FabricApi = SelectedFabricApi,
            .OptiFabric = SelectedOptiFabric,
            .LiteLoaderEntry = SelectedLiteLoader
        }
        StartInstall(Request)
    End Sub

    Private Sub HorizonStart()
        If _HorizonRelease Is Nothing OrElse _HorizonInstalling OrElse Not BtnStart.IsEnabled Then Return
        Dim Store = HorizonIntegration.Store
        Dim Release = _HorizonRelease
        Dim DisplayName = TextSelectName.Text.Trim
        If String.IsNullOrWhiteSpace(DisplayName) Then DisplayName = Store.SuggestInstanceName(Release)
        Dim PreviousButtonText = BtnStart.Text
        Try
            _HorizonInstalling = True
            BtnStart.IsEnabled = False
            TextSelectName.IsEnabled = False
            CardHorizonGame.IsEnabled = False
            BtnStart.Text = PageDownloadSkin.L(If(Release.Archived, "正在安装……", "下载中……"))
            Dim Archive = Store.ReleaseArchivePath(Release)
            Dim Steps As New List(Of LoaderBase)
            If Not Store.IsReleaseArchiveValid(Release, Archive) Then
                If Release.Archived Then Throw New InvalidDataException(PageDownloadSkin.L("本地安装包不可用，请刷新版本列表。"))
                Steps.Add(New LoaderDownload(PageDownloadSkin.L("下载 Horizon 版本 ") & Release.Title, New List(Of NetFile) From {
                    New NetFile(New String() {Release.DownloadUrl}, Archive, New FileChecker With {.ActualSize = Release.Size, .Hash = Release.Sha256})
                }) With {.ProgressWeight = 10})
            End If
            Dim InstalledResult As HorizonStore.InstalledBuild = Nothing
            Steps.Add(New LoaderTask(Of Object, Object)(PageDownloadSkin.L("安装 Horizon 版本"), Sub(task)
                                                                                   InstalledResult = Store.InstallAnotherReleaseInstance(Release, Archive, DisplayName)
                                                                               End Sub) With {.ProgressWeight = 3})
            Dim Job As New LoaderCombo(Of Object)(PageDownloadSkin.L("下载 Horizon 版本：") & Release.Title, Steps)
            _HorizonInstallJob = Job
            Job.OnStateChanged = Sub(loader)
                                     If loader.State = LoadState.Loading Then Return
                                     _HorizonInstalling = False
                                     _HorizonInstallJob = Nothing
                                     BtnStart.IsEnabled = True
                                     TextSelectName.IsEnabled = True
                                     CardHorizonGame.IsEnabled = True
                                     BtnStart.Text = PreviousButtonText
                                     Select Case loader.State
                                         Case LoadState.Finished
                                             Dim InstalledNow = If(InstalledResult, Store.GetPrimaryInstanceForRelease(Release.Tag))
                                             If InstalledNow Is Nothing Then
                                                 Hint(PageDownloadSkin.L("Horizon 版本安装失败：") & PageDownloadSkin.L("未找到已安装的文件。"), HintType.Red)
                                             Else
                                                 FinishHorizonInstall(InstalledNow, InstalledNow.Name)
                                             End If
                                         Case LoadState.Failed
                                             Dim Reason = PageDownloadSkin.L(loader.Error.GetDisplay(False))
                                             Logger.Error(loader.Error, "安装 Horizon 版本失败")
                                             Hint(PageDownloadSkin.L("Horizon 版本下载或安装失败：") & Reason, HintType.Red)
                                         Case LoadState.Canceled
                                             Hint(PageDownloadSkin.L("已取消下载 Horizon 版本。"), HintType.Blue)
                                     End Select
                                 End Sub
            Hint(PageDownloadSkin.L(If(Release.Archived, "正在安装……", "正在下载 Horizon……")) & " " & Release.Title)
            Job.Start()
            LoaderTaskbarAdd(Job)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            _HorizonInstalling = False
            _HorizonInstallJob = Nothing
            BtnStart.IsEnabled = True
            BtnStart.Text = PreviousButtonText
            TextSelectName.IsEnabled = True
            CardHorizonGame.IsEnabled = True
            Logger.Error(ex, "安装 Horizon 版本失败")
            Hint(PageDownloadSkin.L("Horizon 版本下载或安装失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub FinishHorizonInstall(Installed As HorizonStore.InstalledBuild, DisplayName As String)
        If Installed Is Nothing Then Return
        HorizonIntegration.SelectBuild(Installed.Tag)
        FrmLaunchLeft?.RefreshButtonsUI()
        ExitSelectPage()
        HorizonReleaseLoader.Start(True, IsForceRestart:=True)
        Hint(DisplayName & " " & PageDownloadSkin.L("已就绪，可以在启动页选择并启动。"), HintType.Green)
    End Sub

    Public Overridable Sub StartInstall(Request As McInstallRequest)
        '确认版本隔离
        If (SelectedForge IsNot Nothing OrElse SelectedNeoForge IsNot Nothing OrElse SelectedFabric IsNot Nothing) AndAlso
           (Settings.Get(Of Integer)("LaunchArgumentIndieV2") = 0 OrElse Settings.Get(Of Integer)("LaunchArgumentIndieV2") = 2) Then
            If MyMsgBox("你尚未开启版本隔离，多个 MC 版本会共用同一个 Mod 文件夹。" & vbCrLf &
                        "因此，游戏可能会因为读取到与当前版本不符的 Mod 而崩溃。" & vbCrLf &
                        "推荐先在 设置 → 启动选项 → 默认版本隔离 中开启版本隔离！", "版本隔离提示", "取消下载", "继续") = 1 Then
                Return
            End If
        End If
        If Not McInstallStart(Request) Then Return
        '返回，这样在再次进入安装页面时这个版本就会显示文件夹已重复
        ExitSelectPage()
    End Sub

#End Region

    Private Function GetLoaderError(Loader As MyLoading) As String
        If Loader Is Nothing Then Return "获取中……"
        If Not Loader.State.IsLoader Then Return "获取中……"
        Select Case Loader.State.LoadingState
            Case MyLoading.MyLoadingState.Run
                Return "获取中……"
            Case MyLoading.MyLoadingState.Error
                Dim Message As String = CType(Loader.State, LoaderBase).Error.Message
                Return If(Message = "无", "无", "获取失败：" & Message)
            Case MyLoading.MyLoadingState.Unloaded
                Return "未知错误，状态为 Unloaded"
            Case Else
                Return Nothing
        End Select
    End Function

End Class
