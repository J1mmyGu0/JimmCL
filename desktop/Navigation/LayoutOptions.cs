using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    void ApplyLayoutShape(Window window)
    {
        window.SetValue(LauncherChrome.RadiusProperty, RoundedLayout ? LayoutRadius : 6);
        window.Resources["JimmControlRadius"] = new CornerRadius(RoundedLayout ? Math.Min(18, LayoutRadius) : 3);
        window.Resources["JimmCheckRadius"] = new CornerRadius(RoundedLayout ? Math.Min(9, LayoutRadius) : 3);
        window.Resources["JimmCardRadius"] = new CornerRadius(RoundedLayout ? LayoutRadius : 5);
        window.Classes.Set("rounded", RoundedLayout);
        if (window != this) return;
        leftFill.IsVisible = leftShadow.IsVisible = !FloatingSidebar;
        sharedSidebar.RefreshShape(this);
    }

    MyCard LayoutOptions()
    {
        var rows = new StackPanel { Spacing = 12 };
        ToggleSwitch AddSwitch(string name, string title, string note, bool enabled)
        {
            var toggle = new ToggleSwitch { Name = name, IsChecked = enabled, OnContent = "", OffContent = "",
                MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(toggle,title);
            var description = Text(note,12);
            description.Opacity = .72;
            description.TextWrapping = TextWrapping.Wrap;
            var row = new Grid { ColumnDefinitions = new("*,Auto") };
            var labels = new StackPanel { Spacing = 2, Margin = new Thickness(0,0,16,0),
                Children = { Text(title,14), description } };
            row.Children.Add(labels);
            Cell(row,toggle,0,1);
            rows.Children.Add(row);
            return toggle;
        }
        var columns = AddSwitch("TwoColumnHomeSwitch",T("首页双列卡片","Two-column home","首頁雙欄卡片"),
            T("并排显示卡片，空间不足时自动排成一列。","Show cards side by side when space allows.","並排顯示卡片，空間不足時自動排成一欄。"),S.TwoColumnHome);
        columns.IsCheckedChanged += (_,_) => { S.TwoColumnHome = columns.IsChecked == true; ctx.Save(); };
        var rounded = AddSwitch("RoundedLayoutSwitch",T("悬浮圆角","Rounded layout","懸浮圓角"),
            T("侧栏独立悬浮，窗口、卡片和控件使用圆角。","Float the sidebar and round the window, cards and controls.","側欄獨立懸浮，視窗、卡片和控制項使用圓角。"), RoundedLayout);
        var label = T("圆角大小","Corner radius","圓角大小");
        var slider = new Slider { Name = "LayoutRadius", Minimum = 0, Maximum = 32, Value = S.LayoutRadius,
            TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, Height = 24, Margin = new Thickness(16,0) };
        AutomationProperties.SetName(slider,label);
        BindSliderProgress(slider);
        var number = new TextBlock { Text = S.LayoutRadius.ToString(), MinWidth = 26, TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center };
        var adjust = new Grid { ColumnDefinitions = new("Auto,*,Auto"), IsVisible = RoundedLayout };
        adjust.Children.Add(Text(label));
        Cell(adjust,slider,0,1);
        Cell(adjust,number,0,2);
        rows.Children.Add(adjust);
        void Refresh()
        {
            SyncLayoutShape();
            ApplyLayoutShape(this);
            // Radius changes reuse the current backdrop, even while a slider is being dragged.
            UpdateWindowCorners();
            foreach (var (window,border) in companions.ToArray()) ApplyCompanionAppearance(window,border);
            if (FriendsWindow != null) ApplyLayoutShape(FriendsWindow);
            cached.Clear();
        }
        rounded.IsCheckedChanged += (_,_) =>
        {
            S.RoundedLayout = rounded.IsChecked == true;
            adjust.IsVisible = RoundedLayout;
            Refresh();
            sideGroup = null;
            if (sidebar.IsVisible && Where(current) >= 0) BuildSide(groups[Where(current)]);
            ctx.Save();
        };
        // While dragging, refresh only the visible geometry. Write to disk after the drag settles.
        var save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        void Commit()
        {
            if (!save.IsEnabled) return;
            save.Stop();
            if (!disposed) ctx.Save();
        }
        save.Tick += (_,_) => Commit();
        slider.DetachedFromVisualTree += (_,_) => Commit();
        slider.ValueChanged += (_,_) =>
        {
            int value = (int)Math.Round(slider.Value);
            if (value == S.LayoutRadius) return;
            S.LayoutRadius = value;
            number.Text = value.ToString();
            Refresh();
            save.Stop();
            save.Start();
        };
        return SetupCard(T("布局","Layout","版面配置"),rows,new Thickness(25,40,25,20));
    }
}
