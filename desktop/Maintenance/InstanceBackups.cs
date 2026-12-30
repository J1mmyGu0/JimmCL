using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using JimmCL.Desktop.ResourcesUi;
using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop.Maintenance;

internal sealed record InstanceBackupInfo(string Archive, DateTime Created, bool Automatic, long Bytes);

// Lightweight per-instance safety net: before a game starts, saves/ and config/
// (plus the main options files) are archived under the launcher's data directory.
// A running marker survives abnormal exits so the next launch can offer one-click rollback.
internal static class InstanceBackups
{
    private const int MaxBackups = 5;
    private const long MaxBackupBytes = 4L * 1024 * 1024 * 1024;
    private const int MaxBackupFiles = 100000;
    private static readonly string[] Folders = ["saves", "config"];
    private static readonly string[] Files = ["options.txt", "optionsof.txt", "optionsshaders.txt"];

    public static string InstanceDirectory(DesktopContext context, string id)
    {
        if (id.Length == 0) return context.Instance;
        return context.UsesIsolation(id) ? Path.Combine(context.Root, "versions", Leaf(id)) : context.Root;
    }

    private static string Folder(DesktopContext context, string id) =>
        Path.Combine(context.Data, "instance-backups", Packs.SafeName(id));

    private static string MarkerPath(DesktopContext context, string id) => Path.Combine(Folder(context, id), "running.json");

    public static List<InstanceBackupInfo> List(DesktopContext context, string id)
    {
        var result = new List<InstanceBackupInfo>();
        try
        {
            var folder = new DirectoryInfo(Folder(context, id));
            if (!folder.Exists) return result;
            foreach (var file in folder.EnumerateFiles("*.zip").OrderByDescending(f => f.Name))
            {
                var name = file.Name;
                if (name.Length < 19 || !DateTime.TryParseExact(name[..19], "yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var created)) created = file.LastWriteTime;
                result.Add(new(file.FullName, created, name.Contains("-auto", StringComparison.Ordinal), file.Length));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result;
    }

    public static InstanceBackupInfo? Latest(DesktopContext context, string id) => List(context, id).FirstOrDefault();

    public static async Task<InstanceBackupInfo?> CreateBackup(DesktopContext context, string id, string instanceDir, bool automatic, CancellationToken ct)
    {
        if (!Directory.Exists(instanceDir)) return null;
        var entries = new List<(string Relative, string Full, long Size)>();
        long total = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 30
        };
        foreach (string folder in Folders)
        {
            string root = Path.Combine(instanceDir, folder);
            if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) continue;
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", options))
            {
                ct.ThrowIfCancellationRequested();
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Name.StartsWith('.')) continue;
                if (entries.Count >= MaxBackupFiles) return null;
                string relative = folder + "/" + Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
                if (relative.Split('/').Any(p => p is "" or "." or "..")) continue;
                if (file.Length > MaxBackupBytes - total) return null;
                total += file.Length;
                entries.Add((relative, file.FullName, file.Length));
            }
        }
        foreach (string name in Files)
        {
            string path = Path.Combine(instanceDir, name);
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            long length = new FileInfo(path).Length;
            if (length > MaxBackupBytes - total) return null;
            total += length;
            entries.Add((name, path, length));
        }
        if (entries.Count == 0 || total == 0) return null;

        string folderPath = Folder(context, id);
        Directory.CreateDirectory(folderPath);
        var now = DateTime.Now;
        string stem = now.ToString("yyyyMMdd-HHmmss-fff") + (automatic ? "-auto" : "-manual");
        string archive = Path.Combine(folderPath, stem + ".zip");
        for (int i = 2; File.Exists(archive); i++) archive = Path.Combine(folderPath, $"{stem}-{i}.zip");
        string temp = archive + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                // Record existing empty folders too, so rollback can clear worlds created after launch.
                foreach (string folder in Folders)
                {
                    string root = Path.Combine(instanceDir, folder);
                    if (Directory.Exists(root) && (File.GetAttributes(root) & FileAttributes.ReparsePoint) == 0)
                        zip.CreateEntry(folder + "/");
                }
                foreach (var entry in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var item = zip.CreateEntry(entry.Relative, CompressionLevel.Fastest);
                    await using var input = new FileStream(entry.Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, true);
                    await using var output = item.Open();
                    await input.CopyToAsync(output, ct);
                }
                var manifest = zip.CreateEntry("jimmcl-instance-backup.json");
                await using var stream = manifest.Open();
                await JsonSerializer.SerializeAsync(stream, new
                {
                    format = "jimmcl-instance-backup", version = 1, instance = id,
                    created = now.ToString("O"), automatic, files = entries.Count, bytes = total
                }, cancellationToken: ct);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, archive);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { } }

