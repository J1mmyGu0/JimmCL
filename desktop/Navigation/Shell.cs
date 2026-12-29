using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using JimmCL.Desktop.Navigation;
using JimmCL.Desktop.Utility;
using Shape = Avalonia.Controls.Shapes.Path;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Path data from FormMain, PageLaunchLeft, PageLoginMs(Skin), PageDownloadLeft,
    // PageSetupLeft, PageLinkLeft, PageOtherLeft and ModBase in the original JimmCL tree.
    static readonly Dictionary<string,string> shapes = LoadPaths();
    static readonly CultureInfo SystemRegionCulture = CultureInfo.CurrentCulture;
    static Dictionary<string,string> LoadPaths()
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("JimmCL.OriginalPaths.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,string>>(stream)!;
    }
    static PathIcon Glyph(string id,double size = 16) => new()
    {
        Data = Geometry.Parse(shapes[id]), Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center
    };
    static SolidColorBrush Ink(string color) => new(Color.Parse(color));
    IBrush Blue => (IBrush)Application.Current!.Resources["JimmBlue"]!;
    readonly Border frame = new() { CornerRadius = new CornerRadius(6), ClipToBounds = true };
    readonly Stack<(Control Body, string Title, bool Side)> details = new();
    readonly Dictionary<string,string> lastPage = new();
    readonly Dictionary<string,Bitmap> icons = new();
    string innerTitle = "";
    bool isLaunching;
    readonly Border leftFill = new() { Name = "RectLeftBackground", Background = Ink("#F1FFFFFF"), Width = 0 };
    readonly Border leftShadow = Divider();
    readonly TitleTrack leftResize = new();

    // The tab strip and sidebar backing each occupy a full-width grid cell.
    // Keep their animated children's real widths (including hit targets)
    // without remeasuring the rest of the shell on every frame.
    sealed class WidthLane : Decorator
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            var desired = base.MeasureOverride(availableSize);
            return double.IsFinite(availableSize.Width) ? desired.WithWidth(availableSize.Width) : desired;
        }
    }

    // FormMain keeps RectLeftBackground and RectLeftShadow outside both
    // transition hosts. A page with its own left pane participates just like
    // the shared navigation list, without fading the background with it.
    sealed class SplitPage : Grid
    {
        public readonly int PaneWidth;
        public readonly Control Left;
        public readonly Control? Right;
        public readonly bool ScaleLeft;

        public SplitPage(int width, Control left, Control? right, bool scaleLeft)
        {
            PaneWidth = width;
            Left = left;
            Right = right;
            ScaleLeft = scaleLeft;
            ColumnDefinitions = new($"{width},*");
            Children.Add(left);
            if (right == null) return;
            SetColumn(right,1);
            Children.Add(right);
        }
    }

    void ResizeLeft(double width, bool animate)
    {
        double start = leftFill.Width, alpha = leftShadow.Opacity;
        var ease = new Motion.FluentEaseOut(width > 0 ? Motion.EasePower.ExtraStrong : Motion.EasePower.Middle);
        leftResize.Run(leftFill,animate && S.Animations && Math.Abs(start-width) > .1,180,ms =>
        {
            leftFill.Width = TitleMix(start,width,ease.Ease(ms/180));
            leftShadow.Opacity = TitleMix(alpha,width > 0 ? 1 : 0,ms/180);
        });
    }
    void InitializeShell()
    {
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        CanResize = true;
        // Grayscale antialiasing avoids colored edges on the transparent window.
        TextOptions.SetTextRenderingMode(frame,TextRenderingMode.Antialias);
        TextOptions.SetTextHintingMode(frame,TextHintingMode.Light);
        sidebar.Child = new ScrollViewer { Content = side };
        sidebar.Background = Brushes.Transparent;
        sidebar.SizeChanged += (_,e) =>
        {
            if (sidebar.IsVisible && e.NewSize.Width > 0 && e.WidthChanged)
                ResizeLeft(e.NewSize.Width,true);
        };
        var middle = new Grid { ColumnDefinitions = new("Auto,*") };
        var backing = new WidthLane
        {
            IsHitTestVisible = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { leftFill, leftShadow }
            }
        };
        Grid.SetColumnSpan(backing,2);
        middle.Children.Add(backing);
        middle.Children.Add(sidebar);
        Grid.SetColumn(page,1);
        middle.Children.Add(page);
        var all = new Grid { RowDefinitions = new("48,*") };
        Grid.SetRow(middle,1); all.Children.Add(middle);
        all.Children.Add(header);
        Grid.SetRowSpan(hints,2); all.Children.Add(hints);
        Grid.SetRowSpan(friendToasts,2); all.Children.Add(friendToasts);
        InitializeExtras(all);
        OverlayHost.Children.Add(all);
        frame.Child = OverlayHost;
        // Match the CE MainWindow shell. Leave the perimeter outside the clipped
        // content so resize grips never intercept clicks on scrollbars or lists.
        frame.Margin = new Thickness(10);
        var shadow = new MyDropShadow { Color = Color.Parse("#21000000"), ShadowRadius = 10,
            CornerRadius = new CornerRadius(6), CenterTransparent = true, Child = frame };
        var root = new Grid { Children = { shadow } };
        Content = root;
        PrepareWindowMotion(root);
        TransparencyBackgroundFallback = Ink("#F5F5F5");
        PropertyChanged += (_,e) =>
        {
            if (e.Property != WindowStateProperty) return;
            bool full = WindowState is WindowState.Maximized or WindowState.FullScreen;
            frame.Margin = new Thickness(full ? 0 : 10);
            frame.CornerRadius = new CornerRadius(full ? 0 : 6);
            shadow.ShadowRadius = full ? 0 : 10;
            shadow.CornerRadius = frame.CornerRadius;
        };
        header.PointerPressed += (_,e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else BeginMoveDrag(e);
            e.Handled = true;
        };
        KeyDown += (_,e) =>
        {
            if (OverlayHost.Children.Count > 1) return;
            if (!e.Handled && e.Key == Key.F12 && accepted)
            {
                revealHidden = !revealHidden;
                e.Handled = true;
                ReloadSetup();
                return;
            }
            if (!e.Handled && (e.Key == Key.Escape || e.Key == Key.BrowserBack || (e.Key == Key.Left && e.KeyModifiers.HasFlag(KeyModifiers.Alt))) && innerTitle.Length != 0)
            { Back(); e.Handled = true; }
        };
        PointerPressed += (_,e) =>
        {
            if (OverlayHost.Children.Count == 1 && e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed) Back();
        };
        AddResizeGrips(this,root);
        Closed += (_,_) => { ClearHints(); foreach (var bitmap in icons.Values) bitmap.Dispose(); };
    }
    static void AddResizeGrips(Window window,Grid root)
    {
        foreach (WindowEdge edge in Enum.GetValues<WindowEdge>())
        {
            var dir = edge.ToString();
            var grip = new Border
            {
                Background = Brushes.Transparent,
                HorizontalAlignment = dir.Contains("West") ? HorizontalAlignment.Left : dir.Contains("East") ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                VerticalAlignment = dir.Contains("North") ? VerticalAlignment.Top : dir.Contains("South") ? VerticalAlignment.Bottom : VerticalAlignment.Stretch,
                Cursor = new Cursor(edge switch {
                    WindowEdge.West or WindowEdge.East => StandardCursorType.SizeWestEast,
                    WindowEdge.North or WindowEdge.South => StandardCursorType.SizeNorthSouth,
                    WindowEdge.NorthWest or WindowEdge.SouthEast => StandardCursorType.TopLeftCorner,
                    _ => StandardCursorType.TopRightCorner })
            };
            if (grip.HorizontalAlignment != HorizontalAlignment.Stretch) grip.Width = grip.VerticalAlignment == VerticalAlignment.Stretch ? 10 : 13;
            if (grip.VerticalAlignment != VerticalAlignment.Stretch) grip.Height = grip.HorizontalAlignment == HorizontalAlignment.Stretch ? 10 : 13;
            grip.PointerPressed += (_,e) => { if (window.WindowState == WindowState.Normal && e.GetCurrentPoint(window).Properties.IsLeftButtonPressed) window.BeginResizeDrag(edge,e); };
            root.Children.Add(grip);
        }
    }
    static Border Divider() => new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Left,
        IsHitTestVisible = false, Background = new LinearGradientBrush { EndPoint = new RelativePoint(1,.5,RelativeUnit.Relative),
            StartPoint = new RelativePoint(0,.5,RelativeUnit.Relative), GradientStops = [new(Color.FromArgb(10,0,0,0),0),new(Colors.Transparent,1)] } };
    void ApplyPalette()
    {
        // ModSecret.ThemeRefresh + MyColor.FromHSL2, evaluated for the two supported themes.
        string[] palette = S.Theme == 0
            ? ["#333E48","#0F64B8","#127AE1","#3C96EF","#90C3F6","#CDE4FB","#E3F0FD","#EEF6FE"]
            : ["#2F323B","#203981","#2B4BAD","#3D62CF","#9AADE6","#D6DEF5","#ECEFFA","#F3F6FC"];
        var accent = Color.Parse(palette[2]);
        var res = Application.Current!.Resources;
        // Code-created controls (including an open chat) hold the actual brush.
        // Recolor it in place so they update along with DynamicResource users.
        void SetBrush(string key,Color color)
        {
            if (res.TryGetValue(key,out var value) && value is SolidColorBrush brush)
                brush.Color = color;
            else res[key] = new SolidColorBrush(color);
        }
        for (int i = 0; i < palette.Length; i++)
        {
            var color = Color.Parse(palette[i]);
            res[$"ColorObject{i+1}"] = color;
            SetBrush($"ColorBrush{i+1}",color);
        }
        var background = Color.Parse("#BE" + palette[6][1..]);
        res["ColorObjectBg1"] = background;
        SetBrush("ColorBrushBg1",background);
        res["SystemAccentColor"] = accent;
        SetBrush("JimmBlue",accent);
        res["JimmMotion"] = S.Animations;
        Classes.Set("motion",S.Animations);
        res["JimmCardGlow"] = Color.FromRgb((byte)((accent.R + 255) / 2),(byte)((accent.G + 255) / 2),(byte)((accent.B + 255) / 2));
        var edge = Color.Parse(S.Theme == 0 ? "#106AC4" : "#243E8E");
        header.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0,.5,RelativeUnit.Relative), EndPoint = new RelativePoint(1,.5,RelativeUnit.Relative),
            GradientStops = [new(edge,0),new(Color.Parse(S.Theme == 0 ? "#1277DD" : "#2A4AA8"),.5),new(edge,1)]
        };
        UpdateSocialHeader();
    }
    void ApplyPresentation()
    {
        ApplyPalette();
        var res = Application.Current!.Resources;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture =
                string.IsNullOrWhiteSpace(S.Region) ? SystemRegionCulture : CultureInfo.GetCultureInfo(S.Region);
            var uiCulture = CultureInfo.GetCultureInfo(ctx.Language);
            CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = uiCulture;
            FontFamily = !string.IsNullOrWhiteSpace(S.Font) ? new FontFamily(S.Font) :
                OperatingSystem.IsWindows() ? new FontFamily("avares://JimmCL/Fonts#PCL English, Microsoft YaHei UI") :
                new FontFamily("avares://JimmCL/Fonts#PCL English, " + FontFamily.Default.Name);
            res["JimmVersionFont"] = !string.IsNullOrWhiteSpace(S.Font) ? FontFamily : FontFamily.Default;
        }
        catch (ArgumentException ex) { Report(ex.Message); }
        var previous = wallpaper;
        wallpaper = null;
        if (File.Exists(S.Background))
        {
            try { wallpaper = new Bitmap(S.Background); }
            catch (Exception ex) { Report(ex.Message); }
        }
        previous?.Dispose();
        cached.Clear();
        groups = [
            new(T("启动","Play","啟動"), [
                new("home", T("启动游戏","Play","啟動遊戲"), Home),
                new("instances", T("版本选择","Select version","版本選擇"), Instances),
                new("instance", T("版本设置","Version settings","版本設定"), InstanceOptions),
                new("mods", T("Mod 管理","Mods","Mod 管理"), resources.Manage),
                new("accounts", T("账号管理","Accounts","帳號管理"), AccountPage),
                new("activity", T("任务记录","Activity","工作記錄"),Activity),
                new("online-tasks", T("联机任务","Running tasks","連線工作"),network.Tasks,true)]),
            new(T("资源","Resources","資源"), [
                new("install", T("原版游戏","Minecraft","原版遊戲"), Install, true),
                new("horizon","Horizon",clients.Horizon),
                new("lunar","Lunar",clients.Lunar),
                new("browse","Mod",resources.Browse,true),
                new("horizon-mod","Horizon Mod",clients.HorizonMods),
                new("pack",T("整合包","Modpacks","整合包"),resources.PacksPage,true),
                new("datapack",T("数据包","Data packs","資料包"),resources.DataPacks,true),
                new("resourcepack",T("资源包","Resource packs","資源包"),resources.ResourcePacks,true),
                new("shader",T("光影包","Shaders","光影包"),resources.Shaders,true),
                new("world",T("世界","Worlds","世界"),resources.Worlds,true),
                new("plugin",T("服务端插件","Plugins","伺服器外掛"),resources.Plugins,true),
                new("skins",T("皮肤","Skins","皮膚"),skins.Browse)]),
            new(T("社交","Social","社交"), [
                new("friends",T("网络","Networks","網路"),FriendsPage),
                new("rooms",T("联机","Multiplayer","連線"),network.Rooms,true),
                new("servers",T("服务器","Servers","伺服器"),network.Servers,true)]),
            new(T("设置","Settings","設定"), [
                new("settings",T("启动","Launch","啟動"),Preferences),
                new("link-settings",T("联机","Multiplayer","連線"),LinkSettings),
                new("appearance",T("个性化","Personalization","個人化"),Appearance),
                new("system",T("其他","Other","其他"),SystemSettings),
                new("language",T("语言","Language","語言"),LanguageSettings),
                new("updates",T("软件更新","Updates","軟體更新"),updates.Panel)]),
            new(T("更多","More","更多"), [
                new("help",T("帮助","Help","說明"),maintenance.Help,true),
                new("about",T("关于与鸣谢","About & credits","關於與鳴謝"),About),
                new("tools",T("百宝箱","Toolbox","百寶箱"),new UtilityPages(ctx).Tools,true),
                new("migration",T("数据迁移","Migration","資料移轉"),maintenance.Migration)])
        ];
        foreach (var group in groups) group.Key = group.Pages[0].Id;
        groups[2].Key = "rooms"; // Preserve the existing tab position and top-rooms preference.
        if (!revealHidden)
        {
            groups[2].Pages.RemoveAll(i => (i.Id == "rooms" && S.HideRooms) || (i.Id == "servers" && S.HideServers));
            groups[3].Pages.RemoveAll(i => Hidden(i.Id));
            groups[4].Pages.RemoveAll(i => Hidden(i.Id));
        }
        ApplyTitleLogo(S.LogoMode,S.LogoText,S.LogoImage);
        groups.RemoveAll(g => g.Pages.Count == 0);
        ShowTitle("");
        refreshExtraLabels?.Invoke();
        RefreshSocialPresentation();
    }
    void SetSurface(bool home)
    {
        frame.Background = wallpaper != null ? new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill }
            : Ink("#F5F5F5");
    }
    int Where(string id) => groups.FindIndex(g => g.Pages.Any(p => p.Id == id));
    bool SectionShown(Section section) => section.Id != "friends" || FriendsWindow == null;
    string FriendsFallback => Where("rooms") >= 0 ? "rooms" : Where("servers") >= 0 ? "servers" : "home";

    // Keep the configured sections and their cached views intact while the
    // floating window owns Friends. A reload applies the same visibility rule.
    void RefreshFriendNavigation()
    {
        var social = groups[Where("friends")];
        if (sideGroup?.Key == social.Key)
        {
            sideGroup = null;
            BuildSide(social);
        }
        if (social.Pages.Count == 1)
        {
            // No rooms or servers available, so hide the empty title tab too.
            titleGroups = null;
            ShowTitle(innerTitle);
        }
        if (FriendsWindow != null) OpenPage(FriendsFallback);
        else lastPage.Remove("friends");
    }
    internal void OpenPage(string id) => _ = Navigate(id);
    internal void ShowHome() => OpenPage("home");
    internal bool IsCurrentDetail(Control body, out bool transitioning)
    {
        transitioning = changingPage;
        return accepted && !disposed && details.Count != 0 && ReferenceEquals(page.Content,body);
    }
    internal void ShowDetail(string title, Control body)
    {
        if (!accepted || disposed || page.Content is not Control view || ReferenceEquals(body,view)) return;
        _ = SwitchPage(body, true, () =>
        {
            details.Push((view,innerTitle,sidebar.IsVisible));
            sidebar.IsVisible = false;
            SetSurface(false);
            ShowTitle(title);
        });
    }
    internal void ReplaceDetail(string title, Control body)
    {
        if (!accepted || disposed || page.Content is not Control view || ReferenceEquals(body, view)) return;
        if (details.Count == 0) { ShowDetail(title, body); return; }
        _ = SwitchPage(body, true, () =>
        {
            sidebar.IsVisible = false;
            SetSurface(false);
            ShowTitle(title);
        });
    }
    internal void Back()
    {
        if (details.TryPeek(out var previous))
        {
            _ = SwitchPage(previous.Body, true, () =>
            {
                details.Pop();
                sidebar.IsVisible = previous.Side;
                SetSurface(current == "home" && details.Count == 0);
                ShowTitle(previous.Title);
            });
        }
        else if (innerTitle != "") ShowHome();
    }
    readonly record struct Panes(Control? Left, Control? Right, bool ScaleLeft);
    Panes GetPanes(Control? body)
    {
        if (body is SplitPage split) return new(split.Left,split.Right,split.ScaleLeft);
        if (!sidebar.IsVisible) return new(null,body,false);
        bool scale = sideGroup?.Key == "rooms";
        return new(scale ? sidebar.Child : side,body,scale);
    }

    void ReturnToCurrentPage()
    {
        if (!changingPage) return;
        ++transitionGeneration;
        pendingExit = null;
        changingPage = false;
        var panes = GetPanes(page.Content);
        bool waiting = page.Opacity == 0;
        page.Opacity = sidebar.Opacity = 1;
        page.IsHitTestVisible = true;
        if (panes.Left != null)
        {
            if (waiting) PageMotion.Enter(panes.Left,true,panes.ScaleLeft);
            else PageMotion.Resume(panes.Left);
        }
        if (panes.Right != null)
        {
            if (waiting) PageMotion.Enter(panes.Right,false);
            else PageMotion.Resume(panes.Right);
        }
        SelectTab(Where(current));
        foreach (var entry in sideEntries) entry.Select(current,S.Animations);
    }

    // Adapted from PCL-CE Navigation/PageRouter.cs. Keep the outgoing visual alive
    // during its exit. Only the newest request may mount a page or update history.
    int transitionGeneration;
    bool changingPage;
    Task? pendingExit;
    internal async Task SwitchPage(Control next, bool animateLeft, Action mount)
    {
        int generation = ++transitionGeneration;
        changingPage = true;
        var old = page.Content;
        var outgoing = GetPanes(old);
        animateLeft |= old is SplitPage || next is SplitPage;
        bool animate = S.Animations && old != null && old != next && TopLevel.GetTopLevel(page) != null;
        try
        {
            if (animate && page.Opacity != 0)
            {
                page.IsHitTestVisible = false;
                if (outgoing.Right != null) PageMotion.Exit(outgoing.Right,false);
                if (outgoing.Left != null)
                {
                    if (animateLeft) PageMotion.Exit(outgoing.Left,true,outgoing.ScaleLeft);
                    else if (sidebar.Opacity == 0)
                    {
                        sidebar.Opacity = 1;
                        PageMotion.Enter(outgoing.Left,true,outgoing.ScaleLeft);
                    }
                    else PageMotion.Resume(outgoing.Left);
                }
                // Same-group subpage switches use the WPF Page*Left 130 ms exit;
                // top-level/cross-group switches keep FormMain's 110 ms exit.
                // Another click during the same exit changes the destination,
                // without restarting the timer on a fading or transparent page.
                pendingExit ??= Task.Delay(animateLeft ? 110 : 130,closing.Token);
                await pendingExit;
                if (generation != transitionGeneration || disposed) return;
            }
            pendingExit = null;
            if (outgoing.Right != null) PageMotion.Reset(outgoing.Right);
            if (animateLeft && outgoing.Left != null) PageMotion.Reset(outgoing.Left);
            page.Opacity = 1;
            sidebar.Opacity = 1;
            mount();
            page.ReleaseUnused(cached.Values);
            if (cached.ContainsValue(next)) page.Prepare(next);
            page.Content = next;
            if (animateLeft || old == null)
            {
                if (sidebar.IsVisible)
                    sidebar.Measure(new Size(double.PositiveInfinity, Math.Max(0,Bounds.Height - 48)));
                ResizeLeft(next is SplitPage split ? split.PaneWidth : sidebar.IsVisible ? sidebar.DesiredSize.Width : 0,animate);
            }
            if (animate)
            {
                page.Opacity = 0;
                if (animateLeft) sidebar.Opacity = 0;
                await PageMotion.AfterLayout(page);
                if (generation != transitionGeneration || disposed) return;
                page.Opacity = sidebar.Opacity = 1;
                var incoming = GetPanes(next);
                if (animateLeft && incoming.Left != null) PageMotion.Enter(incoming.Left,true,incoming.ScaleLeft);
                if (incoming.Right != null) PageMotion.Enter(incoming.Right,false);
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        finally
        {
            if (generation == transitionGeneration && !disposed)
            {
                changingPage = false;
                page.IsHitTestVisible = true;
                page.Opacity = 1;
                sidebar.Opacity = 1;
            }
        }
    }
    async Task Navigate(string id)
    {
        if (navigating || !accepted || disposed || OverlayHost.Children.Count > 1) return;
        navigating = true;
        bool handedOff = false;
        try
        {
            if (id == "friends" && FriendsWindow != null) id = FriendsFallback;
            if (Where(id) < 0) id = "home";
            if (id == current && changingPage && details.Count == 0)
            {
                ReturnToCurrentPage();
                return;
            }
            var index = Where(id);
            if (groups[index].Key == "install" && !await AcceptTerms(true)) return;
            if (id is "browse" or "pack" or "datapack" or "resourcepack" or "shader" or "world" or "plugin") await ctx.LoadCatalogKeysAsync();
            if (disposed) return;
            var group = groups[index];
            var section = group.Pages.First(p => p.Id == id);
            if (!cached.TryGetValue(id, out var view))
            {
                view = section.Page();
                if (section.Cache) cached[id] = view;
            }
            bool leftChange = Where(current) != index || details.Count > 0;
            SelectTab(index);
            if (!leftChange && sidebar.IsVisible)
                foreach (var entry in sideEntries) entry.Select(id,S.Animations);
            navigating = false;
            handedOff = true;
            await SwitchPage(view, leftChange, () =>
            {
                details.Clear();
                current = id;
                if (index > 0) lastPage[group.Pages[0].Id] = id;
                SetSurface(id == "home");
                sidebar.IsVisible = index != 0;
                if (sidebar.IsVisible) BuildSide(group);
                var title = index != 0 || id == "home" ? "" : section.Label;
                if (id == "instance") title = InstanceTitle(clients.Selected()?.Name ?? (S.Version.Length != 0 ? DisplayName(ctx.Version,ctx.For(ctx.Version)) : ""));
                ShowTitle(title);
            });
            // A newer navigation request can supersede the transition before the page is shown.
            if (id == "friends" && current == id && !changingPage && !disposed && FriendsWindow == null &&
                page.Content == view && OverlayHost.Children.Count == 1)
                await ShowFriendsBetaNoticeAsync();
        }
        catch (Exception ex) { page.Content = Scroll(Card(Text(ex.Message))); Report(ex.Message); }
        finally { if (!handedOff) navigating = false; }
    }
}
