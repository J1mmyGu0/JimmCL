// Grouping and artifact naming follow the PCL-CE loader presenters and specs
// (Apache-2.0, see ThirdParty/Community/NOTICE.md). No installer is executed.
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.ResourcesUi;

internal sealed partial class InstallerCatalog
{
    const string ForgeMirror = "https://bmclapi2.bangbang93.com";
    const string NeoVersions = "https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/";
    const string ForgePromotions = "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json";
    const string CleanroomReleases = "https://api.github.com/repos/CleanroomMC/Cleanroom/releases?per_page=100";
    readonly Dictionary<string,InstallerItem[]> forgeRows = [];
    JsonObject? promotions;

    async Task<JsonNode> ForgeJson(string url,CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        return await InstallerJson(url,deadline.Token).ConfigureAwait(false);
    }

    static bool ForgeGame(string id) => Regex.IsMatch(id,@"\A[0-9]{1,3}\.[0-9]{1,3}(?:\.[0-9]{1,3})?(?:_pre[0-9]{1,3})?\z");
    static string BuildOrder(string id) => Regex.Replace(id,"[0-9]+",m => m.Value.PadLeft(9,'0'));
    string StableTitle => InstallerType(false);
    string PreviewTitle => InstallerType(true);
    string LatestTitle => context.T("最新版","Latest","最新版");
    InstallerItem AllBuilds(int count) => new(context.T($"全部版本 ({count})",$"All versions ({count})",$"全部版本 ({count})"),"","",[]);

    internal async Task<InstallerGroup[]> ForgeFamilyAsync(string page,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        switch (page)
        {
            case "forge":
                var (games,_) = await ForgeSource(null,ct).ConfigureAwait(false);
                lock (forgeRows) { forgeRows.Clear(); promotions = null; }
                return games.Strings().Where(ForgeGame).Distinct()
                    .OrderByDescending(s => Version.Parse(s.Split('_')[0])).ThenBy(s => s.Contains('_'))
                    .Select(id => new InstallerGroup(id.Replace("_p"," P"),[],id)).ToArray();
            case "neoforge":
                var lists = await Task.WhenAll(NeoVersionsAsync("neoforge",ct),NeoVersionsAsync("forge",ct)).ConfigureAwait(false);
                return NeoGroups(lists[0],lists[1]);
            case "cleanroom":
                return CleanroomGroups(await ForgeJson(CleanroomReleases,ct).ConfigureAwait(false));
            case "optifine":
                return OptiGroups(await ForgeJson(ForgeMirror+"/optifine/versionList",ct).ConfigureAwait(false));
            default: throw new ArgumentOutOfRangeException(nameof(page));
        }
    }

