// Title and sidebar motion adapted from JimmCL FormMain.xaml.vb and PCL-Community/PCL-CE
// MyRadioButton, MyListItem and PageNavigationListBuilder (Apache-2.0, see NOTICE.md).
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using JimmCL.Desktop.Motion;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;
using Shape = Avalonia.Controls.Shapes.Path;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    static StackPanel Line(double spacing, params Control[] children)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children) line.Children.Add(child);
        return line;
    }
    static Button Bare(string style, string label, Control content)
    {
        var button = new Button { Content = content };
        button.Classes.Add(style);
        AutomationProperties.SetName(button,label);
        return button;
    }
    Button ChromeButton(string name, string path, Action action, double size = 13)
    {
        var glyph = Glyph(path,size);
        if (path == "BtnTitleMin") glyph.Height = 1.75;
        var button = Bare("chrome",name,glyph);
        button.Width = button.Height = 28;
        button.Click += (_,_) => action();
        ToolTip.SetTip(button,name);
        return button;
    }
    static Shape Wordmark(string key,double width,double lastX)
    {
        // WPF reserves half the pen on each side. Avalonia's Path measures
        // the centreline, which otherwise clips the ends and joins "-" to "J".
        const double pen = 2.7;
        var data = Geometry.Parse(shapes[key]);
        // Both original paths begin at x=3 and share a baseline. Geometry.Bounds
        // can omit the zero-height final dash, so use its actual endpoint (94).
        double scale = (width-pen)/(lastX-3);
        data.Transform = new MatrixTransform(new Matrix(scale,0,0,scale,
            pen/2-3*scale,10-15.5*scale));
        return new Shape
        {
            Name = key, Data = data, Width = width, Height = 20, Stretch = Stretch.None,
            Stroke = Ink("#F2F4F6"), StrokeThickness = pen, StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round, IsHitTestVisible = false, UseLayoutRounding = false
        };
    }

    // Separate tracks let a pointer reversal start from the current frame without
    // cancelling the independent transition between the two title layers.
    sealed class TitleTrack
    {
        int generation;
        public void Run(Control owner, bool animate, double duration, Action<double> draw)
        {
            int ticket = ++generation;
            if (!animate || TopLevel.GetTopLevel(owner) is not { } window)
            {
                draw(duration);
                return;
            }
            long start = Stopwatch.GetTimestamp();
            draw(0);
            window.RequestAnimationFrame(Frame);
            void Frame(TimeSpan _)
            {
                if (ticket != generation || TopLevel.GetTopLevel(owner) != window) return;
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                draw(Math.Min(elapsed,duration));
                if (elapsed < duration) window.RequestAnimationFrame(Frame);
            }
        }
    }
    static readonly FluentEaseInOut BrandEase = new(middle:.25);
    static readonly FluentEaseInOut TabWidthEase = new(middle:.24);
    static readonly FluentEaseInOut TabFadeEase = new(EasePower.Weak);
    static readonly FluentEaseOut TabSlideEase = new();
    static readonly FluentEaseOut TitleSoftOut = new(EasePower.Weak);
    static readonly BackEaseWithPowerOut TitleBack = new(EasePower.Weak);
    static readonly BackEaseWithPowerOut TitleForward = new();
    static double TitleMix(double start,double end,double t) => start + (end-start)*Math.Clamp(t,0,1);
    static Color NavigationColor(string key,Color fallback) =>
        Application.Current!.TryFindResource(key,out var value) && value is Color color ? color : fallback;

    Control Brand(Grid layer)
    {
        // Keep both shapes rigid, with the original three-DIP gap. Slide the
        // pair behind the left clip instead of re-measuring the paths per tick.
        const double extension = 53;
        var prefix = Wordmark("ShapeTitlePrefix",50,94);
        prefix.Opacity = 0;
        var word = Wordmark("ShapeTitleLogo",78,149);
        Canvas.SetLeft(word,extension);
        var shift = new TranslateTransform(-extension,0);
        var pair = new Canvas { Width = 131,Height = 20,RenderTransform = shift,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Children = { prefix,word }, IsHitTestVisible = false, UseLayoutRounding = false };
        var logo = new Grid { Name = "PanTitleBrand", Margin = new Thickness(16,0,0,0), Height = 34,
            Width = 78, ClipToBounds = true, Background = Brushes.Transparent, UseLayoutRounding = false,
            HorizontalAlignment = HorizontalAlignment.Left,VerticalAlignment = VerticalAlignment.Center, Children = { pair } };
        var track = new TitleTrack();
        void SetPrefix(bool open,bool animate)
        {
            double start = shift.X, alpha = prefix.Opacity, duration = open ? 270 : 220;
            track.Run(logo,animate,duration,ms =>
            {
                shift.X = TitleMix(start,open ? 0 : -extension,BrandEase.Ease(ms/duration));
                logo.Width = 131 + shift.X;
                prefix.Opacity = TitleMix(alpha,open ? 1 : 0,open ? (ms-40)/165 : ms/105);
            });
        }
        logo.PointerEntered += (_,_) => SetPrefix(true,S.Animations);
        logo.PointerExited += (_,_) => SetPrefix(false,S.Animations);
        layer.PropertyChanged += (_,e) =>
        {
            if (e.Property == IsVisibleProperty && !layer.IsVisible) SetPrefix(false,false);
        };
        logo.PropertyChanged += (_,e) =>
        {
            if (e.Property == IsVisibleProperty && !logo.IsVisible) SetPrefix(false,false);
        };
        return logo;
    }

    sealed class HeaderTab(Button button, TextBlock label, TranslateTransform offset)
    {
        readonly TitleTrack track = new();
        readonly TitleTrack colorTrack = new();
        readonly SolidColorBrush fill = new(Colors.Transparent);
        readonly SolidColorBrush ink = new(Color.Parse("#667085"));
        readonly Color tint = NavigationColor("ColorObject7",Color.Parse("#FCE7F3"));
        public void Attach(bool motion)
        {
            fill.Color = Color.FromArgb(1,tint.R,tint.G,tint.B);
            button.Background = fill;
            button.Foreground = ink;
            button.PropertyChanged += (_,e) =>
            {
                if (e.Property == IsPointerOverProperty || e.Property == Button.IsPressedProperty)
                    Paint(motion);
            };
        }
        public void Select(bool selected,bool motion)
        {
            if (button.Classes.Contains("current") == selected) return;
            button.Classes.Set("current",selected);
            Paint(motion);
        }
        void Paint(bool motion)
        {
            // MyRadioButton.ColorState.White uses independent press, hover,
            // leave and selection durations, not a single presenter transition.
            bool selected = button.Classes.Contains("current");
            var oldFill = fill.Color;
            var oldInk = ink.Color;
            // Circular icon rail: active tab is filled with the accent,
            // inactive icons stay muted and gain a soft accent tint on hover.
            var accent = NavigationColor("ColorObject3",Color.Parse("#DB2777"));
            var targetInk = selected ? Colors.White
                : button.IsPointerOver || button.IsPressed ? accent : Color.Parse("#667085");
            var targetFill = selected ? (button.IsPressed ? NavigationColor("ColorObject2",Color.Parse("#BE185D")) : accent)
                : Color.FromArgb(button.IsPressed ? (byte)145 : button.IsPointerOver ? (byte)95 : (byte)1,tint.R,tint.G,tint.B);
            double duration = selected ? 120 : button.IsPressed ? 60 : button.IsPointerOver ? 90 : 150;
            colorTrack.Run(button,motion,duration,ms =>
            {
                fill.Color = LerpColor(oldFill,targetFill,ms/duration);
                ink.Color = LerpColor(oldInk,targetInk,ms/duration);
            });
        }
        public void Expand(bool open,bool animate)
        {
            double width = button.Width, x = offset.X, alpha = label.Opacity;
            double target = open ? 32 + Math.Ceiling(label.DesiredSize.Width) : 32;
            track.Run(button,animate,220,ms =>
            {
                button.Width = TitleMix(width,target,TabWidthEase.Ease(ms/220));
                offset.X = TitleMix(x,open ? 0 : 5,TabSlideEase.Ease(ms/200));
                label.Opacity = TitleMix(alpha,open ? 1 : 0,
                    open ? TabFadeEase.Ease((ms-92)/125) : TitleSoftOut.Ease(ms/86));
            });
        }
    }
    readonly List<HeaderTab> tabs = [];
    HeaderTab? expandedTab;
    int tabLeaveGeneration;

    Control TabStrip()
    {
        tabLeaveGeneration++;
        expandedTab = null;
        tabs.Clear();
        var strip = Line(0);
        strip.Height = 27;
        strip.UseLayoutRounding = false;
        strip.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var group in groups)
        {
            var (index,size) = group.Key switch
            {
                "home" => (0,14.4), "install" => (1,14.4), "rooms" or "servers" => (2,16.8),
                "settings" => (3,17.6), _ => (4,14.9)
            };
            var offset = new TranslateTransform(5,0);
            var text = Text(group.Label,14);
            text.TextWrapping = TextWrapping.NoWrap;
            text.Margin = new Thickness(0,0,10,0);
            text.Opacity = 0;
            text.RenderTransform = offset;
            var glyph = group.Key == "rooms" ? FriendsGlyph(18) : Glyph("BtnTitleSelect" + index,size);
            // The play triangle carries more visual weight near its left edge.
            if (group.Key == "home") glyph.RenderTransform = new TranslateTransform(2.5,0);
            var symbol = new Grid { Width = 32, Children = { glyph } };
            var tab = Bare("chrome",group.Label,Line(0,symbol,text));
            tab.IsVisible = !Hidden("top-" + group.Key) && group.Pages.Any(SectionShown);
            tab.Width = 32;
            tab.Margin = new Thickness(5,0);
            tab.UseLayoutRounding = false;
            tab.HorizontalContentAlignment = HorizontalAlignment.Left;
            var entry = new HeaderTab(tab,text,offset);
            entry.Attach(S.Animations);
            tab.PointerEntered += (_,_) =>
            {
                tabLeaveGeneration++;
                if (expandedTab == entry) return;
                expandedTab?.Expand(false,S.Animations);
                expandedTab = entry;
                entry.Expand(true,S.Animations);
            };
            tab.PointerExited += async (_,_) =>
            {
                if (expandedTab != entry) return;
                int ticket = ++tabLeaveGeneration;
                if (S.Animations) await Task.Delay(42);
                if (disposed || ticket != tabLeaveGeneration || expandedTab != entry || tab.IsPointerOver) return;
                expandedTab = null;
                entry.Expand(false,S.Animations);
            };
            tab.Click += async (_,_) =>
            {
                var target = lastPage.GetValueOrDefault(group.Key);
                if (!group.Pages.Any(s => s.Id == target && SectionShown(s)))
                    target = group.Pages.FirstOrDefault(SectionShown)?.Id;
                if (target == null) return;
                if (target == current) { ReturnToCurrentPage(); return; }
                await Navigate(target);
            };
            tabs.Add(entry);
            strip.Children.Add(tab);
        }
        return new WidthLane { Child = strip, UseLayoutRounding = false };
    }

    List<Group>? titleGroups;
    Grid outerBar = null!, innerBar = null!;
    TextBlock innerCaption = null!;
    TextBlock? breadcrumbText;
    Control? titleBrand;
    Button TopBarGlyph(string label,string path,Action click,double size = 16)
    {
        var icon = D.Glyph(path,size,size);
        icon.Stroke = Ink("#AEB6C3");
        icon.StrokeThickness = 1.55;
        icon.StrokeLineCap = PenLineCap.Round;
        icon.StrokeJoin = PenLineJoin.Round;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var button = Bare("chrome",label,icon);
        button.Width = button.Height = 28;
        button.UseLayoutRounding = false;
        button.Click += (_,_) => click();
        ToolTip.SetTip(button,label);
        AutomationProperties.SetName(button,label);
        return button;
    }
    Control BuildTitleLayersCore()
    {
        var bar = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        outerBar = new Grid { RenderTransform = new TranslateTransform() };
        titleBrand = Brand(outerBar);
        titleLogoText = new TextBlock
        {
            IsVisible = false, MaxWidth = 205, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18,0,0,0),
            Foreground = Ink("#F2F4F6"), FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap, IsHitTestVisible = false
        };
        titleLogoImage = new Image
        {
            IsVisible = false, MaxWidth = 205, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7),
            IsHitTestVisible = false
        };
        outerBar.Children.Add(titleBrand);
        outerBar.Children.Add(titleLogoText);
        outerBar.Children.Add(titleLogoImage);
        // Compact breadcrumb: back/forward arrows, a home glyph and the
        // current section name. Top-level navigation lives in the left icon rail.
        var backTop = TopBarGlyph(T("返回","Back","返回"), "M11 4 L5 10 L11 16", Back, 15);
        var forwardTop = TopBarGlyph(T("前进","Forward","前進"), "M5 4 L11 10 L5 16", () => {}, 15);
        forwardTop.IsEnabled = false;
        forwardTop.Opacity = .32;
        var crumbIcon = D.Glyph("M3 10 L10 3 L17 10 M5 9 V17 H15 V9",15,15);
        crumbIcon.Stroke = Ink("#D9DEE6");
        crumbIcon.StrokeThickness = 1.55;
        crumbIcon.StrokeLineCap = PenLineCap.Round;
        crumbIcon.StrokeJoin = PenLineJoin.Round;
        breadcrumbText = Text(T("主页","Home","主頁"),13);
        breadcrumbText.Foreground = Ink("#E2E6EC");
        breadcrumbText.FontWeight = FontWeight.Medium;
        var crumb = Line(5,backTop,forwardTop,new Border { Width = 4 },crumbIcon,breadcrumbText);
        crumb.Margin = new Thickness(100,0,0,0);
        crumb.HorizontalAlignment = HorizontalAlignment.Left;
        outerBar.Children.Add(crumb);
        innerCaption = Text("",15);
        innerCaption.TextTrimming = TextTrimming.CharacterEllipsis;
        innerCaption.TextWrapping = TextWrapping.NoWrap;
        innerCaption.Foreground = Ink("#F2F4F6");
        innerCaption.Margin = new Thickness(47,0,350,0);
        var back = ChromeButton(T("返回","Back","返回"),"BtnTitleInner",Back,15.6);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = new Thickness(12,0,0,0);
        innerBar = new Grid { RenderTransform = new TranslateTransform(), Children = { innerCaption,back } };
        bar.Children.Add(outerBar);
        bar.Children.Add(innerBar);
        var bell = TopBarGlyph(T("任务记录","Activity","工作記錄"),
            "M10 3 C7 3 5 5 5 8 V12 L3 15 H17 L15 12 V8 C15 5 13 3 10 3 Z M8 17 H12", () => OpenPage("activity"));
        var docs = TopBarGlyph(T("帮助","Help","說明"),
            "M4 4 H9 L10 5 L11 4 H16 V16 H11 L10 17 L9 16 H4 Z M10 5 V16", () => OpenPage("help"));
        var downloads = TopBarGlyph(T("下载任务","Downloads","下載工作"),
            "M10 3 V13 M6 9 L10 13 L14 9 M4 17 H16", () => OpenPage("activity"));
        var statusDot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
            Background = Ink("#8B93A1"), VerticalAlignment = VerticalAlignment.Center };
        var statusText = Text(T("没有运行中的实例","No instance running","沒有執行中的實例"),11.5);
        statusText.Foreground = Ink("#C1C7D1");
        var statusPill = new Border
        {
            Name = "TopRunStatus", CornerRadius = new CornerRadius(13), Background = Ink("#22262D"),
            BorderBrush = Ink("#323843"), BorderThickness = new Thickness(1), Padding = new Thickness(10,4),
            Child = Line(6,statusDot,statusText)
        };
        topRunDot = statusDot;
        topRunText = statusText;
        UpdateTopRunStatus();
        var minimize = ChromeButton(T("最小化","Minimize","最小化"),"BtnTitleMin",() => WindowState = WindowState.Minimized);
        var maximize = TopBarGlyph(T("最大化","Maximize","最大化"), "M4 4 H16 V16 H4 Z", () =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, 13);
        maximize.Name = "BtnTitleMax";
        ToolTip.SetTip(maximize,T("最大化 / 还原","Maximize / restore","最大化 / 還原"));
        var close = ChromeButton(T("关闭","Close","關閉"),"BtnTitleClose",Close);
        var controls = Line(5,bell,docs,downloads,new Border { Width = 6 },statusPill,new Border { Width = 6 },minimize,maximize,close);
        controls.HorizontalAlignment = HorizontalAlignment.Right;
        controls.Margin = new Thickness(0,0,10,0);
        bar.Children.Add(controls);
        header.Child = bar;
        if (!titleLogoClosed)
        {
            titleLogoClosed = true;
            Closed += (_,_) =>
            {
                if (titleLogoImage is not null) titleLogoImage.Source = null;
                titleLogoBitmap?.Dispose();
                titleLogoBitmap = null;
            };
        }
        RefreshTitleLogo();
        return bar;
    }
    TextBlock? titleLogoText;
    Image? titleLogoImage;
    Bitmap? titleLogoBitmap;
    Border? topRunDot;
    TextBlock? topRunText;
    void UpdateTopRunStatus()
    {
        if (topRunDot == null || topRunText == null) return;
        int count = gamePresence.Count;
        if (count == 0)
        {
            topRunText.Text = T("没有运行中的实例","No instance running","沒有執行中的實例");
            topRunDot.Background = Ink("#8B93A1");
        }
        else
        {
            topRunText.Text = count == 1
                ? T("正在运行：","Running: ","正在執行：") + gamePresence.Current
                : T($"{count} 个实例运行中",$"{count} instances running",$"{count} 個實例執行中");
            topRunDot.Background = Blue;
        }
    }
    string titleLogoTextValue = "", titleLogoImageValue = "", titleLogoImagePath = "";
    int titleLogoMode = 1;
    bool titleLogoClosed;
    readonly TitleTrack titleSwap = new(), captionSwap = new();
    void BuildTitleLayers()
    {
        titleGroups = groups;
        _ = BuildTitleLayersCore();
    }
    void ApplyTitleLogo(int mode,string text,string image)
    {
        if (mode is < 0 or > 3) mode = 1;
        text ??= "";
        image ??= "";
        if (titleLogoMode == mode && string.Equals(titleLogoTextValue,text,StringComparison.Ordinal) &&
            string.Equals(titleLogoImageValue,image,StringComparison.Ordinal)) return;
        titleLogoMode = mode;
        titleLogoTextValue = text;
        titleLogoImageValue = image;
        RefreshTitleLogo();
    }
    void RefreshTitleLogo()
    {
        if (titleBrand is null || titleLogoText is null || titleLogoImage is null) return;
        bool brand = titleLogoMode == 1, label = titleLogoMode == 2, picture = titleLogoMode == 3;
        if (titleBrand.IsVisible != brand) titleBrand.IsVisible = brand;
        if (titleLogoText.IsVisible != label) titleLogoText.IsVisible = label;
        if (titleLogoImage.IsVisible != picture) titleLogoImage.IsVisible = picture;
        if (!string.Equals(titleLogoText.Text,titleLogoTextValue,StringComparison.Ordinal))
            titleLogoText.Text = titleLogoTextValue;
        if (!picture) return;
        if (!string.Equals(titleLogoImagePath,titleLogoImageValue,StringComparison.Ordinal))
        {
            titleLogoImagePath = titleLogoImageValue;
            Bitmap? next = null;
            if (titleLogoImageValue.Length != 0 && File.Exists(titleLogoImageValue))
            {
                try { next = LoadDisplayImage(titleLogoImageValue,615,102); }
                catch { next = null; }
            }
            var old = titleLogoBitmap;
            titleLogoBitmap = next;
            if (!ReferenceEquals(titleLogoImage.Source,next)) titleLogoImage.Source = next;
            old?.Dispose();
            return;
        }
        if (!ReferenceEquals(titleLogoImage.Source,titleLogoBitmap))
            titleLogoImage.Source = titleLogoBitmap;
    }
    void SwitchTitleLayers(bool inner,bool animate)
    {
        var outgoing = inner ? outerBar : innerBar;
        var incoming = inner ? innerBar : outerBar;
        var leave = (TranslateTransform)outgoing.RenderTransform!;
        var enter = (TranslateTransform)incoming.RenderTransform!;
        double fromX = leave.X, fromOpacity = outgoing.Opacity;
        double toX = incoming.IsVisible ? enter.X : inner ? -16 : 12;
        double toOpacity = incoming.IsVisible ? incoming.Opacity : 0;
        outgoing.IsHitTestVisible = false;
        incoming.IsVisible = true;
        if (inner)
        {
            tabLeaveGeneration++;
            expandedTab?.Expand(false,animate);
            expandedTab = null;
        }
        titleSwap.Run(incoming,animate,550,ms =>
        {
            double t = Math.Min(ms/150,1);
            outgoing.Opacity = fromOpacity*(1-t);
            leave.X = TitleMix(fromX,inner ? 12 : -18,inner ? t*t : t*t*t);
            if (ms >= 150) outgoing.IsVisible = false;
            incoming.Opacity = TitleMix(toOpacity,1,(ms-200)/150);
            incoming.IsHitTestVisible = incoming.Opacity > 0;
            enter.X = toX*(1-(inner ? TitleForward : TitleBack).Ease((ms-200)/350));
        });
    }
    void ShowTitle(string title)
    {
        bool rebuild = !ReferenceEquals(titleGroups,groups);
        if (rebuild) BuildTitleLayers();
        bool inner = title.Length != 0;
        bool switching = inner != (innerTitle.Length != 0);
        if (rebuild || title != innerTitle)
        {
            double alpha = innerCaption.Opacity;
            // Keep the old caption visible while the inner layer leaves.
            captionSwap.Run(innerCaption,inner && !switching && !rebuild && S.Animations,310,ms =>
            {
                if (ms >= 130 && inner) innerCaption.Text = title;
                innerCaption.Opacity = ms < 130 ? alpha*(1-ms/130) : Math.Clamp((ms-160)/150,0,1);
            });
        }
        innerTitle = title;
        if (rebuild || switching) SwitchTitleLayers(inner,!rebuild && S.Animations);
        if (!ReferenceEquals(railGroups,groups) || railEntries.Count == 0) BuildRail();
        UpdateBreadcrumb();
        SelectTab(Where(current),!rebuild);
    }
    void UpdateBreadcrumb()
    {
        if (breadcrumbText == null) return;
        int where = Where(current);
        string label = current == "home" || where < 0 ? T("主页","Home","主頁")
            : where == 0 ? T("启动","Play","啟動") : groups[where].Label;
        if (breadcrumbText.Text != label) breadcrumbText.Text = label;
    }
    void SelectTab(int selected,bool animate = true)
    {
        for (int i = 0; i < tabs.Count; i++) tabs[i].Select(i == selected,animate && S.Animations);
        string active = ActiveRailId();
        foreach (var (id,button) in railEntries)
        {
            bool currentEntry = id == active;
            if (button.Classes.Contains("current") == currentEntry) continue;
            button.Classes.Set("current",currentEntry);
            if (button.Content is Avalonia.Controls.Shapes.Path glyph)
                glyph.Stroke = currentEntry ? Ink("#1F160D") : Ink("#8D96A4");
        }
    }
    string ActiveRailId()
    {
        if (current == "home") return "home";
        if (current is "instances" or "instance") return "instances";
        if (current is "mods" or "browse" or "pack" or "datapack" or "resourcepack" or "shader" or "world" or "plugin" or "skins" or "horizon-mod") return "browse";
        if (current is "friends") return "friends";
        if (current is "rooms" or "servers" or "online-tasks" or "link-settings") return "rooms";
        if (current is "install" or "horizon" or "lunar") return "install";
        if (current is "settings" or "appearance" or "system" or "language" or "updates") return "settings";
        if (current is "help" or "about" or "tools" or "migration") return "help";
        return "home";
    }
    void BuildRail()
    {
        railGroups = groups;
        rail.Children.Clear();
        railEntries.Clear();
        var top = new StackPanel { Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetRow(top,0);
        rail.Children.Add(top);
        void Add(string id,string label,string path,Panel host,string? target = null)
        {
            string destination = target ?? id;
            if (Where(destination) < 0) return;
            var icon = D.Glyph(path,20,20);
            icon.Stroke = Ink("#8D96A4");
            icon.StrokeThickness = 1.65;
            icon.StrokeLineCap = PenLineCap.Round;
            icon.StrokeJoin = PenLineJoin.Round;
            var button = Bare("rail",label,icon);
            button.Name = "Rail_" + id;
            AutomationProperties.SetName(button,label);
            ToolTip.SetTip(button,label);
            button.Click += async (_,_) =>
            {
                if (destination == current && details.Count == 0) { ReturnToCurrentPage(); return; }
                await Navigate(destination);
            };
            railEntries.Add((id,button));
            host.Children.Add(button);
        }
        Add("home",T("主页","Home","主頁"),"M3 10 L10 3 L17 10 M5 9 V17 H15 V9",top);
        Add("instances",T("版本选择","Versions","版本選擇"),"M4 6 L10 3 L16 6 V14 L10 17 L4 14 Z M4 7 L10 10 L16 7 M10 10 V17",top);
        Add("install",T("下载游戏","Download","下載遊戲"),"M10 3 V13 M6 9 L10 13 L14 9 M4 17 H16",top);
        Add("browse",T("资源与 Mod","Resources & Mods","資源與 Mod"),"M3 3 H9 V9 H3 Z M11 3 H17 V9 H11 Z M3 11 H9 V17 H3 Z M11 11 H17 V17 H11 Z",top);
        Add("rooms",T("联机","Multiplayer","連線"),"M8 12 L12 8 M6 10 L4 12 L8 16 L10 14 M10 6 L12 4 L16 8 L14 10",top);
        Add("friends",T("好友","Friends","好友"),"M5 6 H9 V10 H5 Z M3 16 C3 13 11 13 11 16 M14 5 H18 V9 H14 Z M13 16 C13 14 19 14 19 16",top);
        Add("help",T("更多","More","更多"),"M3 4 H9 V17 H3 Z M11 4 H17 V17 H11 Z M3 8 H9 M11 8 H17",top);
        var bottom = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetRow(bottom,2);
        rail.Children.Add(bottom);
        Add("settings",T("设置","Settings","設定"),"M4 6 H16 M4 10 H16 M4 14 H16 M7 4 V8 M13 8 V12 M9 12 V16",bottom,"appearance");
    }

    Control SideIcon(string id)
    {
        if (id == "friends") return FriendsGlyph(20);
        if (id == "horizon")
        {
            var path = Path.Combine(AppContext.BaseDirectory,"Images","Icons","Horizon.png");
            if (File.Exists(path))
            {
                if (!icons.TryGetValue(id,out var source)) icons[id] = source = new Bitmap(path);
                return new Image { Source = source, Width = 20, Height = 20 };
            }
        }
        if (id == "lunar") return new PathIcon { Data = Geometry.Parse(Clients.InstanceIcons.Lunar),Width=17,Height=17 };
        if (id == "horizon-mod")
        {
            // ItemMod's second contour cuts out the center. Keep the original outer silhouette.
            var puzzle = PathGeometry.Parse(shapes["ItemMod"]);
            if (puzzle.Figures is { Count: 2 } contours) contours.RemoveAt(1);
            return new PathIcon { Data = puzzle, Width = 19, Height = 19, Foreground = Brushes.Black,
                VerticalAlignment = VerticalAlignment.Center };
        }
        var name = id switch
        {
            "install" => "ItemInstall", "browse" => "ItemMod", "pack" => "ItemPack", "datapack" => "ItemDataPack",
            "resourcepack" => "ItemResourcePack", "shader" => "ItemShader", "world" => "ItemWorld", "plugin" => "ItemPlugin",
            "skins" => "ItemSkin", "servers" => "ServerLogo", "rooms" or "link-settings" => "ItemLink", "settings" => "ItemLaunch",
            "appearance" => "ItemUI", "system" => "ItemSystem", "language" => "ItemLanguage", "updates" => "IconButtonRefresh",
            "help" => "ItemHelp", "about" => "ItemAbout", "tools" => "ItemTest",
            "migration" => "ItemMigration", _ => "ItemOverall"
        };
        return Glyph(name,id is "settings" or "system" ? 16 : 19);
    }

    sealed class SideEntry(string id, Button button, Border indicator)
    {
        public Action? SelectionChanged { get; set; }
        readonly TitleTrack track = new();
        readonly TitleTrack hoverTrack = new();
        readonly SolidColorBrush tint = new(NavigationColor("ColorObject7",Color.Parse("#FCE7F3")));
        readonly SolidColorBrush ink = new(NavigationColor("ColorObject1",Color.Parse("#1A202C")));
        readonly LinearGradientBrush activeFill = new()
        {
            StartPoint = new RelativePoint(0,.5,RelativeUnit.Relative), EndPoint = new RelativePoint(1,.5,RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(NavigationColor("ColorObject4",Color.Parse("#EC4899")),0),
                new GradientStop(NavigationColor("ColorObject3",Color.Parse("#DB2777")),1)
            ]
        };
        readonly Border back = new()
        {
            Name = "RectBack", Opacity = 0, IsHitTestVisible = false,
            CornerRadius = new CornerRadius(10), Margin = new Thickness(8,2)
        };
        bool motionEnabled;
        public void Attach(Grid content, bool motion)
        {
            // Rounded pill row with an inset gradient fill.
            // Keep the button's transform free for PageLeft's slide.
            motionEnabled = motion;
            back.Background = tint;
            content.Children.Insert(0, back);
            button.Background = Brushes.Transparent;
            button.Foreground = ink;
            button.VerticalContentAlignment = VerticalAlignment.Stretch;
            button.RenderTransform = null;
            button.Transitions = null;
            button.PropertyChanged += (_,e) =>
            {
                if (e.Property == Button.IsPressedProperty || e.Property == IsPointerOverProperty ||
                    (e.Property == RenderTransformProperty && (button.IsPointerOver || back.Opacity > 0)))
                    Paint();
            };
            button.DetachedFromVisualTree += (_,_) => back.Opacity = 0;
        }
        void Paint()
        {
            if (button.Classes.Contains("current")) return;
            bool hovered = button.IsPointerOver && button.RenderTransform is not TranslateTransform;
            bool pressed = button.IsPressed;
            double duration = hovered ? 120 : 180;
            double startAlpha = back.Opacity;
            back.Background = pressed
                ? new SolidColorBrush(NavigationColor("ColorObject6",Color.Parse("#FBCFE8"))) : tint;
            hoverTrack.Run(button,motionEnabled,duration,ms =>
            {
                double t = ms / duration;
                back.Opacity = hovered ? TitleMix(startAlpha,1,TabSlideEase.Ease(t)) : startAlpha*(1-t);
            });
        }
        public void Select(string current,bool animate)
        {
            bool selected = id == current;
            if (button.Classes.Contains("current") == selected) return;
            button.Classes.Set("current",selected);
            SelectionChanged?.Invoke();
            indicator.Opacity = 0;
            if (selected) back.Background = activeFill;
            var from = ink.Color;
            var fromAlpha = back.Opacity;
            var target = selected ? Color.Parse("#22160D") : NavigationColor("ColorObject1",Color.Parse("#F2F4F6"));
            track.Run(button,animate,selected ? 260 : 150,ms =>
            {
                double t = Math.Clamp(selected ? ms/220 : ms/150,0,1);
                ink.Color = LerpColor(from,target,t);
                if (selected) back.Opacity = TitleMix(fromAlpha,1,TabSlideEase.Ease(t));
                else
                {
                    back.Opacity = TitleMix(fromAlpha,0,TitleSoftOut.Ease(t));
                    if (ms >= 150 && !button.Classes.Contains("current"))
                    {
                        back.Opacity = button.IsPointerOver ? back.Opacity : 0;
                        back.Background = tint;
                    }
                }
            });
        }
    }
    Group? sideGroup;
    readonly List<SideEntry> sideEntries = [];
    void BuildSide(Group group)
    {
        side.Margin = default;
        sharedSidebar.Configure(this,group.Key switch
        {
            "settings" => 121, _ when S.Compact => 102, "help" => 135, "install" => 155, _ => 121
        });
        if (ReferenceEquals(sideGroup,group))
        {
            foreach (var entry in sideEntries) entry.Select(current,S.Animations);
            return;
        }
        sideGroup = group;
        sideEntries.Clear();
        side.Children.Clear();
        foreach (var item in group.Pages.Where(SectionShown))
        {
            if (item.Id == "browse")
            {
                var heading = new TextBlock { Text = T("社区资源","Community","社群資源"), Margin = new Thickness(20,18,5,4), Opacity = .55, FontSize = 11.5, FontWeight = FontWeight.SemiBold };
                OnSidebarMode(heading,compact => heading.IsVisible = !compact);
                side.Children.Add(heading);
            }
            var accent = new Border { Name = "RectCheck", Width = 5, Height = 0, CornerRadius = new CornerRadius(2), Background = Blue,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(-1,0,0,0), Opacity = 0, IsHitTestVisible = false };
            var icon = new Grid { Width = 20, Children = { SideIcon(item.Id) } };
            var words = Text(item.Label,13.5);
            words.TextWrapping = TextWrapping.NoWrap;
            words.FontWeight = FontWeight.Medium;
            var label = Line(10,icon,words);
            label.Margin = new Thickness(18,0,S.Compact ? 12 : item.Id is "language" or "updates" or "migration" ? 4 : group.Key == "settings" ? 28 : 35,0);
            var margin = label.Margin;
            var content = new Grid { Children = { accent, label } };
            var button = Bare("side",item.Label,content);
            OnSidebarMode(button,compact =>
            {
                words.IsVisible = !compact;
                label.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
                label.Margin = compact ? default : margin;
                ToolTip.SetTip(button,compact ? item.Label : null);
            });
            button.Click += async (_,_) =>
            {
                if (item.Id == current) { ReturnToCurrentPage(); return; }
                await Navigate(item.Id);
            };
            var entry = new SideEntry(item.Id,button,accent);
            entry.Attach(content,S.Animations);
            entry.Select(current,false);
            sideEntries.Add(entry);
            if (item.Id is "settings" or "link-settings" or "appearance" or "system")
                side.Children.Add(WithReset(button,icon,item.Id,entry));
            else side.Children.Add(button);
        }
    }
}
