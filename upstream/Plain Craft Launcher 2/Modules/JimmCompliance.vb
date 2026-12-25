''' <summary>
''' Fork-specific policy for JimmCL 1.3.007b.
''' Legacy (offline) launch is blocked regardless of how it was selected or persisted.
''' </summary>
Public Module JimmCompliance
    Public Const OfflineLaunchBlockedTitle As String = "离线启动已禁用"
    Public Const OfflineLaunchBlockedMessage As String = "由于相关因素，不允许再使用离线启动"

    ''' <summary>
    ''' Shows the compliance notice and returns True so every caller fails closed.
    ''' </summary>
    Public Function BlockOfflineLaunch() As Boolean
        MyMsgBoxPreserveText(OfflineLaunchBlockedMessage, OfflineLaunchBlockedTitle)
        Return True
    End Function
End Module
