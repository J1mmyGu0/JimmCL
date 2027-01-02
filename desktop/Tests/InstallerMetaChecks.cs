using System.Net;
using System.Net.Http.Json;
using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;

internal static class InstallerMetaChecks
{
    private sealed class Metadata : HttpMessageHandler
    {
        internal readonly List<string> Requests = [];
        internal bool Compact;
        internal bool BrokenFabric;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var uri = request.RequestUri!;
            if (!WebPolicy.IsHttps(uri) || request.Method != HttpMethod.Get || request.Headers.Authorization != null ||
                request.Headers.Contains("x-api-key") || request.Headers.Contains("Cookie"))
                throw new InvalidOperationException("Unexpected installer metadata request");
            Requests.Add(uri.AbsoluteUri);
            Task<HttpResponseMessage> Json(object data) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(data) });
            Task<HttpResponseMessage> Down() => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            object Installer(string provider, string version, bool stable, string? overrideUrl = null) => new
            {
                version, stable,
                url = overrideUrl ?? $"https://maven.{provider}.net/net/{provider}/fabric-installer/{version}/fabric-installer-{version}.jar"
            };
            static object Build(string stream) => new { stream, timestamp = "1504543390", md5 = new string('b', 32) };
            object Entry(string stream, bool preview = false) => new Dictionary<string, object>
            {
                [preview ? "snapshots" : "artefacts"] = new Dictionary<string, object>
                    { ["com.mumfrey:liteloader"] = new { latest = Build(stream) } }
            };
            return uri.AbsoluteUri switch
            {
                "https://meta.fabricmc.net/v2/versions" when BrokenFabric => Down(),
                "https://meta.fabricmc.net/v2/versions" or "https://bmclapi2.bangbang93.com/fabric-meta/v2/versions" =>
                    Json(new { installer = new[]
                    {
                        Installer("fabricmc", "0.9.0+build.3", false), Installer("fabricmc", "1.0.1", true),
                        Installer("fabricmc", "1.0.2", true, "http://maven.fabricmc.net/demo.jar"),
                        Installer("fabricmc", "1.0.3", true, "https://maven.fabricmc.net.invalid/demo.jar"),
                        Installer("fabricmc", "1.0.4", true, "https://maven.fabricmc.net/net/fabricmc/not-an-installer.jar"),
                        Installer("fabricmc", "../bad", true)
                    }}),
                "https://meta.legacyfabric.net/v2/versions" => Json(new { installer = new[]
                    { Installer("legacyfabric", "1.0+build.2", true), Installer("fabricmc", "1.0", false) }}),
                "https://releases.r2.labymod.net/api/v1/manifest/production/latest.json" =>
                    Json(new { labyModVersion = "5.1", sha1 = new string('a', 40), size = 200 }),
                "https://releases.r2.labymod.net/api/v1/manifest/snapshot/latest.json" =>
                    Json(new { labyModVersion = "5.2" }),
                "https://dl.liteloader.com/versions/versions.json" when !Compact =>
                    Json(new { versions = new Dictionary<string, object>
                    {
                        ["1.7.2"] = Entry("RELEASE"), ["1.10"] = Entry("SNAPSHOT", true),
                        ["1.6.4"] = Entry("RELEASE"), ["1.7.10"] = Entry("RELEASE"),
                        ["1.8"] = Entry("RELEASE"), ["1.9"] = Entry("SNAPSHOT"),
                        ["1.10.2"] = Entry("RELEASE"), ["1.5.2"] = Entry("RELEASE"),
                        ["1.12-pre1"] = Entry("SNAPSHOT"), ["../bad"] = Entry("RELEASE")
                    }}),
                "https://dl.liteloader.com/versions/versions.json" or
                    "https://bmclapi2.bangbang93.com/maven/com/mumfrey/liteloader/versions.json" => Down(),
                "https://bmclapi2.bangbang93.com/liteloader/list" => Json(new[]
                    { new { mcversion = "1.12.2", build = Build("SNAPSHOT") } }),
                _ => throw new InvalidOperationException("Unrecognized installer metadata endpoint")
            };
        }
    }

    internal static void Run(Action<bool, string> require)
    {
        var data = Directory.CreateTempSubdirectory("jimmcl-installer-meta-");
        try
        {
            var stub = new Metadata();
            var settings = new DesktopSettings { Root = data.FullName, Language = "zh-CN", VersionSource = 1 };
            using var context = new DesktopContext(null!, data.FullName, settings, stub);
            var catalog = new InstallerCatalog(context);
            InstallerGroup[] Load(string page, CancellationToken ct = default) => catalog.MetadataAsync(page, ct).GetAwaiter().GetResult();
            var fabric = Load("fabric").Single();
            require(fabric.Title == "" && fabric.Items.Select(x => x.Title).SequenceEqual(["0.9.0.3", "1.0.1"]) &&
                fabric.Items.Select(x => x.Info).SequenceEqual(["测试版", "稳定版"]) &&
                fabric.Items[0].FileName == "fabric-installer-0.9.0+build.3.jar" &&
                fabric.Items[0].Urls.Single().EndsWith("/" + fabric.Items[0].FileName, StringComparison.Ordinal) &&
                fabric.Items.All(x => x.Changelog == "https://fabricmc.net/blog" && x.Icon == "Blocks/Fabric"),
                "Fabric keeps upstream order and raw file versions while filtering untrusted addresses");
            var legacy = Load("legacyfabric").Single().Items.Single();
            require(legacy.Title == "1.0+build.2" && legacy.Changelog == null &&
                legacy.Urls.Single().StartsWith("https://maven.legacyfabric.net/"), "Legacy Fabric has a distinct installer source");

            var laby = Load("labymod").Single().Items;
            require(laby.Select(x => x.Title).SequenceEqual(["5.1 稳定版", "5.2 快照版"]) &&
                laby.Select(x => x.FileName).SequenceEqual(["LabyMod4ProductionInstaller.jar", "LabyMod4SnapshotInstaller.jar"]) &&
                laby.Select(x => x.Urls.Single()).SequenceEqual(["https://releases.labymod.net/api/v1/installer/production/java",
                    "https://releases.labymod.net/api/v1/installer/snapshot/java"]) &&
                laby.All(x => x.Changelog == "https://www.labymod.net/zh_Hans/download" && x.Size == 0 && x.Hash == null),
                "LabyMod lists both installer channels and never applies the game manifest digest to them");

            var lite = Load("liteloader");
            require(lite.Select(x => x.Title).SequenceEqual(["1.10", "1.9", "1.8", "1.7", "未知版本"]) &&
                lite[0].Items.Select(x => x.Title).SequenceEqual(["1.10.2", "1.10"]) &&
                lite[3].Items.Select(x => x.Title).SequenceEqual(["1.7.10", "1.7.2"]) &&
                lite[0].Items[1].Info.StartsWith("测试版  |  发布于 ") &&
                lite.SelectMany(g => g.Items).All(x => x.Hash == null && x.Urls.Single().StartsWith("https://")),
                "LiteLoader groups releases numerically, labels dated snapshots and omits unsupported branches");
            require(lite[1].Items.Single().Urls.Single().EndsWith("/build/libs/liteloader-installer-1.9.0-00-SNAPSHOT.jar") &&
                lite[2].Items.Single().Urls.Single().EndsWith("/redist/1.8.0/liteloader-installer-1.8.0-00.jar") &&
                lite[2].Items.Single().Changelog == "https://jenkins.liteloader.com/view/1.8" &&
                lite[3].Items[0].Changelog == null && lite[3].Items[0].FileName == "liteloader-installer-1.7.10-04.jar" &&
                lite[3].Items[0].Urls.Single() == "https://dl.liteloader.com/redist/1.7.10/liteloader-installer-1.7.10-04.jar",
                "LiteLoader Installer paths distinguish 1.8, later builds, and the 1.7 redistributables");

            stub.Compact = true;
            settings.Language = "en-US";
            require(Load("liteloader").Single().Items.Single() is { Title: "1.12.2", Info: var info } &&
                info.StartsWith("Preview  |  Released on "), "The compact BMCLAPI index is a fallback when both full indexes fail");
            stub.BrokenFabric = true;
            require(Load("fabric").Single().Items[1].Info == "Stable" && stub.Requests[^1].Contains("bmclapi2."),
                "Official Fabric failure uses the HTTPS mirror");
            settings.VersionSource = 0;
            settings.Language = "zh-TW";
            int count = stub.Requests.Count;
            require(Load("fabric").Single().Items[0].Info == "測試版" && stub.Requests.Count == count + 1 &&
                stub.Requests[^1].Contains("bmclapi2."), "Mirror-first respects the version list preference");
            bool cancelled = false;
            using var source = new CancellationTokenSource();
            source.Cancel();
            try { Load("fabric", source.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            require(cancelled && stub.Requests.Count == count + 1, "Cancelled installer pages do not issue requests");
        }
        finally { data.Delete(true); }
    }
}