        foreach (var old in List(context, id).Skip(MaxBackups))
        {
            try { File.Delete(old.Archive); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new InstanceBackupInfo(archive, now, automatic, new FileInfo(archive).Length);
    }

    public static void MarkRunning(DesktopContext context, string id, string? archive, int pid)
    {
        if (string.IsNullOrEmpty(archive)) return;
        try
        {
            Directory.CreateDirectory(Folder(context, id));
            var data = new JsonObject { ["archive"] = archive, ["pid"] = pid, ["started"] = DateTime.Now.ToString("O") };
            File.WriteAllText(MarkerPath(context, id), data.ToJsonString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void MarkExited(DesktopContext context, string id, int pid, int exitCode)
    {
        try
        {
            string marker = MarkerPath(context, id);
            if (!File.Exists(marker)) return;
            if (exitCode == 0)
            {
                File.Delete(marker);
                return;
            }
            var data = JsonNode.Parse(File.ReadAllText(marker)) as JsonObject;
            if (data == null || data["pid"]?.GetValue<int>() != pid) return;
            data["crashed"] = true;
            data["exitCode"] = exitCode;
            File.WriteAllText(marker, data.ToJsonString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
    }

    public static InstanceBackupInfo? PendingCrash(DesktopContext context, string id, string instanceDir)
    {
        _ = instanceDir;
        try
        {
            string marker = MarkerPath(context, id);
            if (!File.Exists(marker)) return null;
            var data = JsonNode.Parse(File.ReadAllText(marker));
            string archive = data?["archive"]?.GetValue<string>() ?? "";
            if (archive.Length == 0 || !File.Exists(archive)) { File.Delete(marker); return null; }
            bool crashed = data?["crashed"]?.GetValue<bool>() == true;
            if (!crashed && data?["pid"] is JsonNode pidNode)
            {
                try
                {
                    using var process = Process.GetProcessById(pidNode.GetValue<int>());
                    if (!process.HasExited) return null; // game is still running
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
            }
            var info = new FileInfo(archive);
            bool automatic = info.Name.Contains("-auto", StringComparison.Ordinal);
            DateTime created = DateTime.TryParseExact(info.Name[..19], "yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed) ? parsed : info.LastWriteTime;
            return new InstanceBackupInfo(archive, created, automatic, info.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public static void DismissCrash(DesktopContext context, string id)
    {
        try { File.Delete(MarkerPath(context, id)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static async Task<int> RestoreAsync(DesktopContext context, string id, string instanceDir, InstanceBackupInfo backup, CancellationToken ct)
    {
        if (!File.Exists(backup.Archive)) throw new FileNotFoundException(backup.Archive);
        string staging = Path.Combine(instanceDir, ".jimmcl-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        int restored = 0;
        try
        {
            using (var zip = ZipFile.OpenRead(backup.Archive))
            {
                if (zip.Entries.Count > MaxBackupFiles + 16) throw new InvalidDataException("Too many backup entries");
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    string norm = entry.FullName.Replace('\\', '/');
                    bool directory = entry.Name.Length == 0;
                    if (directory) norm = norm.TrimEnd('/');
                    string[] parts = norm.Split('/');
                    if (norm.Length == 0 || norm.StartsWith('/') || parts.Any(p => p is "" or "." or "..")) continue;
                    bool allowed = parts.Length == 1 ? Files.Contains(parts[0], StringComparer.OrdinalIgnoreCase)
                        : Folders.Contains(parts[0], StringComparer.OrdinalIgnoreCase);
                    if (!allowed) continue;
                    if (directory)
                    {
                        if (parts.Length == 1 && Folders.Contains(parts[0], StringComparer.OrdinalIgnoreCase))
                            Directory.CreateDirectory(Resolve(staging, parts[0]));
                        continue;
                    }
                    string target = Resolve(staging, norm);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await using var input = entry.Open();
                    await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                    await input.CopyToAsync(output, ct);
                    restored++;
                }
            }
            ct.ThrowIfCancellationRequested();
            // Snapshot current state only after the restore archive has been read, so
            // pruning old backups can never delete the archive we are restoring.
            _ = await CreateBackup(context, id, instanceDir, true, ct);
            foreach (string top in Folders.Concat(Files))
            {
                string source = Path.Combine(staging, top);
                string destination = Path.Combine(instanceDir, top);
                if (!Directory.Exists(source) && !File.Exists(source)) continue;
                if (Directory.Exists(destination)) Directory.Delete(destination, true);
                else if (File.Exists(destination)) File.Delete(destination);
                if (Directory.Exists(source)) Directory.Move(source, destination);
                else File.Move(source, destination);
            }
            return restored;
        }
        finally { try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch (Exception) { } }
    }
}