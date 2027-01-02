using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;

internal static class ExtraLoaderChecks
{
    public static void Run(Action<bool, string> require)
    {
        require(LoaderOptions.Category("LegacyFabric") == "legacy-fabric" &&
                LoaderOptions.Category("Cleanroom") == "cleanroom" &&
                LoaderOptions.Category("Quilt") == "quilt", "new loader API category names");
        require(LoaderOptions.CurseForgeId("Quilt") == 5 && LoaderOptions.CurseForgeId("Fabric") == 4 &&
                LoaderOptions.CurseForgeId("LegacyFabric") is null && LoaderOptions.CurseForgeId("Cleanroom") is null,
                "CurseForge loader ids include Quilt and skip unsupported new loaders");
        require(LoaderOptions.AutoFilter("quilt") == "Quilt" && LoaderOptions.AutoFilter("legacy-fabric") == "Fabric" &&
                LoaderOptions.AutoFilter("cleanroom") == "Forge" && LoaderOptions.AutoFilter("fabric") == "Fabric",
                "resource pages auto-filter compatible loaders for new instances");
        require(LoaderOptions.MatchesExclusive(["quilt"], "Quilt") &&
                !LoaderOptions.MatchesExclusive(["fabric", "quilt"], "Quilt") &&
                LoaderOptions.MatchesExclusive(["forge"], "Forge") &&
                !LoaderOptions.MatchesExclusive(["forge", "fabric"], "Forge") &&
                LoaderOptions.MatchesExclusive(["cleanroom"], "Cleanroom") &&
                !LoaderOptions.MatchesExclusive(["cleanroom", "forge"], "Forge") &&
                !LoaderOptions.MatchesExclusive([], "Quilt"),
                "strict loader validation requires an exact singleton loader set");
        var cleanroomSource = CatalogSearch.Sources(
            new Query(Kind.Mod, Source.All, "", [], ["Cleanroom"], []) { StrictLoader = true }, true, true);
        require(!cleanroomSource.Contains(Source.CurseForge) && cleanroomSource.Contains(Source.Modrinth),
            "loaders without a CurseForge mapping never send an unfiltered CurseForge request");
        static JsonNode Json(object value) => JsonSerializer.SerializeToNode(value)!;
        var strictSession = new CatalogSearch(
            new Query(Kind.Mod, Source.Modrinth, "", ["26.1"], ["Quilt"], []) { StrictLoader = true },
            [Source.Modrinth], "en-US", (_, path, _) => path.StartsWith("search?", StringComparison.Ordinal)
                ? Task.FromResult(Json(new
                {
                    hits = new[]
                    {
                        new { project_id = "mixed", title = "Mixed" },
                        new { project_id = "pure", title = "Pure Quilt" }
                    },
                    total_hits = 2
                }))
                : Task.FromResult(Json(new[]
                {
                    new { project_id = "mixed", game_versions = new[] { "26.1" }, loaders = new[] { "fabric", "quilt" } },
                    new { project_id = "pure", game_versions = new[] { "26.1" }, loaders = new[] { "quilt" } }
                })));
        var strictPage = strictSession.ReadAsync(0, CancellationToken.None).GetAwaiter().GetResult();
        require(strictPage.Projects.Select(project => project.Id).SequenceEqual(["pure"]),
            "strict catalog filtering excludes a project that also declares an unselected loader");
        require(GameEngine.SortLoaderVersions([
                    ("0.20.0-beta.9", null), ("0.19.0", null), ("0.21.0", true), ("0.20.0", null)
                ]).SequenceEqual(["0.21.0", "0.20.0", "0.19.0", "0.20.0-beta.9"]),
                "Quilt/Legacy Fabric versions put stable builds first, then descending version order");
        var legacyFile = new ResourceFile("id", "1.0", "Legacy Mod", "https://example.invalid/mod.jar", 1, "",
            ["1.8.9"], ["legacy-fabric"], "2024-01-01", "", []);
        require(legacyFile.Supports("1.8.9", "LegacyFabric") && legacyFile.Supports("1.8.9", "legacy-fabric") &&
                LoaderOptions.LoaderTags(["Fabric", "neoforge", "optimization"]).SequenceEqual(["fabric", "neoforge"]),
                "resource file filters canonicalize LegacyFabric and ignore non-loader categories");

        var dir = Directory.CreateTempSubdirectory("jimmcl-extra-loaders-");
        try
        {
            void Version(string id, string json)
            {
                string folder = Directory.CreateDirectory(Path.Combine(dir.FullName, "versions", id)).FullName;
                File.WriteAllText(Path.Combine(folder, id + ".json"), json);
            }
            Version("1.20.1", """{"id":"1.20.1","type":"release","mainClass":"net.minecraft.client.main.Main","libraries":[]}""");
            Version("1.12.2", """{"id":"1.12.2","type":"release","mainClass":"net.minecraft.client.main.Main","libraries":[]}""");
            Version("quilt-test", """{"id":"quilt-test","inheritsFrom":"1.20.1","libraries":[{"name":"org.quiltmc:quilt-loader:0.24.0"}]}""");
            Version("legacy-test", """{"id":"legacy-test","inheritsFrom":"1.20.1","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"},{"name":"net.legacyfabric:intermediary:1.8.9"}]}""");
            Version("cleanroom-test", """{"id":"cleanroom-test","inheritsFrom":"1.12.2","libraries":[{"name":"net.minecraftforge:forge:14.23.5.2860"},{"name":"com.cleanroommc:cleanroom:0.7.21-alpha:universal"}]}""");
            Version("fabric-test", """{"id":"fabric-test","inheritsFrom":"1.20.1","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"}]}""");
            Version("forge-test", """{"id":"forge-test","inheritsFrom":"1.12.2","libraries":[{"name":"net.minecraftforge:forge:14.23.5.2860"}]}""");
            var engine = new GameEngine(dir.FullName);
            require(engine.Describe("quilt-test") == ("1.20.1", "Quilt"), "Avalonia detects Quilt by quilt-loader library");
            require(engine.Describe("legacy-test") == ("1.20.1", "LegacyFabric"), "Avalonia detects Legacy Fabric by net.legacyfabric library");
            require(engine.Describe("cleanroom-test") == ("1.12.2", "Cleanroom"), "Avalonia detects Cleanroom before Forge");
            require(engine.Describe("fabric-test") == ("1.20.1", "Fabric") && engine.Describe("forge-test") == ("1.12.2", "Forge"),
                "Avalonia still detects plain Fabric and Forge");
            require(engine.LoadersAsync("1.20.1", "Cleanroom", CancellationToken.None).GetAwaiter().GetResult().Count == 0,
                "Cleanroom loader list is empty outside Minecraft 1.12.2");
            string legacyFabricUrl = "";
            var noLegacyBuilds = engine.LoadersAsync("26.2", "LegacyFabric", (url, _) =>
            {
                legacyFabricUrl = url;
                return Task.FromException<JsonNode>(
                    new HttpRequestException("400", null, System.Net.HttpStatusCode.BadRequest));
            }, CancellationToken.None).GetAwaiter().GetResult();
            require(noLegacyBuilds.Count == 0 && legacyFabricUrl ==
                    "https://meta.legacyfabric.net/v2/versions/loader/26.2",
                "an unsupported Minecraft version from Legacy Fabric becomes an empty build list, not a raw HTTP 400");
            bool badRequestStillFails = false;
            try
            {
                engine.LoadersAsync("26.2", "Fabric", (_, _) => Task.FromException<JsonNode>(
                    new HttpRequestException("400", null, System.Net.HttpStatusCode.BadRequest)),
                    CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                badRequestStillFails = true;
            }
            require(badRequestStillFails,
                "Legacy Fabric's unsupported-version mapping must not swallow HTTP 400 from other loaders");
            bool rejected = false;
            try { engine.InstallLoaderAsync("1.20.1", "Cleanroom", "0.7.21-alpha", new Progress<string>(), CancellationToken.None).GetAwaiter().GetResult(); }
            catch (InvalidDataException ex) { rejected = ex.Message.Contains("1.12.2"); }
            require(rejected, "Cleanroom installation rejects Minecraft versions other than 1.12.2 before downloading");

            var releases = GameEngine.ParseCleanroomReleases("""
                [
                  {"tag_name":"0.7.22","draft":false,"assets":[{"name":"cleanroom-0.7.22-installer.jar","browser_download_url":"https://github.com/CleanroomMC/Cleanroom/releases/download/0.7.22/cleanroom-0.7.22-installer.jar","size":1234}]},
                  {"tag_name":"0.7.23","draft":true,"assets":[{"name":"cleanroom-0.7.23-installer.jar","browser_download_url":"https://github.com/CleanroomMC/Cleanroom/releases/download/0.7.23/cleanroom-0.7.23-installer.jar","size":1234}]},
                  {"tag_name":"0.7.21-alpha","draft":false,"assets":[{"name":"other.jar","browser_download_url":"https://github.com/CleanroomMC/Cleanroom/releases/download/0.7.21-alpha/other.jar","size":1},{"name":"cleanroom-0.7.21-alpha-installer.jar","browser_download_url":"https://github.com/CleanroomMC/Cleanroom/releases/download/0.7.21-alpha/cleanroom-0.7.21-alpha-installer.jar","size":999}]},
                  {"tag_name":"bad","draft":false,"assets":[{"name":"cleanroom-bad-installer.jar","browser_download_url":"https://example.invalid/cleanroom-bad-installer.jar","size":1}]}
                ]
                """);
            require(releases.Count == 2 && releases[0].Tag == "0.7.22" && releases[1].Tag == "0.7.21-alpha" &&
                    releases[0].Size == 1234 && releases[1].Size == 999,
                "Cleanroom GitHub releases select installer assets, discard drafts/foreign URLs and sort newest first");

            var libs = new (string Coordinate, bool Extract, string Path)[]
            {
                ("org.lwjgl.lwjgl:lwjgl:2.9.4", false, "lwjgl2.jar"),
                ("org.lwjgl:lwjgl:3.4.3", false, "lwjgl3.jar"),
                ("org.lwjgl:lwjgl:3.4.3:natives-windows", false, "natives3.jar"),
                ("org.lwjgl.lwjgl:lwjgl-platform:2.9.4:natives-windows", true, "old-native.jar"),
                ("com.cleanroommc:lwjgly:2.8.0", false, "lwjgly.jar"),
                ("optifine:OptiFine:1.12.2_HD_U_G5", false, "optifine.jar"),
                ("net.minecraft:client:1.12.2", false, "client-extra.jar")
            };
            require(GameEngine.OrderClasspath(libs).SequenceEqual(["lwjgl3.jar", "natives3.jar", "lwjgly.jar", "optifine.jar", "lwjgl2.jar", "client-extra.jar"]),
                "Cleanroom classpath puts LWJGL3 main/natives first, then lwjgly, then legacy libraries; old natives are excluded");
            require(GameEngine.OrderClasspath([("net.minecraftforge:forge:47.2.0", false, "forge.jar"), ("net.minecraft:client", false, "client.jar")])
                    .SequenceEqual(["forge.jar", "client.jar"]), "non-LWJGL3 classpath order is unchanged");

            string splashFolder = Path.Combine(dir.FullName, "cleanroom-instance");
            GameEngine.DisableCleanroomSplash(splashFolder);
            string splash = Path.Combine(splashFolder, "config", "splash.properties");
            require(File.ReadAllText(splash) == "enabled=false" + Environment.NewLine, "Cleanroom splash file is created disabled");
            File.WriteAllText(splash, "bar=0xCB3D35" + Environment.NewLine + "enabled=true" + Environment.NewLine + "ring=0x..." + Environment.NewLine);
            GameEngine.DisableCleanroomSplash(splashFolder);
            string once = File.ReadAllText(splash);
            require(once.Contains("enabled=false") && once.Contains("bar=0xCB3D35") && once.Contains("ring=0x..."),
                "Cleanroom splash disabling preserves other settings");
            GameEngine.DisableCleanroomSplash(splashFolder);
            require(File.ReadAllText(splash) == once, "Cleanroom splash disabling is idempotent");
            File.WriteAllText(splash, "bar=0xCB3D35" + Environment.NewLine);
            GameEngine.DisableCleanroomSplash(splashFolder);
            require(File.ReadAllText(splash).Contains("enabled=false") && File.ReadAllText(splash).Contains("bar=0xCB3D35"),
                "Cleanroom splash file without enabled key gets it appended");
        }
        finally { try { dir.Delete(true); } catch { } }
    }

    /// <summary>Headless UI check for the new loader filters; uses a fake search provider (no network).</summary>
    public static void RunWindow(Action<bool, string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-loader-ui-");
        MainWindow? window = null;
        try
        {
            LocalState.Save(dir.FullName, new DesktopSettings
            {
                Root = dir.FullName, Language = "zh-CN", Animations = false, UpdateMode = 2
            });
            File.WriteAllBytes(Path.Combine(dir.FullName, MainWindow.LauncherConsentFileName), [1]);
            window = new MainWindow(dir.FullName);
            window.Show();
            var accepted = typeof(MainWindow).GetField("accepted", BindingFlags.Instance | BindingFlags.NonPublic)!;
            void Pump(int ms = 15)
            {
                var until = System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(4);
                } while (until.ElapsedMilliseconds < ms);
            }
            void Wait(Func<bool> ready, string label)
            {
                var until = System.Diagnostics.Stopwatch.StartNew();
                while (!ready() && until.ElapsedMilliseconds < 4000) Pump(8);
                require(ready(), label);
            }
            Wait(() => accepted.GetValue(window) is true, "loader UI headless window accepts its terms");
            var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var queries = new List<Query>();
            var pending = new List<TaskCompletionSource<HitPage>>();
            var pages = new ResourcePages(ctx, (query, _, ct) =>
            {
                queries.Add(query);
                var result = new TaskCompletionSource<HitPage>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending.Add(result);
                return result.Task.WaitAsync(ct);
            }, (_, _) => Task.FromResult(new List<ResourceFile>()));
            var view = pages.Browse();
            _ = window.SwitchPage(view, false, () => { });
            Wait(() => queries.Count == 1, "loader UI starts the default browse query");
            pending[^1].SetResult(new HitPage([], false, []));
            Pump(40);
            Button Toggle(string name) => view.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == name && button.IsEffectivelyVisible);
            CheckBox Choice(string key)
            {
                var menu = view.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "ResourceFilterMenu" && border.IsVisible);
                return menu.GetVisualDescendants().OfType<CheckBox>().Single(box => box.Tag as string == key);
            }
            string? openGroup = null;
            void Open(string group)
            {
                if (openGroup == group && view.GetVisualDescendants().OfType<Border>()
                        .Any(border => border.Name == "ResourceFilterMenu" && border.IsVisible)) return;
                if (openGroup is not null)
                {
                    Toggle(openGroup).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump(30);
                }
                Toggle(group).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(30);
                openGroup = group;
            }

