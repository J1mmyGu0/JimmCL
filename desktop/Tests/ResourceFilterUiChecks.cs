using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;
using JimmCL.Desktop.Themes;

internal static class ResourceFilterUiChecks
{
    private sealed class Offline : HttpMessageHandler
    {
        internal int Unexpected;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string icon = request.RequestUri!.Segments.Last();
            if (request.RequestUri.Host != "cdn.modrinth.com" ||
                icon is not ("Grass.png" or "RedstoneLampOn.png" or "Anvil.png" or "CommandBlock.png"))
            {
                Interlocked.Increment(ref Unexpected);
                throw new InvalidOperationException("Unexpected network call in catalogue UI test");
            }
            var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "Blocks", icon));
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }

    internal static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool, string> require)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var owner = (DesktopContext)typeof(MainWindow).GetField("ctx", instance)!.GetValue(w)!;
        var reload = typeof(MainWindow).GetMethod("ReloadSetup", instance)!;
        var wasRounded = owner.Settings.RoundedLayout;
        var theme = owner.Settings.CommunityTheme;
        var reduced = MainWindow.GlassReducedMotionFixture;
        var data = Directory.CreateTempSubdirectory("jimmcl-resource-picker-");
        try
        {
            if (scale == 1.5)
            {
                MainWindow.GlassReducedMotionFixture = () => false;
                owner.Settings.RoundedLayout = true;
                owner.Settings.CommunityTheme = MainWindow.BuiltInAppearance(true, true, 18);
                reload.Invoke(w, null);
                Wait(() => w.GlassFinish, "glass appearance");
                Settle();
            }

            var offline = new Offline();
            var settings = new DesktopSettings
            {
                Root = data.CreateSubdirectory("game").FullName, Version = "Fabric", Language = "zh-CN",
                Animations = motion, UpdateMode = 2, LegacyFoldersScanned = true
            };
            using var ctx = new DesktopContext(w, data.FullName, settings, offline);
            ctx.For("Fabric").Isolate = true;
            Directory.CreateDirectory(ctx.Instance);
            File.WriteAllText(Path.Combine(ctx.Instance, "Fabric.json"),
                """{"id":"Fabric","clientVersion":"1.21.1","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.9"}]}""");
            var requests = new List<(Query Query, CancellationToken Token, TaskCompletionSource<HitPage> Reply)>();
            var versions = new List<string>();
            var pages = new ResourcePages(ctx, (query, page, ct) =>
            {
                require(page == 0, "Changed filters restart on the first page");
                var result = new TaskCompletionSource<HitPage>(TaskCreationOptions.RunContinuationsAsynchronously);
                requests.Add((query, ct, result));
                return result.Task.WaitAsync(ct);
            }, (project, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                lock (versions) versions.Add(project.Id);
                string name = project.Id == "core" ? "BuildingCore.jar" : project.Id + ".jar";
                return Task.FromResult(new List<ResourceFile>
                {
                    new(project.Id + "-v1", "2.4.1", name, "https://quick.invalid/" + name, 2048, new string('a', 40),
                        ["1.21.1"], ["fabric"], "2026-11-30T00:00:00Z", "release", project.Id == "Forest" ? ["core"] : [])
                });
            });

            Project Sample(string id, string title, string author, string description, long downloads, string icon, string tag) =>
                new(Kind.Mod, Source.Modrinth, id, title, author, description, downloads, "https://example.invalid/" + id,
                    "https://cdn.modrinth.com/fixture/" + icon + ".png")
                {
                    Updated = "2026-11-30T00:00:00Z", Tags = [tag, "utility"],
                    Games = ["1.21.1", "1.20.1"], Loaders = ["fabric", "neoforge"]
                };
            List<Project> projects =
            [
                Sample("Forest", "林间建筑", "青木", "在森林和山谷中生成新的树屋、木桥与村庄。", 2180400, "Grass", "worldgen"),
                Sample("Lights", "建筑照明", "灯塔工坊", "用红石控制成组的灯光，给街道和室内添加柔和照明。", 856000, "RedstoneLampOn", "technology"),
                Sample("Tools", "建筑工具箱", "方块研究所", "批量替换方块，测量并标记建筑的尺寸。", 742600, "Anvil", "technology"),
                Sample("Plans", "建筑蓝图", "云图", "保存、预览和分享你的建筑设计。", 347000, "CommandBlock", "technology")
            ];
            var view = pages.Browse();
            w.ShowDetail("Mod 下载", view);
            Wait(() => requests.Count > 0 && view.IsAttachedToVisualTree(), "initial request");
            Settle();
            require(requests.Count == 1 && requests[0].Query is { Kind: Kind.Mod, Source: Source.All, Text: "" },
                "Opening the list starts a single unfiltered request");
            T Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>()
                .Single(c => c.Name == name && c.IsEffectivelyVisible);
            var keyword = Named<TextBox>("ResourceKeyword");
            bool glass = scale == 1.5;
            require(keyword.PlaceholderForeground is ISolidColorBrush hint &&
                hint.Color == Color.Parse(glass ? "#384A63" : "#A6A6A6"),"search placeholder follows the current glass style");
            keyword.Text = "建";
            keyword.Text = "建筑工";
            keyword.Text = " 建筑 ";
            Wait(() => requests.Count >= 2, "debounced keyboard search");
            require(requests.Count == 2 && requests[0].Token.IsCancellationRequested && requests[1].Query.Text == "建筑",
                "Fast edits cancel the pending request and issue only one trimmed search");
            requests[0].Reply.SetResult(new([], false, []));
            var source = Named<ComboBox>("ResourceSource");
            source.SelectedIndex = 2;
            Wait(() => requests[^1].Query.Source == Source.Modrinth, "automatic provider refresh");
            require(requests[1].Token.IsCancellationRequested, "Changing the source retires the previous search");

            void Pick(string group, string first, string second, Func<Query, string[]> values)
            {
                click(Named<Button>(group));
                pump(motion ? 220 : 32);
                var menu = Named<Border>("ResourceFilterMenu");
                foreach (string key in new[] { first, second })
                {
                    var check = menu.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Tag as string == key);
                    click(check);
                    pump(16);
                    require(check.IsChecked == true, $"Selected {group} option {key}");
                }
                Wait(() => values(requests[^1].Query).ToHashSet().SetEquals([first, second]), group + " auto refresh");
            }
            Pick("ResourceVersions", "1.21.1", "1.20.1", q => q.Games);
            Pick("ResourceLoaders", "Fabric", "NeoForge", q => q.Loaders);
            Pick("ResourceTags", "406/worldgen", "412/technology", q => q.Categories);
            var last = requests[^1];
            require(last.Query is { Games.Length: 2, Loaders.Length: 2, Categories.Length: 2, Source: Source.Modrinth, Text: "建筑" }
                && requests.SkipLast(1).All(r => r.Token.IsCancellationRequested),
                "Every multi-select group and the keyword persist when switching menus");
            int submitted = requests.Count;
            last.Reply.SetResult(new(projects, false, []));
            IEnumerable<Button> Actions() => view.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "ResourceQuickAction");
            Wait(() => Actions().Count(b => b.IsEffectivelyEnabled && b.Content as string == "安装") == projects.Count,
                "enabled install buttons for the isolated Fabric instance");
            Wait(() => view.GetVisualDescendants().OfType<Image>().Count(i => i.Source != null) >= projects.Count, "offline project icons");
            w.MouseMove(new Point(400, 25));
            Settle();
            capture("resource-v2-filters");
            click(Named<Button>("ResourceTags"));
            Wait(() => !view.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "ResourceFilterMenu" && b.IsVisible),
                "filter menu closes");
            w.MouseMove(new Point(400, 25));
            Settle();
            require(requests.Count == submitted, "Closing a menu preserves selections without a repeat search");
            var labels = view.GetVisualDescendants().OfType<TextBlock>().Where(t =>
                t.Text == projects[0].Description || t.Text?.Contains("↓ ") == true).ToList();
            require(labels.Count >= projects.Count + 1 && labels.All(t => t.Foreground is ISolidColorBrush b &&
                b.Color == Color.Parse(glass ? "#27364D" : "#6E7783") && t.Opacity == 1),
                "description and download metadata use readable secondary ink at full opacity");
            capture("resource-v2-results");
            if (glass)
            {
                // Simulate a dark window beneath native acrylic. The headless
                // backend normally takes the opaque transparency fallback.
                var layer = w.GetVisualDescendants().OfType<LiquidBackdrop>().Single(t => t.Name == "LiquidWindowBackground");
                var layers = (Grid)layer.Parent!;
                var background = layers.Background;
                var material = owner.Settings.CommunityTheme!.WindowMaterial!;
                try
                {
                    layers.Background = Brush.Parse("#131722");
                    layer.Configure(null,42,material,MainWindow.WindowBackdropOpacity(material,WindowTransparencyLevel.AcrylicBlur));
                    Settle();
                    capture("resource-glass-dark");
                    using var frame = w.GetLastRenderedFrame()!;
                    var sample = labels.First().TranslatePoint(new Point(2,-1),w)!.Value;
                    var pixel = new PixelRect((int)(sample.X*scale),(int)(sample.Y*scale),1,1);
                    var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
                    try
                    {
                        frame.CopyPixels(pixel,buffer,4,4);
                        byte[] bytes = new byte[4];
                        System.Runtime.InteropServices.Marshal.Copy(buffer,bytes,0,4);
                        var ink = ((ISolidColorBrush)labels.First().Foreground!).Color;
                        static double Light(double r,double g,double b)
                        {
                            static double Channel(double c) => c <= 10 ? c/3294.6 : Math.Pow((c/255+.055)/1.055,2.4);
                            return .2126*Channel(r) + .7152*Channel(g) + .0722*Channel(b);
                        }
                        if (frame.Format == Avalonia.Platform.PixelFormat.Rgba8888) (bytes[2],bytes[0]) = (bytes[0],bytes[2]);
                        double contrast = (Light(bytes[2],bytes[1],bytes[0])+.05)/(Light(ink.R,ink.G,ink.B)+.05);
                        Console.WriteLine($"Liquid glass sample RGB {bytes[2]}, {bytes[1]}, {bytes[0]}. Metadata contrast {contrast:F2}");
                        require(contrast >= 4.5, "secondary text stays legible on dark desktop glass");
                    }
                    finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer); }
                }
                finally
                {
                    layers.Background = background;
                    layer.Configure(null,42,material);
                }
            }

            Button Row(Project project) => view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == project.Name)
                .GetVisualAncestors().OfType<Button>().First();
            var install = Actions().Single(b => ReferenceEquals(b.Tag,projects[0]));
            var row = Row(projects[0]);
            var left = row.TranslatePoint(default, w)!.Value;
            var right = install.TranslatePoint(default, w)!.Value;
            require(row != install && left.X + row.Bounds.Width <= right.X + 1 &&
                Math.Abs(left.Y + row.Bounds.Height / 2 - right.Y - install.Bounds.Height / 2) < 3,
                "The row and install button have separate, aligned hit targets");
            click(install);
            Wait(() => Has("同时安装所需前置"), "dependency confirmation");
            Settle();
            require(view.IsAttachedToVisualTree() && versions.SequenceEqual(["Forest", "core"]) &&
                Shown<TextBlock>().Any(t => t.Text?.Contains("BuildingCore.jar") == true),
                "Quick install lists the exact file dependency without opening details");
            capture("resource-v2-dependencies");
            click(Shown<Button>().Single(b => b.Content as string == "取消" && b.IsEffectivelyEnabled));
            Wait(() => !Has("同时安装所需前置") && install.IsEffectivelyEnabled, "cancel dependency installation");
            Settle();
            require(!Directory.Exists(Path.Combine(ctx.Instance, "mods")) && offline.Unexpected == 0,
                "Cancelling does not create the mods folder or fetch a file");

            click(Row(projects[1]));
            Wait(() => !view.IsAttachedToVisualTree() && Has("2.4.1"), "open details from the adjacent project row");
            Settle();
            require(versions.SequenceEqual(["Forest", "core", "Lights"]) && Has("复制名称"),
                "The detail path only loads the selected project");
            w.Back();
            Wait(() => view.IsAttachedToVisualTree() && Actions().All(b => b.IsEffectivelyEnabled), "restore filtered results");
            Settle();
            require(requests.Count == submitted && keyword.Text?.Trim() == "建筑" && offline.Unexpected == 0,
                "Returning to the list restores the filters and uses no live services");
            source.SelectedIndex = 0;
            Wait(() => requests.Count > submitted && requests[^1].Query.Source == Source.All, "all providers");
            requests[^1].Reply.SetResult(new(projects, false, ["Builder"]));
            Wait(() => Has(projects[0].Name) && !Shown<MyLoading>().Any(l => l.Running), "partial search results");
            Settle();
            require(!Shown<TextBlock>().Any(t => t.Text?.StartsWith("Builder", StringComparison.Ordinal) == true),
                "A failed provider adds no message above results");
            capture("search-partial");
            int partialCount = requests.Count;
            keyword.Text = "找不到的项目";
            Wait(() => requests.Count > partialCount, "empty partial search");
            requests[^1].Reply.SetResult(new([], false, ["Builder"]));
            Wait(() => Has("未找到匹配的项目"), "standard empty page");
            Settle();
            require(!Shown<TextBlock>().Any(t => t.Text?.StartsWith("Builder", StringComparison.Ordinal) == true),
                "Empty results do not show a provider warning");
            capture("search-empty");
            w.Back();
            Wait(() => !view.IsAttachedToVisualTree() && Has("启动游戏"), "return to home");
            Settle();
        }
        finally
        {
            if (scale == 1.5)
            {
                MainWindow.GlassReducedMotionFixture = reduced;
                owner.Settings.RoundedLayout = wasRounded;
                owner.Settings.CommunityTheme = theme;
                reload.Invoke(w, null);
                Settle();
            }
            data.Delete(true);
        }

        IEnumerable<T> Shown<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        bool Has(string label) => Shown<TextBlock>().Any(t => t.Text == label);
        void Settle() => pump(motion ? 600 : 45);
        void Wait(Func<bool> condition, string step)
        {
            var timer = Stopwatch.StartNew();
            while (!condition() && timer.ElapsedMilliseconds < 4500) pump(8);
            require(condition(), $"Resource filters {scale}x {step}");
        }
    }
}
