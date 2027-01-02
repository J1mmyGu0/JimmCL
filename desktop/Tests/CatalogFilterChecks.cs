using System.Text.Json;
using System.Text.Json.Nodes;
using JimmCL.Desktop.ResourcesUi;

internal static class CatalogFilterChecks
{
    private static JsonNode Json(object data) => JsonSerializer.SerializeToNode(data)!;
    private static Dictionary<string, string> Fields(string uri) => uri.Split('?', 2)[1].Split('&')
        .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

    internal static void Run(Action<bool, string> require)
    {
        Task.Run(async () =>
        {
            var q = new Query(Kind.Mod, Source.All, "A & B", ["1.21.1", "1.21.4", "1.20.1", "26.1", "26.2", "26.1"],
                ["Fabric", "NeoForge", "fabric"], ["412/technology", "410/", "/game-mechanics"]);
            require(q.Games.Length == 5 && q.Loaders.Length == 2 && q.Game == "" && q.Loader == "" && q.Category == "",
                "Multi-select values are unique and do not preselect an arbitrary version");
            require(new Query(Kind.Mod, Source.All, "", "26.1", "Fabric", "410/") ==
                new Query(Kind.Mod, Source.All, "", ["26.1"], ["Fabric"], ["410/"]), "Query retry uses value equality");
            Source[] Sources(params string[] tags) => CatalogSearch.Sources(
                new(Kind.Mod, Source.All, "", [], [], tags), true, true);
            require(Sources("410/", "407/").SequenceEqual([Source.CurseForge]) &&
                Sources("/utility").SequenceEqual([Source.Modrinth, Source.Builder]) &&
                Sources("410/", "/utility").Length == 3 &&
                CatalogSearch.Sources(new(Kind.Mod, Source.Modrinth, "", "", "", "410/"), true, true).Length == 0 &&
                CatalogSearch.Sources(new(Kind.World, Source.All, "", "", "", "248/"), true, true).SequenceEqual([Source.CurseForge]),
                "A source without a matching category is skipped, never queried without the filter");

            var paths = new List<string>();
            var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            string search = "", versions = "";
            async Task<JsonNode> Fetch(Source source, string path, CancellationToken ct)
            {
                if (source == Source.CurseForge)
                {
                    paths.Add(path);
                    await both.Task.WaitAsync(TimeSpan.FromSeconds(3), ct);
                    return Json(new
                    {
                        data = new[] { new { id = 111, name = "First", classId = 6, categories = new[] { new { id = 412 } },
                            latestFilesIndexes = new[] { new { gameVersion = "26.2", modLoader = 6 } },
                            dateReleased = "2026-07-02T00:00:00Z", downloadCount = 3 } },
                        pagination = new { totalCount = 1 }
                    });
                }
                if (path.StartsWith("search?"))
                {
                    search = path;
                    both.TrySetResult();
                    return Json(new
                    {
                        hits = new[] { new { project_id = "ok", title = "Second" }, new { project_id = "wrong", title = "Wrong" } },
                        total_hits = 2
                    });
                }
                versions = path;
                return Json(new[]
                {
                    new { project_id = "ok", game_versions = new[] { "26.1" }, loaders = new[] { "neoforge" } },
                    new { project_id = "wrong", game_versions = new[] { "26.1" }, loaders = new[] { "forge" } },
                    new { project_id = "wrong", game_versions = new[] { "1.17" }, loaders = new[] { "fabric" } }
                });
            }
            var session = new CatalogSearch(q, CatalogSearch.Sources(q, true, false), "en-US", Fetch);
            var page = await session.ReadAsync(0, default);
            require(paths.Count == 4 && paths.All(path => Fields(path)["searchFilter"] == q.Text &&
                Fields(path)["modLoaderTypes"] == "[4,6]" && !path.Contains("categoryIds")) &&
                paths.Select(Fields).GroupBy(p => p["categoryId"]).OrderBy(g => g.Key).Select(g => g.Key).SequenceEqual(["410", "412"]) &&
                paths.Select(Fields).GroupBy(p => p["categoryId"]).All(g => g.SelectMany(p =>
                    JsonSerializer.Deserialize<string[]>(p["gameVersions"])!).SequenceEqual(q.Games)),
                "Concurrent CurseForge search unions individual tags and four-version chunks");
            var facets = JsonSerializer.Deserialize<string[][]>(Fields(search)["facets"])!;
            require(Fields(search)["query"] == q.Text && facets.Length == 4 &&
                facets.Any(g => g.SequenceEqual(["categories:technology", "categories:game-mechanics"])) &&
                facets.Any(g => g.SequenceEqual(["categories:fabric", "categories:neoforge"])) &&
                facets.Any(g => g.SequenceEqual(q.Games.Select(v => "versions:" + v))),
                "Modrinth sends one OR facet per group and AND between groups");
            require(versions.StartsWith("versions?") && Fields(versions)["project_ids"] == "[\"ok\",\"wrong\"]" &&
                JsonSerializer.Deserialize<string[]>(Fields(versions)["game_versions"])!.SequenceEqual(q.Games) &&
                page.Projects.Count == 2 && !page.HasMore && page.Errors.Count == 0 &&
                page.Projects.Single(p => p.Id == "ok").Loaders.SequenceEqual(["neoforge"]) &&
                page.Projects.Single(p => p.Id == "111") is { Tags: ["412"], Games: ["26.2"], Loaders: ["neoforge"], Updated.Length: > 0 },
                "Cross-version loader mismatch removed, duplicate category hits collapsed, metadata retained");

            await Paging(require);
            await Failure(require);
            Ranking(require);
            Dependencies(require);
        }).GetAwaiter().GetResult();
    }

