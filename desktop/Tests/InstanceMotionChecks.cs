using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class InstanceMotionChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        // Use the host's isolated Test-1 folder only. Do not discover other clients,
        // invoke downloads or accept the resource consent prompt.
        IEnumerable<T> Visible<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        bool Has(string label) => Visible<TextBlock>().Any(t => t.Text == label);
        Button Button(string label) => Visible<Button>().First(b =>
            b.Content as string == label || AutomationProperties.GetName(b) == label);
        Grid Pane() => Visible<Grid>().Single(c => c.Name == "PanVersionRight");
        ScrollViewer Menu() => Visible<ScrollViewer>().Single(c => c.Name == "PanVersionLeft");
        void Wait(Func<bool> ready, string message)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 3500) pump(5);
            require(ready(), $"Version page {scale}x: {message}");
        }
        void Settle() => pump(motion ? 640 : 24);
        static void Press(Button target) => target.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        static bool Moving(MyCard card) => card.Opacity is > .01 and < .99 &&
            card.RenderTransform is TranslateTransform { Y: < -.05 };
        static bool Ready(Grid pane) => pane is { IsHitTestVisible:true, Opacity:1, Children.Count:1 } &&
            pane.GetVisualDescendants().OfType<MyCard>().Where(c => c.IsEffectivelyVisible).All(c =>
                c.Opacity == 1 && (c.RenderTransform is not TranslateTransform t || Math.Abs(t.Y) < .01));

        click(Button("版本选择"));
        Wait(() => Has("文件夹列表") && Has("Test-1"), "local picker");
        Settle();
        var picker = Pane();
        require(Menu().Bounds.Width is >= 249 and <= 301 && Ready(picker), "folder pane dimensions");
        capture("instance-picker");

        // Exercise both scrollable panes without adding game folders to the profile.
        // A long left list must not steal the right pane's animated wheel handler.
        var left = Menu();
        var right = (ScrollViewer)picker.Children.Single();
        var folders = (StackPanel)left.Content!;
        var versions = (StackPanel)((Border)right.Content!).Child!;
        var leftSpace = new Border { Height = 800, Background = Brushes.Transparent };
        var rightSpace = new Border { Height = 800, Background = Brushes.Transparent };
        folders.Children.Add(leftSpace);
        versions.Children.Add(rightSpace);
        pump(25);
        void Wheel(ScrollViewer viewer, double end)
        {
            var center = viewer.TranslatePoint(new Point(viewer.Bounds.Width/2,viewer.Bounds.Height/2),w)!.Value;
            w.MouseMove(center);
            w.MouseWheel(center,new Vector(0,-1),RawInputModifiers.None);
            if (motion) Wait(() => viewer.Offset.Y > 0 && viewer.Offset.Y < end, "intermediate wheel frame");
            Wait(() => Math.Abs(viewer.Offset.Y - end) < .8, $"wheel delta {end}");
            pump(motion ? 300 : 20);
        }
        Wheel(left,84);
        Wheel(right,120);
        require(Math.Abs(left.Offset.Y - 84) < .8, "right pane displaced the folder list");
        folders.Children.Remove(leftSpace);
        versions.Children.Remove(rightSpace);
        left.Offset = right.Offset = default;
        void ToggleHidden()
        {
            w.KeyPressQwerty(PhysicalKey.F11,RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.F11,RawInputModifiers.None);
        }
        ToggleHidden();
        Wait(() => Has("没有隐藏的版本。按 F11 返回。"), "hidden list mounted");
        Settle();
        require(Ready(picker) && !Has("Test-1"), "stale version rows");
        ToggleHidden();
        Wait(() => Has("Test-1"), "version rows restored");
        Settle();
        click(Button("返回"));
        Wait(() => Has("启动游戏"), "picker returned");
        Settle();

        click(Button("版本设置"));
        Wait(() => Has("概览") && Has("高级管理"), "Java overview");
        Settle();
        var host = Pane();
        Button Tab(string label) => Menu().GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == label);
        var settings = Tab("设置");
        var overview = Tab("概览");
        var indicator = settings.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "RectCheck");
        var old = host.Children.Single();
        capture("instance-overview");
        var favorite = Button("加入收藏夹");
        Press(favorite);
        require(Ready(host) && favorite.Content as string == "从收藏夹中移除", "favorite started a page transition");
        Press(favorite);
        require(Ready(host) && favorite.Content as string == "加入收藏夹", "favorite toggle did not update in place");
        var icon = old.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Items.Contains("圆石"));
        var original = icon.SelectedIndex;
        icon.SelectedItem = "圆石";
        require(Ready(host) && icon.SelectedItem as string == "圆石", "icon switch started a transition");
        icon.SelectedIndex = original;
        require(ReferenceEquals(old,host.Children.Single()) && Ready(host), "overview edits replaced the root");
        if (motion)
        {
            // Interrupt the first request before it can even create the settings controls.
            int created = 0;
            using var track = ComboBox.ItemsSourceProperty.Changed.AddClassHandler<ComboBox>((_,e) =>
            {
                if (e.NewValue != null) created++;
            });
            Press(settings);
            Press(overview);
            Settle();
            require(created == 0 && Ready(host) && ReferenceEquals(old,host.Children.Single()),
                "abandoned tab built controls or replaced the overview");
        }
        Press(settings);
        if (motion)
        {
            require(old.IsAttachedToVisualTree() && !host.IsHitTestVisible, "outgoing pane dropped before exit");
            Wait(() => old.GetVisualDescendants().OfType<MyCard>().Any(Moving), "overview exit frame");
            capture("instance-exit");
            Wait(() => Has("启动选项") && host.GetVisualDescendants().OfType<MyCard>().Any(Moving),
                "staggered settings entry");
            capture("instance-enter");
        }
        else require(!old.IsAttachedToVisualTree() && Ready(host), "motion-off delayed the swap");
        Settle();
        require(Has("启动选项") && !Has("高级管理") && Ready(host), "settings did not settle");
        require(ReferenceEquals(settings,Tab("设置")) && settings.Classes.Contains("current") &&
            !overview.Classes.Contains("current") && indicator.Opacity == 0 &&
            settings.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "RectBack" && b.Opacity > .99),
            "sidebar capsule selection was rebuilt or lost");
        capture("instance-settings");
        var scroll = (ScrollViewer)host.Children.Single();
        host.GetVisualDescendants().OfType<MyCard>().Single(c => !c.IsExpanded).Expand(true);
        Wait(() => scroll.Extent.Height > scroll.Viewport.Height + 120, "advanced settings expanded");
        pump(motion ? 270 : 20);
        var point = scroll.TranslatePoint(new Point(8,scroll.Bounds.Height / 2),w)!.Value;
        w.MouseMove(point);
        w.MouseWheel(point,new Vector(0,-1),RawInputModifiers.None);
        Wait(() => scroll.Offset.Y > 0, "right pane wheel");
        pump(motion ? 340 : 20);
        require(Menu().Offset.Y == 0, "right wheel moved the sidebar");

        Press(overview);
        if (motion) pump(30);
        Press(settings);
        Settle();
        require(Ready(host) && Has("启动选项") && !Has("高级管理"), "fast reversal left a stale pane");
        if (motion) require(ReferenceEquals(scroll,host.Children.Single()), "reversal discarded the settings scroll");
        Press(overview);
        Settle();
        require(Ready(host) && ReferenceEquals(old,host.Children.Single()), "overview was rebuilt on return");
        Press(settings);
        Settle();
        require(Ready(host) && ReferenceEquals(scroll,host.Children.Single()) && scroll.Offset.Y > 0,
            "same instance lost its settings page or scroll position");
        Press(overview);
        w.Back();
        Wait(() => Has("启动游戏"), "back during child exit");
        Settle();
        require(!host.IsAttachedToVisualTree() && !Has("启动选项") && !Has("高级管理"), "back remounted stale cards");
    }
}
