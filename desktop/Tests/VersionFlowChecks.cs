using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;

internal static class VersionFlowChecks
{
    // Exercise the real sidebar and pane host with offline fixtures. No
    // component catalog is fetched, and neither export nor modification is submitted.
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool, string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        string sandbox = Path.GetRelativePath(AppContext.BaseDirectory, ctx.Data);
        string local = Path.GetRelativePath(ctx.Data, ctx.Root);
        if (!sandbox.StartsWith("isolated-", StringComparison.Ordinal) || sandbox != Path.GetFileName(sandbox) ||
            Path.IsPathRooted(local) || local.StartsWith("..", StringComparison.Ordinal))
            throw new InvalidOperationException("Version checks require the isolated layout test profile.");

        const string id = "1.20.1";
        string previous = ctx.Version;
        string root = ResourceFiles.Resolve(ctx.Root, "versions/" + id);
        string consent = ResourceFiles.Resolve(ctx.Data, "resources-consent.v1");
        bool hadConsent = File.Exists(consent);
        if (Directory.Exists(root) || ctx.Settings.Instances.ContainsKey(root))
            throw new InvalidOperationException("Version checks require a fresh 1.20.1 fixture.");
        IEnumerable<T> Visible<T>(Control parent) where T : Control =>
            parent.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        static string? Label(Button b) => AutomationProperties.GetName(b) ?? b.Content as string;
        bool Has(string label) => Visible<TextBlock>(w).Any(t => t.Text == label);
        void Wait(Func<bool> ready, string message)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 4500) pump(10);
            require(ready(), $"Version flow at {scale}x: {message}");
        }
        void Settle()
        {
            // The common click helper parks at the position of the undo
            // button. Keep hover shadows and its tooltip out of rest frames.
            w.MouseMove(new Point(w.Width / 2, 32));
            pump(motion ? 680 : 32);
        }

        Directory.CreateDirectory(root);
        try
        {
            // Non-executable archive metadata only. The mod manager gets real
            // files to scan, but the profile itself remains vanilla and offline.
            const string metadata = """{"id":"1.20.1","type":"release","libraries":[]}""";
            string descriptor = Path.Combine(root, id + ".json");
            File.WriteAllText(descriptor, metadata);
            Directory.CreateDirectory(Path.Combine(root, "mods"));
            using (var archive = ZipFile.Open(Path.Combine(root, "mods", "example-1.0.jar"), ZipArchiveMode.Create))
            using (var file = new StreamWriter(archive.CreateEntry("fabric.mod.json").Open()))
                file.Write("""{"id":"example","name":"Example Mod","version":"1.0","description":"本地测试样例"}""");
            if (!hadConsent) File.WriteAllBytes(consent, [1]);
            ctx.Settings.Version = id;
            ctx.For(id).Isolate = true;
            require(ctx.Instance == root && ctx.Describe(id) == (id, ""), "version flow must remain vanilla");
            click(Visible<Button>(w).Single(b => Label(b) == "版本设置"));
            Wait(() => Has("概览") && Has("高级管理"), "overview");
            Settle();
            var left = Visible<ScrollViewer>(w).Single(s => s.Name == "PanVersionLeft");
            var right = Visible<Grid>(w).Single(s => s.Name == "PanVersionRight");
            void Switch(string name, Func<bool> ready)
            {
                var tab = Visible<Button>(left).Single(b => Label(b) == name);
                click(tab);
                Wait(() => right.IsHitTestVisible && right.Children.Count == 1 && ready(), name);
                Settle();
                require(left.IsEffectivelyVisible && left.IsAttachedToVisualTree() && tab.Classes.Contains("current") &&
                    right.IsAttachedToVisualTree() && left.Bounds.Width > 100 &&
                    right.TranslatePoint(default, w)!.Value.X >= left.TranslatePoint(default, w)!.Value.X + left.Bounds.Width - 1,
                    $"{name} no longer uses the selected version sidebar");
            }
            Switch("Mod 管理", () => Visible<LocalModRow>(right).Count() == 1 && Has("Example Mod"));
            require(Has("全部 (1)") && Has("打开文件夹") && !Visible<CheckBox>(right).Any(), "mod page controls");
            ItemsControl ModList() => Visible<ItemsControl>(right).Single(c => c.Name == "PanList");
            var initialList = ModList();
            var initialItems = initialList.ItemsSource;
            capture("version-mods");

            Switch("导出", () => Visible<Button>(right).Any(b => Label(b) == "开始导出"));
            require(!Visible<CheckBox>(right).Any(c => AutomationProperties.GetName(c) == "Mod"),
                "vanilla export must not offer a loader-only section");
            capture("version-export");
            Switch("Mod 管理", () => Has("Example Mod"));
            require(ReferenceEquals(initialList, ModList()) && ReferenceEquals(initialItems, ModList().ItemsSource),
                "unchanged mod list rebuilt on tab return");

            Switch("修改", () => Visible<Button>(right).Any(b => Label(b) == "开始修改"));
            var edit = Visible<TextBox>(right).Single();
            var apply = Visible<Button>(right).Single(b => Label(b) == "开始修改");
            Button? Restore() => Visible<Button>(right).SingleOrDefault(b => b.Name == "BtnOriginalNameRestore");
            require(edit.Text == id && !apply.IsEnabled && Restore() == null &&
                !Visible<TextBlock>(right).Any(t => t.Text?.Contains("-custom", StringComparison.Ordinal) == true),
                "vanilla modify should use the unmodified source name and a disabled action");
            require(!Visible<Button>(right).Any(b => Label(b) is "返回" or "开始下载" || ToolTip.GetTip(b) as string == "返回") &&
                Visible<Button>(w).Count(b => Label(b) == "返回") == 1, "unexpected inner back or install button");
            capture("version-modify");
            edit.Text = "本地测试版本";
            Wait(() => apply.IsEnabled && Restore() != null, "rename should enable modification and expose undo");
            Settle();
            require(Visible<TextBlock>(right).Any(t => t.Text?.StartsWith("原名") == true && t.Text.EndsWith(id)),
                "missing original name below the editor");
            capture("version-modify-renamed");
            click(Restore()!);
            Wait(() => edit.Text == id && !apply.IsEnabled && Restore() == null, "undo must restore the disabled action");
            Settle();
            require(File.ReadAllText(descriptor) == metadata &&
                !Directory.Exists(Path.Combine(ctx.Root, "versions", "本地测试版本")), "editing changed local files");
            capture("version-modify-restored");

            // The version picker reuses the download page. Supply every source
            // policy with a synthetic manifest and never submit a modification.
            var manifests = (JsonObject?[])typeof(GameEngine).GetField("cachedManifests",
                BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var saved = manifests.ToArray();
            try
            {
                Array.Fill(manifests, JsonNode.Parse("""
                    {"versions":[{"id":"1.21.1","type":"release","releaseTime":"2024-08-08T00:00:00Z"},
                                 {"id":"1.20.1","type":"release","releaseTime":"2023-06-12T00:00:00Z"}]}
                    """)!.AsObject());
                Button Minecraft() => Visible<Button>(right).Single(b => Label(b) == "Minecraft");
                require(Visible<Image>(Minecraft()).Any() && Visible<TextBlock>(Minecraft()).Any(t => t.Text == id),
                    "missing Minecraft icon or selected version");
                edit.Text = "保留名称";
                Settle();
                click(Minecraft());
                Wait(() => Has("最新版本") && Has("1.21.1"), "open Minecraft version list");
                Settle();
                capture("version-modify-picker");
                click(Visible<TextBlock>(right).First(t => t.Text == "1.21.1").GetVisualAncestors().OfType<Button>().First());
                Wait(() => Visible<TextBox>(right).Any(t => t.Text == "保留名称") &&
                    Visible<Button>(right).Any(b => Label(b) == "开始修改" && b.IsEnabled), "new Minecraft selection");
                Settle();
                var mcCard = Minecraft().GetVisualAncestors().OfType<MyCard>().First();
                require(Visible<TextBlock>(mcCard).Any(t => t.Text == "1.21.1"), "new game not compared");
                capture("version-modify-selected");
                click(Visible<Button>(mcCard).Single(b => b.Name == "BtnComponentRestore"));
                Wait(() => !mcCard.IsAttachedToVisualTree() && Restore() != null, "restore original Minecraft");
                Settle();
                click(Restore()!);
                Wait(() => Visible<Button>(right).Any(b => Label(b) == "开始修改" && !b.IsEnabled),
                    "restoring the original name and version did not clear the changes");
                require(File.ReadAllText(descriptor) == metadata, "version preview wrote instance files");
            }
            finally { saved.CopyTo(manifests, 0); }

            Switch("概览", () => Has("高级管理"));
            File.WriteAllText(descriptor, """{"id":"1.20.1","type":"release","inheritsFrom":"26.3","libraries":[{"name":"net.fabricmc:fabric-loader:0.20.1"}]}""");
            using (var jar = ZipFile.Open(Path.Combine(root, "mods", "fabric-api-0.170.1.jar"), ZipArchiveMode.Create))
            using (var file = new StreamWriter(jar.CreateEntry("fabric.mod.json").Open()))
                file.Write("""{"id":"fabric-api","name":"Fabric API","version":"0.170.1"}""");
            Switch("Mod 管理", () => Has("全部 (2)") && Has("Fabric API"));
            require(!ReferenceEquals(initialItems, ModList().ItemsSource),
                "new jar was missing after a background directory change");
            // A second active copy must not block the editor or take precedence based on its filename.
            string older = Path.Combine(root, "mods", "z-fabric-api-older.jar");
            using (var jar = ZipFile.Open(older, ZipArchiveMode.Create))
            using (var file = new StreamWriter(jar.CreateEntry("fabric.mod.json").Open()))
                file.Write("""{"id":"fabric-api","name":"Fabric API","version":"0.99.2+26.3"}""");
            Switch("修改", () => Has("0.20.1") && Has("0.170.1"));
            require(!Has("0.99.2+26.3") && File.Exists(older), "the editor selects the latest API and preserves the other copy");
            apply = Visible<Button>(right).Single(b => Label(b) == "开始修改");
            require(!apply.IsEnabled, "existing local Fabric profile should be unchanged");
            require(Visible<TextBlock>(right).Count(t => t.Text == "与 Fabric 不兼容" &&
                t.Foreground is ISolidColorBrush { Color.R: 168 }) == 5, "blocked component colors");
            capture("version-fabric");
            var fabric = Visible<Button>(right).Single(b => Label(b) == "Fabric")
                .GetVisualAncestors().OfType<MyCard>().First();
            require(Visible<PathIcon>(fabric).Any(p => p.RenderTransform is RotateTransform { Angle: 270 }) &&
                fabric.ClearButton?.Background is ISolidColorBrush { Color.A: 0 }, "loader arrow or clear background");
            click(fabric.ClearButton!);
            Wait(() => apply.IsEnabled && Has("移除"), "loader removal comparison");
            Settle();
            capture("version-fabric-compare");
            click(Visible<Button>(fabric).Single(b => b.Name == "BtnComponentRestore"));
            Wait(() => Has("0.20.1") && Has("0.170.1") && !apply.IsEnabled, "restore loader and local API");
            Settle();
            Switch("导出", () => Visible<Button>(right).Any(b => Label(b) == "开始导出"));
            require(Visible<CheckBox>(right).Any(c => AutomationProperties.GetName(c) == "Mod" && c.IsChecked == true),
                "Fabric export did not find the mod in the same isolated instance");
            NeoForgeOptiFineChecks.Run(w,right,descriptor,Switch,motion,pump,capture,require);
        }
        finally
        {
            ctx.Settings.Version = previous;
            ctx.Settings.Instances.Remove(root);
            if (!hadConsent) File.Delete(consent);
            try
            {
                w.ShowHome();
                Wait(() => Has("启动游戏") && !Visible<Grid>(w).Any(g => g.Name == "PanVersionRight"), "return home");
                Settle();
            }
            finally { Directory.Delete(root, true); }
        }
        require(ctx.Version == previous && File.Exists(consent) == hadConsent && !Directory.Exists(root),
            "version checks leaked state");
    }
}
