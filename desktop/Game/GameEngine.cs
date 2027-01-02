using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Game;

public sealed record GameAccount(string Name, string Uuid, string AccessToken, string Type = "msa")
{
    public string? AuthServer { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal string? ServiceUsername { get; init; }
    public string Xuid { get; init; } = "";
    public string ClientId { get; init; } = "";
    public override string ToString() => Name;
}

public sealed record GameOptions(string? JavaPath, int MemoryMb, bool Isolate, string ExtraJvm, string ExtraGame)
{
    public string? OfflineSkinPath { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public bool FullScreen { get; init; }
    public string GameTitle { get; init; } = "";
    public string GameInfo { get; init; } = "JimmCL";
    public int GamePriority { get; init; } = 1;
    public bool AutoMemory { get; init; }
    public bool OptimizeMemory { get; init; }
    public string? World { get; init; }
    public string? Server { get; init; }
    public int ServerPort { get; init; } = 25565;
}

public sealed record GameVersion(string Id, string Type)
{
    public DateTimeOffset ReleaseTime { get; init; }
    public override string ToString() => Id;
}

// Version metadata and launch semantics follow JimmCL's PCL ModMinecraft, ModLaunch and ModJava.
public sealed partial class GameEngine(string root)
{
    private const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    private static readonly string[] ManifestUrls =
    [
        ManifestUrl,
        "https://bmclapi2.bangbang93.com/mc/game/version_manifest.json"
    ];
    private static readonly SemaphoreSlim ManifestGate = new(1, 1);
    private static readonly JsonObject?[] cachedManifests = new JsonObject?[3];
    private static volatile int versionSource = 1, fileSource = 1;

    internal static void ConfigureSources(int files, int versions)
    {
        fileSource = files is >= 0 and <= 2 ? files : 1;
        versionSource = versions is >= 0 and <= 2 ? versions : 1;
    }

    private readonly string home = Path.GetFullPath(root);
    private string Versions => Path.Combine(home, "versions");
    private string Libraries => Path.Combine(home, "libraries");
    private string Assets => Path.Combine(home, "assets");
    private string VersionDirectory(string id) => Path.Combine(Versions, FileName(id));
    private string Metadata(string id) => Path.Combine(VersionDirectory(id), id + ".json");
    private string Jar(string id) => Path.Combine(VersionDirectory(id), id + ".jar");
    private static string Os => OperatingSystem.IsWindows() ? "windows" :
        OperatingSystem.IsMacOS() ? "osx" : "linux";
    private static Architecture Arch => RuntimeInformation.ProcessArchitecture;
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    internal bool IsInstalled(string id)
    {
        try { return !string.IsNullOrEmpty(id) && File.Exists(Metadata(id)); }
        catch (InvalidDataException) { return false; }
    }

    private IEnumerable<(DirectoryInfo Folder, FileInfo File)> InstalledFiles(CancellationToken ct = default)
    {
        var versions = new DirectoryInfo(Versions);
        if (!versions.Exists) return [];
        return versions.EnumerateDirectories()
            .Select(dir =>
            {
                ct.ThrowIfCancellationRequested();
                return (Folder: dir, File: new FileInfo(Path.Combine(dir.FullName, dir.Name + ".json")));
            })
            .Where(entry => entry.File.Exists)
            .OrderByDescending(entry => entry.Folder.LastWriteTimeUtc);
    }

    public IEnumerable<string> Installed() => InstalledFiles().Select(entry => entry.Folder.Name);

    private sealed record LocalProfile(string Minecraft, string Loader, string Parent, string Type,
        bool HasMainClass, string? Error = null);

