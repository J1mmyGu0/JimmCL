// Save import and quick play follow PCL-Community/PCL-CE (Apache-2.0),
// 4deb50b70549534392991a32f63cb2aa6743e2d0. Deletion always retains a restorable copy.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using JimmCL.Desktop.ResourcesUi;
using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop;

internal sealed class InstanceSaveStore(string instance)
{
    internal sealed record World(string Folder, string Name, DateTime Created, DateTime Modified, string? Icon, bool HasLevel);
    internal string Root => Resolve(instance, "saves");
    string Trash => Resolve(instance, ".jimmcl-save-trash");
    internal string OpenRoot()
    {
        if (!Directory.Exists(instance)) throw new DirectoryNotFoundException(instance);
        return DirectoryFor(instance, "saves");
    }

    static bool Plain(FileSystemInfo file) => file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0;
    static bool IsWorld(string folder) =>
        Plain(new FileInfo(Path.Combine(folder, "level.dat"))) || Plain(new FileInfo(Path.Combine(folder, "level.dat_old")));
    static string? Icon(FileInfo icon)
    {
        // Screen untrusted save icons before they reach the UI bitmap decoder.
        try
        {
            if (!Plain(icon) || icon.Length is < 33 or > 1048576) return null;
            using var file = icon.OpenRead();
            Span<byte> header = stackalloc byte[24];
            file.ReadExactly(header);
            return BinaryPrimitives.ReadUInt64BigEndian(header) == 0x89504E470D0A1A0A &&
                BinaryPrimitives.ReadUInt64BigEndian(header[8..]) == 0x0000000D49484452 &&
                BinaryPrimitives.ReadUInt32BigEndian(header[16..]) is > 0 and <= 512 &&
                BinaryPrimitives.ReadUInt32BigEndian(header[20..]) is > 0 and <= 512 ? icon.FullName : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
    static World Describe(DirectoryInfo dir)
    {
        var icon = new FileInfo(Path.Combine(dir.FullName, "icon.png"));
        var dat = new FileInfo(Path.Combine(dir.FullName, "level.dat"));
        return new(dir.FullName, dir.Name, dir.CreationTimeUtc,
            Plain(dat) && dat.LastWriteTimeUtc > dir.LastWriteTimeUtc ? dat.LastWriteTimeUtc : dir.LastWriteTimeUtc,
            Icon(icon), Plain(dat) && dat.Length > 0);
    }
    internal List<World> List(bool removed, CancellationToken ct)
    {
        var result = new List<World>();
        var parent = new DirectoryInfo(removed ? Trash : Root);
        if (!Plain(parent)) return result;
        foreach (var dir in parent.EnumerateDirectories())
        {
            ct.ThrowIfCancellationRequested();
            if (!Plain(dir)) continue;
            if (removed)
            {
                if (!Guid.TryParseExact(dir.Name, "N", out _)) continue;
                foreach (var item in dir.EnumerateDirectories())
                    if (Plain(item) && IsWorld(item.FullName))
                        result.Add(Describe(item) with { Modified = dir.LastWriteTimeUtc });
            }
            else if (IsWorld(dir.FullName)) result.Add(Describe(dir));
        }
        return result;
    }

    internal string Check(string folder)
    {
        var path = Resolve(Root, Path.GetFileName(folder));
        if (path != folder || !IsWorld(path)) throw new IOException("Save changed");
        return path;
    }

    // Respect Minecraft's active session lock, including other launcher processes.
    internal static FileStream? Lock(string world)
    {
        string path = Resolve(world, "session.lock");
        if (!File.Exists(path)) return null;
        var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete);
        try
        {
            if (!OperatingSystem.IsMacOS()) stream.Lock(0, 1);
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    internal string Remove(string folder, World? expected = null)
    {
        Check(folder);
        if (expected != null && expected != Describe(new DirectoryInfo(folder))) throw new IOException("Save changed");
        using (Lock(folder)) { }
        string holder = DirectoryFor(instance, ".jimmcl-save-trash/" + Guid.NewGuid().ToString("N"));
        string destination = Resolve(holder, Path.GetFileName(folder));
        try { Directory.Move(Check(folder), destination); }
        catch { if (!Directory.EnumerateFileSystemEntries(holder).Any()) Directory.Delete(holder); throw; }
        return destination;
    }

    string FreeName(string name)
    {
        string saves = OpenRoot();
        for (int n = 1; n <= 10000; n++)
        {
            var path = Resolve(saves, n == 1 ? name : $"{name} ({n})");
            if (!Directory.Exists(path) && !File.Exists(path)) return path;
        }
        throw new IOException(name);
    }

    internal string Restore(string folder)
    {
        string name = Path.GetFileName(folder);
        string parent = Path.GetFileName(Path.GetDirectoryName(folder))!;
        if (!Guid.TryParseExact(parent, "N", out _) || Resolve(Trash, parent + "/" + name) != folder || !IsWorld(folder))
            throw new IOException("Save changed");
        string destination = FreeName(name);
        Directory.Move(folder, destination);
        try { Directory.Delete(Path.GetDirectoryName(folder)!); } catch (IOException) { }
        return destination;
    }

    internal async Task<string> Import(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string source = Path.GetFullPath(path);
        if (!Directory.Exists(instance) || (File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Invalid save");
        string phase = TempIn(instance);
        string copied, name;
        try
        {
            if (Directory.Exists(source))
            {
                var input = new DirectoryInfo(source);
                if (!IsWorld(source))
                {
                    var nested = input.EnumerateDirectories().Take(2).ToList();
                    if (nested.Count != 1 || !Plain(nested[0]) || !IsWorld(nested[0].FullName)) throw new InvalidDataException("Missing level.dat");
                    input = nested[0];
                }
                if (Path.GetRelativePath(input.FullName, phase).Split(Path.DirectorySeparatorChar)[0] != ".." &&
                    !Path.IsPathRooted(Path.GetRelativePath(input.FullName, phase))) throw new InvalidDataException("Invalid save");
                name = Leaf(input.Name);
                copied = phase;
                using var session = Lock(input.FullName);
                await Copy(input, copied, token);
            }
            else
            {
                if (!source.EndsWith(".zip", IgnoreCase)) throw new InvalidDataException("Invalid save");
                using (var zip = ZipFile.OpenRead(source))
                {
                    if (zip.Entries.Count > 100000 || zip.Entries.Count(e => e.Name == "level.dat") != 1)
                        throw new InvalidDataException("Missing or multiple level.dat");
                    foreach (var entry in zip.Entries)
                    {
                        token.ThrowIfCancellationRequested();
                        var parts = entry.FullName.Replace('\\', '/').TrimEnd('/').Split('/');
                        if (parts.Length > 80 || parts.Any(p => p is "" or "." or ".." || p.Contains(':')))
                            throw new InvalidDataException("Invalid archive path");
                    }
                }
                copied = await Packs.InstallWorld(source, phase, token);
                name = Path.GetFileName(copied);
            }
            _ = InstanceSaveData.Read(copied, token, false);
            token.ThrowIfCancellationRequested();
            string target = FreeName(name);
            Directory.Move(copied, target);
            return target;
        }
        finally { if (Directory.Exists(phase)) Directory.Delete(phase, true); }
    }

    static async Task Copy(DirectoryInfo source, string destination, CancellationToken token)
    {
        long bytes = 0;
        int count = 0;
        async Task Visit(DirectoryInfo dir, string dest, int depth)
        {
            if (depth > 80 || !Plain(dir)) throw new InvalidDataException("Invalid save directory");
            Directory.CreateDirectory(dest);
            foreach (var entry in dir.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (!Plain(entry) || ++count > 100000) throw new InvalidDataException("Invalid save directory");
                if (depth == 0 && entry.Name == "session.lock") continue;
                string target = Resolve(dest, entry.Name);
                if (entry is DirectoryInfo child) { await Visit(child, target, depth + 1); continue; }
                await using var input = File.OpenRead(entry.FullName);
                if (input.Length > 12L * 1024 * 1024 * 1024 - bytes) throw new InvalidDataException("Save too large");
                bytes += input.Length;
                await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await input.CopyToAsync(output, token);
            }
        }
        await Visit(source, destination, 0);
    }

    internal static bool CanPlay(DesktopContext.InstanceLocation location)
    {
        try
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string id = location.Version;
            while (id != "" && seen.Count < 32 && seen.Add(id))
            {
                var path = Resolve(location.Root, $"versions/{Leaf(id)}/{id}.json");
                if (!File.Exists(path) || new FileInfo(path).Length > 8 * 1024 * 1024) break;
                using var json = JsonDocument.Parse(File.ReadAllBytes(path));
                var root = json.RootElement;
                if (root.TryGetProperty("arguments", out var args) && args.TryGetProperty("game", out var game) &&
                    game.EnumerateArray().Any(arg => arg.ValueKind == JsonValueKind.String ? arg.GetString() == "--quickPlaySingleplayer" :
                        arg.ValueKind == JsonValueKind.Object && arg.TryGetProperty("value", out var value) &&
                        (value.ValueKind == JsonValueKind.String && value.GetString() == "--quickPlaySingleplayer" ||
                        value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.String &&
                            v.GetString() == "--quickPlaySingleplayer")))) return true;
                id = root.TryGetProperty("inheritsFrom", out var parent) ? parent.GetString() ?? "" : "";
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return false;
    }
}
