using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Maintenance;
using JimmCL.Desktop.Multiplayer;
using JimmCL.Desktop.Navigation;
using JimmCL.Desktop.ResourcesUi;
using JimmCL.Desktop.Skins;
using JimmCL.Desktop.Updates;
using JimmCL.Desktop.Utility;

namespace JimmCL.Desktop;

public sealed partial class MainWindow : Window
{
    readonly DesktopContext ctx;
    readonly ResourcePages resources;
    readonly MultiplayerPages network;
    readonly SkinPages skins;
    readonly ClientPages clients;
    readonly MaintenancePages maintenance;
    readonly UpdateService updates;
    readonly Media.LocalPlaylist playlist;
    readonly CancellationTokenSource closing = new();
    readonly TextBlock status = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly Navigation.PageViewport page = new() { ClipToBounds = true };
    readonly StackPanel side = new() { Margin = new Thickness(0,12) };
    readonly Border header = new();
    readonly Border sidebar = new() { Background = Brushes.White };
    bool quietOperation;
    readonly List<string> history = new();
    readonly Dictionary<string, Control> cached = new();
    List<Group> groups = [];
    string current = "home";
    CancellationTokenSource? operation;
    Bitmap? wallpaper;
    bool navigating;
    internal bool IsGameOrDownloadBusy => runningGames > 0 || operation != null;
    internal bool IsThemeMotionSurface(Control control) => ReferenceEquals(Content,control) ||
        ReferenceEquals(page,control) || ReferenceEquals(sidebar,control) || control is InstancePane;
    bool accepted;
    Task? firstPage;
    // Returning users see a populated launch page on the first frame. A
    // first-time install must still pass consent before any home content runs.
    internal void PrepareFirstPage()
    {
        if (!File.Exists(Path.Combine(ctx.Data,"launcher-consent.v1"))) return;
        accepted = true;
        firstPage = Navigate("home");
        if (Content is Grid root) root.Measure(new Size(Width,Height));
    }
    bool disposed;
    DesktopSettings S => ctx.Settings;
    string T(string zh,string en,string tw) => ctx.T(zh,en,tw);
    // Visibility preferences and last-page memory use stable keys independent of the first visible item.
    sealed record Group(string Key, string Label, List<Section> Pages);
    sealed record Section(string Id, string Label, Func<Control> Page, bool Cache = false);

    public MainWindow() : this(null) { }

