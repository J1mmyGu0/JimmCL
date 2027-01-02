// JimmCL implementation of PCL Community's save information/editor behavior.
// PCL-Community/PCL-CE, PCL.Core/Minecraft/Saves, Apache-2.0, revision
// 4deb50b70549534392991a32f63cb2aa6743e2d0. No dependency on CE or fNbt.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using JimmCL.Desktop.ResourcesUi;

namespace JimmCL.Desktop;

// Keep only the positions of fields the page understands. All other bytes
// (including mod-specific NBT, lists and modified UTF-8 strings) survive edits.
internal sealed class InstanceSaveData
{
    const int Limit = 64 * 1024 * 1024;
    const int MaxTags = 2_000_000;
    static readonly string[] Names = ["peaceful", "easy", "normal", "hard"];
    readonly record struct Tag(byte Type, int Offset, int Size);
    readonly Dictionary<(string Parent, string Key), Tag> tags = [];
    readonly byte[] bytes;
    readonly byte[] fingerprint;
    readonly CancellationToken token;
    int position, count;
    internal string Source { get; }
    internal bool Fallback => Path.GetFileName(Source) == "level.dat_old";
    internal string? Title => Text("Data", "LevelName");
    internal string? Version => Text("Version", "Name");
    internal int? VersionId => Int("Data", "DataVersion") ?? Int("Version", "Id");
    internal int? Mode => Int("Data", "GameType");
    internal long? Seed { get; private set; }
    internal long? Ticks => Long("Data", "Time");
    internal DateTime? LastPlayed
    {
        get
        {
            long? ms = Long("Data", "LastPlayed");
            return ms is > 0 and <= 253402300799999 ? DateTimeOffset.FromUnixTimeMilliseconds(ms.Value).LocalDateTime : null;
        }
    }
    internal (int X, int Y, int Z)? Spawn
    {
        get
        {
            if (Field("spawn", "pos", 11) is { Size: 16 } tag)
            {
                int At(int offset) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(tag.Offset + offset));
                return (At(4), At(8), At(12));
            }
            if (Int("Data", "SpawnX") is int x && Int("Data", "SpawnY") is int y && Int("Data", "SpawnZ") is int z)
                return (x, y, z);
            return null;
        }
    }
    internal bool Hardcore => Flag("difficulty_settings", "hardcore") ?? Flag("Data", "hardcore") ?? false;
    internal bool? Cheats => Flag("Data", "allowCommands");
    bool CanAddLock => Field("Data", "difficulty_settings", 10) != null &&
        !tags.ContainsKey(("difficulty_settings", "locked"));
    internal bool? Locked => Flag("difficulty_settings", "locked") ?? Flag("Data", "DifficultyLocked") ??
        (CanAddLock ? false : null);
    internal int? Difficulty
    {
        get
        {
            if (Text("difficulty_settings", "difficulty") is { } name)
                return Array.IndexOf(Names, name) is >= 0 and var index ? index : null;
            return Field("Data", "Difficulty", 1) is { } tag && bytes[tag.Offset] <= 3 ? bytes[tag.Offset] : null;
        }
    }
    internal string? MapUrl()
    {
        if (Seed is not long seed || Version is not { Length: > 0 and < 24 } version ||
            !version.All(c => char.IsAsciiDigit(c) || c == '.') || !System.Version.TryParse(version, out var parsed) ||
            parsed.Revision >= 0) return null;
        string suffix = parsed.Major == 1 && parsed.Minor == 21 ? version.Replace('.', '_') : $"{parsed.Major}_{parsed.Minor}";
        return FormattableString.Invariant($"https://www.chunkbase.com/apps/seed-map#seed={seed}&platform=java_{suffix}&dimension=overworld");
    }

    internal static InstanceSaveData Read(string world, CancellationToken ct, bool allowBackup = true)
    {
        InstanceSaveData save;
        try { save = new(ResourceFiles.Resolve(world, "level.dat"), ct); }
        catch (Exception ex) when (allowBackup && ex is InvalidDataException or EndOfStreamException or FileNotFoundException)
        {
            var old = ResourceFiles.Resolve(world, "level.dat_old");
            if (!File.Exists(old)) throw;
            save = new(old, ct);
        }
        save.Seed = save.Long("WorldGenSettings", "seed") ?? save.Long("Data", "RandomSeed");
        if (save.Seed == null)
        {
            try
            {
                string extra = ResourceFiles.Resolve(world, "data/minecraft/world_gen_settings.dat");
                if (File.Exists(extra)) save.Seed = new InstanceSaveData(extra, ct, "data").Long("data", "seed");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
        return save;
    }

    InstanceSaveData(string path, CancellationToken ct, string root = "Data")
    {
        Source = path;
        token = ct;
        ct.ThrowIfCancellationRequested();
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length is < 18 or > Limit) throw Invalid();
        byte[] packed = new byte[input.Length];
        input.ReadExactly(packed);
        fingerprint = SHA256.HashData(packed);
        int length = BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(packed.Length - 4));
        if (length is <= 0 or > Limit) throw Invalid();
        bytes = new byte[length];
        using var stream = new GZipStream(new MemoryStream(packed, false), CompressionMode.Decompress);
        for (int start = 0; start < length; start += 65536)
        {
            ct.ThrowIfCancellationRequested();
            stream.ReadExactly(bytes.AsSpan(start, Math.Min(length - start, 65536)));
        }
        if (stream.ReadByte() != -1 || Take(1)[0] != 10) throw Invalid();
        StringBytes();
        Value(10, 0, "");
        if (position != bytes.Length || Field("", root, 10) is not { Size: > 1 }) throw Invalid();
    }

    static InvalidDataException Invalid() => new("Invalid level.dat");
    ReadOnlySpan<byte> Take(int size)
    {
        if (size < 0 || size > bytes.Length - position) throw Invalid();
        position += size;
        return bytes.AsSpan(position - size, size);
    }
    ReadOnlySpan<byte> StringBytes() => Take(BinaryPrimitives.ReadUInt16BigEndian(Take(2)));
    int Count(int stride = 1)
    {
        int n = BinaryPrimitives.ReadInt32BigEndian(Take(4));
        return n >= 0 && n <= (bytes.Length - position) / stride ? n * stride : throw Invalid();
    }
    void Value(byte type, int depth, string? scope)
    {
        if (depth > 80 || ++count > MaxTags) throw Invalid();
        if ((count & 1023) == 0) token.ThrowIfCancellationRequested();
        switch (type)
        {
            case 1: Take(1); break;
            case 2: Take(2); break;
            case 3 or 5: Take(4); break;
            case 4 or 6: Take(8); break;
            case 7: Take(Count()); break;
            case 8: StringBytes(); break;
            case 9:
                byte item = Take(1)[0];
                int size = Count();
                if (item > 12 || item == 0 && size != 0 || size > MaxTags - count) throw Invalid();
                for (int i = 0; i < size; i++) Value(item, depth + 1, null);
                break;
            case 10:
                while (Take(1)[0] is not 0 and var kind)
                {
                    var raw = StringBytes();
                    var name = scope != null && raw.Length <= 48 ? Encoding.UTF8.GetString(raw) : null;
                    string? child = (scope, name) switch
                    {
                        ("", "Data" or "data") => name,
                        ("Data", "Version" or "WorldGenSettings" or "difficulty_settings" or "spawn") => name,
                        _ => null
                    };
                    int offset = position;
                    Value(kind, depth + 1, kind == 10 ? child : null);
                    if (scope != null && name != null && (tags.Count >= 8192 ||
                        !tags.TryAdd((scope, name), new(kind, offset, position - offset)))) throw Invalid();
                }
                break;
            case 11: Take(Count(4)); break;
            case 12: Take(Count(8)); break;
            default: throw Invalid();
        }
    }
    Tag? Field(string parent, string key, byte type) =>
        tags.TryGetValue((parent, key), out var tag) && tag.Type == type ? tag : null;
    int? Int(string p, string k) => Field(p, k, 3) is { } t ? BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(t.Offset)) : null;
    long? Long(string p, string k) => Field(p, k, 4) is { } t ? BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(t.Offset)) : null;
    bool? Flag(string p, string k) => Field(p, k, 1) is { } t && bytes[t.Offset] <= 1 ? bytes[t.Offset] == 1 : null;
    string? Text(string p, string k)
    {
        if (Field(p, k, 8) is not { Size: <= 2048 } t) return null;
        // Java writeUTF encodes a supplementary character as two three-byte
        // UTF-16 surrogates. Decode those pairs without rewriting the raw tag.
        var source = bytes.AsSpan(t.Offset + 2, t.Size - 2);
        if (!source.Contains((byte)0xed)) return Encoding.UTF8.GetString(source);
        var value = new StringBuilder();
        int start = 0;
        for (int i = 0; i <= source.Length - 6; i++)
        {
            if (source[i] != 0xed || (source[i+1] & 0xf0) != 0xa0 || (source[i+2] & 0xc0) != 0x80 ||
                source[i+3] != 0xed || (source[i+4] & 0xf0) != 0xb0 || (source[i+5] & 0xc0) != 0x80) continue;
            value.Append(Encoding.UTF8.GetString(source[start..i]));
            value.Append((char)(0xd800 | ((source[i+1] & 15) << 6) | (source[i+2] & 63)));
            value.Append((char)(0xdc00 | ((source[i+4] & 15) << 6) | (source[i+5] & 63)));
            start = i + 6;
            i += 5;
        }
        return value.Append(Encoding.UTF8.GetString(source[start..])).ToString();
    }

    internal void Apply(bool? cheats, int? difficulty, bool? locked, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Fallback) throw Invalid();
        var changes = new List<(Tag Field, byte[] Value)>();
        void SetByte(string parent, string key, int value) =>
            changes.Add((Field(parent, key, 1) ?? throw Invalid(), [(byte)value]));
        if (cheats.HasValue && cheats != Cheats) SetByte("Data", "allowCommands", cheats.Value ? 1 : 0);
        if (difficulty is int level && level != Difficulty)
        {
            if (level is < 0 or > 3 || Difficulty == null) throw Invalid();
            if (Field("difficulty_settings", "difficulty", 8) is { } setting)
            {
                var str = Encoding.ASCII.GetBytes(Names[level]);
                changes.Add((setting, [0, (byte)str.Length, .. str]));
            }
            else SetByte("Data", "Difficulty", level);
        }
        if (locked.HasValue && locked != Locked)
        {
            if (Hardcore || Locked == null) throw Invalid();
            if (CanAddLock && Field("Data", "difficulty_settings", 10) is { } settings)
                changes.Add((new Tag(1, settings.Offset + settings.Size - 1, 0),
                    [1, 0, 6, .. "locked"u8, (byte)(locked.Value ? 1 : 0)]));
            else if (Field("difficulty_settings", "locked", 1) != null) SetByte("difficulty_settings", "locked", locked.Value ? 1 : 0);
            else SetByte("Data", "DifficultyLocked", locked.Value ? 1 : 0);
        }
        if (changes.Count == 0) return;
        string folder = Path.GetDirectoryName(Source)!;
        using var worldLock = InstanceSaveStore.Lock(folder);
        string staged = ResourceFiles.TempIn(folder);
        try
        {
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
            {
                int offset = 0;
                foreach (var change in changes.OrderBy(c => c.Field.Offset))
                {
                    gzip.Write(bytes, offset, change.Field.Offset - offset);
                    gzip.Write(change.Value);
                    offset = change.Field.Offset + change.Field.Size;
                }
                gzip.Write(bytes.AsSpan(offset));
            }
            _ = new InstanceSaveData(staged, ct);
            string current = ResourceFiles.Resolve(folder, "level.dat");
            using (var check = File.OpenRead(current))
                if (check.Length > Limit || !SHA256.HashData(check).AsSpan().SequenceEqual(fingerprint)) throw new IOException("Save changed");
            ct.ThrowIfCancellationRequested();
            var backup = ResourceFiles.Resolve(folder, "level.dat_old");
            if (File.Exists(backup))
                backup = Path.Combine(ResourceFiles.DirectoryFor(folder, ".jimmcl-backups"), $"level-{Guid.NewGuid():N}.dat");
            File.Replace(staged, current, backup);
        }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }
}
