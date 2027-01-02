using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Motion;
using JimmCL.Desktop.ResourcesUi;
using JimmCL.Desktop.Skins;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Avalonia's Win32 popup width truncation at fractional scaling can make a
    // wrapped Tooltip move its last glyph to a clipped second line (#23042).
    // Keep the short version captions on one line.
    static TextBlock VersionTooltip(string text) => new() { Text = text, TextWrapping = TextWrapping.NoWrap };

    // Adapted from PCL-Community/PCL-CE AnimationService/MySkin/MyRadioButton timing
    // behavior, reduced to a frame clock so the launch panel does not need the
    // CE animation infrastructure.
    sealed class TweenSlot
    {
        public int Version;
    }

    static double EaseOutCubic(double value) => 1d - Math.Pow(1d - value, 3d);

    static double EaseInCubic(double value) => value * value * value;

    static Color LerpColor(Color from, Color to, double progress) => Color.FromArgb(
        (byte)Math.Round(from.A + (to.A - from.A) * progress),
        (byte)Math.Round(from.R + (to.R - from.R) * progress),
        (byte)Math.Round(from.G + (to.G - from.G) * progress),
        (byte)Math.Round(from.B + (to.B - from.B) * progress));

    static Color LaunchColor(int slot) => (Color)Application.Current!.Resources[$"ColorObject{slot}"]!;

    void Tween(Control host, TweenSlot slot, double from, double to, int duration, int delay,
        Action<double> apply, Func<double, double>? ease = null)
    {
        int version = ++slot.Version;
        if (!S.Animations || duration <= 0 || Math.Abs(to - from) < 1e-6)
        {
            apply(to);
            return;
        }
        var top = TopLevel.GetTopLevel(host);
        if (top is null)
        {
            apply(to);
            return;
        }
        long start = Stopwatch.GetTimestamp();
        void Frame(TimeSpan _)
        {
            if (slot.Version != version) return;
            if (!host.IsAttachedToVisualTree())
            {
                apply(to);
                return;
            }
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (elapsed < delay)
            {
                top.RequestAnimationFrame(Frame);
                return;
            }
            double progress = Math.Clamp((elapsed - delay) / duration, 0d, 1d);
            double eased = ease is null ? progress : ease(progress);
            apply(from + (to - from) * eased);
            if (progress < 1d) top.RequestAnimationFrame(Frame);
        }
        top.RequestAnimationFrame(Frame);
    }

    void AnimateBrush(Control host, TweenSlot slot, SolidColorBrush brush, Color to, int duration)
    {
        int version = ++slot.Version;
        Color from = brush.Color;
        if (!S.Animations || duration <= 0 || from == to)
        {
            brush.Color = to;
            return;
        }
        var top = TopLevel.GetTopLevel(host);
        if (top is null)
        {
            brush.Color = to;
            return;
        }
        long start = Stopwatch.GetTimestamp();
        void Frame(TimeSpan _)
        {
            if (slot.Version != version) return;
            if (!host.IsAttachedToVisualTree())
            {
                brush.Color = to;
                return;
            }
            double progress = Math.Clamp(Stopwatch.GetElapsedTime(start).TotalMilliseconds / duration, 0d, 1d);
            brush.Color = LerpColor(from, to, EaseOutCubic(progress));
            if (progress < 1d) top.RequestAnimationFrame(Frame);
        }
        top.RequestAnimationFrame(Frame);
    }

    static void Cell(Grid grid, Control child, int row, int column = 0)
    {
        Grid.SetRow(child,row);
        Grid.SetColumn(child,column);
        grid.Children.Add(child);
    }
    // Returning from another tab during a launch must recover the same run
    // and cancel button. Outside that interval the home page is not cached.
    SplitPage? launchingHome;
    Func<string,Task>? launchLocalSave;
    async Task QuickPlaySave(string worldFolder)
    {
        if (operation != null || isLaunching || clients.Selected() != null) return;
        var version = ctx.Version;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(worldFolder));
        var leaf = ResourcesUi.ResourceFiles.Leaf(Path.GetFileName(folder));
        bool CurrentSave() => ctx.Version == version && clients.Selected() == null &&
            ResourcesUi.ResourceFiles.Resolve(Path.Combine(ctx.Instance,"saves"),leaf) == folder &&
            File.Exists(Path.Combine(folder,"level.dat"));
        if (!CurrentSave()) throw new IOException(T("存档或游戏版本已变更。","The save or version has changed.","存檔或遊戲版本已變更。"));
        await Navigate("home");
        if (current == "home" && CurrentSave() && launchLocalSave != null) await launchLocalSave(leaf);
    }
    Control Home()
    {
        if (launchingHome != null) return launchingHome;
        var external = clients.Selected();
        ctx.Accounts.IndependentClient = external != null;
        // Returning home normally needs only one existence check. Do not scan
        // and sort every Java installation when the current client is valid.
        bool unavailable = false;
        if (external == null && !Game.IsInstalled(S.Version))
        {
            // An offline drive is not an empty library. Preserve the selected
            // version for the next mount and offer the existing folder picker.
            unavailable = !Directory.Exists(ctx.Root);
            if (!unavailable)
            {
                string fallback = "";
                try { fallback = Game.Installed().FirstOrDefault() ?? ""; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unavailable = true; }
                if (!unavailable && fallback != S.Version) ctx.SelectVersion(fallback);
            }
        }
        bool available = external != null || (!unavailable && S.Version.Length > 0);
        string caption = external?.Name ?? (unavailable ? T("游戏文件夹不可用","Game folder unavailable","遊戲資料夾無法使用") :
            available ? DisplayName(S.Version,ctx.For(S.Version)) :
            T("未找到可用的游戏版本","No game version found","未找到可用的遊戲版本"));
        var left = new Border { Name = "PanLaunchLeft" };
        // Keep the login tree attached. Reparenting it clears and reloads the
        // avatar on both entry to the progress page and return from it.
        var layers = new Grid { Children = { left } };
        var compactHost = new Grid { Name = "PanLaunchCompact" };
        var view = new SplitPage(300,layers,HomeDashboard(),scaleLeft:true,compact:compactHost);
        CompactLaunch? compact = null;
        var panel = new Grid { Name = "PanInput", RowDefinitions = new("49,*,54,10,35,20"), Margin = new Thickness(20,0) };
        left.Child = panel;
        bool locked = external == null && ctx.Accounts.ProviderLocked;
        var modes = new LoginStrip(this,compact:false,allowProvider:external == null && !locked)
        {
            Margin = new Thickness(0,22,0,0), IsVisible = !locked
        };
        layers.PropertyChanged += (_,e) => { if (e.Property == IsVisibleProperty && !layers.IsVisible) modes.ResetHover(); };
        var modeHost = new Grid { Children = { modes } };
        Border? single = null;
        if (locked)
        {
            single = ModeSingle("ServerLogo",T("外置登录","External sign-in","外部登入"));
            single.HorizontalAlignment = HorizontalAlignment.Center;
            single.Margin = modes.Margin;
            modeHost.Children.Add(single);
        }
        panel.Children.Add(modeHost);
        var profile = new Border { Name = "PanLogin", VerticalAlignment = VerticalAlignment.Center };
        Cell(panel,profile,1);
        ComboBox? player = null;
        StackPanel? legacy = null;
        Func<Control>? compactLegacy = null;
        if (!LaunchPolicy.OnlineOnly)
        {
            player = new ComboBox { Name = "ComboName", IsEditable = true, IsTextSearchEnabled = false,
                HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = S.OfflineNames, Text = S.OfflineName,
                Height = 28, PlaceholderText = T("游戏用户名","Player name","遊戲使用者名稱") };
            var warning = DownloadStyle.Hint(DownloadStyle.HintText(T(
                "玩家名如果包含英文、数字、下划线以外的内容，可能会无法进入 Minecraft 1.18 以后的世界！",
                "Player names containing characters other than letters, digits and underscores may not work in Minecraft 1.18+ worlds.",
                "玩家名稱如果包含英文、數字、底線以外的內容，可能會無法進入 Minecraft 1.18 以後的世界！")));
            void UpdateNameHint() => warning.IsVisible = player.Text?.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') == true;
            player.PropertyChanged += (_,e) => { if (e.Property == ComboBox.TextProperty) UpdateNameHint(); };
            UpdateNameHint();
            var portrait = Avatar(false);
            legacy = Column(warning,portrait,player);
            var small = new Lazy<Control>(() => CompactOffline(view,player,portrait));
            compactLegacy = () => small.Value;
            legacy.Spacing = 15;
            legacy.Margin = new Thickness(0,0,0,5);
        }
        bool provider = external == null && ctx.Accounts.SelectedProvider != null;
        // The online edition ignores the standard edition's saved mode without changing it.
        bool microsoft = !provider && (LaunchPolicy.OnlineOnly || (S.PreferMicrosoft ?? ctx.Accounts.HasProfile));
        int modeVersion = 0;
        var fadeSlot = new TweenSlot();
        Func<Control> compactProfile = null!;
        void SetProfile(Control content,Func<Control> small)
        {
            profile.Child = content;
            compactProfile = small;
            if (compact != null) compact.Profile.Child = small();
        }
        async Task SwapProfileAsync(int version, Control content,Func<Control> small)
        {
            await Task.Delay(100);
            if (version != modeVersion) return;
            SetProfile(content,small);
            profile.Opacity = 0;
            await Task.Delay(20);
            if (version != modeVersion) return;
            Tween(profile,fadeSlot,0d,1d,100,0,value => profile.Opacity = value,EaseInCubic);
        }
        void SelectMode(bool online, bool change, bool externalLogin = false)
        {
            if (change)
            {
                if (operation != null) return;
                try
                {
#if !JIMMCL_ONLINE_ONLY
                    if (externalLogin) ctx.Accounts.SelectProvider();
                    else
#endif
                    ctx.Accounts.SelectMode(online);
                }
                catch (Exception ex) { Report(ex.Message, HintKind.Red); return; }
                provider = externalLogin;
            }
            microsoft = online;
            modes.Select(online,provider,change);
            compact?.Modes.Select(online,provider);
            Control content;
            Func<Control> small;
#if !JIMMCL_ONLINE_ONLY
            if (provider)
            {
                content = ProviderLogin(ctx.Accounts.VersionProvider != null);
                small = () => CompactAction("CompactProviderLogin",T("外置登录","External sign-in","外部登入"),
                    Glyph("ServerLogo",19), () => { view.SetCollapsed(false); return Task.CompletedTask; });
            }
            else
#endif
            if (online && ctx.Accounts.HasProfile && S.ProfileName.Length != 0)
                content = SignedIn(S.ProfileName,true,out small);
            else if (online || legacy == null || compactLegacy == null)
                content = MicrosoftLogin(view,out small);
            else (content,small) = (legacy,compactLegacy);
            if (!change || !TabMotion)
            {
                modeVersion++;
                fadeSlot.Version++;
                profile.Opacity = 1;
                SetProfile(content,small);
                return;
            }
            // Adapted from PCL-CE PageLaunchLeft PageChange: fade out 100 ms,
            // swap at 100 ms, fade in 100 ms after a 120 ms delay from start.
            int version = ++modeVersion;
            Tween(profile,fadeSlot,profile.Opacity,0d,100,0,value => profile.Opacity = value,EaseOutCubic);
            _ = SwapProfileAsync(version,content,small);
        }
        void ChooseMode(bool online)
        {
            if (!locked && (provider || online != microsoft)) SelectMode(online,true);
        }
        void ChooseProvider()
        {
            if (!locked && !provider) SelectMode(false,true,true);
        }
        modes.Bind(ChooseMode,ChooseProvider);
        SelectMode(microsoft,false);
        var game = Text(unavailable ? T("选择游戏文件夹","Select game folder","選擇遊戲資料夾") :
            available ? T("启动游戏","Launch game","啟動遊戲") : T("下载游戏","Download game","下載遊戲"));
        game.HorizontalAlignment = HorizontalAlignment.Center;
        var version = Text(caption,11);
        version.TextTrimming = TextTrimming.CharacterEllipsis;
        version.TextWrapping = TextWrapping.NoWrap;
        version.Classes.Add("launchVersion");
        version.HorizontalAlignment = HorizontalAlignment.Center;
        var label = Column(game,version);
        label.Spacing = 2;
        Task StartSelected() => StartGame(null);
        async Task StartGame(string? world)
        {
            if (!available) { await Navigate(unavailable ? "instances" : "install"); return; }
            if (operation != null || isLaunching) return;
            if (LaunchPolicy.OnlineOnly)
            {
                if (ctx.Account is not { Type: "msa", AuthServer: null })
                {
                    Report(LaunchPolicy.Notice(ctx));
                    return;
                }
            }
            else if (external?.Kind != "lunar")
            {
                if (provider && ctx.Account.AuthServer == null)
                {
                    view.SetCollapsed(false);
                    Report(T("请先登录外置账号。","Sign in with your provider first.","請先登入外部帳號。"));
                    return;
                }
                if (!provider && !microsoft && player != null)
                {
                    ctx.Accounts.UseOffline(player.Text?.Trim() ?? "");
                }
                else if (microsoft && (!ctx.Accounts.HasProfile || ctx.Account.Type != "msa"))
                {
                    Report(T("请在登录账号后再启动游戏！","Sign in before launching the game.","請先登入帳號再啟動遊戲！"));
                    return;
                }
            }
            await StartFromHome(left,panel,caption,external?.Kind, (ct, run) => external is { } selected
                ? clients.LaunchSelectedAsync(selected.Kind,ct,run)
                : Launch(ct,run,world:world));
        }
        var launch = ActionButton(game.Text!,StartSelected,true);
        left.AttachedToVisualTree += (_,_) => launchLocalSave = StartGame;
        left.DetachedFromVisualTree += (_,_) => { if (launchLocalSave == StartGame) launchLocalSave = null; };
        // Keep the ordinary login path lean. Build the icon controls only on first collapse.
        compactHost.PropertyChanged += (_,e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (!compactHost.IsVisible) { compact?.Modes.Close(); return; }
            if (compact != null) return;
            compact = new CompactLaunch(this,panel,profile,ChooseMode,ChooseProvider,modes.HasProvider);
            compact.Modes.Select(microsoft,provider);
            compact.Profile.Child = compactProfile();
            CompactGameActions(compact,game.Text!,caption,available,StartSelected);
            compactHost.Children.Insert(0,compact);
        };
        launch.Content = label;
        launch.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        launch.HorizontalAlignment = HorizontalAlignment.Stretch;
        launch.Padding = new Thickness(12,0);
        launch.Height = 54;
        if (RoundedLayout) launch.CornerRadius = new CornerRadius(27 * NavigationRoundScale);
        launch.UseLayoutRounding = false;
        launch.Classes.Add("launchAction");
        AutomationProperties.SetName(launch,game.Text!);
        ToolTip.SetTip(launch,VersionTooltip(caption));
        Cell(panel,launch,2);
        var select = ActionButton(T("版本选择","Select version","版本選擇"),() => Navigate("instances"));
        select.HorizontalAlignment = HorizontalAlignment.Stretch;
        select.Height = 35;
        if (RoundedLayout) select.CornerRadius = new CornerRadius(17.5 * NavigationRoundScale);
        select.UseLayoutRounding = false;
        var buttons = new Grid { UseLayoutRounding = false, ColumnDefinitions = new(available ? "*,10,*" : "*") };
        buttons.Children.Add(select);
        if (available)
        {
            var configure = ActionButton(T("版本设置","Version settings","版本設定"),() => Navigate("instance"));
            configure.Padding = select.Padding = new Thickness(4,0);
            configure.Height = 35;
            if (RoundedLayout) configure.CornerRadius = new CornerRadius(17.5 * NavigationRoundScale);
            configure.UseLayoutRounding = false;
            configure.HorizontalAlignment = HorizontalAlignment.Stretch;
            Cell(buttons,configure,0,2);
        }
        buttons.IsVisible = !Hidden("version");
        Cell(panel,buttons,4);
        if (S.CommunityTheme is { Launch: { } layout } theme)
        {
            // Keep the original panel as the launch-progress animation target.
            // Reuse all event handlers, account state and compact-mode bindings.
            var parts = new Dictionary<string, Control> {
                ["modes"] = modeHost, ["profile"] = profile, ["play"] = launch, ["versions"] = buttons
            };
            panel.Children.Clear();
            panel.Margin = default;
            panel.RowDefinitions = new("*");
            panel.Children.Add(Themes.ThemeLayout.Build(layout,parts,S.Theme,OpenPage,CommunityImage,theme.Material));
        }
        if (player != null) player.KeyDown += (_,e) =>
        {
            if (e.Key == Key.Enter && !player.IsDropDownOpen) { e.Handled = true; launch.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); }
        };
        ApplyCommunityHome(view);
        return view;
    }
    Border ModeSingle(string id,string name)
    {
        // Adapted from PCL-CE MyRadioButton/PageLaunchLeft single-mode pill (PanTypeOne).
        var color = new SolidColorBrush(LaunchColor(3));
        var icon = Glyph(id,16);
        icon.Foreground = color;
        var label = Text(name,13);
        label.FontSize = 14;
        label.TextWrapping = TextWrapping.NoWrap;
        label.Foreground = color;
        label.UseLayoutRounding = false;
        return new Border
        {
            Height = 27,
            CornerRadius = new CornerRadius(13.5),
            Background = Ink("#01EAF2FE"),
            Padding = new Thickness(12,0),
            UseLayoutRounding = false,
            Child = Line(15,icon,label)
        };
    }
    // The expanded panel keeps its three independent title-style tabs.
    // The narrow rail uses the icon-only variant inside a click-open popup.
    sealed class LoginStrip : Grid
    {
        readonly MainWindow owner;
        readonly TabHover? hover;
        readonly StackPanel strip = Line(0);
        readonly HeaderTab microsoft;
        readonly HeaderTab? offline;
        readonly HeaderTab? external = null;
        public bool HasProvider => external != null;
        public IEnumerable<Button> Buttons => strip.Children.OfType<Button>();
        public Button Selected => Buttons.Single(b => b.Classes.Contains("current"));

        public LoginStrip(MainWindow owner,bool compact,bool allowProvider)
        {
            this.owner = owner;
            UseLayoutRounding = false;
            strip.HorizontalAlignment = HorizontalAlignment.Center;
            strip.UseLayoutRounding = false;
            if (compact) strip.Spacing = 4;
            var glass = owner.GlassNavigation ? new GlassMenuPresenter(owner,strip,true,login:true) : null;
            hover = compact || LaunchPolicy.OnlineOnly ? null : new TabHover(owner);
            HeaderTab Add(string id,string caption,string icon,double size)
            {
                var glyph = Glyph(icon,compact ? 18 : size);
                if (!compact && icon == "RadioLoginType5") glyph.Width = 13.75;
                var entry = owner.CreateTab(id,caption,glyph,glass,hover,onPanel:true,compact:compact);
                if (compact) ToolTip.SetPlacement(entry.Button,PlacementMode.Bottom);
                strip.Children.Add(entry.Button);
                return entry;
            }
            microsoft = Add(compact ? "CompactMicrosoft" : "MicrosoftLoginTab",
                owner.T("正版","Microsoft","正版"),"RadioLoginType5",16);
            if (!LaunchPolicy.OnlineOnly)
            {
                offline = Add(compact ? "CompactOffline" : "OfflineLoginTab",
                    owner.T("离线","Offline","離線"),"RadioLoginType0",13.6);
#if !JIMMCL_ONLINE_ONLY
                if (allowProvider)
                    external = Add(compact ? "CompactProvider" : "ExternalLoginTab",
                        compact ? owner.T("外置登录","External sign-in","外部登入") : owner.T("外置","External","外部"),
                        "ServerLogo",14);
#endif
            }
            Control row = glass ?? (Control)strip;
            Children.Add(compact ? row : new WidthLane { Child = row, UseLayoutRounding = false });
        }
        public void ResetHover() => hover?.Reset(false);
        public void CenterSelected()
        {
            if (strip.Children.Count == 3) strip.Children.Move(strip.Children.IndexOf(Selected),1);
        }
        public void Bind(Action<bool> choose,Action chooseProvider)
        {
            microsoft.Button.Click += (_,_) => choose(true);
            if (offline != null) offline.Button.Click += (_,_) => choose(false);
            if (external != null) external.Button.Click += (_,_) => chooseProvider();
        }
        public void Select(bool online,bool provider,bool animate)
        {
            IsVisible = !provider || HasProvider;
            bool motion = animate && IsEffectivelyVisible && owner.TabMotion;
            microsoft.Select(online && !provider,motion);
            offline?.Select(!online && !provider,motion);
            external?.Select(provider,motion);
        }
    }
    Button LinkButton(string label,Action action)
    {
        // Adapted from WPF MyTextButton.xaml.vb link hover/press color animation
        // (normal #343d4a, hover #1370f3, pressed #4890f5; 100/200/30 ms).
        var normal = Color.Parse("#343D4A");
        var hover = LaunchColor(3);
        var press = LaunchColor(4);
        var foreground = new SolidColorBrush(normal);
        var text = new TextBlock
        {
            Text = label,
            FontSize = 13,
            Foreground = foreground,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        var button = Click(label,action);
        button.Classes.Add("link");
        button.Content = text;
        button.Background = Brushes.Transparent;
        button.Foreground = foreground;
        button.Padding = new Thickness(0);
        button.MinHeight = 0;
        button.BorderThickness = new Thickness(0);
        AutomationProperties.SetName(button,label);
        var slot = new TweenSlot();
        bool over = false;
        bool pressed = false;
        button.PointerEntered += (_,_) =>
        {
            over = true;
            if (!pressed) AnimateBrush(button,slot,foreground,hover,100);
        };
        button.PointerExited += (_,_) =>
        {
            over = false;
            pressed = false;
            AnimateBrush(button,slot,foreground,normal,200);
        };
        button.AddHandler(InputElement.PointerPressedEvent,(_,e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
            pressed = true;
            AnimateBrush(button,slot,foreground,press,30);
        },RoutingStrategies.Tunnel);
        button.AddHandler(InputElement.PointerReleasedEvent,(_,e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            pressed = false;
            AnimateBrush(button,slot,foreground,over ? hover : normal,over ? 100 : 200);
        },RoutingStrategies.Tunnel);
        return button;
    }
    // PageLaunchLeft (WPF and PCL-CE). The game and external clients share
    // the exact same lifecycle, including preflight failures and cancellation.
    internal async Task StartFromHome(Border left, Grid panel, string caption, string? kind,
        Func<CancellationToken, LaunchRun, Task> launchGame)
    {
        if (operation != null || isLaunching || left.Parent is not Grid layers) return;
        var run = new LaunchRun(kind == "horizon");
        var loader = new MyLoading
        {
            Name = "LoadLaunching", Height = 50, Margin = new Thickness(0, 10, 0, 5), Foreground = Blue,
            Text = "",
            TextError = T("加载失败", "Loading failed", "載入失敗")
        };
        var title = new TextBlock
        {
            Name = "LabLaunchingTitle", Text = T("正在启动游戏","Launching game","正在啟動遊戲"),
            FontSize = 20, Foreground = Blue, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(15,10,15,0), RenderTransform = new SkewTransform { AngleX = -3 },
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var version = new TextBlock
        {
            Name = "LabLaunchingName", Text = caption, FontSize = 13.5, Foreground = Blue,
            // Avalonia adds the fallback font's line gap above this run. Keep
            // the WPF title-to-version baseline distance at both DPI settings.
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(40,1,40,0),
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
            RenderTransform = new SkewTransform { AngleX = -3 }
        };
        var stage = new TextBlock { Name = "LabLaunchingStage", Text = T("初始化", "Initializing", "初始化"), FontSize = 12.5 };
        var method = new TextBlock { Name = "LabLaunchingMethod", Text = LoginMethod(), FontSize = 12.5 };
        var percent = new TextBlock { Name = "LabLaunchingProgress", Text = "0.00 %", FontSize = 12.5 };
        var download = new TextBlock { Name = "LabLaunchingDownload", Text = "0 B/s", FontSize = 12.5 };
        // WPF PageLaunchLeft.xaml:99-113: two star columns with a blue gradient.
        var progressColumns = new ColumnDefinitions("0*,1*");
        var progress = new Grid
        {
            Name = "GridProgress", Height = 4, Margin = new Thickness(30, 12, 30, 27), ColumnDefinitions = progressColumns,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var finished = new Rectangle
        {
            Fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(LaunchColor(4), 0),
                    new GradientStop(LaunchColor(3), 0.6)
                }
            }
        };
        var unfinished = new Rectangle { Fill = new SolidColorBrush(LaunchColor(6)), Opacity = .6 };
        progress.Children.Add(finished);
        Grid.SetColumn(unfinished, 1);
        progress.Children.Add(unfinished);
        var info = new Grid
        {
            Name = "PanLaunchingInfo", ColumnDefinitions = new ColumnDefinitions("0,Auto,15,*,0"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
            Margin = new Thickness(30, 0, 30, 0)
        };
        TextBlock Info(int row, string label, TextBlock value)
        {
            var captionBlock = new TextBlock
            {
                Name = value.Name + "Left", Text = label, FontSize = 12.5, LineHeight = 14.25, Margin = new Thickness(0, 0, 0, 5),
                HorizontalAlignment = HorizontalAlignment.Right, Opacity = .5
            };
            value.Margin = new Thickness(0, 0, 0, 5);
            value.LineHeight = captionBlock.LineHeight;
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetRow(captionBlock, row);
            Grid.SetColumn(captionBlock, 1);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 3);
            info.Children.Add(captionBlock);
            info.Children.Add(value);
            return captionBlock;
        }
        Info(0, T("当前步骤", "Current step", "目前步驟"), stage);
        Info(1, T("登录方式", "Sign-in method", "登入方式"), method);
        var progressLabel = Info(2, T("启动进度", "Launch progress", "啟動進度"), percent);
        progressLabel.Classes.Add("secondary");
        var speedLabel = Info(3, T("下载速度", "Download speed", "下載速度"), download);
        speedLabel.IsVisible = download.IsVisible = false;
        speedLabel.Opacity = download.Opacity = 0;
        var tip = LaunchHint();
        Grid.SetColumnSpan(tip, 5);
        Grid.SetRowSpan(tip, 2);
        Cell(info, tip, 2);
        // Give the information grid its unconstrained natural height while a
        // separate outer slot eases the change in size (including a reversal).
        var infoSlot = new StackPanel { Children = { info } };
        var resize = new TweenSlot();
        info.SizeChanged += (_, e) =>
        {
            var height = e.NewSize.Height;
            if (!e.HeightChanged || e.PreviousSize.Height <= 0 || height <= 0) return;
            var from = double.IsNaN(infoSlot.Height) ? e.PreviousSize.Height : infoSlot.Height;
            Tween(infoSlot, resize, from, height, 180, 0,
                value => infoSlot.Height = value == height ? double.NaN : value, TabSlideEase.Ease);
        };
        var bar = new StackPanel
        {
            Margin = new Thickness(0, -7, 0, 0),
            Effect = new DropShadowEffect { OffsetX = 0, OffsetY = 1.5, BlurRadius = 3,
                Color = Color.Parse("#737373"), Opacity = .15 }
        };
        bar.Children.Add(loader);
        bar.Children.Add(title);
        bar.Children.Add(version);
        bar.Children.Add(progress);
        bar.Children.Add(infoSlot);
        var abort = Click(T("取消","Cancel","取消"),() => operation?.Cancel());
        abort.Name = "BtnCancel";
        abort.Height = 35;
        abort.UseLayoutRounding = false;
        var launching = new Grid { Name = "PanLaunching", RowDefinitions = new("*,Auto,Auto,*,Auto") };
        Cell(launching, bar, 1);
        Grid.SetRow(abort, 4);
        abort.HorizontalAlignment = HorizontalAlignment.Stretch;
        abort.VerticalAlignment = VerticalAlignment.Bottom;
        abort.Margin = new Thickness(20, 0, 20, 20);
        launching.Children.Add(abort);
        var home = left.FindAncestorOfType<SplitPage>();
        var compactHost = home?.CompactLeft as Grid;
        Grid? compactLayer = null;
        Action<double,string>? updateCompact = null;
        if (home != null && compactHost != null)
        {
            (compactLayer,updateCompact) = CompactLaunching(home,launching,caption,abort);
            compactHost.Children.Add(compactLayer);
        }
        string StageName(LaunchRunSnapshot snapshot)
        {
            if (kind == "lunar" && (!LaunchPolicy.OnlineOnly || snapshot.Current != LaunchStepId.Login))
                return T("启动进程","Start game process","啟動程序");
            if (snapshot.State == LaunchStepState.Waiting)
                return T("初始化","Initializing","初始化");
            return snapshot.Current switch
            {
                LaunchStepId.Login when kind == "horizon" => T("正版登录", "Microsoft sign-in", "正版登入"),
                LaunchStepId.Files when kind == "horizon" => T("准备 Horizon 资源", "Prepare Horizon resources", "準備 Horizon 資源"),
                LaunchStepId.StartProcess when kind == "horizon" => T("启动 Horizon 进程", "Start Horizon process", "啟動 Horizon 程序"),
                LaunchStepId.Java => T("获取 Java","Find Java","取得 Java"),
                LaunchStepId.Login => T("登录","Signing in","登入"),
                LaunchStepId.Files => T("补全文件","Completing files","補全檔案"),
                LaunchStepId.Arguments => T("获取启动参数","Prepare launch arguments","取得啟動參數"),
                LaunchStepId.Natives => T("解压文件","Extract files","解壓縮檔案"),
                LaunchStepId.PreLaunch => T("预启动处理","Prepare to launch","預啟動處理"),
                LaunchStepId.CustomCommand => T("执行自定义命令","Run custom commands","執行自訂命令"),
                LaunchStepId.StartProcess => T("启动进程","Start game process","啟動程序"),
                LaunchStepId.WaitWindow => T("等待游戏窗口出现","Wait for game window","等待遊戲視窗出現"),
                LaunchStepId.End => T("结束处理","Finish launch","結束處理"),
                _ => snapshot.State switch
                {
                    LaunchStepState.Done => T("已完成","Completed","已完成"),
                    LaunchStepState.Failed => T("启动失败","Launch failed","啟動失敗"),
                    LaunchStepState.Canceled => T("已取消","Canceled","已取消"),
                    _ => T("初始化","Initializing","初始化")
                }
            };
        }
        double shown = 0d;
        bool entered = false, hasSpeed = false;
        var progressSlot = new TweenSlot();
        var speedFade = new TitleTrack();
        var hintFade = new TitleTrack();
        var samples = new Queue<(long Time, long Bytes)>();
        samples.Enqueue((Stopwatch.GetTimestamp(), 0L));
        void RefreshSpeed(LaunchRunSnapshot snapshot)
        {
            long now = Stopwatch.GetTimestamp();
            long total = run.DownloadedBytes;
            // Average over the last half second of actual payload counters. Do
            // not derive a transfer rate from step weights or verified files.
            while (samples.Count > 1 && Stopwatch.GetElapsedTime(samples.Peek().Time, now).TotalSeconds > .6)
                samples.Dequeue();
            var first = samples.Peek();
            samples.Enqueue((now, total));
            double elapsed = Stopwatch.GetElapsedTime(first.Time, now).TotalSeconds;
            long speed = elapsed > 0 ? (long)((total - first.Bytes) / elapsed) : 0;
            bool show = speed > 0 && snapshot.Current is LaunchStepId.Java or LaunchStepId.Files;
            if (show) download.Text = Clients.UiKit.Speed(speed);
            if (hasSpeed == show) return;
            hasSpeed = show;
            double start = download.Opacity;
            speedLabel.IsVisible = download.IsVisible = true;
            speedFade.Run(download, S.Animations, 110, ms =>
            {
                download.Opacity = TitleMix(start, show ? 1 : 0, ms / 90);
                speedLabel.Opacity = download.Opacity * .5;
                if (ms >= 110 && !show) speedLabel.IsVisible = download.IsVisible = false;
            });
        }
        void Refresh()
        {
            var snapshot = run.Snapshot();
            if (snapshot.State == LaunchStepState.Canceled) return;
            string name = StageName(snapshot);
            if (stage.Text != name) stage.Text = name;
            if (snapshot.IsLaunched) title.Text = T("已启动游戏","Game launched","已啟動遊戲");
            bool showHint = snapshot.IsLaunched && entered;
            // WPF PageLaunchLeft.LaunchingRefresh smoothing; then jump to 100% once launched.
            double previous = shown;
            shown = LaunchRun.SmoothProgress(shown, snapshot.Progress);
            if (showHint) shown = 1d;
            shown = Math.Clamp(shown, 0d, 1d);
            updateCompact?.Invoke(shown,name);
            if (shown != previous)
            {
                percent.Text = (shown * 100d).ToString("0.00", CultureInfo.CurrentCulture) + " %";
                Tween(progress, progressSlot, progressColumns[0].Width.Value, shown, 130, 0, fraction =>
                {
                    progressColumns[0].Width = new GridLength(fraction, GridUnitType.Star);
                    progressColumns[1].Width = new GridLength(1d - fraction, GridUnitType.Star);
                }, TabSlideEase.Ease);
            }
            RefreshSpeed(snapshot);
            if (showHint && !tip.IsVisible)
            {
                tip.IsVisible = true;
                hintFade.Run(tip, S.Animations, 90, ms =>
                {
                    tip.Opacity = ms / 90;
                    percent.Opacity = 1 - tip.Opacity;
                    progressLabel.Opacity = percent.Opacity * .6;
                });
            }
        }
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        bool watching = true;
        async Task WatchProgress()
        {
            while (await timer.WaitForNextTickAsync() && watching && !disposed) Refresh();
        }
        Refresh();
        ClearHints();
        isLaunching = true;
        launchingHome = home;
        // CE PageChangeToLaunching uses one "Launch State Page" animation for
        // both layers. Reusing that track cancels entry on early failure.
        var oldScale = new ScaleTransform(1, 1);
        var newScale = new ScaleTransform(.8, .8);
        panel.RenderTransformOrigin = RelativePoint.Center;
        panel.RenderTransform = oldScale;
        panel.IsHitTestVisible = false;
        launching.RenderTransformOrigin = RelativePoint.Center;
        launching.RenderTransform = newScale;
        launching.Opacity = 0;
        launching.IsHitTestVisible = false;
        layers.Children.Add(launching);
        var monitor = WatchProgress();
        var stateTrack = new TitleTrack();
        void DrawEntry(double ms)
        {
            double oldT = Math.Clamp((ms - 50) / 160, 0, 1);
            oldScale.ScaleX = oldScale.ScaleY = 1 + .2 * oldT;
            panel.Opacity = 1 - EaseInCubic(Math.Clamp((ms - 50) / 110, 0, 1));
            if (ms >= 160) panel.IsVisible = false;
            double newT = Math.Clamp((ms - 150) / 500, 0, 1);
            double s = .8 + .2 * TitleBack.Ease(newT);
            newScale.ScaleX = newScale.ScaleY = s;
            launching.Opacity = Math.Clamp((ms - 150) / 150, 0, 1);
            if (ms >= 200) launching.IsHitTestVisible = true;
            entered = ms >= 650;
        }
        stateTrack.Run(launching, S.Animations, 650, DrawEntry, startOnFirstFrame: true);
        // A detached page no longer receives frame callbacks. Complete the
        // pending state so a return to Home never leaves the user mid-fade.
        launching.DetachedFromVisualTree += (_,_) =>
        {
            if (!watching) return;
            stateTrack.Run(launching, false, 650, DrawEntry);
            speedLabel.IsVisible = download.IsVisible = hasSpeed;
            download.Opacity = hasSpeed ? 1 : 0;
            speedLabel.Opacity = download.Opacity * .5;
            if (tip.IsVisible)
            {
                tip.Opacity = 1;
                percent.Opacity = progressLabel.Opacity = 0;
            }
        };
        try
        {
            await Run(ct => launchGame(ct, run));
        }
        finally
        {
            watching = false;
            timer.Dispose();
            loader.Running = false;
            launching.IsHitTestVisible = false;
            abort.IsEnabled = false;
            panel.IsVisible = true;
            double launchOpacity = launching.Opacity, launchScale = newScale.ScaleX;
            double inputOpacity = panel.Opacity, inputScale = oldScale.ScaleX;
            bool animate = S.Animations && IsVisible && left.IsAttachedToVisualTree() && inputOpacity < 1;
            stateTrack.Run(launching, animate, 350, ms =>
            {
                launching.Opacity = TitleMix(launchOpacity, 0, ms / 150);
                newScale.ScaleX = newScale.ScaleY = TitleMix(launchScale, .8, TitleSoftOut.Ease(ms / 150));
                panel.Opacity = TitleMix(inputOpacity, 1, (ms - 50) / 250);
                var back = TitleBack.Ease((ms - 50) / 300);
                oldScale.ScaleX = oldScale.ScaleY = inputScale + (1 - inputScale) * back;
                if (ms >= 200) panel.IsHitTestVisible = true;
            });
            if (animate)
            {
                try { await Task.Delay(350, closing.Token); }
                catch (OperationCanceledException) { }
            }
            panel.IsHitTestVisible = true;
            panel.Opacity = 1;
            panel.RenderTransform = null;
            layers.Children.Remove(launching);
            if (compactLayer != null) compactHost!.Children.Remove(compactLayer);
            launchingHome = null;
            isLaunching = false;
            if (!disposed) ShowHint();
            await monitor;
        }
        string LoginMethod()
        {
            if (kind == "horizon") return T("Horizon 正版登录", "Horizon Microsoft login", "Horizon 正版登入");
            if (kind == "lunar") return T("Lunar 正版登录", "Lunar Microsoft login", "Lunar 正版登入");
            return ctx.Account.Type switch
            {
                "legacy" => T("离线登录", "Offline login", "離線登入"),
                "mojang" when ctx.Account.AuthServer != null => "Authlib-Injector",
                _ => T("正版登录", "Microsoft login", "正版登入")
            };
        }
    }
    // WPF PanLaunchingHint, with CE's three-line cap so a long custom hint
    // cannot push the cancel button off the smallest supported window.
    Grid LaunchHint()
    {
        var tip = new Grid
        {
            Name = "PanLaunchingHint", HorizontalAlignment = HorizontalAlignment.Center,
            Width = 260, Margin = new Thickness(-10, 16, -10, 2), Opacity = 0, IsVisible = false
        };
        var border = new Border
        {
            Margin = new Thickness(0, 8, 0, 0), BorderBrush = Ink("#343D4A"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Opacity = .5,
            Clip = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(0, 0, 260, 1000)), new RectangleGeometry(new Rect(94, 0, 72, 10)))
        };
        tip.Children.Add(border);
        tip.Children.Add(new TextBlock
        {
            Text = T("你知道吗", "Did you know?", "你知道嗎"), FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Foreground = Ink("#343D4A"), Opacity = .5
        });
        tip.Children.Add(new TextBlock
        {
            Name = "LabLaunchingHint", Text = RandomLaunchHint(), FontSize = 12.5, Margin = new Thickness(11,21,11,10),
            MaxHeight = 54, MaxLines = 3, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        return tip;
    }

    string RandomLaunchHint()
    {
        // Same one-megabyte limit and blank-line handling as ToolboxServices.GetHintFromFile.
        try
        {
            var file = new FileInfo(LegacyDirectories.Resolve(ctx.Data, "hints.txt"));
            if (file.Exists && file.Length <= 1024 * 1024)
            {
                var custom = File.ReadAllLines(file.FullName).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
                if (custom.Length != 0) return custom[Random.Shared.Next(custom.Length)];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        string[] hints =
        [
            T("在版本选择页面，右键版本也能进入实例设置。","Right-click a version in Versions to open its settings.","在版本選擇頁面，右鍵版本也能進入實例設定。"),
            T("在实例设置中可以单独选择 Java 和调整内存。","Choose Java and adjust memory for each instance in its settings.","在實例設定中可以單獨選擇 Java 和調整記憶體。"),
            T("世界存档很重要，记得定期备份。","Back up your worlds regularly.","世界存檔很重要，記得定期備份。"),
            T("下载页还可以搜索世界和服务端插件。","You can also search for worlds and server plugins in Resources.","下載頁還可以搜尋世界和伺服器外掛。"),
            T("在个性化中可以分别设置全局字体和 MOTD 字体。","In Personalization, you can set separate fonts for JimmCL and the MOTD.","在個人化中可以分別設定全域字型和 MOTD 字型。"),
            T("联机时，房主要先在游戏里对局域网开放。","To host a world, select Open to LAN in Minecraft first.","連線時，房主要先在遊戲裡對區域網路開放。"),
            T("在社交页选择服务器，可以管理自己的世界。","Open Servers in Social to manage your worlds.","在社交頁選擇伺服器，可以管理自己的世界。"),
            T("在 JimmCL 文件夹下新建 hints.txt，可自定义启动时的提示。","Create hints.txt in the JimmCL folder to customize startup tips.","在 JimmCL 資料夾下新增 hints.txt，可自訂啟動時的提示。"),
            T("今日人品只是一项娱乐功能。","Daily fortune is just for fun.","今日人品只是一項娛樂功能。"),
            T("JimmCL 的原版 PCL 作者是龙腾猫跃。","龙腾猫跃 created PCL, the launcher JimmCL is based on.","JimmCL 的原版 PCL 作者是龙腾猫跃。"),
            LaunchPolicy.OnlineOnly
                ? T("此版本仅支持微软正版登录，不会接收普通版更新。","This edition requires Microsoft sign-in and does not receive standard edition updates.","此版本僅支援微軟正版登入，不會接收普通版更新。")
                : T("通过关于页可以打开 JimmCL 仓库并检查更新。","Open About to visit the JimmCL repository and check for updates.","透過關於頁可以開啟 JimmCL 儲存庫並檢查更新。"),
            T("切换界面语言不会改动你的游戏设置。","Changing the interface language leaves your game settings intact.","切換介面語言不會改動你的遊戲設定。"),
            T("内存优化不一定提高游戏帧率，效果取决于当前系统状态。","Memory optimization may or may not improve FPS, depending on your system.","記憶體最佳化不一定提高遊戲幀率，效果取決於目前系統狀態。")
        ];
        return hints[Random.Shared.Next(hints.Length)];
    }

    Control SignedIn(string name,bool microsoft,out Func<Control> compact)
    {
        // Adapted from PCL-CE PageLoginProfileSkin (120 ms tray fade, menu-open/
        // pointer-inside hide guard, edit/skin menus) and WPF PageLoginMsSkin
        // (layout, #eaf2fe PanButtons, 10,3,9,3 padding, tooltips and links).
        var data = new Grid { RowDefinitions = new("75,30,13,30,19"), Margin = new Thickness(0,60,0,5), Background = Brushes.Transparent };
        var face = Avatar(microsoft);
        // PageLoginMsSkin routes clicks through the hover tray.
        face.IsHitTestVisible = false;
        face.Focusable = false;
        face.VerticalAlignment = VerticalAlignment.Top;
        Cell(data,face,0);
        var user = Text(name);
        user.FontSize = microsoft ? 17 : 14;
        user.FontWeight = FontWeight.Normal;
        user.TextWrapping = TextWrapping.NoWrap;
        user.TextTrimming = TextTrimming.CharacterEllipsis;
        user.HorizontalAlignment = HorizontalAlignment.Center;
        user.Margin = new Thickness(8,0);
        TextBlock? email = null;
        if (!microsoft && !Hidden("mail") && ctx.Account is { AuthServer: not null, ServiceUsername.Length: > 0 })
        {
            // PageLoginAuthSkin: the provider login sits below the character name.
            // Look up only the active session and drop text when leaving the page.
            email = Text("",12);
            email.Name = "TextEmail";
            email.Margin = new Thickness(8,4,8,0);
            email.HorizontalAlignment = HorizontalAlignment.Center;
            email.TextWrapping = TextWrapping.NoWrap;
            email.TextTrimming = TextTrimming.CharacterEllipsis;
            email.Foreground = Ink("#8C8C8C");
            email.AttachedToVisualTree += (_,_) =>
            {
                var currentAccount = ctx.Account;
                email.Text = currentAccount.AuthServer != null && currentAccount.Name == name && !Hidden("mail")
                    ? currentAccount.ServiceUsername : null;
                email.IsVisible = !string.IsNullOrWhiteSpace(email.Text);
            };
            email.DetachedFromVisualTree += (_,_) => email.Text = null;
            data.RowDefinitions[1].Height = GridLength.Auto;
            data.RowDefinitions[1].MinHeight = 30;
            Cell(data,new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { user,email } },1);
        }
        else Cell(data,user,1);
        Button IconAction(string key,string label,Func<Task> action)
        {
            var button = ActionButton(label,action);
            button.Content = Glyph(key,15);
            button.Classes.Add("flat");
            button.Width = button.Height = 24;
            ToolTip.SetTip(button,label);
            AutomationProperties.SetName(button,label);
            return button;
        }
        var skinMenu = new ContextMenu { HorizontalOffset = 10, VerticalOffset = 18 };
        var editMenu = new ContextMenu { HorizontalOffset = 10, VerticalOffset = 18 };
        var tray = AccountTray(skinMenu,editMenu);
        tray.Opacity = 0;
        tray.IsHitTestVisible = false;
        if (S.Animations)
            tray.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120), Easing = new CubicEaseOut() }];
        bool IsMenuOpen() => skinMenu.IsOpen || editMenu.IsOpen;
        void ShowTray()
        {
            tray.IsHitTestVisible = true;
            tray.Opacity = 1;
        }
        void HideTray()
        {
            if (data.IsPointerOver || IsMenuOpen()) return;
            tray.Opacity = 0;
            tray.IsHitTestVisible = false;
        }
        void MenuClosed()
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!data.IsPointerOver && !IsMenuOpen())
                {
                    tray.Opacity = 0;
                    tray.IsHitTestVisible = false;
                }
            });
        }
        void AddMenu(ContextMenu menu,string header,Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_,_) =>
            {
                try { action(); }
                catch (Exception ex) { Report(ex.Message, HintKind.Red); }
            };
            menu.Items.Add(item);
        }
        void AddAsyncMenu(ContextMenu menu,string header,Func<Task> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_,_) =>
            {
                try { await action(); }
                catch (Exception ex) { Report(ex.Message, HintKind.Red); }
            };
            menu.Items.Add(item);
        }
        string? ActiveSkinFile()
        {
            string fallback = Path.Combine(AppContext.BaseDirectory,"Images","Skins","Steve.png");
            if (microsoft)
            {
                string active = S.ProfileSkin;
                if (MinecraftSkinClient.TextureUri(active) is { } url)
                {
                    string key = url.Segments[2];
                    string cached = Path.Combine(ctx.Data,"avatars",key + ".png");
                    if (File.Exists(cached)) return cached;
                }
            }
            else if (!LaunchPolicy.OnlineOnly && File.Exists(ctx.OfflineSkinPath)) return ctx.OfflineSkinPath;
            return File.Exists(fallback) ? fallback : null;
        }
        void RefreshSkin()
        {
            ctx.ClearAppliedSkin();
            if (microsoft)
            {
                try
                {
                    string active = S.ProfileSkin;
                    if (MinecraftSkinClient.TextureUri(active) is { } url)
                    {
                        string cached = Path.Combine(ctx.Data,"avatars",url.Segments[2] + ".png");
                        if (File.Exists(cached)) File.Delete(cached);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            ShowHome();
        }
        async Task SaveSkinFileAsync()
        {
            byte[]? applied = microsoft ? ctx.CurrentAppliedSkin?.ToArray() : null;
            string? source = ActiveSkinFile();
            if (applied is null && source is null) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = applied is not null ? "skin.png" : Path.GetFileName(source!),
                FileTypeChoices = new[] { new FilePickerFileType("PNG") { Patterns = new[] { "*.png" } } }
            });
            if (file?.TryGetLocalPath() is not { } target) return;
            if (applied is not null) await File.WriteAllBytesAsync(target, applied);
            else File.Copy(source!,target,overwrite: true);
            Report(T("皮肤保存成功","Skin saved","皮膚已儲存"), HintKind.Green);
        }
        void AddSkinActions(ContextMenu menu)
        {
            AddAsyncMenu(menu,T("修改皮肤","Change skin","修改皮膚"),OpenWardrobe);
            AddMenu(menu,T("刷新皮肤","Refresh skin","重新整理皮膚"),RefreshSkin);
            AddAsyncMenu(menu,T("保存皮肤文件","Save skin file","儲存皮膚檔案"),SaveSkinFileAsync);
            menu.Items.Add(new Separator());
            AddAsyncMenu(menu,T("修改披风","Change cape","修改披風"),() => OpenWardrobeAt(true));
            AddAsyncMenu(menu,T("刷新披风列表","Refresh capes","重新整理披風清單"),() => OpenWardrobeAt(true));
            AddMenu(menu,T("使用 CDKEY 兑换奖励","Redeem a CDKEY reward","使用 CDKEY 兌換獎勵"),
                () => ctx.Open("https://www.minecraft.net/zh-hans/redeem"));
        }
        skinMenu.Closed += (_,_) => MenuClosed();
        void AddAccountLinks(ContextMenu menu)
        {
            AddMenu(menu,T("修改密码","Change password","修改密碼"),
                () => ctx.Open("https://account.live.com/password/Change"));
            AddMenu(menu,T("修改玩家名","Change player name","修改玩家名稱"),
                () => ctx.Open("https://www.minecraft.net/zh-hans/msaprofile/mygames/editprofile"));
        }
        editMenu.Closed += (_,_) => MenuClosed();
        async Task SwitchAccount()
        {
            if (operation != null) return;
            if (email != null) email.Text = null;
            if (microsoft) await ctx.Accounts.SwitchMicrosoftAsync();
            else
            {
                await ctx.Accounts.SignOut();
                if (!LaunchPolicy.OnlineOnly) ctx.Accounts.SelectMode(true);
            }
            cached.Remove("home");
            ShowHome();
        }
        Border AccountTray(ContextMenu skin,ContextMenu edit,Action? dismiss = null)
        {
            // Each layout owns its menu targets, but the three actions share the same handlers.
            AddSkinActions(skin);
            AddAccountLinks(edit);
            var wardrobe = IconAction("BtnSkin",T("衣柜","Wardrobe","衣櫃"),() =>
            {
                dismiss?.Invoke();
                return OpenWardrobe();
            });
            wardrobe.ContextMenu = skin;
            string label = T("修改信息","Edit profile","修改資訊");
            var profile = Bare("flat",label,Glyph("BtnEdit",15));
            profile.Width = profile.Height = 24;
            ToolTip.SetTip(profile,label);
            profile.ContextMenu = edit;
            profile.Click += (_,_) => edit.Open(profile);
            var change = IconAction("BtnExit",T("切换账号","Switch account","切換帳號"),() =>
            {
                dismiss?.Invoke();
                return SwitchAccount();
            });
            var actions = Line(9,wardrobe,profile,change);
            if (RoundedLayout)
                foreach (var button in actions.Children.OfType<Button>())
                    button.CornerRadius = new CornerRadius(12 * NavigationRoundScale);
            return new Border { Name = "AccountTray", CornerRadius = new CornerRadius(RoundedLayout ? 15 * NavigationRoundScale : 5),
                Background = new SolidColorBrush(LaunchColor(8)), Padding = new Thickness(10,3,9,3),
                HorizontalAlignment = HorizontalAlignment.Center, Child = actions };
        }
        compact = () =>
        {
            var portrait = CompactAvatar(face,name + Environment.NewLine + T("衣柜","Wardrobe","衣櫃"),OpenWardrobe);
            var more = CompactAccountTray(dismiss => AccountTray(new ContextMenu(),new ContextMenu(),dismiss));
            return new StackPanel { Children = { portrait,more } };
        };
        data.PointerEntered += (_,_) => ShowTray();
        data.PointerExited += (_,_) => HideTray();
        data.GotFocus += (_,_) => ShowTray();
        Cell(data,tray,3);
        return data;
    }
    async Task OpenWardrobe()
    {
        await OpenWardrobeAt(false);
    }
    async Task OpenWardrobeAt(bool capes)
    {
        if (await AcceptTerms(true)) ShowDetail(T("皮肤衣柜","Wardrobe","皮膚衣櫃"),skins.Wardrobe(capes));
    }
    Button Avatar(bool premium)
    {
        // Adapted from PCL-CE MySkin/MySkinViewModel and WPF PageLaunch/MySkin:
        // ColorObject2 shadow, hover/press motion, 48/56 face/hat crops and the
        // >=32 size + transparency/color-difference hat visibility check.
        var shadowSlot = new TweenSlot();
        var scaleSlot = new TweenSlot();
        var shadow = new DropShadowEffect
        {
            BlurRadius = 10,
            OffsetX = 0,
            OffsetY = 0,
            Color = LaunchColor(2),
            Opacity = .2
        };
        var scale = new ScaleTransform(1,1);
        var host = new Grid
        {
            Width = 64,
            Height = 64,
            Background = Ink("#01EAF2FE"),
            Effect = shadow,
            RenderTransformOrigin = new RelativePoint(0.5,0.5,RelativeUnit.Relative),
            RenderTransform = scale
        };
        var button = Bare("flat",T("皮肤衣柜","Wardrobe","皮膚衣櫃"),host);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Click += async (_,_) =>
        {
            try
            {
                if (premium) await OpenWardrobe();
                else await Navigate("settings");
            }
            catch (Exception ex) { Report(ex.Message, HintKind.Red); }
        };
        void ScaleTo(double target)
        {
            Tween(button,scaleSlot,scale.ScaleX,target,60,0,value => { scale.ScaleX = scale.ScaleY = value; },EaseOutCubic);
        }
        button.PointerEntered += (_,_) =>
            Tween(button,shadowSlot,shadow.Opacity,.8,200,100,value => shadow.Opacity = value);
        button.PointerExited += (_,_) =>
        {
            Tween(button,shadowSlot,shadow.Opacity,.2,200,0,value => shadow.Opacity = value);
            ScaleTo(1);
        };
        button.AddHandler(InputElement.PointerPressedEvent,(_,e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
            ScaleTo(.9);
        },RoutingStrategies.Tunnel);
        button.AddHandler(InputElement.PointerReleasedEvent,(_,e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            ScaleTo(1);
        },RoutingStrategies.Tunnel);
        var faceImage = PortraitLayer(48);
        var hatImage = PortraitLayer(56);
        host.Children.Add(faceImage);
        host.Children.Add(hatImage);
        var painter = new PortraitPaint(faceImage,hatImage);
        string fallback = Path.Combine(AppContext.BaseDirectory,"Images","Skins","Steve.png");
        void Paint(string path) => painter.Paint(path);
        void PaintBytes(byte[] bytes) => painter.PaintBytes(bytes);
        CancellationTokenSource? loader = null;
        void SkinChanged()
        {
            if (!premium)
            {
                if (!LaunchPolicy.OnlineOnly) Paint(File.Exists(ctx.OfflineSkinPath) ? ctx.OfflineSkinPath : fallback);
                return;
            }
            if (ctx.CurrentAppliedSkin is not { } png) return;
            loader?.Cancel();
            PaintBytes(png);
        }
        button.AttachedToVisualTree += async (_,_) =>
        {
            ctx.SkinChanged += SkinChanged;
            try
            {
                shadow.Color = LaunchColor(2);
                Paint(fallback);
                if (!premium)
                {
                    if (!LaunchPolicy.OnlineOnly) Paint(ctx.OfflineSkinPath);
                    return;
                }
                loader = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                var token = loader.Token;
                if (ctx.CurrentAppliedSkin is { } applied) { PaintBytes(applied); return; }
                await WaitForWindowEntranceAsync(token);
                string credential = S.ProfileCredential, initialUuid = S.ProfileUuid;
                bool SameProfile() => ctx.Accounts.HasProfile && S.ProfileCredential == credential &&
                    (initialUuid.Length == 0 || S.ProfileUuid == initialUuid);
                var client = new MinecraftSkinClient(ctx);
                var url = MinecraftSkinClient.TextureUri(S.ProfileSkin);
                if (url is null)
                {
                    string uuid = initialUuid;
                    if (uuid.Length == 0)
                    {
                        uuid = (await ctx.Accounts.ResolveAsync(token)).Uuid;
                        url = MinecraftSkinClient.TextureUri(S.ProfileSkin);
                    }
                    url ??= await client.PublicSkinAsync(uuid, token);
                    token.ThrowIfCancellationRequested();
                    if (url is null || !SameProfile()) return;
                }
                if (SameProfile() && S.ProfileSkin != url.AbsoluteUri)
                {
                    S.ProfileSkin = url.AbsoluteUri;
                    ctx.Save();
                }
                string key = url.Segments[2];
                var folder = Path.Combine(ctx.Data,"avatars");
                string file = Path.Combine(folder,key + ".png");
                if (!File.Exists(file))
                {
                    var bytes = await client.MinecraftTextureAsync(url.AbsoluteUri,token);
                    if (!SkinImage.IsJavaSkin(SkinImage.Decode(bytes))) return;
                    token.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(folder);
                    LocalState.Write(file,bytes);
                }
                token.ThrowIfCancellationRequested();
                if (SameProfile())
                {
                    Paint(file);
                    PortraitCacheChanged?.Invoke();
                    Friends.RefreshFace();
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
        };
        button.DetachedFromVisualTree += (_,_) =>
        {
            ctx.SkinChanged -= SkinChanged;
            shadowSlot.Version++;
            scaleSlot.Version++;
            scale.ScaleX = scale.ScaleY = 1;
            shadow.Opacity = .2;
            loader?.Cancel(); loader?.Dispose(); loader = null;
            painter.Clear();
        };
        return button;
    }
    Control MicrosoftLogin(SplitPage view,out Func<Control> compact)
    {
        // Adapted from WPF PageLoginMs: PanEmpty 0,10,0,0 margin, 25 px logo gap,
        // 30 px link row gap, 0.3 link opacity and WPF MyTextButton link motion.
        var logo = Glyph("MsLogo",40);
        logo.Foreground = new SolidColorBrush(LaunchColor(2)); logo.Opacity = .7;
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        var items = new List<object> { T("添加新账号","Add account","新增帳號") };
        items.AddRange(ctx.Accounts.SavedProfiles);
        var options = new ComboBox { Name = "ComboAccounts", HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = 28, ItemsSource = items };
        options.SelectedIndex = 0;
        string caption = T("登录","Sign in","登入");
        var login = new Button { Name = "BtnLogin", Content = caption, Classes = { "primary" } };
        compact = () =>
        {
            var signIn = CompactAction("CompactSignIn",caption,Glyph("MsLogo",32),() =>
            {
                RevealAccountField(view,options);
                return Task.CompletedTask;
            });
            signIn.VerticalAlignment = VerticalAlignment.Center;
            return signIn;
        };
        login.Click += async (_,_) =>
        {
            if (operation != null)
            {
                EnqueueHint(T("有任务正在运行，请等待当前任务完成后再登录。",
                    "Another task is running. Wait for it to finish before signing in.",
                    "有工作正在執行，請等待目前工作完成後再登入。"),HintKind.Blue);
                return;
            }
            try
            {
                options.IsEnabled = login.IsEnabled = false;
                login.Content = "0%";
                await LoginMicrosoftAsync(options.SelectedItem as SavedMicrosoftProfile, progress => login.Content = $"{progress}%");
            }
            finally
            {
                login.Content = caption;
                options.IsEnabled = login.IsEnabled = true;
            }
        };
        login.Width = ctx.Language == "en-US" ? 80 : 60;
        login.Height = 28;
        login.Padding = new Thickness(3,0);
        var credentials = new Grid { ColumnDefinitions = new("*,10,Auto"), Margin = new Thickness(0,25,0,0), Children = { options } };
        Cell(credentials,login,0,2);
        var buy = LinkButton(T("»  购买正版","»  Buy Minecraft","»  購買正版"),
            () => ctx.Open("https://www.xbox.com/zh-cn/games/store/minecraft-java-bedrock-edition-for-pc/9nxp44l49shj"));
        var site = LinkButton(T("»  前往官网","»  Official website","»  前往官網"),
            () => ctx.Open("https://www.minecraft.net/zh-hans"));
        var links = Line(30,buy,site);
        links.HorizontalAlignment = HorizontalAlignment.Center;
        links.Margin = new Thickness(2,30,2,0);
        links.Opacity = .3;
        var body = Column(logo,credentials,links);
        body.Spacing = 0;
        body.Margin = new Thickness(0,10,0,0);
        return body;
    }
}
