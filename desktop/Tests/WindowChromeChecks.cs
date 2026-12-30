using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop;

internal static class WindowChromeChecks
{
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
                    CheckEdges(window,require);
            }
            finally { window.Close(); }
        }
    }

    static void CheckEdges(Window window, Action<bool,string> require)
    {
        // Hit testing uses the last rendered scene, not the pending layout.
        using var frame = window.CaptureRenderedFrame();
        double w = window.ClientSize.Width, h = window.ClientSize.Height;
        (WindowEdge edge, double x, double y)[] locations =
        [
            (WindowEdge.NorthWest,3,3), (WindowEdge.North,w/2,3), (WindowEdge.NorthEast,w-3,3),
            (WindowEdge.West,3,h/2), (WindowEdge.East,w-3,h/2),
            (WindowEdge.SouthWest,3,h-3), (WindowEdge.South,w/2,h-3), (WindowEdge.SouthEast,w-3,h-3)
        ];
        foreach (var (edge,x,y) in locations)
            require(window.InputHitTest(new Point(x,y)) is Border { Tag: WindowEdge hit } && hit == edge,
                "resize hit test for " + edge);
    }
}
