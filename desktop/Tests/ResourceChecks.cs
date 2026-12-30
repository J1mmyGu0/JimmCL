using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.ResourcesUi;

internal static class ResourceChecks
{
    // A synchronous sink captures all scanner reports, including intermediate
    // fractions which the UI deliberately coalesces when scanning fast disks.
    private sealed class ScanProgress : IProgress<double>
    {
        public List<double> Values { get; } = [];
        public void Report(double value) => Values.Add(value);
    }

    private static void Seed(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "ignored.txt"), "Excluded from the mod count");
        foreach (var (name, filename) in new[] { ("Amber", "a.jar"), ("Birch", "b.jar.disabled") })
        {
            using var archive = ZipFile.Open(Path.Combine(folder, filename), ZipArchiveMode.Create);
            using (var entry = archive.CreateEntry("fabric.mod.json").Open())
                JsonSerializer.Serialize(entry, new
                {
                    schemaVersion = 1, name, id = name.ToLowerInvariant(), version = "1.0.0", icon = "icon.png",
                    authors = new[] { "Fixture" }, description = $"Local {name} test"
                });
            using var png = archive.CreateEntry("icon.png").Open();
            int edge = name == "Amber" ? 24 : 26;
            using var bitmap = new SkiaSharp.SKBitmap(edge,edge);
            bitmap.Erase(name == "Amber" ? SkiaSharp.SKColors.Orange : SkiaSharp.SKColors.ForestGreen);
            using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
            data.SaveTo(png);
        }
    }

    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture,
        Action<int> pump, Action<Button> click, Action<bool,string> require)
    {
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "mods-fixture-" + Guid.NewGuid().ToString("N")));
        try
        {
            using var context = new DesktopContext(w, root.FullName);
            context.Http.Dispose(); // The fixture must never perform a metadata or update request.
            context.Settings.Language = "zh-CN";
            context.Settings.UpdateMode = 2;
            context.Settings.Animations = motion;
            var pages = new ResourcePages(context);
            Control page = pages.Manage();
            IEnumerable<T> Visible<T>() where T : Control =>
                page.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            bool Has(string value) => Visible<TextBlock>().Any(t => t.Text == value);
            Button Button(string text) => Visible<Button>().Single(b => b.Content as string == text);
            int Selected() => Visible<CheckBox>().Count(c => c.IsChecked == true) +
                Visible<LocalModRow>().Count(c => c.Selected);
            void Wait(Func<bool> ready, string message)
            {
                var clock = Stopwatch.StartNew();
                while (!ready() && clock.ElapsedMilliseconds < 3500) pump(8);
                require(ready(), $"Mod management at {scale}x: {message}");
            }
            void Settle() => pump(motion ? 660 : 30);
            void Press(Button button)
            {
                click(button);
                pump(motion ? 155 : 18);
            }
            void CheckSelection(bool lunar)
            {
                var unit = lunar ? "个 Mod" : "个文件";
                var prefix = lunar ? "lunar-mods" : "mods";
                int RowCount() => lunar ? Visible<CheckBox>().Count() : Visible<LocalModRow>().Count();
                require(RowCount() == 2 && Selected() == 0, "expected two unselected mod rows");
                require(Has("Amber") && Has("Birch"), "mod metadata missing");
                if (lunar) require(Has("已启用") && Has("已禁用"), "Lunar state missing");
                else
                {
                    require(!Has("已启用") && !Has("已禁用") && !Visible<CheckBox>().Any(), "non-WPF row controls");
                    require(Visible<LocalModRow>().All(row => Math.Abs(row.Bounds.Height - 44) < .6) &&
                        Visible<Image>().Count(image => image.Name == "ImgState" && image.Source != null) == 1,
                        "WPF row height or disabled icon");
                    Wait(() => Visible<Image>().Where(i => i.Name == "ImgModIcon")
                        .Select(i => (i.Source as Avalonia.Media.Imaging.Bitmap)?.PixelSize.Width).Order().SequenceEqual([24,26]),
                        "both enabled and disabled rows replace their default image with the local icon");
                    require(Has("  |  1.0.0") && Has("a: Local Amber test") && Has("b: Local Birch test"),
                        "WPF title, version and filename/description layout");
                    require(Visible<TextBox>().Single(t => t.Name == "SearchBox").Bounds.Height is >= 39.5 and <= 40.5,
                        "WPF search card height");
                    capture("mods-list");
                    var entries = Visible<LocalModRow>().ToArray();
                    Point Aim(Control row) => row.TranslatePoint(new Point(63, 20), w)!.Value;
                    var start = Aim(entries[0]);
                    var end = Aim(entries[1]);
                    w.MouseMove(start);
                    pump(190);
                    require(entries[0].GetVisualDescendants().OfType<StackPanel>()
                        .Single(p => p.Name == "ButtonStack") is { Opacity: > .95, Children.Count: 4 },
                        "hover should reveal exactly four actions");
                    capture("mods-hover");
                    w.MouseDown(start, MouseButton.Left);
                    w.MouseMove(end, RawInputModifiers.LeftMouseButton);
                    w.MouseUp(end, MouseButton.Left);
                    pump(400);
                    require(Selected() == 2 && Visible<Border>().Count(b => b.Name == "RectCheck" &&
                        Math.Abs(b.Height - 32) < .1) == 2, $"swipe selection or animated check strips ({Selected()})");
                    Press(Button("取消选择"));
                }
                require(!Has("取消选择"), "bulk actions visible before selecting a mod");
                if (lunar) Press(Visible<CheckBox>().First());
                else Press(Visible<TextBlock>().First(t => t.Text == "Amber").GetVisualAncestors().OfType<Button>().First());
                require(Selected() == 1 && Has($"已选择 1 {unit}"), "single mod selection");
                require(Button("禁用").IsEnabled && !Button("启用").IsEnabled, "single selection action availability");
                Press(Button("全选"));
                require(Selected() == 2 && Has($"已选择 2 {unit}"), "selecting visible mods");
                require(Button("启用").IsEnabled && Button("禁用").IsEnabled && Button("删除").IsEnabled,
                    "mixed selection should expose both enable and disable");
                if (!lunar) require(!Button("更新").IsEnabled, "offline fixture unexpectedly offered updates");
                capture(prefix + "-bulk");
                Press(Button(lunar ? "已禁用 (1)" : "禁用 (1)"));
                require(!Has("Amber") && Has("Birch") && Selected() == 1 && !Button("禁用").IsEnabled,
                    "hidden enabled rows remained selected after filtering");
                Press(Button("取消选择"));
                require(Selected() == 0 && !Has("取消选择"), "selection bar did not close");
                Press(Button("全部 (2)"));
                var search = Visible<TextBox>().Single(t => t.PlaceholderText?.StartsWith("搜索 Mod") == true);
                search.Text = "nothing-matches";
                Wait(() => RowCount() == 0, "search retained unmatched rows");
                require(Has(lunar ? "没有匹配当前筛选条件的 Mod。" : "搜索结果 (0)"), "empty search filter");
                search.Text = "Amber";
                Wait(() => Has("Amber") && !Has("Birch"), "searching by embedded mod name");
                Press(Button("全选"));
                require(Selected() == 1 && !Button("启用").IsEnabled, "select-all included a hidden mod");
                Press(Button("取消选择"));
                if (lunar) search.Text = "";
                else Press(Visible<Button>().Single(b => b.Name == "BtnClear"));
                Wait(() => RowCount() == 2, "clearing search did not restore both rows");
            }
            w.ShowDetail("Mod 管理", page);
            Wait(() => page.IsAttachedToVisualTree() && Has("尚未安装 Mod"), "empty folder");
            Settle();
            require(Has("下载 Mod") && Has("从文件安装 Mod") && Has("打开 Mod 文件夹") && !Has("全选"),
                "empty state should expose installation actions only");
            capture("mods-empty");

            string folder = Path.Combine(context.Instance, "mods");
            Seed(folder);
            var progress = new ScanProgress();
            var items = ResourceFiles.EnumerateMods(folder, CancellationToken.None, progress);
            require(items.Count == 2 && items[0].Enabled && !items[1].Enabled &&
                items[0].ModId == "amber" && items[1].Authors == "Fixture", "fabric fixture metadata");
            require(progress.Values.SequenceEqual(new[] { .5, 1d }), "mod scan must report completed jars, excluding non-mod files");
            page = pages.Manage();
            w.ReplaceDetail("Mod 管理", page);
            Wait(() => page.IsAttachedToVisualTree() && Has("Amber"), "local mod list");
            Settle();
            CheckSelection(false);
            Press(Button("全选"));
            Press(Button("禁用"));
            Wait(() => Has("禁用 (2)") && !Has("取消选择"), "disable completion");
            require(File.Exists(Path.Combine(folder, "a.jar.disabled")) && File.Exists(Path.Combine(folder, "b.jar.disabled")),
                "bulk disable did not rename the selected fixture");
            Press(Button("全选"));
            Press(Button("启用"));
            Wait(() => Has("全部 (2)") && !Has("禁用 (2)") && !Has("取消选择") &&
                !Visible<Image>().Any(image => image.Name == "ImgState"), "enable completion");
            require(File.Exists(Path.Combine(folder, "a.jar")) && File.Exists(Path.Combine(folder, "b.jar")),
                "bulk enable did not restore both fixture files");
            require(pages.FileFailure("a.jar", new UnauthorizedAccessException("English system error"))
                is { } error && error.Contains("访问被拒绝") && !error.Contains("English"), "permission error localization");
            // A destination collision must never replace the file or mark the failed move as successful.
            File.Copy(Path.Combine(folder, "a.jar"), Path.Combine(folder, "a.jar.disabled"));
            Press(Button("全选"));
            Press(Button("禁用"));
            Wait(() => Has("全部 (3)") && Has("启用 (1)") && Has("禁用 (2)"), "mixed failure should restore disk state");
            require(File.Exists(Path.Combine(folder, "a.jar")) && File.Exists(Path.Combine(folder, "a.jar.disabled")) &&
                !Has("取消选择"), "collision lost a mod or left stale selection");

            // All Amber copies sort before Birch. Select across unrealized rows,
            // jump to the end and verify that the last row reflects the model.
            for (int i = 0; i < 517; i++)
                File.Copy(Path.Combine(folder, "a.jar"), Path.Combine(folder, $"large-{i:D3}.jar"));
            page = pages.Manage();
            w.ReplaceDetail("Mod 管理", page);
            Wait(() => Has("全部 (520)") && Has("Amber"), "large list mounting");
            Settle();
            require(Visible<LocalModRow>().Count() is > 0 and < 40 && !Has("Birch"),
                "large list should only materialize the viewport");
            Press(Button("全选"));
            require(Has("已选择 520 个文件"), "select-all skipped offscreen mods");
            var outer = Visible<ScrollViewer>().Single(viewer => viewer.Content is StackPanel);
            outer.Offset = new Vector(0, outer.Extent.Height);
            Wait(() => Has("Birch") && outer.Offset.Y > 21000, "last row or scroll extent");
            Wait(() => Visible<LocalModRow>().Single(row => row.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.Text == "Birch")).GetVisualDescendants().OfType<Image>()
                .Any(i => i.Name == "ImgModIcon" && i.Source is Avalonia.Media.Imaging.Bitmap { PixelSize.Width:26 }),
                "the last visible mod gets its own image after scrolling across recycled rows");
            require(Visible<LocalModRow>().Count() < 40 && Visible<LocalModRow>().All(row => row.Selected),
                "selection not retained when scrolling through virtualized rows");
            Press(Button("取消选择"));
            var largeSearch = Visible<TextBox>().Single(t => t.Name == "SearchBox");
            largeSearch.Text = "large-246";
            Wait(() => Has("搜索结果 (1)") && Has("large-246: Local Amber test") && outer.Offset.Y == 0,
                "filtered list did not reset its viewport");
            largeSearch.Clear();
            Wait(() => Has("全部 (520)") && Visible<LocalModRow>().Count() is > 1 and < 40,
                "clearing the filter disabled virtualization");
            require(Selected() == 0, "offscreen selections survived clearing");

            // Supplying a profile bypasses discovery of the user's Lunar installation.
            var profile = new LunarProfile(Guid.NewGuid(), "Local fixture", "1.21.1", "fabric", Path.Combine(root.FullName, "lunar"));
            string lunarFolder = Path.Combine(profile.ModsRoot, "fabric-1.21.1");
            Seed(lunarFolder);
            page = new LunarPage(context).Build(profile);
            w.ReplaceDetail("Lunar Mod 管理", page);
            Wait(() => page.IsAttachedToVisualTree() && Has("Amber"), "Lunar fixture mounting");
            Settle();
            CheckSelection(true);
            w.Back();
            Wait(() => !page.IsAttachedToVisualTree(), "return from mod management");
            Settle();
        }
        finally { root.Delete(true); }
    }
}
