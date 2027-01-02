using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.ResourcesUi;

// Mirrors PCL 2.100's ResourceSearcher. Each CurseForge tag/version batch has
// its own cursor. A UI page may consume several batches, or part of just one.
internal sealed class CatalogSearch(Query query, Source[] sources, string language,
    Func<Source, string, CancellationToken, Task<JsonNode>> request)
{
    private const int PageSize = 40;
    private sealed record Cursor(Source Source, string Path, int Offset = 0);
    private sealed record Batch(List<Project> Projects, List<Cursor> More, string? Error = null);
    private readonly SemaphoreSlim gate = new(1);
    private readonly List<Project> loaded = [];
    private readonly List<string> errors = [];
    private List<Cursor>? cursors;
    internal Query Query => query;
    internal int CurrentPage { get; private set; }

    internal static string Tag(Source source, string pair)
    {
        int slash = pair.IndexOf('/');
        if (slash < 0) return (source == Source.CurseForge) == int.TryParse(pair, out _) ? pair : "";
        return source == Source.CurseForge ? pair[..slash] : pair[(slash + 1)..];
    }

    internal static Source[] Sources(Query q, bool curseForge, bool builder)
    {
        bool HasTag(Source source) => q.Categories.Length == 0 || q.Categories.Any(t => Tag(source, t).Length != 0);
        bool curseLoaders = q.Loaders.Length == 0 || q.Loaders.All(loader => LoaderOptions.CurseForgeId(loader) is not null);
        var available = new List<Source>();
        if (curseLoaders && HasTag(Source.CurseForge) && (curseForge || q.Source == Source.CurseForge ||
            q.Kind == Kind.World || !HasTag(Source.Modrinth))) available.Add(Source.CurseForge);
        if (q.Kind != Kind.World && HasTag(Source.Modrinth))
        {
            available.Add(Source.Modrinth);
            if (q.Kind == Kind.Mod && (builder || q.Source == Source.Builder)) available.Add(Source.Builder);
        }
        return available.Where(s => q.Source == Source.All || q.Source == s).ToArray();
    }

    // Pre-1.14 Forge projects frequently have no loader metadata. Only relax
    // the catalogue request. Keep the original query for the install target.
    private readonly bool legacyForge = query.Kind is Kind.Mod or Kind.Modpack &&
        query.Loader.Equals("forge", StringComparison.OrdinalIgnoreCase) &&
        Version.TryParse(query.Game, out var version) && version < new Version(1, 14);

    private static readonly string[] Plugins = ["paper", "spigot", "bukkit", "purpur", "folia"];
    private static int ClassId(Kind kind) => kind switch
    {
        Kind.Mod => 6, Kind.Modpack => 4471, Kind.Datapack => 6945, Kind.Shader => 6552,
        Kind.Resourcepack => 12, Kind.World => 17, Kind.Plugin => 5, _ => throw new ArgumentOutOfRangeException()
    };
    private static string Encode<T>(T value) => Uri.EscapeDataString(JsonSerializer.Serialize(value));

    private IEnumerable<Cursor> Start(Source source)
    {
        string text = Uri.EscapeDataString(WikiAliases.Search(source, query));
        var categories = query.Categories.Select(t => Tag(source, t)).Where(s => s.Length > 0).Distinct().ToArray();
        string[] loaders = !legacyForge && query.Kind is Kind.Mod or Kind.Modpack or Kind.Plugin
            ? query.Loaders.Select(LoaderOptions.Category).Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() : [];
        if (source == Source.CurseForge)
        {
            var ids = loaders.Select(LoaderOptions.CurseForgeId).Where(id => id is not null)
                .Select(id => id!.Value).Distinct().ToArray();
            string path = $"mods/search?gameId=432&sortField=2&sortOrder=desc&classId={ClassId(query.Kind)}&pageSize={PageSize}";
            if (text.Length > 0) path += "&searchFilter=" + text;
            if (ids.Length > 0) path += "&modLoaderTypes=" + Encode(ids);
            // categoryIds is an intersection on CurseForge. Request each
            // category separately and use the API's four-version OR group.
            foreach (var tag in categories.DefaultIfEmpty())
            foreach (var games in query.Games.Chunk(4).DefaultIfEmpty())
            {
                string url = path;
                if (tag != null) url += "&categoryId=" + Uri.EscapeDataString(tag);
                if (games != null) url += "&gameVersions=" + Encode(games);
                yield return new(source, url);
            }
            yield break;
        }

        string type = query.Kind == Kind.Plugin ? "mod" : query.Kind.ToString().ToLowerInvariant();
        var facets = new List<string[]> { new[] { "project_type:" + type } };
        if (query.Kind == Kind.Plugin && loaders.Length == 0) loaders = Plugins;
        if (categories.Length != 0) facets.Add(categories.Select(t => "categories:" + t).ToArray());
        if (loaders.Length != 0) facets.Add(loaders.Select(t => "categories:" + t).ToArray());
        if (query.Games.Length != 0) facets.Add(query.Games.Select(g => "versions:" + g).ToArray());
        yield return new(source, $"search?limit={PageSize}&index=relevance&query={text}&facets={Encode(facets)}");
    }

    internal async Task<HitPage> ReadAsync(int page, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            int target = checked((page + 1) * PageSize);
            var pending = new List<Project>();
            var remaining = cursors ?? sources.SelectMany(Start).ToList();
            var failures = new List<string>();
            // Commit cursors and results together so a cancelled load never
            // skips a page on retry. Completion order cannot change source order.
            while (loaded.Count + pending.Count < target && remaining.Count != 0)
            {
                ct.ThrowIfCancellationRequested();
                var batches = await Task.WhenAll(remaining.GroupBy(c => c.Source)
                    .Select(group => Fetch(group, ct))).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                // Only a complete outage needs a retry card. A working catalogue
                // can legitimately have no matches, even if another one failed.
                if (pending.Count == 0 && batches.All(b => b.Error != null))
                    throw new InvalidOperationException(language switch
                    {
                        "zh-CN" => "加载失败，点击重试",
                        "zh-TW" => "載入失敗，點選重試",
                        _ => "Loading failed. Click to retry."
                    });
                remaining = batches.SelectMany(b => b.More).ToList();
                foreach (var batch in batches)
                {
                    if (batch.Error != null) failures.Add(batch.Error);
                    foreach (var project in batch.Projects)
                    {
                        if (legacyForge && project.Loaders.Length > 0 && !project.Loaders.Contains("forge")) continue;
                        if (query.StrictLoader && query.Loaders.Length > 0 &&
                            !LoaderOptions.MatchesStrict(project.Loaders, query.Loaders)) continue;
                        if (pending.Any(p => CatalogRanking.Same(p, project)) ||
                            loaded.Any(p => CatalogRanking.Same(p, project))) continue;
                        pending.Add(project);
                    }
                }
                if (failures.Count != 0) break;
            }
            var ranked = CatalogRanking.Sort(pending, query.Text);
            ct.ThrowIfCancellationRequested();
            loaded.AddRange(ranked);
            errors.AddRange(failures);
            cursors = remaining;
            CurrentPage = Math.Min(page, Math.Max(0, loaded.Count - 1) / PageSize);
            var rows = CatalogRanking.Labels(loaded, CurrentPage * PageSize, PageSize);
            return new(rows, loaded.Count > (CurrentPage + 1) * PageSize || remaining.Count != 0, [.. errors])
                { ActualPage = CurrentPage };
        }
        finally { gate.Release(); }
    }

    private async Task<Batch> Fetch(IGrouping<Source, Cursor> group, CancellationToken ct)
    {
        Source source = group.Key;
        bool curse = source == Source.CurseForge;
        List<Project> projects = [];
        List<Cursor> more = [];
        try
        {
            foreach (var cursor in group)
            {
                ct.ThrowIfCancellationRequested();
                string path = cursor.Path + (curse ? "&index=" : "&offset=") + cursor.Offset;
                var root = await request(source, path, ct).ConfigureAwait(false);
                var rows = root[curse ? "data" : "hits"] as JsonArray
                    ?? throw new InvalidDataException("Missing catalogue results");
                foreach (var row in rows.Rows())
                {
                    var project = curse ? CurseProject(row) : ModrinthProject(source, row);
                    if (project != null) projects.Add(WikiAliases.Identify(project, project.Slug, language));
                }
                int next = checked(cursor.Offset + rows.Count);
                long total = curse ? root["pagination"].Number("totalCount") : root.Number("total_hits");
                if (rows.Count > 0 && next < total && (!curse || next < 10000))
                    more.Add(cursor with { Offset = next });
            }

            projects = projects.DistinctBy(p => p.Id).ToList();
            if (source == Source.Modrinth && query.Games.Length != 0 && query.Kind is Kind.Mod or Kind.Modpack)
                projects = await FilterVersions(projects, ct).ConfigureAwait(false);
            return new(projects, more);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Keep only the source ID for diagnostics, never raw response details.
            return new([], [], source.ToString());
        }
    }

    // A project may support Fabric on one version and Forge on another.
    // Project-level facets alone cannot prove the requested combination.
    private async Task<List<Project>> FilterVersions(List<Project> projects, CancellationToken ct)
    {
        List<Project> filtered = [];
        foreach (var batch in projects.Chunk(100))
        {
            string path = "versions?include_changelog=false&project_ids=" + Encode(batch.Select(p => p.Id)) +
                "&game_versions=" + Encode(query.Games);
            var versions = await request(Source.Modrinth, path, ct).ConfigureAwait(false) as JsonArray
                ?? throw new InvalidDataException("Missing version list");
            var byId = versions.Rows().Where(v => v["game_versions"] == null ||
                v["game_versions"].Strings().Intersect(query.Games, StringComparer.OrdinalIgnoreCase).Any())
                .ToLookup(v => v.Field("project_id"));
            foreach (var project in batch)
            {
                if (!byId.Contains(project.Id)) continue;
                var loaders = ModLoaders(byId[project.Id].SelectMany(v => v["loaders"].Strings()));
                var wanted = query.Loaders.Select(LoaderOptions.Category).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!legacyForge && wanted.Count > 0 &&
                    !loaders.Intersect(wanted, StringComparer.OrdinalIgnoreCase).Any()) continue;
                filtered.Add(project with { Loaders = loaders });
            }
        }
        return filtered;
    }

    private static string[] ModLoaders(IEnumerable<string> labels) => LoaderOptions.LoaderTags(labels);

    private Project? CurseProject(JsonNode row)
    {
        var tags = row["categories"].Rows().Select(c => c.Field("id")).Distinct().ToArray();
        if (row.Number("classId") is > 0 and var id && id != ClassId(query.Kind) ||
            query.Kind == Kind.Resourcepack && tags.Contains("5193")) return null;
        var indexes = row["latestFilesIndexes"].Rows().ToList();
        var labels = row["latestFiles"].Rows().SelectMany(v => v["gameVersions"].Strings()).ToArray();
        var games = indexes.Select(v => v.Field("gameVersion")).Concat(labels)
            .Where(s => s.Length > 0 && char.IsDigit(s[0])).Distinct().ToArray();
        var loaders = ModLoaders(labels.Concat(indexes.Select(v =>
            LoaderOptions.FromCurseForgeId((int)v.Number("modLoader")) ?? "")));
        return new Project(query.Kind, Source.CurseForge, Catalog.Id(row.Field("id")), row.Field("name"),
            string.Join(", ", row["authors"].Rows().Select(a => a.Field("name"))), row.Field("summary"),
            row.Number("downloadCount"), row["links"].Field("websiteUrl"), row["logo"].Field("thumbnailUrl"))
        {
            Tags = tags, Games = games, Loaders = loaders, Slug = row.Field("slug"),
            AllowDistribution = row["allowModDistribution"]?.GetValue<bool>() == true,
            Updated = row.Field("dateReleased") is { Length: > 0 } date ? date : row.Field("dateModified")
        };
    }

    private Project? ModrinthProject(Source source, JsonNode hit)
    {
        var tags = hit["categories"].Strings();
        var labels = tags.Concat(hit["loaders"].Strings()).ToArray();
        var loaders = ModLoaders(labels);
        string type = query.Kind == Kind.Plugin ? "mod" : query.Kind.ToString().ToLowerInvariant();
        string actual = hit.Field("project_type");
        if (actual != "" && actual != type && !(query.Kind == Kind.Datapack && actual == "mod" && labels.Contains("datapack"))) return null;
        if (query.Kind == Kind.Mod && loaders.Length == 0 && (labels.Contains("datapack") || labels.Intersect(Plugins).Any())) return null;
        string slug = hit.Field("slug");
        return new Project(query.Kind, source, Catalog.Id(hit.Field("project_id") is { Length: > 0 } id ? id : hit.Field("id")),
            hit.Field("title"), hit.Field("author"), hit.Field("description"), hit.Number("downloads"),
            source == Source.Builder ? BuilderEndpoint.Home : $"https://modrinth.com/{type}/{Uri.EscapeDataString(slug)}",
            Catalog.Icon(source, hit.Field("icon_url")))
        {
            Tags = tags, Loaders = loaders, Games = (hit["game_versions"] ?? hit["versions"]).Strings(), Slug = slug,
            Updated = hit.Field("date_modified") is { Length: > 0 } date ? date : hit.Field("updated")
        };
    }
}