    private static async Task Paging(Action<bool, string> require)
    {
        List<int> offsets = [];
        var q = new Query(Kind.Resourcepack, Source.CurseForge, "", "", "", "");
        var session = new CatalogSearch(q, [Source.CurseForge], "en-US", (_, path, _) =>
        {
            int offset = int.Parse(Fields(path)["index"]);
            offsets.Add(offset);
            var data = Enumerable.Range(0, 40).Select(i => new
            {
                id = offset + i + 1, name = "Pack " + i, classId = 12,
                categories = new[] { new { id = offset == 40 ? 403 : 5193 } }
            });
            return Task.FromResult(Json(new { data, pagination = new { totalCount = 120 } }));
        });
        var first = await session.ReadAsync(0, default);
        var next = await session.ReadAsync(1, default);
        require(offsets.SequenceEqual([0, 40, 80]) && first.HasMore && first.Projects.Count == 40 &&
            next.ActualPage == 0 && !next.HasMore && next.Projects.SequenceEqual(first.Projects),
            "Empty filtered batches are skipped, a fully filtered final page retains every previous row");

        string legacy = "";
        var old = new Query(Kind.Mod, Source.CurseForge, "", "1.12.2", "Forge", "");
        var result = await new CatalogSearch(old, [Source.CurseForge], "en-US", (_, path, _) =>
        {
            legacy = path;
            return Task.FromResult(Json(new { data = new[]
            {
                new { id = 1, latestFilesIndexes = new[] { new { gameVersion = "1.12.2", modLoader = 0 } } },
                new { id = 2, latestFilesIndexes = new[] { new { gameVersion = "1.12.2", modLoader = 4 } } }
            }}));
        }).ReadAsync(0, default);
        require(!legacy.Contains("modLoader") && old.Loader == "Forge" && result.Projects.Single().Id == "1",
            "Legacy Forge accepts unmarked files without changing the install target");
    }

