using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace JimmCL.Desktop;

internal static class LauncherChrome
{
    const int EdgeSize = 10;
    const int CornerSize = 13;

    public static Grid Create(Window window, Border frame, Control? overlay = null) =>
        Create(window, frame, overlay, OperatingSystem.IsMacOS());

    internal static Grid Create(Window window, Border frame, Control? overlay, bool nativeBorder)
    {
        window.CanResize = true;
        window.CanMaximize = true;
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
            Color = Color.Parse("#66000000"), CenterTransparent = true, Child = frame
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

        void UpdateFrame()
        {
            bool expanded = window.WindowState is WindowState.Maximized or WindowState.FullScreen;
            frame.Margin = new Thickness(expanded ? 0 : EdgeSize);
            frame.CornerRadius = new CornerRadius(expanded ? 0 : 12);
            shadow.ShadowRadius = expanded ? 0 : EdgeSize;
            shadow.CornerRadius = frame.CornerRadius;
            foreach (var grip in grips) grip.IsVisible = !expanded && window.CanResize;
        }
        UpdateFrame();
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty || e.Property == Window.CanResizeProperty)
                UpdateFrame();
        };
        return root;
    }

    public static void AttachTitleBar(Window window, Control header) =>
        header.PointerPressed += (_, e) => DragTitleBar(window, e);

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
