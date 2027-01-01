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

    Border GlassBetaBadge()
    {
        var beta = Text("Beta",11);
        beta.Foreground = Blue;
        beta.FontWeight = FontWeight.SemiBold;
        return new Border { Padding = new Thickness(7,1), Background = Ink("#172B55B7"),
            CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center, Child = beta };
    }

    Control GlassSettings()
    {
        var title = T("液态玻璃","Liquid Glass","液態玻璃");
        var enabled = new ToggleSwitch { Name = "GlassFinishSwitch", OnContent = "", OffContent = "",
            MinWidth = 0, IsChecked = GlassFinish, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(enabled,title + " Beta");
        enabled.IsCheckedChanged += (_,_) => SetAppearanceLayers(enabled.IsChecked == true,RoundedLayout);
        var adjust = Click(T("调整效果","Adjust","調整效果"),OpenThemeEditor);
        adjust.Name = "AdjustGlass";
        StyleStudioButton(adjust);
        var heading = Line(8,CardHeading(title,15),GlassBetaBadge());
        var detail = Text(T("调整窗口、卡片的通透度和边缘折射。","Adjust window and card clarity and edge refraction.",
            "調整視窗、卡片的通透度和邊緣折射。"),12);
        detail.Opacity = .76;
        var labels = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0,0,12,0), Children = { heading,detail } };
        var row = new Grid { ColumnDefinitions = new("*,Auto,16,Auto") };
        Cell(row,labels,0); Cell(row,adjust,0,1); Cell(row,enabled,0,3);
        return new MyCard { Name = "OfficialGlassPreset", Child = row, Padding = new Thickness(16,14) };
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
        pane.Children.Add(new Grid { Children = { Line(8,title,GlassBetaBadge()),toggle } });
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
            RefreshWallpaper();
            Display(true);
        };
        root.DetachedFromVisualTree += (_,_) =>
        {
            if (!ReferenceEquals(glassPreview,theme)) return;
            glassPreview = null;
            if (!disposed) { RefreshWallpaper(); ApplyWindowMaterial(); }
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
        Level("GlassCards",T("卡片通透度","Card clarity","卡片通透度"),(1-theme.Material.Opacity)*100,0,95,v => theme.Material.Opacity = (100-v)/100,Percent);
        var desktop = Check(T("无图时透出桌面","Show desktop if no image","無圖時透出桌面"),window.DesktopBlur);
        desktop.IsEnabled = enabled;
        desktop.Click += (_,_) => { remember(); window.DesktopBlur = desktop.IsChecked == true; Display(true); };
        pane.Children.Add(desktop);
        Cell(root,new Border { Background = Ink("#DEFFFFFF"),CornerRadius = new CornerRadius(RoundedLayout ? LayoutRadius : 5),Child = new ScrollViewer { Content = pane } },0,2);
        return root;
    }
}