    private static async Task Failure(Action<bool, string> require)
    {
        var q = new Query(Kind.Mod, Source.All, "", "", "", "");
        var partial = await new CatalogSearch(q, [Source.CurseForge, Source.Modrinth], "en-US", (source, _, _) =>
            source == Source.CurseForge ? throw new IOException("fixture-private") :
            Task.FromResult(Json(new { hits = new[] { new { project_id = "x", title = "OK" } }, total_hits = 1 })))
            .ReadAsync(0, default);
        require(partial.Projects.Single().Name == "OK" && partial.Errors.Single().StartsWith("CurseForge") &&
            !partial.Errors[0].Contains("fixture-private"), "One source failure keeps the other source and redacts provider errors");

        var empty = await new CatalogSearch(q, [Source.Modrinth, Source.Builder], "zh-CN", (source, _, _) =>
            source == Source.Builder ? throw new IOException("fixture-private") :
            Task.FromResult(Json(new { hits = Array.Empty<object>(), total_hits = 0 }))).ReadAsync(0, default);
        require(empty.Projects.Count == 0 && !empty.HasMore && empty.Errors.Single() == "Builder",
            "An empty response from a working catalogue remains an empty page");

        bool online = false;
        var retry = new CatalogSearch(q, [Source.Builder], "zh-CN", (_, _, _) =>
            online ? Task.FromResult(Json(new { hits = Array.Empty<object>(), total_hits = 0 }))
                : throw new IOException("fixture-private"));
        string? error = null;
        try { await retry.ReadAsync(0, default); }
        catch (InvalidOperationException ex) { error = ex.Message; }
        require(error == "加载失败，点击重试", "A total outage offers retry without naming providers");
        online = true;
        require((await retry.ReadAsync(0, default)).Errors.Count == 0, "Retry starts with clean provider state");

        using var cancel = new CancellationTokenSource();
        bool interrupted = false;
        int count = 0;
        var waiting = new CatalogSearch(q, [Source.CurseForge, Source.Modrinth], "en-US", async (_, _, ct) =>
        {
            if (++count == 2) cancel.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            return Json(new { });
        });
        try { await waiting.ReadAsync(0, cancel.Token).WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (OperationCanceledException) { interrupted = true; }
        require(interrupted && count == 2, "Changing filters interrupts both pending provider calls");
    }

    private static void Ranking(Action<bool, string> require)
    {
        static Project Item(Source source, string id, string name, long downloads) =>
            new(Kind.Mod, source, id, name, "", "", downloads, "", "")
            { Updated = "2026-09-01T00:00:00Z", Loaders = ["fabric"], Games = ["1.21.1"] };
        var cf = Item(Source.CurseForge, "1", "Sodium", 100);
        var mr = Item(Source.Modrinth, "abc", "Sodium", 60);
        var other = Item(Source.Modrinth, "def", "Different", 101);
        require(CatalogRanking.Same(cf, mr) && !CatalogRanking.Same(cf, mr with { Loaders = ["forge"] }) &&
            !CatalogRanking.Same(cf, mr with { Updated = "2026-09-10T00:00:00Z" }) &&
            !CatalogRanking.Same(cf with { WikiId = 123 }, other with { WikiId = 123 }) &&
            !CatalogRanking.Same(cf, mr with { Source = Source.Builder, Id = "1" }),
            "Duplicates require matching metadata and never merge independent Builder identifiers");
        require(CatalogRanking.Labels([cf, mr with { Name = " SODIUM " }, other], 0, 3)
            .Select(p => p.ShowSource).SequenceEqual([true, true, false]), "Only same-name results on both platforms show source");
        require(CatalogRanking.Sort([cf, mr], "")[0] == mr &&
            CatalogRanking.Sort([cf with { Kind = Kind.Datapack }, mr with { Kind = Kind.Datapack }], "")[0].Source == Source.CurseForge &&
            CatalogRanking.Sort([other, cf], "Sodium")[0] == cf, "PCL download multipliers and search relevance");
    }

    private static void Dependencies(Action<bool, string> require)
    {
        var file = Catalog.ModrinthFile(Json(new
        {
            files = new[] { new { filename = "sample.jar" } },
            dependencies = new[]
            {
                new { project_id = "p", version_id = "v", dependency_type = "required" },
                new { project_id = "", version_id = "other", dependency_type = "required" },
                new { project_id = "skip", version_id = "skip", dependency_type = "optional" }
            }
        }))!;
        require(file.Required.SequenceEqual(["p"]) && file.RequiredVersions.SequenceEqual([("p", "v"), ("", "other")]),
            "Version-only required dependencies survive alongside known project IDs");
        var row = Json(new { id = 12345001, fileName = "A + B.jar", isAvailable = true,
            hashes = new[] { new { algo = 1, value = new string('a', 40) } } });
        require(Catalog.CurseFile(row, true).Url == "https://edge.forgecdn.net/files/12345/1/A%20%2B%20B.jar" &&
            Catalog.CurseFile(row).Url == "", "Public distribution is required for the HTTPS eight-digit file ID fallback");
    }
}
