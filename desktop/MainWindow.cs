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
    readonly ContentControl page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly StackPanel side = new() { Spacing = 4, Margin = new Thickness(10,16) };
    readonly Border header = new();
    readonly Border sidebar = new() { Background = Brushes.White };
    readonly ProgressBar busy = new() { Height = 3, IsVisible = false };
    readonly Button cancel = new() { IsVisible = false };
    readonly List<string> history = new();
    readonly Dictionary<string, Control> cached = new();
    List<Group> groups = [];
    SegmentedControl navigation = null!;
    string current = "home";
    CancellationTokenSource? operation;
    Bitmap? wallpaper;
    bool navigating;
    bool accepted;
    bool disposed;
    DesktopSettings S => ctx.Settings;
    string T(string zh,string en,string tw) => ctx.T(zh,en,tw);
    sealed record Group(string Label, List<Section> Pages);
    sealed record Section(string Id, string Label, Func<Control> Page, bool Cache = false);

    public MainWindow() : this(null) { }

    internal MainWindow(string? dataDirectory)
    {
        Title = "JimmCL";
        Width = 1050; Height = 685; MinWidth = 795; MinHeight = 505;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var icon = Path.Combine(AppContext.BaseDirectory,"JimmCL.ico");
        if (File.Exists(icon)) Icon = new WindowIcon(icon);
        ctx = new(this, dataDirectory);
        resources = new(ctx); skins = new(ctx); clients = new(ctx); maintenance = new(ctx);
        network = new(ctx); updates = new(ctx); playlist = new(ctx);
        sidebar.Child = new ScrollViewer { Content = side };
        var middle = new Grid { ColumnDefinitions = new("Auto,*") };
        middle.Children.Add(sidebar);
        Grid.SetColumn(page,1);
        middle.Children.Add(page);
        var bottom = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new Thickness(14,4,14,4), MinHeight = 26 };
        cancel.Click += (_,_) => operation?.Cancel();
        bottom.Children.Add(status);
        Grid.SetColumn(cancel,1); bottom.Children.Add(cancel);
        var all = new Grid { RowDefinitions = new("Auto,*,Auto,Auto") };
        all.Children.Add(header);
        Grid.SetRow(middle,1); all.Children.Add(middle);
        Grid.SetRow(busy,2); all.Children.Add(busy);
        Grid.SetRow(bottom,3); all.Children.Add(bottom);
        Content = all;
        ApplyPresentation();
        Opened += async (_,_) =>
        {
            try
            {
                if (!await AcceptTerms(false)) { Close(); return; }
                accepted = true;
                await Navigate("home");
                await updates.CheckOnStartupAsync(closing.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Report(ex.Message); }
        };
        Closed += (_,_) =>
        {
            disposed = true;
            operation?.Cancel();
            closing.Cancel();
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
    void ApplyPresentation()
    {
        var accent = Color.Parse(S.Theme == 0 ? "#1475B9" : "#356ACA");
        Application.Current!.Resources["ColorObject3"] = accent;
        Application.Current.Resources["JimmBlue"] = new SolidColorBrush(accent);
        header.Background = new SolidColorBrush(accent);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture =
                string.IsNullOrWhiteSpace(S.Region) ? CultureInfo.InstalledUICulture : CultureInfo.GetCultureInfo(S.Region);
            FontFamily = string.IsNullOrWhiteSpace(S.Font) ? FontFamily.Default : new FontFamily(S.Font);
        }
        catch (ArgumentException ex) { Report(ex.Message); }
        var previous = wallpaper;
        wallpaper = null; Background = new SolidColorBrush(Color.Parse("#F0F5FC"));
        if (File.Exists(S.Background))
        {
            try { wallpaper = new Bitmap(S.Background); Background = new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill }; }
            catch (Exception ex) { Report(ex.Message); }
        }
        previous?.Dispose();
        cancel.Content = T("取消","Cancel","取消");
        cached.Clear();
        groups = [
            new(T("启动","Play","啟動"), [
                new("home", T("启动游戏","Launch","啟動遊戲"), Home),
                new("instances", T("实例选择","Instances","實例選擇"), Instances),
                new("instance", T("实例设置","Instance settings","實例設定"), InstanceOptions),
                new("mods", T("Mod 管理","Mods","Mod 管理"), resources.Manage),
                new("accounts", T("账号管理","Accounts","帳號管理"), AccountPage)]),
            new(T("资源","Resources","資源"), [
                new("install", T("游戏下载","Install game","遊戲下載"), Install, true),
                new("browse", T("资源搜索","Browse","資源搜尋"), resources.Browse, true),
                new("skins", T("皮肤衣柜","Wardrobe","皮膚衣櫃"), skins.Wardrobe),
                new("horizon","Horizon",clients.Horizon),
                new("lunar","Lunar Client",clients.Lunar)]),
            new(T("联机","Multiplayer","連線"), [
                new("rooms", T("联机房间","Rooms","連線房間"), network.Rooms,true),
                new("servers", T("服务器管理","Servers","伺服器管理"), network.Servers,true)]),
            new(T("设置","Settings","設定"), [
                new("settings", T("启动与 Java","Game and Java","啟動與 Java"), Preferences),
                new("appearance", T("个性化","Appearance","個人化"), Appearance),
                new("music", T("本地音乐","Local music","本機音樂"),playlist.Panel),
                new("migration", T("迁移与备份","Migration","移轉與備份"), maintenance.Migration),
                new("updates",T("更新","Updates","更新"),updates.Panel)]),
            new(T("更多","More","更多"), [
                new("tools", T("百宝箱","Toolbox","百寶箱"), new UtilityPages(ctx).Tools, true),
                new("help", T("帮助","Help","說明"),maintenance.Help,true),
                new("activity", T("任务记录","Activity","工作記錄"),Activity),
                new("about", T("关于","About","關於"),About)])
        ];
        groups[2].Pages.RemoveAll(i => i.Id == "rooms" ? S.HideRooms : S.HideServers);
        if (groups[2].Pages.Count > 0)
            groups[2].Pages.Add(new("online-tasks", T("联机任务","Running tasks","連線工作"),network.Tasks,true));
        groups.RemoveAll(g => g.Pages.Count == 0);
        navigation = new SegmentedControl { MaxWidth = 610, MotionEnabled = S.Animations, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var group in groups)
            navigation.Items.Add(new SegmentedItem { Child = new TextBlock { Text = group.Label,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        navigation.SelectionChanged += async (_,index,_) => await Navigate(groups[index].Pages[0].Id);
        var name = new TextBlock { Text = "JimmCL", FontWeight = FontWeight.Bold, FontSize = 20,
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        name.PointerEntered += (_,_) => name.Text = "PCL-JimmCL";
        name.PointerExited += (_,_) => name.Text = "JimmCL";
        var menu = new Grid { ColumnDefinitions = new("155,*,155") };
        menu.Children.Add(name); Grid.SetColumn(navigation,1); menu.Children.Add(navigation);
        var active = new TextBlock { Text = "Java Edition", Foreground = Brushes.White, Opacity = .9,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(active,2); menu.Children.Add(active);
        menu.Margin = new Thickness(20,10);
        var chrome = new Grid();
        if (S.Theme == 42) chrome.Children.Add(new TitleSnow(S.Animations));
        chrome.Children.Add(menu);
        header.Child = chrome;
        sidebar.Width = S.Compact ? 146 : 185;
    }
    int Where(string id) => groups.FindIndex(g => g.Pages.Any(p => p.Id == id));
    async Task Navigate(string id)
    {
        if (navigating || !accepted || disposed) return;
        navigating = true;
        try
        {
            if (Where(id) < 0) id = "home";
            var index = Where(id);
            if (index == 1 && !await AcceptTerms(true)) return;
            if (id == "browse") await ctx.LoadCatalogKeysAsync();
            current = id;
            side.Children.Clear();
            foreach (var s in groups[index].Pages)
            {
                var button = ActionButton(s.Label, () => Navigate(s.Id));
                button.Classes.Add("side");
                button.Classes.Set("current",s.Id == id);
                side.Children.Add(button);
            }
            var section = groups[index].Pages.First(p => p.Id == current);
            if (!cached.TryGetValue(id, out var view))
            {
                view = section.Page();
                if (section.Cache) cached[id] = view;
            }
            page.Content = view;
        }
        catch (Exception ex) { page.Content = Card(Text(ex.Message)); Report(ex.Message); }
        finally { navigation.Select(Math.Max(0, Where(current)), true); navigating = false; }
    }

    internal void RefreshPage() { cached.Remove(current); _ = Navigate(current); }
    internal void Report(string message)
    {
        if (disposed) return;
        status.Text = message;
        if (history.Count == 0 || !history[^1].EndsWith(message, StringComparison.Ordinal))
        {
            history.Add($"{DateTime.Now:T}   {message}");
            if (history.Count > 300) history.RemoveAt(0);
        }
    }
    Control Activity() => Scroll(new SelectableTextBlock { Text = string.Join(Environment.NewLine,history.AsEnumerable().Reverse()),
        TextWrapping = TextWrapping.Wrap });
    async Task Run(Func<CancellationToken,Task> action)
    {
        if (operation != null) { Report(T("有任务正在运行。","Another task is running.","有工作正在執行。")); return; }
        using var source = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        operation = source;
        cancel.IsVisible = busy.IsVisible = busy.IsIndeterminate = true;
        try { await action(source.Token); }
        catch (OperationCanceledException) { Report(T("已取消","Canceled","已取消")); }
        catch (Exception ex) { Report(ex.Message); }
        finally { cancel.IsVisible = busy.IsVisible = busy.IsIndeterminate = false; operation = null; }
    }

    Button ActionButton(string label, Func<Task> action, bool primary = false)
    {
        var b = new Button { Content = label };
        if (primary) b.Classes.Add("primary");
        b.Click += async (_,_) =>
        {
            b.IsEnabled = false;
            try { await action(); } catch (Exception ex) { Report(ex.Message); }
            finally { b.IsEnabled = true; }
        };
        return b;
    }
    Button Click(string label, Action action) => ActionButton(label, () => { action(); return Task.CompletedTask; });
    static TextBlock Text(string label, double size = 14) => new() { Text = label, FontSize = size, TextWrapping = TextWrapping.Wrap,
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
    static Border Card(params Control[] items) => new()
    {
        Background = new SolidColorBrush(Color.Parse("#F9FFFFFF")), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(20,16), Child = Column(items)
    };
    static ScrollViewer Scroll(params Control[] children) =>
        new() { Content = new Border { Padding = new Thickness(20), Child = Column(children) } };
}
