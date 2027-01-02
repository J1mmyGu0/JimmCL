// Title and sidebar motion adapted from JimmCL FormMain.xaml.vb and PCL-Community/PCL-CE
// MyRadioButton, MyListItem and PageNavigationListBuilder (Apache-2.0, see NOTICE.md).
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using JimmCL.Desktop.Motion;
using JimmCL.Desktop.Navigation;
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
            Stroke = Brushes.White, StrokeThickness = pen, StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round, IsHitTestVisible = false, UseLayoutRounding = false
        };
    }

    internal static Func<double>? NavigationClockFixture;
    static double NavigationTime => NavigationClockFixture?.Invoke() ?? Stopwatch.GetTimestamp()*1000d/Stopwatch.Frequency;
    const double TabDuration = 220;

    // Separate tracks let a pointer reversal start from the current frame without
    // cancelling the independent transition between the two title layers.
    sealed class TitleTrack
    {
        int generation;
        public void Cancel() => ++generation;
        public void Run(Control owner, bool animate, double duration, Action<double> draw, bool startOnFirstFrame = false)
        {
            int ticket = ++generation;
            if (!animate || TopLevel.GetTopLevel(owner) is not { } window)
            {
                draw(duration);
                return;
            }
            double? start = startOnFirstFrame ? null : NavigationTime;
            double elapsed = 0;
            draw(0);
            window.RequestAnimationFrame(Frame);
            void Frame(TimeSpan _)
            {
                if (ticket != generation || TopLevel.GetTopLevel(owner) != window) return;
                var now = NavigationTime;
                var delta = Math.Max(0,now - (start ?? now));
                start = now;
                // A slow frame must not skip either the fade or the settling motion.
                elapsed += startOnFirstFrame ? Math.Min(32,delta) : delta;
                draw(Math.Min(elapsed,duration));
                if (elapsed < duration)
                {
                    window.RequestAnimationFrame(Frame);
                    if (startOnFirstFrame && elapsed == 0) owner.InvalidateVisual();
                }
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

    sealed class HeaderTab(Button button, TextBlock? label, TranslateTransform? offset,
        GlassMenuPresenter? glass, bool onPanel)
    {
        readonly TitleTrack track = new();
        readonly TitleTrack colorTrack = new();
        readonly SolidColorBrush fill = new(Colors.Transparent);
        public Button Button => button;
        readonly SolidColorBrush ink = new(onPanel ? NavigationColor("ColorObject1",Color.Parse("#2F323B")) : Colors.White);
        readonly Color tint = NavigationColor("ColorObject8",Color.Parse("#F3F6FC"));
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
            if (selected) glass?.Select(button,motion);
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
            var accent = NavigationColor("ColorObject3",Color.Parse("#2B4BAD"));
            bool solidPanel = onPanel && glass == null;
            var targetInk = selected ? (solidPanel ? Colors.White : accent)
                : !onPanel ? Colors.White : button.IsPointerOver ? accent : NavigationColor("ColorObject1",Color.Parse("#2F323B"));
            var color = onPanel ? accent : tint;
            byte alpha = (byte)(button.IsPressed ? (onPanel ? 42 : 120) : button.IsPointerOver ? (onPanel ? 20 : 50) : 1);
            var targetFill = selected ? (glass != null ? Colors.Transparent : solidPanel ? accent : Colors.White)
                : Color.FromArgb(alpha,color.R,color.G,color.B);
            double duration = selected ? 120 : button.IsPressed ? 60 : button.IsPointerOver ? 90 : 150;
            colorTrack.Run(button,motion,duration,ms =>
            {
                fill.Color = LerpColor(oldFill,targetFill,ms/duration);
                ink.Color = LerpColor(oldInk,targetInk,ms/duration);
            });
        }
        public void Expand(bool open,bool animate)
        {
            if (label == null || offset == null) return;
            double width = button.Width, x = offset.X, alpha = label.Opacity;
            double target = open ? 32 + Math.Ceiling(label.DesiredSize.Width) : 32;
            // WidthLane contains the layout change. Keep text, clipping and hit
            // targets on the same timeline, including when the pointer reverses.
            track.Run(button,animate,TabDuration,ms =>
            {
                button.Width = TitleMix(width,target,TabWidthEase.Ease(ms/TabDuration));
                offset.X = TitleMix(x,open ? 0 : 5,TabSlideEase.Ease(ms/TabDuration));
                label.Opacity = TitleMix(alpha,open ? 1 : 0,
                    open ? TabFadeEase.Ease((ms-92)/125) : TitleSoftOut.Ease(ms/86));
            });
        }
    }
    // The title and sign-in strips share timing and geometry, but moving
    // between them must not cancel a pending leave in the other strip.
    sealed class TabHover(MainWindow owner)
    {
        HeaderTab? expanded;
        int generation;
        public void Reset(bool animate)
        {
            generation++;
            expanded?.Expand(false,animate);
            expanded = null;
        }
        public void Attach(HeaderTab entry)
        {
            var tab = entry.Button;
            bool keyboard = false;
            void Enter()
            {
                generation++;
                if (expanded == entry) return;
                bool motion = owner.TabMotion;
                expanded?.Expand(false,motion);
                expanded = entry;
                entry.Expand(true,motion);
            }
            async void Leave()
            {
                if (expanded != entry || tab.IsPointerOver || keyboard) return;
                int ticket = ++generation;
                if (owner.TabMotion) await Task.Delay(42);
                if (owner.disposed || ticket != generation || expanded != entry ||
                    tab.IsPointerOver || keyboard) return;
                Reset(owner.TabMotion);
            }
            tab.PointerEntered += (_,_) => { keyboard = false; Enter(); };
            tab.PointerExited += (_,_) => Leave();
            tab.GotFocus += (_,e) =>
            {
                keyboard = e.NavigationMethod == Avalonia.Input.NavigationMethod.Tab;
                if (keyboard) Enter();
            };
            tab.LostFocus += (_,_) => { if (keyboard) { keyboard = false; Leave(); } };
            tab.DetachedFromVisualTree += (_,_) => { if (expanded == entry) Reset(false); };
        }
    }
    bool TabMotion => GlassNavigation ? GlassMotion : S.Animations;

    HeaderTab CreateTab(string name,string caption,Control glyph,GlassMenuPresenter? glass,
        TabHover? hover,bool onPanel = false,bool compact = false)
    {
        bool reveal = hover != null;
        var symbol = new Grid { Width = compact ? 37 : 32, Children = { glyph } };
        var content = Line(0,symbol);
        TextBlock? text = null;
        TranslateTransform? offset = null;
        if (!compact)
        {
            text = Text(caption,14);
            text.TextWrapping = TextWrapping.NoWrap;
            text.Margin = new Thickness(0,0,10,0);
            text.Opacity = reveal ? 0 : 1;
            text.RenderTransform = offset = new TranslateTransform(reveal ? 5 : 0,0);
            content.Children.Add(text);
        }
        var tab = Bare(onPanel ? "pill" : "chrome",caption,content);
        tab.Name = name;
        tab.Width = compact ? 37 : reveal ? 32 : double.NaN;
        tab.Margin = compact ? default : new Thickness(5,0);
        tab.Padding = default;
        tab.UseLayoutRounding = false;
        tab.HorizontalContentAlignment = HorizontalAlignment.Left;
        if (compact)
        {
            tab.Height = 34;
            tab.CornerRadius = new CornerRadius(17);
            CompactTip(tab,caption);
        }
        var entry = new HeaderTab(tab,text,offset,glass,onPanel);
        entry.Attach(TabMotion);
        if (glass != null) _ = new GlassMenuFeedback(this,tab,content);
        hover?.Attach(entry);
        return entry;
    }
    readonly List<HeaderTab> tabs = [];
    TabHover? titleHover;

    Control TabStrip()
    {
        titleHover?.Reset(false);
        titleHover = new(this);
        tabs.Clear();
        var strip = Line(0);
        strip.Height = 27;
        strip.UseLayoutRounding = false;
        strip.HorizontalAlignment = HorizontalAlignment.Center;
        var glass = GlassNavigation ? new GlassMenuPresenter(this,strip,true) : null;
        foreach (var group in groups)
        {
            var (index,size) = group.Key switch
            {
                "home" => (0,14.4), "install" => (1,14.4), "rooms" or "servers" => (2,16.8),
                "settings" => (3,17.6), _ => (4,14.9)
            };
            var glyph = group.Key switch
            {
                "rooms" => FriendsGlyph(18),
                "profile" => new PathIcon { Data = Geometry.Parse(UserOutline), Width = 16, Height = 17 },
                _ => Glyph("BtnTitleSelect" + index,size)
            };
            // The play triangle carries more visual weight near its left edge.
            if (group.Key == "home") glyph.RenderTransform = new TranslateTransform(2.5,0);
            var entry = CreateTab("NavigationTab_" + group.Key,group.Label,glyph,glass,titleHover);
            var tab = entry.Button;
            tab.IsVisible = !Hidden("top-" + group.Key) && group.Pages.Any(SectionShown);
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
        return new WidthLane { Child = glass ?? (Control)strip, UseLayoutRounding = false };
    }

    List<Group>? titleGroups;
    Grid outerBar = null!, innerBar = null!;
    TextBlock innerCaption = null!;
    Control? titleBrand;
    TextBlock? titleLogoText;
    Image? titleLogoImage;
    Bitmap? titleLogoBitmap;
    string titleLogoTextValue = "", titleLogoImageValue = "", titleLogoImagePath = "";
    int titleLogoMode = 1;
    bool titleLogoClosed;
    readonly TitleTrack titleSwap = new(), captionSwap = new();
    void BuildTitleLayers()
    {
        titleGroups = groups;
        var bar = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        if (S.Theme == 42) bar.Children.Add(new TitleSnow());
        outerBar = new Grid { RenderTransform = new TranslateTransform() };
        titleBrand = Brand(outerBar);
        titleLogoText = new TextBlock
        {
            IsVisible = false, MaxWidth = 205, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18,0,0,0),
            Foreground = Brushes.White, FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis,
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
        outerBar.Children.Add(TabStrip());
        innerCaption = Text("",15);
        innerCaption.TextTrimming = TextTrimming.CharacterEllipsis;
        innerCaption.TextWrapping = TextWrapping.NoWrap;
        innerCaption.Foreground = Brushes.White;
        innerCaption.Margin = new Thickness(47,0,88,0);
        var back = ChromeButton(T("返回","Back","返回"),"BtnTitleInner",Back,15.6);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = new Thickness(12,0,0,0);
        innerBar = new Grid { RenderTransform = new TranslateTransform(), Children = { innerCaption,back } };
        bar.Children.Add(outerBar);
        bar.Children.Add(innerBar);
        var controls = Line(4,
            ChromeButton(T("最小化","Minimize","最小化"),"BtnTitleMin",() => WindowState = WindowState.Minimized),
            ChromeButton(T("关闭","Close","關閉"),"BtnTitleClose",Close));
        controls.HorizontalAlignment = HorizontalAlignment.Right;
        controls.Margin = new Thickness(0,0,12,0);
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
        if (inner) titleHover?.Reset(animate);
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
        SelectTab(Where(current),!rebuild);
    }
    void SelectTab(int selected,bool animate = true)
    {
        bool motion = animate && TabMotion;
        for (int i = 0; i < tabs.Count; i++) tabs[i].Select(i == selected,motion);
    }

    Control SideIcon(string id)
    {
        string? symbol = id switch
        {
            "optifine" => "gauge", "forge" => "anvil", "neoforge" => "cat", "cleanroom" => "flask-conical",
            "fabric" or "legacyfabric" => "scroll", "labymod" => "box", "liteloader" => "egg", _ => null
        };
        if (symbol != null) return ResourceGlyph.Create(symbol);
        if (id == "friends") return FriendsGlyph(20);
        if (id == "horizon") return VersionIcon("Horizon",20);
        if (id == "lunar") return new PathIcon { Data = Geometry.Parse(Clients.InstanceIcons.Lunar),Width=17,Height=17 };
        if (id == "horizon-mod")
        {
            // Keep both contours of ItemMod and add a small H inside its opening.
            const string mark = " M450 388 H510 V520 H618 V388 H678 V640 H618 V574 H510 V640 H450 Z";
            return new PathIcon { Data = Geometry.Parse(shapes["ItemMod"] + mark), Width = 19, Height = 19,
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

    sealed class SideEntry(string id, Button button, Border indicator, GlassMenuPresenter? glass = null)
    {
        public Action? SelectionChanged { get; set; }
        readonly TitleTrack track = new();
        readonly TitleTrack hoverTrack = new();
        readonly SolidColorBrush tint = new(NavigationColor("ColorObject7",Color.Parse("#DEE9FD")));
        readonly SolidColorBrush ink = new(NavigationColor("ColorObject1",Color.Parse("#2F323B")));
        readonly Border back = new()
        {
            Name = "RectBack", Opacity = 0, IsHitTestVisible = false,
            BorderBrush = new SolidColorBrush(NavigationColor("ColorObject6",Color.Parse("#D5E6FD")))
        };
        bool motionEnabled;
        public void Attach(Grid content, bool motion)
        {
            // Side rows use MyListItem.IsScaleAnimationEnabled = False.
            // The fill spans all 36 DIP. Only RectCheck is inset by 6 on each
            // edge. Keep the button's transform free for PageLeft's slide.
            motionEnabled = motion;
            back.Background = tint;
            if (glass != null) { back.CornerRadius = new CornerRadius(14*glass.RoundScale); back.Margin = new Thickness(glass.SideInset,2); indicator.IsVisible = false; }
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
            // The glass capsule already owns the selected fill and edge; a second
            // RectBack on that row scales separately and its border splits off.
            bool hovered = button.IsPointerOver && button.RenderTransform is not TranslateTransform &&
                !(glass != null && button.Classes.Contains("current"));
            bool pressed = button.IsPressed && !button.Classes.Contains("current");
            double duration = hovered ? 120 : 180;
            back.BorderThickness = new Thickness(1/(TopLevel.GetTopLevel(button)?.RenderScaling ?? 1));
            double startAlpha = back.Opacity;
            Color from = tint.Color;
            var target = pressed ? NavigationColor("ColorObject6",Color.Parse("#D5E6FD"))
                                 : NavigationColor("ColorObjectBg1",Color.Parse("#BEDEECFD"));
            hoverTrack.Run(button,motionEnabled,duration,ms =>
            {
                double t = ms / duration;
                if (hovered) tint.Color = LerpColor(from,target,t);
                back.Opacity = hovered ? TitleMix(startAlpha,1,TabSlideEase.Ease(t)) : startAlpha*(1-t);
            });
        }
        public void Select(string current,bool animate)
        {
            bool selected = id == current;
            if (selected) glass?.Select(button,animate);
            if (glass != null && selected && back.Opacity > 0) { hoverTrack.Run(button,false,0,_ => {}); back.Opacity = 0; }
            if (button.Classes.Contains("current") == selected) return;
            button.Classes.Set("current",selected);
            SelectionChanged?.Invoke();
            double height = indicator.Height, alpha = indicator.Opacity;
            var from = ink.Color;
            var target = selected ? NavigationColor(button.Height >= 40 ? "ColorObject2" : "ColorObject3",Color.Parse("#2B4BAD"))
                                  : NavigationColor("ColorObject1",Color.Parse("#2F323B"));
            track.Run(button,animate,selected ? 300 : 120,ms =>
            {
                ink.Color = LerpColor(from,target,Math.Min(1,ms/(selected ? 200 : 120)));
                if (selected)
                {
                    double progress = .4*TitleSoftOut.Ease(ms/200) + .6*TitleBack.Ease(ms/300);
                    indicator.Height = height + ((button.Height >= 40 ? 28 : 24)-height)*progress;
                    indicator.Opacity = TitleMix(alpha,1,ms/30);
                }
                else
                {
                    double t = ms/120;
                    indicator.Height = height*(1-t*t);
                    indicator.Opacity = TitleMix(alpha,0,(ms-40)/70);
                }
            });
        }
    }
    Group? sideGroup;
    readonly List<SideEntry> sideEntries = [];
    void RevealCurrentSideItem()
    {
        if (sidebar.IsEffectivelyVisible && navigationScroll.Extent.Height > navigationScroll.Viewport.Height)
            side.Children.OfType<Button>().FirstOrDefault(b => b.Name == "NavigationItem_" + current)?.BringIntoView();
    }
    void BuildSide(Group group)
    {
        ConfigureGlassSideMenu();
        side.Margin = default;
        sharedSidebar.Configure(this,group.Key switch
        {
            "settings" => 121, "install" => 155, _ when S.Compact => 102, "help" => 135, _ => 121
        });
        // A direct link or the remembered page can select a row below the fold.
        Dispatcher.UIThread.Post(RevealCurrentSideItem,DispatcherPriority.Loaded);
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
            if (item.Id is "browse" or "optifine")
            {
                var heading = new TextBlock { Text = item.Id == "optifine" ? T("安装器","Installers","安裝程式") : T("社区资源","Community","社群資源"), Margin = new Thickness(13,20,5,4), Classes = { "secondary" }, FontSize = 12 };
                OnSidebarMode(heading,compact => heading.IsVisible = !compact);
                side.Children.Add(heading);
            }
            var accent = new Border { Name = "RectCheck", Width = 5, Height = 0, CornerRadius = new CornerRadius(2), Background = Blue,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(FloatingSidebar ? 8 : -1,0,0,0), Opacity = 0, IsHitTestVisible = false };
            var icon = new Grid { Width = 20, Children = { SideIcon(item.Id) } };
            var words = Text(item.Label,14);
            words.TextWrapping = TextWrapping.NoWrap;
            var label = Line(10,icon,words);
            label.Margin = new Thickness(14,0,S.Compact && group.Key != "install" ? 12 : item.Id is "language" or "updates" or "migration" or "legacyfabric" ? 4 : group.Key == "settings" ? 28 : 35,0);
            var margin = label.Margin;
            var content = new Grid { Children = { accent, label } };
            var button = Bare("side",item.Label,content);
            button.Name = "NavigationItem_" + item.Id;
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
            var entry = new SideEntry(item.Id,button,accent,glassSideMenu);
            entry.Attach(content,GlassNavigation ? GlassMotion : S.Animations);
            if (glassSideMenu != null) _ = new GlassMenuFeedback(this,button,content);
            entry.Select(current,false);
            sideEntries.Add(entry);
            if (item.Id is "settings" or "link-settings" or "appearance" or "system")
                side.Children.Add(WithReset(button,icon,item.Id,entry));
            else side.Children.Add(button);
        }
    }
}
