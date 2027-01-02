using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.ResourcesUi;

internal enum Kind { Mod, Modpack, Resourcepack, Shader, Datapack, World, Plugin }
internal enum Source { All, Modrinth, CurseForge, Builder }

internal sealed record Query(Kind Kind, Source Source, string Text)
{
    public Query(Kind Kind, Source Source, string Text, string Game, string Loader, string Category)
        : this(Kind, Source, Text, [Game], [Loader], [Category]) { }

    public Query(Kind kind, Source source, string text, IEnumerable<string> games, IEnumerable<string> loaders,
        IEnumerable<string> categories) : this(kind, source, text)
    {
        Games = Values(games);
        Loaders = Values(loaders);
        Categories = Values(categories);
    }

    private static string[] Values(IEnumerable<string> items) => items.Select(x => x.Trim())
        .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public string[] Games { get; } = [];
    public string[] Loaders { get; } = [];
    public string[] Categories { get; } = [];
    public string Game => Games.Length == 1 ? Games[0] : "";
    public string Loader => Loaders.Length == 1 ? Loaders[0] : "";
    public string Category => Categories.Length == 1 ? Categories[0] : "";
    public bool StrictLoader { get; init; }

    public bool Equals(Query? other) => other != null && Kind == other.Kind && Source == other.Source &&
        Text == other.Text && Games.SequenceEqual(other.Games) && Loaders.SequenceEqual(other.Loaders) &&
        Categories.SequenceEqual(other.Categories) && StrictLoader == other.StrictLoader;
    public override int GetHashCode() => HashCode.Combine(Kind, Source, Text, string.Join(',', Games),
        string.Join(',', Loaders), string.Join(',', Categories), StrictLoader);
}

internal sealed record Project(Kind Kind, Source Source, string Id, string Name, string Author, string Description,
    long Downloads, string Url, string Icon, int WikiId = 0)
{
    public string RawName { get; init; } = Name;
    public string Slug { get; init; } = "";
    public string Updated { get; init; } = "";
    public string[] Tags { get; init; } = [];
    public string[] Loaders { get; init; } = [];
    public string[] Games { get; init; } = [];
    public bool ShowSource { get; init; }
    internal bool AllowDistribution { get; init; }
}
internal sealed record HitPage(List<Project> Projects, bool HasMore, List<string> Errors)
{
    public int? ActualPage { get; init; }
}
internal sealed record ResourceFile(string Id, string Version, string Name, string Url, long Size, string Hash,
    string[] Games, string[] Loaders, string Published, string Channel, string[] Required)
{
    // Modrinth's "name" is the human-readable range label (e.g. "[1.21] Fabric API ...").
    // It differs from Version (version_number) and Name (the jar filename).
    public string Display { get; init; } = "";
    internal bool FromBuilder { get; init; }
    internal (string ProjectId, string VersionId)[] RequiredVersions { get; init; } = [];
    public bool Supports(string game, string loader) =>
        (game.Length == 0 || Games.Contains(game, StringComparer.OrdinalIgnoreCase)) &&
        (loader.Length == 0 || Loaders.Any(value =>
            LoaderOptions.Category(value).Equals(LoaderOptions.Category(loader), StringComparison.OrdinalIgnoreCase)));
}

internal static class JsonValues
{
    public static string Field(this JsonNode? item, string name) => item?[name]?.ToString() ?? "";
    public static IEnumerable<JsonNode> Rows(this JsonNode? node) =>
        node is JsonArray array ? array.OfType<JsonNode>() : [];
    public static string[] Strings(this JsonNode? node) => node.Rows().Select(x => x.ToString()).ToArray();
    public static long Number(this JsonNode? node, string field) => long.TryParse(node.Field(field), out long value) ? value : 0;
}

