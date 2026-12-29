using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.ResourcesUi;

internal enum Kind { Mod, Modpack, Resourcepack, Shader, Datapack, World, Plugin }
internal enum Source { All, Modrinth, CurseForge, Builder }
internal enum CatalogKeyStatus { Valid, Invalid, Unavailable, RateLimited }

internal sealed record Query(Kind Kind, Source Source, string Text, string Game, string Loader, string Category);
internal sealed record Project(Kind Kind, Source Source, string Id, string Name, string Author, string Description,
    long Downloads, string Url, string Icon, int WikiId = 0);
internal sealed record HitPage(List<Project> Projects, bool HasMore, List<string> Errors);
internal sealed record ResourceFile(string Id, string Version, string Name, string Url, long Size, string Hash,
    string[] Games, string[] Loaders, string Published, string Channel, string[] Required)
{
    // Modrinth's "name" is the human-readable range label (e.g. "[1.21] Fabric API ...").
    // It differs from Version (version_number) and Name (the jar filename).
    public string Display { get; init; } = "";
    public bool Supports(string game, string loader) =>
        (game.Length == 0 || Games.Contains(game, StringComparer.OrdinalIgnoreCase)) &&
        (loader.Length == 0 || Loaders.Contains(loader, StringComparer.OrdinalIgnoreCase));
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
internal sealed class Catalog(DesktopContext context)
{
    private const int PageSize = 20;
    private const string BuilderHost = "www.ddmine.qd.je";
    private const string CurseForgeOrigin = "https://api.curseforge.com/v1/";
    private const string UserAgent = "J1mmyGu0/JimmCL (+https://github.com/J1mmyGu0/JimmCL)";
    private static readonly HttpClient Api = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 32 * 1024 * 1024
    };

    private string BuilderKey => context.BuilderKey.Trim();
    private static string Escape(string argument) => Uri.EscapeDataString(argument);

    private static readonly HttpClient KeyCheckApi = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false
    });

    internal static async Task<CatalogKeyStatus> ValidateCurseForgeKeyAsync(
        string key, CancellationToken ct, HttpMessageHandler? testHandler = null)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(key) || key.Length > 1024 || key.Any(c => c < '!' || c > '~'))
            return CatalogKeyStatus.Invalid;

        try
        {
            // Validate only against the official catalogue. Never persist a candidate or use a mirror.
            using var testClient = testHandler == null ? null : new HttpClient(testHandler, disposeHandler: false);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                CurseForgeOrigin + "mods/search?gameId=432&classId=6&pageSize=1&index=0");
            request.Headers.UserAgent.ParseAdd(UserAgent);
            request.Headers.Add("x-api-key", key);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await (testClient ?? KeyCheckApi).SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized:
                case HttpStatusCode.Forbidden: return CatalogKeyStatus.Invalid;
                case HttpStatusCode.TooManyRequests: return CatalogKeyStatus.RateLimited;
                case HttpStatusCode.OK: break;
                default: return CatalogKeyStatus.Unavailable;
            }

            await response.Content.LoadIntoBufferAsync(1024 * 1024, timeout.Token).ConfigureAwait(false);
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
            ct.ThrowIfCancellationRequested();
            if (!json.RootElement.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Array || data.GetArrayLength() != 1)
                return CatalogKeyStatus.Unavailable;
            var mod = data[0];
            return mod.TryGetProperty("gameId", out var game) && game.GetInt32() == 432 &&
                mod.TryGetProperty("classId", out var type) && type.GetInt32() == 6 &&
                mod.TryGetProperty("id", out var id) && id.GetInt32() > 0 &&
                mod.TryGetProperty("name", out var name) && !string.IsNullOrWhiteSpace(name.GetString())
                ? CatalogKeyStatus.Valid : CatalogKeyStatus.Unavailable;
        }
        catch (Exception)
        {
            // A server or handler can echo the header in an error. Only surface a status or caller cancellation.
            ct.ThrowIfCancellationRequested();
            return CatalogKeyStatus.Unavailable;
        }
    }

    private static string Id(string id) => Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,100}\z")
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
            Source.CurseForge => CurseForgeOrigin,
            Source.Builder => $"https://{BuilderHost}/api/launcher/v2/",
            Source.Modrinth => mirror ? "https://mod.mcimirror.top/modrinth/v2/" : "https://api.modrinth.com/v2/",
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };
        using var message = new HttpRequestMessage(post == null ? HttpMethod.Get : HttpMethod.Post, origin + relative);
        message.Headers.UserAgent.ParseAdd(UserAgent);
        if (source is Source.Builder or Source.CurseForge)
        {
            string key = source == Source.Builder ? BuilderKey : context.CurseForgeKey.Trim();
            if (source == Source.CurseForge && key.Length == 0)
                throw new InvalidOperationException(context.T("请先在「设置 → 其他 → CurseForge」中配置 API 密钥",
                    "Add your API key in Settings → Other → CurseForge", "請先在「設定 → 其他 → CurseForge」中設定 API 金鑰"));
            if (key.Length == 0)
                throw new InvalidOperationException(context.T("缺少目录 API 密钥", "Missing catalog API key", "缺少目錄 API 金鑰"));
            message.Headers.Add("x-api-key", key);
        }
        if (post != null) message.Content = JsonContent.Create(post);
        using var response = await Api.SendAsync(message, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return json ?? throw new InvalidDataException("Missing catalog response");
    }

    private IEnumerable<Source> Sources(Query query)
    {
        if (query.Source != Source.All)
        {
            yield return query.Source;
            yield break;
        }
        // A missing half of a paired category means that catalogue does not
        // have an equivalent. Do not mix unrelated results into a filtered page.
        if (query.Category.EndsWith('/') && query.Category.Length > 1)
        {
            yield return Source.CurseForge;
            yield break;
        }
        if (query.Kind != Kind.World) yield return Source.Modrinth;
        if (query.Kind == Kind.World || !query.Category.StartsWith('/') && !string.IsNullOrWhiteSpace(context.CurseForgeKey))
            yield return Source.CurseForge;
        if (query.Kind == Kind.Mod && BuilderKey.Length > 0) yield return Source.Builder;
    }

    public async Task<HitPage> SearchAsync(Query query, int page, CancellationToken ct)
    {
        HitPage[] parts;
        try
        {
            parts = await Task.WhenAll(Sources(query).Select(async source =>
            {
                try
                {
                    if ((source == Source.Builder && query.Kind != Kind.Mod) || (query.Kind == Kind.World && source != Source.CurseForge))
                        throw new InvalidOperationException(context.T("此站点不提供该资源", "Resource type not available here", "此網站不提供該資源"));
                    if (source == Source.CurseForge ? query.Category.StartsWith('/') : query.Category.EndsWith('/'))
                        throw new InvalidOperationException(context.T("此来源没有对应的类型", "This category is unavailable here", "此來源沒有對應的類型"));
                    return await SearchOne(source, query, page * PageSize, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    return new HitPage([], false, [$"{source} · {ex.Message}"]);
                }
            }));
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        ct.ThrowIfCancellationRequested();
        var errors = parts.SelectMany(p => p.Errors).ToList();
        if (parts.Length > 0 && parts.All(p => p.Errors.Count > 0))
            throw new InvalidOperationException(string.Join("\n", errors));
        var items = parts.SelectMany(p => p.Projects.Select((item, position) => (item, position)))
            .OrderBy(x => x.position).Select(x => x.item).ToList();
        return new(items, parts.Any(p => p.HasMore), errors);
    }

    private async Task<HitPage> SearchOne(Source source, Query q, int offset, CancellationToken ct)
    {
        string language = context.Language;
        string search = await Task.Run(() => WikiAliases.Search(source, q), ct);
        if (source == Source.CurseForge)
        {
            int classId = q.Kind switch
            {
                Kind.Mod => 6, Kind.Modpack => 4471, Kind.Datapack => 6945, Kind.Shader => 6552,
                Kind.Resourcepack => 12, Kind.World => 17, Kind.Plugin => 5, _ => throw new ArgumentOutOfRangeException()
            };
            int loaderId = q.Loader.ToLowerInvariant() switch { "forge" => 1, "liteloader" => 3, "fabric" => 4, "quilt" => 5, "neoforge" => 6, _ => 0 };
            string uri = $"mods/search?gameId=432&sortField=2&sortOrder=desc&classId={classId}&pageSize={PageSize}&index={offset}&searchFilter={Escape(search)}";
            if (loaderId > 0 && q.Kind is Kind.Mod or Kind.Modpack) uri += "&modLoaderType=" + loaderId;
            if (q.Game.Length > 0) uri += "&gameVersion=" + Escape(q.Game);
            if (int.TryParse(q.Category.Split('/')[0], out int category)) uri += "&categoryId=" + category;
            var root = await Request(source, uri, ct).ConfigureAwait(false);
            var rows = root["data"].Rows().Select(row => WikiAliases.Identify(new Project(q.Kind, source, Id(row.Field("id")),
                row.Field("name"), string.Join(", ", row["authors"].Rows().Select(a => a.Field("name"))), row.Field("summary"),
                row.Number("downloadCount"), row["links"].Field("websiteUrl"), row["logo"].Field("thumbnailUrl")), row.Field("slug"), language)).ToList();
            return new(rows, rows.Count > 0 && offset + rows.Count < root["pagination"].Number("totalCount"), []);
        }
        string type = q.Kind == Kind.Plugin ? "mod" : q.Kind.ToString().ToLowerInvariant();
        List<string[]> facets = [["project_type:" + type]];
        if (q.Kind == Kind.Plugin) facets.Add(["categories:paper", "categories:spigot", "categories:bukkit", "categories:purpur", "categories:folia"]);
        if (q.Game.Length > 0) facets.Add(["versions:" + q.Game]);
        if (q.Loader.Length > 0 && q.Kind is Kind.Mod or Kind.Modpack or Kind.Plugin)
            facets.Add(["categories:" + q.Loader.ToLowerInvariant()]);
        string tag = q.Category.Split('/')[^1];
        if (tag.Length > 0 && !int.TryParse(tag, out _)) facets.Add(["categories:" + tag]);
        var result = await Request(source, $"search?limit={PageSize}&offset={offset}&query={Escape(search)}&facets={Escape(JsonSerializer.Serialize(facets))}", ct).ConfigureAwait(false);
        var projects = result["hits"].Rows().Select(hit => WikiAliases.Identify(new Project(q.Kind, source,
            Id(hit.Field("project_id").Length == 0 ? hit.Field("id") : hit.Field("project_id")), hit.Field("title"),
            hit.Field("author"), hit.Field("description"), hit.Number("downloads"),
            source == Source.Builder ? $"https://{BuilderHost}/" : $"https://modrinth.com/{type}/{Escape(hit.Field("slug"))}", hit.Field("icon_url")), hit.Field("slug"), language)).ToList();
        return new(projects, projects.Count > 0 && offset + projects.Count < result.Number("total_hits"), []);
    }

    public async Task<Project> GetProject(Source source, string id, CancellationToken ct)
    {
        var data = await Request(source, (source == Source.CurseForge ? "mods/" : "project/") + Id(id), ct);
        if (source == Source.CurseForge)
        {
            var row = data["data"]!;
            return new(Kind.Mod, source, id, row.Field("name"), string.Join(", ", row["authors"].Rows().Select(a => a.Field("name"))),
                row.Field("summary"), row.Number("downloadCount"), row["links"].Field("websiteUrl"), row["logo"].Field("thumbnailUrl"));
        }
        return new(Kind.Mod, source, id, data.Field("title"), data.Field("author"), data.Field("description"),
            data.Number("downloads"), source == Source.Builder ? $"https://{BuilderHost}/" : $"https://modrinth.com/mod/{id}", data.Field("icon_url"));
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
                    if (ids.Add(row.Field("id"))) versions.Add(CurseFile(row));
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

    private static ResourceFile CurseFile(JsonNode row)
    {
        var versions = row["gameVersions"].Strings();
        string sha1 = row["hashes"].Rows().FirstOrDefault(x => x.Number("algo") == 1).Field("value");
        return new(row.Field("id"), row.Field("displayName"), row.Field("fileName"), row.Field("downloadUrl"), row.Number("fileLength"),
            sha1, versions.Where(g => g.Length > 0 && char.IsDigit(g[0])).ToArray(),
            versions.Where(g => g.Length > 0 && !char.IsDigit(g[0])).ToArray(), row.Field("fileDate"),
            row.Number("releaseType") switch { 1 => "release", 2 => "beta", _ => "alpha" },
            row["dependencies"].Rows().Where(x => x.Number("relationType") == 3).Select(x => x.Field("modId")).ToArray());
    }

    private static ResourceFile? ModrinthFile(JsonNode row, bool builder = false)
    {
        var file = row["files"].Rows().OrderByDescending(f => f.Field("primary").Equals("true", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(f => !builder || f.Field("filename").EndsWith(".jar", StringComparison.OrdinalIgnoreCase));
        if (file == null) return null;
        string sha = file["hashes"].Field("sha512");
        if (sha.Length == 0) sha = file["hashes"].Field("sha1");
        string url = file.Field("url");
        if (builder)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Host != BuilderHost || !address.IsDefaultPort ||
                address.UserInfo.Length != 0 || address.Scheme is not ("https" or "http") ||
                !address.AbsolutePath.StartsWith("/links/dl/", StringComparison.Ordinal) ||
                !address.AbsolutePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                file.Number("size") <= 0 || sha.Length is not (40 or 128) || !sha.All(Uri.IsHexDigit))
                return null;
            url = new UriBuilder(address) { Scheme = "https", Port = -1 }.Uri.AbsoluteUri;
        }
        return new(row.Field("id"), row.Field("version_number"), file.Field("filename"), url, file.Number("size"), sha,
            row["game_versions"].Strings(), row["loaders"].Strings(), row.Field("date_published"), row.Field("version_type"),
            row["dependencies"].Rows().Where(d => d.Field("dependency_type") == "required").Select(d => d.Field("project_id"))
                .Where(id => id.Length > 0).ToArray()) { Display = row.Field("name") };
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
