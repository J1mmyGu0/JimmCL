using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;

internal static class InstallerForgeChecks
{
    sealed class Offline : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var uri = message.RequestUri!;
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo != "") throw new InvalidOperationException("Insecure request");
            Interlocked.Increment(ref Calls);
            string json = (uri.Host + uri.AbsolutePath) switch
            {
                "bmclapi2.bangbang93.com/forge/minecraft" => """["1.8.9","26.3","1.7.10_pre4","1.7.10","1.20.1","1.2.4","1.8.9","../bad"]""",
                "files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json" => """{"promos":{"1.20.1-recommended":"47.4.9"}}""",
                "files.minecraftforge.net/net/minecraftforge/forge/index_26.3.html" => """
                    <tr><td class="download-version">66.1.14<i class="promo-latest"></i></td>
                    <td class="download-time" title="2026-12-29 15:11:20">2026-12-29</td>
                    <li><a href="https://maven.minecraftforge.net/net/minecraftforge/forge/26.3-66.1.14/forge-26.3-66.1.14-changelog.txt"></a>
                    <strong>SHA1:</strong> aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa</li>
                    <li><a href="https://maven.minecraftforge.net/net/minecraftforge/forge/26.3-66.1.14/forge-26.3-66.1.14-installer.jar"></a>
                    <strong>SHA1:</strong> bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb</li></tr>
                    """,
                "files.minecraftforge.net/net/minecraftforge/forge/index_1.8.9.html" => throw new HttpRequestException("fixture"),
                "bmclapi2.bangbang93.com/forge/minecraft/1.8.9" => """
                    [{"mcversion":"1.8.9","version":"11.15.1.2318","files":[{"category":"installer","format":"jar"}]}]
                    """,
                "bmclapi2.bangbang93.com/forge/minecraft/1.20.1" => """
                    [
                      {"mcversion":"1.20.1","version":"47.4.9","modified":"2026-01-01T00:00:00Z","files":[{"category":"installer","format":"jar","hash":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}]},
                      {"mcversion":"1.20.1","version":"47.4.10","files":[{"category":"universal","format":"zip"},{"category":"installer","format":"jar","hash":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}]},
                      {"mcversion":"1.20.1","version":"47.5.1","branch":"../invalid","files":[{"category":"installer","format":"jar"}]},
                      {"mcversion":"1.21.1","version":"55.1.1","files":[{"category":"installer","format":"jar"}]},
                      {"mcversion":"1.20.1","version":"47.5.0","files":[{"category":"installer","format":"exe"}]}
                    ]
                    """,
                "bmclapi2.bangbang93.com/forge/minecraft/1.7.10" => """
                    [{"mcversion":"1.7.10","version":"10.13.4.1564","files":[{"category":"installer","format":"jar"}]}]
                    """,
                "bmclapi2.bangbang93.com/forge/minecraft/1.2.4" => """
                    [{"mcversion":"1.2.4","version":"2.0.0.65","files":[{"category":"client","format":"zip"}]}]
                    """,
                "maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge" => """
                    {"versions":["21.1.99","21.1.101-beta","21.1.100","26.3.0.119","26.1.0.0-alpha.4+snapshot-2","0.25w14craftmine.5-beta","../../../bad"]}
                    """,
                "maven.neoforged.net/api/maven/versions/releases/net/neoforged/forge" => """
                    {"versions":["1.20.1-47.1.106","47.1.82"]}
                    """,
                "bmclapi2.bangbang93.com/neoforge/meta/api/maven/details/releases/net/neoforged/neoforge" => """
                    {"files":[{"type":"DIRECTORY","name":"26.3.0.119"},{"type":"FILE","name":"26.3.0.120"}]}
                    """,
                "bmclapi2.bangbang93.com/neoforge/meta/api/maven/details/releases/net/neoforged/forge" => """
                    {"files":[{"type":"DIRECTORY","name":"1.20.1-47.1.106"}]}
                    """,
                "api.github.com/repos/CleanroomMC/Cleanroom/releases" => """
                    [
                      {"tag_name":"0.7.9-alpha","assets":[{"name":"cleanroom-0.7.9-alpha-installer.jar"}]},
                      {"tag_name":"0.7.10-alpha","assets":[{"name":"cleanroom-0.7.10-alpha-installer.jar","digest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","size":15123,"browser_download_url":"http://invalid.test/other"}]},
                      {"tag_name":"0.7.11-alpha","assets":[{"name":"cleanroom-0.7.11-alpha-universal.jar"}]},
                      {"tag_name":"0.7.12-alpha","draft":true,"assets":[{"name":"cleanroom-0.7.12-alpha-installer.jar"}]}
                    ]
                    """,
                "bmclapi2.bangbang93.com/optifine/versionList" => """
                    [
                      {"mcversion":"26.3","type":"HD_U","patch":"K3","filename":"OptiFine_26.3_HD_U_K3.jar","forge":"NeoForge #119"},
                      {"mcversion":"26.3","type":"HD_U_K3","patch":"pre4","filename":"preview_OptiFine_26.3_HD_U_K3_pre4.jar","forge":"NeoForge #118"},
                      {"mcversion":"1.8.0","type":"HD_U","patch":"I7","filename":"OptiFine_1.8.0_HD_U_I7.jar","forge":"Forge #1577"},
                      {"mcversion":"21w08b","type":"HD_U_G9","patch":"pre1","filename":"preview_OptiFine_21w08b_HD_U_G9_pre1.jar","forge":"Forge N/A"},
                      {"mcversion":"26.3","type":"HD_U","patch":"K4","filename":"../outside.jar"}
                    ]
                    """,
                "optifine.net/adloadx" => """
                    <a href='https://invalid.test/downloadx?f=OptiFine_26.3_HD_U_K3.jar&x=otherhost'>wrong host</a>
                    <a href='downloadx?f=OptiFine_26.3_HD_U_B1.jar&x=wrongfile'>wrong file</a>
                    <a href='downloadx?f=OptiFine_26.3_HD_U_K3.jar&amp;x=fixture'>download</a>
                    """,
                _ => throw new InvalidOperationException("Unexpected metadata endpoint "+uri)
            };
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json) });
        }
    }

    internal static void Run(Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-installer-forge-");
        try
        {
            var http = new Offline();
            using var context = new DesktopContext(null!,dir.FullName,
                new DesktopSettings { Root = dir.FullName, Language = "en-US", VersionSource = 0 },http);
            var catalog = new InstallerCatalog(context);
            InstallerGroup[] Load(string key) => catalog.ForgeFamilyAsync(key,default).GetAwaiter().GetResult();
            InstallerItem[] Open(string key) => catalog.ForgeRowsAsync(key,default).GetAwaiter().GetResult();
            var groups = Load("forge");
            require(http.Calls == 1 && groups.All(g => g.Items.Length == 0) &&
                groups.Select(g => g.LazyKey).SequenceEqual(["26.3","1.20.1","1.8.9","1.7.10","1.7.10_pre4","1.2.4"]),
                "Forge groups sort numerically and defer file requests until opened");
            var rows = Open("1.20.1");
            require(rows.Length == 5 && rows[0].Title == "47.4.9" && rows[0].Info.Contains("Recommended") &&
                rows[1].Title == "47.4.10" && rows[2].Urls.Length == 0 && rows[3].Title == "47.4.10" &&
                rows[3].Hash?.Length == 32 && rows[4].Hash?.Length == 40 && rows[4].Info.StartsWith("Released"),
                "recommended, latest, divider, sorted Forge versions and checksums");
            require(rows[1].FileName == "forge-1.20.1-47.4.10-installer.jar" && rows[1].Urls.All(u => u.EndsWith(rows[1].FileName)) &&
                rows[1].Changelog!.EndsWith("forge-1.20.1-47.4.10-changelog.txt"),"Forge installer takes precedence over universal");
            require(Open("1.20.1") == rows && http.Calls == 3,"reopening a Forge card uses the cached response");
            require(Open("1.7.10").Single().FileName == "forge-1.7.10-10.13.4.1564-1.7.10-installer.jar" &&
                Open("1.2.4").Single().FileName == "forge-1.2.4-2.0.0.65-client.zip","legacy Forge branch and ZIP");
            var count = http.Calls;
            bool rejected = false;
            try { Open("../1.20.1"); } catch (InvalidDataException) { rejected = true; }
            require(rejected && count == http.Calls,"invalid Forge groups are rejected before any request");
            context.Settings.VersionSource = 1;
            require(Open("26.3").Single().Hash == new string('b',40),"Forge index checksums belong to the selected artifact");
            require(Open("1.8.9").Single().FileName == "forge-1.8.9-11.15.1.2318-1.8.9-installer.jar",
                "Forge mirror fallback uses the historical branch");
            var neo = Load("neoforge");
            var recent = neo.Single(x => x.Title == "1.21.1").Items;
            require(recent.Length == 6 && recent[0].Title == "21.1.100" && recent[1].Title == "21.1.101-beta" &&
                recent[2].FileName == "" && recent[^1].Title == "21.1.99","NeoForge features stable and only newer tests");
            var legacy = neo.Single(x => x.Title == "1.20.1").Items.Single();
            require(legacy.FileName == "neoforge-1.20.1-47.1.106-installer.jar" &&
                legacy.Urls[1].EndsWith("/forge/1.20.1-47.1.106/forge-1.20.1-47.1.106-installer.jar") &&
                !neo.SelectMany(g => g.Items).Any(x => x.Title == "47.1.82"),"legacy repository key and invalid build");
            require(neo.Any(g => g.Title == "25w14craftmine") && neo.Any(g => g.Title == "26.1-snapshot-2") &&
                neo.Single(g => g.Title == "26.3").Items.Single().Title == "26.3.0.119","NeoForge snapshots and drops");
            context.Settings.VersionSource = 0;
            require(Load("neoforge").SelectMany(g => g.Items).Count() == 2,"NeoForge mirror accepts only version directories");
            var clean = Load("cleanroom").Single();
            require(clean.Title == "1.12.2" && clean.Items.Length == 4 && clean.Items[0] is
                { Title:"0.7.10-alpha",Size:15123,Hash.Length:64 } && clean.Items[0].Urls.Single() ==
                "https://github.com/CleanroomMC/Cleanroom/releases/download/0.7.10-alpha/cleanroom-0.7.10-alpha-installer.jar" &&
                clean.Items[0].Changelog!.EndsWith("/releases/tag/0.7.10-alpha"),"Cleanroom selects a real installer asset and release notes");
            var opt = Load("optifine");
            require(opt.Select(g => g.Title).SequenceEqual(["Snapshots","26.3","1.8"]) && opt[1].Items.Length == 2 &&
                opt[1].Items[0].Info.Contains("NeoForge 119") && opt[1].Items[1].Urls[0].EndsWith("/26.3/HD_U_K3/pre4") &&
                opt[2].Items[0].Title == "1.8 I7" && opt[2].Items[0].Urls[0].EndsWith("/1.8.0/HD_U/I7"),
                "OptiFine snapshots, exact preview paths and legacy names");
            require(neo.Concat(opt).Append(clean).SelectMany(g => g.Items).Concat(rows).Where(f => f.Urls.Length > 0)
                .All(f => f.Urls.Append(f.Changelog!).All(u => Uri.TryCreate(u,UriKind.Absolute,out var uri) && WebPolicy.IsHttps(uri))),
                "installer links and release notes use HTTPS");
            async Task CheckFallback()
            {
                int before = http.Calls;
                var item = opt[1].Items[0];
                await using var urls = catalog.InstallerSources(item,default).GetAsyncEnumerator();
                require(await urls.MoveNextAsync() && urls.Current == item.Urls[0] && http.Calls == before,
                    "listing OptiFine versions and reading the first candidate do not request per-file pages");
                require(await urls.MoveNextAsync() && urls.Current == "https://optifine.net/downloadx?f="+item.FileName+"&x=fixture" &&
                    !await urls.MoveNextAsync() && http.Calls == before+1,"OptiFine accepts only its matching official fallback");
            }
            CheckFallback().GetAwaiter().GetResult();
        }
        finally { dir.Delete(true); }
    }
}
