using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop;
using System.Runtime.InteropServices;

internal static class WindowChromeChecks
{
    internal static void CheckRadius(Window window, double radius, Action<bool,string> require, string label)
    {
        if (window.WindowDecorations != WindowDecorations.None) return;
        var shadow = ((Grid)window.Content!).Children.OfType<MyDropShadow>().Single();
        require(shadow.Child is Border frame && frame.CornerRadius == new CornerRadius(radius) &&
            shadow.CornerRadius == frame.CornerRadius, label + " outer frame and shadow");
    }

    public static void CheckWindow(Window window, Action<bool,string> require, string label) =>
        CheckWindow(window, require, label, OperatingSystem.IsMacOS());

    static void CheckWindow(Window window, Action<bool,string> require, string label, bool native)
    {
        require(window.CanResize && !window.CanMaximize, label + " allows resizing but disables maximize");
        require(window.WindowDecorations == (native ? WindowDecorations.BorderOnly : WindowDecorations.None),
            label + " has the expected resize border and no system caption");
    }

    public static void Run(Action<bool,string> require)
    {
        require(Application.Current?.Name == "Jimm Craft Launcher", "macOS application menu title");
        foreach (bool native in new[] { false, true })
        {
            var window = new Window { Width = 360, Height = 240 };
            var button = new Button { Content = "Test", Width = 56, Height = 28,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,0,12,0) };
            var header = new Grid { Height = 48, Background = Brushes.Blue,
                VerticalAlignment = VerticalAlignment.Top, Children = { button } };
            var frame = new Border { Background = Brushes.White, Child = header };
            var root = LauncherChrome.Create(window,frame,null,native);
            window.Content = root;
            var presses = new List<int>();
            header.PointerPressed += (_,e) => presses.Add(e.ClickCount);
            int clicks = 0;
            button.Click += (_,_) => clicks++;
            LauncherChrome.AttachTitleBar(window,header);

            void Click(Point point)
            {
                window.MouseMove(point);
                window.MouseDown(point,MouseButton.Left);
                window.MouseUp(point,MouseButton.Left);
            }

            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                CheckWindow(window,require,native ? "macOS" : "Windows/Linux",native);
                var size = window.ClientSize;
                var caption = header.TranslatePoint(new Point(60,24),window)!.Value;
                for (int i = 0; i < 3; i++)
                {
                    Click(caption);
                    require(window.WindowState == WindowState.Normal && window.ClientSize == size,
                        "repeated title clicks preserve window size and state");
                }
                require(presses.Contains(2), "a double-click reached the title bar");
                Click(button.TranslatePoint(new Point(28,14),window)!.Value);
                require(clicks == 1, "title bar button handles its own click");

                var before = frame.Bounds.Size;
                window.Width += 80;
                window.Height += 60;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                require(frame.Bounds.Width > before.Width && frame.Bounds.Height > before.Height,
                    "content grows with the resized window");
                require(root.Children.OfType<Border>().Count(b => b.Tag is WindowEdge) == (native ? 0 : 8),
                    "only custom borders have resize grips");
                if (native)
                    require(frame.Bounds.Size == window.ClientSize, "native border uses the full client area");
                else
                {
                    CheckEdges(window,require);
                    window.SetValue(LauncherChrome.RadiusProperty,24d);
                    CheckRadius(window,24,require,"resized");
                    foreach (var state in new[] { WindowState.Maximized, WindowState.FullScreen })
                    {
                        window.WindowState = state;
                        CheckRadius(window,0,require,state.ToString());
                        window.WindowState = WindowState.Normal;
                        CheckRadius(window,24,require,"restored");
                    }
                }
            }
            finally { window.Close(); }
        }
    }

    internal static void CheckGlassGrips(Action<bool,string> require)
    {
        foreach (double scale in new[] { 1d,1.5d })
        {
            var window = new Window { Width = 360, Height = 240 };
            window.SetRenderScaling(scale);
            var frame = new Border { Background = Brushes.White };
            var root = LauncherChrome.Create(window,frame,null,false);
            window.Content = root;
            void Layout()
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            byte[] Pixels()
            {
                using var bitmap = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Missing chrome frame.");
                using var pixels = bitmap.Lock();
                var bytes = new byte[pixels.RowBytes * bitmap.PixelSize.Height];
                Marshal.Copy(pixels.Address,bytes,0,bytes.Length);
                return bytes;
            }
            try
            {
                window.Show(); Layout();
                var original = Pixels();
                require(frame.Margin == new Thickness(10),"built-in frame keeps the existing shadow and resize gutter");
                LauncherChrome.SetGlassFrame(window,true,32); Layout();
                require(frame.Margin == default && frame.Bounds.Size == window.ClientSize && frame.CornerRadius == new CornerRadius(32),
                    "desktop glass uses the complete client area without an acrylic gutter");
                require(root.Children.OfType<MyDropShadow>().Single().ShadowRadius == 0,
                    "desktop glass removes only the outer transparent shadow allocation");
                CheckEdges(window,require,12);
                window.CanResize = false; Layout();
                require(root.Children.OfType<Border>().Where(item => item.Tag is WindowEdge).All(item => !item.IsVisible),
                    "glass respects disabled resizing");
                window.CanResize = true;
                window.Width += 80; window.Height += 60; Layout();
                require(frame.Bounds.Size == window.ClientSize,"glass frame follows window resizing without restoring the gutter");
                CheckEdges(window,require,12);
                window.WindowState = WindowState.Maximized; Layout();
                require(frame.CornerRadius == default && root.Children.OfType<Border>()
                    .Where(item => item.Tag is WindowEdge).All(item => !item.IsVisible),"maximized glass has no corner grips");
                window.WindowState = WindowState.Normal; Layout();
                require(frame.CornerRadius == new CornerRadius(32),"resumed glass restores the chosen corner geometry");
                window.SetValue(LauncherChrome.RadiusProperty,16d); Layout();
                require(frame.Margin == default && frame.CornerRadius == new CornerRadius(16),
                    "live corner changes preserve desktop glass without restoring the outer gutter");
                LauncherChrome.SetGlassFrame(window,false,16); Layout();
                CheckRadius(window,16,require,"leaving glass with unchanged rounded geometry");
                require(frame.Margin == new Thickness(10),"same radius still restores solid resize grips");
                LauncherChrome.SetGlassFrame(window,false,6); Layout();
                require(frame.Margin == new Thickness(10) && frame.CornerRadius == new CornerRadius(6) &&
                    root.Children.OfType<MyDropShadow>().Single().ShadowRadius == 10,
                    "leaving glass restores the original default frame and shadow geometry");
                CheckEdges(window,require);
                window.Width = 360; window.Height = 240; Layout();
                require(original.SequenceEqual(Pixels()),"disabling glass restores the exact original non-themed frame pixels");
            }
            finally { window.Close(); }
        }
    }

    static void CheckEdges(Window window, Action<bool,string> require,double corner = 3)
    {
        // Hit testing uses the last rendered scene, not the pending layout.
        using var frame = window.CaptureRenderedFrame();
        double w = window.ClientSize.Width, h = window.ClientSize.Height;
        (WindowEdge edge, double x, double y)[] locations =
        [
            (WindowEdge.NorthWest,corner,corner), (WindowEdge.North,w/2,3), (WindowEdge.NorthEast,w-corner,corner),
            (WindowEdge.West,3,h/2), (WindowEdge.East,w-3,h/2),
            (WindowEdge.SouthWest,corner,h-corner), (WindowEdge.South,w/2,h-3), (WindowEdge.SouthEast,w-corner,h-corner)
        ];
        foreach (var (edge,x,y) in locations)
            require(window.InputHitTest(new Point(x,y)) is Border { Tag: WindowEdge hit } && hit == edge,
                "resize hit test for " + edge);
    }
}
