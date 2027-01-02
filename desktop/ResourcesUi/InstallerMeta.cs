// Adapted from PCL-CE 4deb50b, Download/Loaders/{Formatting,Specs,Versioning}
// and the four corresponding metadata providers. Apache-2.0, see ThirdParty/Community.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.ResourcesUi;

internal sealed partial class InstallerCatalog
{
    internal async Task<InstallerGroup[]> MetadataAsync(string page, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (page == "labymod")
        {
            var rows = await Task.WhenAll(LabyChannel("production", ct), LabyChannel("snapshot", ct)).ConfigureAwait(false);
            return [new("", rows)];
        }

        const string bmcl = "https://bmclapi2.bangbang93.com";
        string[] endpoints = page switch
        {
            "fabric" => ["https://meta.fabricmc.net/v2/versions", bmcl + "/fabric-meta/v2/versions"],
            "legacyfabric" => ["https://meta.legacyfabric.net/v2/versions"],
            "liteloader" => ["https://dl.liteloader.com/versions/versions.json",
                bmcl + "/liteloader/list", bmcl + "/maven/com/mumfrey/liteloader/versions.json"],
            _ => throw new ArgumentOutOfRangeException(nameof(page))
        };
        int policy = context.Settings.VersionSource;
        if (policy == 0 && endpoints.Length > 1) endpoints = [.. endpoints.Skip(1), endpoints[0]];
        for (int i = 0; i < endpoints.Length; i++)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(i+1 < endpoints.Length ? (i == 0 ? 6 : 12) : 30));
            try
            {
                var data = await InstallerJson(endpoints[i], deadline.Token).ConfigureAwait(false);
                var result = page == "liteloader" ? LiteGroups(data) : FabricGroup(data, page == "legacyfabric");
                if (result.Length != 0) return result;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && i + 1 < endpoints.Length &&
                ex is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidDataException)
            {
                // A failed or malformed list may be retried on the next HTTPS source.
            }
        }
        throw MissingInstallers();
    }

    private InvalidDataException MissingInstallers() => new(context.T("没有可用的安装器版本。",
        "No installer versions are available.", "沒有可用的安裝程式版本。"));

    private async Task<JsonNode> InstallerJson(string url, CancellationToken ct)
    {
        using var response = await context.Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(8 * 1024 * 1024, ct).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return JsonNode.Parse(bytes) ?? throw MissingInstallers();
    }

    private string InstallerType(bool preview) => preview
        ? context.T("测试版", "Preview", "測試版") : context.T("稳定版", "Stable", "穩定版");

    private static bool SafeVersion(string value) => Regex.IsMatch(value, @"\A[0-9A-Za-z][0-9A-Za-z_.+-]{0,99}\z") &&
        !value.Contains("..", StringComparison.Ordinal);

    private InstallerGroup[] FabricGroup(JsonNode data, bool legacy)
    {
        if (data is not JsonObject root || root["installer"] is not JsonArray installers) return [];
        var items = new List<InstallerItem>();
        string service = legacy ? "legacyfabric" : "fabricmc";
        foreach (var entry in installers.OfType<JsonObject>())
        {
            string version = entry.Field("version");
            if (!SafeVersion(version) || !Uri.TryCreate(entry.Field("url"), UriKind.Absolute, out var url) ||
                !WebPolicy.IsHttps(url) || url.Host != $"maven.{service}.net" || !url.IsDefaultPort ||
                url.Query != "" || url.Fragment != "") continue;
            string file = $"fabric-installer-{version}.jar";
            if (Uri.UnescapeDataString(url.AbsolutePath) != $"/net/{service}/fabric-installer/{version}/{file}") continue;
            string title = legacy ? version : version.Replace("+build", "");
            string? digest = null;
            foreach (var (field, length) in new[] { ("sha512", 128), ("sha256", 64), ("sha1", 40) })
            {
                var hash = entry.Field(field);
                if (hash.Length != length || !hash.All(Uri.IsHexDigit)) continue;
                digest = hash;
                break;
            }
            items.Add(new(title, InstallerType(!entry.Field("stable").Equals("true", StringComparison.OrdinalIgnoreCase)),
                file, [url.AbsoluteUri], legacy ? null : "https://fabricmc.net/blog", digest,
                Math.Max(0, entry.Number("size")), "Blocks/Fabric"));
        }
        return items.Count == 0 ? [] : [new("", items.ToArray())];
    }

    private async Task<InstallerItem> LabyChannel(string channel, CancellationToken ct)
    {
        var manifest = await InstallerJson($"https://releases.r2.labymod.net/api/v1/manifest/{channel}/latest.json", ct)
            .ConfigureAwait(false);
        if (manifest is not JsonObject data || !SafeVersion(data.Field("labyModVersion"))) throw MissingInstallers();
        bool snapshot = channel == "snapshot";
        string info = snapshot ? context.T("快照版", "Snapshot", "快照") : InstallerType(false);
        // The manifest's size and SHA-1 describe LabyMod itself, not the Java installer.
        return new(data.Field("labyModVersion") + " " + info, info,
            snapshot ? "LabyMod4SnapshotInstaller.jar" : "LabyMod4ProductionInstaller.jar",
            [$"https://releases.labymod.net/api/v1/installer/{channel}/java"],
            "https://www.labymod.net/zh_Hans/download", Icon: "Blocks/LabyMod");
    }

    private static IEnumerable<(string Game, JsonObject Build)> LiteEntries(JsonNode data)
    {
        if (data is JsonObject root && root["versions"] is JsonObject versions)
        {
            foreach (var (game, obj) in versions)
                if (obj is JsonObject entry && (entry["artefacts"] ?? entry["snapshots"]) is JsonObject artifacts &&
                    artifacts["com.mumfrey:liteloader"] is JsonObject library && library["latest"] is JsonObject build)
                    yield return (game, build);
        }
        else if (data is JsonArray list)
        {
            // BMCLAPI's compact index also works when the original Maven mirror is down.
            foreach (var entry in list.OfType<JsonObject>())
                if (entry["build"] is JsonObject build) yield return (entry.Field("mcversion"), build);
        }
    }

    private InstallerGroup[] LiteGroups(JsonNode data)
    {
        var rows = new List<(Version? Group, Version? Game, InstallerItem Item)>();
        foreach (var (game, build) in LiteEntries(data).DistinctBy(e => e.Game))
        {
            if (!SafeVersion(game) || game.StartsWith("1.5", StringComparison.Ordinal) ||
                game.StartsWith("1.6", StringComparison.Ordinal)) continue;
            Version.TryParse(game, out var version);
            bool legacy = version is { Major: 1, Minor: < 8 };
            string release = game is "1.8" or "1.9" ? game + ".0" : game;
            string file = $"liteloader-installer-{release}-00-SNAPSHOT.jar";
            string url;
            if (legacy)
            {
                if (game is not ("1.7.10" or "1.7.2")) continue;
                url = $"https://dl.liteloader.com/redist/{game}/liteloader-installer-{game}-04.jar";
            }
            else
            {
                string path = game == "1.8" ? "ant/dist" : "build/libs";
                url = $"https://jenkins.liteloader.com/job/LiteLoaderInstaller%20{game}/lastSuccessfulBuild/artifact/{path}/{file}";
            }
            string info = InstallerType(build.Field("stream").Equals("SNAPSHOT", StringComparison.OrdinalIgnoreCase));
            if (build.Number("timestamp") is > 0 and <= 253402300799 and var time)
            {
                string date = DateTimeOffset.FromUnixTimeSeconds(time).ToLocalTime()
                    .ToString("g", CultureInfo.GetCultureInfo(context.Language));
                info += "  |  " + context.T($"发布于 {date}", $"Released on {date}", $"發布於 {date}");
            }
            // The library MD5 in versions.json does not apply to this installer.
            // The download page also lists final builds separately from Jenkins.
            // Keep the final archive's filename distinct from a snapshot.
            bool final = !legacy && game is ("1.10.2" or "1.9.4" or "1.8") &&
                build.Field("stream").Equals("RELEASE", StringComparison.OrdinalIgnoreCase);
            if (final)
            {
                file = $"liteloader-installer-{release}-00.jar";
                url = $"https://dl.liteloader.com/redist/{release}/{file}";
            }
            if (legacy) file = Path.GetFileName(url);
            var item = new InstallerItem(game, info, file, [url], legacy ? null : $"https://jenkins.liteloader.com/view/{game}",
                Icon: "Blocks/Egg");
            Version? group = version is { Major: 1 or >= 26, Revision: -1 } ? new(version.Major, version.Minor) : null;
            rows.Add((group, version, item));
        }
        return rows.GroupBy(row => row.Group).OrderByDescending(g => g.Key)
            .Select(g => new InstallerGroup(g.Key?.ToString() ?? context.T("未知版本", "Unknown version", "未知版本"),
                g.OrderByDescending(row => row.Game).ThenByDescending(row => row.Item.Title, StringComparer.Ordinal)
                    .Select(row => row.Item).ToArray())).ToArray();
    }
}
