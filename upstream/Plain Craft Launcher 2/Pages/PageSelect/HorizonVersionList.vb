Public Class HorizonVersionList
    Inherits ContentControl

    Private ReadOnly Rows As New StackPanel
    Private ReadOnly Status As TextBlock = PageDownloadLunar.Note("")

    Public Sub New()
        HorizontalContentAlignment = HorizontalAlignment.Stretch
        VerticalContentAlignment = VerticalAlignment.Stretch
        Dim Panel As New StackPanel With {.Margin = New Thickness(25)}
        Dim Body As New StackPanel
        Body.Children.Add(Status)
        Body.Children.Add(Rows)
        Panel.Children.Add(PageDownloadLunar.Card("Horizon 版本", Body))
        Content = PageDownloadLunar.Scroll(Panel)
    End Sub

    Public Sub ReloadBuilds()
        Rows.Children.Clear()
        Dim Builds As List(Of HorizonStore.InstalledBuild)
        Try
            Builds = HorizonIntegration.Store.GetInstalledBuilds()
        Catch ex As Exception
            Logger.Error(ex, "读取 Horizon 已安装版本失败")
            PageDownloadSkin.Message(Status, "读取 Horizon 版本失败，请重试。")
            Status.Visibility = Visibility.Visible
            Return
        End Try
        If Builds.Count = 0 Then
            PageDownloadSkin.Message(Status, "尚未安装 Horizon 版本。请先在资源页的 Horizon 页面下载。")
            Status.Visibility = Visibility.Visible
            Return
        End If
        Status.Visibility = Visibility.Collapsed
        For Each Build In Builds
            Dim Row As New MyListItem With {
                .Title = Build.Name, .Info = "Minecraft " & Build.MinecraftVersion & " · JimmCL/.horizionminecraft",
                .Tag = Build, .Type = MyListItem.CheckType.Clickable, .MinPaddingRight = 55, .Height = 46,
                .IsScaleAnimationEnabled = False, .Logo = HorizonIntegration.HorizonLogo
            }
            AddHandler Row.Click, Sub(sender, e)
                                      HorizonIntegration.SelectBuild(Build.Tag)
                                      FrmLaunchLeft?.RefreshButtonsUI()
                                      FrmMain.PageBack()
                                  End Sub
            Rows.Children.Add(Row)
        Next
    End Sub

End Class
