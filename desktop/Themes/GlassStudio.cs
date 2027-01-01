using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Themes;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    string GlassBackgroundHint => T(
        "把背景图放入启动器旁的 JimmCL/Pictures 文件夹。没有图片时，默认透出模糊的桌面。",
        "Put a background image in JimmCL/Pictures next to the launcher. Without an image, glass shows the blurred desktop by default.",
        "將背景圖放入啟動器旁的 JimmCL/Pictures 資料夾。沒有圖片時，預設會透出模糊的桌面。");

    void StyleStudioButton(Button b,bool primary = false)
    {
        b.Height = 33;
        b.Padding = new Thickness(primary ? 17 : 12,0);
        b.CornerRadius = new CornerRadius(RoundedLayout ? Math.Min(16.5,LayoutRadius) : 6);
        b.BorderThickness = new Thickness(primary ? 0 : 1);
        if (!GlassFinish) b.BorderBrush = Ink("#26637AAA");
        b.FontWeight = primary ? FontWeight.SemiBold : FontWeight.Normal;
        void Paint(bool hover)
        {
            b.Foreground = primary ? Brushes.White : Blue;
            b.Background = primary ? hover ? (IBrush)Application.Current!.Resources["ColorBrush4"]! : Blue
                : hover ? Brushes.White : Ink("#B6FFFFFF");
        }
        Paint(false);
        b.PointerEntered += (_,_) => Paint(true);
        b.PointerExited += (_,_) => Paint(false);
    }

    ThemePackage OfficialGlassDraft(ThemePackage? current)
    {
        var theme = GlassThemeExample();
        theme.BaseTheme = S.Theme == 0 ? 0 : 42;
        if (current == null) return new(theme,[]);
        theme.Font = current.Theme.Font;
        theme.LogoAsset = current.Theme.LogoAsset;
        if (current.Theme.Cards.Count != 0) theme.Cards = current.Theme.Cards;
        var result = new ThemePackage(theme,new(current.Assets));
        CommunityThemeStore.PruneUnusedAssets(result);
        return result;
    }

    Control CommunityThemeSettings()
    {
        bool glass = GlassFinish, rounded = RoundedLayout;
        bool custom = S.CommunityTheme != null && !SharedHome(S.CommunityTheme);
        ToggleSwitch Switch(string name,string label,bool active,Action<bool> changed)
        {
            var toggle = new ToggleSwitch { Name = name, OnContent = "", OffContent = "", MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Center, IsChecked = active };
            Avalonia.Automation.AutomationProperties.SetName(toggle,label);
            toggle.IsCheckedChanged += (_,_) => changed(toggle.IsChecked == true);
            return toggle;
        }
        var rows = new StackPanel { Spacing = 9 };
        void Row(string id,string icon,string title,string description,bool active,Control? extra,params Control[] actions)
        {
            var glyph = new Avalonia.Controls.Shapes.Path
            {
                Width = 22, Height = 22, Stroke = Blue, StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round, Stretch = Stretch.Uniform, Data = Geometry.Parse(icon)
            };
            var tile = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(rounded ? Math.Min(13,LayoutRadius) : 6), Child = glyph,
                HorizontalAlignment = HorizontalAlignment.Left, Background = Ink(active ? "#202B55B7" : "#0E2959C2") };
            var heading = Text(title,17);
            heading.FontSize = 15;
            heading.Foreground = active ? Blue : Ink("#202C40");
            var detail = Text(description,12);
            detail.Foreground = Ink("#485973");
            var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0,0,8,0), Children = { heading,detail } };
            var buttons = new StackPanel { Spacing = 8, Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var b in actions) buttons.Children.Add(b);
            var grid = new Grid { ColumnDefinitions = new("55,*,Auto"), RowDefinitions = new("Auto,Auto") };
            Cell(grid,tile,0); Cell(grid,labels,0,1); Cell(grid,buttons,0,2);
            if (extra != null) { Cell(grid,extra,1); Grid.SetColumnSpan(extra,3); }
            var card = new MyCard { Name = id, Child = grid, Padding = new Thickness(16,13) };
            if (S.CommunityTheme?.Material is { } material) card.ApplyMaterial(material);
            rows.Children.Add(card);
        }

        var adjust = Click(T("调整效果","Adjust","調整效果"),OpenThemeEditor);
        adjust.Name = "AdjustGlass"; StyleStudioButton(adjust);
        var reset = Click(T("还原外观","Restore","還原外觀"),RestoreBuiltInAppearance);
        reset.Name = "RestoreAppearance"; StyleStudioButton(reset);
        var enable = Switch("GlassFinishSwitch",T("液态玻璃","Liquid glass","液態玻璃"),glass,v => SetAppearanceLayers(v,RoundedLayout));
        Row("OfficialGlassPreset","M12 2 C10 5 4 11 4 15 A8 8 0 0 0 20 15 C20 11 14 5 12 2 Z M8 15 Q8 18 11 19",
            T("液态玻璃","Liquid glass","液態玻璃"),
            GlassBackgroundHint,
            glass,null,adjust,enable);

        var shape = new Grid { Name = "ShapeControls", ColumnDefinitions = new("Auto,*,44,Auto"),
            Margin = new Thickness(2,12,0,0), IsVisible = false };
        var slider = new Slider { Name = "WindowRadius", Minimum = 0, Maximum = 32,
            Value = rounded ? LayoutRadius : S.LastLayoutRadius ?? 18, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(12,0) };
        BindSliderProgress(slider);
        var value = Text($"{slider.Value:0}");
        slider.ValueChanged += (_,_) => value.Text = $"{slider.Value:0}";
        var apply = Click(T("应用圆角","Apply","套用圓角"),() => SetAppearanceLayers(GlassFinish,true,(int)Math.Round(slider.Value)));
        StyleStudioButton(apply,true);
        Cell(shape,Text(T("统一圆角","Corner radius","統一圓角")),0); Cell(shape,slider,0,1);
        Cell(shape,value,0,2); Cell(shape,apply,0,3);
        var tweak = Click(T("调整圆角","Adjust","調整圓角"),() => shape.IsVisible = !shape.IsVisible);
        tweak.Name = "AdjustRounded"; StyleStudioButton(tweak);
        var round = Switch("RoundedLayoutSwitch",T("悬浮圆角","Floating layout","懸浮圓角"),rounded,v => SetAppearanceLayers(GlassFinish,v));
        Row("RoundedPreset","M7 3 H17 Q22 3 22 8 V16 Q22 21 17 21 H7 Q2 21 2 16 V8 Q2 3 7 3 Z M8 8 V16",
            T("悬浮圆角","Floating sidebar","懸浮圓角"),
            T("悬浮侧栏、双列卡片和统一圆角","Floating sidebar and two columns","懸浮側欄、雙欄卡片和統一圓角"),
            rounded,shape,tweak,round);

        var import = ActionButton(T("导入配置","Import","匯入設定"),async () =>
        {
            if (await ctx.ChooseFileAsync() is { } path) await ImportLayoutConfiguration(path);
        });
        import.Name = "ImportLayout"; StyleStudioButton(import);
        var edit = Click(T("编辑配置","Edit layout","編輯設定"),() => OpenThemeEditor(true));
        edit.Name = "EditLayout"; StyleStudioButton(edit,custom);
        Row("LayoutConfiguration","M8 6 L2 12 8 18 M16 6 L22 12 16 18 M14 3 L10 21",
            T("布局配置","Layout","版面設定"),
            custom ? S.CommunityTheme!.Name : T("导入预设，或编写自己的布局和材质","Import a preset or edit JSON","匯入預設，或編寫自己的版面和材質"),
            custom,null,custom || glass || rounded || S.CommunityThemeId.Length != 0 ? [reset,import,edit] : [import,edit]);
        // One entry transition for the whole group, including all of its icons.
        return new Border { Background = Ink("#01000000"), Child = rows };
    }

    Control QuickGlassSettings(ThemePackage draft,Action remember,Action rebuild)
    {
        var theme = draft.Theme;
        var window = theme.WindowMaterial ?? DefaultWindowGlass();
        bool enabled = theme.WindowMaterial?.Kind == "glass";
        var root = new Grid { Name = "GlassQuickSettings",ColumnDefinitions = new("1.25*,18,*") };
        var pane = new StackPanel { Spacing = 9,Margin = new Thickness(20,18) };
        var title = Text(T("窗口玻璃","Window glass","視窗玻璃"),18); title.FontSize = 17;
        var toggle = new ToggleSwitch { Name = "GlassEnabled",IsChecked = enabled,OnContent = "",OffContent = "",
            MinWidth = 0,HorizontalAlignment = HorizontalAlignment.Right };
        toggle.IsCheckedChanged += (_,_) =>
        {
            remember();
            theme.WindowMaterial = toggle.IsChecked == true ? window with { Kind = "glass" } : null;
            if (theme.WindowMaterial != null && theme.Layout.Backdrop == "plain" && theme.BackgroundAsset == "")
                theme.Layout.Backdrop = "desktop";
            rebuild();
        };
        pane.Children.Add(new Grid { Children = { title,toggle } });
        var tile = new MyCard { Margin = new Thickness(32), Padding = new Thickness(22,20), MaxWidth = 270,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
        var heading = Text("JimmCL",19); heading.FontSize = 22; heading.Foreground = Blue;
        heading.FontWeight = FontWeight.SemiBold;
        var detail = Text(T("正在预览整个窗口","Live window preview","正在預覽整個視窗"));
        tile.Child = new StackPanel { Spacing = 6, Children = { heading,detail } };
        tile.Name = "GlassLiveSample";
        tile.IsHitTestVisible = false;
        Cell(root,tile,0);
        void Display(bool rebuildMaterial = false)
        {
            tile.ApplyMaterial(theme.Material);
            if (!ReferenceEquals(glassPreview,theme)) return;
            if (rebuildMaterial) ApplyWindowMaterial();
            else { UpdateWindowCorners(); SetSurface(false); }
        }
        root.AttachedToVisualTree += (_,_) =>
        {
            glassPreview = theme;
            Display(true);
        };
        root.DetachedFromVisualTree += (_,_) =>
        {
            if (!ReferenceEquals(glassPreview,theme)) return;
            glassPreview = null;
            if (!disposed) ApplyWindowMaterial();
        };
        string last = ""; long when = 0;
        void Level(string id,string label,double initial,double min,double max,Action<double> update,Func<double,string> format,bool linked = true)
        {
            var name = Text(label);
            var display = Text(format(initial),12); display.Foreground = Blue; display.HorizontalAlignment = HorizontalAlignment.Right;
            var slider = new Slider { Name = id, Minimum = min,Maximum = max,Value = initial,Height = 21,
                SmallChange = 1,LargeChange = 5,TickFrequency = 1,IsSnapToTickEnabled = true };
            BindSliderProgress(slider);
            slider.ValueChanged += (_,e) =>
            {
                if (last != id || Environment.TickCount64 - when > 450) remember();
                last = id; when = Environment.TickCount64;
                update(e.NewValue); display.Text = format(e.NewValue); Display();
            };
            pane.Children.Add(new StackPanel { IsEnabled = !linked || enabled,Spacing = 2, Children = { new Grid { Children = {name,display} },slider } });
        }
        static string Percent(double n) => $"{n:0}%";
        Level("GlassTransparency",T("窗口通透度","Window clarity","視窗通透度"),(1-window.Opacity)*100,0,95,v => window.Opacity = (100-v)/100,Percent);
        if (theme.Layout.Backdrop != "desktop" || externalWallpaper)
            Level("GlassBlur",T("背景模糊","Backdrop blur","背景模糊"),window.Blur,0,32,v => window.Blur = v,v => $"{v:0}");
        Level("GlassRefraction",T("边缘折射","Edge refraction","邊緣折射"),window.Refraction*100,0,100,v => window.Refraction = v/100,Percent);
        Level("GlassCards",T("卡片通透度","Card clarity","卡片通透度"),(1-theme.Material.Opacity)*100,0,95,v => theme.Material.Opacity = (100-v)/100,Percent,false);
        var desktop = Check(T("无图时透出桌面","Show desktop if no image","無圖時透出桌面"),window.DesktopBlur);
        desktop.IsEnabled = enabled;
        desktop.Click += (_,_) => { remember(); window.DesktopBlur = desktop.IsChecked == true; Display(true); };
        pane.Children.Add(desktop);
        Cell(root,new Border { Background = Ink("#DEFFFFFF"),CornerRadius = new CornerRadius(LayoutRadius),Child = new ScrollViewer { Content = pane } },0,2);
        return root;
    }
}
