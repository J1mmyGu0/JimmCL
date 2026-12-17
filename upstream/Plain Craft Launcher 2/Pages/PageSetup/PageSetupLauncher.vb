Public Class PageSetupLanguage
    Inherits MyPageRight

    Public Sub New()
        Dim panel As New StackPanel With {.Margin = New Thickness(25, 25, 25, 10)}
        Dim scroll As New MyScrollViewer With {.Content = panel, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
        NameScope.SetNameScope(Me, New NameScope())
        RegisterName("SettingsScroll", scroll)
        PanScroll = "SettingsScroll"
        Child = scroll
        LauncherPresentation.InstallLanguageSettings(panel)
    End Sub
End Class

Public Class PageSetupUpdates
    Inherits MyPageRight

    Public Enum UpdateSource
        Automatic
        GitHub
        GitCode
    End Enum

    Public Shared Property DetectedSource As Integer
    Public Shared Property Status As String = "尚未检查更新"
    Public Shared Event StatusChanged()

    Public Shared Sub ReportStatus(value As String)
        Status = value
        RaiseEvent StatusChanged()
    End Sub

    Private ReadOnly StatusLabel As New TextBlock With {.TextWrapping = TextWrapping.Wrap, .Opacity = 0.74, .Margin = New Thickness(0, 4, 0, 0)}

    Public Sub New()
        Dim panel As New StackPanel With {.Margin = New Thickness(25, 25, 25, 10)}
        Dim scroll As New MyScrollViewer With {.Content = panel, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
        NameScope.SetNameScope(Me, New NameScope())
        RegisterName("SettingsScroll", scroll)
        PanScroll = "SettingsScroll"
        Child = scroll

        Dim options As New StackPanel With {.Margin = New Thickness(21, 38, 21, 14)}
        AddSelector(options, "更新来源", "SystemJimmUpdateSource", {"智能检测", "GitHub", "GitCode"})
        AddSelector(options, "自动更新设置", "SystemJimmUpdateMode", {"后台下载并在退出后自动更新", "自动检查，仅提醒我", "关闭自动更新检查"})
        Dim settingsCard As New MyCard With {.Title = "更新设置", .Margin = New Thickness(0, 0, 0, 14)}
        settingsCard.Children.Add(options)
        panel.Children.Add(settingsCard)

        Dim versionPanel As New StackPanel With {.Margin = New Thickness(21, 18, 21, 16)}
        Dim header As New DockPanel()
        Dim icon As New Image With {.Source = New Media.Imaging.BitmapImage(New Uri("pack://application:,,,/Plain Craft Launcher 2;component/Images/Branding/JimmCL.png")), .Width = 48, .Height = 48, .Margin = New Thickness(0, 0, 14, 0), .VerticalAlignment = VerticalAlignment.Center}
        DockPanel.SetDock(icon, Dock.Left)
        header.Children.Add(icon)
        Dim details As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
        details.Children.Add(New TextBlock With {.Text = "JimmCL " & JimmBranding.VersionLabel, .FontSize = 19, .FontWeight = FontWeights.SemiBold, .TextWrapping = TextWrapping.Wrap})
        details.Children.Add(StatusLabel)
        header.Children.Add(details)
        versionPanel.Children.Add(header)

        Dim actions As New WrapPanel With {.Margin = New Thickness(0, 13, 0, 0)}
        Dim check As New MyButton With {.Text = "检查更新", .Width = 145, .Height = 34, .Margin = New Thickness(0, 0, 8, 6), .ColorType = MyButton.ColorState.Highlight}
        AddHandler check.Click, Sub() UpdateCheckByButton()
        actions.Children.Add(check)
        Dim notes As New MyButton With {.Text = "查看更新日志", .Width = 145, .Height = 34, .Margin = New Thickness(0, 0, 0, 6)}
        AddHandler notes.Click, Sub()
                                    Dim source = CType(Settings.Get(Of Integer)("SystemJimmUpdateSource"), UpdateSource)
                                    If source = UpdateSource.Automatic Then source = CType(DetectedSource, UpdateSource)
                                    OpenWebsite(If(source = UpdateSource.GitCode, "https://gitcode.com/J1mmyGu0/JimmCL/releases", "https://github.com/J1mmyGu0/JimmCL/releases"))
                                End Sub
        actions.Children.Add(notes)
        versionPanel.Children.Add(actions)
        Dim versionCard As New MyCard
        versionCard.Children.Add(versionPanel)
        panel.Children.Add(versionCard)
        RefreshStatus()
        SettingService.RefreshSettings(Me)
        AddHandler Loaded, Sub()
                               SettingService.RefreshSettings(Me)
                               AddHandler StatusChanged, AddressOf RefreshStatus
                               RefreshStatus()
                           End Sub
        AddHandler Unloaded, Sub() RemoveHandler StatusChanged, AddressOf RefreshStatus
    End Sub

    Private Sub RefreshStatus()
        StatusLabel.Text = Status
    End Sub

    Private Shared Sub AddSelector(panel As StackPanel, label As String, key As String, captions As IEnumerable(Of String))
        Dim row As New Grid With {.Margin = New Thickness(0, 0, 0, 8)}
        row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(143)})
        row.ColumnDefinitions.Add(New ColumnDefinition)
        row.Children.Add(New TextBlock With {.Text = label, .TextWrapping = TextWrapping.Wrap, .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(0, 0, 10, 0)})
        Dim combo As New MyComboBox With {.Height = 30, .Name = key}
        For Each optionText As String In captions
            combo.Items.Add(New MyComboBoxItem With {.Content = optionText})
        Next
        SettingService.SetKey(combo, key)
        Grid.SetColumn(combo, 1)
        row.Children.Add(combo)
        panel.Children.Add(row)
    End Sub
End Class
