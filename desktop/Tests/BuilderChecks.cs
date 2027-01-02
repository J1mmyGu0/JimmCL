using System.Net;
using System.Net.Http.Json;
using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;

internal static class BuilderChecks
{
    sealed class Provider : HttpMessageHandler
    {
        internal int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
        {
            var uri = message.RequestUri!;
            if (!uri.AbsoluteUri.StartsWith("https://ddmine.qd.je/api/launcher/v2/", StringComparison.Ordinal) ||
                !message.Headers.GetValues("x-api-key").SequenceEqual(["public-fixture"]) ||
                message.Headers.Authorization != null || message.Headers.Contains("Cookie"))
                throw new InvalidOperationException("unexpected Builder request");
            Requests++;
            if (uri.Segments.Last() == "redirect")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri("http://www.ddmine.qd.je/api/launcher/v2/project/demo") }
                });
            const string jar = "http://www.ddmine.qd.je/links/dl/mod.jar";
            object Row(string url, int size = 42, int hashLength = 40) => new {
                id = "1", version_number = "1.0", loaders = new[] { "fabric" }, files = new[] {
                    new { filename = "mod.jar", url, size, hashes = new { sha1 = new string('a',hashLength) } }
                }
            };
            object data = uri.Segments.Last() switch
            {
                "search" => new { hits = new[] { new { project_id = "demo", title = "Demo",
                    icon_url = "http://ddmine.qd.je/icons/demo.png" } }, total_hits = 1 },
                "demo" => new { title = "Demo", icon_url = "https://cdn.modrinth.com/demo.png" },
                "version" => new[] { Row(jar), Row(jar,0), Row(jar,42,0), Row(""), Row(jar + ".zip"),
                    Row(jar.Replace(".je/",".je.example.org/")), Row(jar.Replace("/links/dl/","/other/")),
                    Row(jar.Replace("www.","user@www.")), Row(jar.Replace(".je/",".je:9012/")) },
                _ => throw new InvalidOperationException("unexpected path")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(data) });
        }
    }

    internal static void Run(Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("builder-checks-");
        try
        {
            using var ctx = new DesktopContext(null!,dir.FullName,new DesktopSettings { Root = dir.FullName });
            var handler = new Provider();
            using var client = new HttpClient(handler);
            var catalog = new Catalog(ctx,client,"public-fixture");
            Task.Run(async () =>
            {
                const string home = "https://ddmine.qd.je/";
                const string path = "links/dl/mod.jar?version=1";
                foreach (string origin in new[] { home, "https://www.ddmine.qd.je/", "http://www.ddmine.qd.je:80/",
                    "http://ddmine.qd.je/", "https://ddmine.qd.je:443/" })
                    require(BuilderEndpoint.NormalizeAsset(origin + path)?.AbsoluteUri == home + path,
                        "legacy Builder metadata must resolve to the canonical HTTPS origin");
                foreach (string origin in new[] { "ftp://ddmine.qd.je/", "http://ddmine.qd.je:443/",
                    "https://ddmine.qd.je:80/", "https://user@ddmine.qd.je/", "https://ddmine.qd.je.example.org/" })
                    require(BuilderEndpoint.NormalizeAsset(origin + path) == null, "invalid Builder authority accepted");

                var page = await catalog.SearchAsync(new(Kind.Mod,Source.Builder,"test","","",""),0,default);
                var hit = page.Projects.Single();
                require(hit.Url == home && hit.Icon == home + "icons/demo.png","Builder search and icon URL");
                var project = await catalog.GetProject(Source.Builder,hit.Id,default);
                require(project.Name == "Demo" && project.Url == home && project.Icon == "",
                    "Builder details must not load an icon from another catalog");
                var file = (await catalog.Versions(project,default)).Single();
                require(file.FromBuilder && file.Url == home + "links/dl/mod.jar","only valid own-host jar accepted");
                foreach (var invalid in new[] { file with { FromBuilder = false }, file with { Size = 0 },
                    file with { Url = "http://ddmine.qd.je/links/dl/mod.jar" },
                    file with { Url = "https://www.ddmine.qd.je/links/dl/mod.jar" },
                    file with { Url = "https://example.org/links/dl/mod.jar" },
                    file with { Url = "http://example.org/links/dl/mod.jar" }, file with { Hash = "" } })
                {
                    try
                    {
                        // No network traffic even if a future regression bypasses validation.
                        await ResourceFiles.Fetch(client,invalid,Path.Combine(dir.FullName,"test.jar"),new CancellationToken(true));
                        throw new InvalidOperationException("invalid file accepted");
                    }
                    catch (InvalidDataException) { require(!File.Exists(Path.Combine(dir.FullName,"test.jar")),"no invalid file written"); }
                }
                try
                {
                    await catalog.GetProject(Source.Builder,"redirect",default);
                    throw new InvalidOperationException("Builder redirect accepted");
                }
                catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Redirect) { }
                require(handler.Requests == 4,"no unexpected requests or redirect retries");
            }).GetAwaiter().GetResult();
        }
        finally { dir.Delete(true); }
    }
}
