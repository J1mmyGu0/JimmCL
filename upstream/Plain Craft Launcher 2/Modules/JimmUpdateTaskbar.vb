''' <summary>
''' 将 JimmCL 自更新下载挂接到下载悬浮球与任务管理列表。
''' </summary>
Public Class JimmUpdateTaskbar
    Private Sub New()
    End Sub

    ''' <summary>
    ''' 在 UI 线程创建并启动一个更新下载任务。
    ''' 若界面尚未初始化，则返回 Nothing，由调用方退回无任务的下载。
    ''' </summary>
    Public Shared Function Start(Title As String, Detail As String, TotalBytes As Long, CancelAction As Action) As JimmUpdateTask
        Try
            If Application.Current Is Nothing OrElse ModMain.FrmMain Is Nothing Then Return Nothing
            Dim Result As JimmUpdateTask = Nothing
            RunInUiWait(
            Sub()
                Try
                    Dim DownloadLoader As New JimmUpdateDownloadLoader With {.Name = Detail, .CancelAction = CancelAction}
                    Dim Entry As New LoaderCombo(Of Object)(Title, New LoaderBase() {DownloadLoader})
                    Entry.Start()
                    DownloadLoader.Start()
                    LoaderTaskbarAdd(Entry)
                    FrmMain.BtnExtraDownload.ShowRefresh()
                    If FrmMain.IsLoaded Then FrmMain.BtnExtraDownload.Ribble()
                    Result = New JimmUpdateTask(Entry, DownloadLoader, TotalBytes)
                Catch ex As Exception
                    Logger.Warn(ex, "启动 JimmCL 更新下载任务失败")
                    Result = Nothing
                End Try
            End Sub)
            Return Result
        Catch ex As Exception
            Logger.Warn(ex, "启动 JimmCL 更新下载任务失败")
            Return Nothing
        End Try
    End Function
End Class

''' <summary>
''' 一个正在进行的 JimmCL 更新下载任务，由自更新器报告进度与最终状态。
''' </summary>
Public NotInheritable Class JimmUpdateTask
    Friend ReadOnly Entry As LoaderCombo(Of Object)
    Friend ReadOnly DownloadLoader As JimmUpdateDownloadLoader
    Private ReadOnly TotalBytes As Long

    Friend Sub New(Entry As LoaderCombo(Of Object), DownloadLoader As JimmUpdateDownloadLoader, TotalBytes As Long)
        Me.Entry = Entry
        Me.DownloadLoader = DownloadLoader
        Me.TotalBytes = TotalBytes
    End Sub

    ''' <summary>
    ''' 报告当前下载尝试已经读取的字节数。备用源重试时应重新从 0 开始报告。
    ''' </summary>
    Public Sub ReportProgress(Bytes As Long)
        Try
            If TotalBytes <= 0 OrElse DownloadLoader.State <> LoadState.Loading Then Return
            Dim Value As Double = Bytes / CDbl(TotalBytes)
            If Value < 0 Then Value = 0
            If Value > 0.999 Then Value = 0.999 ' 校验与暂存完成后才显示 100%
            DownloadLoader.Progress = Value
        Catch ex As Exception
            Logger.Warn(ex, "刷新 JimmCL 更新下载任务进度失败")
        End Try
    End Sub

    ''' <summary>
    ''' 标记更新已经下载、校验并完成暂存。
    ''' </summary>
    Public Sub Complete()
        Try
            SyncLock DownloadLoader.LockState
                If DownloadLoader.State <> LoadState.Loading AndAlso DownloadLoader.State <> LoadState.Waiting Then Return
                DownloadLoader.Progress = 1
                DownloadLoader.State = LoadState.Finished
            End SyncLock
        Catch ex As Exception
            Logger.Warn(ex, "标记 JimmCL 更新下载任务完成失败")
        End Try
    End Sub

    ''' <summary>
    ''' 标记更新下载失败，并在任务管理中保留失败详情。
    ''' </summary>
    Public Sub Fail(ex As Exception)
        Try
            SyncLock DownloadLoader.LockState
                If DownloadLoader.State <> LoadState.Loading AndAlso DownloadLoader.State <> LoadState.Waiting Then Return
                DownloadLoader.Error = If(ex, New Exception("Update failed"))
                DownloadLoader.State = LoadState.Failed
            End SyncLock
        Catch bridgeError As Exception
            Logger.Warn(bridgeError, "标记 JimmCL 更新下载任务失败状态时出错")
        End Try
    End Sub

    ''' <summary>
    ''' 放弃本次更新任务（例如用户关闭了自动更新），不视为失败。
    ''' </summary>
    Public Sub Dismiss()
        Try
            SyncLock DownloadLoader.LockState
                If DownloadLoader.State <> LoadState.Loading AndAlso DownloadLoader.State <> LoadState.Waiting Then Return
                DownloadLoader.State = LoadState.Canceled
            End SyncLock
        Catch ex As Exception
            Logger.Warn(ex, "关闭 JimmCL 更新下载任务失败")
        End Try
    End Sub
End Class

''' <summary>
''' 自更新下载专用的 Loader，进度由自更新器直接报告。
''' </summary>
Friend Class JimmUpdateDownloadLoader
    Inherits LoaderBase

    Public CancelAction As Action

    Public Overrides Sub Start(Optional Input As Object = Nothing, Optional IsForceRestart As Boolean = False)
        SyncLock LockState
            If State = LoadState.Waiting Then State = LoadState.Loading
        End SyncLock
    End Sub

    Public Overrides Sub Cancel()
        Dim Notify As Boolean = False
        Try
            SyncLock LockState
                If State = LoadState.Waiting OrElse State = LoadState.Loading Then
                    State = LoadState.Canceled
                    Notify = True
                End If
            End SyncLock
        Catch ex As Exception
            Logger.Warn(ex, "取消 JimmCL 更新下载任务失败")
        End Try
        If Not Notify Then Return
        Try
            CancelAction?.Invoke()
        Catch ex As Exception
            Logger.Warn(ex, "通知取消 JimmCL 更新下载失败")
        End Try
    End Sub

    Public Overrides Sub Failed(ex As Exception)
        SyncLock LockState
            If State <> LoadState.Waiting AndAlso State <> LoadState.Loading Then Return
            [Error] = ex
            State = LoadState.Failed
        End SyncLock
    End Sub
End Class
