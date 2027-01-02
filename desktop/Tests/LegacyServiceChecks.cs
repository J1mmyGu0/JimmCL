using JimmCL.Desktop;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.Multiplayer.Engine;
using JimmCL.Desktop.Skins;

internal static class LegacyServiceChecks
{
    public static void Run(Action<bool, string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-legacy-services-");
        MainWindow? window = null;
        try
        {
            string program = root.CreateSubdirectory("旧启动器").FullName;
            string portable = Directory.CreateDirectory(Path.Combine(program, "JimmCL")).FullName;
            string data = Directory.CreateDirectory(Path.Combine(root.FullName, "Roaming", "JimmCL", "Desktop")).FullName;
            string Resolve(string name) => LegacyDirectories.Resolve(data, name, program);
            window = new MainWindow(root.CreateSubdirectory("window").FullName,
                new DesktopSettings { Animations = false, UpdateMode = 2 });
            using var context = new DesktopContext(window, data, new DesktopSettings());
            require(LocalState.ProgramFolder(data) is null, "isolated profile must not discover a real executable");

            string id = Guid.NewGuid().ToString("N");
            string server = Path.Combine(portable, "Servers", id);
            string plugins = Directory.CreateDirectory(Path.Combine(server, "plugins")).FullName;
            string world = Directory.CreateDirectory(Path.Combine(server, "world")).FullName;
            File.WriteAllText(Path.Combine(world, "level.dat"), "unchanged");
            File.WriteAllText(Path.Combine(plugins, "demo.jar.disabled"), "offline fixture");
            File.WriteAllText(Path.Combine(server, "jimmcl-server.json"),
                $$"""{"Id":"{{id}}","Name":"原服务器","Core":"Paper","Version":"1.21.1"}""");
            var servers = new JimmServerStore(Resolve("Servers"));
            var profile = servers.PluginServers().Single();
            require(profile.Name == "原服务器" && servers.Folder(profile) == server &&
                servers.PluginFolder(profile) == plugins &&
                JimmServerPlugins.List(plugins).Single() is { Enabled: false, FileName: "demo.jar.disabled" } &&
                File.ReadAllText(Path.Combine(world, "level.dat")) == "unchanged",
                "legacy server, world and disabled plugin must share one location");

            string skins = Directory.CreateDirectory(Path.Combine(portable, "skins")).FullName;
            string backup = Directory.CreateDirectory(Path.Combine(skins, "backup")).FullName;
            string images = Path.Combine(AppContext.BaseDirectory, "Images", "Skins");
            File.Copy(Path.Combine(images, "Alex.png"), Path.Combine(skins, "old.png"));
            File.WriteAllText(Path.Combine(skins, "old.png.json"), """{"name":"旧衣柜","slim":true}""");
            File.Copy(Path.Combine(images, "Steve.png"), Path.Combine(backup, "previous.png"));
            File.WriteAllText(Path.Combine(backup, "restore.json"), """{"previousSkin":{"variant":"CLASSIC"}}""");
            using var skinContext = new DesktopContext(window, Path.GetDirectoryName(Resolve("skins"))!, new DesktopSettings());
            var wardrobe = new WardrobeStore(skinContext);
            var entries = wardrobe.List();
            require(wardrobe.Folder == skins && entries.Count == 2 &&
                entries.Any(e => e.Name == "旧衣柜" && e.Slim) && entries.Any(e => e.IsBackup && !e.Slim),
                "WPF wardrobe PNG metadata and nested skin backup");

            string horizon = Path.Combine(program, ".horizionminecraft");
            string version = Directory.CreateDirectory(Path.Combine(horizon, "versions", "local-1")).FullName;
            foreach (var binary in new[] { HorizonPlatform.Current.ClientBinary, HorizonPlatform.Current.PrepareBinary })
                File.WriteAllText(Path.Combine(version, binary), "fixture only");
            File.WriteAllText(Path.Combine(version, "research-lock.json"), """{"minecraft":{"version":"26.3"}}""");
            File.WriteAllText(Path.Combine(version, "jimm-horizon.json"),
                """{"buildTag":"nightly-1","name":"旧实例","gameDir":"instances/local-1/game"}""");
            string registry = Path.Combine(horizon, "installed-mods.json");
            File.WriteAllText(registry, """{"mods":{"demo":{"version":"1"}}}""");
            string desktopHorizon = Path.Combine(data, ".horizionminecraft");
            var cache = Directory.CreateDirectory(Path.Combine(desktopHorizon, "cache"));
            File.WriteAllText(Path.Combine(cache.FullName, "horizon-releases.json"), "[]");
            require(Resolve(".horizionminecraft") == horizon,
                "a preview catalog cache must not hide WPF Horizon installations");
            using var horizonContext = new DesktopContext(window, Path.GetDirectoryName(Resolve(".horizionminecraft"))!,
                new DesktopSettings());
            var store = new HorizonStore(horizonContext);
            string secondGame = Directory.CreateDirectory(Path.Combine(portable, "Minecraft")).FullName;
            horizonContext.Settings.Folders.AddRange([secondGame, secondGame]);
            require(store.KnownMinecraftFolders(null, false).Count(p => p == secondGame) == 1 &&
                store.KnownMinecraftFolders(data, true).SequenceEqual([data]),
                "Horizon resources include registered roots once and honor isolated preparation");
            var build = store.GetInstalledBuilds().Single();
            require(store.Root == horizon && build.BuildTag == "nightly-1" && build.MinecraftVersion == "26.3" &&
                build.GameDir == Path.Combine(horizon, "instances", "local-1", "game"),
                "Horizon instances are beside the old executable, outside JimmCL");
            require(store.GetInstalledMods().ContainsKey("demo") && store.GetInstalledMods(build.GameDir).Count == 0 &&
                File.Exists(registry) && !Directory.Exists(store.GameDir),
                "reading the WPF Mod registry must not move it or leak it into isolated instances");
            Directory.CreateDirectory(store.GameDir);
            File.WriteAllText(Path.Combine(store.GameDir, "installed-mods.json"), """{"mods":{}}""");
            require(store.GetInstalledMods().Count == 0, "new shared registry takes priority even when empty");
            var installed = Directory.CreateDirectory(Path.Combine(desktopHorizon, "versions", "local-2"));
            File.WriteAllText(Path.Combine(installed.FullName, "jimm-horizon.json"), "{}");
            require(Resolve(".horizionminecraft") == desktopHorizon,
                "existing desktop Horizon installations take priority over WPF content");

            Guid lunar = Guid.NewGuid();
            var lunarService = new LunarService(context);
            string modsRoot = Path.Combine(root.FullName, "LunarMods");
            var lunarProfile = new LunarProfile(lunar, "Local", "1.21.1", "vanilla-fabric", modsRoot);
            require(lunarService.ModsFolderFor(lunarProfile) == Path.Combine(modsRoot, "fabric-1.21.1"),
                "Lunar profile mods_directory uses the WPF loader and game version convention");
            string ini = Path.Combine(portable, "Setup.ini");
            string original = "SystemJimmHorizonVersion:local-1\nSystemJimmHorizonFavorites:local-1|../other\n" +
                $"SystemJimmLunarFavorites:{lunar:D}|bad\nLaunchAdvanceRun:ignore-me\n";
            File.WriteAllText(ini, original);
            var preferences = new ClientPreferences(context, program);
            require(preferences.HorizonSelectedTag == "local-1" && preferences.HorizonFavorites().SetEquals(["local-1"]) &&
                preferences.LunarFavoriteIds().SetEquals([lunar]) && File.ReadAllText(ini) == original &&
                !File.ReadAllText(Path.Combine(data, "clients-settings.json")).Contains("ignore-me"),
                "import only valid legacy client identifiers and leave Setup.ini intact");
            preferences.Select();
            require(new ClientPreferences(context, program).HorizonSelectedTag.Length == 0,
                "cleared desktop selection must stay cleared");
            File.WriteAllText(ini, $"SystemJimmLunarProfile:{lunar:D}\n");
            using var other = new DesktopContext(window, root.CreateSubdirectory("other").FullName, new DesktopSettings());
            require(new ClientPreferences(other, program).LunarSelectedProfileId == lunar,
                "Lunar selection is a profile ID, never an executable path");
            using var java = new DesktopContext(window, root.CreateSubdirectory("java").FullName,
                new DesktopSettings { Version = "1.21.1" });
            LocalState.Save(java.Data, java.Settings);
            require(new ClientPreferences(java, program).LunarSelectedProfileId == null,
                "an existing Java choice takes priority over a WPF client selection");
        }
        finally
        {
            window?.Close();
            root.Delete(true);
        }
    }
}
