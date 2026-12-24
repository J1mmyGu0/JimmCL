using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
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
    void AnimateWidth(Control target)
    {
        if (S.Animations)
            target.Transitions = [new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseInOut() }];
    }
    Control Brand()
    {
        var prefix = new Border { ClipToBounds = true, Width = 0, Child = Wordmark("ShapeTitlePrefix",50) };
        AnimateWidth(prefix);
        var logo = Line(0, prefix, Wordmark("ShapeTitleLogo",78));
        logo.Margin = new Thickness(17.35,7.33,0,0);
        logo.Height = 34;
        logo.Background = Brushes.Transparent;
        logo.HorizontalAlignment = HorizontalAlignment.Left;
        logo.PointerEntered += (_,_) => prefix.Width = 54;
        logo.PointerExited += (_,_) => prefix.Width = 0;
        return logo;
    }
    readonly List<Button> tabs = [];
    Button? expanded;
    Control TabStrip()
    {
        tabs.Clear();
        var strip = Line(0);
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
            var text = Text(group.Label,14);
            text.TextWrapping = TextWrapping.NoWrap;
            text.Margin = new Thickness(0,0,10,0);
            text.Opacity = 0;
            var symbol = new Grid { Width = 32, Children = { Glyph("BtnTitleSelect" + index,size) } };
            var tab = Bare("chrome",group.Label,Line(0,symbol,text));
            tab.Width = 32;
            tab.Margin = new Thickness(5,0);
            tab.UseLayoutRounding = false;
            tab.HorizontalContentAlignment = HorizontalAlignment.Left;
            AnimateWidth(tab);
            if (S.Animations) text.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(115) }];
            tab.PointerEntered += (_,_) =>
            {
                expanded = tab;
                foreach (var other in tabs)
                    if (other != tab) other.Width = 32;
                tab.Width = 32 + Math.Ceiling(text.DesiredSize.Width);
                text.Opacity = 1;
            };
            tab.PointerExited += async (_,_) =>
            {
                text.Opacity = 0;
                await Task.Delay(42);
                if (expanded == tab && !tab.IsPointerOver) { expanded = null; tab.Width = 32; }
            };
            tab.Click += async (_,_) =>
            {
                var target = lastPage.GetValueOrDefault(id,id);
                await Navigate(group.Pages.Any(s => s.Id == target) ? target : id);
            };
            tabs.Add(tab);
            strip.Children.Add(tab);
        }
        return strip;
    }
    void ShowTitle(string title)
    {
        bool reuse = title.Length == 0 && innerTitle.Length == 0 && tabs.Count == groups.Count && titleGroups == groups;
        innerTitle = title;
        if (!reuse)
        {
            titleGroups = groups;
            var bar = new Grid { Background = Brushes.Transparent };
            if (S.Theme == 42) bar.Children.Add(new TitleSnow(S.Animations));
            if (title == "")
            {
                bar.Children.Add(Brand());
                bar.Children.Add(TabStrip());
            }
            else
            {
                var caption = Text(title,15);
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                caption.TextWrapping = TextWrapping.NoWrap;
                caption.Foreground = Brushes.White;
                caption.Margin = new Thickness(47,0,88,0);
                bar.Children.Add(caption);
                var back = ChromeButton(T("返回","Back","返回"),"BtnTitleInner",Back,15.6);
                back.HorizontalAlignment = HorizontalAlignment.Left;
                back.Margin = new Thickness(12,0,0,0);
                bar.Children.Add(back);
            }
            var controls = Line(4,
                ChromeButton(T("最小化","Minimize","最小化"),"BtnTitleMin",() => WindowState = WindowState.Minimized),
                ChromeButton(T("关闭","Close","關閉"),"BtnTitleClose",Close));
            controls.HorizontalAlignment = HorizontalAlignment.Right;
            controls.Margin = new Thickness(0,0,12,0);
            bar.Children.Add(controls);
            header.Child = bar;
        }
        if (title == "")
            for (int i=0; i<tabs.Count; i++) tabs[i].Classes.Set("current",i == Where(current));
    }
    List<Group>? titleGroups;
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
            "help" => "ItemHelp", "about" => "ItemAbout", "tools" => "ItemTest", "feedback" => "ItemFeedback",
            "vote" => "ItemVote", "migration" => "ItemMigration", _ => "ItemOverall"
        };
        return Glyph(name,id is "settings" or "system" ? 16 : 19);
    }
    void BuildSide(Group group)
    {
        side.Children.Clear();
        sidebar.Width = double.NaN;
        sidebar.MinWidth = S.Compact ? 102 : group.Pages[0].Id switch { "settings" => 121, "help" => 135, "install" => 155, _ => 121 };
        foreach (var item in group.Pages)
        {
            if (item.Id == "browse")
                side.Children.Add(new TextBlock { Text = T("社区资源","Community","社群資源"), Margin = new Thickness(13,20,5,4), Opacity = .6, FontSize = 12 });
            var accent = new Border { Width = 4, Height = 24, CornerRadius = new CornerRadius(0,2,2,0), Background = Blue,
                HorizontalAlignment = HorizontalAlignment.Left, Opacity = item.Id == current ? 1 : 0 };
            var icon = new Grid { Width = 20, Children = { SideIcon(item.Id) } };
            var words = Text(item.Label,14);
            words.TextWrapping = TextWrapping.NoWrap;
            var label = Line(10,icon,words);
            label.Margin = new Thickness(14,0,S.Compact ? 12 : 20,0);
            var button = Bare("side",item.Label,new Grid { Children = { accent,label } });
            button.Classes.Set("current",item.Id == current);
            button.Click += async (_,_) => await Navigate(item.Id);
            side.Children.Add(button);
        }
    }
}
