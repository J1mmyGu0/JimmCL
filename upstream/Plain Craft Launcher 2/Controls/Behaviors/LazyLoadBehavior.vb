Public Class LazyLoadBehavior

    ''' <summary>
    ''' 指定首次进入 ScrollViewer 的可视范围时执行的操作。
    ''' </summary>
    Public Shared Sub OnFirstEnterScrollViewerViewport(obj As DependencyObject, value As Action)
        obj.SetValue(IsInViewportProperty, value)
    End Sub

    Private Shared ReadOnly IsInViewportProperty As DependencyProperty =
        DependencyProperty.RegisterAttached("IsInViewport", GetType(Action), GetType(LazyLoadBehavior),
        New PropertyMetadata(Nothing, AddressOf OnIsInViewportChanged))

    '同一列表共用一次 LayoutUpdated 和父容器到视口的变换。隐藏、筛掉或移出树的行不参加检查。
    Private Shared ReadOnly Groups As New Runtime.CompilerServices.ConditionalWeakTable(Of UIElement, PendingRows)
    Private Shared ReadOnly GroupProperty As DependencyProperty =
        DependencyProperty.RegisterAttached("Group", GetType(PendingRows), GetType(LazyLoadBehavior))

    Private Shared Sub OnIsInViewportChanged(d As DependencyObject, e As DependencyPropertyChangedEventArgs)
        Dim Element = TryCast(d, FrameworkElement)
        If Element Is Nothing Then Return
        If e.OldValue IsNot Nothing Then
            RemoveHandler Element.IsVisibleChanged, AddressOf VisibilityChanged
            Unregister(Element)
        End If
        If e.NewValue IsNot Nothing Then
            AddHandler Element.IsVisibleChanged, AddressOf VisibilityChanged
            If Element.IsVisible Then Register(Element)
        End If
    End Sub

    Private Shared Sub VisibilityChanged(sender As Object, e As DependencyPropertyChangedEventArgs)
        Dim Element = DirectCast(sender, FrameworkElement)
        If Element.IsVisible Then
            Register(Element)
        Else
            Unregister(Element)
        End If
    End Sub

    Private Shared Sub Register(Element As FrameworkElement)
        Dim Parent = If(TryCast(VisualTreeHelper.GetParent(Element), UIElement), Element)
        Dim Group = Groups.GetValue(Parent, Function(Container) New PendingRows(Container))
        Element.SetValue(GroupProperty, Group)
        Group.Add(Element)
    End Sub

    Private Shared Sub Unregister(Element As FrameworkElement)
        Dim Group = TryCast(Element.GetValue(GroupProperty), PendingRows)
        If Group Is Nothing Then Return
        Element.ClearValue(GroupProperty)
        Group.Remove(Element)
    End Sub

    Private Class PendingRows
        Private ReadOnly Container As UIElement
        Private ReadOnly Rows As New HashSet(Of FrameworkElement)

        Public Sub New(Container As UIElement)
            Me.Container = Container
        End Sub

        Public Sub Add(Element As FrameworkElement)
            If Rows.Add(Element) AndAlso Rows.Count = 1 Then AddHandler Container.LayoutUpdated, AddressOf CheckViewport
        End Sub

        Public Sub Remove(Element As FrameworkElement)
            If Rows.Remove(Element) AndAlso Rows.Count = 0 Then RemoveHandler Container.LayoutUpdated, AddressOf CheckViewport
        End Sub

        Private Sub CheckViewport(sender As Object, e As EventArgs)
            Dim Scroll = FindParentScrollViewer(Container)
            If Scroll Is Nothing Then Return
            Dim Viewport As New Rect(0, 0, Scroll.ViewportWidth, Scroll.ViewportHeight)
            Dim ToViewport = Container.TransformToAncestor(Scroll)
            Dim Ready As List(Of FrameworkElement) = Nothing
            For Each Element In Rows
                Dim Size = Element.RenderSize
                If Size.Width < Double.Epsilon Then Continue For
                Dim Bounds As Rect
                If VisualTreeHelper.GetTransform(Element) Is Nothing AndAlso Element IsNot Container Then
                    Dim Offset = VisualTreeHelper.GetOffset(Element)
                    Bounds = ToViewport.TransformBounds(New Rect(New Point(Offset.X, Offset.Y), Size))
                Else
                    '有单独变换的行（例如入场动画）保留完整坐标转换。
                    Bounds = Element.TransformToAncestor(Scroll).TransformBounds(New Rect(New Point(), Size))
                End If
                If Not Viewport.IntersectsWith(Bounds) Then Continue For
                If Ready Is Nothing Then Ready = New List(Of FrameworkElement)
                Ready.Add(Element)
            Next
            '初始化虚拟行会直接替换父容器的子元素，遍历结束后再逐个执行。
            If Ready Is Nothing Then Return
            For Each Element In Ready
                If Element.GetValue(GroupProperty) IsNot Me Then Continue For
                Dim Callback = DirectCast(Element.GetValue(IsInViewportProperty), Action)
                Element.ClearValue(IsInViewportProperty)
                Callback.Invoke()
            Next
        End Sub
    End Class

    Private Shared Function FindParentScrollViewer(d As DependencyObject) As ScrollViewer
        While d IsNot Nothing
            If TypeOf d Is ScrollViewer Then Return CType(d, ScrollViewer)
            d = VisualTreeHelper.GetParent(d)
        End While
        Return Nothing
    End Function

End Class
