using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Skins;

internal static class SidebarChecks
{
    public static void Run(MainWindow w,double scale,bool motion,Action<string> capture,Action<int> pump,
        Action<Button> click,Action<bool,string> require)
    {
        IEnumerable<T> Visible<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        Button Toggle() => Visible<Button>().Single(b => b.Name == "BtnToggleSidebar");
        Grid Rail() => Visible<Grid>().Single(g => g.Name == "SidebarPane");
        Button Item(string name) => Visible<Button>().Single(b => b.Classes.Contains("side") && AutomationProperties.GetName(b) == name);
        void Wait(Func<bool> condition,string message)
        {
            var timer = Stopwatch.StartNew();
            do { pump(10); } while (!condition() && timer.ElapsedMilliseconds < 4000);
            require(condition(),$"Sidebar at {scale}x: {message}");
        }
        void SettlePage() => pump(motion ? 720 : 30);
        void CheckReset()
        {
            var page = Item("个性化");
            var icon = (Control)page.GetVisualDescendants().OfType<PathIcon>().Single().Parent!;
            var reset = Visible<Button>().Single(b => b.Name == "Reset-appearance");
            var glyph = (Control)reset.Content!;
            var turn = (RotateTransform)glyph.RenderTransform!;
            Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),w)!.Value;
            bool Prompt() => Visible<TextBlock>().Any(t => t.Text?.StartsWith("是否要初始化该页") == true);
            var point = Center(page);
            var away = Center(Item("语言"));
            w.MouseMove(point);
            pump(20);
            require(!reset.IsEnabled && !reset.IsHitTestVisible && reset.Opacity == 0 && icon.Opacity == 1,
                "unselected compact settings only navigate");
            click(page);
            SettlePage();
            var offset = Center(icon)-Center(glyph);
            require(page.Classes.Contains("current") && !Prompt(), "first click selects the page without opening the reset prompt");
            require(reset.Opacity == 0 && icon.Opacity == 1, $"pointer exit restores original icon ({reset.Opacity}, {icon.Opacity})");
            require(Math.Abs(offset.X) < 1 && Math.Abs(offset.Y) < 1,$"compact icons share a center ({offset})");
            capture("sidebar-reset-idle");
            bool intermediate = false;
            void Observe(object? sender,AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == Visual.OpacityProperty && reset.Opacity is > 0 and < 1 && turn.Angle is > -60 and < 0)
                    intermediate = true;
            }
            reset.PropertyChanged += Observe;
            w.MouseMove(point);
            pump(motion ? 210 : 15);
            reset.PropertyChanged -= Observe;
            require(intermediate == motion && reset.Opacity == 1 && icon.Opacity == 0 && turn.Angle == 0,
                "only the reset icon remains after the optional rotating crossfade");
            capture("sidebar-reset-hover");
            w.MouseMove(away);
            pump(35);
            w.MouseMove(point);
            pump(35);
            w.MouseMove(away);
            pump(motion ? 175 : 15);
            require(reset.Opacity == 0 && icon.Opacity == 1,"rapid pointer reversals restore the original icon");
            click(reset);
            Wait(Prompt,"reset must request confirmation");
            click(Visible<Button>().Single(b => b.Classes.Contains("dialogAction") && b.Content as string == "取消"));
            Wait(() => !Prompt(),"cancel reset");
            pump(motion ? 180 : 15);
            require(reset.Opacity == 0 && icon.Opacity == 1,"pointer focus does not pin the reset icon");
            page.Focus();
            w.KeyPressQwerty(PhysicalKey.Tab,RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.Tab,RawInputModifiers.None);
            pump(motion ? 210 : 15);
            require(reset.IsFocused && reset.Opacity == 1 && icon.Opacity == 0,"tab reveals the selected page reset");
        }
        void CheckMode(bool compact)
        {
            var toggle = Toggle();
            string label = compact ? "展开侧栏" : "折叠侧栏";
            var fill = Visible<Border>().Single(b => b.Name == "RectLeftBackground");
            double width = Rail().Bounds.Width;
            require((compact ? Math.Abs(width-72) < 1 : width > 100) && Math.Abs(fill.Width-width) < 1,
                $"left backing follows the sidebar ({width}, {fill.Width})");
            bool besideAccounts = !compact && Visible<Border>().Any(b => b.Name == "PanLaunchLeft");
            require(toggle.Focusable && ToolTip.GetTip(toggle) as string == label && AutomationProperties.GetName(toggle) == label &&
                toggle.Bounds.Width == (compact ? 44 : besideAccounts ? 28 : 36) &&
                toggle.Bounds.Height == (besideAccounts ? 24 : 30) && toggle.CornerRadius == new CornerRadius(6) &&
                toggle.BorderThickness.Left > 0 && toggle.Content is PathIcon { RenderTransform:RotateTransform turn } &&
                Math.Abs(turn.Angle-(compact ? 180 : 0)) < .01,"keyboard-accessible outlined sidebar arrow");
        }
        void ToggleTo(bool compact,bool keyboard = false)
        {
            var button = Toggle();
            if (keyboard)
            {
                button.Focus();
                w.KeyPressQwerty(PhysicalKey.Space,RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Space,RawInputModifiers.None);
            }
            else click(button);
            pump(motion ? 310 : 20);
            CheckMode(compact);
            require(Toggle() == button,"toggling keeps the original button");
        }

        CheckMode(false);
        var original = Visible<Border>().Single(b => b.Name == "PanLaunchLeft");
        var widths = new HashSet<double>();
        var rail = Rail();
        void Observe(object? sender,AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Visual.BoundsProperty && rail.Bounds.Width is > 72 and < 300) widths.Add(rail.Bounds.Width);
        }
        rail.PropertyChanged += Observe;
        ToggleTo(true);
        rail.PropertyChanged -= Observe;
        require(!motion || widths.Count > 0,"animated collapse has intermediate widths");
        require(!original.IsEffectivelyVisible && Visible<Grid>().Any(g => g.Name == "PanLaunchCompact"),
            "compact home swaps only the left controls");
        capture("sidebar-home");
        var context = (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w)!;
        require(LocalState.Load(context.Data).CollapsedSidebars.Contains("home"),
            "collapsed home sidebar is saved for the next launch");
        ToggleTo(false,keyboard:true);
        require(!LocalState.Load(context.Data).CollapsedSidebars.Contains("home"),
            "expanding the home sidebar clears its persisted state");
        require(original.IsEffectivelyVisible && original.Bounds.Width == 300,"keyboard restores the original login pane");
        if (motion)
        {
            click(Toggle());
            pump(55);
            ToggleTo(false,keyboard:true);
            require(original.IsEffectivelyVisible && original.Bounds.Width == 300 && Rail().Bounds.Width == 300,
                "reversing a collapse returns to full width");
        }

        w.OpenPage("settings");
        SettlePage();
        var language = Item("语言");
        ToggleTo(true);
        require(language == Item("语言") && ToolTip.GetTip(language) as string == "语言" &&
            !language.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible),"compact navigation uses the original icon and tooltip");
        capture("sidebar-settings");
        CheckReset();
        click(language);
        Wait(() => language.Classes.Contains("current") && Visible<TextBlock>().Any(t => t.Text == "区域格式"),"compact navigation opens language settings");
        SettlePage();
        CheckMode(true);
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w)!;
        var wardrobe = new SkinPages(ctx).Wardrobe();
        w.ShowDetail("皮肤衣柜",wardrobe);
        Wait(() => w.IsCurrentDetail(wardrobe,out bool changing) && !changing,"wardrobe mounted");
        SettlePage();
        ToggleTo(true);
        require(Item("皮肤").Classes.Contains("current") && ToolTip.GetTip(Item("披风")) as string == "披风",
            "wardrobe tabs stay accessible while collapsed");
        capture("sidebar-wardrobe");
        ToggleTo(false);
        w.Back();
        SettlePage();
        CheckMode(true);
        require(language == Item("语言") && language.Classes.Contains("current"),"Back restores the same compact sidebar");
        ToggleTo(false);
        click(Item("启动"));
        SettlePage();

        foreach (string page in new[] { "instances","instance","online-tasks" })
        {
            w.OpenPage(page);
            SettlePage();
            var split = Visible<MainWindow.SplitPage>().Single();
            var right = split.Right;
            void CheckTogglePosition(bool compact)
            {
                var button = Toggle();
                double x = button.TranslatePoint(default,Rail())!.Value.X;
                double space = Rail().Bounds.Width - button.Bounds.Width;
                double expected = compact ? space / 2 : page == "instances" ? 10 : space - 10;
                require(Math.Abs(x-expected) < 1,$"{page} toggle at {x}, expected {expected}");
            }
            CheckTogglePosition(false);
            if (page == "instances") capture("version-picker-expanded");
            ToggleTo(true);
            CheckTogglePosition(true);
            require(ReferenceEquals(right,split.Right) && right?.IsEffectivelyVisible == true,"right pane stays mounted on " + page);
            if (page == "instances")
            {
                Button Folder() => Visible<Button>().First(b => b.ContextMenu != null && b.Classes.Contains("side"));
                var first = Folder();
                require(ToolTip.GetTip(first) != null,"compact folder retains its name and path");
                w.KeyPressQwerty(PhysicalKey.F5,RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.F5,RawInputModifiers.None);
                pump(40);
                var refreshed = Folder();
                require(first != refreshed && !refreshed.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible) &&
                    refreshed.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(p => p.IsEffectivelyVisible),
                    "new folder rows inherit compact mode after refresh");
            }
            if (page == "instance") require(Item("概览").Classes.Contains("current"),"compact version tab remains selected");
            capture("sidebar-"+page);
            ToggleTo(false);
            CheckTogglePosition(false);
        }
        w.ShowHome();
        SettlePage();
        CheckMode(false);
    }
}
