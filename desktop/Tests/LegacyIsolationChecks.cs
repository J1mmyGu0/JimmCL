using JimmCL.Desktop;

internal static class LegacyIsolationChecks
{
    public static void Run(Action<bool, string> require)
    {
        var sandbox = Directory.CreateTempSubdirectory("jimmcl-isolation-");
        try
        {
            string root = Directory.CreateDirectory(Path.Combine(sandbox.FullName, ".minecraft")).FullName;
            string Add(string id, string metadata = """{"type":"release","mainClass":"net.minecraft.client.main.Main"}""")
            {
                string path = Directory.CreateDirectory(Path.Combine(root, "versions", id)).FullName;
                File.WriteAllText(Path.Combine(path, id + ".json"), metadata);
                return path;
            }
            string Resolve(string id, int? mode = null, bool? local = null, bool isolate = true) =>
                new DesktopContext.InstanceLocation(root, id, local, mode, isolate).Resolve();
            static string Write(string parent, string subfolder, string name, string contents)
            {
                string path = Path.Combine(Directory.CreateDirectory(Path.Combine(parent, subfolder)).FullName, name);
                File.WriteAllText(path, contents);
                return path;
            }

            var migrated = Add("旧实例");
            const string saved = "VersionArgumentIndieV2:True\r\nVersionArgumentIndieV2:False\r\nVersionArgumentIndie:1\r\n";
            string ini = Write(migrated, "JimmCL", "Setup.ini", saved);
            string pcl = Write(migrated, "PCL", "Setup.ini", "VersionArgumentIndieV2:True");
            var mod = Write(migrated, "mods", "original.jar", "unchanged");
            require(Resolve("旧实例", 4) == root && Resolve("旧实例", 4, true) == migrated,
                "desktop override, last JimmCL V2 value, V1 and PCL precedence");
            require(File.ReadAllText(ini) == saved && File.ReadAllText(pcl) == "VersionArgumentIndieV2:True" &&
                File.ReadAllText(mod) == "unchanged", "reading isolation changed an old profile or mod");
            File.WriteAllText(ini, "VersionArgumentIndieV2:invalid\nVersionArgumentIndie:2");
            require(Resolve("旧实例", 4) == root, "old manual shared choice lost");
            File.WriteAllText(ini, "VersionArgumentIndie:1");
            require(Resolve("旧实例", 0) == migrated && Resolve("旧实例", 0, false) == root,
                "manual old isolation or newer explicit shared choice ignored");
            File.WriteAllText(ini, "Unrelated:0");
            File.WriteAllText(pcl, "VersionArgumentIndieV2=false");
            require(Resolve("旧实例", 4) == root, "PCL-only isolation key ignored");
            File.WriteAllText(pcl, "VersionArgumentIndie:0");
            require(Resolve("旧实例", 0) == migrated, "existing old mods should be kept with the instance");

            var worlds = Add("worlds");
            Directory.CreateDirectory(Path.Combine(worlds, "PCL"));
            Directory.CreateDirectory(Path.Combine(worlds, "saves"));
            Directory.CreateDirectory(Path.Combine(worlds, "mods"));
            require(Resolve("worlds", 0) == root, "empty legacy folders forced isolation");
            string level = Write(worlds, Path.Combine("saves", "World"), "level.dat", "version");
            require(Resolve("worlds", 0) == worlds && !File.Exists(Path.Combine(worlds, "PCL", "Setup.ini")),
                "old version worlds missed or a second launcher configuration was created");

            var vanilla = Add("vanilla");
            var snapshot = Add("preview", """{"type":"snapshot"}""");
            var pack = Add("pack", """{"inheritsFrom":"preview","libraries":[{"name":"net.fabricmc:fabric-loader:0.16"}]}""");
            var optics = Add("graphics", """{"libraries":[{"name":"optifine:OptiFine:1.20"}]}""");
            require(Resolve("vanilla", 0) == root && Resolve("vanilla", 4, isolate: false) == vanilla &&
                Resolve("vanilla", isolate: false) == root, "explicit all, off or old desktop default lost");
            require(Resolve("graphics", 1) == root && Resolve("preview", 1) == root && Resolve("pack", 1) == pack,
                "modded-only mode should exclude standalone OptiFine and snapshots");
            require(Resolve("preview", 2) == snapshot && Resolve("pack", 2) == pack &&
                Resolve("pack", 3) == pack && Resolve("vanilla", 3) == root, "global preview and combined modes");
            Directory.CreateDirectory(Path.Combine(root, "saves", "empty"));
            require(Resolve("vanilla") == vanilla, "empty root worlds incorrectly selected shared storage");
            string shared = Write(root, Path.Combine("saves", "Shared"), "level.dat", "root");
            require(Resolve("vanilla") == root && Resolve("vanilla", 4) == vanilla && Resolve("vanilla", local: true) == vanilla,
                "shared vanilla worlds are the fallback only without an explicit choice");
            require(Resolve("pack") == pack && Resolve("graphics") == optics && Resolve("worlds") == worlds &&
                File.ReadAllText(level) == "version" && File.ReadAllText(shared) == "root", "worlds mixed between instances");
            Write(vanilla, "mods", "mod.jar", "local");
            require(Resolve("vanilla") == vanilla && Resolve("vanilla", 0) == root,
                "desktop-only versions should protect existing data but honor an explicit shared mode");
        }
        finally { sandbox.Delete(true); }
    }
}
