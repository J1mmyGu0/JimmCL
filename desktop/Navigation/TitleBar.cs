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
    static Shape Wordmark(string key,double width) => new()
    {
        Data = Geometry.Parse(shapes[key]), Width = width - 2.7, Height = 20, Stretch = Stretch.Uniform,
        Stroke = Brushes.White, StrokeThickness = 2.7, StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center
    };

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
            long previous = Stopwatch.GetTimestamp();
            double elapsed = 0;
            draw(0);
            window.RequestAnimationFrame(Frame);
            void Frame(TimeSpan _)
            {
                if (ticket != generation || TopLevel.GetTopLevel(owner) != window) return;
                long now = Stopwatch.GetTimestamp();
                // Clamp per-frame delta like PageMotion so a single slow frame
                // cannot skip an entire short title transition.
                elapsed += Math.Min(40, Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
                previous = now;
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

    Control Brand()
    {
        var prefix = new Border { ClipToBounds = true, Width = 0, Opacity = 0, Child = Wordmark("ShapeTitlePrefix",50) };
        var logo = Line(0, prefix, Wordmark("ShapeTitleLogo",78));
        logo.Margin = new Thickness(17.35,7.33,0,0);
        logo.Height = 34;
        logo.Background = Brushes.Transparent;
        logo.HorizontalAlignment = HorizontalAlignment.Left;
        var track = new TitleTrack();
        void SetPrefix(bool open)
        {
            double width = prefix.Width, alpha = prefix.Opacity, duration = open ? 270 : 220;
            track.Run(prefix,S.Animations,duration,ms =>
            {
                prefix.Width = TitleMix(width,open ? 53 : 0,BrandEase.Ease(ms/duration));
                prefix.Opacity = TitleMix(alpha,open ? 1 : 0,open ? (ms-40)/165 : ms/105);
            });
        }
        logo.PointerEntered += (_,_) => SetPrefix(true);
        logo.PointerExited += (_,_) => SetPrefix(false);
        return logo;
    }

    sealed class HeaderTab(Button button, TextBlock label, TranslateTransform offset)
    {
        public readonly Button Button = button;
        readonly TitleTrack track = new();
        public void Expand(bool open,bool animate)
        {
            double width = Button.Width, x = offset.X, alpha = label.Opacity;
            double target = open ? 32 + Math.Ceiling(label.DesiredSize.Width) : 32;
            track.Run(Button,animate,220,ms =>
            {
                Button.Width = TitleMix(width,target,TabWidthEase.Ease(ms/220));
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
            string id = group.Pages[0].Id;
            var (index,size) = id switch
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
            var symbol = new Grid { Width = 32, Children = { Glyph("BtnTitleSelect" + index,size) } };
            var tab = Bare("chrome",group.Label,Line(0,symbol,text));
            tab.Width = 32;
            tab.Margin = new Thickness(5,0);
            tab.UseLayoutRounding = false;
            tab.HorizontalContentAlignment = HorizontalAlignment.Left;
            var entry = new HeaderTab(tab,text,offset);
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
                var target = lastPage.GetValueOrDefault(id,id);
                if (target == current) return;
                await Navigate(group.Pages.Any(s => s.Id == target) ? target : id);
            };
            tabs.Add(entry);
            strip.Children.Add(tab);
        }
        return strip;
    }

    List<Group>? titleGroups;
    Grid outerBar = null!, innerBar = null!;
    TextBlock innerCaption = null!;
    readonly TitleTrack titleSwap = new(), captionSwap = new();
    void BuildTitleLayers()
    {
        titleGroups = groups;
        var bar = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        if (S.Theme == 42) bar.Children.Add(new TitleSnow(S.Animations));
        outerBar = new Grid { RenderTransform = new TranslateTransform(), Children = { Brand(),TabStrip() } };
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
        int selected = Where(current);
        for (int i = 0; i < tabs.Count; i++) tabs[i].Button.Classes.Set("current",i == selected);
    }

    Control SideIcon(string id)
    {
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
        var name = id switch
        {
            "install" => "ItemInstall", "browse" or "horizon-mod" => "ItemMod", "pack" => "ItemPack", "datapack" => "ItemDataPack",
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
        readonly TitleTrack track = new();
        readonly TitleTrack hoverTrack = new();
        readonly Border back = new()
        {
            Background = (IBrush)Application.Current!.Resources["JimmBlue"]!,
            CornerRadius = new CornerRadius(4), Opacity = 0, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 2)
        };
        readonly ScaleTransform itemScale = new(1, 1);
        readonly ScaleTransform backScale = new(.8, .8);
        bool hovered, pressed, motionEnabled;
        public void Attach(Grid content, bool motion)
        {
            motionEnabled = motion;
            back.RenderTransform = backScale;
            back.RenderTransformOrigin = RelativePoint.Center;
            content.Children.Insert(0, back);
            button.Background = Brushes.Transparent;
            button.RenderTransform = itemScale;
            button.RenderTransformOrigin = RelativePoint.Center;
            button.PointerEntered += (_, _) => { hovered = true; Paint(true); };
            button.PointerExited += (_, _) => { hovered = pressed = false; Paint(true); };
            button.PointerPressed += (_, _) => { pressed = true; Paint(true); };
            button.PointerReleased += (_, _) => { pressed = false; Paint(true); };
        }
        void Paint(bool animate)
        {
            double startAlpha = back.Opacity, startScale = backScale.ScaleX, startItem = itemScale.ScaleX;
            double targetAlpha = hovered ? (pressed ? .18 : .10) : 0;
            double targetScale = hovered ? 1 : .8;
            double targetItem = hovered && pressed ? .98 : 1;
            double duration = hovered ? (pressed ? 108 : 192) : 180;
            hoverTrack.Run(button, animate && motionEnabled, duration, ms =>
            {
                double t = Math.Clamp(ms / duration, 0, 1);
                double e = TitleSoftOut.Ease(t);
                back.Opacity = startAlpha + (targetAlpha - startAlpha) * e;
                backScale.ScaleX = backScale.ScaleY = startScale + (targetScale - startScale) * e;
                double item = startItem + (targetItem - startItem) * e;
                itemScale.ScaleX = itemScale.ScaleY = item;
            });
        }
        public void Select(string current,bool animate)
        {
            bool selected = id == current;
            if (button.Classes.Contains("current") == selected) return;
            button.Classes.Set("current",selected);
            double height = indicator.Height, alpha = indicator.Opacity;
            track.Run(button,animate,selected ? 300 : 120,ms =>
            {
                if (selected)
                {
                    double progress = .4*TitleSoftOut.Ease(ms/200) + .6*TitleBack.Ease(ms/300);
                    indicator.Height = height + (24-height)*progress;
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
    void BuildSide(Group group)
    {
        sidebar.Width = double.NaN;
        sidebar.MinWidth = group.Pages[0].Id switch
        {
            "settings" => 152, _ when S.Compact => 102, "help" => 135, "install" => 155, _ => 121
        };
        if (ReferenceEquals(sideGroup,group))
        {
            foreach (var entry in sideEntries) entry.Select(current,S.Animations);
            return;
        }
        sideGroup = group;
        sideEntries.Clear();
        side.Children.Clear();
        foreach (var item in group.Pages)
        {
            if (item.Id == "browse")
                side.Children.Add(new TextBlock { Text = T("社区资源","Community","社群資源"), Margin = new Thickness(13,20,5,4), Opacity = .6, FontSize = 12 });
            var accent = new Border { Width = 5, Height = 0, CornerRadius = new CornerRadius(2), Background = Blue,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(-1,0,0,0), Opacity = 0, IsHitTestVisible = false };
            var icon = new Grid { Width = 20, Children = { SideIcon(item.Id) } };
            var words = Text(item.Label,14);
            words.TextWrapping = TextWrapping.NoWrap;
            var label = Line(10,icon,words);
            label.Margin = new Thickness(14,0,S.Compact ? 12 : 20,0);
            var content = new Grid { Children = { accent, label } };
            var button = Bare("side",item.Label,content);
            button.Click += async (_,_) => await Navigate(item.Id);
            var entry = new SideEntry(item.Id,button,accent);
            entry.Attach(content,S.Animations);
            entry.Select(current,false);
            sideEntries.Add(entry);
            side.Children.Add(button);
        }
    }
}
