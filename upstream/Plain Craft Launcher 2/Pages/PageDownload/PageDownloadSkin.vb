Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Controls.Primitives

Public Class PageDownloadSkin
    Inherits MyPageRight
    Private ReadOnly Service As LittleSkinService
    Private ReadOnly SearchBox As New MyTextBox With {.HintText = "搜索皮肤名称"}
    Private ReadOnly SortBox As New MyComboBox
    Private ReadOnly SourceBox As New MyComboBox
    Private ReadOnly Tiles As New UniformGrid With {.Columns = 2}
    Private ReadOnly Status As New TextBlock With {.TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(5, 10, 5, 15)}
    Private ReadOnly Prev As MyButton
    Private ReadOnly NextButton As MyButton
    Private ReadOnly PageLabel As New TextBlock With {.VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(15, 0, 15, 8)}
    Private Cancellation As CancellationTokenSource
    Private PageNumber As Integer = 1
    Private Keyword As String = ""
    Private Sort As String = "likes"
    Private HasResults As Boolean
    Public Shared Function L(text As String) As String
        Return LauncherPresentation.Translate(text, LauncherPresentation.CurrentLanguage())
    End Function
    Public Shared Sub Message(target As TextBlock, source As String)
        target.Text = LauncherPresentation.Caption(target, "Text", source)
    End Sub
    Public Shared Function Button(text As String, Optional width As Double = 120) As MyButton
        Return New MyButton With {.Text = text, .Width = width, .Height = 36, .Margin = New Thickness(0, 0, 10, 8)}
    End Function
    Public Sub New(Optional client As LittleSkinService = Nothing)
        Service = If(client, New LittleSkinService)
        Dim panel As New StackPanel With {.Margin = New Thickness(25)}
        Dim searchCard As New MyCard With {.Title = "搜索皮肤", .Margin = New Thickness(0, 0, 0, 15)}
        Dim searchPanel As New StackPanel With {.Margin = New Thickness(25, 40, 25, 15)}
        Dim filters As New Grid With {.Margin = New Thickness(0, 0, 0, 11)}
        filters.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        filters.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(2, GridUnitType.Star)})
        filters.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        filters.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star), .MinWidth = 110})
        filters.RowDefinitions.Add(New RowDefinition With {.Height = New GridLength(28)})
        filters.RowDefinitions.Add(New RowDefinition With {.Height = New GridLength(10)})
        filters.RowDefinitions.Add(New RowDefinition With {.Height = New GridLength(28)})

        SourceBox.Items.Add(New MyComboBoxItem With {.Content = "LittleSkin", .Tag = "littleskin"})
        SourceBox.SelectedIndex = 0
        SortBox.Items.Add(New MyComboBoxItem With {.Content = "收藏最多", .Tag = "likes"})
        SortBox.Items.Add(New MyComboBoxItem With {.Content = "最新上传", .Tag = "time"})
        SortBox.SelectedIndex = 0
        AddFilter(filters, "名称", SearchBox, 0, 0)
        AddFilter(filters, "来源", SourceBox, 0, 2, 20)
        AddFilter(filters, "排序", SortBox, 2, 0)

        Dim actions As New WrapPanel
        Dim search = Button("搜索", 140)
        search.ColorType = MyButton.ColorState.Highlight
        Dim reset = Button("重置条件", 140)
        AddHandler reset.Click, Sub()
                                    SearchBox.Text = ""
                                    SourceBox.SelectedIndex = 0
                                    SortBox.SelectedIndex = 0
                                End Sub
        actions.Children.Add(search)
        actions.Children.Add(reset)
        searchPanel.Children.Add(filters)
        searchPanel.Children.Add(actions)
        searchCard.Children.Add(searchPanel)
        panel.Children.Add(searchCard)
        panel.Children.Add(Status)
        panel.Children.Add(Tiles)
        Dim paging As New WrapPanel With {.HorizontalAlignment = HorizontalAlignment.Center, .Margin = New Thickness(0, 16, 0, 0)}
        Prev = Button("上一页", 100) : NextButton = Button("下一页", 100)
        paging.Children.Add(Prev) : paging.Children.Add(PageLabel) : paging.Children.Add(NextButton) : panel.Children.Add(paging)
        Child = New MyScrollViewer With {.Content = panel, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
        AddHandler search.Click, Sub() BeginSearch()
        AddHandler SearchBox.KeyDown, Sub(s, e)
                                         If e.Key = Key.Enter Then BeginSearch()
                                     End Sub
        AddHandler Prev.Click, Sub()
                                   If PageNumber > 1 Then PageNumber -= 1 : RefreshSkins()
                               End Sub
        AddHandler NextButton.Click, Sub()
                                         PageNumber += 1 : RefreshSkins()
                                     End Sub
        AddHandler SizeChanged, Sub() Tiles.Columns = ColumnCount(ActualWidth)
        AddHandler Loaded, Sub()
                               If Not HasResults Then RefreshSkins()
                           End Sub
        AddHandler Unloaded, Sub()
                                 If Cancellation IsNot Nothing Then Cancellation.Cancel()
                             End Sub
        LauncherPresentation.ApplyTree(Me)
    End Sub
    Private Shared Sub AddFilter(grid As Grid, label As String, input As FrameworkElement, row As Integer, column As Integer, Optional left As Double = 0)
        Dim caption As New TextBlock With {.Text = label, .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(left, 0, 12, 0)}
        Grid.SetRow(caption, row)
        Grid.SetColumn(caption, column)
        Grid.SetRow(input, row)
        Grid.SetColumn(input, column + 1)
        grid.Children.Add(caption)
        grid.Children.Add(input)
    End Sub

    Public Shared Function ColumnCount(width As Double) As Integer
        Return Math.Max(2, CInt(Math.Floor(Math.Max(0, width - 50) / 220)))
    End Function
    Private Sub BeginSearch()
        Dim source = TryCast(SourceBox.SelectedItem, ComboBoxItem)
        Dim order = TryCast(SortBox.SelectedItem, ComboBoxItem)
        If source Is Nothing OrElse CStr(source.Tag) <> "littleskin" OrElse order Is Nothing Then Return
        Keyword = SearchBox.Text.Trim()
        Sort = CStr(order.Tag)
        PageNumber = 1 : RefreshSkins()
    End Sub
    Public Async Sub RefreshSkins()
        If Cancellation IsNot Nothing Then Cancellation.Cancel()
        Dim owner As New CancellationTokenSource
        Cancellation = owner
        Prev.IsEnabled = False : NextButton.IsEnabled = False
        Message(Status, "正在加载皮肤……")
        Tiles.Children.Clear() : HasResults = False
        Try
            Dim result = Await Service.Search(Keyword, Sort, PageNumber, owner.Token)
            owner.Token.ThrowIfCancellationRequested()
            Message(Status, If(result.Entries.Count = 0, "没有找到皮肤，试试其他名称吧", ""))
            PageLabel.Text = PageNumber.ToString()
            Prev.IsEnabled = PageNumber > 1 : NextButton.IsEnabled = result.HasNext
            Dim loads As New List(Of Task)
            For Each skin In result.Entries
                Dim body As New StackPanel
                Dim image As New Image With {.Height = 225, .Stretch = Stretch.Uniform, .Margin = New Thickness(10)}
                body.Children.Add(image)
                body.Children.Add(New TextBlock With {.Text = skin.Name, .Tag = "JimmCL.UserData", .TextTrimming = TextTrimming.CharacterEllipsis, .ToolTip = New TextBlock With {.Text = skin.Name, .Tag = "JimmCL.UserData"}, .FontSize = 15, .Margin = New Thickness(16, 5, 16, 15)})
                Dim card As New MyCard With {.Margin = New Thickness(6, 6, 6, 10), .Cursor = Cursors.Hand}
                card.Children.Add(body)
                AddHandler card.MouseLeftButtonUp, Sub()
                                                        Dim detail As New PageSkinDetail(skin, Service)
                                                        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.SkinDetail, .Additional = {skin.Name, detail}})
                                                    End Sub
                Tiles.Children.Add(card)
                loads.Add(LoadImage(image, skin.Id, owner.Token))
            Next
            Await Task.WhenAll(loads)
            If Not owner.IsCancellationRequested Then HasResults = True
        Catch ex As OperationCanceledException
            If Not owner.IsCancellationRequested Then Message(Status, "连接超时，请重试")
        Catch ex As Exception
            If Not owner.IsCancellationRequested Then Message(Status, "无法加载皮肤，请检查网络后重试") : Prev.IsEnabled = PageNumber > 1
        Finally
            If Cancellation Is owner Then Cancellation = Nothing
            owner.Dispose()
        End Try
    End Sub
    Private Async Function LoadImage(target As Image, id As Integer, ct As CancellationToken) As Task
        Try
            Dim source = Await Service.Image(id, False, ct)
            If Not ct.IsCancellationRequested Then target.Source = source
        Catch ex As Exception
            If Not ct.IsCancellationRequested Then target.ToolTip = L("预览图加载失败，点击查看详情")
        End Try
    End Function
