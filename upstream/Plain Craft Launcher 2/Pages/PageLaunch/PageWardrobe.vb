Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

Public Class PageWardrobe
    Inherits MyPageRight

    Public ReadOnly Sidebar As New MyPageLeft
    Private ReadOnly Body As New StackPanel With {.Margin = New Thickness(25)}
    Private ReadOnly Status As New TextBlock With {.TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 8, 0, 10)}
    Private ReadOnly Arms As New MyComboBox With {.MinWidth = 160, .Height = 32}
    Private ReadOnly SkinList As New System.Windows.Controls.Primitives.UniformGrid With {.Columns = 2}
    Private ReadOnly Scroll As MyScrollViewer
    Private Current As CancellationTokenSource
    Private CapesSelected As Boolean
    Private Busy As Boolean
    Private DetailPreview As Image
    Public Property SkinTitle As String

    Public Sub New(Optional entry As Wardrobe.SkinItem = Nothing, Optional model As Integer = 0)
        Dim menu As New StackPanel With {.Margin = New Thickness(0, 12, 0, 0)}
        Sidebar.Width = 150
        Sidebar.Children.Add(menu)
        Dim skins As New MyListItem With {.Title = "皮肤", .Logo = "M8,1 L16,1 16,9 8,9 Z M4,10 L20,10 20,22 14,22 14,17 10,17 10,22 4,22 Z", .Type = MyListItem.CheckType.RadioBox, .Height = 36}
        Dim capes As New MyListItem With {.Title = "披风", .Logo = "M7,2 L17,2 22,22 2,22 Z M8,4 L5,20 19,20 16,4 Z", .Type = MyListItem.CheckType.RadioBox, .Height = 36}
        menu.Children.Add(skins)
        menu.Children.Add(capes)
        skins.Checked = True
        AddHandler skins.Check, Sub() ShowSkins()
        AddHandler capes.Check, Sub() ShowCapes()
        Arms.Items.Add(New MyComboBoxItem With {.Content = "按皮肤模型"})
        Arms.Items.Add(New MyComboBoxItem With {.Content = "粗手臂（Steve）"})
        Arms.Items.Add(New MyComboBoxItem With {.Content = "细手臂（Alex）"})
        Arms.SelectedIndex = 0
        AddHandler Arms.SelectionChanged, Sub()
                                             If IsLoaded AndAlso Not CapesSelected Then ShowSkins()
                                         End Sub
        Scroll = New MyScrollViewer With {.Content = Body, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
        Child = Scroll
        If entry Is Nothing Then
            AddHandler Loaded, Sub() ShowSkins()
        Else
            SkinTitle = entry.Name
            ShowSkin(entry, model)
        End If
        AddHandler Unloaded, Sub() Current?.Cancel()
        AddHandler SizeChanged, Sub()
                                    SkinList.Columns = PageDownloadSkin.ColumnCount(ActualWidth)
                                    If DetailPreview IsNot Nothing Then DetailPreview.Height = DetailHeight()
                                End Sub
    End Sub

    Private Function StartPage(capes As Boolean) As CancellationTokenSource
        Current?.Cancel()
        Current?.Dispose()
        Current = New CancellationTokenSource
        CapesSelected = capes
        TryCast(Arms.Parent, Panel)?.Children.Remove(Arms)
        TryCast(Status.Parent, Panel)?.Children.Remove(Status)
        Body.Children.Clear()
        SetStatus("")
        Status.Visibility = Visibility.Collapsed
        Scroll.ScrollToTop()
        Return Current
    End Function

    Private Sub ShowFolder(path As String)
        Try
            IO.Directory.CreateDirectory(path)
            System.Diagnostics.Process.Start(New System.Diagnostics.ProcessStartInfo(path) With {.UseShellExecute = True})
        Catch ex As Exception
            Hint("无法打开文件目录", HintType.Red)
        End Try
    End Sub

    Private Async Sub ImportSkin()
        Dim picker As New Microsoft.Win32.OpenFileDialog With {.Filter = "PNG (*.png)|*.png", .CheckFileExists = True}
        If picker.ShowDialog(FrmMain) <> True Then Return
        Dim slim = Arms.SelectedIndex = 2
        Try
            Await Task.Run(Sub() Wardrobe.Save(Wardrobe.ReadPng(picker.FileName), IO.Path.GetFileNameWithoutExtension(picker.FileName), slim))
            Hint("皮肤已添加到衣柜", HintType.Green)
            If IsLoaded AndAlso Not CapesSelected Then ShowSkins()
        Catch ex As Exception
            Hint("无法添加皮肤，请选择有效的 Minecraft 皮肤 PNG", HintType.Red)
        End Try
    End Sub

    Private Async Sub ShowSkins()
        Dim owner = StartPage(False)
        Dim ct = owner.Token
        Dim controls As New MyCard With {.Title = "皮肤设置", .Margin = New Thickness(0, 0, 0, 15)}
        Dim content As New StackPanel With {.Margin = New Thickness(25, 40, 25, 16)}
        Dim models As New DockPanel With {.Margin = New Thickness(0, 0, 0, 12)}
        Dim modelLabel As New TextBlock With {.Text = "手臂模型", .Margin = New Thickness(0, 0, 16, 0), .VerticalAlignment = VerticalAlignment.Center}
        DockPanel.SetDock(modelLabel, Dock.Left)
        models.Children.Add(modelLabel)
        models.Children.Add(Arms)
        content.Children.Add(models)
        Dim bar As New WrapPanel
        Dim add = PageDownloadSkin.Button("添加皮肤")
        Dim folder = PageDownloadSkin.Button("打开文件目录", 145)
        Dim refresh = PageDownloadSkin.Button("刷新", 85)
        AddHandler add.Click, Sub() ImportSkin()
        AddHandler folder.Click, Sub() ShowFolder(Wardrobe.Folder)
        AddHandler refresh.Click, Sub() ShowSkins()
        bar.Children.Add(add)
        bar.Children.Add(folder)
        bar.Children.Add(refresh)
        content.Children.Add(bar)
        content.Children.Add(Status)
        controls.Children.Add(content)
        Body.Children.Add(controls)
        SkinList.Children.Clear()
        Body.Children.Add(SkinList)
        Dim model = Arms.SelectedIndex
        Try
            Dim entries = Await Task.Run(Function() Wardrobe.Items(If(model = 0, CType(Nothing, Boolean?), model = 2), ct), ct)
            If ct.IsCancellationRequested Then Return
            For Each entry In entries
                Dim card As New MyCard With {.Margin = New Thickness(6), .Cursor = Cursors.Hand}
                Dim panel As New StackPanel With {.Margin = New Thickness(12)}
                panel.Children.Add(PreviewImage(entry.Preview, 225))
                panel.Children.Add(New TextBlock With {.Text = entry.Name, .Tag = "JimmCL.UserData", .TextTrimming = TextTrimming.CharacterEllipsis})
                card.Children.Add(panel)
                AddHandler card.MouseLeftButtonUp, Sub()
                                                      FrmMain.PageChange(New FormMain.PageStackData With {
                                                          .Page = FormMain.PageType.WardrobeDetail,
                                                          .Additional = New PageWardrobe(entry, model)})
                                                  End Sub
                SkinList.Children.Add(card)
            Next
            If entries.Count = 0 Then SetStatus("衣柜里还没有皮肤")
        Catch ex As OperationCanceledException
        Catch ex As Exception
            If Not ct.IsCancellationRequested Then SetStatus("无法读取衣柜")
        End Try
        LauncherPresentation.ApplyTree(Me)
    End Sub

    Private Shared Function PreviewImage(source As ImageSource, height As Double) As Image
        Dim image As New Image With {.Source = source, .Height = height, .Stretch = Stretch.Uniform, .Margin = New Thickness(8)}
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor)
        Return image
    End Function

    Private Sub ShowSkin(entry As Wardrobe.SkinItem, model As Integer)
        StartPage(False)
        Dim row As New Grid
        row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(3, GridUnitType.Star)})
        row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(2, GridUnitType.Star), .MinWidth = 210})
        Dim preview As New MyCard With {.Margin = New Thickness(0, 0, 18, 0), .VerticalAlignment = VerticalAlignment.Top}
        DetailPreview = PreviewImage(entry.Preview, DetailHeight())
        preview.Children.Add(DetailPreview)
        row.Children.Add(preview)
        Dim actionCard As New MyCard With {.VerticalAlignment = VerticalAlignment.Top}
        Dim actions As New StackPanel With {.Margin = New Thickness(20)}
        actions.Children.Add(New TextBlock With {.Text = entry.Name, .Tag = "JimmCL.UserData", .FontSize = 22,
                             .Margin = New Thickness(0, 0, 0, 14), .TextWrapping = TextWrapping.Wrap})
        actionCard.Children.Add(actions)
        Grid.SetColumn(actionCard, 1)
        row.Children.Add(actionCard)
        Dim nameBox As New MyTextBox With {.Text = entry.Name, .MaxLength = 80, .MinHeight = 32, .Margin = New Thickness(0, 0, 0, 10)}
        actions.Children.Add(nameBox)
        Dim rename = PageDownloadSkin.Button("重命名")
        AddHandler rename.Click, Sub()
                                     If String.IsNullOrWhiteSpace(nameBox.Text) Then Return
                                     Try
                                         Wardrobe.RenameSkin(entry.File, nameBox.Text, entry.Slim)
                                         entry.Name = nameBox.Text.Trim()
                                         Hint("皮肤名称已保存", HintType.Green)
                                     Catch ex As Exception
                                         Hint("无法保存皮肤名称", HintType.Red)
                                     End Try
                                 End Sub
        Dim folder = PageDownloadSkin.Button("打开文件目录", 145)
        AddHandler folder.Click, Sub() ShowFolder(IO.Path.GetDirectoryName(entry.File))
        Dim apply = PageDownloadSkin.Button("更换皮肤")
        apply.ColorType = MyButton.ColorState.Highlight
        apply.IsEnabled = Not entry.IsHd
        If entry.IsHd Then SetStatus("高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号")
        AddHandler apply.Click, Sub() ApplySkin(entry, If(model = 0, entry.Slim, model = 2), apply)
        For Each button In {rename, folder, apply}
            button.Width = Double.NaN
            button.HorizontalAlignment = HorizontalAlignment.Stretch
            actions.Children.Add(button)
        Next
        actions.Children.Add(Status)
        Body.Children.Add(row)
        LauncherPresentation.ApplyTree(Me)
    End Sub

    Private Function DetailHeight() As Double
        Return Math.Max(140, Math.Min(470, ActualHeight - 75))
    End Function

    Private Sub SetStatus(message As String)
        Status.Visibility = If(String.IsNullOrEmpty(message), Visibility.Collapsed, Visibility.Visible)
        PageDownloadSkin.Message(Status, message)
    End Sub

    Private Shared Function AccountMatches(uuid As String, token As String) As Boolean
        Return Settings.Get(Of Integer)("LoginType") = CInt(McLoginType.Ms) AndAlso
            Not String.IsNullOrWhiteSpace(token) AndAlso Not String.IsNullOrWhiteSpace(uuid) AndAlso
            Settings.Get(Of String)("CacheMsV2Uuid") = uuid AndAlso Settings.Get(Of String)("CacheMsV2Access") = token
    End Function

    Private Async Sub ApplySkin(entry As Wardrobe.SkinItem, slim As Boolean, button As MyButton)
        If Busy Then Return
        Dim uuid = Settings.Get(Of String)("CacheMsV2Uuid"), token = Settings.Get(Of String)("CacheMsV2Access")
        If Not AccountMatches(uuid, token) Then
            Hint("需要登录微软账号才能应用皮肤哦", HintType.Red)
            Return
        End If
        Dim ct = Current.Token
        Busy = True
        button.IsEnabled = False
        Hint("正在备份旧皮肤并应用新皮肤……", HintType.Blue)
        Try
            Using service As New LittleSkinService
                Dim png = Await Task.Run(Function() Wardrobe.ReadPng(entry.File), ct)
                Await service.ApplyLocal(png, slim, token, uuid, LauncherData.DataDirectory, CancellationToken.None, Function() AccountMatches(uuid, token))
                If AccountMatches(uuid, token) Then
                    Settings.Set("CacheMsV2ProfileJson", service.AppliedProfile)
                    Dim profile = JObject.Parse(service.AppliedProfile)
                    Dim active = TryCast(profile("skins"), JArray)?.FirstOrDefault(Function(s) CStr(s("state")) = "ACTIVE")
                    If active IsNot Nothing Then
                        WriteIni(PathTemp & "Cache\Skin\IndexMs.ini", uuid, CStr(active("url")))
                        PageLaunchLeft.SkinMs.Start(IsForceRestart:=True)
                    End If
                End If
            End Using
            If Not ct.IsCancellationRequested Then Hint("皮肤已更换", HintType.Green)
        Catch ex As OperationCanceledException
        Catch ex As Exception
            If Not ct.IsCancellationRequested Then Hint("更换皮肤失败，请检查账号和网络", HintType.Red)
        Finally
            button.IsEnabled = True
            Busy = False
        End Try
    End Sub

    Private Async Sub SetCape(id As String, button As MyButton)
        If Busy Then Return
        Dim uuid = Settings.Get(Of String)("CacheMsV2Uuid"), token = Settings.Get(Of String)("CacheMsV2Access")
        If Not AccountMatches(uuid, token) Then Return
        Busy = True
        button.IsEnabled = False
        Dim ct = Current.Token
        Try
            Using service As New LittleSkinService
                Await service.ChangeCape(id, token, uuid, CancellationToken.None, Function() AccountMatches(uuid, token))
            End Using
            If Not ct.IsCancellationRequested AndAlso AccountMatches(uuid, token) Then
                Hint(If(id Is Nothing, "披风已取下", "披风已更换"), HintType.Green)
                ShowCapes()
            End If
        Catch ex As Exception
            If Not ct.IsCancellationRequested Then
                Hint("无法更换披风，请检查账号和网络", HintType.Red)
                button.IsEnabled = True
            End If
        Finally
            Busy = False
        End Try
    End Sub

    Private Async Sub ShowCapes()
        Dim owner = StartPage(True)
        Dim ct = owner.Token
        Dim controlCard As New MyCard With {.Title = "披风", .Margin = New Thickness(0, 0, 0, 15)}
        Dim controls As New StackPanel With {.Margin = New Thickness(25, 40, 25, 15)}
        Dim remove = PageDownloadSkin.Button("取下披风", 135)
        remove.IsEnabled = False
        remove.HorizontalAlignment = HorizontalAlignment.Left
        AddHandler remove.Click, Sub() SetCape(Nothing, remove)
        controls.Children.Add(remove)
        controls.Children.Add(Status)
        controlCard.Children.Add(controls)
        Body.Children.Add(controlCard)
        Dim uuid = Settings.Get(Of String)("CacheMsV2Uuid"), token = Settings.Get(Of String)("CacheMsV2Access")
        If Not AccountMatches(uuid, token) Then
            SetStatus("请登录微软账号查看披风")
            Return
        End If
        SetStatus("正在读取披风……")
        Try
            Using service As New LittleSkinService
                Dim profile = Await service.Profile(token, uuid, ct)
                ct.ThrowIfCancellationRequested()
                If Not AccountMatches(uuid, token) Then Return
                Dim capes = TryCast(profile("capes"), JArray)
                If capes Is Nothing OrElse capes.Count = 0 Then
                    SetStatus("当前账号没有披风")
                    Return
                End If
                remove.IsEnabled = capes.Any(Function(cape) CStr(cape("state")) = "ACTIVE")
                SetStatus("")
                Dim tiles As New WrapPanel
                Body.Children.Add(tiles)
                For Each cape In capes
                    Dim card As New MyCard With {.Width = 175, .Margin = New Thickness(6)}
                    Dim panel As New StackPanel With {.Margin = New Thickness(10)}
                    Dim image = PreviewImage(Nothing, 100)
                    panel.Children.Add(image)
                    panel.Children.Add(New TextBlock With {.Text = CStr(cape("alias")), .Tag = "JimmCL.UserData", .TextWrapping = TextWrapping.Wrap})
                    Dim active = CStr(cape("state")) = "ACTIVE"
                    Dim equip = PageDownloadSkin.Button(If(active, "正在使用", "装备披风"))
                    equip.Width = Double.NaN
                    equip.Margin = New Thickness(0, 10, 0, 0)
                    equip.IsEnabled = Not active
                    Dim capeId = CStr(cape("id"))
                    AddHandler equip.Click, Sub() SetCape(capeId, equip)
                    panel.Children.Add(equip)
                    card.Children.Add(panel)
                    tiles.Children.Add(card)
                    Try
                        Dim bytes = Await service.MinecraftTexture(CStr(cape("url")), ct)
                        ct.ThrowIfCancellationRequested()
                        If Not AccountMatches(uuid, token) Then Return
                        image.Source = LittleSkinService.DecodeImage(bytes)
                    Catch ex As OperationCanceledException
                        Throw
                    Catch ex As Exception
                        ' Keep the owned cape and its name visible if its texture fails.
                    End Try
                Next
            End Using
            LauncherPresentation.ApplyTree(Me)
        Catch ex As OperationCanceledException
        Catch ex As Exception
            If Not ct.IsCancellationRequested Then SetStatus("无法读取披风，请检查账号和网络")
        End Try
    End Sub
End Class
