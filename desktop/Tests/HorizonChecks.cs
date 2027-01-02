using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Clients;

internal static class HorizonChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        // Exercise the actual catalog and selection UI without loading a manifest,
        // opening the resources consent flow, or requesting any package.
        var sideIcon = typeof(MainWindow).GetMethod("SideIcon", BindingFlags.NonPublic | BindingFlags.Instance)!
            .CreateDelegate<Func<string, Control>>(w);
        var horizon = (PathIcon)sideIcon("horizon");
        var version = (PathIcon)w.VersionIcon("Horizon",23);
        var home = (PathIcon)w.VersionIcon("Horizon");
        var horizonMod = (PathIcon)sideIcon("horizon-mod");
        var modIcon = (PathIcon)sideIcon("browse");
        require(horizon.Width == 20 && version.Width == 23 && home.Width == 32 &&
            horizon.Data is { } logo && version.Data == logo && home.Data == logo &&
            logo.FillContains(new Point(12,1)) && !logo.FillContains(new Point(1,1)) &&
            logo.FillContains(new Point(6,6)) && logo.FillContains(new Point(18,18)) &&
            logo.FillContains(new Point(12,13)) && logo.FillContains(new Point(12,9)) &&
            !logo.FillContains(new Point(12,5)) && !logo.FillContains(new Point(12,11.25)) &&
            !logo.FillContains(new Point(12,18)),
            "Horizon uses the same open rounded frame, H and rising sun on download, version and home surfaces");
        require(w.VersionIcon(Path.Combine(AppContext.BaseDirectory,"Images","Icons","Horizon.png")) is Image { Source: not null },
            "An absolute custom icon path still displays its original bitmap even when named Horizon.png");
        require(horizonMod.Data is { } puzzle && modIcon.Data is { } outline &&
            puzzle.Bounds == outline.Bounds && !puzzle.FillContains(new Point(564,440)) &&
            !puzzle.FillContains(new Point(564,609)) && puzzle.FillContains(new Point(480,440)) &&
            puzzle.FillContains(new Point(564,544)) && !outline.FillContains(new Point(564,544)),
            "Horizon Mod preserves the hollow Mod outline and adds a small H");
        PathIcon[] glyphs = [horizon,version,horizonMod,modIcon];
        var row = new StackPanel();
        foreach (var glyph in glyphs) row.Children.Add(glyph);
        var parent = new Button { Content = row, Foreground = Brushes.DimGray };
        require(glyphs.All(glyph => glyph.Foreground == parent.Foreground), "Sidebar glyphs inherit the resting ink");
        parent.Foreground = Brushes.DodgerBlue;
        require(glyphs.All(glyph => glyph.Foreground == parent.Foreground), "Sidebar glyphs follow the selected ink");

        const string chosen = "Nightly 2026-12-24 · ee172b7";
        HorizonRelease[] releases =
        [
            new("latest", "Nightly 2026-12-25", "26.4.1", "", "", "", 1048576, false, false, "", true),
            new("older", chosen, "26.4.1", "", "", "", 1048576, false, false, "", true),
            new("cached", "Nightly 2026-12-10", "26.3", "", "", new string('0', 64), 1024, false, true, "", true),
            new("unsupported", "Other platform", "26.2", "", "", "", 0, false, false, "", false)
        ];
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        var view = new HorizonPage(ctx).Build(0, releases);
        // The WPF reference has 648 DIP of right pane at the default width.
        view.Width = 648;
        view.HorizontalAlignment = HorizontalAlignment.Right;
        var opened = w.SwitchPage(view, false, () => { });
        Wait(() => opened.IsCompletedSuccessfully, "catalog mounted");
        pump(motion ? 600 : 24);
        require(Shown<MyCard>().Count() == 2 && !Shown<MyLoading>().Any(), "Horizon catalog groups and loading state");
        require(!Named("Other platform").IsEffectivelyEnabled, "Horizon platform guard");
        require(Math.Abs(Named(chosen).Bounds.Height - 46) < 1, "Horizon catalog row height");
        capture("horizon-catalog");
        var entry = Named(chosen);
        require(entry.GetVisualDescendants().OfType<PathIcon>().Any(icon => icon.Data == horizon.Data && icon.Width == 31),
            "Horizon catalog rows use the vector mark");
        var highlight = ((Grid)entry.Content!).Children.OfType<Border>().Single();
        var hoverSamples = new HashSet<double>();
        highlight.PropertyChanged += (_, change) =>
        {
            if (change.Property == Visual.OpacityProperty && highlight.Opacity is > 0 and < 1)
                hoverSamples.Add(highlight.Opacity);
        };
        w.MouseMove(entry.TranslatePoint(new Point(entry.Bounds.Width / 2, 23), w)!.Value);
        pump(motion ? 250 : 24);
        require(highlight.Opacity == 1 && (motion ? hoverSamples.Count >= 2 : hoverSamples.Count == 0),
            "Horizon row hover animation and no-motion fallback");
        capture("horizon-hover");

        // The headless mouse helper may process an entire transition before
        // returning. Observe the actual stage from the moment it is attached.
        var catalog = Named(chosen).GetVisualAncestors().OfType<ScrollViewer>().First();
        var host = (Grid)catalog.Parent!;
        var fades = new HashSet<double>();
        var offsets = new HashSet<double>();
        void Mounted(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems?[0] is not Grid pane) return;
            pane.PropertyChanged += (_, change) =>
            {
                if (change.Property != Visual.OpacityProperty || pane.Opacity is <= 0 or >= 1) return;
                fades.Add(pane.Opacity);
                if (pane.RenderTransform is TranslateTransform shift) offsets.Add(shift.X);
                if (pane.Opacity > .4) capture("horizon-enter");
            };
        }
        host.Children.CollectionChanged += Mounted;
        click(Named(chosen));
        pump(8);
        host.Children.CollectionChanged -= Mounted;
        var start = Named("开始下载");
        var stage = (Grid)start.Parent!;
        Wait(() => stage.IsHitTestVisible && stage.Opacity == 1, "selection entered");
        require(motion ? fades.Count >= 2 && offsets.Count >= 2 : fades.Count == 0,
            $"Horizon selection transition at {scale}x: {fades.Count} intermediate opacities, {offsets.Count} offsets");
        w.MouseMove(new Point(60, 110));
        pump(motion ? 300 : 24);
        var name = Shown<TextBox>().Single();
        require(name.Text == "Horizon 26.4.1" && name.MaxLength == 70 && start.IsEffectivelyEnabled,
            "Horizon selection suggested name and action");
        var cards = Shown<MyCard>().OrderBy(c => c.TranslatePoint(default,view)!.Value.Y).ToArray();
        require(cards.Length == 3, "Horizon name / Minecraft / Horizon card count");
        require(Shown<PathIcon>().Where(icon => icon.Data == horizon.Data).Select(icon => icon.Width)
            .Order().SequenceEqual(new double[] { 18, 32 }), "Horizon selection header and build row use the vector mark");
        CheckRect(cards[0], 25, 25, 598, 62);
        CheckRect(name, 118, 41, 489, 30);
        CheckRect(cards[1], 25, 114, 598, 40);
        CheckRect(cards[2], 25, 166, 598, 40);
        CheckRect(start, (view.Bounds.Width - 136) / 2, view.Bounds.Height - 62, 136, 42);
        require(Shown<PathIcon>().Count(icon => icon.RenderTransform is RotateTransform { Angle: 270 }) == 2,
            "Horizon collapsed direction indicators");
        capture("horizon-options");

        click(Named("Minecraft"));
        pump(motion ? 390 : 24);
        require(Shown<Button>().Count(b => AutomationProperties.GetName(b) == "26.4.1") == 1 &&
            !Shown<Button>().Any(b => AutomationProperties.GetName(b) == "26.2"), "Horizon groups installable releases by game");
        capture("horizon-games");
        click(Named("26.3"));
        pump(motion ? 390 : 24);
        require(name.Text == "Horizon 26.3" && Named("从本地安装") == start, "Horizon cache selection");
        name.Text = " ";
        pump(24);
        require(!start.IsEffectivelyEnabled && Shown<TextBlock>().Any(t => t.Text == "请输入实例名称"),
            "Horizon blank name cannot be submitted");
        name.Text = "Local fixture";
        pump(24); // The validation hint disappears and moves both cards.
        click(Named("Minecraft"));
        pump(motion ? 390 : 24);
        click(Named("26.4.1"));
        pump(motion ? 390 : 24);
        require(name.Text == "Local fixture" && Named("开始下载").IsEffectivelyEnabled &&
            Shown<TextBlock>().Any(t => t.Text == chosen), "Horizon preserves edited name and original nightly");
        click(Named("Horizon"));
        Wait(() => !stage.IsAttachedToVisualTree(), "Horizon row returns to release list");
        pump(24);
        click(Named(chosen));
        pump(motion ? 520 : 24);
        require(Shown<TextBox>().Single().Text == "Horizon 26.4.1", "Horizon selection reset after return");
        click(Named("返回"));
        pump(motion ? 400 : 24);
        require(Shown<MyCard>().Count() == 2 && Named(chosen).IsEffectivelyEnabled,
            "Horizon top arrow returns to release list");
        CheckModCatalog();
        w.ShowHome();
        Wait(() => !view.IsAttachedToVisualTree(), "home restored");
        pump(motion ? 630 : 24);

        IEnumerable<T> Shown<T>() where T : Control =>
            view.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        Button Named(string value) => Shown<Button>().Single(b => AutomationProperties.GetName(b) == value);
        void CheckModCatalog()
        {
            var projects = Enumerable.Range(1, 41).Select(i => new HorizonModProject
            {
                Id = $"local-project-{i:D2}", Name = $"Fixture {i:D2}", Summary = "Local catalog",
                Categories = { "utility" }, Downloads = 100 - i, Authors = { "Author" },
                Versions = { new HorizonModVersion { Version = "1.0", Published = "2026-12-01", Game = "26.3" } }
            }).ToList();
            view = new HorizonPage(ctx).Build(1, initialMods: projects);
            view.Width = 648;
            view.HorizontalAlignment = HorizontalAlignment.Right;
            var mounted = w.SwitchPage(view, false, () => { });
            Wait(() => mounted.IsCompletedSuccessfully, "Mod catalog mounted");
            pump(motion ? 530 : 24);
            bool Has(string text) => Shown<TextBlock>().Any(t => t.Text == text);
            require(Has("搜索 Horizion Mod") && Has("Fixture 01") && !Has("Fixture 41"), "Horizon Mod page size");
            var filter = Shown<TextBox>().Single();
            CheckRect(Shown<MyCard>().First(), 25, 25, 598, 176);
            capture("horizon-mods");
            var list = filter.GetVisualAncestors().OfType<ScrollViewer>().First();
            list.ScrollToEnd();
            pump(motion ? 460 : 24);
            click(Named("下一页"));
            pump(motion ? 280 : 24);
            require(Has("Fixture 41") && !Has("Fixture 01") && !Named("下一页").IsEffectivelyEnabled,
                "Horizon Mod second page and forward guard");
            click(Named("首页"));
            pump(motion ? 280 : 24);
            require(Has("Fixture 01") && !Named("上一页").IsEffectivelyEnabled, "Horizon Mod first-page shortcut");
            filter.Text = "Fixture 07";
            pump(24);
            require(Has("Fixture 01"), "Horizon Mod waits for explicit search");
            click(Shown<Button>().Single(button => button.Content as string == "搜索"));
            pump(motion ? 360 : 24);
            require(Has("Fixture 07") && !Has("Fixture 01"), "Horizon Mod search result");
            var project = Shown<TextBlock>().Single(t => t.Text == "Fixture 07");
            click(project.GetVisualAncestors().OfType<Button>().First());
            Wait(() => !view.IsEffectivelyVisible || !view.IsAttachedToVisualTree(), "Mod detail navigation");
            pump(motion ? 550 : 24);
            var buttons = w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
            require(buttons.Any(b => b.Content as string == "打开主页" && !b.IsEffectivelyEnabled) &&
                buttons.Any(b => b.Content as string == "安装") &&
                !buttons.Any(b => b.Content as string is "切换实例" or "打开项目页面"), "Horizon Mod detail actions");
            capture("horizon-mod-detail");
            w.Back();
            Wait(() => view.IsAttachedToVisualTree() && view.IsEffectivelyVisible, "Mod list restored");
            pump(motion ? 540 : 24);
            require(filter.Text == "Fixture 07" && Has("Fixture 07") && !Has("Fixture 01"),
                "Horizon Mod details preserve search results");
        }
        void Wait(Func<bool> ready, string label)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 3500) pump(8);
            require(ready(), $"Horizon {scale}x {label}");
        }
        void CheckRect(Control control, double x, double y, double width, double height)
        {
            var position = control.TranslatePoint(default, view)!.Value;
            require(Math.Abs(position.X - x) <= 1 && Math.Abs(position.Y - y) <= 1 &&
                Math.Abs(control.Bounds.Width - width) <= 1 && Math.Abs(control.Bounds.Height - height) <= 1,
                $"Horizon {scale}x {control.GetType().Name} expected ({x}, {y}, {width}, {height}), got {position} {control.Bounds.Size}");
        }
    }
}
