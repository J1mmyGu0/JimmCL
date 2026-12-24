using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Game;

public sealed record GameAccount(string Name, string Uuid, string AccessToken, string Type = "msa")
{
    public string? AuthServer { get; init; }
    public string Xuid { get; init; } = "";
    public string ClientId { get; init; } = "6c7a72a2-eb07-4179-b567-bff878c9a4cb";
    public override string ToString() => Name;
}

public sealed record GameOptions(string? JavaPath, int MemoryMb, bool Isolate, string ExtraJvm, string ExtraGame)
{
    public string? OfflineSkinPath { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public bool FullScreen { get; init; }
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

    public IEnumerable<string> Installed()
    {
        if (!Directory.Exists(Versions)) return [];
        return Directory.EnumerateDirectories(Versions)
            .Where(dir => File.Exists(Path.Combine(dir, Path.GetFileName(dir) + ".json")))
            .OrderByDescending(Directory.GetLastWriteTimeUtc)
            .Select(dir => Path.GetFileName(dir)!);
    }

    // Inspect local parents only. Pack instances inherit their loader, which in turn inherits vanilla.
    public (string Minecraft, string Loader) Describe(string id)
    {
        string game = id;
        string loader = "";
        var seen = new HashSet<string>();
        try
        {
            while (!string.IsNullOrWhiteSpace(id) && seen.Count < 32 && seen.Add(id))
            {
                game = id;
                string path = Metadata(id);
                if (!File.Exists(path)) break;
                var profile = JsonNode.Parse(File.ReadAllText(path), documentOptions: ReadOptions)?.AsObject();
                if (profile is null) break;
                game = profile["clientVersion"]?.ToString() ?? profile["id"]?.ToString() ?? id;
                if (loader.Length == 0 && profile["libraries"] is JsonArray libraries)
                {
                    var names = libraries.OfType<JsonObject>().Select(x => x["name"]?.ToString() ?? "").ToArray();
                    bool Has(string name) => names.Any(value => value.StartsWith(name + ":", StringComparison.Ordinal));
                    loader = Has("net.neoforged:neoforge") || Has("net.neoforged:forge") ? "NeoForge" :
                        Has("net.minecraftforge:forge") || Has("net.minecraftforge:fmlloader") ? "Forge" :
                        Has("org.quiltmc:quilt-loader") ? "Quilt" :
                        Has("net.fabricmc:fabric-loader") ? "Fabric" :
                        Has("com.mumfrey:liteloader") ? "LiteLoader" :
                        Has("optifine:OptiFine") ? "OptiFine" : "";
                    // PCL also writes merged profiles without an inheritsFrom property.
                    if (loader == "Forge" && profile["clientVersion"] is null)
                    {
                        string? coordinate = names.FirstOrDefault(x => x.StartsWith("net.minecraftforge:forge:"));
                        if (coordinate is not null) game = coordinate.Split(':')[2].Split('-')[0];
                    }
                }
                id = profile["inheritsFrom"]?.ToString() ?? "";
            }
        }
        catch (Exception error) when (error is JsonException or IOException or InvalidDataException or
                                      UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            // A partial installation can still be shown in the instance list for repair.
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

    public async Task<IReadOnlyList<GameVersion>> CatalogAsync(CancellationToken ct)
    {
        var manifest = await JsonFromAsync(ManifestUrl, ct).ConfigureAwait(false);
        return manifest["versions"]!.AsArray().Select(entry => new GameVersion(
            entry!["id"]!.ToString(), entry["type"]!.ToString())
        {
            ReleaseTime = DateTimeOffset.TryParse(entry["releaseTime"]?.ToString(), out var date) ? date : default
        }).ToList();
    }

    private async Task FetchVersionAsync(string id, CancellationToken ct)
    {
        var manifest = await JsonFromAsync(ManifestUrl, ct).ConfigureAwait(false);
        var entry = manifest["versions"]!.AsArray().FirstOrDefault(n => n?["id"]?.ToString() == id)
            ?? throw new InvalidDataException($"Version or parent not found: {id}");
        await FetchAsync(Artifact.From(entry, Metadata(id)), true, ct).ConfigureAwait(false);
    }

    private async Task<List<JsonObject>> ResolveAsync(string id, CancellationToken ct)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var chain = new List<JsonObject>();
        while (!string.IsNullOrEmpty(id))
        {
            if (!visited.Add(id) || visited.Count > 32)
                throw new InvalidDataException($"Circular Minecraft profile inheritance at {id}.");
            string path = Metadata(id);
            if (!File.Exists(path)) await FetchVersionAsync(id, ct).ConfigureAwait(false);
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

    public async Task InstallAsync(string id, IProgress<string> progress, CancellationToken ct)
    {
        var game = await PrepareAsync(id, true, progress, ct).ConfigureAwait(false);
        await SelectJavaAsync(game.Major, game.Component, progress, ct).ConfigureAwait(false);
    }

    private async Task<Prepared> PrepareAsync(string id, bool verify, IProgress<string> progress, CancellationToken ct)
    {
        progress.Report($"Minecraft · {id}");
        var chain = await ResolveAsync(id, ct).ConfigureAwait(false);
        string jarId = Last(chain, "jar")?.ToString() ??
            (chain.LastOrDefault(p => p["downloads"]?["client"] is not null) ?? chain[0])["id"]!.ToString();
        var jarMetadata = chain.LastOrDefault(p => p["id"]!.ToString() == jarId);
        if (jarMetadata is null && !File.Exists(Jar(jarId)))
            jarMetadata = (await ResolveAsync(jarId, ct).ConfigureAwait(false))[^1];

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
        await FetchAllAsync(files, verify, "Libraries", progress, ct).ConfigureAwait(false);
        var assetId = await InstallAssetsAsync(chain, verify, progress, ct).ConfigureAwait(false);
        var runtime = Last(chain, "javaVersion");
        int major = runtime?["majorVersion"]?.GetValue<int>() ?? 8;
        return new Prepared(chain, client.Path, libraries, assetId, logFile, major, runtime?["component"]?.ToString());
    }

    private async Task<string> InstallAssetsAsync(List<JsonObject> chain, bool verify,
        IProgress<string> progress, CancellationToken ct)
    {
        var metadata = Last(chain, "assetIndex");
        string id = FileName(metadata?["id"]?.ToString() ?? Last(chain, "assets")?.ToString() ?? "legacy");
        string index = Path.Combine(Assets, "indexes", id + ".json");
        if (metadata is null && !File.Exists(index)) return id;
        await FetchAsync(Artifact.From(metadata, index), verify, ct).ConfigureAwait(false);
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
        await FetchAllAsync(files, verify, "Assets", progress, ct).ConfigureAwait(false);
        if (legacy)
        {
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
