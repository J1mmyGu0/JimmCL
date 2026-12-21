Partial Public Class PageLinkServers
    Private Sub OpenPlugins() Handles BtnPlugins.Click
        If Busy OrElse Selected Is Nothing Then Return
        Try
            FrmMain.PageChange(New FormMain.PageStackData With {
                .Page = FormMain.PageType.ServerPlugins, .Additional = New PageInstanceMod(Store, Selected)})
        Catch ex As Exception
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

End Class