End Class

Public Class PageSkinDetail
    Inherits MyPageRight
    Private ReadOnly Service As LittleSkinService
    Private Skin As LittleSkinEntry
    Private Const DetailPadding As Double = 25
    Private Const PreviewPadding As Double = 15
    Private ReadOnly Preview As New Image With {.Stretch = Stretch.Uniform, .VerticalAlignment = VerticalAlignment.Top, .Margin = New Thickness(PreviewPadding)}
    Private ReadOnly Avatar As New Image With {.Width = 48, .Height = 48, .Margin = New Thickness(0, 0, 12, 0)}
    Private ReadOnly Status As New TextBlock With {.TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 12, 0, 0)}
    Private ReadOnly ApplyButton As MyButton = PageDownloadSkin.Button("应用皮肤", 190)
    Private ReadOnly SaveButton As MyButton = PageDownloadSkin.Button("下载皮肤图片", 190)
    Private ReadOnly WardrobeButton As MyButton = PageDownloadSkin.Button("添加到衣柜", 190)
    Private Cancellation As CancellationTokenSource
    Private Applying As Boolean
    Public Sub New(entry As LittleSkinEntry, client As LittleSkinService)
        Skin = entry : Service = client
        Dim panel As New Grid With {.Margin = New Thickness(DetailPadding)}
        panel.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(3, GridUnitType.Star)})
        panel.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(2, GridUnitType.Star), .MinWidth = 230})
        Dim card As New MyCard With {.Margin = New Thickness(0, 0, 25, 0), .VerticalAlignment = VerticalAlignment.Top}
        card.Children.Add(Preview) : panel.Children.Add(card)
        Dim info As New StackPanel With {.Margin = New Thickness(5, 20, 5, 20)}
        Grid.SetColumn(info, 1) : panel.Children.Add(info)
        info.Children.Add(New TextBlock With {.Text = entry.Name, .Tag = "JimmCL.UserData", .FontSize = 24, .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 0, 0, 25)})
        Dim author As New StackPanel With {.Orientation = Orientation.Horizontal, .Margin = New Thickness(0, 0, 0, 20)}
        author.Children.Add(Avatar)
        author.Children.Add(New TextBlock With {.Text = entry.Author, .Tag = "JimmCL.UserData", .FontSize = 16, .VerticalAlignment = VerticalAlignment.Center, .TextWrapping = TextWrapping.Wrap, .MaxWidth = 190})
        info.Children.Add(author)
        Dim favorites As New StackPanel With {.Orientation = Orientation.Horizontal, .Margin = New Thickness(0, 0, 0, 25)}
        favorites.Children.Add(New TextBlock With {.Text = "收藏数"})
        favorites.Children.Add(New TextBlock With {.Text = " · " & entry.Likes.ToString("N0") & "   " & If(entry.Model = "alex", "Alex", "Steve")})
        info.Children.Add(favorites)
        ApplyButton.HorizontalAlignment = HorizontalAlignment.Left : SaveButton.HorizontalAlignment = HorizontalAlignment.Left
        ApplyButton.ColorType = MyButton.ColorState.Highlight
        info.Children.Add(ApplyButton) : info.Children.Add(SaveButton)
        WardrobeButton.HorizontalAlignment = HorizontalAlignment.Left
        info.Children.Add(WardrobeButton)
        Dim original = PageDownloadSkin.Button("查看原网站", 190)
        original.HorizontalAlignment = HorizontalAlignment.Left : info.Children.Add(original) : info.Children.Add(Status)
        Child = New MyScrollViewer With {.Content = panel, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
        AddHandler original.Click, Sub() System.Diagnostics.Process.Start(New System.Diagnostics.ProcessStartInfo(entry.SiteUrl) With {.UseShellExecute = True})
        AddHandler SaveButton.Click, AddressOf SaveSkin
        AddHandler WardrobeButton.Click, AddressOf AddToWardrobe
        AddHandler ApplyButton.Click, AddressOf ApplySkin
        AddHandler Loaded, AddressOf LoadDetails
        AddHandler Unloaded, Sub()
                                 If Cancellation IsNot Nothing AndAlso Not Applying Then Cancellation.Cancel()
                             End Sub
        LauncherPresentation.ApplyTree(Me)
    End Sub
    Protected Overrides Function MeasureOverride(constraint As Size) As Size
        If Not Double.IsInfinity(constraint.Height) Then
            Preview.MaxHeight = Math.Max(0, constraint.Height - 2 * (DetailPadding + PreviewPadding))
        End If
        Return MyBase.MeasureOverride(constraint)
    End Function

    Private Async Sub LoadDetails(sender As Object, e As RoutedEventArgs)
        If Applying Then Return
        If Cancellation IsNot Nothing Then Cancellation.Cancel()
        Cancellation = New CancellationTokenSource
        Dim ct = Cancellation.Token
        ApplyButton.IsEnabled = False : SaveButton.IsEnabled = False
        Try
            Skin = Await Service.Details(Skin, ct)
            ApplyButton.IsEnabled = Not Skin.IsHd : SaveButton.IsEnabled = True
            If Skin.IsHd Then PageDownloadSkin.Message(Status, "高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号")
            Dim previewTask = Service.Image(Skin.Id, False, ct), avatarTask = Service.Image(Skin.AuthorId, True, ct)
            Await Task.WhenAll(previewTask, avatarTask)
            Preview.Source = Await previewTask
            Avatar.Source = Await avatarTask
        Catch ex As OperationCanceledException
        Catch ex As Exception
            PageDownloadSkin.Message(Status, "部分内容加载失败，返回后可重试")
        End Try
    End Sub
    Private Async Sub AddToWardrobe()
        WardrobeButton.IsEnabled = False
        Try
            Dim bytes = Await Service.SkinFile(Skin, Cancellation.Token)
            Await Task.Run(Sub() Wardrobe.Save(bytes, Skin.Name, Skin.Model = "alex"))
            PageDownloadSkin.Message(Status, "皮肤已添加到衣柜")
        Catch ex As OperationCanceledException
        Catch ex As Exception
            PageDownloadSkin.Message(Status, "无法添加皮肤，请检查 PNG 格式或网络")
        Finally
            WardrobeButton.IsEnabled = True
        End Try
    End Sub

    Private Async Sub SaveSkin(sender As Object, e As EventArgs)
        Dim path = Dialogs.SaveFile(PageDownloadSkin.L("下载皮肤图片"), "LittleSkin-" & Skin.Id & ".png", filter:={("png", "PNG")})
        If String.IsNullOrWhiteSpace(path) Then Return
        SaveButton.IsEnabled = False
        Try
            Dim bytes = Await Service.SkinFile(Skin, Cancellation.Token)
            Await Task.Run(Sub()
                               LittleSkinService.DecodeImage(bytes)
                               Dim temporary = path & "." & Guid.NewGuid().ToString("N") & ".tmp"
                               Try
                                   IO.File.WriteAllBytes(temporary, bytes)
                                   If IO.File.Exists(path) Then
                                       IO.File.Replace(temporary, path, Nothing)
                                   Else
                                       IO.File.Move(temporary, path)
                                   End If
                               Finally
                                   If IO.File.Exists(temporary) Then IO.File.Delete(temporary)
                               End Try
                           End Sub)
            PageDownloadSkin.Message(Status, "皮肤图片已保存")
        Catch ex As OperationCanceledException
        Catch ex As Exception
            PageDownloadSkin.Message(Status, "下载失败，请检查网络或保存位置")
        Finally
            SaveButton.IsEnabled = True
        End Try
    End Sub
    Private Async Sub ApplySkin(sender As Object, e As EventArgs)
        If Applying Then Return
        If Settings.Get(Of Integer)("LoginType") <> CInt(McLoginType.Ms) OrElse String.IsNullOrWhiteSpace(Settings.Get(Of String)("CacheMsV2Access")) Then
            MyMsgBox(PageDownloadSkin.L("需要登录微软账号才能应用皮肤哦"), PageDownloadSkin.L("应用皮肤")) : Return
        End If
        ApplyButton.IsEnabled = False : Applying = True
        PageDownloadSkin.Message(Status, "正在备份旧皮肤并应用新皮肤……")
        Try
            Dim uuid = Settings.Get(Of String)("CacheMsV2Uuid"), token = Settings.Get(Of String)("CacheMsV2Access")
            Dim backup = Await Service.Apply(Skin, token, uuid, LauncherData.DataDirectory, Cancellation.Token,
                Function() Settings.Get(Of Integer)("LoginType") = CInt(McLoginType.Ms) AndAlso Settings.Get(Of String)("CacheMsV2Uuid") = uuid AndAlso Settings.Get(Of String)("CacheMsV2Access") = token)
            PageDownloadSkin.Message(Status, "皮肤已应用，旧皮肤备份位置：" & Environment.NewLine & backup)
            If Settings.Get(Of String)("CacheMsV2Uuid") = uuid Then
                Settings.Set("CacheMsV2ProfileJson", Service.AppliedProfile)
                Dim profile = Newtonsoft.Json.Linq.JObject.Parse(Service.AppliedProfile)
                Dim active = CType(profile("skins"), Newtonsoft.Json.Linq.JArray).FirstOrDefault(Function(s) CStr(s("state")) = "ACTIVE")
                If active IsNot Nothing Then
                    Dim url = CStr(active("url"))
                    Await Task.Run(Sub() WriteIni(PathTemp & "Cache\Skin\IndexMs.ini", uuid, url))
                    If Settings.Get(Of String)("CacheMsV2Uuid") = uuid Then PageLaunchLeft.SkinMs.Start(IsForceRestart:=True)
                End If
            End If
        Catch ex As UnauthorizedAccessException
            PageDownloadSkin.Message(Status, "登录已过期，请重新登录微软账号后重试")
        Catch ex As Exception
            PageDownloadSkin.Message(Status, "应用未完成，请检查网络和备份目录；若请求中断，请先检查当前皮肤再重试")
        Finally
            ApplyButton.IsEnabled = True : Applying = False
        End Try
    End Sub
End Class
