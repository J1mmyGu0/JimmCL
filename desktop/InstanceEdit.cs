using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using JimmCL.Desktop.ResourcesUi;

namespace JimmCL.Desktop;

// PageDownloadModify writes to the selected instance. Only replace files owned by this
// edit. Don't copy a game folder, follow directory links or overwrite unrelated mods.
internal sealed class InstanceEdit
{
    internal readonly string Root, Id, Folder, Mods;
    internal readonly byte[] Original;
    internal readonly ResourceFile? FabricApi;
    readonly List<(string Name, byte[] Hash)> apiFiles = [];
    readonly bool shared;
    readonly Dictionary<string,(long Size, DateTime Modified)> installed;

    Dictionary<string,(long, DateTime)> Inventory() => Directory.Exists(Mods)
        ? new DirectoryInfo(Mods).EnumerateFiles("*.jar").ToDictionary(f => f.Name, f => (f.Length, f.LastWriteTimeUtc))
        : [];

    internal void CheckDependents()
    {
        // An edit must not silently break other profiles based on this version.
        foreach (var dir in Directory.EnumerateDirectories(Path.Combine(Root, "versions")))
        {
            if (dir == Folder) continue;
            string id = Path.GetFileName(dir);
            if (!File.Exists(Path.Combine(dir, id + ".json"))) continue;
            try
            {
                string path = ResourceFiles.Resolve(Root, $"versions/{id}/{id}.json");
                var profile = JsonNode.Parse(File.ReadAllBytes(path), documentOptions: new()
                    { AllowTrailingCommas = true, CommentHandling = System.Text.Json.JsonCommentHandling.Skip }) as JsonObject;
                if (string.Equals(profile?["inheritsFrom"]?.ToString(), Id, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(profile?["jar"]?.ToString(), Id, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(id);
            }
            catch (System.Text.Json.JsonException) { } // Unrelated incomplete install.
        }
    }

    internal InstanceEdit(string root, string id, string gameDirectory)
    {
        Root = root;
        Id = ResourceFiles.Leaf(id);
        Folder = ResourceFiles.Resolve(root, "versions/" + Id);
        Original = File.ReadAllBytes(ResourceFiles.Resolve(Folder, Id + ".json"));
        shared = gameDirectory != Folder;
        Mods = ResourceFiles.Resolve(gameDirectory, "mods");
        installed = Inventory();
        List<(ResourceFile File, Version? Number, string? Preview)> candidates = [];
        foreach (string name in installed.Keys)
        {
            using var file = File.OpenRead(ResourceFiles.Resolve(Mods, name));
            JsonObject? metadata;
            try
            {
                using var zip = new ZipArchive(file, ZipArchiveMode.Read, true);
                if (zip.GetEntry("fabric.mod.json") is not { } entry) continue;
                metadata = JsonNode.Parse(ResourceFiles.ReadText(entry)) as JsonObject;
                if (metadata?["id"]?.ToString() != "fabric-api") continue;
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
            {
                // A damaged or unrelated archive isn't an installed component we may replace.
                continue;
            }
            file.Position = 0;
            apiFiles.Add((name, SHA256.HashData(file)));
            string version = metadata["version"]?.ToString().Trim() ?? "";
            var item = new ResourceFile("local", version.Length == 0 ? name : version, name, "", file.Length, "", [], [], "", "", []);
            // The + suffix commonly names the target Minecraft release. It is not
            // part of the API version, and the jar name is only a display fallback.
            var parts = version.Split('+', 2)[0].Split('-', 2);
            string core = parts[0];
            if (core.StartsWith('v') || core.StartsWith('V')) core = core[1..];
            Version? number = Version.TryParse(core, out var parsed)
                ? new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build), Math.Max(0, parsed.Revision)) : null;
            candidates.Add((item, number, parts.Length == 2 ? parts[1] : null));
        }
        // Match the loader list's numeric order, preferring a final release over
        // previews of the same version. Never depend on directory enumeration order.
        FabricApi = candidates.OrderByDescending(c => c.Number)
            .ThenBy(c => c.Preview != null)
            .ThenByDescending(c => c.Preview, StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering))
            .ThenBy(c => c.File.Name, StringComparer.Ordinal)
            .Select(c => c.File).FirstOrDefault();
    }

    static void VerifyApi(string path, byte[] hash)
    {
        using var stream = File.OpenRead(path);
        if (!SHA256.HashData(stream).AsSpan().SequenceEqual(hash))
            throw new IOException("Fabric API changed. Refresh and retry.");
    }

    internal string Destination(string name) => ResourceFiles.Resolve(Root, "versions/" + ResourceFiles.Leaf(name));
    internal JsonObject Metadata() => JsonNode.Parse(Original, documentOptions: new()
    {
        AllowTrailingCommas = true, CommentHandling = System.Text.Json.JsonCommentHandling.Skip
    })!.AsObject();

    internal void Commit(string name, JsonObject metadata, string stage, bool removeApi, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string dest = Destination(name);
        string previous = ResourceFiles.Resolve(Folder, Id + ".json");
        bool rename = name != Id;
        if (rename && (Directory.Exists(dest) || File.Exists(dest))) throw new IOException("Instance already exists.");
        if (!File.ReadAllBytes(previous).AsSpan().SequenceEqual(Original)) throw new IOException("Instance changed. Refresh and retry.");
        if (metadata["inheritsFrom"]?.ToString().Equals(name, StringComparison.OrdinalIgnoreCase) == true)
            throw new InvalidDataException("Circular Minecraft version inheritance.");
        var stagedMods = ResourceFiles.Resolve(stage, "mods");
        List<string> files = [];
        if (Directory.Exists(stagedMods))
        {
            files.AddRange(Directory.GetFiles(stagedMods));
            // LiteLoader places OptiFine in mods/<Minecraft version>/.
            foreach (var folder in Directory.EnumerateDirectories(stagedMods))
            {
                string child = ResourceFiles.Resolve(stagedMods, Path.GetFileName(folder));
                if (Directory.EnumerateDirectories(child).Any()) throw new InvalidDataException("Invalid component path.");
                files.AddRange(Directory.GetFiles(child));
            }
        }
        if (files.Count > 0 || removeApi)
        {
            var now = Inventory();
            if (now.Count != installed.Count || installed.Any(kv => !now.TryGetValue(kv.Key, out var info) || info != kv.Value))
                throw new IOException("Mod list changed. Refresh and retry.");
        }
        if (!rename && files.Count == 0 && (!removeApi || apiFiles.Count == 0) && JsonNode.DeepEquals(metadata, Metadata()))
            return;
        // Preflight every copy before changing anything, including copies that
        // were not chosen for display. Recheck the bytes after each move below.
        if (removeApi)
        {
            foreach (var api in apiFiles)
            {
                ct.ThrowIfCancellationRequested();
                VerifyApi(ResourceFiles.Resolve(Mods, api.Name), api.Hash);
            }
        }
        if (rename && metadata["inheritsFrom"] == null && metadata["clientVersion"] == null && Version.TryParse(Id, out _))
            metadata["clientVersion"] = Id;
        metadata["id"] = name;
        if (rename && metadata["jar"]?.ToString() == Id) metadata["jar"] = name;
        var prepared = ResourceFiles.Resolve(stage, name + ".json");
        File.WriteAllText(prepared, metadata.ToJsonString());
        string backup = ResourceFiles.DirectoryFor(Root, ".jimmcl-backups/" + Guid.NewGuid().ToString("N"));
        // The backup is never inside a disposable staging directory, even if rollback itself fails.
        var moves = new Stack<(string From, string To)>();
        void Move(string from, string to)
        {
            File.Move(from, to, false);
            moves.Push((to, from));
        }
        try
        {
            ct.ThrowIfCancellationRequested();
            if (removeApi)
            {
                foreach (var api in apiFiles)
                {
                    ct.ThrowIfCancellationRequested();
                    string archived = Path.Combine(backup, api.Name);
                    Move(ResourceFiles.Resolve(Mods, api.Name), archived);
                    VerifyApi(archived, api.Hash);
                }
            }
            if (files.Count != 0)
            {
                ResourceFiles.DirectoryFor(shared ? Root : Folder, "mods");
                foreach (string item in files)
                {
                    string leaf = Path.GetFileName(item);
                    if (!ResourceFiles.IsMod(leaf)) throw new InvalidDataException(leaf);
                    string relative = Path.GetRelativePath(stagedMods, item);
                    if (Path.GetDirectoryName(relative) is { Length: > 0 } child)
                        ResourceFiles.DirectoryFor(Mods, child);
                    Move(ResourceFiles.Resolve(stagedMods, relative), ResourceFiles.Resolve(Mods, relative));
                }
            }
            if (rename && File.Exists(ResourceFiles.Resolve(Folder, Id + ".jar")))
                Move(Path.Combine(Folder, Id + ".jar"), ResourceFiles.Resolve(Folder, name + ".jar"));
            string archivedProfile = Path.Combine(backup, Id + ".json");
            Move(previous, archivedProfile);
            if (!File.ReadAllBytes(archivedProfile).AsSpan().SequenceEqual(Original))
                throw new IOException("Instance changed. Refresh and retry.");
            Move(prepared, ResourceFiles.Resolve(Folder, name + ".json"));
            ct.ThrowIfCancellationRequested();
            if (rename) Directory.Move(Folder, dest);
        }
        catch (Exception original)
        {
            List<Exception> failures = [];
            while (moves.TryPop(out var move))
            {
                try { File.Move(move.From, move.To, false); }
                catch (IOException error) { failures.Add(error); }
                catch (UnauthorizedAccessException error) { failures.Add(error); }
            }
            if (failures.Count > 0) throw new AggregateException("Check backup: " + backup, [original, ..failures]);
            throw;
        }
    }
}
