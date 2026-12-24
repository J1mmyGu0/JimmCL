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
        store = new JimmServerStore(JimmServerStore.DefaultRoot);
        store.ServerEnded += ServerEnded;
        timer.Tick += OnTick;
        timer.Start();
    }

    private string T(string cn, string en, string tw) => context.T(cn, en, tw);
    private void Status(string message)
    {
        if (!disposed) Dispatcher.UIThread.Post(() => { if (!disposed) context.Status(message); });
    }

    private static TextBlock Text(string text, double size = 14) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel Stack(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 9 };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private static WrapPanel Row(params Control[] children)
    {
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static Border Card(string title, params Control[] children)
    {
        var header = Text(title, 17);
        header.FontWeight = FontWeight.SemiBold;
        return new Border
        {
            Padding = new Thickness(16), CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(60, 88, 140, 200)),
            Child = Stack(header, Stack(children))
        };
    }

    private static ScrollViewer Page(params Control[] children) => new()
    {
        Content = Stack(children), Padding = new Thickness(0, 0, 10, 12)
    };

    private static StackPanel Field(string title, Control editor) => Stack(Text(title, 13), editor);
    private static TextBox Edit(string value = "", double width = double.NaN) => new() { Text = value, Width = width };
    private static ComboBox Select(string[] items, string? value = null) => new()
    {
        ItemsSource = items, SelectedIndex = Math.Max(0, Array.IndexOf(items, value)), MinWidth = 138
    };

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
        if (activeTunnelId == id) tunnelStop?.Cancel();
        if (hostId == id) await LeaveRoomAsync();
        updateServer?.Invoke();
    });

    private void OnTick(object? sender, EventArgs args)
    {
        updateServer?.Invoke();
        updateRoom?.Invoke();
        if (roomActive && !polling) _ = PollRoomAsync();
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