            Open("ResourceVersions");
            Choice("1.20.1").IsChecked = true;
            Open("ResourceLoaders");
            string[] loaderKeys = view.GetVisualDescendants().OfType<CheckBox>()
                .Where(box => box.Tag is string && box.IsVisible).Select(box => (box.Tag as string)!).ToArray();
            require(loaderKeys.Contains("LegacyFabric") && loaderKeys.Contains("Cleanroom") && loaderKeys.Contains("Quilt"),
                "the multi-select loader filter exposes Quilt, Legacy Fabric and Cleanroom");
            Choice("Quilt").IsChecked = true;
            var strict = view.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => (box.Content as string)?.Contains("严格校验") == true);
            strict.IsChecked = true;
            var search = view.GetVisualDescendants().OfType<Button>().First(button => button.Content as string == "搜索");
            search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => queries[^1] is { Kind: Kind.Mod, StrictLoader: true } &&
                queries[^1].Loaders.Contains("Quilt") && queries[^1].Games.Contains("1.20.1"),
                "loader UI submits the Quilt strict query with the selected game version");
            pending[^1].SetResult(new HitPage([], false, []));
            Pump(30);
            Open("ResourceLoaders");
            Choice("Quilt").IsChecked = false;
            Choice("LegacyFabric").IsChecked = true;
            search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => queries[^1].Loaders.SequenceEqual(["LegacyFabric"]) && queries[^1].StrictLoader,
                "loader UI submits the Legacy Fabric strict query");
            pending[^1].SetResult(new HitPage([], false, []));
            Pump(30);
            Open("ResourceLoaders");
            Choice("LegacyFabric").IsChecked = false;
            Choice("Cleanroom").IsChecked = true;
            search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => queries[^1].Loaders.SequenceEqual(["Cleanroom"]) && queries[^1].StrictLoader,
                "loader UI submits the Cleanroom strict query");
            pending[^1].SetResult(new HitPage([], false, []));
        }
        finally
        {
            window?.Close();
            try { dir.Delete(true); } catch { }
        }
    }
}
