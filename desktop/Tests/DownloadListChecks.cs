using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal static class DownloadListChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture,
        Action<int> pump, Action<Button> click, Action<bool,string> require)
    {
        // Supply the whole manifest in memory. No component card is opened
        // and none of the save, wiki, download or install commands are used.
        const int count = 720;
        var epoch = new DateTimeOffset(2020,1,1,12,0,0,TimeSpan.Zero);
        var versions = Enumerable.Range(1,count).Select(i => new GameVersion($"1.20.{i}", "release")
            { ReleaseTime = epoch.AddHours(i) }).ToList();
        versions.Add(new GameVersion("20w06a", "snapshot") { ReleaseTime = epoch.AddHours(count+1) });
        versions.Add(new GameVersion("20w14infinite", "special") { ReleaseTime = epoch.AddMonths(3) });
        versions.Add(new GameVersion("b1.8", "old_beta") { ReleaseTime = epoch.AddYears(-9) });
        int reads = 0;
        var host = w.DownloadVersionPage(_ =>
        {
            reads++;
            return Task.FromResult<IReadOnlyList<GameVersion>>(versions);
        });
        IEnumerable<T> Visible<T>() where T : Control => host.GetVisualDescendants().OfType<T>()
            .Where(c => c.IsEffectivelyVisible);
        bool Has(string text) => Visible<TextBlock>().Any(t => t.Text == text);
        void Wait(Func<bool> ready, string message)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 4500) pump(10);
            require(ready(), $"Download list at {scale}x: {message}");
        }
        void Settle() => pump(motion ? 660 : 35);
        Button Header(string text) => Visible<Button>().Single(b => AutomationProperties.GetName(b) == text);
        w.ShowDetail("原版游戏",host);
        Wait(() => Has("最新版本") && Has("正式版"), "catalog mount");
        Settle();
        require(Has("预览版") && Has("愚人节版") && Has("远古版") && Has("1.20.720") && Has("20w06a") &&
            !Visible<ItemsControl>().Any(c => c.Name == "DownloadRows"), "pinned versions or initial fold state");
        var viewer = Visible<ScrollViewer>().Single();
        var toggle = Header("正式版");
        var card = toggle.GetVisualAncestors().OfType<MyCard>().First();
        click(toggle);
        Wait(() => card.IsExpanded && viewer.Extent.Height > count*42, "full release extent");
        Settle();
        var list = Visible<ItemsControl>().Single(c => c.Name == "DownloadRows");
        IEnumerable<TextBlock> Titles() => list.GetVisualDescendants().OfType<TextBlock>().Where(t => t.FontSize == 14);
        require(list.ItemCount == count && Math.Abs(list.Bounds.Height-count*42) < .1 &&
            Titles().Count() is > 0 and < 40, "must realize only visible release rows");
        var title = Titles().Single(t => t.Text == "1.20.720");
        var row = title.GetVisualAncestors().OfType<Grid>().First(g => g.Children.OfType<Button>().Any());
        Button[] Actions() => row.GetVisualDescendants().OfType<Button>().Where(b => b.Width == 25).ToArray();
        require(Actions().Length == 0, "hidden tool buttons should not be created eagerly");
        w.MouseMove(title.TranslatePoint(new Point(5,6),w)!.Value);
        pump(200);
        require(Actions().Select(b => ToolTip.GetTip(b) as string)
            .SequenceEqual(new[] { "另存为", "更新日志", "下载服务端" }) && Actions().All(b => b.IsTabStop),
            "hover toolbar order or keyboard access");
        capture("download-list-hover");
        w.MouseMove(new Point(80,95));
        Wait(() => Actions().All(b => !b.IsTabStop), "hidden actions should not intercept Tab");
        row.Children.OfType<Button>().Single().Focus();
        Wait(() => Actions().All(b => b.IsTabStop), "keyboard focus must restore actions");
        toggle.Focus();
        Wait(() => Actions().All(b => !b.IsTabStop), "focus left the row");
        viewer.Offset = new Vector(0,viewer.Extent.Height);
        Wait(() => Titles().Any(t => t.Text == "1.20.1"), "last item unreachable");
        pump(60);
        var last = Titles().Single(t => t.Text == "1.20.1");
        double lastY = last.TranslatePoint(default,viewer)!.Value.Y;
        require(lastY >= 0 && lastY + last.Bounds.Height <= viewer.Viewport.Height && Titles().Count() < 40,
            "last item clipped, or scrolling retained all previous rows");
        capture("download-list-end");
        viewer.Offset = default;
        Wait(() => Titles().Any(t => t.Text == "1.20.720"), "scrolling back to first entry");
        click(toggle);
        Wait(() => !card.IsExpanded && !list.IsEffectivelyVisible && card.Bounds.Height < 41, "collapse release list");
        click(toggle);
        Wait(() => card.IsExpanded && list.IsEffectivelyVisible && Titles().Any(), "expand for a second time");
        Settle();
        require(Visible<ItemsControl>().Count(c => c.Name == "DownloadRows") == 1 && list.ItemCount == count,
            "re-expansion duplicated the release list");
        click(toggle);
        Wait(() => !list.IsEffectivelyVisible, "collapse before switching group");
        pump(45);
        click(Header("愚人节版"));
        Wait(() => Has("20w14∞"), "April Fools display name");
        Settle();
        click(Visible<TextBlock>().Single(t => t.Text == "20w14∞").GetVisualAncestors().OfType<Button>().First());
        Wait(() => Visible<TextBox>().Any(t => t.Text == "20w14infinite"), "selection must keep the manifest ID");
        pump(motion ? 370 : 24);
        click(Visible<Button>().First(b => ToolTip.GetTip(b) as string == "返回"));
        Wait(() => Has("20w14∞") && !Visible<TextBox>().Any(), "return to the previous group");
        require(reads == 1,"returning to the list reloaded its manifest");
        w.Back();
        Wait(() => !host.IsAttachedToVisualTree(), "return to launcher");
        Settle();
    }
}
