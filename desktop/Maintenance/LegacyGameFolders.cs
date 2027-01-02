using Microsoft.Win32;

namespace JimmCL.Desktop.Maintenance;

// WPF ModMinecraft saves the selection beside the executable, extra folders in
// HKCU and the instance name in the selected game's PCL.ini. Never copy these
// files, probe by writing, or recursively search the user's storage.
internal static class LegacyGameFolders
{
    private static readonly StringComparer Paths = OperatingSystem.IsLinux()
        ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    internal static void Upgrade(DesktopSettings settings, string data, string programFolder, bool fresh)
    {
        if (AppData(data) is not { } appData) return;
        var official = OperatingSystem.IsWindows() ? Path.Combine(appData, ".minecraft")
            : OperatingSystem.IsMacOS() ? Path.Combine(appData, "minecraft")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".minecraft");
        Discover(settings, data, programFolder, fresh, RegistryFolders(), official);
    }

    private static string? RegistryFolders()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\JimmCL", writable: false);
            return key?.GetValue("LaunchFolders", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    internal static void Discover(DesktopSettings settings, string data, string programFolder, bool fresh,
        string? registryFolders, string? official)
    {
        if (settings.LegacyFoldersScanned) return;
        string? appData = AppData(data);
        string source = SetupBase(programFolder, data);
        var prefs = ReadIni(Path.Combine(source, "JimmCL", "Setup.ini"),
            "LaunchFolderSelect", "LaunchFolders", "LaunchVersionSelect", "LaunchArgumentIndieV2", "LaunchArgumentIndie",
            "UiBackgroundOpacity", "UiBackgroundBlur", "UiBackgroundSuit", "UiLogoType", "UiLogoText", "UiMusicVolume",
            "UiCustomType", "UiMusicAuto", "LaunchSkinType", "UiLauncherTheme", "UiLauncherLogo", "UiPresentationLanguage",
            "UiPresentationRegion", "UiGlobalFont", "UiMotdFont", "UiMusicRandom", "UiMusicStop", "UiMusicStart");
        string? Get(string key) => prefs.GetValueOrDefault(key);
        string? selected = Resolve(Get("LaunchFolderSelect"), source, appData);
        string? own = Resolve(Path.Combine(programFolder, "JimmCL", "Minecraft"), programFolder, appData);
        string? roaming = appData == null ? null : Resolve(Path.Combine(appData, "JimmCL", "Minecraft"), programFolder, appData);
        // A vanilla or shared folder is listed, never made active without a previous explicit selection.
        if (fresh)
        {
            if ((selected ?? own ?? roaming) is { } root)
            {
                settings.Root = root;
                settings.Version = SelectedVersion(root, Get("LaunchVersionSelect")) ?? "";
            }
            if (IsolationMode(Get("LaunchArgumentIndieV2"), Get("LaunchArgumentIndie"),
                    prefs.ContainsKey("LaunchVersionSelect")) is int mode)
            {
                settings.IsolationMode = mode;
                settings.Isolate = mode == 4;
            }
            LegacyDirectories.ApplyPresentation(settings, data, programFolder, prefs);
        }
        Add(settings.Folders, selected);
        Add(settings.Folders, own);
        Add(settings.Folders, roaming);
        Add(settings.Folders, Resolve(programFolder, programFolder, appData));
        Add(settings.Folders, Resolve(".minecraft", programFolder, appData));
        Add(settings.Folders, Resolve(official, programFolder, appData));
        foreach (string root in Listed(Get("LaunchFolders"), source, appData)
            .Concat(Listed(registryFolders, programFolder, appData)))
            Add(settings.Folders, root);
        AddPortableGames(settings.Folders, programFolder);
        settings.LegacyFoldersScanned = true;
    }

    // WPF also offered games installed directly under a sibling directory.
    // Only inspect one level and require an installed version, not an empty folder.
    private static void AddPortableGames(List<string> folders, string programFolder)
    {
        if (!RegularDirectory(programFolder) || Path.GetDirectoryName(programFolder) == null) return;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
        };
        try
        {
            foreach (var dir in new DirectoryInfo(programFolder).EnumerateDirectories("*", options).Take(512))
            {
                if (dir.Name.Equals(".horizionminecraft", StringComparison.OrdinalIgnoreCase) ||
                    dir.Name.Equals("PCL", StringComparison.OrdinalIgnoreCase) ||
                    dir.Name.Equals("JimmCL", StringComparison.OrdinalIgnoreCase) ||
                    folders.Contains(dir.FullName, Paths)) continue;
                try
                {
                    var versions = new DirectoryInfo(Path.Combine(dir.FullName, "versions"));
                    if (!versions.Exists || versions.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    foreach (var entry in versions.EnumerateDirectories("*", options).Take(512))
                    {
                        var json = new FileInfo(Path.Combine(entry.FullName, entry.Name + ".json"));
                        if (!json.Exists || json.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                        Add(folders, dir.FullName);
                        break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static bool Add(List<string> folders, string? root)
    {
        if (root == null || folders.Any(f => Paths.Equals(Path.TrimEndingDirectorySeparator(f), root))) return false;
        folders.Add(root);
        return true;
    }

    internal static int? IsolationMode(string? current, string? previous, bool hasOldSelection)
    {
        if (int.TryParse(current, out int mode) && mode is >= 0 and <= 4) return mode;
        if (int.TryParse(previous, out mode) && mode is >= 0 and <= 4) return mode;
        return hasOldSelection ? 0 : null;
    }

    internal static IEnumerable<string> Listed(string? text, string programFolder, string? appData)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 64 * 1024) yield break;
        foreach (var entry in text.Split('|', 257).Take(256))
        {
            int index = entry.IndexOf('>');
            if (index > 0 && Resolve(entry[(index + 1)..], programFolder, appData) is { } root)
                yield return root;
        }
    }

    internal static string? AppData(string data)
    {
        var desktop = new DirectoryInfo(data);
        return Paths.Equals(desktop.Name, "Desktop") && Paths.Equals(desktop.Parent?.Name, "JimmCL")
            ? desktop.Parent?.Parent?.FullName : null;
    }

    private static string SetupBase(string programFolder, string data) =>
        !RegularFile(Path.Combine(programFolder, "JimmCL", "Setup.ini")) && AppData(data) is { } roaming
            ? roaming : programFolder;

    internal static Dictionary<string,string> ReadSetup(string programFolder, string data, params string[] keys) =>
        ReadIni(Path.Combine(SetupBase(programFolder, data), "JimmCL", "Setup.ini"), keys);

    private static Dictionary<string,string> ReadIni(string file, params string[] keys)
    {
        var values = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if (!RegularFile(file)) return values;
        try
        {
            if (new FileInfo(file).Length > 8 * 1024 * 1024) return values;
            foreach (string line in File.ReadLines(file))
            {
                int split = line.IndexOfAny([':', '=']);
                if (split is < 1 or > 128) continue;
                string key = line[..split].Trim();
                if (!keys.Contains(key, StringComparer.OrdinalIgnoreCase)) continue;
                string value = line[(split + 1)..].Trim();
                if (value.Length <= 65536 && !value.Any(char.IsControl)) values[key] = value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { values.Clear(); }
        return values;
    }

    internal static string? SelectedVersion(string root, string? fallback)
    {
        string? id = ReadIni(Path.Combine(root, "PCL.ini"), "Version").GetValueOrDefault("Version") ?? fallback;
        if (string.IsNullOrWhiteSpace(id) || id.Length > 255 || id.EndsWith('.') || id.Any(char.IsControl) ||
            id.IndexOfAny(['/', '\\', ':']) >= 0 || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        return RegularFile(Path.Combine(root, "versions", id, id + ".json")) ? id : null;
    }

    internal static string? Resolve(string? value, string programFolder, string? appData)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value.Any(char.IsControl)) return null;
        string raw = value.Trim().Replace('\\', '/');
        if (raw.StartsWith("//") || raw.StartsWith("$//")) return null;
        string anchor = programFolder;
        if (raw.StartsWith('$')) raw = raw[1..].TrimStart('/');
        else if (raw.StartsWith("%APPDATA%/", StringComparison.OrdinalIgnoreCase))
        {
            if (appData == null) return null;
            anchor = appData;
            raw = raw["%APPDATA%/".Length..];
        }
        else if (Path.IsPathFullyQualified(raw)) anchor = "";
        if (raw.Split('/').Any(p => p.TrimEnd() == "..") || (anchor.Length != 0 && Path.IsPathRooted(raw)) ||
            raw.AsSpan(OperatingSystem.IsWindows() && anchor.Length == 0 ? 2 : 0).Contains(':')) return null;
        try
        {
            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(anchor, raw)));
            if (Path.GetDirectoryName(path) == null || !RegularDirectory(Path.Combine(path, "versions"))) return null;
            return path;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { return null; }
    }

    private static bool RegularFile(string path)
    {
        if (Path.GetDirectoryName(path) is not { } parent || !RegularDirectory(parent)) return false;
        var file = new FileInfo(path);
        return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private static bool RegularDirectory(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//")) return false;
            var root = Path.GetPathRoot(path)!;
            if (OperatingSystem.IsWindows() && new DriveInfo(root).DriveType is not
                (DriveType.Fixed or DriveType.Removable or DriveType.Ram)) return false;
            // Check from the drive down, before touching a child behind a junction.
            string current = root;
            foreach (string segment in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                var directory = new DirectoryInfo(current);
                if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
