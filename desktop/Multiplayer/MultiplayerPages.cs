using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages : IDisposable
{
    private readonly DesktopContext context;
    private readonly string serversRoot;
    private readonly JimmServerStore store;
    private readonly CancellationTokenSource closing = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private Action? updateServer;
    private Action? updateRoom;
    private bool disposed;

    public MultiplayerPages(DesktopContext context)
    {
        this.context = context;
        var workers = new NativeWorkers(context);
        DesktopAdapter.Data = context.Data;
        DesktopAdapter.Language = () => context.Language;
        DesktopAdapter.InstallUnixRoom = workers.InstallUnixRoom;
        DesktopAdapter.StartUnixRoom = workers.StartUnixRoom;
        DesktopAdapter.StopUnixRoom = workers.StopUnixRoom;
        DesktopAdapter.InstallLolia = workers.InstallLoliaAsync;
        DesktopAdapter.LoliaDigest = NativeWorkers.LoliaDigest;
        DesktopAdapter.ResolveJava = (major, report, ct) =>
        {
            var configured = context.JavaPath;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                if (Directory.Exists(configured))
                    configured = Path.Combine(configured, "bin", OperatingSystem.IsWindows() ? "java.exe" : "java");
                if (!File.Exists(configured)) throw new FileNotFoundException(configured);
                return Path.GetFullPath(configured);
            }
            return new GameEngine(context.Root).EnsureJavaAsync(major, new Progress<string>(s => report?.Invoke(s)), ct)
                .GetAwaiter().GetResult();
        };
        serversRoot = LegacyDirectories.Resolve(context.Data, "Servers");
        store = new JimmServerStore(serversRoot);
        store.ServerEnded += ServerEnded;
        timer.Tick += OnTick;
        timer.Start();
    }

    private string T(string cn, string en, string tw) => context.T(cn, en, tw);
    private void Status(string message)
    {
        if (!disposed) Dispatcher.UIThread.Post(() => { if (!disposed) context.Status(message); });
    }

    private const string ServerIcon = "M3,2 H21 Q23,2 23,4 V9 Q23,11 21,11 H3 Q1,11 1,9 V4 Q1,2 3,2Z M3,4 V9 H21 V4 Z M5,5.5 H7 V7.5 H5 Z M10,5.5 H18 V7.5 H10 Z M3,13 H21 Q23,13 23,15 V20 Q23,22 21,22 H3 Q1,22 1,20 V15 Q1,13 3,13 Z M3,15 V20 H21 V15 Z M5,16.5 H7 V18.5 H5 Z M10,16.5 H18 V18.5 H10 Z";
    private const string RefreshIcon = "M512.0 838.3c-80.2 0-153.4-29.3-210.2-77.4l75.5-75.5c11.5-11.5 25.8-22.0 25.8-37.0a27.2 27.2 0 0 0-27.1-27.1H104.0c-27.1 0-27.1 23.9-27.1 27.1v271.9a27.1 27.1 0 0 0 27.1 27.1c15.0 0 27.8-16.6 42.5-31.2l77.9-77.9c76.6 67.7 177.1 108.9 287.4 108.9 221.7 0 404.5-166.0 431.2-380.6h-109.8c-25.9 154.2-159.7 271.9-321.3 271.9zM919.9 76.6c-15.0 0-27.8 16.6-42.5 31.3L799.5 185.8c-76.5-67.7-177.1-108.9-287.4-108.9-221.8 0-404.5 166.1-431.3 380.6H190.6c25.9-154.2 159.7-271.9 321.4-271.9 80.2 0 153.4 29.3 210.1 77.4l-75.5 75.5c-11.6 11.5-25.8 22.0-25.8 37.1a27.2 27.2 0 0 0 27.1 27.1h271.9c27.1 0 27.1-23.9 27.1-27.1V103.8a27.1 27.1 0 0 0-27.1-27.1z";
    private static IBrush Blue => Application.Current?.Resources["JimmBlue"] as IBrush ?? Brush.Parse("#2B49B2");
    private static IBrush Muted => Application.Current?.Resources["JimmServerText"] as IBrush ?? Brush.Parse("#81848D");
    private static IBrush Red => Brush.Parse("#C83336");

    private static PathIcon Glyph(string path, double size, IBrush? color = null) => new()
    {
        Data = Geometry.Parse(path), Width = size, Height = size, Foreground = color ?? Brush.Parse("#30343E"),
        VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock Text(string text, double size = 13) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock Caption(string text)
    {
        var caption = Text(text, 12);
        caption.Foreground = Muted;
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        return caption;
    }

    private static StackPanel Stack(params Control[] children) => Column(9, children);

    private static StackPanel Column(double spacing, params Control[] children)
    {
        var stack = new StackPanel { Spacing = spacing };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private static Grid Line(string columns, double gap, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), ColumnSpacing = gap };
        for (int i = 0; i < children.Length; i++)
        {
            Grid.SetColumn(children[i], i);
            grid.Children.Add(children[i]);
        }
        return grid;
    }

    private static WrapPanel Row(params Control[] children)
    {
        var row = new WrapPanel { ItemSpacing = 16, LineSpacing = 8 };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static MyCard Surface(Control child, Thickness padding) => new() { Child = child, Padding = padding };

    private static MyCard Card(string title, params Control[] children)
    {
        var header = Text(title, 13.5);
        header.FontWeight = FontWeight.SemiBold;
        header.Margin = new Thickness(15, 10, 15, 0);
        header.VerticalAlignment = VerticalAlignment.Top;
        var body = Stack(children);
        body.Margin = new Thickness(25, 40, 25, 22);
        return Surface(new Grid { Children = { header, body } }, new Thickness(0));
    }

    private static ScrollViewer Page(params Control[] children)
    {
        var body = Column(15, children);
        body.Margin = new Thickness(25);
        return new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    private static Grid Field(string title, Control editor) => Line("110,*", 0, Text(title), editor);
    private static TextBox Edit(string value = "", double width = double.NaN) => new()
    {
        Text = value, Width = width, Height = 28, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center,
        Padding = new Thickness(7, 0), VerticalContentAlignment = VerticalAlignment.Center
    };
    private static ComboBox Select(string[] items, int selected = 0) => new()
    {
        ItemsSource = items, SelectedIndex = Math.Max(0, selected), HorizontalAlignment = HorizontalAlignment.Stretch,
        Height = 28, MinHeight = 0, MaxDropDownHeight = 260, Padding = new Thickness(7, 0, 24, 0),
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private static Button Sized(Button button, double width = 140, IBrush? tint = null)
    {
        button.Width = width;
        button.Height = 35;
        button.Padding = new Thickness(5, 0);
        if (tint != null) button.Foreground = button.BorderBrush = tint;
        return button;
    }

    private static Button Link(Button button, double height = 22)
    {
        button.MinHeight = button.MinWidth = 0;
        button.Padding = new Thickness(0);
        button.Height = height;
        button.BorderThickness = new Thickness(0);
        button.Classes.Add("flat");
        return button;
    }

    private Button ReloadButton(Func<Task> action)
    {
        var title = T("刷新", "Refresh", "重新整理");
        var b = Link(ButtonFor(title, action), 28);
        b.Width = 28;
        b.Content = Glyph(RefreshIcon, 17, Blue);
        ToolTip.SetTip(b, title);
        Avalonia.Automation.AutomationProperties.SetName(b, title);
        return b;
    }

    private Button ActionButton(string label, Action handler) =>
        ButtonFor(label, () => { handler(); return Task.CompletedTask; });

    private Button ButtonFor(string label, Func<Task> handler)
    {
        var button = new Button { Content = label };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await handler(); }
            catch (OperationCanceledException) { Status(T("操作已取消", "Cancelled", "操作已取消")); }
            catch (Exception ex) { Status(ex.Message); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private Button Copy(string label, Control anchor, Func<string?> getText) => ButtonFor(label, async () =>
    {
        if (getText() is { Length: > 0 } value && TopLevel.GetTopLevel(anchor)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(value);
            Status(T("已复制", "Copied", "已複製"));
        }
    });

    private void Open(string path) => context.Open(path);

    private void ServerEnded(string id) => Dispatcher.UIThread.Post(async () =>
    {
        if (disposed) return;
        if (runningServers.TryGetValue(id, out var p) && !store.IsRunning(p)) runningServers.Remove(id);
        if (activeTunnelId == id) tunnelStop?.Cancel();
        if (hostId == id) await LeaveRoomAsync();
        updateServer?.Invoke();
    });

    private void OnTick(object? sender, EventArgs args)
    {
        updateServer?.Invoke();
        updateRoom?.Invoke();
        if (roomActive && !polling && !leaving) _ = PollRoomAsync();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        store.ServerEnded -= ServerEnded;
        closing.Cancel();
        TerracottaIntegration.Shutdown();
        if (tunnelTask != null)
        {
            try { tunnelTask.Wait(2500); } catch (AggregateException) { }
        }
        store.StopAll();
    }
}