    private static LocalProfile ReadLocalProfile(string id, string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var profile = JsonNode.Parse(file, documentOptions: ReadOptions)?.AsObject()
                ?? throw new InvalidDataException("Empty Minecraft metadata.");
            string game = profile["clientVersion"]?.ToString() ?? profile["id"]?.ToString() ?? id;
            string loader = "";
            if (profile["libraries"] is JsonArray libraries)
            {
                var names = libraries.OfType<JsonObject>().Select(x => x["name"]?.ToString() ?? "").ToArray();
                bool Has(string name) => names.Any(value => value.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase));
                bool legacyFabric = names.Any(value => value.StartsWith("net.legacyfabric:", StringComparison.OrdinalIgnoreCase)) ||
                                    id.StartsWith("legacyfabric-", StringComparison.OrdinalIgnoreCase);
                bool cleanroom = names.Any(value => value.Contains("cleanroommc", StringComparison.OrdinalIgnoreCase)) ||
                                 id.StartsWith("cleanroom-", StringComparison.OrdinalIgnoreCase);
                loader = Has("org.quiltmc:quilt-loader") ? "Quilt" :
                    Has("net.fabricmc:fabric-loader") ? (legacyFabric ? "LegacyFabric" : "Fabric") :
                    cleanroom ? "Cleanroom" :
                    Has("net.neoforged:neoforge") || Has("net.neoforged:forge") ? "NeoForge" :
                    Has("net.minecraftforge:forge") || Has("net.minecraftforge:fmlloader") ? "Forge" :
                    Has("com.mumfrey:liteloader") ? "LiteLoader" :
                    Has("optifine:OptiFine") ? "OptiFine" : "";
                // PCL also writes merged profiles without an inheritsFrom property.
                if (loader == "Forge" && profile["clientVersion"] is null)
                {
                    string? coordinate = names.FirstOrDefault(x => x.StartsWith("net.minecraftforge:forge:", StringComparison.Ordinal));
                    if (coordinate is not null) game = coordinate.Split(':')[2].Split('-')[0];
                }
            }
            return new(game, loader, profile["inheritsFrom"]?.ToString() ?? "", profile["type"]?.GetValue<string>() ?? "release",
                !string.IsNullOrWhiteSpace(profile["mainClass"]?.GetValue<string>()));
        }
        catch (Exception error) when (error is JsonException or IOException or InvalidDataException or
                                      UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return new(id, "", "", "", false, error.Message);
        }
    }

    // Inspect local parents only. Pack instances inherit their loader, which in turn inherits vanilla.
    public (string Minecraft, string Loader) Describe(string id) =>
        Describe(id, key => IsInstalled(key) ? ReadLocalProfile(key, Metadata(key)) : null, out _);

    private static (string Minecraft, string Loader) Describe(string id, Func<string,LocalProfile?> lookup,
        out bool hasMainClass)
    {
        string game = id, loader = "";
        hasMainClass = false;
        var seen = new HashSet<string>();
        while (!string.IsNullOrWhiteSpace(id) && seen.Count < 32 && seen.Add(id))
        {
            game = id;
            var profile = lookup(id);
            if (profile == null) break;
            hasMainClass |= profile.HasMainClass;
            game = profile.Minecraft;
            if (loader.Length == 0) loader = profile.Loader;
            id = profile.Parent;
        }
        return (game, loader);
    }

