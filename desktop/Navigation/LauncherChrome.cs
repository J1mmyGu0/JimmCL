using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using System.Runtime.CompilerServices;

namespace JimmCL.Desktop;

internal static class LauncherChrome
{
    const int EdgeSize = 10;
    const int CornerSize = 13;
    internal static readonly AttachedProperty<double> RadiusProperty =
        AvaloniaProperty.RegisterAttached<MainWindow,Window,double>("LauncherRadius",6);
    internal static readonly AttachedProperty<double> TitleBarHeightProperty =
        AvaloniaProperty.RegisterAttached<MainWindow,Window,double>("TitleBarHeight");
    sealed class GlassFrame(Action<bool,double> update)
    {
        internal void Update(bool enabled,double radius) => update(enabled,radius);
    }
    static readonly ConditionalWeakTable<Window,GlassFrame> glassFrames = new();

    internal static void SetGlassFrame(Window window,bool enabled,double radius)
    {
        if (glassFrames.TryGetValue(window,out var state)) state.Update(enabled,radius);
    }

    public static Grid Create(Window window, Border frame, Control? overlay = null) =>
        Create(window, frame, overlay, OperatingSystem.IsMacOS());

    internal static Grid Create(Window window, Border frame, Control? overlay, bool nativeBorder)
    {
        window.CanResize = true;
        window.CanMaximize = false;
        window.Background = Brushes.Transparent;
        window.TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        // Avalonia.Native drops NSWindowStyleMaskResizable for None, and its
        // BeginResizeDrag is a no-op. BorderOnly keeps AppKit's resize handles,
        // corners and shadow without adding a second title bar.
        window.WindowDecorations = nativeBorder ? WindowDecorations.BorderOnly : WindowDecorations.None;
        var root = new Grid();
        if (nativeBorder)
        {
            frame.Margin = default;
            frame.CornerRadius = default;
            root.Children.Add(frame);
            if (overlay != null) root.Children.Add(overlay);
            return root;
        }

        var shadow = new MyDropShadow
        {
            Color = Color.Parse("#21000000"), CenterTransparent = true, Child = frame
        };
        root.Children.Add(shadow);
        if (overlay != null) root.Children.Add(overlay);
        var grips = new List<Border>(8);
        // Add corners last so the long sides cannot mask the diagonal handles.
        foreach (var edge in new[] { WindowEdge.North, WindowEdge.South, WindowEdge.West, WindowEdge.East,
                     WindowEdge.NorthWest, WindowEdge.NorthEast, WindowEdge.SouthWest, WindowEdge.SouthEast })
        {
            var grip = CreateGrip(window, edge);
            root.Children.Add(grip);
            grips.Add(grip);
        }

        bool glass = false;
        var nativeClip = new WindowsWindowClip();
        void RefreshNativeClip()
        {
            bool expanded = window.WindowState is WindowState.Maximized or WindowState.FullScreen;
            if (glass) nativeClip.Update(window,expanded ? 0 : frame.CornerRadius.TopLeft);
            else nativeClip.Reset();
        }
        void UpdateFrame()
        {
            bool expanded = window.WindowState is WindowState.Maximized or WindowState.FullScreen;
            // Native acrylic fills the HWND, including transparent pixels.
            // Its resize grips therefore belong inside the visible frame;
            // a transparent shadow gutter would itself become a grey rectangle.
            frame.Margin = new Thickness(expanded || glass ? 0 : EdgeSize);
            frame.CornerRadius = new CornerRadius(expanded ? 0 : window.GetValue(RadiusProperty));
            shadow.ShadowRadius = expanded || glass ? 0 : EdgeSize;
            shadow.CornerRadius = frame.CornerRadius;
            foreach (var grip in grips)
            {
                grip.IsVisible = !expanded && window.CanResize;
                if (grip.HorizontalAlignment != HorizontalAlignment.Stretch &&
                    grip.VerticalAlignment != VerticalAlignment.Stretch)
                {
                    double size = glass ? Math.Max(CornerSize,frame.CornerRadius.TopLeft) : CornerSize;
                    grip.Width = grip.Height = size;
                    grip.Clip = size > CornerSize ? CornerGripClip((WindowEdge)grip.Tag!,size) : null;
                }
            }
            RefreshNativeClip();
        }
        glassFrames.Add(window,new GlassFrame((enabled,radius) =>
        {
            glass = enabled;
            // Keep the same radius source for both modes, including live slider edits.
            radius = double.IsFinite(radius) ? Math.Clamp(radius,0,32) : 6;
            if (window.GetValue(RadiusProperty) == radius) UpdateFrame();
            else window.SetCurrentValue(RadiusProperty,radius);
        }));
        UpdateFrame();
        window.Opened += (_,_) => RefreshNativeClip();
        window.ScalingChanged += (_,_) => RefreshNativeClip();
        window.Closed += (_,_) => { glassFrames.Remove(window); nativeClip.Dispose(); };
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty || e.Property == Window.CanResizeProperty || e.Property == RadiusProperty)
                UpdateFrame();
            else if (e.Property == TopLevel.ClientSizeProperty) RefreshNativeClip();
        };
        return root;
    }

    // Preserve the original 13 DIP corner target. Larger rounded windows only
    // extend it along the existing 10 DIP edge strips, never across caption
    // buttons or page controls inside the corner's bounding square.
    internal static Geometry CornerGripClip(WindowEdge edge,double size)
    {
        bool right = edge is WindowEdge.NorthEast or WindowEdge.SouthEast;
        bool bottom = edge is WindowEdge.SouthWest or WindowEdge.SouthEast;
        Point Transform(double x,double y) => new(right ? size-x : x,bottom ? size-y : y);
        var clip = new StreamGeometry();
        using(var path = clip.Open())
        {
            path.BeginFigure(Transform(0,0),true);
            foreach(var point in new (double X,double Y)[] { (size,0),(size,EdgeSize),
                (CornerSize,EdgeSize),(CornerSize,CornerSize),(EdgeSize,CornerSize),(EdgeSize,size),(0,size) })
                path.LineTo(Transform(point.X,point.Y));
            path.EndFigure(true);
        }
        return clip;
    }

    public static void AttachTitleBar(Window window, Control header)
    {
        header.PointerPressed += (_, e) => DragTitleBar(window, e);
        // A companion can replace its header or grow it in place when a
        // contact is pinned. Publish its measured height in logical units.
        header.SizeChanged += (_, e) =>
        {
            if (e.HeightChanged && TopLevel.GetTopLevel(header) == window)
                window.SetCurrentValue(TitleBarHeightProperty,e.NewSize.Height);
        };
    }

    internal static void DragTitleBar(Window window, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(window).Properties.IsLeftButtonPressed ||
            e.Source is Visual source && source.GetSelfAndVisualAncestors().Any(x => x is Button))
            return;
        // Don't forward repeated presses to the native window manager either.
        e.Handled = true;
        if (e.ClickCount == 1) window.BeginMoveDrag(e);
    }

    static Border CreateGrip(Window window, WindowEdge edge)
    {
        var grip = new Border
        {
            Tag = edge, Background = Brushes.Transparent,
            HorizontalAlignment = edge switch
            {
                WindowEdge.West or WindowEdge.NorthWest or WindowEdge.SouthWest => HorizontalAlignment.Left,
                WindowEdge.East or WindowEdge.NorthEast or WindowEdge.SouthEast => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Stretch
            },
            VerticalAlignment = edge switch
            {
                WindowEdge.North or WindowEdge.NorthWest or WindowEdge.NorthEast => VerticalAlignment.Top,
                WindowEdge.South or WindowEdge.SouthWest or WindowEdge.SouthEast => VerticalAlignment.Bottom,
                _ => VerticalAlignment.Stretch
            },
            Cursor = new Cursor(edge switch
            {
                WindowEdge.West or WindowEdge.East => StandardCursorType.SizeWestEast,
                WindowEdge.North or WindowEdge.South => StandardCursorType.SizeNorthSouth,
                WindowEdge.NorthWest or WindowEdge.SouthEast => StandardCursorType.TopLeftCorner,
                _ => StandardCursorType.TopRightCorner
            })
        };
        bool horizontal = grip.HorizontalAlignment == HorizontalAlignment.Stretch;
        bool vertical = grip.VerticalAlignment == VerticalAlignment.Stretch;
        if (!horizontal) grip.Width = vertical ? EdgeSize : CornerSize;
        if (!vertical) grip.Height = horizontal ? EdgeSize : CornerSize;
        grip.PointerPressed += (_, e) =>
        {
            if (e.Handled || !window.CanResize || window.WindowState != WindowState.Normal ||
                !e.GetCurrentPoint(window).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            window.BeginResizeDrag(edge, e);
        };
        return grip;
    }
}
