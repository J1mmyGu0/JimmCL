Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

Partial Public Class PageInstanceMod
    ' Use the instance page, including its actual rows, filter counts, gestures and selection bar.
    Private ReadOnly PluginServer As JimmServerStore.Profile
    Private ReadOnly PluginStore As JimmServerStore
    Private PluginBusy As Boolean
    Private ReadOnly BtnPluginRefresh As MyIconButton
    Private ReadOnly BtnEmptyRefresh As MyIconButton
    Friend ReadOnly Property ServerName As String
        Get
            Return PluginServer.Name
        End Get
    End Property

    Friend Sub New(store As JimmServerStore, server As JimmServerStore.Profile)
        Me.New(Nothing, store, server)
        BtnPluginRefresh = CreatePluginRefresh()
        BtnEmptyRefresh = CreatePluginRefresh()
        PanListBack.Children.Add(BtnPluginRefresh)
        PanEmpty.Children.Add(BtnEmptyRefresh)
    End Sub

    ' Keep refresh inside the visible card so it shares the native page transition.
    Private Function CreatePluginRefresh() As MyIconButton
        Dim button As New MyIconButton With {
            .Logo = Logo.IconButtonRefresh, .LogoScale = 0.85, .ToolTip = PluginText("刷新"),
            .Width = 28, .Height = 28, .Margin = New Thickness(0, 13, 15, 0),
            .HorizontalAlignment = HorizontalAlignment.Right, .VerticalAlignment = VerticalAlignment.Top}
        System.Windows.Automation.AutomationProperties.SetName(button, CStr(button.ToolTip))
        AddHandler button.Click, AddressOf RefreshSelf
        Return button
    End Function

    Private Class LocalPlugin
        Inherits LocalResourceFile
        Public ReadOnly Metadata As JimmServerPlugins.Entry
        Public Sub New(folder As String, item As JimmServerPlugins.Entry)
            MyBase.New(New IO.FileInfo(IO.Path.Combine(folder, item.FileName)))
            Metadata = item
            Display = item.Name
            Version = If(String.IsNullOrWhiteSpace(item.Version), Nothing, item.Version)
            Description = item.Description
        End Sub
    End Class

    Private Shared Function ItemKey(item As LocalResourceFile) As String
        ' A conflict such as example.jar + example.jar.disabled must stay individually selectable.
        Return If(TypeOf item Is LocalPlugin, item.File.Name, item.EnabledName)
    End Function

    Private Shared Function PluginText(value As String) As String
        Return LauncherPresentation.Translate(value, LauncherPresentation.CurrentLanguage())
    End Function

    ' Keep catalog metadata outside the server. Never infer a project from a similar JAR name.
    Private Shared Function PluginCachePath(id As String, file As FileInfo) As String
        Dim name = If(file.Name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase),
                      Path.GetFileNameWithoutExtension(file.Name), file.Name)
        Return Path.Combine(PathTemp, "Cache", "ServerPlugins", id, name & ".json")
    End Function

    Friend Shared Sub RememberPluginProject(id As String, target As String, project As ResourceProject)
        If project Is Nothing Then Return
        Try
            Dim file As New FileInfo(target)
            Dim cache = PluginCachePath(id, file)
            Dim data = project.ToJson()
            data("JarLength") = file.Length
            data("JarWritten") = file.LastWriteTimeUtc.Ticks
            Directory.CreateDirectory(Path.GetDirectoryName(cache))
            IO.File.WriteAllText(cache, data.ToString(Newtonsoft.Json.Formatting.None))
        Catch ex As Exception
            Logger.Warn(ex, "保存插件项目信息失败")
        End Try
    End Sub

    Private Sub ReadPlugins(loader As LoaderTask(Of String, List(Of LocalResourceFile)))
        Dim folder = PluginStore.PluginFolder(PluginServer)
        Dim entries As New List(Of LocalResourceFile)
        For Each item In JimmServerPlugins.List(folder)
            If loader.IsCanceled Then Return
            Dim local As New LocalPlugin(folder, item)
            entries.Add(local)
            Try
                Dim cache = PluginCachePath(PluginServer.Id, local.File)
                If Not IO.File.Exists(cache) Then Continue For
                Dim data = JObject.Parse(IO.File.ReadAllText(cache))
                If CLng(data("JarLength")) = local.File.Length AndAlso CLng(data("JarWritten")) = local.File.LastWriteTimeUtc.Ticks Then
                    local.Project = New ResourceProject(data)
                End If
            Catch ex As Exception
                Logger.Warn(ex, "读取插件项目信息失败")
            End Try
        Next
        loader.Output = entries
    End Sub

    Private Sub InitPluginControls()
        SearchBox.HintText = PluginText("搜索插件名称 / 描述 / 作者 / 文件名")
        BtnManageDownload.Text = "下载新插件"
        LabEmptyTitle.Text = PluginText("尚未安装插件")
        LabEmptyDescription.Text = PluginText("你可以下载新的插件，或者从已经下载好的文件安装插件。")
        BtnHintDownload.Text = "下载插件"
        BtnHintInstall.Text = "从文件安装"
        BtnHintOpen.Text = "打开插件文件夹"
        Load.Text = "正在加载插件列表"
        BtnSelectUpdate.Visibility = Visibility.Collapsed
        UpdatePluginState(PluginStore.IsRunning(PluginServer))
    End Sub

    Friend Sub UpdatePluginState(running As Boolean)
        Dim editable = Not running AndAlso Not PluginBusy
        BtnManageInstall.IsEnabled = editable
        BtnManageSelectAll.IsEnabled = editable
        BtnHintInstall.IsEnabled = editable
        BtnSelectDelete.IsEnabled = editable
        BtnSelectEnable.IsEnabled = editable AndAlso ModItems.Values.Any(Function(row) row.Checked AndAlso Not row.Entry.IsEnabled)
        BtnSelectDisable.IsEnabled = editable AndAlso ModItems.Values.Any(Function(row) row.Checked AndAlso row.Entry.IsEnabled)
        Dim reason = If(running, PluginText("请先停服再管理插件。新下载的插件将在下次启动时加载。"), Nothing)
        BtnManageInstall.ToolTip = reason
        BtnHintInstall.ToolTip = reason
        BtnManageDownload.ToolTip = reason
        BtnHintDownload.ToolTip = reason
    End Sub

    Private Sub PluginInstalled()
        RunInUi(Sub()
                    If IsLoaded AndAlso Not PluginBusy Then ReloadModList(True)
                End Sub)
    End Sub

    Private Sub PluginServerEnded(id As String)
        If id <> PluginServer.Id OrElse Dispatcher.HasShutdownStarted Then Return
        Dispatcher.BeginInvoke(New Action(Sub() UpdatePluginState(PluginStore.IsRunning(PluginServer))))
    End Sub

    Private Sub DownloadPlugins()
        PageResource.TargetPluginServer = PluginServer
        PageResource.TargetName = SearchBox.Text
        FrmMain.PageChange(FormMain.PageType.Download, FormMain.PageSubType.DownloadPlugin)
        If FrmMain.PageCurrent.Page <> FormMain.PageType.Download Then
            PageResource.TargetPluginServer = Nothing
            PageResource.TargetName = Nothing
        End If
    End Sub

    Private Sub InstallPlugins(files As IEnumerable(Of String))
        ApplyPluginChanges(files.Select(Function(source) New Action(Of String)(Sub(folder) JimmServerPlugins.Install(folder, source))).ToList())
    End Sub

    Private Sub ChangePlugins(files As IEnumerable(Of LocalResourceFile), enable As Boolean?)
        If PluginStore.IsRunning(PluginServer) Then
            Hint(PluginText("请先停服再管理插件。新下载的插件将在下次启动时加载。"))
            Return
        End If
        Dim items = files.Cast(Of LocalPlugin)().Select(Function(entry) entry.Metadata).ToList()
        If items.Count = 0 Then Return
        If Not enable.HasValue Then
            Dim message = String.Format(PluginText("将选中的 {0} 个插件移至回收站？插件配置和数据会保留。"), items.Count) &
                          vbCrLf & String.Join(vbCrLf, items.Take(8).Select(Function(p) p.FileName)) & If(items.Count > 8, vbCrLf & "…", "")
            If MyMsgBox(message, "删除插件", "删除", "取消", IsWarn:=True) <> 1 Then Return
        End If
        ApplyPluginChanges(items.Select(Function(entry) New Action(Of String)(
            Sub(folder)
                If enable.HasValue Then
                    JimmServerPlugins.SetEnabled(folder, entry, enable.Value)
                Else
                    JimmServerPlugins.Remove(folder, entry)
                End If
            End Sub)).ToList())
    End Sub

    Private Async Sub ApplyPluginChanges(changes As List(Of Action(Of String)))
        If PluginBusy OrElse changes.Count = 0 Then Return
        If PluginStore.IsRunning(PluginServer) Then
            Hint(PluginText("请先停服再管理插件。新下载的插件将在下次启动时加载。"))
            Return
        End If
        PluginBusy = True
        IsEnabled = False
        Try
            Dim failed As New List(Of String)
            Await Task.Run(
                Sub()
                    Dim folder = PluginStore.PluginFolder(PluginServer)
                    For Each change In changes
                        Try
                            change(folder)
                        Catch ex As Exception
                            failed.Add(ex.Message)
                        End Try
                    Next
                End Sub)
            If failed.Count > 0 Then MyMsgBox(String.Join(vbCrLf, failed.Distinct().Take(8)), "部分插件未能处理")
        Catch ex As Exception
            Hint(ex.Message, HintType.Red)
        Finally
            PluginBusy = False
            IsEnabled = True
            If IsLoaded Then ReloadModList(True)
        End Try
    End Sub
End Class
