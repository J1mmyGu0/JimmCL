Imports System.ComponentModel
Imports System.Windows.Media.Animation

'星空蓝标题栏。每层只生成一次雪点，WPF 只移动整层，不需要逐帧更新控件。
Public Class TitleSnow
    Inherits Grid

    Private Const TileWidth As Double = 896
    Private Const TileHeight As Double = 96
    Private ReadOnly Motion As New Storyboard()
    Private Host As Window
    Private Running As Boolean

    Private Sub OnLoaded() Handles Me.Loaded
        Host = Window.GetWindow(Me)
        If Host IsNot Nothing Then AddHandler Host.StateChanged, AddressOf OnWindowStateChanged
        AddHandler SystemParameters.StaticPropertyChanged, AddressOf OnSystemChanged
        RefreshMotion()
    End Sub

    Private Sub OnUnloaded() Handles Me.Unloaded
        RemoveHandler SystemParameters.StaticPropertyChanged, AddressOf OnSystemChanged
        If Host IsNot Nothing Then RemoveHandler Host.StateChanged, AddressOf OnWindowStateChanged
        Host = Nothing
        StopMotion()
    End Sub

    Private Sub OnWindowStateChanged(sender As Object, e As EventArgs)
        RefreshMotion()
    End Sub

    Private Sub OnSystemChanged(sender As Object, e As PropertyChangedEventArgs)
        If e.PropertyName = NameOf(SystemParameters.ClientAreaAnimation) Then RefreshMotion()
    End Sub

    Friend Sub RefreshMotion() Handles Me.IsVisibleChanged
        If Not IsLoaded OrElse Not IsVisible OrElse (Host IsNot Nothing AndAlso Host.WindowState = WindowState.Minimized) Then
            StopMotion()
            Return
        End If
        If Children.Count = 0 Then
            Dim rng As New Random(42)
            AddLayer(rng, 128, 0.55, 48, 15.9, 2.5, 3.8)
            AddLayer(rng, 94, 0.72, 68, 10.2, -3.5, 2.7)
            AddLayer(rng, 64, 0.92, 88, 7.4, 4.0, 3.2)
            AddLayer(rng, 32, 1.2, 115, 5.3, 5.5, 2.3)
            Timeline.SetDesiredFrameRate(Motion, 30)
        End If
        If Not SystemParameters.ClientAreaAnimation OrElse AniSpeed > 10 Then
            StopMotion()
        ElseIf Not Running Then
            Motion.Begin(Me, True)
            Running = True
        End If
    End Sub

    Private Sub StopMotion()
        If Not Running Then Return
        Motion.Remove(Me)
        Running = False
    End Sub

    Private Sub AddLayer(rng As Random, count As Integer, radius As Double, alpha As Integer,
                         fallSeconds As Double, drift As Double, swaySeconds As Double)
        Dim dots As New DrawingGroup()
        Using dc = dots.Open()
            For i = 1 To count
                Dim r = radius * (0.75 + rng.NextDouble() * 0.5)
                Dim center As New Point(r + rng.NextDouble() * (TileWidth - 2 * r),
                                        r + rng.NextDouble() * (TileHeight - 2 * r))
                Dim opacity = CByte(alpha * (0.65 + 0.5 * rng.NextDouble()))
                dc.DrawEllipse(New SolidColorBrush(Color.FromArgb(opacity, 255, 255, 255)), Nothing, center, r, r)
            Next
        End Using
        Dim tile As New Rect(0, 0, TileWidth, TileHeight)
        Dim brush As New DrawingBrush(dots) With {
            .ViewboxUnits = BrushMappingMode.Absolute, .Viewbox = tile,
            .ViewportUnits = BrushMappingMode.Absolute, .Viewport = tile, .TileMode = TileMode.Tile
        }
        RenderOptions.SetCachingHint(brush, CachingHint.Cache)
        brush.Freeze()

        '多铺一行，垂直位移恰好为一块纹理的高度，循环时不会跳动。
        Dim pad = Math.Ceiling(Math.Abs(drift))
        Dim layer As New Border With {.Background = brush, .Margin = New Thickness(-pad, -TileHeight, -pad, 0),
                                      .RenderTransform = New TranslateTransform()}
        Children.Add(layer)
        Dim fall As New DoubleAnimation(0, TileHeight, TimeSpan.FromSeconds(fallSeconds)) With {
            .RepeatBehavior = RepeatBehavior.Forever}
        Dim sway As New DoubleAnimation(-drift, drift, TimeSpan.FromSeconds(swaySeconds)) With {
            .AutoReverse = True, .RepeatBehavior = RepeatBehavior.Forever,
            .EasingFunction = New SineEase With {.EasingMode = EasingMode.EaseInOut}}
        '直接以 Transform 为目标会让时钟驱动副本，需从实际控件定位变换。
        Storyboard.SetTarget(fall, layer)
        Storyboard.SetTargetProperty(fall, New PropertyPath("(0).(1)", UIElement.RenderTransformProperty, TranslateTransform.YProperty))
        Storyboard.SetTarget(sway, layer)
        Storyboard.SetTargetProperty(sway, New PropertyPath("(0).(1)", UIElement.RenderTransformProperty, TranslateTransform.XProperty))
        Motion.Children.Add(fall)
        Motion.Children.Add(sway)
    End Sub
End Class
