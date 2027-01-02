namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    // Both the game's working directory and the resource manager resolve the
    // same instance. The caller has already applied any explicit desktop choice.
    internal bool UsesIsolation(string id, int? mode, bool isolate)
    {
        if (string.IsNullOrEmpty(id)) return false;
        DirectoryInfo version;
        try { version = new(VersionDirectory(id)); }
        catch (InvalidDataException) { return false; }
        if (version.Parent is { } versions && Regular(versions) && Regular(version))
        {
            if (LegacyIsolation(version.FullName) is bool legacy) return legacy;

            // A vanilla .minecraft may have been opened for the first time
            // with worlds in its shared folder. Never change another root's
            // defaults or override a selected mode to use those worlds.
            if (mode == null && isolate && string.Equals(versions.Parent?.Name, ".minecraft", StringComparison.OrdinalIgnoreCase)
                && HasData(home, "saves", requireLevel: true) && !HasInstanceData(version.FullName)
                && ReadLocalProfile(id, Metadata(id)) is { Error: null, Loader: "", Parent: "" })
                return false;
        }
        if (mode is not (1 or 2 or 3))
            return mode switch { 0 => false, 4 => true, _ => isolate };

        bool preview = false;
        LocalProfile? Lookup(string key)
        {
            if (!IsInstalled(key)) return null;
            var profile = ReadLocalProfile(key, Metadata(key));
            preview |= profile.Type is "snapshot" or "special" or "old_alpha" or "old_beta";
            return profile;
        }
        var (_, loader) = Describe(id, Lookup, out _);
        bool modded = loader is not ("" or "OptiFine");
        return mode switch { 1 => modded, 2 => preview, _ => modded || preview };
    }

    // WPF ModMinecraft.McInstance.PathIndie persisted the result in Setup.ini.
    // Read only the isolation keys, leaving both launchers' files untouched.
    static bool? LegacyIsolation(string versionDirectory)
    {
        bool oldInstance = false;
        foreach (string name in new[] { "JimmCL", "PCL" })
        {
            var folder = new DirectoryInfo(Path.Combine(versionDirectory, name));
            if (!Regular(folder)) continue;
            oldInstance = true;
            var ini = new FileInfo(Path.Combine(folder.FullName, "Setup.ini"));
            try
            {
                if (!Regular(ini) || ini.Length > 1024 * 1024) continue;
                bool? current = null, previous = null;
                foreach (string line in File.ReadLines(ini.FullName))
                {
                    int split = line.IndexOfAny([':', '=']);
                    if (split <= 0) continue;
                    var key = line.AsSpan(0, split).Trim();
                    var value = line.AsSpan(split + 1).Trim();
                    if (key.SequenceEqual("VersionArgumentIndieV2"))
                        current = bool.TryParse(value, out bool parsed) ? parsed :
                            value switch { "1" => true, "0" => false, _ => null };
                    else if (key.SequenceEqual("VersionArgumentIndie"))
                        previous = value switch { "1" => true, "2" => false, _ => null };
                }
                if ((current ?? previous) is bool saved) return saved;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        // Only infer from old instances. A desktop-only instance may have
        // leftover files after an intentional switch to a shared game folder.
        return oldInstance && HasInstanceData(versionDirectory) ? true : null;
    }

    static bool HasInstanceData(string version) => HasData(version, "mods") || HasData(version, "saves");

    static bool HasData(string directory, string name, bool requireLevel = false)
    {
        var folder = new DirectoryInfo(Path.Combine(directory, name));
        if (!Regular(folder)) return false;
        try
        {
            if (name == "mods") return folder.EnumerateFiles().Any(Regular);
            return folder.EnumerateDirectories().Any(world =>
                Regular(world) && (!requireLevel || Regular(new FileInfo(Path.Combine(world.FullName, "level.dat")))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    static bool Regular(FileSystemInfo item) => item.Exists && !item.Attributes.HasFlag(FileAttributes.ReparsePoint);
}
