Public Class PageDataMigration
    Inherits MyPageRight
    Public Sub New()
        Dim panel As New StackPanel With {.Margin = New Thickness(25)}
        Dim card As New MyCard With {.Title = "从 PCL 导入", .Margin = New Thickness(0, 0, 0, 15)}
        Dim body As New StackPanel With {.Margin = New Thickness(25, 40, 25, 20)}
        body.Children.Add(New TextBlock With {.Text = "将原 PCL 文件夹中的外观设置、背景图片、音乐、自定义主页和标题图片复制到 JimmCL，并导入 PCL 的游戏文件夹路径；保留已有设置与文件，不修改原数据。账号和登录令牌不会导入，请在 JimmCL 重新登录。游戏文件不会搬动。", .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 0, 0, 15)})
        Dim input As New MyTextBox With {.Text = Path.Combine(Paths.Base, "PCL"), .HintText = "原 PCL 文件夹", .MinHeight = 28}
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
                                                    run.IsEnabled = False : preview.IsEnabled = False
                                                    Try
                                                        Dim source = input.Text
                                                        Dim result = Await System.Threading.Tasks.Task.Run(Function() LauncherData.Import(source, LauncherData.DataDirectory, isPreview))
                                                        If Not isPreview Then IniClearCache(Path.Combine(LauncherData.DataDirectory, "Setup.ini"))
                                                        Dim en = LauncherPresentation.CurrentLanguage() = "en-US"
                                                        Dim foldersTotal = result.FoldersImported + result.FoldersPreserved + result.FoldersRejected
                                                        Dim folderSummary = If(foldersTotal = 0, "", If(en, "; game folders: added " & result.FoldersImported & ", existing " & result.FoldersPreserved & ", unavailable " & result.FoldersRejected, "；游戏文件夹：新增 " & result.FoldersImported & " 个，已存在 " & result.FoldersPreserved & " 个，不可用 " & result.FoldersRejected & " 个"))
                                                        status.Text = If(en, If(isPreview, "Preview", "Imported") & ": " & result.Copied & "; preserved: " & result.Preserved & "; skipped: " & result.Rejected & folderSummary & ". Restart JimmCL after importing.", If(isPreview, "可导入", "已导入") & "：" & result.Copied & "；保留已有文件：" & result.Preserved & "；跳过：" & result.Rejected & folderSummary & "。导入后请重启 JimmCL。")
                                                    Catch ex As Exception
                                                        status.Text = ex.Message
                                                    Finally
                                                        run.IsEnabled = True : preview.IsEnabled = True
                                                    End Try
                                                End Sub
        AddHandler preview.Click, Sub() execute(True)
        AddHandler run.Click, Sub() execute(False)
        buttons.Children.Add(browse) : buttons.Children.Add(preview) : buttons.Children.Add(run)
        body.Children.Add(input) : body.Children.Add(buttons) : body.Children.Add(status)
        card.Children.Add(body) : panel.Children.Add(card)
        Child = New MyScrollViewer With {.Content = panel, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
        LauncherPresentation.ApplyTree(Me)
    End Sub
End Class
