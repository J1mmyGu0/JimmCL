Public Class HorizonVersionList
    Inherits ContentControl

    Private ReadOnly Rows As New StackPanel
    Private ReadOnly StarredRows As New StackPanel
    Private ReadOnly StarredCard As MyCard
    Private ReadOnly Status As TextBlock = PageDownloadLunar.Note("")

    Public Sub New()
        HorizontalContentAlignment = HorizontalAlignment.Stretch
        VerticalContentAlignment = VerticalAlignment.Stretch
        Dim Panel As New StackPanel With {.Margin = New Thickness(25)}
        Dim Body As New StackPanel
        Body.Children.Add(Status)
        Body.Children.Add(Rows)
        StarredCard = PageDownloadLunar.Card(PageDownloadSkin.L("收藏夹"), StarredRows)
        StarredCard.Visibility = Visibility.Collapsed
        Panel.Children.Add(StarredCard)
        Panel.Children.Add(PageDownloadLunar.Card(PageDownloadSkin.L("Horizon 版本"), Body))
        Content = PageDownloadLunar.Scroll(Panel)
    End Sub

    Public Sub ReloadBuilds()
        Rows.Children.Clear()
        StarredRows.Children.Clear()
        StarredCard.Visibility = Visibility.Collapsed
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
        Dim Favorites = HorizonIntegration.FavoriteIds()
        For Each Build In Builds
            Dim Current = Build
            Dim Starred = Favorites.Contains(Current.Tag)
            Dim Row = VersionRow(Current, Starred)
            Rows.Children.Add(Row)
            If Starred Then StarredRows.Children.Add(VersionRow(Current, True))
        Next
        StarredCard.Visibility = If(StarredRows.Children.Count > 0, Visibility.Visible, Visibility.Collapsed)
    End Sub

    Private Function VersionRow(Build As HorizonStore.InstalledBuild, Starred As Boolean) As MyListItem
        Dim Info As String = "Minecraft " & Build.MinecraftVersion & " · JimmCL/.horizionminecraft"
        If Not String.Equals(Build.BuildTag, Build.Tag, StringComparison.OrdinalIgnoreCase) Then Info = "Minecraft " & Build.MinecraftVersion & " · " & PageDownloadSkin.L("同版本实例")
        Dim Row As New MyListItem With {
            .Title = Build.Name, .Info = Info,
            .Tag = Build, .Type = MyListItem.CheckType.Clickable, .MinPaddingRight = 96, .Height = 46,
            .IsScaleAnimationEnabled = False, .Logo = HorizonIntegration.HorizonLogo
        }
        AddHandler Row.Click, Sub(sender, e)
                                  HorizonIntegration.SelectBuild(Build.Tag)
                                  FrmLaunchLeft?.RefreshButtonsUI()
                                  FrmMain.PageBack()
                              End Sub
        Dim StarButton As New MyIconButton With {
            .Logo = If(Starred, Logo.IconButtonLikeFill, Logo.IconButtonLikeLine),
            .ToolTip = PageDownloadSkin.L(If(Starred, "取消收藏", "收藏")), .LogoScale = 1.1
        }
        AddHandler StarButton.Click, Sub()
                                         HorizonIntegration.SetFavorite(Build.Tag, Not Starred)
                                         ReloadBuilds()
                                     End Sub
        Dim CopyButton As New MyIconButton With {
            .Logo = Logo.IconButtonList, .ToolTip = PageDownloadSkin.L("创建同版本实例"), .LogoScale = 1.0
        }
        AddHandler CopyButton.Click, Sub() CreateSameVersion(Build)
        Dim DeleteButton As New MyIconButton With {
            .Logo = Logo.IconButtonDelete, .ToolTip = PageDownloadSkin.L("删除版本"), .LogoScale = 1.0
        }
        AddHandler DeleteButton.Click, Sub() ConfirmDelete(Build)
        Row.Buttons = {StarButton, CopyButton, DeleteButton}
        Return Row
    End Function

    Private Sub CreateSameVersion(Build As HorizonStore.InstalledBuild)
        Try
            Dim Created = HorizonIntegration.Store.CreateInstance(Build)
            Hint(PageDownloadSkin.L("已创建同版本实例：") & Created.Name, HintType.Green)
            ReloadBuilds()
        Catch ex As Exception
            Logger.Error(ex, "创建 Horizon 同版本实例失败")
            Hint(PageDownloadSkin.L("创建同版本实例失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub ConfirmDelete(Build As HorizonStore.InstalledBuild)
        Dim Caption = PageDownloadSkin.L("确定要删除此 Horizon 版本吗？") & vbCrLf & Build.Name & vbCrLf &
            PageDownloadSkin.L("如果这是该构建的最后一个实例，版本文件和已准备的资源会被删除；实例的存档与 Horizon Mod 会保留。")
        If MyMsgBox(Caption, PageDownloadSkin.L("删除 Horizon 版本"), PageDownloadSkin.L("删除"),
                    PageDownloadSkin.L("取消"), IsWarn:=True) <> 1 Then Return
        Try
            HorizonIntegration.DeleteBuild(Build.Tag)
            Hint(PageDownloadSkin.L("Horizon 版本已删除。"), HintType.Green)
            ReloadBuilds()
            FrmLaunchLeft?.RefreshButtonsUI()
        Catch ex As Exception
            Logger.Error(ex, "删除 Horizon 版本失败")
            Hint(PageDownloadSkin.L("删除 Horizon 版本失败：") & ex.Message, HintType.Red)
        End Try
    End Sub

End Class
