using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop.ResourcesUi;

internal enum PackSection { Game, OptiFine, Mods, DisabledMods, Data, Resources, Shaders, ShaderSettings, Worlds }

// Keys are relative names generated from the instance, never paths supplied by a config file.
// Directory keys represent one world, resource pack or shader pack, not a recursive wildcard.
internal sealed record PackItem(PackSection Section, string Key, bool Directory = false, DateTime Modified = default)
{
    internal string Name => Path.GetFileName(Key);
    internal bool Hosted => !Directory && Section is PackSection.Mods or PackSection.Data or PackSection.Resources or PackSection.Shaders;
    private static bool Eligible(FileSystemInfo info) =>
        !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && !info.Name.StartsWith('.') &&
        !info.Name.Contains('\\') && info.Name != "Quark Programmer Art.zip" &&
        !info.Name.Contains("+ EuphoriaPatches_") && info.Name != "PCL2 Skin.zip";

    internal static List<PackItem> Scan(string instance)
    {
        var result = new List<PackItem>();
        foreach (string path in new[] { "options.txt", "optionsof.txt", "optionsshaders.txt" })
        {
            var option = new FileInfo(Path.Combine(instance, path));
            if (option.Exists && Eligible(option))
                result.Add(new(path == "options.txt" ? PackSection.Game : PackSection.OptiFine, path));
        }
        foreach (string folder in new[] { "mods", "datapacks", "resourcepacks", "texturepacks", "shaderpacks", "saves" })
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
                    "mods" => PackSection.Mods, "datapacks" => PackSection.Data,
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
            if (segments.Any(s => s.StartsWith('.') || s.ToLowerInvariant() is "playerdata" or "stats" or "advancements"
                or "pcl" or "jimmcl" or "accounts" or "logs" or "cache" or "credentials" or "backups" or "passwords" || s.Contains("token", IgnoreCase) || s.Contains("credential", IgnoreCase)
                || s.Contains("password", IgnoreCase) || s.Contains("account", IgnoreCase) || s.Contains("secret", IgnoreCase))) continue;
            string ext = file.Extension.ToLowerInvariant();
            bool allowed = Section switch
            {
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
