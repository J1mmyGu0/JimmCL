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
using JimmCL.Desktop.Skins;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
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

    static Color LaunchColorObject2()
    {
        if (Application.Current is { } application
            && application.TryFindResource("ColorObject2", out var value))
        {
            if (value is Color color) return color;
            if (value is ISolidColorBrush brush) return brush.Color;
        }
        // WPF ColorObject2 fallback (#0b5bcb).
        return Color.Parse("#0B5BCB");
    }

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
    Control Home()
    {
        var external = clients.Selected();
        var ids = Game.Installed().ToArray();
        if (external == null && !ids.Contains(S.Version) && (S.Version.Length != 0 || ids.Length > 0))
            ctx.SelectVersion(ids.FirstOrDefault() ?? "");
        bool available = external != null || S.Version.Length > 0;
        string caption = external?.Name ?? (available ? DisplayName(S.Version,ctx.For(S.Version)) :
            T("未找到可用的游戏版本","No game version found","未找到可用的遊戲版本"));
        var view = new Grid { ColumnDefinitions = new("300,*") };
        var left = new Border { Background = Ink("#FCFEFEFE") };
        view.Children.Add(left);
        Cell(view,Divider(),0,1);
        var panel = new Grid { RowDefinitions = new("49,*,54,10,35,20"), Margin = new Thickness(20,0) };
        left.Child = panel;
        var (ms, setMs) = LoginTab("RadioLoginType5",T("正版","Microsoft","正版"),16);
        var (offline, setOffline) = LoginTab("RadioLoginType0",T("离线","Offline","離線"),13.6);
        var modes = Line(8,ms,offline);
        modes.HorizontalAlignment = HorizontalAlignment.Center;
        modes.Margin = new Thickness(0,22,0,0);
        var single = ModeSingle("RadioLoginType5",T("第三方登录","Third-party sign-in","第三方登入"));
        single.HorizontalAlignment = HorizontalAlignment.Center;
        single.Margin = new Thickness(0,22,0,0);
        var modeHost = new Grid();
        modeHost.Children.Add(modes);
        modeHost.Children.Add(single);
        panel.Children.Add(modeHost);
        var profile = new Border { VerticalAlignment = VerticalAlignment.Center };
        Cell(panel,profile,1);
        var player = new AutoCompleteBox { ItemsSource = S.OfflineNames, Text = S.OfflineName, MinimumPrefixLength = 0,
            Height = 28, PlaceholderText = T("游戏用户名","Player name","遊戲使用者名稱") };
        var legacy = Column(Avatar(false),player);
        legacy.Spacing = 15;
        legacy.Margin = new Thickness(0,0,0,5);
        bool provider = ctx.Account.AuthServer != null;
        // WPF Settings defaults LoginType to Legacy; only an explicit saved
        // choice (or an existing profile) selects Microsoft on first render.
        bool microsoft = !provider && (S.PreferMicrosoft ?? ctx.Accounts.HasProfile);
        int modeVersion = 0;
        var fadeSlot = new TweenSlot();
        async Task SwapProfileAsync(int version, Control content)
        {
            await Task.Delay(100);
            if (version != modeVersion) return;
            profile.Child = content;
            profile.Opacity = 0;
            await Task.Delay(20);
            if (version != modeVersion) return;
            Tween(profile,fadeSlot,0d,1d,100,0,value => profile.Opacity = value,EaseInCubic);
        }
        void SelectMode(bool online, bool change)
        {
            if (change)
            {
                if (operation != null) return;
                try { ctx.Accounts.SelectMode(online); }
                catch (Exception ex) { Report(ex.Message); return; }
                provider = false;
            }
            microsoft = online;
            setMs(online && !provider,change);
            setOffline(!online && !provider,change);
            modes.IsVisible = !provider;
            single.IsVisible = provider;
            Control content =
                provider || (online && ctx.Accounts.HasProfile && S.ProfileName.Length != 0)
                    ? SignedIn(provider ? ctx.Account.Name : S.ProfileName,!provider)
                    : online ? MicrosoftLogin() : legacy;
            if (!change || !S.Animations)
            {
                modeVersion++;
                profile.Opacity = 1;
                profile.Child = content;
                return;
            }
            // Adapted from PCL-CE PageLaunchLeft PageChange: fade out 100 ms,
            // swap at 100 ms, fade in 100 ms after a 120 ms delay from start.
            int version = ++modeVersion;
            Tween(profile,fadeSlot,profile.Opacity,0d,100,0,value => profile.Opacity = value,EaseOutCubic);
            _ = SwapProfileAsync(version,content);
        }
        ms.Click += (_,_) => { if (!microsoft) SelectMode(true,true); };
        offline.Click += (_,_) => { if (microsoft || provider) SelectMode(false,true); };
        SelectMode(microsoft,false);
        var game = Text(available ? T("启动游戏","Launch game","啟動遊戲") : T("下载游戏","Download game","下載遊戲"));
        game.HorizontalAlignment = HorizontalAlignment.Center;
        var version = Text(caption,11);
        version.TextTrimming = TextTrimming.CharacterEllipsis;
        version.TextWrapping = TextWrapping.NoWrap;
        version.Foreground = Ink("#909090");
        version.HorizontalAlignment = HorizontalAlignment.Center;
        var label = Column(game,version);
        label.Spacing = 2;
        var launch = ActionButton(game.Text!,async () =>
        {
            if (!available) { await Navigate("install"); return; }
            if (operation != null) return;
            if (external?.Kind != "lunar")
            {
                if (!provider && !microsoft)
                {
                    ctx.Accounts.UseOffline(player.Text?.Trim() ?? "");
                }
                else if (microsoft && (!ctx.Accounts.HasProfile || ctx.Account.Type != "msa"))
                {
                    Report(T("请在登录账号后再启动游戏！","Sign in before launching the game.","請先登入帳號再啟動遊戲！"));
                    return;
                }
            }
            await StartFromHome(left,panel,caption,external?.Kind);
        },true);
        launch.Content = label;
        launch.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        launch.HorizontalAlignment = HorizontalAlignment.Stretch;
        launch.Padding = new Thickness(12,0);
        launch.Height = 54;
        launch.UseLayoutRounding = false;
        launch.BorderBrush = S.Theme == 0 ? Blue : Ink("#203981");
        AutomationProperties.SetName(launch,game.Text!);
        ToolTip.SetTip(launch,caption);
        Cell(panel,launch,2);
        var select = ActionButton(T("版本选择","Select version","版本選擇"),() => Navigate("instances"));
        select.HorizontalAlignment = HorizontalAlignment.Stretch;
        select.Height = 35;
        select.UseLayoutRounding = false;
        var buttons = new Grid { UseLayoutRounding = false, ColumnDefinitions = new(available ? "*,10,*" : "*") };
        buttons.Children.Add(select);
        if (available)
        {
            var configure = ActionButton(T("版本设置","Version settings","版本設定"),() => Navigate("instance"));
            configure.Padding = select.Padding = new Thickness(4,0);
            configure.Height = 35;
            configure.UseLayoutRounding = false;
            configure.HorizontalAlignment = HorizontalAlignment.Stretch;
            Cell(buttons,configure,0,2);
        }
        Cell(panel,buttons,4);
        player.KeyDown += (_,e) =>
        {
            if (e.Key == Key.Enter && !player.IsDropDownOpen) { e.Handled = true; launch.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); }
        };
        return view;
    }
    Border ModeSingle(string id,string name)
    {
        // Adapted from PCL-CE MyRadioButton/PageLaunchLeft single-mode pill (PanTypeOne).
        var color = new SolidColorBrush(Color.Parse("#1370F3"));
        var icon = Glyph(id,16);
        icon.Foreground = color;
        var label = Text(name,13);
        label.FontSize = 13;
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
            Child = Line(8,icon,label)
        };
    }
    (Button Button, Action<bool,bool> Select) LoginTab(string id,string name,double iconSize)
    {
        // Adapted from PCL-CE MyRadioButton.axaml.cs Highlight colors/timings and
        // WPF PageLaunchLeft MyRadioButton (13.5 radius, height 27, 16/13.6 icons,
        // 8 px logo-text gap, 13 px text, #1370f3 accent).
        const int mouseIn = 90;
        const int mouseOut = 150;
        const int checkTime = 120;
        var accent = Color.Parse("#1370F3");
        var semiTransparent = Color.Parse("#01EAF2FE");
        var hoverColor = Color.Parse("#E0EAFD");
        var pressColor = Color.Parse("#D5E6FD");
        var foreground = new SolidColorBrush(accent);
        var background = new SolidColorBrush(semiTransparent);
        var icon = Glyph(id,iconSize);
        icon.Foreground = foreground;
        var label = Text(name,13);
        label.FontSize = 13;
        label.TextWrapping = TextWrapping.NoWrap;
        label.Foreground = foreground;
        label.UseLayoutRounding = false;
        var button = Bare("pill",name,Line(8,icon,label));
        button.Height = 27;
        button.MinHeight = 27;
        button.MaxHeight = 27;
        button.CornerRadius = new CornerRadius(13.5);
        button.Padding = new Thickness(12,0);
        button.Background = background;
        button.Foreground = foreground;
        button.BorderThickness = new Thickness(0);
        button.UseLayoutRounding = false;
        bool selected = false;
        bool over = false;
        bool pressed = false;
        var backgroundSlot = new TweenSlot();
        var foregroundSlot = new TweenSlot();
        void Apply(bool animate)
        {
            Color back;
            Color fore;
            int time;
            if (selected)
            {
                back = accent;
                fore = Colors.White;
                time = checkTime;
            }
            else if (pressed)
            {
                back = pressColor;
                fore = accent;
                time = mouseIn;
            }
            else if (over)
            {
                back = hoverColor;
                fore = accent;
                time = mouseIn;
            }
            else
            {
                back = semiTransparent;
                fore = accent;
                time = mouseOut;
            }
            if (!animate || !S.Animations)
            {
                backgroundSlot.Version++;
                foregroundSlot.Version++;
                background.Color = back;
                foreground.Color = fore;
                return;
            }
            AnimateBrush(button,backgroundSlot,background,back,time);
            AnimateBrush(button,foregroundSlot,foreground,fore,time);
        }
        button.PointerEntered += (_,_) =>
        {
            over = true;
            if (!pressed) Apply(true);
        };
        button.PointerExited += (_,_) =>
        {
            over = false;
            pressed = false;
            Apply(true);
        };
        button.AddHandler(InputElement.PointerPressedEvent,(_,e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
            pressed = !selected;
            Apply(true);
        },RoutingStrategies.Tunnel);
        button.AddHandler(InputElement.PointerReleasedEvent,(_,e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            pressed = false;
            Apply(true);
        },RoutingStrategies.Tunnel);
        Apply(false);
        void Select(bool value,bool animate)
        {
            if (selected == value) return;
            selected = value;
            if (!value) pressed = false;
            button.Classes.Set("current",value);
            Apply(animate);
        }
        return (button,Select);
    }
    Button LinkButton(string label,Action action)
    {
        // Adapted from WPF MyTextButton.xaml.vb link hover/press color animation
        // (normal #343d4a, hover #1370f3, pressed #4890f5; 100/200/30 ms).
        var normal = Color.Parse("#343D4A");
        var hover = Color.Parse("#1370F3");
        var press = Color.Parse("#4890F5");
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
    async Task StartFromHome(Border left,Grid panel,string caption,string? kind)
    {
        var run = new LaunchRun();
        var loader = new MyLoading
        {
            Height = 50, Margin = new Thickness(0, 10, 0, 5), Foreground = Blue,
            Text = "",
            TextError = T("加载失败", "Loading failed", "載入失敗")
        };
        var title = Text(T("正在启动游戏","Launching game","正在啟動遊戲"),20);
        title.Foreground = Blue;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(15, 10, 15, 0);
        title.RenderTransform = new SkewTransform { AngleX = -3 };
        var version = Text(caption,13.5);
        version.Foreground = Blue;
        version.HorizontalAlignment = HorizontalAlignment.Center;
        version.Margin = new Thickness(40, 5, 40, 0);
        version.TextTrimming = TextTrimming.CharacterEllipsis;
        version.RenderTransform = new SkewTransform { AngleX = -3 };
        var stage = new TextBlock { Text = T("初始化", "Initializing", "初始化"), FontSize = 12.5 };
        var method = new TextBlock { Text = LoginMethod(), FontSize = 12.5 };
        var percent = new TextBlock { Text = "0.00 %", FontSize = 12.5 };
        // WPF PageLaunchLeft.xaml:99-113: two star columns with a blue gradient.
        var progressColumns = new ColumnDefinitions("0*,1*");
        var progress = new Grid
        {
            Height = 4, Margin = new Thickness(30, 12, 30, 27), ColumnDefinitions = progressColumns,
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
                    new GradientStop(Color.Parse("#4890F5"), 0),
                    new GradientStop(Color.Parse("#2B4BAD"), 0.6)
                }
            }
        };
        var unfinished = new Rectangle { Fill = Ink("#D5E6FD"), Opacity = .6 };
        progress.Children.Add(finished);
        Grid.SetColumn(unfinished, 1);
        progress.Children.Add(unfinished);
        var info = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("0,Auto,15,*,0"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
            Margin = new Thickness(30, 0, 30, 0)
        };
        void Info(int row, string label, TextBlock value)
        {
            var captionBlock = new TextBlock
            {
                Text = label, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 5),
                HorizontalAlignment = HorizontalAlignment.Right, Opacity = .5
            };
            value.Margin = new Thickness(0, 0, 0, 5);
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetRow(captionBlock, row);
            Grid.SetColumn(captionBlock, 1);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 3);
            info.Children.Add(captionBlock);
            info.Children.Add(value);
        }
        Info(0, T("当前步骤", "Current step", "目前步驟"), stage);
        Info(1, T("登录方式", "Sign-in method", "登入方式"), method);
        Info(2, T("启动进度", "Launch progress", "啟動進度"), percent);
        var bar = new StackPanel { Margin = new Thickness(0, -7, 0, 0) };
        bar.Children.Add(loader);
        bar.Children.Add(title);
        bar.Children.Add(version);
        bar.Children.Add(progress);
        bar.Children.Add(info);
        var shadow = new Border
        {
            Child = bar,
            BoxShadow = BoxShadows.Parse("0 1.5 3 0 #26737373")
        };
        var abort = Click(T("取消","Cancel","取消"),() => operation?.Cancel());
        abort.Height = 35;
        var launching = new Grid { RowDefinitions = new("*,Auto,Auto,*,Auto") };
        Grid.SetRow(shadow, 1);
        launching.Children.Add(shadow);
        Grid.SetRow(abort, 4);
        abort.HorizontalAlignment = HorizontalAlignment.Stretch;
        abort.VerticalAlignment = VerticalAlignment.Bottom;
        abort.Margin = new Thickness(20, 0, 20, 20);
        launching.Children.Add(abort);
        string StageName(LaunchRunSnapshot snapshot)
        {
            if (snapshot.State == LaunchStepState.Waiting)
                return T("初始化","Initializing","初始化");
            return snapshot.Current switch
            {
                LaunchStepId.Java => T("获取 Java","Getting Java","取得 Java"),
                LaunchStepId.Login => T("登录","Signing in","登入"),
                LaunchStepId.Files => T("补全文件","Completing files","補全檔案"),
                LaunchStepId.Arguments => T("获取启动参数","Getting launch arguments","取得啟動參數"),
                LaunchStepId.Natives => T("解压文件","Extracting files","解壓縮檔案"),
                LaunchStepId.PreLaunch => T("预启动处理","Pre-launch setup","預啟動處理"),
                LaunchStepId.CustomCommand => T("执行自定义命令","Running custom commands","執行自訂命令"),
                LaunchStepId.StartProcess => T("启动进程","Starting process","啟動程序"),
                LaunchStepId.WaitWindow => T("等待游戏窗口出现","Waiting for the game window","等待遊戲視窗出現"),
                LaunchStepId.End => T("结束处理","Finishing up","結束處理"),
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
        void Refresh()
        {
            var snapshot = run.Snapshot();
            string name = StageName(snapshot);
            if (stage.Text != name) stage.Text = name;
            // WPF PageLaunchLeft.LaunchingRefresh smoothing; then jump to 100% once launched.
            shown = LaunchRun.SmoothProgress(shown, snapshot.Progress);
            if (snapshot.IsLaunched) shown = 1d;
            shown = Math.Clamp(shown, 0d, 1d);
            string text = (shown * 100d).ToString("0.00", CultureInfo.InvariantCulture) + " %";
            if (percent.Text != text) percent.Text = text;
            progressColumns[0].Width = new GridLength(shown, GridUnitType.Star);
            progressColumns[1].Width = new GridLength(1d - shown, GridUnitType.Star);
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Refresh();
        Refresh();
        timer.Start();
        hint.IsVisible = false;
        launchPhase = null;
        isLaunching = true;
        // WPF PageChangeToLaunching: the old left panel fades/scales out while the
        // launching layer fades in from 0.8 with OutBack Weak (500 ms).
        var oldScale = new ScaleTransform(1, 1);
        var newScale = new ScaleTransform(.8, .8);
        panel.RenderTransformOrigin = RelativePoint.Center;
        panel.RenderTransform = oldScale;
        launching.RenderTransformOrigin = RelativePoint.Center;
        launching.RenderTransform = newScale;
        launching.Opacity = 0;
        launching.IsHitTestVisible = false;
        left.Child = null;
        var layers = new Grid();
        layers.Children.Add(panel);
        layers.Children.Add(launching);
        left.Child = layers;
        var enterTrack = new TitleTrack();
        enterTrack.Run(launching, S.Animations, 650, ms =>
        {
            double oldT = Math.Clamp((ms - 50) / 160, 0, 1);
            oldScale.ScaleX = oldScale.ScaleY = 1 + .2 * TitleSoftOut.Ease(oldT);
            panel.Opacity = 1 - TitleSoftOut.Ease(Math.Clamp((ms - 50) / 110, 0, 1));
            double newT = Math.Clamp((ms - 100) / 500, 0, 1);
            double s = .8 + .2 * TitleBack.Ease(newT);
            newScale.ScaleX = newScale.ScaleY = s;
            launching.Opacity = TitleSoftOut.Ease(Math.Clamp((ms - 100) / 150, 0, 1));
            if (ms >= 200) launching.IsHitTestVisible = true;
        });
        try
        {
            if (kind == null) await Run(ct => Launch(ct, run));
            else await Run(ct => clients.LaunchSelectedAsync(kind, ct));
        }
        finally
        {
            timer.Stop();
            loader.Running = false;
            // WPF PageChangeToLogin: fade/scale the launching layer out, then restore
            // the login panel (the total wait is ~300 ms).
            var exitTrack = new TitleTrack();
            exitTrack.Run(launching, S.Animations, 300, ms =>
            {
                double t = TitleSoftOut.Ease(Math.Clamp(ms / 150, 0, 1));
                launching.Opacity = 1 - t;
                newScale.ScaleX = newScale.ScaleY = 1 - .2 * t;
                double back = TitleSoftOut.Ease(Math.Clamp((ms - 50) / 250, 0, 1));
                panel.Opacity = back;
                oldScale.ScaleX = oldScale.ScaleY = 1 + .2 * (1 - back);
            });
            if (S.Animations)
            {
                try { await Task.Delay(320, closing.Token); }
                catch (OperationCanceledException) { }
            }
            panel.Opacity = 1;
            panel.RenderTransform = null;
            if (layers.Children.Contains(panel)) layers.Children.Remove(panel);
            left.Child = panel;
            isLaunching = false;
            launchPhase = null;
            ShowHint();
        }
        string LoginMethod()
        {
            if (kind == "horizon") return T("Horizon 正版登录", "Horizon Microsoft login", "Horizon 正版登入");
            if (kind == "lunar") return T("Lunar 正版登录", "Lunar Microsoft login", "Lunar 正版登入");
            return ctx.Account.Type switch
            {
                "legacy" => T("离线登录", "Offline login", "離線登入"),
                "auth" or "yggdrasil" => "Authlib-Injector",
                _ => T("正版登录", "Microsoft login", "正版登入")
            };
        }
    }
    Control SignedIn(string name,bool microsoft)
    {
        // Adapted from PCL-CE PageLoginProfileSkin (120 ms tray fade, menu-open/
        // pointer-inside hide guard, edit/skin menus) and WPF PageLoginMsSkin
        // (layout, #eaf2fe PanButtons, 10,3,9,3 padding, tooltips and links).
        var data = new Grid { RowDefinitions = new("75,30,13,30,19"), Margin = new Thickness(0,60,0,5), Background = Brushes.Transparent };
        var face = Avatar(microsoft);
        face.VerticalAlignment = VerticalAlignment.Top;
        Cell(data,face,0);
        var user = Text(name);
        user.FontSize = 17;
        user.FontWeight = FontWeight.Normal;
        user.TextWrapping = TextWrapping.NoWrap;
        user.TextTrimming = TextTrimming.CharacterEllipsis;
        user.HorizontalAlignment = HorizontalAlignment.Center;
        user.Margin = new Thickness(8,0);
        Cell(data,user,1);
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
        var tray = new Border { CornerRadius = new CornerRadius(5), Background = Ink("#EAF2FE"), Padding = new Thickness(10,3,9,3),
            HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0, IsHitTestVisible = false };
        if (S.Animations)
            tray.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120), Easing = new CubicEaseOut() }];
        ContextMenu? skinMenu = null;
        ContextMenu? editMenu = null;
        bool IsMenuOpen() => skinMenu?.IsOpen == true || editMenu?.IsOpen == true;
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
                catch (Exception ex) { Report(ex.Message); }
            };
            menu.Items.Add(item);
        }
        void AddAsyncMenu(ContextMenu menu,string header,Func<Task> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_,_) =>
            {
                try { await action(); }
                catch (Exception ex) { Report(ex.Message); }
            };
            menu.Items.Add(item);
        }
        string? ActiveSkinFile()
        {
            string fallback = Path.Combine(AppContext.BaseDirectory,"Images","Skins","Steve.png");
            if (microsoft)
            {
                string active = S.ProfileSkin;
                if (Uri.TryCreate(active,UriKind.Absolute,out var url) && url.Scheme == "https" && url.Host == "textures.minecraft.net" &&
                    url.AbsolutePath.StartsWith("/texture/",StringComparison.Ordinal))
                {
                    string key = url.Segments.Last();
                    string cached = Path.Combine(ctx.Data,"avatars",key + ".png");
                    if (File.Exists(cached)) return cached;
                }
                else if (File.Exists(active)) return active;
            }
            else if (File.Exists(ctx.OfflineSkinPath)) return ctx.OfflineSkinPath;
            return File.Exists(fallback) ? fallback : null;
        }
        void RefreshSkin()
        {
            if (microsoft)
            {
                try
                {
                    string active = S.ProfileSkin;
                    if (Uri.TryCreate(active,UriKind.Absolute,out var url) && url.Scheme == "https" && url.Host == "textures.minecraft.net" &&
                        url.AbsolutePath.StartsWith("/texture/",StringComparison.Ordinal))
                    {
                        string key = url.Segments.Last();
                        if (key.Length is >= 16 and <= 64 && key.All(Uri.IsHexDigit))
                        {
                            string cached = Path.Combine(ctx.Data,"avatars",key + ".png");
                            if (File.Exists(cached)) File.Delete(cached);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            ShowHome();
        }
        async Task SaveSkinFileAsync()
        {
            if (ActiveSkinFile() is not { } source) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = Path.GetFileName(source),
                FileTypeChoices = new[] { new FilePickerFileType("PNG") { Patterns = new[] { "*.png" } } }
            });
            if (file?.TryGetLocalPath() is not { } target) return;
            File.Copy(source,target,overwrite: true);
            Report(T("皮肤保存成功","Skin saved","皮膚已儲存"));
        }
        skinMenu = new ContextMenu { HorizontalOffset = 10, VerticalOffset = 18 };
        AddAsyncMenu(skinMenu,T("修改皮肤","Change skin","修改皮膚"),() => OpenWardrobe());
        AddMenu(skinMenu,T("刷新皮肤","Refresh skin","重新整理皮膚"),RefreshSkin);
        AddAsyncMenu(skinMenu,T("保存皮肤文件","Save skin file","儲存皮膚檔案"),SaveSkinFileAsync);
        skinMenu.Items.Add(new Separator());
        AddAsyncMenu(skinMenu,T("修改披风","Change cape","修改披風"),() => OpenWardrobeAt(true));
        AddAsyncMenu(skinMenu,T("刷新披风列表","Refresh capes","重新整理披風清單"),() => OpenWardrobeAt(true));
        AddMenu(skinMenu,T("使用 CDKEY 兑换奖励","Redeem a CDKEY reward","使用 CDKEY 兌換獎勵"),
            () => ctx.Open("https://www.minecraft.net/zh-hans/redeem"));
        skinMenu.Closed += (_,_) => MenuClosed();
        editMenu = new ContextMenu { HorizontalOffset = 10, VerticalOffset = 18 };
        AddMenu(editMenu,T("修改密码","Change password","修改密碼"),
            () => ctx.Open("https://account.live.com/password/Change"));
        AddMenu(editMenu,T("修改玩家名","Change player name","修改玩家名稱"),
            () => ctx.Open("https://www.minecraft.net/zh-hans/msaprofile/mygames/editprofile"));
        editMenu.Closed += (_,_) => MenuClosed();
        Button? editButton = null;
        var skinButton = IconAction("BtnSkin",T("衣柜","Wardrobe","衣櫃"),OpenWardrobe);
        editButton = IconAction("BtnEdit",T("修改信息","Edit profile","修改資訊"),() =>
        {
            if (editButton != null) editMenu?.Open(editButton);
            return Task.CompletedTask;
        });
        var exitButton = IconAction("BtnExit",T("切换账号","Switch account","切換帳號"),async () =>
        {
            await ctx.Accounts.SignOut();
            S.PreferMicrosoft = true; ctx.Save(); ShowHome();
        });
        skinButton.ContextMenu = skinMenu;
        editButton.ContextMenu = editMenu;
        tray.Child = Line(9,skinButton,editButton,exitButton);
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
    Control Avatar(bool premium)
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
            Color = LaunchColorObject2(),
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
        button.Click += async (_,_) => { try { await OpenWardrobe(); } catch (Exception ex) { Report(ex.Message); } };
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
        var textures = new List<IDisposable>();
        string fallback = Path.Combine(AppContext.BaseDirectory,"Images","Skins","Steve.png");
        string active = premium ? S.ProfileSkin : ctx.OfflineSkinPath;
        void ClearImages()
        {
            host.Children.Clear();
            foreach (var texture in textures) texture.Dispose();
            textures.Clear();
        }
        static (byte B, byte G, byte R, byte A) Pixel(SkinTexture source,int x,int y)
        {
            int index = (y * source.Width + x) * 4;
            return (source.Pixels[index],source.Pixels[index + 1],source.Pixels[index + 2],source.Pixels[index + 3]);
        }
        static SkinTexture? Crop(SkinTexture source,int x,int y)
        {
            // Adapted from PCL-CE MySkinViewModel.Crop: crop size is width / 8.
            int size = Math.Max(1,source.Width / 8);
            if (x < 0 || y < 0 || x + size > source.Width || y + size > source.Height) return null;
            byte[] pixels = new byte[size * size * 4];
            for (int row = 0; row < size; row++)
                Buffer.BlockCopy(source.Pixels,((y + row) * source.Width + x) * 4,pixels,row * size * 4,size * 4);
            return new SkinTexture(size,size,pixels);
        }
        void Paint(string path)
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4194304) return;
            SkinTexture texture;
            try { texture = SkinImage.Decode(File.ReadAllBytes(path)); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
                return;
            }
            if (texture.Width < 32 || texture.Height < 32) return;
            int unit = Math.Max(1,(int)Math.Round(texture.Width / 64d));
            var faceTexture = Crop(texture,unit * 8,unit * 8);
            if (faceTexture is null) return;
            bool showHat = false;
            SkinTexture? hatTexture = null;
            if (texture.Width >= 64 && texture.Height >= 32)
            {
                int headX = unit * 41;
                int headY = unit * 9;
                if (headX < texture.Width && headY < texture.Height && texture.Height >= 4)
                {
                    var p1 = Pixel(texture,1,1);
                    var p2 = Pixel(texture,texture.Width - 1,texture.Height - 1);
                    var p3 = Pixel(texture,texture.Width - 2,texture.Height / 2 - 2);
                    var head = Pixel(texture,headX,headY);
                    showHat = p1.A == 0 || p2.A == 0 || p3.A == 0 || (p1 != head && p2 != head && p3 != head);
                    if (showHat) hatTexture = Crop(texture,unit * 40,unit * 8);
                }
            }
            var faceBitmap = SkinImage.CreateBitmap(faceTexture,premultiplied: false);
            var hatBitmap = showHat && hatTexture is not null ? SkinImage.CreateBitmap(hatTexture,premultiplied: false) : null;
            ClearImages();
            textures.Add(faceBitmap);
            if (hatBitmap is not null) textures.Add(hatBitmap);
            var faceImage = new Image
            {
                Source = faceBitmap,
                Width = 48,
                Height = 48,
                Stretch = Stretch.Fill,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            RenderOptions.SetBitmapInterpolationMode(faceImage,BitmapInterpolationMode.None);
            host.Children.Add(faceImage);
            var hatImage = new Image
            {
                Source = hatBitmap,
                Width = 56,
                Height = 56,
                Stretch = Stretch.Fill,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            RenderOptions.SetBitmapInterpolationMode(hatImage,BitmapInterpolationMode.None);
            host.Children.Add(hatImage);
        }
        CancellationTokenSource? loader = null;
        button.AttachedToVisualTree += async (_,_) =>
        {
            try
            {
                shadow.Color = LaunchColorObject2();
                Paint(fallback);
                if (!premium) { Paint(active); return; }
                if (!Uri.TryCreate(active,UriKind.Absolute,out var url) || url.Scheme != "https" || url.Host != "textures.minecraft.net" ||
                    !url.AbsolutePath.StartsWith("/texture/",StringComparison.Ordinal)) return;
                var key = url.Segments.Last();
                if (key.Length is < 16 or > 64 || !key.All(Uri.IsHexDigit)) return;
                var folder = Path.Combine(ctx.Data,"avatars");
                string file = Path.Combine(folder,key + ".png");
                if (!File.Exists(file))
                {
                    loader = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                    var token = loader.Token;
                    using var response = await ctx.Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
                    response.EnsureSuccessStatusCode();
                    await response.Content.LoadIntoBufferAsync(4194304,token);
                    var bytes = await response.Content.ReadAsByteArrayAsync(token);
                    if (!SkinImage.IsJavaSkin(SkinImage.Decode(bytes))) return;
                    token.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(folder);
                    LocalState.Write(file,bytes);
                }
                Paint(file);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
        };
        button.DetachedFromVisualTree += (_,_) =>
        {
            shadowSlot.Version++;
            scaleSlot.Version++;
            scale.ScaleX = scale.ScaleY = 1;
            shadow.Opacity = .2;
            loader?.Cancel(); loader?.Dispose(); loader = null;
            ClearImages();
        };
        return button;
    }
    Control MicrosoftLogin()
    {
        // Adapted from WPF PageLoginMs: PanEmpty 0,10,0,0 margin, 25 px logo gap,
        // 30 px link row gap, 0.3 link opacity and WPF MyTextButton link motion.
        var logo = Glyph("MsLogo",40);
        logo.Foreground = Blue; logo.Opacity = .7;
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        logo.Margin = new Thickness(4,0,0,0);
        var options = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Height = 28, SelectedIndex = 0,
            ItemsSource = new[] { T("添加新账号","Add account","新增帳號") } };
        options.SelectedIndex = 0;
        var login = ActionButton(T("登录","Sign in","登入"),LoginMicrosoftAsync,true);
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
