using System.Text.Json.Nodes;
using JimmCL.Desktop.ResourcesUi;

internal static class OptionalPackChecks
{
    internal static void Run(Action<bool,string> require)
    {
        const string hash = "0123456789abcdef0123456789abcdef01234567";
        const string cdn = "https://cdn.modrinth.com/data/test/versions/demo/";
        var mr = Packs.ClientFiles(JsonNode.Parse($$"""
            [
              {"path":"mods/base.jar","hashes":{"sha1":"{{hash}}"},"downloads":["{{cdn}}base.jar"]},
              {"path":"mods/画质增强.jar","env":{"client":"optional"},"hashes":{"sha1":"{{hash}}"},
               "downloads":["http://cdn.modrinth.com/unsafe.jar","{{cdn}}graphics.jar"]},
              {"path":"resourcepacks/材质.zip","env":{"client":"optional"},"hashes":{"sha1":"{{hash}}"},"downloads":["{{cdn}}textures.zip"]},
              {"path":"mods/insecure.jar","env":{"client":"optional"},"hashes":{"sha1":"{{hash}}"},"downloads":["http://cdn.modrinth.com/insecure.jar"]},
              {"path":"mods/server.jar","env":{"client":"unsupported","server":"required"},"hashes":{"sha1":"{{hash}}"},"downloads":["{{cdn}}server.jar"]}
            ]
            """));
        var cf = Packs.ClientFiles(JsonNode.Parse("""
            [
              {"projectID":10,"fileID":1,"required":true},
              {"projectID":20,"fileID":2,"required":false,"fileName":"forged.jar"},
              {"projectID":30,"fileID":3,"required":false},
              {"projectID":40,"fileID":4,"required":false,"env":{"client":"unsupported"}}
            ]
            """));
        var resolved = new List<string>();
        Task<ResourceFile> Lookup(string project,string id,CancellationToken ct)
        {
            resolved.Add(project + "/" + id);
            if (id == "5") throw new System.Net.Http.HttpRequestException("removed file");
            string name = id == "2" ? "群岛材质 1.2.zip" : "mod-" + id + ".jar";
            string scheme = id == "3" ? "http" : "https";
            return Task.FromResult(new ResourceFile(id,"Marketing title",name,$"{scheme}://edge.forgecdn.net/files/{id}/pack",
                1024,hash,[],[],"","",[]));
        }
        List<Packs.PackDownload>? Plan(JsonNode[] items,bool modrinth,Func<IReadOnlyList<Packs.PackDownload>,bool> choose) =>
            Packs.SelectFiles(items,modrinth,Lookup,options => Task.FromResult(choose(options)),CancellationToken.None)
                .GetAwaiter().GetResult();

        var selected = Plan(mr,true,options =>
        {
            require(options.Select(x => x.Relative).SequenceEqual(["mods/画质增强.jar","resourcepacks/材质.zip","mods/insecure.jar"]) &&
                options.All(x => !x.Selected) && !options[2].Available,"Modrinth shows only optional client files, initially unchecked");
            options[0].Selected = options[2].Selected = true;
            return true;
        });
        require(selected is [{ Relative:"mods/base.jar" },{ Relative:"mods/画质增强.jar" }] &&
            selected[1].File.Url == cdn + "graphics.jar" && resolved.Count == 0,
            "Modrinth keeps required files and the selected HTTPS mirror only");
        require(Plan(mr,true,_ => true) is [{ Relative:"mods/base.jar" }] && Plan(mr,true,_ => false) == null,
            "declining extras and cancelling the pack have distinct results");
        require(Plan([mr[0]],true,_ => throw new InvalidOperationException("unexpected prompt")) is { Count:1 },
            "required-only packs need no extra prompt");

        var chosen = Plan(cf,false,options =>
        {
            require(options is [{ Relative:"resourcepacks/群岛材质 1.2.zip",Available:true },{ Relative:"mods/mod-3.jar",Available:false }],
                "CurseForge uses resolved filenames, ignoring untrusted manifest labels and display names");
            foreach (var item in options) item.Selected = true;
            return true;
        });
        require(chosen is [{ Relative:"mods/mod-1.jar" },{ Relative:"resourcepacks/群岛材质 1.2.zip" }] &&
            resolved.Order().SequenceEqual(["10/1","20/2","30/3"]),
            "CurseForge resolves each supported entry once, keeps manifest order and rejects HTTP");
        resolved.Clear();
        require(Plan(cf,false,_ => false) == null && !resolved.Contains("10/1"),
            "cancelling optional selection stops before required lookups");
        require(Plan(cf,false,_ => true) is [{ Relative:"mods/mod-1.jar" }],
            "CurseForge optional downloads require an explicit selection");
        var removed = JsonNode.Parse("""{"projectID":50,"fileID":5,"required":false,"fileName":"forged.jar"}""")!;
        require(Plan([cf[0],removed],false,options =>
        {
            require(options is [{ Relative:"CurseForge #5",Available:false }],
                "an unavailable extra displays its ID instead of an unverified name");
            options[0].Selected = true;
            return true;
        }) is [{ Relative:"mods/mod-1.jar" }],"a removed optional file does not block the pack");
        bool refused = false;
        try { Plan([JsonNode.Parse("""{"projectID":30,"fileID":3,"required":true}""")!],false,_ => true); }
        catch (InvalidDataException) { refused = true; }
        require(refused,"an insecure mandatory file stops installation before any payload download");
    }
}
