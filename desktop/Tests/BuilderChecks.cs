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
            if (!uri.AbsoluteUri.StartsWith("http://www.ddmine.qd.je/api/launcher/v2/", StringComparison.Ordinal) ||
                !message.Headers.GetValues("x-api-key").SequenceEqual(["public-fixture"]) ||
                message.Headers.Authorization != null || message.Headers.Contains("Cookie"))
                throw new InvalidOperationException("unexpected Builder request");
            Requests++;
            const string jar = "https://www.ddmine.qd.je/links/dl/mod.jar";
            object Row(string url, int size = 42, int hashLength = 40) => new {
                id = "1", version_number = "1.0", loaders = new[] { "fabric" }, files = new[] {
                    new { filename = "mod.jar", url, size, hashes = new { sha1 = new string('a',hashLength) } }
                }
            };
            object data = uri.Segments.Last() switch
            {
                "search" => new { hits = new[] { new { project_id = "demo", title = "Demo" } }, total_hits = 1 },
                "demo" => new { title = "Demo" },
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
                var page = await catalog.SearchAsync(new(Kind.Mod,Source.Builder,"test","","",""),0,default);
                var project = await catalog.GetProject(Source.Builder,page.Projects.Single().Id,default);
                require(project.Name == "Demo" && project.Url == BuilderEndpoint.Home,"Builder search and details");
                var file = (await catalog.Versions(project,default)).Single();
                require(file.FromBuilder && file.Url == BuilderEndpoint.Home + "links/dl/mod.jar","only valid own-host jar accepted");
                foreach (var invalid in new[] { file with { FromBuilder = false }, file with { Size = 0 },
                    file with { Url = "http://example.org/links/dl/mod.jar" }, file with { Hash = "" } })
                {
                    try
                    {
                        await ResourceFiles.Fetch(client,invalid,Path.Combine(dir.FullName,"test.jar"),default);
                        throw new InvalidOperationException("invalid file accepted");
                    }
                    catch (InvalidDataException) { require(!File.Exists(Path.Combine(dir.FullName,"test.jar")),"no invalid file written"); }
                }
                require(handler.Requests == 3,"no unexpected requests");
            }).GetAwaiter().GetResult();
        }
        finally { dir.Delete(true); }
    }
}
