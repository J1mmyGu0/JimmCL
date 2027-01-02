using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Multiplayer.Engine;
using JimmCL.Desktop.ResourcesUi;

internal static class CatalogChecks
{
    public static void CheckSourceKeys(Action<bool,string> require)
    {
        static Stream Fixture(string text)
        {
            var bytes = new MemoryStream();
            using (var output = new ZLibStream(bytes, CompressionLevel.Fastest, leaveOpen:true))
                output.Write(System.Text.Encoding.ASCII.GetBytes(text));
            bytes.Position = 0;
            return bytes;
        }

        var both = DesktopContext.PackagedCatalogKeys(name => name switch
        {
            "JimmCL.CurseForge.zlib" => Fixture("fixture-cf"),
            "JimmCL.Builder.zlib" => Fixture("fixture-builder"),
            _ => throw new InvalidOperationException("unexpected catalog resource")
        });
        require(both.Builder.Value == "fixture-builder" && !both.CurseForge.IsValueCreated,
            "Builder lookup must not load CurseForge");
        require(both.CurseForge.Value == "fixture-cf", "packaged source keys must remain distinct");
        var builderOnly = DesktopContext.PackagedCatalogKeys(name =>
            name == "JimmCL.Builder.zlib" ? Fixture("fixture-builder") : null);
        var forgeOnly = DesktopContext.PackagedCatalogKeys(name =>
            name == "JimmCL.CurseForge.zlib" ? Fixture("fixture-cf") : null);
        require(builderOnly.CurseForge.Value == "" && forgeOnly.Builder.Value == "",
            "missing credentials must never fall back to another service");

        // Program.Main clears both process variables before this check.
        const string builder = "JIMMCL_BUILDER_MOD_API_KEY";
        const string forge = "JIMMCL_CURSEFORGE_API_KEY";
        var root = Directory.CreateTempSubdirectory("jimmcl-catalog-");
        DesktopContext Open() => new(null!, root.FullName, new DesktopSettings { Root = root.FullName });
        try
        {
            using var empty = Open();
            require(empty.BuilderKey == "" && empty.CurseForgeKey == "", "empty source build defaults");
            Environment.SetEnvironmentVariable(builder, "fixture-env-builder");
            using var one = Open();
            require(one.BuilderKey == "fixture-env-builder" && one.CurseForgeKey == "",
                "Builder environment override leaked into CurseForge");
            Environment.SetEnvironmentVariable(builder, null);
            Environment.SetEnvironmentVariable(forge, "fixture-env-cf");
            using var other = Open();
            require(other.BuilderKey == "" && other.CurseForgeKey == "fixture-env-cf",
                "CurseForge environment override leaked into Builder");

            // Only Windows keeps this vault inside the isolated data directory.
            // Do not touch the machine's shared keychain on macOS or Linux.
            if (OperatingSystem.IsWindows())
            {
                other.StoreSourceAsync(true, "fixture-stored-builder").GetAwaiter().GetResult();
                require(other.BuilderKey == "fixture-stored-builder" && other.CurseForgeKey == "fixture-env-cf",
                    "saving a Builder key changed another source");
                Environment.SetEnvironmentVariable(forge, null);
                using var stored = Open();
                stored.LoadCatalogKeysAsync().GetAwaiter().GetResult();
                require(stored.BuilderKey == "fixture-stored-builder" && stored.CurseForgeKey == "",
                    "Builder vault override not restored independently");
                one.LoadCatalogKeysAsync().GetAwaiter().GetResult();
                require(one.BuilderKey == "fixture-env-builder", "vault override displaced environment");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(builder, null);
            Environment.SetEnvironmentVariable(forge, null);
            root.Delete(true);
        }
    }

    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        Check(Kind.Resourcepack);
        Check(Kind.Plugin);
        w.ShowHome();
        Wait(() => Has("启动游戏"), "home restored");
        Settle();

        void Check(Kind kind)
        {
            // Only inject searches and version lists. Keep the real controls, navigation and
            // prompt, with no thumbnails or dependencies to cause other network requests.
            bool plugin = kind == Kind.Plugin;
            string name = plugin ? "Paper Tools" : "Clear Skies";
            var project = new Project(kind, Source.Modrinth, "demo", name, "Demo", "Offline fixture",
                12345, "https://example.invalid/project", "");
            var file = new ResourceFile("demo-file", "1.4.0", plugin ? "tools.jar" : "skies.zip",
                "https://example.invalid/file", 1048576, "", ["1.20.1"], plugin ? ["paper"] : [],
                "2026-01-01T00:00:00Z", "release", []);
            var queries = new List<Query>();
            var pageNumbers = new List<int>();
            var requests = new List<Project>();
            TaskCompletionSource<HitPage> results = null!;
            TaskCompletionSource<List<ResourceFile>> versions = null!;
            var pages = new ResourcePages(ctx, (query, page, ct) =>
            {
                pageNumbers.Add(page);
                queries.Add(query);
                results = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return results.Task.WaitAsync(ct);
            }, (item, ct) =>
            {
                requests.Add(item);
                versions = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return versions.Task.WaitAsync(ct);
            });
            var view = plugin ? pages.Plugins() : pages.ResourcePacks();
            view.Width = 648;
            view.HorizontalAlignment = HorizontalAlignment.Right;
            var opened = w.SwitchPage(view, false, () => { });
            Wait(() => opened.IsCompletedSuccessfully && queries.Count == 1, "initial list request");
            Settle();
            require(queries.Single().Kind == kind && queries.Single().Text == "", "catalog initial query");
            var loader = CheckLoading(plugin ? "正在获取服务端插件列表" : "正在获取资源包列表");
            if (!plugin)
            {
                capture("catalog-loading");
                results.SetException(new IOException("列表加载失败"));
                Retry(loader, () => queries.Count == 2, "catalog-error");
                require(queries.First() == queries.Last(), "catalog retry retained query");
                results.SetResult(new([], false, []));
                Wait(() => Has("未找到匹配的项目"), "empty result");
                var input = Shown<TextBox>().Single(t => !t.GetVisualAncestors().OfType<ComboBox>().Any());
                input.Text = " Clear ";
                click(Command("搜索"));
                Wait(() => queries.Count >= 3, "manual or automatic search");
                pump(400);
                require(queries.Count == 3 && loader.Running, $"single active search ({queries.Count} requests, running {loader.Running})");
                require(queries.Last().Text == "Clear", "catalog trimmed search");
            }
            results.SetResult(new(plugin ? [project] : [project, project with { Id = "other", Name = "Clear Water" }], !plugin, []));
            Wait(() => Has(name) && !loader.IsEffectivelyVisible, "search results");
            Settle();
            var row = Row(name);
            require(row.Bounds.Height >= 64 && (plugin || Has("Clear Water")), "catalog project rows");
            if (!plugin)
            {
                capture("catalog-search");
                var pager = Shown<MyCard>().Single(c => c.Name == "CardPages");
                Button[] Controls() => pager.GetVisualDescendants().OfType<Button>().Where(b => b.IsVisible).ToArray();
                require(Math.Abs(pager.Bounds.Height - 37) < 1 && Controls().Length == 3 &&
                    Controls().Select(b => b.IsEnabled).SequenceEqual([false, false, true]), "first page controls");
                var scroll = pager.GetVisualAncestors().OfType<ScrollViewer>().First();
                scroll.Offset = new Vector(0, scroll.Extent.Height);
                Settle();
                capture("resource-pager");
                void ChangePage(int button, int expected, bool more)
                {
                    click(Controls()[button]);
                    Wait(() => pageNumbers[^1] == expected && loader.Running, "pager requested page " + expected);
                    results.SetResult(new([project], more, []));
                    Wait(() => Has(name) && !loader.IsEffectivelyVisible, "pager results");
                    Settle();
                    require(queries[^1] == queries[2] && scroll.Offset.Y < 1, "pager retained query and reset scroll");
                }
                ChangePage(2, 1, true);
                require(!Controls()[0].IsEnabled && Controls()[1].IsEnabled, "page two arrows");
                ChangePage(2, 2, false);
                require(Controls()[0].IsEnabled && !Controls()[2].IsEnabled, "last page arrows");
                ChangePage(0, 0, true);
                row = Row(name);
            }
            click(row);
            Wait(() => requests.Count == 1 && !view.IsAttachedToVisualTree(), "project details");
            Settle();
            loader = CheckLoading("正在获取版本列表");
            if (!plugin)
            {
                capture("catalog-detail-loading");
                versions.SetException(new IOException("版本加载失败"));
                Retry(loader, () => requests.Count == 2, "catalog-detail-error");
            }
            require(requests.All(p => p == project), "catalog requested selected project only");
            versions.SetResult([file]);
            Wait(() => Has(file.Version) && !loader.IsEffectivelyVisible, "version list");
            Settle();
            require(Has("复制名称") && Math.Abs(Row(file.Version).Bounds.Height - 42) < 1, "catalog detail controls");
            var heading = Shown<TextBlock>().Single(t => t.Text?.Contains("1.20.1") == true && t.Classes.Contains("versionHeading"));
            require(heading.FontFamily == Avalonia.Media.FontFamily.Default, "version numbers require a real bold font");
            if (plugin)
            {
                click(Row(file.Version));
                Wait(() => Has("安装插件") && Has("未找到兼容的服务器，可将插件另存为文件。"), "no compatible server prompt");
                Settle();
                require(Command("另存为").IsEffectivelyEnabled, "plugin prompt offers Save as");
                capture("catalog-plugin-prompt");
                click(Command("取消"));
                Wait(() => !Has("安装插件") && Row(file.Version).IsEffectivelyEnabled, "cancel returns to plugin detail");
                CheckServerChoice(Row(file.Version));
            }
            else capture("catalog-detail");
            w.Back();
            Wait(() => view.IsAttachedToVisualTree() && Has(name), "catalog list restored");
            Settle();
            require(queries.Count == (plugin ? 1 : 6) && !Shown<MyLoading>().Any(), "catalog back preserved results");
        }

        void CheckServerChoice(Button fileRow)
        {
            // The layout host owns this temporary profile. Only write metadata, never start a server.
            require(Path.GetRelativePath(AppContext.BaseDirectory, ctx.Data).StartsWith("isolated-", StringComparison.Ordinal),
                "catalog plugin check requires an isolated layout profile");
            var servers = new JimmServerStore(Path.Combine(ctx.Data, "Servers"));
            var previous = JimmServerStore.PreferredPluginServerId;
            var files = new List<string>();
            string Add(string name, string version)
            {
                var server = new JimmServerStore.Profile { Id = Guid.NewGuid().ToString("N"), Name = name, Core = "Paper", Version = version };
                var path = Path.Combine(Directory.CreateDirectory(servers.Folder(server)).FullName, "jimmcl-server.json");
                File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(server));
                files.Add(path);
                return server.Id;
            }
            try
            {
                Add("Creative", "1.20.1");
                Add("Incompatible", "1.21.1");
                JimmServerStore.PreferredPluginServerId = Add("Survival", "1.20.1");
                click(fileRow);
                Wait(() => Has("选择安装插件的服务器"), "plugin server selector");
                Settle();
                var choices = Shown<RadioButton>().Where(b => b.GroupName == "PluginServer").ToArray();
                require(choices.Select(b => b.Content as string).SequenceEqual(
                    ["Survival · Paper · Minecraft 1.20.1", "Creative · Paper · Minecraft 1.20.1", "另存为…"]) &&
                    choices.Single(b => b.IsChecked == true) == choices[0], "compatible plugin servers, preferred first and selected");
                capture("catalog-plugin-select");
                click(choices[2]);
                require(choices.Single(b => b.IsChecked == true) == choices[2], "plugin Save as replaces server selection");
                click(Command("取消"));
                Wait(() => !Has("选择安装插件的服务器") && fileRow.IsEffectivelyEnabled, "cancel plugin selection");
                require(files.All(path => Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!).Single() == path),
                    "cancelling plugin selection left servers untouched");
            }
            finally
            {
                JimmServerStore.PreferredPluginServerId = previous;
                foreach (string path in files)
                {
                    File.Delete(path);
                    Directory.Delete(Path.GetDirectoryName(path)!);
                }
            }
        }

        MyLoading CheckLoading(string title)
        {
            var loader = Shown<MyLoading>().Single();
            require(loader.Running && loader.Text == title && loader.GetVisualAncestors().OfType<MyCard>().Any(),
                "catalog loading card");
            require(!Shown<ProgressBar>().Any() && !Shown<Button>().Any(b => b.Content as string == "取消" ||
                AutomationProperties.GetName(b) == "取消"), "catalog has no extra progress bar or cancel button");
            return loader;
        }
        void Retry(MyLoading loader, Func<bool> requested, string shot)
        {
            Wait(() => loader.IsError && !loader.Running, "clickable load error");
            Settle();
            capture(shot);
            string error = loader.TextError;
            var point = loader.TranslatePoint(new Point(loader.Bounds.Width / 2, loader.Bounds.Height / 2), w)!.Value;
            w.MouseMove(point);
            w.MouseDown(point, MouseButton.Left);
            w.MouseUp(point, MouseButton.Left);
            w.MouseMove(new Point(12, 100));
            Wait(() => requested() && !loader.IsError && loader.Running, "click error card to retry");
            Wait(() => !Has(error), "retired error hint after retry");
        }
        IEnumerable<T> Shown<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        Button Command(string title) => Shown<Button>().Single(b => b.Content as string == title && b.IsEffectivelyEnabled);
        Button Row(string label) => Shown<TextBlock>().Single(t => t.Text == label).GetVisualAncestors().OfType<Button>().First();
        bool Has(string label) => Shown<TextBlock>().Any(t => t.Text == label);
        void Settle() => pump(motion ? 600 : 24);
        void Wait(Func<bool> ready, string label)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 3500) pump(8);
            require(ready(), $"Catalog {scale}x {label}");
        }
    }
}
