'由于包含加解密等安全信息，本文件中的部分代码已被删除

Friend Module ModSecret

    '标注 PCL 的不同分支，仅用于替换标记
    Public Const VersionBranchMain As String = "OpenSource"
    '在开源版的注册表与常规版的注册表隔离，以防数据冲突
    Public Const RegFolder As String = "PCLThemePortV2"
    '用于微软登录的 ClientId
    Public OAuthClientId As String = If(Environment.GetEnvironmentVariable("PCL_MS_CLIENT_ID"), "")
    'CurseForge API Key
    Public CurseForgeAPIKey As String = If(Environment.GetEnvironmentVariable("PCL_CURSEFORGE_API_KEY"), "")
    '用于匿名数据收集的腾讯云日志服务上报 URL，形如 https://{region}.cls.tencentcs.com/track?topic_id={topic_id}
    Public Const ClsBaseUrl As String = ""

#Region "网络鉴权"

    Public Const HasDeveloperKey As Boolean = True

    Friend Function SecretCdnSign(UrlWithMark As String) As String
        If Not UrlWithMark.EndsWithF("{CDN}") Then Return UrlWithMark
        Return UrlWithMark.Replace("{CDN}", "").Replace(" ", "%20")
    End Function
    ''' <summary>
    ''' 设置 Headers 的 UA、Referer。
    ''' </summary>
    Friend Sub SecretHeadersSign(Url As String, ByRef Req As HttpRequestMessage, Optional SimulateBrowserHeaders As Boolean = False)
        If Not Req.Headers.UserAgent.Any Then
            If Url.Contains("baidupcs.com") OrElse Url.Contains("baidu.com") Then
                Req.Headers.Add("User-Agent", "LogStatistic")  '#4951
            ElseIf SimulateBrowserHeaders Then
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)} Mozilla/5.0 AppleWebKit/537.36 Chrome/63.0.3239.132 Safari/537.36")
            Else
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)}")
            End If
        End If
        If Not SimulateBrowserHeaders Then Req.Headers.Add("Referer", $"http://{VersionCode}.open.pcl2.server/")
        If Url.Contains("api.curseforge.com") OrElse Url.Contains("forgecdn.net") Then Req.Headers.Add("x-api-key", CurseForgeAPIKey)
    End Sub

#End Region

#Region "主题"

    Public Color1 As New MyColor(52, 61, 74)
    Public Color2 As New MyColor(11, 91, 203)
    Public Color3 As New MyColor(19, 112, 243)
    Public Color4 As New MyColor(72, 144, 245)
    Public Color5 As New MyColor(150, 192, 249)
    Public Color6 As New MyColor(213, 230, 253)
    Public Color7 As New MyColor(222, 236, 253)
    Public Color8 As New MyColor(234, 242, 254)
    Public ColorBg0 As New MyColor(150, 192, 249)
    Public ColorBg1 As New MyColor(190, Color7)
    Public ColorGray1 As New MyColor(64, 64, 64)
    Public ColorGray2 As New MyColor(115, 115, 115)
    Public ColorGray3 As New MyColor(140, 140, 140)
    Public ColorGray4 As New MyColor(166, 166, 166)
    Public ColorGray5 As New MyColor(204, 204, 204)
    Public ColorGray6 As New MyColor(235, 235, 235)
    Public ColorGray7 As New MyColor(240, 240, 240)
    Public ColorGray8 As New MyColor(245, 245, 245)
    Public ColorSemiTransparent As New MyColor(1, Color8)

    Public ThemeNow As Integer = -1
    Public ColorHue As Integer = 210, ColorSat As Integer = 85, ColorLightAdjust As Integer = 0, ColorHueTopbarDelta As OneOf(Of Integer, Integer()) = 0
    Public ThemeDontClick As Integer = 0
    Private IsThemeColorfulLoaded As Boolean = False
    Private ColorHueDelta As Integer = 4

    Public Sub ThemeRefresh(Optional NewTheme As Integer = -1)
        Try
            If ThemeNow = NewTheme AndAlso NewTheme >= 0 Then Return
            If NewTheme >= 0 AndAlso Not ThemeCheckOne(NewTheme) Then NewTheme = 0
            If NewTheme >= 0 Then ThemeNow = NewTheme

            '配色和标题栏参数移植自用户提供的 2.99.0.1 Beta。
            '每次重置渐变，避免由自定义/欧皇彩切到其他主题时残留。
            ColorHueTopbarDelta = 0
            Select Case ThemeNow
                Case 0
                    ColorHue = 210 : ColorSat = 85 : ColorLightAdjust = 0
                Case 1
                    ColorHue = 180 : ColorSat = 50 : ColorLightAdjust = 0
                Case 2
                    ColorHue = 130 : ColorSat = 40 : ColorLightAdjust = 0
                    ColorHueTopbarDelta = New Integer() {5, -5, 5}
                Case 3
                    ColorHue = 75 : ColorSat = 50 : ColorLightAdjust = 0
                Case 4
                    ColorHue = 35 : ColorSat = 30 : ColorLightAdjust = 0
                Case 5
                    ColorHue = 225 : ColorSat = 10 : ColorLightAdjust = -20
                Case 6
                    ColorHue = 345 : ColorSat = 70 : ColorLightAdjust = 15
                Case 7
                    ColorHue = 285 : ColorSat = 50 : ColorLightAdjust = 0
                Case 8
                    ColorHue = 50 : ColorSat = 65 : ColorLightAdjust = 10
                Case 9
                    ColorHue = 25 : ColorSat = 75 : ColorLightAdjust = 5
                Case 10
                    ColorHue = 5 : ColorSat = 70 : ColorLightAdjust = -5
                Case 11
                    ColorHue = 230 : ColorSat = 60 : ColorLightAdjust = -5
                Case 12
                    If Not IsThemeColorfulLoaded Then
                        IsThemeColorfulLoaded = True
                        ColorHue = RandomInteger(0, 359)
                        ColorHueDelta = (RandomInteger(0, 1) * 2 - 1) * 4
                    End If
                    ColorHue = ((ColorHue + ColorHueDelta) Mod 360 + 360) Mod 360
                    ColorSat = 45 : ColorLightAdjust = 0
                Case 13
                    ColorHue = 290 : ColorSat = 50 : ColorLightAdjust = 0
                    ColorHueTopbarDelta = New Integer() {-30, 10, 50}
                Case 14
                    ColorHue = Settings.Get(Of Integer)("UiLauncherHue").Clamp(0, 360)
                    ColorSat = Settings.Get(Of Integer)("UiLauncherSat").Clamp(0, 100)
                    ColorLightAdjust = Settings.Get(Of Integer)("UiLauncherLight").Clamp(0, 40) - 20
                    ColorHueTopbarDelta = Settings.Get(Of Integer)("UiLauncherDelta").Clamp(0, 180) - 90
                Case 42
                    ColorHue = 225 : ColorSat = 60 : ColorLightAdjust = -15
                Case Else
                    ThemeNow = 0
                    ColorHue = 210 : ColorSat = 85 : ColorLightAdjust = 0
            End Select
            Select Case ThemeDontClick
                Case 1
                    ColorLightAdjust = 999
                Case 2
                    ColorHue = RandomInteger(0, 359)
                    ColorSat = RandomInteger(40, 70)
                    ColorLightAdjust = RandomInteger(-20, 20)
            End Select

            Color1 = New MyColor().FromHSL2(ColorHue, ColorSat * 0.2, 25 + ColorLightAdjust * 0.3)
            Color2 = New MyColor().FromHSL2(ColorHue, ColorSat, 45 + ColorLightAdjust)
            Color3 = New MyColor().FromHSL2(ColorHue, ColorSat, 55 + ColorLightAdjust)
            Color4 = New MyColor().FromHSL2(ColorHue, ColorSat, 65 + ColorLightAdjust)
            Color5 = New MyColor().FromHSL2(ColorHue, ColorSat, 80 + ColorLightAdjust * 0.4)
            Color6 = New MyColor().FromHSL2(ColorHue, ColorSat, 91 + ColorLightAdjust * 0.1)
            Color7 = New MyColor().FromHSL2(ColorHue, ColorSat, 95)
            Color8 = New MyColor().FromHSL2(ColorHue, ColorSat, 97)
            ColorBg0 = Color4 * 0.4 + Color5 * 0.4 + ColorGray4 * 0.2
            ColorBg1 = New MyColor(190, Color7)

            ColorSemiTransparent = New MyColor(1, Color8)
            Application.Current.Resources("ColorBrush1") = New SolidColorBrush(Color1)
            Application.Current.Resources("ColorBrush2") = New SolidColorBrush(Color2)
            Application.Current.Resources("ColorBrush3") = New SolidColorBrush(Color3)
            Application.Current.Resources("ColorBrush4") = New SolidColorBrush(Color4)
            Application.Current.Resources("ColorBrush5") = New SolidColorBrush(Color5)
            Application.Current.Resources("ColorBrush6") = New SolidColorBrush(Color6)
            Application.Current.Resources("ColorBrush7") = New SolidColorBrush(Color7)
            Application.Current.Resources("ColorBrush8") = New SolidColorBrush(Color8)
            Application.Current.Resources("ColorBrushBg0") = New SolidColorBrush(ColorBg0)
            Application.Current.Resources("ColorBrushBg1") = New SolidColorBrush(ColorBg1)
            Application.Current.Resources("ColorObject1") = CType(Color1, Color)
            Application.Current.Resources("ColorObject2") = CType(Color2, Color)
            Application.Current.Resources("ColorObject3") = CType(Color3, Color)
            Application.Current.Resources("ColorObject4") = CType(Color4, Color)
            Application.Current.Resources("ColorObject5") = CType(Color5, Color)
            Application.Current.Resources("ColorObject6") = CType(Color6, Color)
            Application.Current.Resources("ColorObject7") = CType(Color7, Color)
            Application.Current.Resources("ColorObject8") = CType(Color8, Color)
            Application.Current.Resources("ColorObjectBg0") = CType(ColorBg0, Color)
            Application.Current.Resources("ColorObjectBg1") = CType(ColorBg1, Color)
            ThemeRefreshMain()
        Catch ex As Exception
            Logger.Error(ex, "刷新主题颜色失败", LogBehavior.Toast)
        End Try
    End Sub
    Public Sub ThemeRefreshMain()
        RunInUi(
        Sub()
            If FrmMain Is Nothing OrElse Not FrmMain.IsLoaded Then Return
            '顶部条背景
            Dim Brush = New LinearGradientBrush With {.EndPoint = New Point(1, 0), .StartPoint = New Point(0, 0)}
            If ThemeNow = 5 Then
                Brush.GradientStops.Add(New GradientStop(New MyColor().FromHSL2(ColorHue, ColorSat, 25), 0))
                Brush.GradientStops.Add(New GradientStop(New MyColor().FromHSL2(ColorHue, ColorSat, 15), 0.5))
                Brush.GradientStops.Add(New GradientStop(New MyColor().FromHSL2(ColorHue, ColorSat, 25), 1))
            ElseIf ThemeNow = 12 OrElse ThemeDontClick = 2 Then
                Brush.GradientStops.Add(New GradientStop(New MyColor().FromHSL2(ColorHue - 21, ColorSat, 53 + ColorLightAdjust), 0))
                Brush.GradientStops.Add(New GradientStop(New MyColor().FromHSL2(ColorHue - 7, ColorSat, 47 + ColorLightAdjust), 0.33))
                Brush.GradientStops.Add(New GradientStop(New MyColor().FromHSL2(ColorHue + 7, ColorSat, 47 + ColorLightAdjust), 0.67))
                Brush.GradientStops.Add(New GradientStop(New MyColor().FromHSL2(ColorHue + 21, ColorSat, 53 + ColorLightAdjust), 1))
            Else
                Dim Deltas = ColorHueTopbarDelta.Switch(Function(d) New Integer() {-d, 0, d}, Function(d) d)
                Brush.GradientStops.Add(New GradientStop With {.Offset = 0, .Color = New MyColor().FromHSL2(ColorHue + Deltas(0), ColorSat, 48 + ColorLightAdjust)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 0.5, .Color = New MyColor().FromHSL2(ColorHue + Deltas(1), ColorSat, 54 + ColorLightAdjust)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 1, .Color = New MyColor().FromHSL2(ColorHue + Deltas(2), ColorSat, 48 + ColorLightAdjust)})
            End If
            FrmMain.PanTitle.Background = Brush
            FrmMain.PanTitle.Background.Freeze()
            '隐藏主题的标题栏纹理（包括铁杆粉的星星）。
            FrmMain.ImgTitle.Source = If(ThemeNow >= 5 AndAlso ThemeNow <> 14, $"{PathImage}Themes/{ThemeNow}.png", Nothing)
            FrmMain.ImgTitle.Opacity = If(ThemeNow = 13, 0.25, 0.5)
            '主页面背景
            If Settings.Get(Of Boolean)("UiBackgroundColorful") Then
                Brush = New LinearGradientBrush With {.EndPoint = New Point(0.1, 1), .StartPoint = New Point(0.9, 0)}
                Brush.GradientStops.Add(New GradientStop With {.Offset = -0.1, .Color = New MyColor().FromHSL2(ColorHue - 15, ColorSat * 0.8, 91)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 0.4, .Color = New MyColor().FromHSL2(ColorHue, ColorSat * 0.8, 91)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 1.1, .Color = New MyColor().FromHSL2(ColorHue + 15, ColorSat * 0.8, 91)})
                FrmMain.PanForm.Background = Brush
            Else
                FrmMain.PanForm.Background = New MyColor(245, 245, 245)
            End If
            FrmMain.PanForm.Background.Freeze()
        End Sub)
    End Sub
    Friend Sub ThemeCheckAll(EffectSetup As Boolean)
        If Not ThemeCheckOne(Settings.Get(Of Integer)("UiLauncherTheme")) Then Settings.Set("UiLauncherTheme", 0)
        If Not EffectSetup OrElse FrmSetupUI Is Nothing Then Return
        '本地主题移植版独立提供配色，不读写官方赞助或解锁记录。
        For Each Radio In FrmSetupUI.PanLauncherTheme.Children.OfType(Of MyRadioBox)()
            If Radio.Name = "RadioLauncherTheme5Gray" Then Continue For
            Radio.IsEnabled = True
            Radio.Opacity = 1
            Radio.ToolTip = Nothing
        Next
        FrmSetupUI.RadioLauncherTheme5Gray.Visibility = Visibility.Collapsed
        FrmSetupUI.LabLauncherTheme5Unlock.Visibility = Visibility.Collapsed
        FrmSetupUI.LabLauncherTheme8Copy.Visibility = Visibility.Collapsed
        FrmSetupUI.LabLauncherTheme9Copy.Visibility = Visibility.Collapsed
        FrmSetupUI.LabLauncherTheme11Click.Visibility = Visibility.Collapsed
        FrmSetupUI.PanLauncherHide.Visibility = Visibility.Collapsed
    End Sub
    Friend Function ThemeCheckOne(Id As Integer) As Boolean
        Return (Id >= 0 AndAlso Id <= 14) OrElse Id = 42
    End Function
    Friend Function ThemeUnlock(Id As Integer, Optional ShowDoubleHint As Boolean = True, Optional UnlockHint As String = Nothing) As Boolean
        Return False
    End Function

#End Region

#Region "更新"

    Friend Sub UpdateCheckByButton()
        Hint("该版本中不包含更新功能……")
    End Sub

    Friend IsUpdateWaitingRestart As Boolean = False
    Public Sub UpdateRestart(TriggerRestartAndByEnd As Boolean)
    End Sub
    Public Sub UpdateReplace(ProcessId As Integer, OldFileName As String, NewFileName As String, TriggerRestart As Boolean)
    End Sub

    Friend Function DownloadLatestPCL(TargetBuildType As BuildTypes, LoaderToSyncProgress As LoaderBase) As String
        '注意：如果要自行实现这个功能，请换用另一个文件路径，以免与官方版本冲突
        Return $"{Paths.AppDataThenName}UpdateBase.{TargetBuildType}.exe"
    End Function

#End Region

#Region "联网配置"

    ''' <summary>
    ''' 联网获取的配置信息。
    ''' 若获取失败或仍在获取中，可能为 Nothing。
    ''' </summary>
    Public ServerConfig As JObject

    Public ServerLoader As New LoaderTask(Of Integer, Integer)("PCL 配置更新", Sub() Logger.Info("该版本中不包含更新通知功能……"), Priority:=ThreadPriority.BelowNormal) With
        {.ReloadTimeout = 1000 * 60 * 60} '超时 1 小时

#End Region

#Region "赞助等级"

    Public ReadOnly Property CurrentRank As DonationRank
        Get
            Return DonationRank.None
        End Get
    End Property

    Public Sub InputPotatoCode(IsUpdating As Boolean)
    End Sub
    Friend Sub GeneratePotatoCode()
    End Sub

    ''' <summary>
    ''' 获取设备识别码。
    ''' </summary>
    Friend Function GetIdentify() As String
        Using hash = System.Security.Cryptography.SHA256.Create()
            Dim value = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Environment.MachineName & "|" & Environment.UserName))).Replace("-", "").Substring(0, 16)
            Return String.Join("-", Enumerable.Range(0, 4).Select(Function(i) value.Substring(i * 4, 4)))
        End Using
    End Function

#End Region

End Module
