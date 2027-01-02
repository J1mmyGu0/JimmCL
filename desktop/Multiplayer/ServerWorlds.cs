using System.Buffers.Binary;
using System.IO.Compression;
using JimmCL.Desktop.Multiplayer.Engine;
using JimmCL.Desktop.ResourcesUi;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

internal static class ServerWorlds
{
    static readonly string[] Dimensions = ["_nether", "_the_end"];
    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "cache","config","crash-reports","defaultconfigs","libraries","logs","mods","plugins","versions",
        "backups","resourcepacks","server.properties","server.jar","jimmcl-server.json","eula.txt",
        "banned-ips.json","banned-players.json","ops.json","whitelist.json","usercache.json","server-icon.png"
    };

    static FileAttributes? Attributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    static void CheckName(string name)
    {
        ResourceFiles.Leaf(name);
        if (name.StartsWith('.') || name.Trim() != name || Reserved.Contains(name) ||
            Dimensions.Any(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Invalid world folder");
    }

    static void CheckDirectory(string path)
    {
        if (Attributes(path) is { } attrs &&
            (attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            throw new InvalidDataException("Invalid world directory or link");
    }

    static void CheckBranch(string path)
    {
        for (DirectoryInfo? dir = new(path); dir != null; dir = dir.Parent) CheckDirectory(dir.FullName);
    }

    static bool HasSave(string path)
    {
        CheckDirectory(path);
        if (!Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any()) return false;
        var level = new FileInfo(Path.Combine(path, "level.dat"));
        if (!level.Exists || level.Attributes.HasFlag(FileAttributes.ReparsePoint) || level.Length == 0)
            throw new InvalidDataException("Missing level.dat");
        return true;
    }

    internal static string PathFor(JimmServerStore store, Profile server, string name)
    {
        CheckName(name);
        string root = store.Folder(server);
        CheckBranch(root);
        string path = Path.Combine(root, name);
        if (!HasSave(path) && name != server.LevelName && Directory.Exists(path))
            throw new InvalidDataException("Invalid world folder");
        return path;
    }

    internal static string BackupFolder(JimmServerStore store, Profile server)
    {
        string path = Path.Combine(store.Folder(server), "backups", "worlds");
        CheckBranch(path);
        return path;
    }

    static bool Contains(string parent, string child)
    {
        string relative = Path.GetRelativePath(parent, child);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static Task<string> ReplaceAsync(JimmServerStore store, Profile server, string source, bool zip, CancellationToken token)
    {
        // Freeze the identity before yielding to the UI. The lease verifies
        // the on-disk profile and server.properties again before any changes.
        var target = new Profile { Id = server.Id, Core = server.Core, Version = server.Version, LevelName = server.LevelName };
        return Task.Run(() => Replace(store, target, source, zip, token), token);
    }

    static string Replace(JimmServerStore store, Profile server, string source, bool zip, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string root = store.Folder(server);
        CheckBranch(root);
        using var guard = store.LockForWorldChange(server);
        string world = PathFor(store, server, server.LevelName);
        string backups = BackupFolder(store, server);
        if (!Path.IsPathFullyQualified(source) || source.StartsWith(@"\\") || source.StartsWith("//", StringComparison.Ordinal) ||
            source.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]).Contains(".."))
            throw new InvalidDataException("Invalid world location");
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        string parent = Path.GetDirectoryName(source) ?? throw new InvalidDataException("Invalid world location");
        CheckBranch(parent);
        if (Contains(source, root) || Contains(root, source) && !Contains(backups, source))
            throw new InvalidDataException("The source overlaps the active server");
        if (Attributes(source) is not { } attrs || attrs.HasFlag(FileAttributes.ReparsePoint) ||
            attrs.HasFlag(FileAttributes.Directory) == zip)
            throw new InvalidDataException("Invalid world source");

        bool split = store.SupportsPlugins(server);
        string[] possible = split ? [.. Dimensions, ""] : [""];
        string stage = ResourceFiles.TempIn(root);
        Directory.CreateDirectory(stage);
        try
        {
            var buffer = new byte[81920];
            string[] parts = zip ? Extract(source, stage, split, buffer, token) : Copy(source, stage, root, split, buffer, token);
            foreach (string suffix in parts)
                ValidateLevel(Path.Combine(stage, "world" + suffix, "level.dat"), buffer, token);
            token.ThrowIfCancellationRequested();
            var old = possible.Where(s => HasSave(world + s)).ToArray();
            // A running external server may hold a lock even outside our own lifecycle.
            foreach (string suffix in old)
            {
                string path = Path.Combine(world + suffix, "session.lock");
                if (Attributes(path) is not { } file) continue;
                if (file.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Invalid session lock");
                using var lease = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            return Publish(stage, world, backups, old, parts, token);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }

#if SOCIAL_HEADLESS_TESTS
    internal static Action? AfterWorldMoveFixture { get; set; }
#endif

    static string Publish(string stage, string world, string backups, string[] old, string[] parts, CancellationToken token)
    {
        string backup = old.Length == 0 ? "" : Path.Combine(backups,
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N")[..8]);
        var moves = new Stack<(string From, string To)>();
        bool created = false;
        void Move(string from, string to)
        {
            token.ThrowIfCancellationRequested();
            Directory.Move(from, to);
            moves.Push((from, to));
#if SOCIAL_HEADLESS_TESTS
            AfterWorldMoveFixture?.Invoke();
#endif
        }

        try
        {
            if (backup.Length > 0)
            {
                if (Attributes(backup) != null) throw new IOException("World backup already exists");
                Directory.CreateDirectory(backup);
                created = true;
                CheckBranch(backup);
            }
            foreach (string suffix in old)
                Move(world + suffix, Path.Combine(backup, Path.GetFileName(world) + suffix));
            foreach (string suffix in parts)
            {
                string destination = world + suffix;
                if (Directory.Exists(destination))
                {
                    if (HasSave(destination)) throw new IOException("World changed during replacement");
                    Move(destination, Path.Combine(stage, "empty" + suffix));
                }
                Move(Path.Combine(stage, "world" + suffix), destination);
            }
            token.ThrowIfCancellationRequested();
            return backup;
        }
        catch (Exception failure)
        {
            // Never recursively delete a backup, even if something else took
            // the original path and prevents a rollback.
            List<Exception> errors = [];
            while (moves.TryPop(out var move))
            {
                try { Directory.Move(move.To, move.From); }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count > 0) throw new AggregateException("Could not restore every world folder. Backup: " + backup,
                new[] { failure }.Concat(errors));
            if (created && Directory.Exists(backup)) Directory.Delete(backup);
            throw;
        }
    }

    static string[] Copy(string source, string stage, string root, bool split, byte[] buffer, CancellationToken token)
    {
        CheckName(Path.GetFileName(source));
        var parts = Dimensions.Where(s => Attributes(source + s) != null).Append("").ToArray();
        if (parts.Length > 1 && !split) throw new InvalidDataException("Unsupported split world");
        foreach (string suffix in parts)
        {
            string folder = source + suffix;
            if (Contains(folder, root) || !HasSave(folder)) throw new InvalidDataException("Missing level.dat");
            var pending = new Stack<(string From, string To)>();
            pending.Push((folder, Path.Combine(stage, "world" + suffix)));
            while (pending.TryPop(out var pair))
            {
                token.ThrowIfCancellationRequested();
                CheckDirectory(pair.From);
                Directory.CreateDirectory(pair.To);
                foreach (var entry in new DirectoryInfo(pair.From).EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Link in world");
                    if (entry.Name.Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = Path.Combine(pair.To, ResourceFiles.Leaf(entry.Name));
                    if (entry is DirectoryInfo) { pending.Push((entry.FullName, path)); continue; }
                    var file = (FileInfo)entry;
                    var modified = file.LastWriteTimeUtc;
                    long length = file.Length;
                    using var input = File.OpenRead(file.FullName);
                    WriteFile(input, path, length, null, buffer, token);
                    file.Refresh();
                    if (file.LastWriteTimeUtc != modified || file.Length != length) throw new IOException("Source world changed");
                }
            }
        }
        return parts;
    }

    // Packs.InstallWorld handles a single client save. Server archives may
    // instead contain three sibling Paper worlds under a common wrapper.
    static string[] Extract(string file, string stage, bool split, byte[] buffer, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(file);
        if (archive.Entries.Count > 100000) throw new InvalidDataException("Too many files");
        long remaining = 12L * 1024 * 1024 * 1024;
        var files = new List<(ZipArchiveEntry Entry, string Path)>();
        var roots = new List<string>();
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            string name = entry.FullName.Replace('\\', '/');
            int type = entry.ExternalAttributes >> 16 & 0xF000;
            if (type is not (0 or 0x4000 or 0x8000) || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                entry.Length > remaining) throw new InvalidDataException("Invalid world archive entry");
            remaining -= entry.Length;
            foreach (string segment in name.TrimEnd('/').Split('/')) ResourceFiles.Leaf(segment);
            if (name.EndsWith('/') || name.StartsWith("__MACOSX/", StringComparison.Ordinal) ||
                name.EndsWith(".DS_Store", StringComparison.OrdinalIgnoreCase)) continue;
            if (Path.GetFileName(name) == "level.dat") roots.Add(name[..^"level.dat".Length]);
            files.Add((entry, name));
        }
        var bases = roots.Where(r => !Dimensions.Any(s => r.EndsWith(s + "/", StringComparison.OrdinalIgnoreCase))).ToArray();
        if (bases.Length != 1) throw new InvalidDataException("Expected one overworld");
        string prefix = bases[0];
        if (prefix != "") CheckName(Path.GetFileName(prefix.TrimEnd('/')));
        var parts = new Dictionary<string, string>(StringComparer.Ordinal) { [prefix] = "" };
        if (prefix.Length > 0)
            foreach (string suffix in Dimensions)
            {
                string other = prefix.TrimEnd('/') + suffix + "/";
                if (split && roots.Contains(other)) parts.Add(other, suffix);
                else if (files.Any(f => f.Path.StartsWith(other, StringComparison.Ordinal)))
                    throw new InvalidDataException("Incomplete split world");
            }
        if (parts.Count != roots.Count || roots.Any(r => !parts.ContainsKey(r)))
            throw new InvalidDataException("Unsupported split world or multiple saves");
        foreach (var (entry, name) in files)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (part, suffix) in parts)
            {
                if (!name.StartsWith(part, StringComparison.Ordinal)) continue;
                if (Path.GetFileName(name).Equals("session.lock", StringComparison.OrdinalIgnoreCase)) break;
                string destination = ResourceFiles.Resolve(Path.Combine(stage, "world" + suffix), name[part.Length..]);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var input = entry.Open();
                WriteFile(input, destination, entry.Length, entry.Crc32, buffer, token);
                break;
            }
        }
        return parts.Values.OrderBy(s => s == "").ToArray();
    }

    static void WriteFile(Stream input, string path, long length, uint? checksum, byte[] buffer, CancellationToken token)
    {
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        uint crc = uint.MaxValue;
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            token.ThrowIfCancellationRequested();
            if ((length -= count) < 0) throw new InvalidDataException("World file size mismatch");
            if (checksum != null) crc = UpdateCrc(crc, buffer.AsSpan(0, count));
            output.Write(buffer, 0, count);
        }
        if (length != 0 || checksum != null && ~crc != checksum) throw new InvalidDataException("Corrupt world file");
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint value = (uint)n;
        for (int i = 0; i < 8; i++) value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
        return value;
    }).ToArray();

    static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes) crc = CrcTable[(crc ^ b) & 255] ^ (crc >> 8);
        return crc;
    }

    // Parse the bounded gzip/NBT envelope, including the complete compound
    // tree. A nonempty file or gzip magic alone does not make a usable save.
    static void ValidateLevel(string path, byte[] buffer, CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length < 18) throw new InvalidDataException("Invalid level.dat");
        stream.Position = stream.Length - 8;
        stream.ReadExactly(buffer.AsSpan(0, 8));
        uint checksum = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(4));
        if (length is 0 or > 64 * 1024 * 1024) throw new InvalidDataException("Invalid level.dat size");
        stream.Position = 0;
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        var data = new byte[length];
        int offset = 0;
        uint crc = uint.MaxValue;
        while (offset < data.Length)
        {
            token.ThrowIfCancellationRequested();
            var chunk = data.AsSpan(offset, Math.Min(buffer.Length, data.Length - offset));
            gzip.ReadExactly(chunk);
            crc = UpdateCrc(crc, chunk);
            offset += chunk.Length;
        }
        if (gzip.ReadByte() != -1 || checksum != ~crc) throw new InvalidDataException("Invalid level.dat checksum");
        var reader = new LevelReader(data, token);
        reader.Validate();
    }

    ref struct LevelReader(ReadOnlySpan<byte> bytes, CancellationToken token)
    {
        ReadOnlySpan<byte> remaining = bytes;
        static InvalidDataException Invalid() => new("Invalid level.dat NBT");
        ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > remaining.Length) throw Invalid();
            var result = remaining[..count];
            remaining = remaining[count..];
            return result;
        }
        ReadOnlySpan<byte> Text() => Take(BinaryPrimitives.ReadUInt16BigEndian(Take(2)));
        int Count()
        {
            int count = BinaryPrimitives.ReadInt32BigEndian(Take(4));
            return count >= 0 && count <= remaining.Length ? count : throw Invalid();
        }

        public void Validate()
        {
            if (Take(1)[0] != 10) throw Invalid();
            Text();
            Value(10, 0);
            if (!remaining.IsEmpty) throw Invalid();
        }

        void Value(byte type, int depth)
        {
            if (depth > 128) throw Invalid();
            token.ThrowIfCancellationRequested();
            switch (type)
            {
                case 1: Take(1); break;
                case 2: Take(2); break;
                case 3 or 5: Take(4); break;
                case 4 or 6: Take(8); break;
                case 7: Take(Count()); break;
                case 8: Text(); break;
                case 9:
                    byte item = Take(1)[0];
                    int length = Count();
                    for (int i = 0; i < length; i++) Value(item, depth + 1);
                    break;
                case 10:
                    bool data = false;
                    while (Take(1)[0] is not 0 and var child)
                    {
                        var name = Text();
                        if (depth == 0 && name.SequenceEqual("Data"u8))
                        {
                            if (data || child != 10 || remaining.IsEmpty || remaining[0] == 0) throw Invalid();
                            data = true;
                        }
                        Value(child, depth + 1);
                    }
                    if (depth == 0 && !data) throw Invalid();
                    break;
                case 11: Take(Count() * 4); break;
                case 12: Take(Count() * 8); break;
                default: throw Invalid();
            }
        }
    }
}
