using System.Security.Cryptography;
using JimmCL.Desktop.Game;
using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop.ResourcesUi;

// Every lookup (including transitive dependencies) stays in the original catalogue.
// An install is always for an actual instance, never for the search filter.
internal sealed class ResourceQuickInstall(DesktopContext context,
    Func<Project, CancellationToken, Task<List<ResourceFile>>> versions,
    Func<Source, string, CancellationToken, Task<string>> projectForVersion)
{
    internal enum Mode { Install, Update, Installed, Enable }
    internal sealed record Target(Kind Kind, string Folder, string Game, string Loader);
    internal sealed record Local(string Name, ResourceFile Version, bool Disabled);
    internal sealed record Choice(Mode Mode, Local? Current, ResourceFile Best, ResourceFile[] Older);
    internal sealed record Change(ResourceFile File, Local? Original, bool Enable = false, string? EnableAs = null)
    {
        internal string Name => Enable ? EnableAs ?? Path.GetFileNameWithoutExtension(Original!.Name) : File.Name;
    }

    internal static string FolderName(Kind kind) => kind switch
    {
        Kind.Mod => "mods", Kind.Resourcepack => "resourcepacks", Kind.Shader => "shaderpacks", Kind.World => "saves",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static Target? Locate(DesktopContext.InstanceLocation location, Kind kind)
    {
        if (string.IsNullOrWhiteSpace(location.Version)) return null;
        var engine = new GameEngine(location.Root);
        if (!engine.IsInstalled(location.Version)) return null;
        var (game, loader) = engine.Describe(location.Version);
        if (game.Length == 0 || kind == Kind.Mod && loader is "" or "OptiFine") return null;
        string folder = Resolve(location.Resolve(), FolderName(kind));
        return new(kind, folder, game, kind == Kind.Mod ? loader : "");
    }

    private static bool IsResource(Kind kind, string name) =>
        kind == Kind.Mod ? IsMod(name) : name.EndsWith(".zip", IgnoreCase);

    internal static bool ValidPack(ResourceFile file)
    {
        if (file.FromBuilder || !file.Name.EndsWith(".zip", IgnoreCase)) return false;
        try { Leaf(file.Name); ValidateDownload(file); return true; }
        catch (InvalidDataException) { return false; }
    }

    private static string Active(string name) =>
        name.EndsWith(".disabled", IgnoreCase) || name.EndsWith(".old", IgnoreCase) ? Path.GetFileNameWithoutExtension(name) : name;

    internal static FileInfo[] Scan(Target target) => !Directory.Exists(target.Folder) ? [] :
        new DirectoryInfo(target.Folder).EnumerateFiles()
            .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && IsResource(target.Kind, Active(f.Name)))
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();

    private static async Task<string> Digest(string path, int length, CancellationToken ct)
    {
        if (length == 40) return await Sha1(path, ct);
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA512.HashDataAsync(stream, ct));
    }

    // The filename can change with translation preferences. Only bytes verified
    // against the catalogue identify an existing file that we may move.
    internal async Task<Choice> Inspect(Target target, FileInfo[] local, Project project,
        IReadOnlyList<ResourceFile> files, CancellationToken ct)
    {
        var available = files.Where(f => f.Hash.Length is 40 or 128 && f.Hash.All(Uri.IsHexDigit) &&
            f.FromBuilder == (project.Source == Source.Builder) && IsResource(target.Kind, f.Name)).ToArray();
        var localBySize = local.ToLookup(f => f.Length);
        Local? current = null;
        foreach (var group in available.GroupBy(f => (f.Size, f.Hash.Length)))
        {
            var hashes = group.ToLookup(f => f.Hash, StringComparer.OrdinalIgnoreCase);
            foreach (var disk in group.Key.Size > 0 ? localBySize[group.Key.Size] : local)
            {
                ct.ThrowIfCancellationRequested();
                var hash = await Digest(Resolve(target.Folder, disk.Name), group.Key.Length, ct);
                if (hashes[hash].FirstOrDefault() is not { } found) continue;
                if (current != null && current.Name != disk.Name)
                    throw new IOException(context.T("已安装多个版本，请先在实例中处理。", "Multiple versions are installed. Check the instance first.", "已安裝多個版本，請先在實例中處理。"));
                current = new(disk.Name, found, Active(disk.Name) != disk.Name);
            }
        }

        static DateTimeOffset Published(ResourceFile file) =>
            DateTimeOffset.TryParse(file.Published, out var date) ? date : DateTimeOffset.MinValue;
        var compatible = available.Where(f => f.Supports(target.Game, target.Loader) &&
                ((Uri.TryCreate(f.Url, UriKind.Absolute, out var address) && WebPolicy.IsHttps(address)) || current?.Version.Id == f.Id))
            .OrderByDescending(Published).ThenBy(f => f.Id, StringComparer.Ordinal).ToArray();
        if (compatible.Length == 0 || target.Kind == Kind.Mod && current != null && !current.Version.Supports(target.Game, target.Loader))
            throw new InvalidDataException(project.Name + " · " + context.T("没有兼容的版本", "No compatible version", "沒有相容的版本"));
        var best = compatible[0];
        if (current == null) return new(Mode.Install, null, best, []);
        if (current.Disabled) return new(Mode.Enable, current, current.Version, []);
        if (Published(best) > Published(current.Version) && !best.Hash.Equals(current.Version.Hash, IgnoreCase))
            return new(Mode.Update, current, best, []);
        return new(Mode.Installed, current, current.Version, compatible.Where(f =>
            Published(f) < Published(current.Version) && !f.Hash.Equals(current.Version.Hash, IgnoreCase)).ToArray());
    }

    internal async Task<List<Change>> Plan(Target target, FileInfo[] local, Project project, Change root, CancellationToken ct)
    {
        var changes = new List<Change> { root };
        if (target.Kind != Kind.Mod) return changes;
        // Only follow required edges of the exact selected file. A required edge
        // can pin a version even when the service omitted its project ID.
        var chosen = new Dictionary<string,string>(StringComparer.Ordinal) { [project.Id] = root.File.Id };
        var queue = new Queue<ResourceFile>();
        queue.Enqueue(root.File);
        while (queue.TryDequeue(out var file))
        {
            var required = file.Required.Distinct().ToDictionary(id => id, _ => "");
            foreach (var (projectId, versionId) in file.RequiredVersions)
            {
                ct.ThrowIfCancellationRequested();
                var id = projectId.Length > 0 ? projectId : await projectForVersion(project.Source, versionId, ct);
                if (required.TryGetValue(id, out var pin) && pin.Length > 0 && pin != versionId) throw Conflict(id);
                required[id] = versionId;
            }
            foreach (var (id, pin) in required)
            {
                ct.ThrowIfCancellationRequested();
                if (chosen.TryGetValue(id, out var existing))
                {
                    if (pin.Length > 0 && existing != pin) throw Conflict(id);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(id) || chosen.Count >= 64) throw Conflict(id);
                var dependency = new Project(Kind.Mod, project.Source, id, id, "", "", 0, "", "");
                var releases = await versions(dependency, ct);
                var result = await Inspect(target, local, dependency, releases, ct);
                var selected = result.Current?.Version ?? result.Best;
                if (pin.Length > 0 && pin != selected.Id)
                {
                    // Never silently replace an existing dependency with a different pinned version.
                    if (result.Current != null) throw Conflict(id);
                    selected = releases.FirstOrDefault(f => f.Id == pin && f.Supports(target.Game, target.Loader)
                        && f.FromBuilder == (project.Source == Source.Builder)) ?? throw Conflict(id);
                }
                chosen.Add(id, selected.Id);
                if (result.Current?.Disabled != false) changes.Add(new(selected, result.Current, result.Current != null));
                queue.Enqueue(selected);
            }
        }
        return changes;

        InvalidDataException Conflict(string id) => new(context.T("前置版本冲突或不可用", "Conflicting or unavailable dependency",
            "前置版本衝突或不可用") + " · " + id);
    }

    internal async Task Apply(Target target, FileInfo[] local, IReadOnlyList<Change> changes, CancellationToken ct,
        TaskTransfer? transfer = null)
    {
        var folder = target.Folder;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in changes)
        {
            var name = Leaf(change.Name);
            if (!IsResource(target.Kind, name)) throw new InvalidDataException("Invalid resource filename: " + name);
            if (!names.Add(name) || local.Any(d => d.Name != change.Original?.Name && Active(d.Name).Equals(name, IgnoreCase)))
                throw new IOException("File exists: " + name);
            Resolve(folder, name);
        }
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(folder);
        string staging = TempIn(folder);
        Directory.CreateDirectory(staging);
        try
        {
            var downloads = changes.Count(c => !c.Enable);
            transfer?.BeginBatch(Math.Max(1, downloads), waitForCommit: true);
            foreach (var change in changes.Where(c => !c.Enable))
            {
                string temp = Resolve(staging, change.Name);
                await Fetch(context.Http, change.File, temp, ct, transfer);
                VerifyInstallPack(temp, target.Kind, context);
                // The last file is only complete once the entire transaction
                // (including local hash checks and renames) has committed.
                if (--downloads > 0) transfer?.CompleteFile();
            }
            if (target.Kind is Kind.Shader or Kind.Resourcepack)
                foreach (var enable in changes.Where(c => c.Enable))
                    VerifyInstallPack(Resolve(folder,enable.Original!.Name),target.Kind,context);
            // Abort if an external install, edit, disable or deletion raced the download.
            static (string, long, DateTime) Stamp(FileInfo file) => (file.Name, file.Length, file.LastWriteTimeUtc);
            if (!Scan(target).Select(Stamp).SequenceEqual(local.Select(Stamp))) throw Changed();
            foreach (var change in changes)
                if (change.Original is { } old && !old.Version.Hash.Equals(
                    await Digest(Resolve(folder, old.Name), old.Version.Hash.Length, ct), IgnoreCase)) throw Changed();
            ct.ThrowIfCancellationRequested();

            // A single same-volume commit. Replacements retain their backup on
            // success; failure restores every preceding move in reverse order.
            var undo = new Stack<(string From, string To)>();
            void Move(string from, string to)
            {
                File.Move(from, to);
                undo.Push((to, from));
            }
            try
            {
                foreach (var change in changes)
                {
                    var path = Resolve(folder, change.Name);
                    if (change.Enable) Move(Resolve(folder, change.Original!.Name), path);
                    else
                    {
                        if (change.Original is { } old)
                        {
                            var backup = DirectoryFor(folder, ".jimmcl-backups/" + Guid.NewGuid().ToString("N"));
                            Move(Resolve(folder, old.Name), Resolve(backup, old.Name));
                        }
                        Move(Resolve(staging, change.Name), path);
                    }
                }
            }
            catch
            {
                while (undo.TryPop(out var move)) File.Move(move.From, move.To);
                throw;
            }
            transfer?.CompleteFile();
        }
        finally { Directory.Delete(staging, true); }

        IOException Changed() => new(context.T("文件已变更，请刷新后重试。", "Files changed. Refresh and try again.",
            "檔案已變更，請重新整理後重試。"));
    }
}
