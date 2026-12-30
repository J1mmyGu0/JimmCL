using System.IO.Compression;
using System.Text;
using System.Text.Json;
using JimmCL.Desktop.Maintenance;

namespace JimmCL.Desktop;

internal sealed record LocalWorld(string Version, string Folder, string Name, string Path, DateTime ModifiedUtc);
internal sealed record WorldBookmark(string Version, string Folder, string Name);

// Reads local saves/ folders and keeps a small, removable list of pinned worlds.
// No save contents are modified; launching still happens through the normal game process.
internal static class WorldBookmarks
{
    static readonly object Gate = new();
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    static string FilePath(string dataDir) => Path.Combine(dataDir, "pinned-worlds.json");

    static bool Safe(string value) =>
        value.Length is > 0 and <= 120 && value is not "." and not ".." &&
        value.IndexOfAny(['/', '\\', ':', '\0']) < 0;

    internal static List<WorldBookmark> Load(string dataDir)
    {
        try
        {
            string path = FilePath(dataDir);
            if (!File.Exists(path)) return [];
            var loaded = JsonSerializer.Deserialize<List<WorldBookmark>>(File.ReadAllBytes(path), Options) ?? [];
            return loaded.Where(x => x is not null && Safe(x.Version) && Safe(x.Folder))
                .Select(x => new WorldBookmark(x.Version, x.Folder, string.IsNullOrWhiteSpace(x.Name) ? x.Folder : x.Name.Trim()))
                .GroupBy(x => (x.Version.ToLowerInvariant(), x.Folder.ToLowerInvariant()))
                .Select(g => g.First()).Take(12).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    static void Save(string dataDir, List<WorldBookmark> pins)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            LocalState.Write(FilePath(dataDir), JsonSerializer.SerializeToUtf8Bytes(pins, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static bool IsPinned(IEnumerable<WorldBookmark> pins, string version, string folder) =>
        pins.Any(p => p.Version.Equals(version, StringComparison.OrdinalIgnoreCase) &&
                      p.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));

    internal static void Toggle(string dataDir, string version, string folder, string name)
    {
        if (!Safe(version) || !Safe(folder)) return;
        lock (Gate)
        {
            var pins = Load(dataDir);
            if (IsPinned(pins, version, folder))
                pins.RemoveAll(p => p.Version.Equals(version, StringComparison.OrdinalIgnoreCase) &&
                                    p.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
            else if (pins.Count < 12)
                pins.Add(new(version, folder, string.IsNullOrWhiteSpace(name) ? folder : name.Trim()));
            Save(dataDir, pins);
        }
    }

    internal static List<LocalWorld> Scan(DesktopContext ctx, IEnumerable<string>? versions = null)
    {
        var result = new List<LocalWorld>();
        var ids = (versions ?? ctx.Settings.Instances.Keys.Select(Path.GetFileName).OfType<string>()).Take(60).ToArray();
        if (versions == null)
        {
            try { ids = new Game.GameEngine(ctx.Root).Installed().Take(60).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (string version in ids)
        {
            if (!Safe(version)) continue;
            try
            {
                string instance = InstanceBackups.InstanceDirectory(ctx, version);
                string saves = Path.Combine(instance, "saves");
                if (!Directory.Exists(saves)) continue;
                foreach (var dir in new DirectoryInfo(saves).EnumerateDirectories())
                {
                    var level = Path.Combine(dir.FullName, "level.dat");
                    if (!File.Exists(level)) continue;
                    string? name = null;
                    try { name = ReadLevelName(level); } catch { }
                    if (string.IsNullOrWhiteSpace(name)) name = dir.Name;
                    name = name.Trim();
                    if (name.Length > 60) name = name[..60];
                    result.Add(new(version, dir.Name, name, dir.FullName, dir.LastWriteTimeUtc));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { }
        }
        return result.OrderByDescending(x => x.ModifiedUtc).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    internal static List<LocalWorld> ResolvePinned(DesktopContext ctx, out List<WorldBookmark> pins, out List<LocalWorld> all)
    {
        pins = Load(ctx.Data);
        all = Scan(ctx);
        var lookup = all.GroupBy(x => (x.Version.ToLowerInvariant(), x.Folder.ToLowerInvariant())).ToDictionary(g => g.Key, g => g.First());
        return pins.Select(p => lookup.GetValueOrDefault((p.Version.ToLowerInvariant(), p.Folder.ToLowerInvariant())))
            .Where(x => x is not null).Select(x => x!).ToList();
    }

    static string? ReadLevelName(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new BinaryReader(gzip, Encoding.UTF8, leaveOpen: false);
        if (reader.ReadByte() != 10) return null;
        SkipString(reader);
        return ReadCompound(reader, false, 0);
    }

    static string? ReadCompound(BinaryReader reader, bool inData, int depth)
    {
        if (depth > 8) throw new InvalidDataException("NBT is too deeply nested.");
        string? found = null;
        while (true)
        {
            byte type = reader.ReadByte();
            if (type == 0) return found;
            string name = ReadString(reader);
            if (type == 10)
            {
                var child = ReadCompound(reader, inData || name == "Data", depth + 1);
                if (child is not null && (inData || name == "Data")) found = child;
            }
            else if (type == 8)
            {
                string value = ReadString(reader);
                if (inData && name == "LevelName" && value.Length is > 0 and <= 120) found = value;
            }
            else SkipPayload(reader, type, depth);
        }
    }

    static void SkipPayload(BinaryReader reader, byte type, int depth)
    {
        if (depth > 12) throw new InvalidDataException("NBT is too deeply nested.");
        switch (type)
        {
            case 1: reader.ReadByte(); break;
            case 2: reader.ReadInt16(); break;
            case 3: reader.ReadInt32(); break;
            case 4: reader.ReadInt64(); break;
            case 5: reader.ReadSingle(); break;
            case 6: reader.ReadDouble(); break;
            case 7:
            {
                int length = reader.ReadInt32();
                if (length is < 0 or > 64_000_000) throw new InvalidDataException("Invalid NBT array.");
                SkipBytes(reader, length);
                break;
            }
            case 8: SkipString(reader); break;
            case 9:
            {
                byte element = reader.ReadByte();
                int length = reader.ReadInt32();
                if (length is < 0 or > 1_000_000) throw new InvalidDataException("Invalid NBT list.");
                for (int i = 0; i < length; i++) SkipPayload(reader, element, depth + 1);
                break;
            }
            case 10:
            {
                while (true)
                {
                    byte child = reader.ReadByte();
                    if (child == 0) break;
                    SkipString(reader);
                    SkipPayload(reader, child, depth + 1);
                }
                break;
            }
            case 11:
            {
                int length = reader.ReadInt32();
                if (length is < 0 or > 16_000_000) throw new InvalidDataException("Invalid NBT array.");
                SkipBytes(reader, (long)length * 4);
                break;
            }
            case 12:
            {
                int length = reader.ReadInt32();
                if (length is < 0 or > 8_000_000) throw new InvalidDataException("Invalid NBT array.");
                SkipBytes(reader, (long)length * 8);
                break;
            }
            default: throw new InvalidDataException("Unknown NBT tag.");
        }
    }

    static void SkipBytes(BinaryReader reader, long count)
    {
        if (reader.BaseStream.CanSeek)
        {
            reader.BaseStream.Seek(count, SeekOrigin.Current);
            return;
        }
        long left = count;
        while (left > 0)
        {
            int chunk = (int)Math.Min(left, 8192);
            int read = reader.Read(new byte[chunk], 0, chunk);
            if (read <= 0) throw new EndOfStreamException();
            left -= read;
        }
    }

    static string ReadString(BinaryReader reader)
    {
        int length = reader.ReadUInt16();
        if (length > 4096) throw new InvalidDataException("Invalid NBT string.");
        return Encoding.UTF8.GetString(reader.ReadBytes(length));
    }

    static void SkipString(BinaryReader reader)
    {
        int length = reader.ReadUInt16();
        if (length > 4096) throw new InvalidDataException("Invalid NBT string.");
        SkipBytes(reader, length);
    }
}
