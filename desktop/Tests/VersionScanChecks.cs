using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal static class VersionScanChecks
{
    private static void CheckWindow(Size frame, double scale, Action<bool,string> require)
    {
        var settings = new DesktopSettings { LaunchWidth = 1366, LaunchHeight = 768 };
        var instance = new InstanceSettings();
        GameOptions Read() => MainWindow.LaunchOptions(settings,instance,null,true,frame,scale);
        require(Read() is { Width: 854, Height: 480, FullScreen: false }, "WPF default resolution");
        settings.WindowMode = 1;
        require(Read() is { Width: 854, Height: 480, FullScreen: true }, "inherited fullscreen");
        settings.WindowMode = 2;
        require(Read() is { Width: 1366, Height: 768, FullScreen: false }, "global custom resolution");
        settings.WindowMode = 3;
        var match = Read();
        require(match.Width == Math.Round(frame.Width * scale) &&
            match.Height == Math.Round((frame.Height - 29.5) * scale) && !match.FullScreen,
            "launcher size uses the visible frame, display scale and WPF caption adjustment");
        instance.Width = 1440;
        instance.Height = 900;
        require(Read() is { Width: 1440, Height: 900 }, "legacy per-instance custom resolution");
        instance.WindowMode = 0;
        require(Read() == match, "explicit inheritance ignores stale instance dimensions");
        instance.WindowMode = 2;
        settings.WindowMode = 1;
        require(Read() is { Width: 1440, Height: 900, FullScreen: false }, "instance override of global fullscreen");
    }

    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture,
        Action<int> pump, Action<Button> click, Action<bool,string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        var sandbox = Path.GetRelativePath(AppContext.BaseDirectory, ctx.Data);
        if (!sandbox.StartsWith("isolated-",StringComparison.Ordinal) || sandbox != Path.GetFileName(sandbox))
            throw new InvalidOperationException("Version scans require an isolated layout test host.");
        var frame = (Border)typeof(MainWindow).GetField("frame",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        CheckWindow(frame.Bounds.Size,scale,require);
        var root = Directory.CreateDirectory(Path.Combine(ctx.Data,"scan-" + Guid.NewGuid().ToString("N")));
        var s = ctx.Settings;
        var saved = (s.Root, s.Folders, s.Version, s.Instances);
        string Write(string id, string data)
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName,"versions",id));
            var path = Path.Combine(folder.FullName,id + ".json");
            File.WriteAllText(path,data);
            return path;
        }
        IEnumerable<T> Visible<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        void Wait(Func<bool> ready, string message)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.ElapsedMilliseconds < 4500) pump(10);
            require(ready(), $"Version scan at {scale}x: {message}");
        }
        void Settle() => pump(motion ? 630 : 30);
        void Click(string label) => click(Visible<Button>().First(b =>
            (AutomationProperties.GetName(b) ?? b.Content as string) == label));
        try
        {
            var index = new GameEngine.InstalledVersions();
            var engine = new GameEngine(root.FullName);
            var parent = Write("base","""{"id":"1.20.1","type":"release"}""");
            Write("loader","""{"inheritsFrom":"base","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"}]}""");
            Write("pack","""{"inheritsFrom":"loader"}""");
            var initial = index.Scan(root.FullName,false,default);
            require(initial.Single(x => x.Id == "pack") is { Minecraft: "1.20.1", Loader: "Fabric" }
                && engine.Describe("pack") == ("1.20.1","Fabric"), "inherited metadata");
            require(ReferenceEquals(initial,index.Scan(root.FullName,false,default)), "identical scan should reuse snapshot");
            Write("base","""{"id":"1.21","type":"release"}""");
            var changed = index.Scan(root.FullName,false,default);
            require(changed.Single(x => x.Id == "pack").Minecraft == "1.21", "inherited metadata was stale");
            var written = File.GetLastWriteTimeUtc(parent);
            Write("base","""{"id":"1.22","type":"release"}""");
            File.SetLastWriteTimeUtc(parent,written);
            require(index.Scan(root.FullName,true,default).Single(x => x.Id == "pack").Minecraft == "1.22",
                "manual refresh must bypass stamps");
            File.Delete(parent);
            require(!engine.IsInstalled("base") && !engine.IsInstalled("../pack") &&
                index.Scan(root.FullName,false,default).Count == 2, "deleted or invalid version");
            Write("loader","{");
            require(index.Scan(root.FullName,false,default).Single(x => x.Id == "loader").Error != null,
                "malformed metadata missing from invalid group");
            Write("loader","""{"id":"1.20.1","mainClass":"fixture.Main"}""");
            for (int i = 0; i < 118; i++) Write($"demo-{i:D3}", """{"inheritsFrom":"loader"}""");
            require(!index.Scan(root.FullName,false,default).Any(x => x.Invalid), "mainClass inherited from parent");
            s.Root = root.FullName;
            s.Version = "pack";
            s.Folders = [s.Root];
            s.Instances = [];
            ItemsControl? List() => Visible<ItemsControl>().FirstOrDefault(x => x.Name == "VersionRows");
            Click("版本选择");
            Wait(() => List()?.ItemCount == 120, "mounting the full list");
            Settle();
            var rows = List()!;
            var count = rows.GetVisualDescendants().OfType<TextBlock>().Count(x => x.Text == "Minecraft 1.20.1");
            require(count is > 0 and < 40, $"unbounded version rows: {count}");
            capture("version-list");
            var viewer = rows.GetVisualAncestors().OfType<ScrollViewer>().First();
            var last = engine.Installed().Last();
            viewer.Offset = new Vector(0,viewer.Extent.Height);
            Wait(() => viewer.Offset.Y > 0 && viewer.Offset.Y + viewer.Viewport.Height >= viewer.Extent.Height - 1 &&
                Visible<TextBlock>().Any(t => t.Text == last), "last version");
            Write("new","""{"id":"1.20.1","mainClass":"fixture.Main"}""");
            Write("broken","""{"id":"1.20.1"}""");
            require(index.Scan(root.FullName,false,default).Single(x => x.Id == "broken").Invalid,
                "missing mainClass should prevent selection");
            w.KeyPressQwerty(PhysicalKey.F5,RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.F5,RawInputModifiers.None);
            Wait(() => List()?.ItemCount == 121, "F5 did not refresh the current folder");
            Settle();
            Click("返回");
            Wait(() => Visible<TextBlock>().Any(t => t.Text == "启动游戏"), "return from versions");
            Settle();
            Click("版本选择");
            Wait(() => List()?.ItemCount == 121, "reopening the same folder");
            Settle();
            var first = List()!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Minecraft 1.20.1");
            var at = first.TranslatePoint(new Point(12,4),w)!.Value;
            w.MouseMove(at);
            pump(240);
            var group = first.GetVisualAncestors().OfType<Grid>().First(g => g.Name == "VersionRow");
            var back = group.Children.OfType<Border>().Single(b => b.Name == "RectBack");
            var tools = group.Children.OfType<StackPanel>().Single(b => b.Name == "ButtonStack");
            var buttons = tools.Children.OfType<Button>().ToArray();
            var palette = Application.Current!.Resources;
            require(group.Height == 42 && back.Bounds.Width == group.Bounds.Width && back.Opacity > .99 &&
                back.CornerRadius.TopLeft == 6 && Math.Abs(back.BorderThickness.Left * scale - 1) < .01 &&
                Equals(back.BorderBrush,palette["ColorBrush6"]) && Equals(back.Background,palette["ColorBrushBg1"]),
                "the version highlight must span the body and all actions");
            require(buttons.Select(AutomationProperties.GetName).SequenceEqual(new[] { "收藏", "删除版本", "版本设置" }) &&
                tools.IsHitTestVisible && tools.Opacity > .99 && buttons.All(b => b.Width == 25 && b.Height == 25 &&
                    b.Content is Avalonia.Controls.Shapes.Path glyph && Equals(glyph.Fill,palette["ColorBrush4"])),
                "unexpected valid-version actions or colors");
            require(Equals(first.Foreground,palette["ColorBrush1"]), "hover changed the version description color");
            capture("version-row-hover");
            var remove = buttons.Single(b => AutomationProperties.GetName(b) == "删除版本");
            w.MouseMove(remove.TranslatePoint(new Point(12,12),w)!.Value);
            pump(160);
            require(back.Opacity > .99 && tools.Opacity > .99 &&
                remove.Content is Avalonia.Controls.Shapes.Path active && Equals(active.Fill,palette["ColorBrush2"]),
                "version highlight split or faded when pointing at the delete icon");
            click(remove);
            Wait(() => Visible<Button>().Any(b => b.Content as string == "取消"), "archive must ask first");
            Click("取消");
            Settle();
            require(engine.Installed().Count() == 122 && s.Version == "pack", "cancel changed selection or files");
            var removeTarget = first.GetVisualAncestors().OfType<Button>().First()
                .GetVisualDescendants().OfType<TextBlock>().First(t => t.FontSize == 14).Text!;
            require(removeTarget != s.Version, "archive test must target an unselected version");
            click(remove);
            Wait(() => Visible<Button>().Any(b => b.Content as string == "确定"), "archive confirmation");
            Click("确定");
            Wait(() => List()?.ItemCount == 120, "archived row did not leave the active list");
            Settle();
            var archive = Directory.GetDirectories(Path.Combine(s.Root,".jimmcl-removed")).Single();
            require(s.Version == "pack" && !engine.IsInstalled(removeTarget) &&
                File.Exists(Path.Combine(archive,removeTarget+".json")), "archiving lost a file or changed the active version");
            first = List()!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Minecraft 1.20.1");
            at = first.TranslatePoint(new Point(12,4),w)!.Value;
            w.MouseMove(at);
            w.MouseDown(at,MouseButton.Right);
            w.MouseUp(at,MouseButton.Right);
            Wait(() => Visible<TextBlock>().Any(t => t.Text == "概览"), "right-click did not open settings");
            Settle();
        }
        finally
        {
            (s.Root, s.Folders, s.Version, s.Instances) = saved;
            ctx.Save();
            w.ShowHome();
            Wait(() => Visible<TextBlock>().Any(t => t.Text == "启动游戏"), "restore home");
            Settle();
            root.Delete(true);
        }
    }
}