    async Task<(JsonNode Data,string? Recommended)> ForgeSource(string? key,CancellationToken ct)
    {
        bool mirrorFirst = context.Settings.VersionSource == 0;
        for (int index = 0; index < 2; ++index)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(index == 0 ? 6 : 30));
            var token = deadline.Token;
            try
            {
                if ((index == 0) == mirrorFirst)
                {
                    string url = ForgeMirror+"/forge/minecraft"+(key == null ? "" : "/"+key);
                    if (await InstallerJson(url,token).ConfigureAwait(false) is JsonArray { Count:>0 } data)
                        return (data,null);
                    continue;
                }
                // Even the small 1.2.4 page contains the complete game-version menu.
                string page = "https://files.minecraftforge.net/net/minecraftforge/forge/index_"+(key ?? "1.2.4")+".html";
                using var response = await context.Http.GetAsync(page,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await response.Content.LoadIntoBufferAsync(8*1024*1024,token).ConfigureAwait(false);
                string html = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                var result = ForgeIndex(html,key);
                if (result.Data.Count > 0) return result;
            }
            catch (Exception ex) when (index == 0 && !ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidDataException) { }
        }
        throw MissingInstallers();
    }

    // Read only identifiers, release dates and checksums. Advertised hrefs are
    // not download sources; ForgeArtifact builds the trusted Maven URLs.
    static (JsonArray Data,string Recommended) ForgeIndex(string html,string? game)
    {
        var rows = new JsonArray();
        string recommended = "";
        if (game == null)
        {
            foreach (Match match in Regex.Matches(html,@"index_([0-9._a-z]{1,30})\.html")) rows.Add(match.Groups[1].Value);
            return (rows,recommended);
        }
        var paths = new Regex(@"/net/minecraftforge/forge/"+Regex.Escape(game)+
            @"-(?<version>[0-9.]{3,32})(?:-(?<branch>[a-zA-Z0-9._-]{1,40}))?/forge-[a-zA-Z0-9._-]{1,100}-(?<category>installer|universal|client)\.(?<format>jar|zip)");
        foreach (var line in html.Split("<td class=\"download-version\">").Skip(1))
        {
            var files = new JsonArray();
            string version = "", branch = "";
            foreach (string section in line.Split("</li>"))
            {
                var path = paths.Match(section);
                if (!path.Success) continue;
                string sha = Regex.Match(section,@"SHA1:</strong>\s*([a-fA-F0-9]{40})").Groups[1].Value;
                if (sha.Length == 0) continue;
                version = path.Groups["version"].Value;
                branch = path.Groups["branch"].Value;
                files.Add(new JsonObject { ["category"]=path.Groups["category"].Value,["format"]=path.Groups["format"].Value,["hash"]=sha });
            }
            if (files.Count == 0) continue;
            string time = Regex.Match(line,"download-time\" title=\"([0-9: -]+)\"").Groups[1].Value;
            if (line.Contains("promo-recommended")) recommended = version;
            rows.Add(new JsonObject { ["mcversion"]=game,["version"]=version,["branch"]=branch,["files"]=files,
                ["modified"]=time.Replace(' ','T')+"Z" });
        }
        return (rows,recommended);
    }

    async Task<string[]> NeoVersionsAsync(string package,CancellationToken ct)
    {
        string official = NeoVersions+package;
        string mirror = ForgeMirror+"/neoforge/meta/api/maven/details/releases/net/neoforged/"+package;
        bool mirrorFirst = context.Settings.VersionSource == 0;
        for (int i = 0; i < 2; i++)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(i == 0 ? 8 : 30));
            try
            {
                var data = await InstallerJson((i == 0) == mirrorFirst ? mirror : official,deadline.Token).ConfigureAwait(false);
                if (data is not JsonObject) continue;
                var names = data["versions"] is JsonArray array ? array.Strings() :
                    data["files"].Rows().OfType<JsonObject>().Where(x => x.Field("type") == "DIRECTORY")
                        .Select(x => x.Field("name")).ToArray();
                if (names.Length > 0) return names;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && (i == 0 || package == "forge") &&
                ex is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidDataException) { }
        }
        // A missing legacy 1.20.1 repository must not hide the current releases.
        if (package == "forge") return [];
        throw MissingInstallers();
    }

    internal async Task<InstallerItem[]> ForgeRowsAsync(string key,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!ForgeGame(key)) throw new InvalidDataException("Invalid Minecraft version");
        JsonObject? promos;
        lock (forgeRows)
        {
            if (forgeRows.TryGetValue(key,out var cached)) return cached;
            promos = promotions;
        }
        var (list,badge) = await ForgeSource(key,ct).ConfigureAwait(false);
        if (badge == null && promos == null)
        {
            // Recommendations are optional; a missing badge must not hide the actual files.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                var data = await ForgeJson(ForgePromotions,timeout.Token).ConfigureAwait(false);
                if (data["promos"] is JsonObject found)
                    lock (forgeRows) promos = promotions = found;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException) { }
        }
        ct.ThrowIfCancellationRequested();
        var rows = list.Rows().OfType<JsonObject>().Select(row => ForgeArtifact(key,row)).OfType<InstallerItem>()
            .DistinctBy(x => x.FileName).OrderByDescending(x => Version.Parse(x.Title)).ToArray();
        if (rows.Length > 1)
        {
            var featured = new List<InstallerItem>();
            string recommended = badge ?? promos.Field(key+"-recommended");
            if (rows.LastOrDefault(x => x.Title == recommended) is { } best && best != rows[0])
                featured.Add(best with { Info = context.T("推荐版","Recommended","推薦版")+"  |  "+StableTitle });
            featured.Add(rows[0] with { Info = LatestTitle+"  |  "+StableTitle });
            rows = [.. featured,AllBuilds(rows.Length),.. rows];
        }
        if (rows.Length > 0) lock (forgeRows) forgeRows[key] = rows;
        return rows;
    }

    InstallerItem? ForgeArtifact(string game,JsonObject row)
    {
        string version = row.Field("version"), branch = row.Field("branch");
        if (row.Field("mcversion") != game || !Version.TryParse(version,out var build) ||
            !Regex.IsMatch(version,@"\A[0-9]+(?:\.[0-9]+){1,3}\z") ||
            branch.Length > 0 && !SafeVersion(branch)) return null;
        if (version is "11.15.1.2318" or "11.15.1.1902" or "11.15.1.1890") branch = "1.8.9";
        if (game == "1.7.10" && build.Revision >= 1300 && branch == "") branch = game;
        string full = game+"-"+version+(branch == "" ? "" : "-"+branch);
        var files = row["files"].Rows().OfType<JsonObject>().ToArray();
        foreach (string category in new[] { "installer","universal","client" })
        {
            string ext = category == "installer" ? "jar" : "zip";
            var file = files.FirstOrDefault(f => f.Field("category") == category && f.Field("format") == ext);
            if (file == null) continue;
            string hash = file.Field("hash");
            if (hash.Length != 0 && (hash.Length is not (32 or 40 or 64 or 128) || !hash.All(Uri.IsHexDigit))) continue;
            string path = $"/net/minecraftforge/forge/{full}/forge-{full}";
            string suffix = $"-{category}.{ext}";
            string official = "https://maven.minecraftforge.net"+path;
            string info = DateTimeOffset.TryParse(row.Field("modified"),out var date)
                ? context.T("发布于 ","Released ","發布於 ")+date.ToLocalTime().ToString("g") : "";
            return new(version,info,$"forge-{full}{suffix}",[ForgeMirror+"/maven"+path+suffix,official+suffix],
                official+"-changelog.txt",hash.Length > 0 ? hash : null,file.Number("size"),"Blocks/Anvil");
        }
        return null;
    }

    InstallerGroup[] NeoGroups(IEnumerable<string> modern,IEnumerable<string> legacy)
    {
        var items = new List<(string Game,bool Preview,InstallerItem Item)>();
        foreach (var api in modern.Concat(legacy).Distinct())
        {
            string game, title = api, package = "neoforge";
            if (Regex.IsMatch(api,@"\A1\.20\.1-47\.[0-9]+\.[0-9]+\z"))
            {
                game = "1.20.1";
                title = api["1.20.1-".Length..];
                package = "forge";
            }
            else if (Regex.IsMatch(api,@"\A0\.[0-9]{2}w[0-9]{2}[a-z]+\.[0-9]+(?:-beta)?\z"))
                game = api.Split('.')[1];
            else
            {
                if (!Regex.IsMatch(api,@"\A(?:[0-9]{1,6}\.){2,3}[0-9]{1,6}(?:-(?:alpha|beta)(?:\.[0-9]+)?(?:\+(?:snapshot|pre|rc)-[0-9]+)?)?\z") ||
                    !Version.TryParse(api.Split('-')[0],out var v) || v.Major is < 20 or > 39) continue;
                game = v.Major >= 24 ? $"{v.Major}.{v.Minor}"+(v.Build > 0 ? $".{v.Build}" : "")
                    : $"1.{v.Major}"+(v.Minor > 0 ? $".{v.Minor}" : "");
                if (api.Contains('+')) game += "-"+api.Split('+')[1];
            }
            string path = $"/net/neoforged/{package}/{api}/{package}-{api}";
            string official = "https://maven.neoforged.net/releases"+path;
            bool preview = api.Contains("-beta") || api.Contains("-alpha");
            items.Add((game,preview,new(title,preview ? PreviewTitle : StableTitle,$"neoforge-{api}-installer.jar",
                [ForgeMirror+"/maven"+path+"-installer.jar",official+"-installer.jar"],official+"-changelog.txt",Icon:"Blocks/NeoForge")));
        }
        return items.GroupBy(x => x.Game).OrderByDescending(g => BuildOrder(g.Key),StringComparer.Ordinal)
            .Select(g =>
            {
                var builds = g.OrderByDescending(x => BuildOrder(x.Item.Title),StringComparer.Ordinal).ToArray();
                var rows = new List<InstallerItem>();
                if (builds.Length > 1)
                {
                    var stable = builds.FirstOrDefault(x => !x.Preview).Item;
                    if (stable != null) rows.Add(stable with { Info = LatestTitle+"  |  "+stable.Info });
                    if (builds[0].Preview) rows.Add(builds[0].Item with { Info = LatestTitle+"  |  "+PreviewTitle });
                    rows.Add(AllBuilds(builds.Length));
                }
                return new InstallerGroup(g.Key,[.. rows,.. builds.Select(s => s.Item)]);
            }).ToArray();
    }

    InstallerGroup[] CleanroomGroups(JsonNode releases)
    {
        var rows = new List<InstallerItem>();
        foreach (var release in releases.Rows().OfType<JsonObject>())
        {
            string tag = release.Field("tag_name");
            if (!Regex.IsMatch(tag,@"\A[0-9]+\.[0-9]+\.[0-9]+(?:-(?:alpha|beta)(?:\.[0-9]+)?)?\z") ||
                release.Field("draft").Equals("true",StringComparison.OrdinalIgnoreCase)) continue;
            string name = $"cleanroom-{tag}-installer.jar";
            var asset = release["assets"].Rows().OfType<JsonObject>().FirstOrDefault(a => a.Field("name") == name);
            if (asset == null) continue;
            string digest = asset.Field("digest");
            if (digest.Length > 0 && !Regex.IsMatch(digest,@"\Asha256:[0-9a-fA-F]{64}\z")) continue;
            // Release bodies contain the changelog. Most releases have no separate -changelog.txt asset.
            const string root = "https://github.com/CleanroomMC/Cleanroom/releases/";
            rows.Add(new(tag,tag.Contains('-') ? PreviewTitle : StableTitle,name,[root+"download/"+tag+"/"+name],
                root+"tag/"+tag,digest.Length == 0 ? null : digest[7..],asset.Number("size"),"Blocks/Cleanroom"));
        }
        if (rows.Count == 0) return [];
        var sorted = rows.DistinctBy(x => x.FileName).OrderByDescending(x => BuildOrder(x.Title),StringComparer.Ordinal).ToArray();
        return [new("1.12.2",[sorted[0] with { Info = LatestTitle+"  |  "+sorted[0].Info },AllBuilds(sorted.Length),.. sorted])];
    }

    // The official OptiFine address is short lived. Resolve it only if the
    // mirror failed, and never trust a supplied host or a different filename.
    internal async IAsyncEnumerable<string> InstallerSources(InstallerItem item,[EnumeratorCancellation] CancellationToken ct)
    {
        foreach (string source in item.Urls)
        {
            ct.ThrowIfCancellationRequested();
            yield return source;
        }
        if (item.Urls.Length != 1 || !item.Urls[0].StartsWith(ForgeMirror+"/optifine/",StringComparison.Ordinal) ||
            !Regex.IsMatch(item.FileName,@"\A(?:preview_)?OptiFine_[a-zA-Z0-9._-]{1,128}\.jar\z")) yield break;
        ct.ThrowIfCancellationRequested();
        string? link = null;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            using var request = new HttpRequestMessage(HttpMethod.Get,"https://optifine.net/adloadx?f="+item.FileName);
            request.Headers.Accept.ParseAdd("text/html");
            request.Headers.AcceptLanguage.ParseAdd("en-US,en;q=0.5");
            request.Headers.Add("X-Requested-With","XMLHttpRequest");
            using var response = await context.Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(1024*1024,deadline.Token).ConfigureAwait(false);
            var html = System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false));
            string pattern = @"href\s*=\s*['""]/?(downloadx\?f="+Regex.Escape(item.FileName)+@"&x=[a-zA-Z0-9_-]{1,128})['""]";
            var match = Regex.Match(html,pattern);
            if (match.Success) link = "https://optifine.net/"+match.Groups[1].Value;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or IOException or OperationCanceledException) { }
        ct.ThrowIfCancellationRequested();
        if (link != null) yield return link;
    }

    InstallerGroup[] OptiGroups(JsonNode source)
    {
        var builds = new List<(string Game,InstallerItem Row)>();
        foreach (var group in source.Rows().OfType<JsonObject>().GroupBy(r => r.Field("mcversion")))
        {
            string mc = group.Key;
            if (!Regex.IsMatch(mc,@"\A(?:[0-9]{1,3}\.[0-9]{1,3}(?:\.[0-9]{1,3})?(?:-(?:pre|rc)[0-9]+)?|[0-9]{2}w[0-9]{2}[a-z]+)\z")) continue;
            string key = Version.TryParse(mc,out var v) ? $"{v.Major}.{v.Minor}" : "";
            string display = mc is "1.8.0" or "1.9.0" ? mc[..^2] : mc;
            var files = new JsonArray(group.Select(r => r.DeepClone()).ToArray());
            foreach (var opt in OptComponents.ParseOptList(mc,files).DistinctBy(x => x.File))
            {
                var info = opt.File.StartsWith("preview_",StringComparison.Ordinal) ? PreviewTitle : context.T("正式版","Release","正式版");
                if (opt.NeoForge != null) info += "  |  "+context.T("兼容 ","Compatible with ","相容 ")+"NeoForge "+opt.NeoForge;
                else if (opt.Forge == "N/A") info += "  |  "+context.T("不兼容 Forge","Incompatible with Forge","不相容 Forge");
                else if (opt.Forge != "") info += "  |  "+context.T("兼容 ","Compatible with ","相容 ")+"Forge "+opt.Forge;
                string title = display+" "+opt.Label["HD_U_".Length..].Replace('_',' ');
                builds.Add((key,new(title,info,opt.File,[opt.Url],"https://optifine.net/changelog?f="+opt.File,Icon:"Blocks/GrassPath")));
            }
        }
        return builds.GroupBy(x => x.Game).OrderByDescending(g => g.Key == "")
            .ThenByDescending(g => BuildOrder(g.Key),StringComparer.Ordinal)
            .Select(g => new InstallerGroup(g.Key == "" ? context.T("快照版","Snapshots","快照版") : g.Key,
                g.OrderByDescending(x => BuildOrder(x.Row.Title.Split(' ')[0]),StringComparer.Ordinal).Select(x => x.Row).ToArray()))
            .ToArray();
    }
}