    internal MainWindow(string? dataDirectory, DesktopSettings? initial = null, HttpMessageHandler? handler = null,
        ConfigStorageMode storageMode = ConfigStorageMode.User, bool storageModeLocked = false)
    {
        Title = "JimmCL";
        Width = 831; Height = 555; MinWidth = 810; MinHeight = 470;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var icon = Path.Combine(AppContext.BaseDirectory,"JimmCL.ico");
        if (File.Exists(icon)) Icon = new WindowIcon(icon);
        ctx = new(this, dataDirectory, initial, handler, storageMode, storageModeLocked);
        try { new Themes.CommunityThemeStore(ctx.Data).Restore(S); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or FormatException or System.Text.Json.JsonException)
        {
            // Preserve the invalid package for editing; boot into a usable default layout.
            new Themes.CommunityThemeStore(ctx.Data).RestorePreviousAppearance(S);
        }
        Themes.LegacyGlass.TryUpgrade(S);
        ReadLayoutShape();
        ApplyDownloadSettings();
        resources = new(ctx); skins = new(ctx); clients = new(ctx); maintenance = new(ctx);
        network = new(ctx); updates = new(ctx); playlist = new(ctx);
        InitializeFriends();
        InitializeShell();
        InitializeFileDrops();
        ApplyPresentation();
        Activated += (_,_) => RefreshBackgroundFiles();
        Opened += async (_,_) =>
        {
            try
            {
                ctx.Statistics.LauncherStarted();
                if (!accepted && !await AcceptTerms(false)) { Close(); return; }
                accepted = true;
                await (firstPage ?? Navigate("home"));
                firstPage = null;
                if (disposed) return;
                // Keep optional startup work off the entrance animation.
                await windowReady.Task.WaitAsync(closing.Token);
                if (disposed) return;
                await JimmCL.Desktop.Platform.JimmProtocolRuntime.FlushPendingAsync(this);
                _ = RestoreFriendsAsync();
                _ = NotifyGameUpdates(closing.Token);
                await updates.CheckOnStartupAsync(closing.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Report(ex.Message, HintKind.Red); }
        };
        Closed += (_,_) =>
        {
            disposed = true;
            operation?.Cancel();
            closing.Cancel();
            CloseFriends();
            network.Dispose();
            playlist.Dispose();
            wallpaper?.Dispose();
            ctx.Save();
            updates.OnExit();
            ctx.Dispose();
        };
    }

    async Task<bool> AcceptTerms(bool resource)
    {
        var path = Path.Combine(ctx.Data,resource ? "resources-consent.v1" : "launcher-consent.v1");
        if (File.Exists(path)) return true;
        var message = resource
            ? T("资源由各来源及创作者提供。使用前请阅读来源条款并遵守相应许可证。",
                "Review the providers’ terms and respect each creator’s license before downloading.",
                "資源由各來源及創作者提供。使用前請閱讀來源條款並遵守相關授權。")
            : await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"Resources",
                ctx.Language == "en-US" ? "JimmCL.Terms.en.txt" : "JimmCL.Terms.zh-CN.txt"));
        (string,string)[] links = resource ?
        [
            ("Minecraft EULA", "https://www.minecraft.net/en-us/eula"),
            ("Minecraft", "https://www.minecraft.net/en-us/usage-guidelines"),
            ("Modrinth", "https://modrinth.com/legal/terms/"),
            ("CurseForge", "https://support.curseforge.com/support/solutions/articles/9000197998--curseforge-website-rules"),
            ("Overwolf", "https://legal.overwolf.com/docs/overwolf/platform/platform-terms-of-use/"),
            ("LittleSkin", "https://manual.littleskin.cn/policies/tos")
        ] : [("PCL", "https://shimo.im/docs/rGrd8pY8xWkt6ryW")];
        var allow = await ctx.ConfirmAsync(message, resource ? T("资源条款","Resource terms","資源條款") :
            T("JimmCL 使用条款","JimmCL terms","JimmCL 使用條款"),T("已阅读并同意","I have read and agree","已閱讀並同意"),links);
        if (allow) LocalState.Write(path, [1]);
        return allow;
    }
    internal void RefreshPage() { cached.Remove(current); _ = Navigate(current); }
    // Progress is owned by this operation. Late callbacks must never overwrite
    // a completion hint or another operation's task card.
    TaskTransfer? taskTransfer;
    internal TaskTransfer TaskProgress()
    {
        var source = operation;
        return taskTransfer ??= new TaskTransfer(message =>
        {
            if (disposed || source == null || !ReferenceEquals(operation, source) || source.IsCancellationRequested) return;
            taskProgress = message;
            if (!quietOperation) RefreshTasks();
        });
    }
    string? taskProgress;

    internal void Report(string message, HintKind kind = HintKind.Blue)
    {
        if (disposed) return;
        taskProgress = null;
        statusKind = kind;
        status.Text = message;
        if (!quietOperation) RefreshTasks();
        ShowHint();
        if (history.Count == 0 || !history[^1].EndsWith(message, StringComparison.Ordinal))
        {
            history.Add($"{DateTime.Now:T}   {message}");
            if (history.Count > 300) history.RemoveAt(0);
        }
    }
    internal void ReplaceReportedStatus(string previous, string message)
    {
        if (disposed || string.Equals(previous, message, StringComparison.Ordinal)) return;
        RemoveHint(previous);
        if (status.Text == previous)
        {
            status.Text = message;
            ShowHint();
        }
        for (int i = history.Count - 1; i >= 0; i--)
        {
            if (!history[i].EndsWith(previous, StringComparison.Ordinal)) continue;
            history[i] = history[i][..^previous.Length] + message;
            break;
        }
    }
    Control Activity() => Scroll(new SelectableTextBlock { Text = string.Join(Environment.NewLine,history.AsEnumerable().Reverse()),
        TextWrapping = TextWrapping.Wrap });
    internal async Task Run(Func<CancellationToken,Task> action, bool silent = false)
    {
        if (operation != null)
        {
            EnqueueHint(T("有任务正在运行。","Another task is running.","有工作正在執行。"), HintKind.Blue);
            return;
        }
        using var source = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        operation = source;
        taskTransfer = null;
        quietOperation = silent || isLaunching;
        taskProgress = null;
        statusKind = HintKind.Blue;
        status.Text = "";
        RefreshTasks();
        try { await action(source.Token); }
        catch (OperationCanceledException) { Report(T("已取消","Canceled","已取消")); }
        catch (Exception ex) { Report(ex.Message, HintKind.Red); }
        finally
        {
            taskProgress = null;
            operation = null;
            taskTransfer = null;
            quietOperation = false;
            RefreshTasks();
            ShowHint();
        }
    }

    Button ActionButton(string label, Func<Task> action, bool primary = false)
    {
        var b = new Button { Content = label };
        if (primary) b.Classes.Add("primary");
        b.Click += async (_,_) =>
        {
            b.IsEnabled = false;
            try { await action(); } catch (Exception ex) { Report(ex.Message, HintKind.Red); }
            finally { b.IsEnabled = true; }
        };
        return b;
    }
    Button Click(string label, Action action) => ActionButton(label, () => { action(); return Task.CompletedTask; });
    static TextBlock Text(string label, double size = 13) => new() { Text = label, FontSize = size >= 17 ? 14 : size, TextWrapping = TextWrapping.Wrap,
        FontWeight = size >= 17 ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
    static TextBox Field(string value = "", string placeholder = "") => new() { Text = value, PlaceholderText = placeholder, MinWidth = 160 };
    static CheckBox Check(string label, bool value) => new() { Content = label, IsChecked = value };
    static StackPanel Column(params Control[] children)
    {
        var col = new StackPanel { Spacing = 10 };
        foreach (var c in children) col.Children.Add(c);
        return col;
    }
    static WrapPanel Row(params Control[] children)
    {
        var row = new WrapPanel();
        foreach (var c in children) { c.Margin = new Thickness(0,0,8,6); row.Children.Add(c); }
        return row;
    }
    static MyCard Card(params Control[] items) => new()
    {
        Padding = new Thickness(15,11,15,16), Child = Column(items)
    };
    static ScrollViewer Scroll(params Control[] children)
    {
        var content = Column(children);
        content.Spacing = 15;
        return new() { Content = new Border { Padding = new Thickness(25), Child = content } };
    }
}
