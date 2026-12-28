using System.Collections;
using System.Reflection;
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
            File.WriteAllBytes(Path.Combine(dir.FullName, "launcher-consent.v1"), [1]);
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
            var combos = view.GetVisualDescendants().OfType<ComboBox>().ToList();
            var game = combos.Single(combo => combo.IsEditable);
            var loader = combos.Single(combo => combo.ItemsSource?.Cast<object>().Count() == 8);
            var source = combos.Single(combo => combo.ItemsSource?.Cast<object>().Count() == 7);
            var strict = view.GetVisualDescendants().OfType<CheckBox>().Single(box => (box.Content as string)?.Contains("严格校验") == true);
            game.Text = "1.20.1";
            Pump(50);
            require(loader.IsEffectivelyVisible, "loader dropdown becomes visible for Modpacks and Mods with a game version");
            string[] loaderLabels = loader.ItemsSource.Cast<object>().Select(item => item.ToString()!).ToArray();
            loader.SelectedIndex = Array.IndexOf(loaderLabels, "Quilt");
            strict.IsChecked = true;
            var search = view.GetVisualDescendants().OfType<Button>().First(button => button.Content as string == "搜索");
            search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => queries.Count == 2, "loader UI submits the Quilt strict query");
            require(queries[^1].Kind == Kind.Mod && queries[^1].Loader == "Quilt" && queries[^1].StrictLoader,
                "headless search UI sends Quilt and StrictLoader through ReadQuery");
            pending[^1].SetResult(new HitPage([], false, []));
            Pump(30);
            string[] sourceLabels = source.ItemsSource.Cast<object>().Select(item => item.ToString()!).ToArray();
            source.SelectedIndex = Array.IndexOf(sourceLabels, "Legacy Fabric");
            search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => queries.Count == 3, "loader UI submits the Legacy Fabric source query");
            require(queries[^1].Source == Source.All && queries[^1].Loader == "LegacyFabric" && queries[^1].StrictLoader,
                "headless search UI uses Legacy Fabric as a source overriding the loader dropdown");
            pending[^1].SetResult(new HitPage([], false, []));
        }
        finally
        {
            window?.Close();
            try { dir.Delete(true); } catch { }
        }
    }
}