// The Builder service uses the Modrinth v2 data model, but project IDs, credentials,
// history and download trust boundaries remain independent for each catalogue.
internal sealed class Catalog(DesktopContext context, HttpClient? builderClient = null, string? publicBuilderKey = null)
{
    private CatalogSearch? search;
    private static readonly HttpClient Api = new(new WebPolicy.HttpsOnly(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
    {
        Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 32 * 1024 * 1024
    };

    private string BuilderKey => (publicBuilderKey ?? DesktopContext.PublicBuilderKey).Trim();
    private static string Escape(string argument) => Uri.EscapeDataString(argument);
    internal static string Icon(Source source, string url) => source == Source.Builder
        ? BuilderEndpoint.NormalizeAsset(url)?.AbsoluteUri ?? "" : url;

    internal static string Id(string id) => Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,100}\z")
        ? id : throw new InvalidDataException("Invalid project ID");

    private async Task<JsonNode> Request(Source source, string relative, CancellationToken ct, object? post = null)
    {
        // Public Modrinth GETs only. Never forward service keys to a mirror.
        int policy = context.Settings.CommunitySource;
        if (source != Source.Modrinth || post != null || policy == 2)
            return await Send(source, relative, ct, post, false).ConfigureAwait(false);
        using var first = CancellationTokenSource.CreateLinkedTokenSource(ct);
        first.CancelAfter(TimeSpan.FromSeconds(policy == 1 ? 8 : 20));
        try { return await Send(source, relative, first.Token, null, policy == 0).ConfigureAwait(false); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or
            OperationCanceledException or InvalidDataException or System.Text.Json.JsonException)
        {
            return await Send(source, relative, ct, null, policy != 0).ConfigureAwait(false);
        }
    }

    private async Task<JsonNode> Send(Source source, string relative, CancellationToken ct, object? post, bool mirror)
    {
        string origin = source switch
        {
            Source.CurseForge => "https://api.curseforge.com/v1/",
            Source.Builder => BuilderEndpoint.Home + "api/launcher/v2/",
            Source.Modrinth => mirror ? "https://mod.mcimirror.top/modrinth/v2/" : "https://api.modrinth.com/v2/",
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };
        using var message = new HttpRequestMessage(post == null ? HttpMethod.Get : HttpMethod.Post, origin + relative);
        message.Headers.UserAgent.ParseAdd("J1mmyGu0/JimmCL (+https://github.com/J1mmyGu0/JimmCL)");
        if (source is Source.Builder or Source.CurseForge)
        {
            string key = source == Source.Builder ? BuilderKey : context.CurseForgeKey.Trim();
            if (key.Length == 0)
                throw new InvalidOperationException(context.T("缺少目录 API 密钥", "Missing catalog API key", "缺少目錄 API 金鑰"));
            message.Headers.Add("x-api-key", key);
        }
        if (post != null) message.Content = JsonContent.Create(post);
        var transport = source == Source.Builder ? builderClient ?? BuilderEndpoint.Client : Api;
        using var response = await transport.SendAsync(message, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return json ?? throw new InvalidDataException("Missing catalog response");
    }

    public Task<HitPage> SearchAsync(Query query, int page, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var session = search;
        if (session == null || session.Query != query || page == 0 &&
            (session.CurrentPage == 0 || !ReferenceEquals(session.Query, query)))
        {
            // Explicit source requests must not open another service's credentials.
            bool all = query.Source == Source.All;
            var sources = CatalogSearch.Sources(query, all && !string.IsNullOrWhiteSpace(context.CurseForgeKey),
                all && query.Kind == Kind.Mod && BuilderKey.Length > 0);
            if (sources.Length == 0)
                throw new InvalidOperationException(context.T("所选来源不支持这些筛选条件",
                    "The selected source does not support these filters", "所選來源不支援這些篩選條件"));
            search = session = new CatalogSearch(query, sources, context.Language,
                (source, path, token) => Request(source, path, token));
        }
        // Alias lookup, filtering and sorting can also be expensive with cached responses.
        return Task.Run(() => session.ReadAsync(page, ct), ct);
    }

    internal async Task<string> ProjectForVersion(Source source, string versionId, CancellationToken ct)
    {
        if (source is not (Source.Modrinth or Source.Builder)) throw new ArgumentOutOfRangeException(nameof(source));
        var data = await Request(source, "version/" + Id(versionId), ct).ConfigureAwait(false);
        if (data.Field("id") is { Length: > 0 } returned && returned != versionId)
            throw new InvalidDataException("Version ID mismatch");
        return Id(data.Field("project_id"));
    }

    public async Task<Project> GetProject(Source source, string id, CancellationToken ct)
    {
        var data = await Request(source, (source == Source.CurseForge ? "mods/" : "project/") + Id(id), ct);
        if (source == Source.CurseForge)
        {
            var row = data["data"]!;
            return new(Kind.Mod, source, id, row.Field("name"), string.Join(", ", row["authors"].Rows().Select(a => a.Field("name"))),
                row.Field("summary"), row.Number("downloadCount"), row["links"].Field("websiteUrl"), row["logo"].Field("thumbnailUrl"))
                { AllowDistribution = row["allowModDistribution"]?.GetValue<bool>() == true };
        }
        return new(Kind.Mod, source, id, data.Field("title"), data.Field("author"), data.Field("description"),
            data.Number("downloads"), source == Source.Builder ? BuilderEndpoint.Home : $"https://modrinth.com/mod/{id}",
            Icon(source, data.Field("icon_url")));
    }

    public async Task<List<ResourceFile>> Versions(Project p, CancellationToken ct)
    {
        var versions = new List<ResourceFile>();
        if (p.Source == Source.CurseForge)
        {
            // Some projects span more than one API page. Keep every release, including older game versions.
            var ids = new HashSet<string>();
            for (int offset = 0; ; )
            {
                var json = await Request(p.Source, $"mods/{Id(p.Id)}/files?pageSize=50&index={offset}", ct);
                var rows = json["data"].Rows().ToArray();
                int before = ids.Count;
                foreach (var row in rows)
                    if (ids.Add(row.Field("id"))) versions.Add(CurseFile(row, p.AllowDistribution));
                offset += rows.Length;
                if (before == ids.Count || offset >= json["pagination"].Number("totalCount")) break;
            }
        }
        else
        {
            var json = await Request(p.Source, $"project/{Id(p.Id)}/version", ct);
            foreach (var row in json.Rows())
            {
                var file = ModrinthFile(row, p.Source == Source.Builder);
                if (file == null) continue;
                var loaders = file.Loaders.Select(x => x.ToLowerInvariant()).ToHashSet();
                if (loaders.Count > 0)
                {
                    bool plugin = loaders.Overlaps(["paper", "purpur", "folia", "bukkit", "spigot", "velocity", "sponge", "waterfall", "bungeecord"]);
                    bool mod = loaders.Overlaps(["fabric", "forge", "liteloader", "neoforge", "quilt", "rift"]);
                    if (p.Kind == Kind.Mod && !mod && (plugin || loaders.Contains("datapack"))) continue;
                    if (p.Kind == Kind.Plugin && !plugin) continue;
                    if (p.Kind == Kind.Datapack && !loaders.Contains("datapack") && (mod || plugin)) continue;
                }
                versions.Add(file);
            }
        }
        return versions.OrderByDescending(v => v.Published, StringComparer.Ordinal).ToList();
    }

    public async Task<ResourceFile> CurseFileAsync(string projectId, string fileId, CancellationToken ct)
    {
        var json = await Request(Source.CurseForge, $"mods/{Id(projectId)}/files/{Id(fileId)}", ct);
        return CurseFile(json["data"] ?? throw new InvalidDataException(fileId));
    }

    internal static ResourceFile CurseFile(JsonNode row, bool allowDistribution = false)
    {
        var versions = row["gameVersions"].Strings();
        string sha1 = row["hashes"].Rows().FirstOrDefault(x => x.Number("algo") == 1).Field("value");
        string url = row.Field("downloadUrl");
        // Only use the public CDN fallback when the project explicitly permits
        // distribution. The last three digits form the second path component.
        if (url.Length == 0 && allowDistribution && row["isAvailable"]?.GetValue<bool>() == true &&
            row.Number("id") is > 0 and var id && sha1.Length == 40 && sha1.All(Uri.IsHexDigit))
            url = $"https://edge.forgecdn.net/files/{id / 1000}/{id % 1000}/{Escape(ResourceFiles.Leaf(row.Field("fileName")))}";
        return new(row.Field("id"), row.Field("displayName"), row.Field("fileName"), url, row.Number("fileLength"),
            sha1, versions.Where(g => g.Length > 0 && char.IsDigit(g[0])).ToArray(),
            versions.Where(g => g.Length > 0 && !char.IsDigit(g[0])).ToArray(), row.Field("fileDate"),
            row.Number("releaseType") switch { 1 => "release", 2 => "beta", _ => "alpha" },
            row["dependencies"].Rows().Where(x => x.Number("relationType") == 3).Select(x => x.Field("modId")).ToArray());
    }

    internal static ResourceFile? ModrinthFile(JsonNode row, bool builder = false)
    {
        var file = row["files"].Rows().OrderByDescending(f => f.Field("primary").Equals("true", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(f => !builder || f.Field("filename").EndsWith(".jar", StringComparison.OrdinalIgnoreCase));
        if (file == null) return null;
        string sha = file["hashes"].Field("sha512");
        if (sha.Length == 0) sha = file["hashes"].Field("sha1");
        string url = file.Field("url");
        if (builder)
        {
            if (BuilderEndpoint.NormalizeAsset(url) is not { } address || !BuilderEndpoint.IsJar(address) ||
                file.Number("size") <= 0 || sha.Length is not (40 or 128) || !sha.All(Uri.IsHexDigit))
                return null;
            url = address.AbsoluteUri;
        }
        var required = row["dependencies"].Rows().Where(d => d.Field("dependency_type") == "required")
            .Select(d => (ProjectId: d.Field("project_id"), VersionId: d.Field("version_id"))).Distinct().ToArray();
        return new(row.Field("id"), row.Field("version_number"), file.Field("filename"), url, file.Number("size"), sha,
            row["game_versions"].Strings(), row["loaders"].Strings(), row.Field("date_published"), row.Field("version_type"),
            required.Select(d => d.ProjectId).Where(id => id.Length > 0).Distinct().ToArray())
        {
            Display = row.Field("name"), FromBuilder = builder,
            RequiredVersions = required.Where(d => d.VersionId.Length > 0).ToArray()
        };
    }

    private static bool IsNewer(ResourceFile old, ResourceFile next, string game, string loader) =>
        next.Hash.Length is 40 or 128 && next.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
        next.Supports(game, loader) && next.Hash != old.Hash && next.Id != old.Id &&
        DateTimeOffset.TryParse(old.Published, out var previous) &&
        DateTimeOffset.TryParse(next.Published, out var candidate) && candidate > previous;

    public async Task<Dictionary<string, ResourceFile>> Updates(IEnumerable<string> hashes, string game, string loader, CancellationToken ct)
    {
        var found = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in hashes.Distinct().Chunk(100))
        {
            var installed = await Request(Source.Modrinth, "version_files", ct, new { hashes = group, algorithm = "sha1" });
            var known = installed.AsObject().Where(p => p.Value != null && group.Contains(p.Key) &&
                p.Value["loaders"].Strings().Contains(loader, StringComparer.OrdinalIgnoreCase)).Select(p => p.Key).ToArray();
            if (known.Length == 0) continue;
            var answer = await Request(Source.Modrinth, "version_files/update", ct, new
            {
                hashes = known, algorithm = "sha1", loaders = new[] { loader.ToLowerInvariant() }, game_versions = new[] { game }
            });
            foreach (var (hash, row) in answer.AsObject())
            {
                if (row is null || !known.Contains(hash) || installed[hash] is not { } original ||
                    original.Field("project_id") != row.Field("project_id")) continue;
                if (row["files"].Rows().Any(f => f["hashes"].Field("sha1") == hash)) continue;
                if (ModrinthFile(original) is { } old && ModrinthFile(row) is { } update &&
                    IsNewer(old, update, game, loader)) found[hash] = update;
            }
        }
        return found;
    }

    public async Task<Dictionary<string, ResourceFile>> CurseUpdates(LocalMod[] local, string game, string loader, CancellationToken ct)
    {
        var found = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
        int loaderId = loader.ToLowerInvariant() switch { "forge" => 1, "fabric" => 4, "quilt" => 5, "neoforge" => 6, _ => 0 };
        if (loaderId == 0) return found;
        foreach (var batch in local.Chunk(50))
        {
            var reply = await Request(Source.CurseForge, "fingerprints/432", ct,
                new { fingerprints = batch.Select(m => m.Fingerprint).Distinct().ToArray() });
            var current = new Dictionary<long, List<ResourceFile>>();
            foreach (var hit in reply["data"]?["exactMatches"].Rows() ?? [])
            {
                if (hit["file"] is not { } file) continue;
                var old = CurseFile(file);
                if (!batch.Any(x => x.Fingerprint == file.Number("fileFingerprint") && x.Hash.Equals(old.Hash, StringComparison.OrdinalIgnoreCase)))
                    continue;
                long project = hit.Number("id");
                if (!current.TryGetValue(project, out var files)) current.Add(project, files = []);
                files.Add(old);
            }
            if (current.Count == 0) continue;
            var metadata = await Request(Source.CurseForge, "mods", ct, new { modIds = current.Keys.ToArray() });
            var requests = metadata["data"].Rows().SelectMany(p => p["latestFilesIndexes"].Rows())
                .Where(f => f.Field("gameVersion") == game && f.Number("modLoader") == loaderId)
                .Select(f => f.Number("fileId")).Where(id => id > 0).Distinct().ToArray();
            if (requests.Length == 0) continue;
            var releases = await Request(Source.CurseForge, "mods/files", ct, new { fileIds = requests });
            foreach (var row in releases["data"].Rows())
            {
                if (!current.TryGetValue(row.Number("modId"), out var originals)) continue;
                var next = CurseFile(row);
                foreach (var old in originals)
                {
                    if (!IsNewer(old, next, game, loader)) continue;
                    if (found.TryGetValue(old.Hash, out var other) && !IsNewer(other, next, game, loader)) continue;
                    found[old.Hash] = next;
                }
            }
        }
        return found;
    }

    public async Task<Dictionary<string, string>> HostedFiles(IEnumerable<string> hashes, CancellationToken ct)
    {
        var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in hashes.Distinct().Chunk(100))
        {
            var answer = await Request(Source.Modrinth, "version_files", ct, new { hashes = group, algorithm = "sha1" });
            foreach (var (sha, version) in answer.AsObject())
            {
                if (version is null || !group.Contains(sha)) continue;
                var file = version["files"].Rows().FirstOrDefault(x => x["hashes"].Field("sha1") == sha);
                if (file != null && file.Field("url").StartsWith("https://cdn.modrinth.com/", StringComparison.OrdinalIgnoreCase))
                    links[sha] = file.Field("url");
            }
        }
        return links;
    }
}
