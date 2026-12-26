using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop.ResourcesUi;

internal enum PackSection
{
    Game, Personal, OptiFine, Mods, DisabledMods, Data, ModSettings, Maps, Screenshots, Structures,
    Resources, Shaders, ShaderSettings, Worlds, Servers, License, Java, Jei, Emi, Patchouli, Paintings
}

// Keys are relative names generated from the instance, never paths supplied by a config file.
// Directory keys represent one world, resource pack or shader pack, not a recursive wildcard.
internal sealed record PackItem(PackSection Section, string Key, bool Directory = false, DateTime Modified = default,
    string? JavaVersion = null)
{
    internal string Name => Path.GetFileName(Key);
    internal bool Hosted => !Directory && Section is PackSection.Mods or PackSection.Data or PackSection.Resources or PackSection.Shaders;
    internal static bool Eligible(FileSystemInfo info) =>
        !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && !info.Name.StartsWith('.') &&
        !PrivateName(info.Name) &&
        !info.Name.Contains('\\') && info.Name != "Quark Programmer Art.zip" &&
        !info.Name.Contains("+ EuphoriaPatches_") && info.Name != "PCL2 Skin.zip";

    private static bool PrivateName(string name) => System.Text.RegularExpressions.Regex.IsMatch(name,
        @"(?i)authlib|token|credential|password|passwd|account|secret|session|cookie|private[_-]?key|api[_-]?key|oauth|webhook|autologin|auto-login");

    internal static List<PackItem> Scan(string instance, string? javaPath = null)
    {
        var result = new List<PackItem>();
        if (!System.IO.Directory.Exists(instance)) return result;
        if (new DirectoryInfo(instance).Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Symbolic link");
        void Single(string key, PackSection section)
        {
            var file = new FileInfo(Path.Combine(instance, key));
            if (file.Exists && Eligible(file)) result.Add(new(section, key));
        }
        Single("command_history.txt", PackSection.Personal);
        Single("hotbar.nbt", PackSection.Personal);
        Single("servers.dat", PackSection.Servers);
        Single("emi.json", PackSection.Emi);
        Single("patchouli_data.json", PackSection.Patchouli);
        foreach (var file in new DirectoryInfo(instance).EnumerateFiles().Where(Eligible))
            if (Path.GetFileNameWithoutExtension(file.Name).ToLowerInvariant() is "license" or "licence" &&
                file.Extension.ToLowerInvariant() is "" or ".txt" or ".md") result.Add(new(PackSection.License, file.Name));
        void Folder(string key, PackSection section)
        {
            var dir = new DirectoryInfo(Path.Combine(instance, key));
            if (!dir.Exists || !Eligible(dir)) return;
            try { Resolve(instance, key); }
            catch (IOException) { return; }
            if (dir.EnumerateFileSystemInfos().Any(Eligible)) result.Add(new(section, key, true));
        }
        foreach (var key in new[] { "config", "defaultconfigs", "journeymap/config", "journeymap/server" })
            Folder(key, PackSection.ModSettings);
        foreach (var key in new[] { "journeymap/data", "xaero", "XaeroWaypoints", "XaeroWorldMap" })
            Folder(key, PackSection.Maps);
        foreach (var key in new[] { "global_packs", "global_data_packs", "global_resource_packs", "kubejs", "openloader", "scripts", "structures" })
            Folder(key, PackSection.Data);
        Folder("config/jei/world", PackSection.Jei);
        Folder("immersive_paintings", PackSection.Paintings);
        Folder("screenshots", PackSection.Screenshots);
        Folder("schematics", PackSection.Structures);
        Folder("configureddefaults", PackSection.Game);
        if (JavaHome(instance, javaPath) is { } home)
        {
            string release = Resolve(instance, home + "/release");
            string? version = new FileInfo(release).Length <= 65536 ? File.ReadLines(release)
                .FirstOrDefault(line => line.StartsWith("JAVA_VERSION=", StringComparison.Ordinal))?[13..].Trim('"') : null;
            if (version == null || !System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d[\d._+-]{0,29}$")) version = null;
            result.Add(new(PackSection.Java, home, true, JavaVersion: version));
        }
        foreach (string path in new[] { "options.txt", "optionsof.txt", "optionsshaders.txt" })
        {
            var option = new FileInfo(Path.Combine(instance, path));
            if (option.Exists && Eligible(option))
                result.Add(new(path == "options.txt" ? PackSection.Game : PackSection.OptiFine, path));
        }
        foreach (string folder in new[] { "mods", "coremods", "datapacks", "resourcepacks", "texturepacks", "shaderpacks", "saves" })
        {
            var root = new DirectoryInfo(Path.Combine(instance, folder));
            if (!root.Exists || !Eligible(root)) continue;
            Resolve(instance, folder);
            foreach (var entry in root.EnumerateFileSystemInfos().Where(Eligible))
            {
                string key = folder + "/" + entry.Name;
                if (entry is DirectoryInfo directory)
                {
                    if (folder == "saves" && Contains("level.dat"))
                        result.Add(new(PackSection.Worlds, key, true, directory.LastWriteTime));
                    if (folder is "resourcepacks" or "texturepacks" && (Contains("pack.mcmeta") || Contains("pack.txt")))
                        result.Add(new(PackSection.Resources, key, true));
                    if (folder == "shaderpacks" && new DirectoryInfo(Path.Combine(directory.FullName, "shaders")) is { Exists: true } shaders && Eligible(shaders))
                        result.Add(new(PackSection.Shaders, key, true));
                    bool Contains(string name) => new FileInfo(Path.Combine(directory.FullName, name)) is { Exists: true } f && Eligible(f);
                    continue;
                }
                if (folder == "saves") continue;
                if (folder == "mods" && Path.GetExtension(key).ToLowerInvariant() is ".disabled" or ".old" &&
                    IsMod(Path.GetFileNameWithoutExtension(key)))
                    result.Add(new(PackSection.DisabledMods, key));
                else if (IsMod(key)) result.Add(new(folder switch
                {
                    "mods" or "coremods" => PackSection.Mods, "datapacks" => PackSection.Data,
                    "shaderpacks" => PackSection.Shaders, _ => PackSection.Resources
                }, key));
            }
        }
        foreach (var pack in result.Where(i => i.Section == PackSection.Shaders).ToArray())
        {
            var settings = new FileInfo(Path.Combine(instance, pack.Key + ".txt"));
            if (settings.Exists && Eligible(settings)) result.Add(new(PackSection.ShaderSettings, pack.Key + ".txt"));
        }
        return result;
    }

    // Never package a system-wide runtime or walk upward from an arbitrary setting.
    internal static string? JavaHome(string instance, string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured) || !Path.IsPathFullyQualified(configured)) return null;
        var path = Path.GetRelativePath(instance, configured).Replace('\\','/');
        var parts = path.Split('/');
        if (parts.Length < 3 || parts[0] == ".." || Path.IsPathRooted(path) ||
            parts[^2] != "bin" || parts[^1].ToLowerInvariant() is not ("java" or "java.exe" or "javaw.exe" or "javaw")) return null;
        string home = string.Join('/', parts[..^2]);
        try
        {
            if (File.Exists(Resolve(instance, path)) && File.Exists(Resolve(instance, home + "/release")) &&
                System.IO.Directory.Exists(Resolve(instance, home + "/lib"))) return home;
        }
        catch (IOException) { }
        return null;
    }

    // Do not follow symbolic links or recurse into launcher, account or cache folders.
    // A world is an explicit opt-in. Keep server lists, player history and lock files out.
    internal IEnumerable<string> Paths(string instance, CancellationToken ct)
    {
        if (!Directory) { yield return Key; yield break; }
        var root = new DirectoryInfo(Resolve(instance, Key));
        var entries = root.EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 30
        });
        foreach (var file in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (!Eligible(file)) continue;
            string relative = Path.GetRelativePath(root.FullName, file.FullName).Replace('\\', '/');
            var segments = relative.Split('/');
            if (segments.Any(s => s.StartsWith('.') || PrivateName(s) || s.ToLowerInvariant() is "playerdata" or "stats" or "advancements"
                or "pcl" or "jimmcl" or "logs" or "cache" or "backups" or "auth" or "login" or "profiles" or "keys" or "cookies")) continue;
            string ext = file.Extension.ToLowerInvariant();
            bool allowed = Section switch
            {
                PackSection.Game => relative is "options.txt" or "optionsof.txt" or "optionsshaders.txt",
                PackSection.Screenshots or PackSection.Paintings => ext is ".png" or ".jpg" or ".jpeg" or ".webp",
                PackSection.Structures => ext is ".schem" or ".schematic" or ".litematic" or ".nbt",
                PackSection.Maps => ext is ".png" or ".jpg" or ".zip" or ".txt" or ".json" or ".dat" or ".mca" or ".region",
                PackSection.ModSettings or PackSection.Jei =>
                    !(Key == "config" && (relative.StartsWith("jei/world/", IgnoreCase) ||
                        relative.StartsWith("worldedit/", IgnoreCase) && relative != "worldedit/worldedit.properties" ||
                        relative.StartsWith("spark/", IgnoreCase) && relative != "spark/config.json" ||
                        relative.StartsWith("tacz/custom/", IgnoreCase))) &&
                    ext is ".properties" or ".toml" or ".cfg" or ".ini" or ".json" or ".json5" or ".yaml" or ".yml" or ".txt" or ".conf",
                PackSection.Data => !relative.StartsWith("probe/", IgnoreCase) && !relative.StartsWith("exported/", IgnoreCase)
                    && ext is ".js" or ".zs" or ".json" or ".zip" or ".png" or ".nbt" or ".mcmeta" or ".mcfunction",
                PackSection.Java => relative == "release" ||
                    segments[0] == "bin" && (ext is ".exe" or ".dll" || file.Name == "java") ||
                    segments[0] == "lib" && (ext is ".so" or ".dll" or ".dylib" or ".jar" or ".properties" or ".jvm" or ".cfg" or ".dat" or ".jsa"
                        || file.Name is "modules" or "cacerts" or "tzdb.dat" or "classlist" or "jvm.cfg") ||
                    segments[0] == "conf" && ext is ".properties" or ".security" or ".policy" or ".cfg" or ".conf" or ".template",
                PackSection.Worlds => relative is "level.dat" or "icon.png" ||
                    ext is ".mca" or ".mcr" or ".mcc" or ".nbt" ||
                    relative.StartsWith("data/", IgnoreCase) && ext == ".dat" && !file.Name.Equals("servers.dat", IgnoreCase) ||
                    relative.StartsWith("datapacks/", IgnoreCase) && ext == ".zip",
                PackSection.Resources => relative is "pack.mcmeta" or "pack.txt" or "pack.png" ||
                    relative.StartsWith("assets/", IgnoreCase) && ext is ".png" or ".json" or ".mcmeta" or ".lang" or ".ogg" or ".ttf" or ".vsh" or ".fsh" or ".glsl",
                PackSection.Shaders => relative.StartsWith("shaders/", IgnoreCase) &&
                    ext is ".vsh" or ".fsh" or ".gsh" or ".csh" or ".glsl" or ".properties" or ".lang" or ".png" or ".dat",
                _ => false
            };
            if (allowed) yield return Key + "/" + relative;
        }
    }
}
