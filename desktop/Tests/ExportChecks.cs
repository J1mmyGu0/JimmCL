using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;

internal static class ExportChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        require(Path.GetRelativePath(AppContext.BaseDirectory, ctx.Data).StartsWith("isolated-", StringComparison.Ordinal) &&
            !Path.GetRelativePath(ctx.Data, ctx.Root).StartsWith("..", StringComparison.Ordinal) &&
            !Path.IsPathRooted(Path.GetRelativePath(ctx.Data, ctx.Root)), "export fixture requires an isolated game directory");
        string previous = ctx.Version;
        const string id = "Fabric 1.20.1";
        string root = Path.Combine(ctx.Root, "versions", id);
        string output = Path.Combine(ctx.Data, "Offline.mrpack");
        require(!Directory.Exists(root) && !File.Exists(output), "use a fresh export fixture");
        string? suggested = null;
        void Input(string relative, string content = "fixture")
        {
            string path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        try
        {
            ctx.Settings.Version = id;
            ctx.For(id).Isolate = true;
            Input(id + ".json", """{"id":"demo","inheritsFrom":"1.20.1","libraries":[{"name":"net.fabricmc:fabric-loader:0.15.4"}]}""");
            Input("options.txt", "music:0.5\nlastServer:private\naccessToken:private\n");
            Input("command_history.txt", "/time set day\n/login private\n/register private\n");
            Input("config/fabric.toml", "enabled=true");
            Input("config/private.json", "{\"accessToken\":\"private\"}");
            Input("config/microsoft_accounts.json");
            Input("config/jei/world/items.json");
            Input("XaeroWaypoints/demo/waypoints.txt");
            Input("screenshots/shot.png");
            Input("servers.dat");
            Input("java25/jdk-25.0.5/bin/java.exe");
            Input("java25/jdk-25.0.5/lib/modules");
            Input("java25/jdk-25.0.5/release", "JAVA_VERSION=\"25.0.5\"");
            Input("java25/jdk-25.0.5/accounts.json");
            ctx.For(id).JavaPath = Path.Combine(root, "java25", "jdk-25.0.5", "bin", "java.exe");
            Input("mods/enabled.jar");
            Input("mods/disabled.jar.disabled");
            Input("mods/unrelated.txt");
            Input("resourcepacks/Keep.zip");
            Input("resourcepacks/Skip.zip");
            Input("resourcepacks/PCL2 Skin.zip");
            Input("shaderpacks/Cloud.zip");
            Input("shaderpacks/Cloud.zip.txt");
            Input("shaderpacks/Other.zip");
            Input("shaderpacks/Other.zip.txt");
            Input("saves/One/level.dat");
            Input("saves/One/region/r.0.0.mca");
            Input("saves/One/playerdata/uuid.dat");
            Input("saves/One/session.lock");
            Input("saves/One/accounts.json");
            Input("saves/Two/level.dat");
            Input("saves/Incomplete/private.txt");
            Input("launcher_accounts.json");
            var view = w.BuildInstanceExport(id, suggestion =>
            {
                suggested = suggestion;
                return Task.FromResult<string?>(output);
            }, canBundleLauncher: true);
            view.Width = 670;
            view.HorizontalAlignment = HorizontalAlignment.Right;
            var stack = (StackPanel)((ScrollViewer)((Grid)view).Children[0]).Content!;
            var entrance = stack.Children.OfType<MyCard>().ToArray();
            require(entrance.Length == 3, "all export cards must exist before the first layout");
            var mounted = w.SwitchPage(view, false, () => { });
            IEnumerable<T> Shown<T>() where T : Control => view.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            T Named<T>(string title) where T : Control => Shown<T>().Single(c => AutomationProperties.GetName(c) == title);
            bool Check(string label) => Named<CheckBox>(label).IsChecked == true;
            bool Visible(string label) => Shown<CheckBox>().Any(c => AutomationProperties.GetName(c) == label);
            Button Prompt(string label) => w.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && b.Content as string == label);
            Wait(() => mounted.IsCompletedSuccessfully, "export page mounted");
            if (motion)
            {
                Wait(() => entrance[0].Opacity > entrance[1].Opacity &&
                    entrance[1].Opacity > entrance[2].Opacity, "export cards enter in order");
                capture("export-arrival");
            }
            Wait(() => Visible("游戏本体"), "export controls loaded");
            pump(motion ? 620 : 30);
            require(entrance.All(card => card.IsAttachedToVisualTree() && card.Opacity == 1),
                "content scan replaced an animating export card");
            var scroll = (ScrollViewer)((Grid)view).Children[0];
            var start = Named<Button>("开始导出");
            var top = Shown<MyCard>().First();
            require(Math.Abs(top.Bounds.Height - 58) < 1 && Math.Abs(top.Bounds.Width - 620) < 1 &&
                Math.Abs(Named<CheckBox>("游戏本体").Bounds.Height - 26) < 1, "WPF export card and row measurements");
            require(Check("游戏本体") && !Named<CheckBox>("游戏本体").IsEnabled && Check("游戏本体设置") &&
                Check("Mod") && !Check("已禁用的 Mod") && !Check("单人游戏存档") && !Visible("One") &&
                !Visible("PCL2 Skin.zip"), "content tree defaults and exclusions");
            var name = Named<TextBox>("整合包名称");
            var version = Named<TextBox>("整合包版本");
            require(string.IsNullOrEmpty(name.Text) && name.PlaceholderText == id && version.PlaceholderText == "1.0.0",
                "WPF export placeholders");
            capture("export-default");
            require(!Check("游戏本体个人信息") && Check("Mod 设置") && !Check("已绘制的地图") && !Check("截图") &&
                !Check("多人游戏服务器列表") && Check("版本文件夹中的 Java") && Check("JimmCL 启动器程序") && Check("JimmCL 个性化内容") &&
                !Visible("打包资源文件，以避免在导入时下载"), "WPF defaults and collapsed advanced options");
            scroll.ScrollToEnd();
            pump(motion ? 450 : 80);
            capture("export-bottom");
            scroll.ScrollToHome();
            pump(45);
            void Toggle(string label)
            {
                var box = Named<CheckBox>(label);
                var point = box.TranslatePoint(default, scroll)!.Value;
                scroll.Offset = new Vector(0, Math.Max(0, scroll.Offset.Y + point.Y - 120));
                pump(40);
                click(box);
                pump(35);
            }
            name.Focus();
            pump(30);
            require(name.Text == id && name.CaretIndex == id.Length, "fill name on focus");
            name.Text = "Demo pack";
            Toggle("游戏本体个人信息");
            Toggle("已禁用的 Mod");
            Toggle("已绘制的地图");
            Toggle("Skip.zip");
            Toggle("资源包");
            require(!Visible("Keep.zip"), "parent hides pack rows");
            Toggle("资源包");
            require(Check("Keep.zip") && !Check("Skip.zip"), "preserve child selections");
            Toggle("Other.zip");
            Toggle("截图");
            Toggle("单人游戏存档");
            pump(30);
            require(Check("One") && Check("Two") && !Visible("Incomplete"), "show valid saves only");
            scroll.ScrollToEnd();
            pump(30);
            Toggle("Two");
            Toggle("JimmCL 启动器程序");
            require(!Visible("JimmCL 个性化内容"), "launcher controls personalization");
            scroll.ScrollToEnd();
            pump(40);
            click(Named<Button>("高级选项"));
            pump(motion ? 550 : 30);
            scroll.ScrollToEnd();
            pump(30);
            click(Named<CheckBox>("打包资源文件，以避免在导入时下载"));
            pump(40);
            scroll.ScrollToEnd();
            pump(motion ? 275 : 30);
            require(Check("打包资源文件，以避免在导入时下载") && !Check("Two") && !Named<CheckBox>("仅从 Modrinth 下载资源文件").IsEnabled, "offline selected before packing");
            var bottom = start.TranslatePoint(new Point(0, start.Bounds.Height), view)!.Value;
            require(Math.Abs(bottom.Y - view.Bounds.Height + 20) < 1 && Math.Abs(start.Bounds.Height - 42) < 1,
                "export action anchored to viewport");
            capture("export-advanced");
            click(start);
            Wait(() => w.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Content as string == "确定"),
                "export confirmation");
            require(suggested == "Demo pack.zip", "offline suggests ZIP first, still accepts .mrpack");
            click(Prompt("取消"));
            Wait(() => start.IsEnabled, "export cancelled");
            require(!File.Exists(output), "cancel wrote no file");
            click(start);
            Wait(() => w.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Content as string == "确定"),
                "repeat export confirmation");
            click(Prompt("确定"));
            Wait(() => start.IsEnabled && File.Exists(output), "real offline export");
            using var archive = ZipFile.OpenRead(output);
            var entries = archive.Entries.Select(item => item.FullName).ToHashSet(StringComparer.Ordinal);
            require(entries.SetEquals(["modrinth.index.json", "overrides/options.txt", "overrides/mods/enabled.jar", "overrides/mods/disabled.jar.disabled",
                "overrides/command_history.txt", "overrides/config/fabric.toml", "overrides/XaeroWaypoints/demo/waypoints.txt", "overrides/screenshots/shot.png",
                "overrides/java25/jdk-25.0.5/bin/java.exe","overrides/java25/jdk-25.0.5/lib/modules","overrides/java25/jdk-25.0.5/release",
                "overrides/resourcepacks/Keep.zip", "overrides/shaderpacks/Cloud.zip", "overrides/shaderpacks/Cloud.zip.txt",
                "overrides/saves/One/level.dat", "overrides/saves/One/region/r.0.0.mca"]), "export respected all file selections");
            using var index = JsonDocument.Parse(archive.GetEntry("modrinth.index.json")!.Open());
            var manifest = index.RootElement;
            require(manifest.GetProperty("name").GetString() == "Demo pack" && manifest.GetProperty("versionId").GetString() == "1.0.0" &&
                manifest.GetProperty("dependencies").GetProperty("fabric-loader").GetString() == "0.15.4" &&
                manifest.GetProperty("dependencies").GetProperty("minecraft").GetString() == "1.20.1" &&
                manifest.GetProperty("files").GetArrayLength() == 0, "offline Modrinth manifest");
            using var options = new StreamReader(archive.GetEntry("overrides/options.txt")!.Open());
            require(options.ReadToEnd().Trim() == "music:0.5", "removed private option fields");
            using var history = new StreamReader(archive.GetEntry("overrides/command_history.txt")!.Open());
            require(history.ReadToEnd().Trim() == "/time set day", "sensitive history omitted");
            require(!ExportLauncher.Available, "test host cannot be mistaken for a launcher");
            string bundle = Path.Combine(root, "bundle.zip");
            using var fakeHost = new MemoryStream("test-host"u8.ToArray());
            using var fakePack = new MemoryStream("test-pack"u8.ToArray());
            var wrapping = ExportLauncher.Wrap(bundle, fakeHost, fakePack, ctx, true, default);
            Wait(() => wrapping.IsCompleted, "launcher zip");
            wrapping.GetAwaiter().GetResult();
            using (var zip = ZipFile.OpenRead(bundle))
                require(zip.GetEntry("JimmCL.exe")?.Length == 9 && zip.GetEntry("modpack.mrpack")?.Length == 9 &&
                    zip.GetEntry("JimmCL/Setup.ini") != null && !zip.Entries.Any(e => e.FullName.Contains("account")),
                    "WPF launcher wrapper with no adjacent files");
            var items = PackItem.Scan(root);
            require(!items.Any(i => i.Section == PackSection.Java) &&
                PackItem.Scan(root, ctx.For(id).JavaPath).Single(i => i.Section == PackSection.Java).JavaVersion == "25.0.5" &&
                PackItem.JavaHome(root, Path.Combine(ctx.Data, "bin", "java.exe")) == null,
                "Java is the configured instance runtime only");
            var preset = new ExportPreset("Name", "2", true, ["mods/disabled.jar.disabled", "shaderpacks/Other.zip"]);
            var imported = ExportPreset.Read(preset.Write(), items);
            require(imported.Offline && imported.Name == "Name" && imported.Version == "2" && imported.Selected.SetEquals(preset.Selected),
                "round-trip WPF export config");
            Input("resourcepacks/Loose/pack.mcmeta");
            Input("resourcepacks/Loose/assets/test/textures/stone.png");
            Input("resourcepacks/Loose/assets/test/credentials.json");
            Input("resourcepacks/Loose/launcher_accounts.json");
            var expanded = PackItem.Scan(root).Single(item => item.Name == "Loose").Paths(root, default).ToArray();
            require(expanded.ToHashSet().SetEquals(["resourcepacks/Loose/pack.mcmeta", "resourcepacks/Loose/assets/test/textures/stone.png"]),
                "unpacked pack excludes private files");
            var safe = ExportPreset.Read(preset.Write().Replace("mods/disabled.jar.disabled", "mods/*\n!mods/*.disabled\nlauncher_accounts.json"), items);
            require(safe.Selected.SetEquals(["mods/enabled.jar", "shaderpacks/Other.zip"]), "WPF rules only select eligible resources");
            bool rejected = false;
            try { ExportPreset.Read(preset.Write().Replace("mods/disabled.jar.disabled", "../../launcher_accounts.json"), items); }
            catch (InvalidDataException) { rejected = true; }
            require(rejected, "reject external configuration paths");
            ctx.Settings.Version = previous;
            w.ShowHome();
            Wait(() => !view.IsAttachedToVisualTree(), "home restored");
            pump(motion ? 650 : 30);
        }
        finally
        {
            ctx.Settings.Version = previous;
            ctx.Settings.Instances.Remove(root);
            // This isolated root also belongs to LayoutTests and never points at a user profile.
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(output)) File.Delete(output);
        }

        void Wait(Func<bool> ready, string label)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 4500) pump(10);
            require(ready(), $"Export {scale}x {label}");
        }
    }
}
