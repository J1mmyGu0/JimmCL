using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using JimmCL.Desktop.ResourcesUi;

internal static class ResourceDescriptionChecks
{
    internal static void Run(Action<bool,string> require) => Task.Run(async () =>
    {
        using var offline = new Offline(require);
        using var http = new HttpClient(offline);
        var text = new ResourceDescriptions();
        var project = new Project(Kind.Mod,Source.Modrinth,"abc","example","user","Original",12,"","");
        var curse = project with { Source = Source.CurseForge, Id = "76543" };
        var privateCatalog = project with { Source = Source.Builder };
        var stale = project with { Id = "stale" };
        var projects = new[] { project,curse,privateCatalog,stale };
        var shown = new Dictionary<Project,string>();
        await text.Translate(projects,(p,t) => shown.Add(p,t),default,http);
        require(offline.Count == 2 && shown.Count == 2 && shown[project] == "模组" && shown[curse] == "材质",
            "public project translation batched by source");
        require(text.Get(stale) == null && text.Get(privateCatalog) == null &&
            text.Get(project with { Description = "changed" }) == null,"mismatched descriptions and Builder stay local");
        await text.Translate([project,curse],(p,t) => throw new InvalidOperationException(),default,http);
        require(offline.Count == 2,"cached translations require no network");
    }).GetAwaiter().GetResult();

    private sealed class Offline(Action<bool,string> require) : HttpMessageHandler
    {
        internal int Count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Count++;
            var uri = request.RequestUri!;
            bool cf = uri.AbsolutePath == "/translate/curseforge";
            require(request.Method == HttpMethod.Post && uri.Scheme == "https" && uri.Host == "mod.mcimirror.top" &&
                (cf || uri.AbsolutePath == "/translate/modrinth") && !request.Headers.Contains("x-api-key") &&
                request.Headers.Authorization == null, "translation request never forwards credentials");
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!;
            require(body.ToJsonString() == (cf ? """{"modids":[76543]}""" : """{"project_ids":["abc","stale"]}"""),
                "translation request only includes the public IDs");
            var json = cf ? """[{"modid":76543,"original":"Original","translated":"材质"}]""" :
                """[{"project_id":"abc","original":"Original","translated":"模组"},{"project_id":"stale","original":"old","translated":"过期"}]""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json,Encoding.UTF8,"application/json") };
        }
    }
}
