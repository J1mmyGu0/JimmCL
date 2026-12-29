using JimmCL.Desktop;
using JimmCL.Desktop.Maintenance;

internal static class LegacyFolderChecks
{
    public static void Run(Action<bool, string> require)
    {
        var sandbox = Directory.CreateTempSubdirectory("jimmcl-folders-");
        try
        {
            string Folder(params string[] path) => sandbox.CreateSubdirectory(Path.Combine(path)).FullName;
            string Game(string folder, string id)
            {
                var version = Directory.CreateDirectory(Path.Combine(folder, "versions", id));
                File.WriteAllText(Path.Combine(version.FullName, id + ".json"), "{}");
                return folder;
            }

            string program = Folder("portable"), legacy = Folder("portable", "JimmCL");
            string appData = Folder("roaming"), data = Folder("roaming", "JimmCL", "Desktop");
            string vanilla = Game(Folder("roaming", ".minecraft"), "1.21");
            string own = Game(Folder("portable", "JimmCL", "Minecraft"), "older");
            string shared = Game(Folder("portable", ".minecraft"), "shared");
            string selected = Game(Folder("portable", "自定义 游戏"), "我的版本");
            string additional = Game(Folder("custom"), "other");
            string registry = $"extra>{additional}\\|again>{selected}|malformed|missing>$missing\\";
            string setup = Path.Combine(legacy, "Setup.ini");
            string config = "LaunchFolderSelect:$missing\nLaunchFolderSelect=$自定义 游戏\\\n" +
                "LaunchFolders:vanilla>%APPDATA%\\.minecraft\\|local>./.minecraft|escape>$../custom\n" +
                "LaunchArgumentIndie:1\nLaunchArgumentIndieV2:3\nUiLauncherTheme:0\n" +
                "CacheMsRefresh:excluded-value\nLaunchAdvanceRun:excluded-command\n";
            File.WriteAllText(setup, config);
            string index = Path.Combine(selected, "PCL.ini");
            const string selection = "Version:older\nVersion:我的版本\n";
            File.WriteAllText(index, selection);
            File.WriteAllText(Path.Combine(Folder("portable", "PCL"), "Setup.ini"), "LaunchFolderSelect:" + additional);
            require(LocalState.ProgramFolder(data) == null && LocalState.Load(data).Folders.Count == 1,
                "isolated profiles must not discover real host folders or registry settings");

            DesktopSettings Load(string location, string? folders = null, DesktopSettings? existing = null)
            {
                var settings = existing ?? new DesktopSettings();
                LegacyGameFolders.Discover(settings, data, location, existing == null, folders, vanilla);
                settings.Normalize(data);
                return settings;
            }
            var migrated = Load(program, registry);
            require(migrated.Root == selected && migrated.Version == "我的版本" &&
                migrated.Folders.Count == 5 && migrated.Folders.ToHashSet().SetEquals([selected, own, shared, vanilla, additional]),
                "portable selection, per-root version or distinct WPF game list lost");
            require(migrated.IsolationMode == 3 && !migrated.Isolate && migrated.Theme == 0,
                "first-run legacy isolation or presentation lost");
            require(LegacyGameFolders.ReadSetup(program, data, "UiLauncherTheme").Count == 1 &&
                File.ReadAllText(setup) == config && File.ReadAllText(index) == selection &&
                !File.Exists(Path.Combine(vanilla, "launcher_profiles.json")),
                "discovery read unrelated preferences or changed launcher/game data");
            migrated.Folders.Remove(additional);
            LocalState.Save(data, migrated);
            var restored = Load(program, registry, LocalState.Load(data));
            require(!restored.Folders.Contains(additional) && restored.Version == "我的版本" &&
                !File.ReadAllText(Path.Combine(data, "desktop.json")).Contains("excluded-"),
                "removed roots reappeared or private WPF preferences were persisted");

            string offline = Path.Combine(sandbox.FullName, "offline");
            var existing = Load(program, registry, new DesktopSettings
            {
                Root = offline, Folders = [offline], Version = "unmounted", IsolationMode = 4
            });
            require(existing.Root == offline && existing.Version == "unmounted" && existing.Folders.Contains(selected) &&
                existing.IsolationMode == 4 && existing.Theme == 42, "existing desktop choices were overwritten");
            string clean = Folder("clean");
            string sibling = Game(Folder("clean", "unregistered"), "1.20.4");
            Game(Folder("clean", "nested", "too-deep"), "1.20.4");
            Game(Folder("clean", ".horizionminecraft"), "1.20.4");
            Game(Folder("clean", "PCL"), "1.20.4");
            File.WriteAllText(Path.Combine(Folder("clean", "empty", "versions", "1.20.4"), "mismatch.json"), "{}");
            var portable = Load(clean);
            require(portable.Root == Path.Combine(data, ".minecraft") && portable.Folders.Count == 3 &&
                portable.Folders.ToHashSet().SetEquals([portable.Root, vanilla, sibling]),
                "only installed direct siblings and vanilla should be offered without opting into shared folders");
            require(LegacyGameFolders.Resolve("$", shared, appData) == shared &&
                LegacyGameFolders.Resolve(@".\.minecraft\", program, appData) == shared &&
                LegacyGameFolders.Resolve(@"%appdata%\.minecraft", program, appData) == vanilla,
                "portable, relative or roaming paths failed to resolve");
            foreach (string invalid in new[] { "$../custom", @"..\custom", "$" + additional, @"\\server\share",
                @"\\?\C:\", "bad\0path", "%APPDATA%/../custom", legacy })
                require(LegacyGameFolders.Resolve(invalid, program, appData) == null,
                    "non-game, escaping or network path was accepted");
            File.WriteAllText(index, @"Version:..\other");
            require(Load(program).Version == "" && LegacyGameFolders.SelectedVersion(own, "missing") == null,
                "unsafe or absent versions should be ignored");
            File.WriteAllText(index, selection);

            using var context = new DesktopContext(null!, data, existing);
            var plan = LegacyMigration.Scan(legacy, context);
            bool preserved = LegacyMigration.ApplyPreferences(context, plan.Preferences, true, false)
                .Preserved.Contains("Root");
            require(preserved && existing.Root == offline && existing.Version == "unmounted" &&
                plan.Preferences.Root == selected && plan.Preferences.Version == "我的版本",
                "manual import preview changed the active root or lost the legacy version");
            LegacyMigration.ApplyPreferences(context, plan.Preferences, true, true);
            require(existing.Root == offline && existing.Version == "unmounted" && existing.IsolationMode == 4,
                "manual import replaced user choices");

            File.Delete(setup);
            require(Load(program).Root == own, "old JimmCL default ignored or PCL configuration imported");
            File.WriteAllText(Path.Combine(appData, "JimmCL", "Setup.ini"),
                $"LaunchFolderSelect={vanilla}\nLaunchVersionSelect:1.21");
            var roaming = Load(program);
            require(roaming.Root == vanilla && roaming.Version == "1.21" && roaming.IsolationMode == 0,
                "roaming Setup.ini, drive colon, old version selection or pre-V2 isolation fallback lost");

            string link = Path.Combine(clean, "linked");
            try { Directory.CreateSymbolicLink(link, additional); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Windows may require Developer Mode to create links.
                return;
            }
            require(LegacyGameFolders.Resolve(link, clean, appData) == null && !Load(clean).Folders.Contains(link),
                "linked root was followed");
        }
        finally { sandbox.Delete(true); }
    }
}