    private static string FileName(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value is "." or ".." ||
            value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            value.IndexOfAny(['/', '\\', ':']) >= 0 || value != value.TrimEnd(' ', '.'))
            throw new InvalidDataException($"Invalid Minecraft file name: {value}");
        return value;
    }

    private static string RelativeFile(string parent, string relative)
    {
        var parts = relative.Replace('\\', '/').Split('/');
        foreach (string part in parts) FileName(part);
        return Path.Combine(parent, Path.Combine(parts));
    }

    private static async Task<JsonObject> ReadAsync(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        var node = await JsonNode.ParseAsync(file, documentOptions: ReadOptions, cancellationToken: ct).ConfigureAwait(false);
        return node?.AsObject() ?? throw new InvalidDataException($"Empty Minecraft metadata: {path}");
    }

    private static async Task WriteProfileAsync(string path, JsonObject metadata, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            await File.WriteAllTextAsync(temp, metadata.ToJsonString(), ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: false);
        }
        finally { File.Delete(temp); }
    }

    // Keep independent Mojang/BMCLAPI preferences. Cache each policy’s
    // successful manifest so FetchVersionAsync reuses the same source URLs.
    private static async Task<JsonObject> LoadManifestAsync(CancellationToken ct)
    {
        int source = versionSource;
        if (Volatile.Read(ref cachedManifests[source]) is { } ready) return ready;
        await ManifestGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref cachedManifests[source]) is { } cached) return cached;
            Exception? last = null;
            foreach (string url in source == 0 ? ManifestUrls.Reverse() : ManifestUrls)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(source == 1 ? 8 : 20));
                try
                {
                    var manifest = (await JsonFromAsync(url, timeout.Token).ConfigureAwait(false)).AsObject();
                    var versions = manifest["versions"] as JsonArray;
                    if (versions is null || versions.Count == 0)
                        throw new InvalidDataException("Empty Minecraft version manifest.");
                    Volatile.Write(ref cachedManifests[source], manifest);
                    return manifest;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                    or IOException or InvalidDataException or JsonException)
                {
                    last = ex;
                }
            }
            throw last ?? new IOException("Minecraft version manifest is unavailable.");
        }
        finally { ManifestGate.Release(); }
    }

    public async Task<IReadOnlyList<GameVersion>> CatalogAsync(CancellationToken ct)
    {
        var manifest = await LoadManifestAsync(ct).ConfigureAwait(false);
        return manifest["versions"]!.AsArray().Select(entry => new GameVersion(
            entry!["id"]!.ToString(), entry["type"]!.ToString())
        {
            ReleaseTime = DateTimeOffset.TryParse(entry["releaseTime"]?.ToString(), out var date) ? date : default
        }).ToList();
    }

    private async Task FetchVersionAsync(string id, CancellationToken ct, TaskTransfer? transfer)
    {
        var manifest = await LoadManifestAsync(ct).ConfigureAwait(false);
        var entry = manifest["versions"]!.AsArray().FirstOrDefault(n => n?["id"]?.ToString() == id)
            ?? throw new InvalidDataException($"Version or parent not found: {id}");
        await FetchAsync(Artifact.From(entry, Metadata(id)), true, ct, transfer: transfer).ConfigureAwait(false);
    }

    private async Task<List<JsonObject>> ResolveAsync(string id, CancellationToken ct, TaskTransfer? transfer)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var chain = new List<JsonObject>();
        while (!string.IsNullOrEmpty(id))
        {
            if (!visited.Add(id) || visited.Count > 32)
                throw new InvalidDataException($"Circular Minecraft profile inheritance at {id}.");
            string path = Metadata(id);
            if (!File.Exists(path)) await FetchVersionAsync(id, ct, transfer).ConfigureAwait(false);
            var profile = await ReadAsync(path, ct).ConfigureAwait(false);
            // Local versions can be renamed without changing the id in Mojang's JSON.
            profile["id"] = id;
            chain.Add(profile);
            id = profile["inheritsFrom"]?.ToString() ?? "";
        }
        if (chain.Count == 0) throw new InvalidDataException("Select a Minecraft version.");
        chain.Reverse();
        return chain;
    }

    private static JsonNode? Last(List<JsonObject> chain, string key) =>
        chain.LastOrDefault(profile => profile[key] is not null)?[key];

    private sealed record Prepared(List<JsonObject> Chain, string Client, List<Library> Libraries,
        string AssetId, string? Logging, int Major, string? Component);

    // Metadata resolution is separate from downloading so a launch can learn its Java
    // requirement first, then advance Java -> Login -> Files in the WPF loader order.
    private sealed record PreparedPlan(Prepared Game, List<Artifact> Files);

    public async Task InstallAsync(string id, IProgress<string> progress, CancellationToken ct)
    {
        var game = await PrepareAsync(id, true, progress, ct).ConfigureAwait(false);
        await SelectJavaAsync(game.Major, game.Component, progress, ct).ConfigureAwait(false);
    }

    private async Task<Prepared> PrepareAsync(string id, bool verify, IProgress<string> progress, CancellationToken ct)
    {
        progress.Report($"Minecraft · {id}");
        var transfer = progress as TaskTransfer;
        transfer?.BeginBatch(0);
        var plan = await PlanAsync(id, ct, transfer).ConfigureAwait(false);
        await DownloadPreparedAsync(plan, verify, progress, ct, null).ConfigureAwait(false);
        return plan.Game;
    }

    private async Task<PreparedPlan> PlanAsync(string id, CancellationToken ct, TaskTransfer? transfer = null)
    {
        var chain = await ResolveAsync(id, ct, transfer).ConfigureAwait(false);
        string jarId = Last(chain, "jar")?.ToString() ??
            (chain.LastOrDefault(p => p["downloads"]?["client"] is not null) ?? chain[0])["id"]!.ToString();
        var jarMetadata = chain.LastOrDefault(p => p["id"]!.ToString() == jarId);
        if (jarMetadata is null && !File.Exists(Jar(jarId)))
            jarMetadata = (await ResolveAsync(jarId, ct, transfer).ConfigureAwait(false))[^1];

        var client = Artifact.From(jarMetadata?["downloads"]?["client"], Jar(jarId));
        var libraries = SelectLibraries(chain);
        var files = libraries.Select(lib => lib.File).Append(client).ToList();
        var logging = Last(chain, "logging")?["client"]?["file"];
        string? logFile = null;
        if (logging is not null)
        {
            logFile = Path.Combine(Assets, "log_configs", FileName(logging["id"]!.ToString()));
            files.Add(Artifact.From(logging, logFile));
        }
        var runtime = Last(chain, "javaVersion");
        int major = runtime?["majorVersion"]?.GetValue<int>() ?? 8;
        bool cleanroom = Describe(id).Loader == "Cleanroom";
        if (cleanroom) major = Math.Max(major, 25);
        var assetIndex = Last(chain, "assetIndex");
        string assetId = FileName(assetIndex?["id"]?.ToString() ?? Last(chain, "assets")?.ToString() ?? "legacy");
        return new PreparedPlan(new Prepared(chain, client.Path, libraries, assetId, logFile, major,
            cleanroom ? null : runtime?["component"]?.ToString()), files);
    }

    private async Task DownloadPreparedAsync(PreparedPlan plan, bool verify, IProgress<string> progress,
        CancellationToken ct, LaunchRun? run)
    {
        var game = plan.Game;
        run?.Report(LaunchStepId.Files, 0.02);
        await FetchAllAsync(plan.Files, verify, "Libraries", progress, ct,
            (done, total) => run?.Report(LaunchStepId.Files, 0.02 + (total == 0 ? 0d : 0.58 * done / total)), run)
            .ConfigureAwait(false);
        await InstallAssetsAsync(game.Chain, verify, progress, ct, run).ConfigureAwait(false);
        run?.Report(LaunchStepId.Files, 0.99);
    }

    private async Task<string> InstallAssetsAsync(List<JsonObject> chain, bool verify,
        IProgress<string> progress, CancellationToken ct, LaunchRun? run = null)
    {
        var metadata = Last(chain, "assetIndex");
        string id = FileName(metadata?["id"]?.ToString() ?? Last(chain, "assets")?.ToString() ?? "legacy");
        string index = Path.Combine(Assets, "indexes", id + ".json");
        if (metadata is null && !File.Exists(index)) return id;
        var transfer = progress as TaskTransfer;
        transfer?.BeginBatch(0);
        await FetchAsync(Artifact.From(metadata, index), verify, ct, run, transfer).ConfigureAwait(false);
        var contents = await ReadAsync(index, ct).ConfigureAwait(false);
        var files = new List<Artifact>();
        var virtualFiles = new List<(string Real, string Relative)>();
        bool legacy = contents["virtual"]?.GetValue<bool>() == true || contents["map_to_resources"]?.GetValue<bool>() == true;
        foreach (var (name, meta) in contents["objects"]!.AsObject())
        {
            string hash = meta!["hash"]!.ToString();
            if (hash.Length != 40 || !hash.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid asset hash.");
            string path = Path.Combine(Assets, "objects", hash[..2], hash);
            files.Add(new Artifact(path, "https://resources.download.minecraft.net/" + hash[..2] + "/" + hash,
                hash, meta["size"]?.GetValue<long>() ?? 0));
            if (legacy) virtualFiles.Add((path, name));
        }
        run?.Report(LaunchStepId.Files, 0.6);
        await FetchAllAsync(files, verify, "Assets", progress, ct,
            (done, total) => run?.Report(LaunchStepId.Files, 0.6 + (total == 0 ? 0d : 0.38 * done / total)), run)
            .ConfigureAwait(false);
        if (legacy)
        {
            transfer?.BeginBatch(0);
            foreach (var (real, name) in virtualFiles)
            {
                ct.ThrowIfCancellationRequested();
                CopyMissing(real, RelativeFile(Path.Combine(Assets, "virtual", id), name));
                if (contents["map_to_resources"]?.GetValue<bool>() == true)
                    CopyMissing(real, RelativeFile(Path.Combine(home, "resources"), name));
            }
        }
        return id;
    }

    private static void CopyMissing(string source, string target)
    {
        if (File.Exists(target)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target);
    }
}
