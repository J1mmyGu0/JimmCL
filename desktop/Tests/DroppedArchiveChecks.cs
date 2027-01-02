using System.IO.Compression;
using System.Text;
using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;
using Fit = JimmCL.Desktop.ResourcesUi.ResourcePackVersions.Fit;
using Drop = JimmCL.Desktop.ResourcesUi.DroppedFileKind;

internal static class DroppedArchiveChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new InvalidOperationException("A local archive should never need the network.");
    }

    internal static void Run(Action<bool,string> require)
    {
        var temp = Directory.CreateTempSubdirectory("jimmcl-drop-archives-");
        try { Task.Run(() => Check(temp,require)).GetAwaiter().GetResult(); }
        finally { temp.Delete(true); }
    }

    static async Task Check(DirectoryInfo temp, Action<bool,string> require)
    {
        var downloads = temp.CreateSubdirectory("downloads").FullName;
        const string metadata = """{"pack":{"description":"§6晴天（测试）","min_format":[69,0],"max_format":[75,1]},"overlays":{"entries":[{"directory":"v75","min_format":75,"max_format":[75,1]}]}}""";
        const string classic = """{"pack":{"description":"Fixture","pack_format":34}}""";
        const string asset = "assets/minecraft/lang/zh_cn.json", data = "data/fixture/function/main.mcfunction";
        const string shader = "shaders/world0/gbuffers_terrain.fsh", wrapper = "§b光影（预览版）/";
        const string manifest = """{"game":"minecraft","formatVersion":1,"name":"Fixture","dependencies":{"minecraft":"1.21.1"},"files":[]}""";
        string Zip(string name, params (string Path,string Body)[] files)
        {
            var path = Path.Combine(downloads,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var zip = ZipFile.Open(path,ZipArchiveMode.Create);
            foreach (var file in files)
            {
                using var entry = zip.CreateEntry(file.Path,CompressionLevel.NoCompression).Open();
                entry.Write(Encoding.UTF8.GetBytes(file.Body));
            }
            return path;
        }
        DroppedFile Expect(string file, Drop kind, string prefix = "")
        {
            var item = DroppedFiles.Inspect(file);
            require(item.Kind == kind && item.Prefix == prefix && item.Path == file,
                $"drop {Path.GetFileName(file)} expected {kind} at '{prefix}', got {item.Kind} at '{item.Prefix}'");
            return item;
        }
        void Reject(string file,DroppedArchiveError? reason = null)
        {
            try { DroppedFiles.Inspect(file); }
            catch (InvalidDataException ex)
            {
                require(reason == null || DroppedFiles.ArchiveError(ex) == reason,
                    $"reject {Path.GetFileName(file)} with reason {reason}");
                return;
            }
            require(false,"unexpected archive accepted: "+Path.GetFileName(file));
        }
        async Task Fails<T>(Func<Task> operation,string reason) where T : Exception
        {
            try { await operation(); }
            catch (T) { require(true,reason); return; }
            require(false,reason);
        }

        var resource = Expect(Zip("§6[光影] 中文材质（1.21）.zip",("pack.mcmeta",metadata),
            (asset,"{}"),("assets/minecraft/shaders/core/test.fsh","void main() {}"),("v75/"+asset,"{}")),Drop.ResourcePack);
        var wrapped = Expect(Zip("数据包（高清）.zip",("__MACOSX/._metadata","ignored"),(wrapper+shader,"void main() {}"),
            (wrapper+"shaders/shaders.properties","shadowDistance=100")),Drop.ShaderPack,wrapper);
        Expect(Zip("modpack.zip",(shader,"void main() {}")),Drop.ShaderPack);
        Expect(Zip("map.zip",("pack.mcmeta",classic),(data,"say hello")),Drop.DataPack);
        var mixed = Expect(Zip("mixed.zip",("pack.mcmeta",classic),(asset,"{}"),(data,"say hi")),Drop.MixedPack);
        Expect(Zip("overlay.zip",("pack.mcmeta",metadata),("v75/"+asset,"{}")),Drop.ResourcePack);
        Expect(Zip("alias.ZIP",("pack.mcmeta","""{"pack":{"description":"Alias","min_format":69,"max_format":75}}"""),
            (asset,"{}")),Drop.ResourcePack);
        Expect(Zip("wrapped.zip",("pack/pack.mcmeta",classic),("pack/"+asset,"{}")),Drop.ResourcePack,"pack/");
        Expect(Zip("world.zip",("世界/level.dat","world marker"),("世界/region/r.0.0.mca","region")),Drop.World,"世界/");
        Expect(Zip("texture.zip",("modrinth.index.json",manifest)),Drop.Pack);
        Expect(Zip("modpack.mrpack",("modrinth.index.json",manifest)),Drop.Pack);

        ResourcePackVersions Read(string name, string format) =>
            Expect(Zip(name,("pack.mcmeta","{\"pack\":{"+format+"}}"),(asset,"{}")),Drop.ResourcePack).Versions!;
        var old = Read("classic-format.zip","\"pack_format\":1");
        require(old.Inferred == "1.6.1 – 1.8.9" && old.Compare("1.8") == Fit.Within &&
            old.Compare("1.9") == Fit.Outside && old.Compare("26w14a") == Fit.Unknown,"legacy resource formats");
        var misleading = Expect(Zip("[1.9-1.12] Test.zip",
            ("pack.mcmeta","""{"pack":{"description":"§b1.8-1.12","pack_format":1}}"""),(asset,"{}"),
            ("README.txt","Minecraft Java 版 1.8 至 1.12.2 [1.8-1.12]")),Drop.ResourcePack).Versions!;
        require(misleading.Format == "1" && misleading.Inferred == old.Inferred &&
            misleading.Compare("1.12.2") == Fit.Outside && misleading.Compare("1.8.9") == Fit.Within &&
            ResourcePackVersions.TargetFormat("1.12.2") == "3" && ResourcePackVersions.TargetFormat("26.4.1") == "104.0",
            "only pack.mcmeta format fields determine compatibility, ignoring filename, description and readme");
        var unmarked = Expect(Zip("1.20.4.zip",(asset,"{}"),(data,"say hello"),
            ("readme.txt","Minecraft 1.20.1 – 1.21.1")),Drop.ResourcePack);
        require(unmarked.Versions!.MissingMetadata && unmarked.Versions.Compare("1.20.4") == Fit.Unknown,
            "missing metadata still recognizes textures without guessing a version or offering a broken data import");
        require(Read("inconsistent.zip","\"pack_format\":34,\"supported_formats\":[18,22]").Format == null,
            "conflicting support fields do not pretend to be a known range");
        foreach (var bounds in new[] { "[34,46]", """{"min_inclusive":34,"max_inclusive":46}""" })
        {
            var supported = Read("supported-"+bounds.Length+".zip","\"pack_format\":34,\"supported_formats\":"+bounds);
            require(supported.Inferred == "1.21 – 1.21.4" && supported.Compare("1.21.4") == Fit.Within &&
                supported.Compare("1.21.5") == Fit.Outside,"supported_formats ranges");
        }
        require(Read("minor.zip","\"min_format\":69,\"max_format\":[97,0]").Compare("26.3") == Fit.Outside &&
            Read("major.zip","\"min_format\":[69,0],\"max_format\":97").Compare("26.3") == Fit.Within &&
            Read("single.zip","\"min_format\":69,\"max_format\":69").Format == "69" &&
            Read("future.zip","\"pack_format\":999").Inferred == null &&
            Read("odd.zip","\"pack_format\":-5").Compare("1.21") == Fit.Unknown,
            "two-part format boundaries, unknown and invalid formats");
        require(Expect(Zip("unmarked.zip",(wrapper+asset,"{}")),Drop.ResourcePack,wrapper).Versions!.MissingMetadata,
            "wrapped assets without pack.mcmeta");
        Expect(Zip("generic.zip",("manifest.json","{}"),(asset,"{}")),Drop.ResourcePack);
        Reject(Zip("website.zip",("assets/logo.png","image")),DroppedArchiveError.Unsupported);

        Reject(Zip("shaders.zip",("README.txt","shaders/ pack.mcmeta assets/")),DroppedArchiveError.Unsupported);
        Reject(Zip("wrong.mrpack",("pack.mcmeta",classic),(asset,"{}")));
        foreach (var (name,body) in new[]
        {
            ("invalid.zip","{}"),
            ("missing-format.zip","""{"pack":{"description":"Legacy pack"}}"""),
            ("reversed.zip","""{"pack":{"min_format":[75,1],"max_format":[75,0]}}"""),
            ("malformed.zip","{\"pack\":"),
            ("large.zip",classic+new string(' ',1<<20))
        })
            Expect(Zip(name,("pack.mcmeta",body),(asset,"{}")),Drop.ResourcePack);
        Reject(Zip("metadata-only.zip",("pack.mcmeta",classic)));
        Reject(Zip("empty.zip",("pack.mcmeta",classic),("assets/","")));
        Reject(Zip("no-overlay.zip",("pack.mcmeta",classic),("unused/"+asset,"{}")));
        Reject(Zip("deep.zip",("a/b/pack.mcmeta",classic),("a/b/"+asset,"{}")));
        Reject(Zip("two.zip",("a/pack.mcmeta",classic),("a/"+asset,"{}"),("b/pack.mcmeta",classic),("b/"+data,"say hi")),
            DroppedArchiveError.MultipleRoots);
        Reject(Zip("ambiguous.zip",("pack.mcmeta",classic),(asset,"{}"),(shader,"void main() {}")));
        Reject(Zip("other-folder.zip",("a/pack.mcmeta",classic),("a/"+asset,"{}"),("b/README","other")));
        Reject(Zip("world-and-resources.zip",("world/level.dat","marker"),("pack.mcmeta",classic),(asset,"{}")));
        Expect(Zip("unrelated-manifests.zip",("assets/manifest.json","{}"),("overrides/manifest.json","{}"),
            ("pack.mcmeta",classic),(asset,"{}")),Drop.ResourcePack);
        Reject(Zip("empty-world.zip",("level.dat","")));
        Expect(Zip("collision.zip",("pack.mcmeta",classic),(asset,"{}"),(asset.ToUpperInvariant(),"""{"test":"other"}""")),Drop.ResourcePack);
        Reject(Zip("file-as-folder.zip",("pack.mcmeta",classic),("assets","shadow"),(asset,"{}")),DroppedArchiveError.Unsafe);
        int index = 0;
        foreach (var unsafeName in new[] { "../outside.txt","assets/../../outside.txt",@"assets\..\..\outside.txt","/outside.txt","C:/outside.txt" })
            Reject(Zip($"unsafe-{index++}.zip",("pack.mcmeta",classic),(asset,"{}"),(unsafeName,"unsafe")),DroppedArchiveError.Unsafe);
        await Fails<OperationCanceledException>(() => Task.FromResult(DroppedFiles.Inspect(resource.Path,new CancellationToken(true))),
            "cancel archive inspection");

        var root = temp.CreateSubdirectory("game").FullName;
        const string id = "测试版本";
        var instance = Directory.CreateDirectory(Path.Combine(root,"versions",id)).FullName;
        using var context = new DesktopContext(null!, temp.CreateSubdirectory("settings").FullName,
            new DesktopSettings { Root = root, Version = id, Language = "zh-CN" }, new Offline());
        context.For(id).Isolate = true;
        var resources = Path.Combine(instance,"resourcepacks");
        var shaders = Path.Combine(root,"shaderpacks");
        var custom = temp.CreateSubdirectory("自选位置").FullName;
        static Task<bool> Unexpected(string _) => throw new InvalidOperationException("Unexpected replacement prompt");
        Task<bool> Install(DroppedFile item,string folder,Func<string,Task<bool>>? replace = null,CancellationToken ct = default) =>
            DroppedFiles.InstallResourceAsync(item,folder,context,replace ?? Unexpected,ct);
        string[] Backups() => Directory.Exists(Path.Combine(resources,".jimmcl-backups"))
            ? Directory.GetFiles(Path.Combine(resources,".jimmcl-backups"),"*",SearchOption.AllDirectories) : [];
        // Alter a real payload without touching the ZIP directory. A pass over
        // entry names alone would accept this archive and replace a good copy.
        var damaged = Expect(Zip("crc.zip",(shader,"// crc-fixture\nvoid main() {}")),Drop.ShaderPack);
        var broken = File.ReadAllBytes(damaged.Path);
        int payload = broken.AsSpan().IndexOf("crc-fixture"u8);
        require(payload >= 0,"the generated ZIP contains an uncompressed shader");
        broken[payload] ^= 1;
        File.WriteAllBytes(damaged.Path,broken);
        await Fails<InvalidDataException>(() => Install(damaged,custom),"corrupt shader payload fails installation");
        var swapped = Expect(Zip("changed.zip",("pack.mcmeta",classic),(asset,"{}")),Drop.ResourcePack);
        File.Copy(wrapped.Path,swapped.Path,true);
        await Fails<InvalidDataException>(() => Install(swapped,custom),"recheck type and wrapper after the selection dialog");
        await Fails<OperationCanceledException>(() => Install(resource,custom,ct:new CancellationToken(true)),
            "pre-cancelled install never writes a file");
        require(!Directory.EnumerateFileSystemEntries(custom).Any(),"failed validation and cancellation leave no staged files");
        var source = File.ReadAllBytes(resource.Path);
        var output = Path.Combine(resources,Path.GetFileName(resource.Path));
        require(await Install(resource,resources) && File.ReadAllBytes(output).SequenceEqual(source) &&
            !Directory.Exists(Path.Combine(root,"resourcepacks")),"normal ZIP retains name and bytes in isolated resourcepacks");
        require(!await Install(resource,resources) && !await Install(DroppedFiles.Inspect(output),resources) && Backups().Length == 0,
            "same contents and same source are no-ops");
        var wrappedBytes = File.ReadAllBytes(wrapped.Path);
        require(await Install(wrapped,shaders),"install a wrapped shader pack to the shared folder");
        var shaderOutput = Path.Combine(shaders,Path.GetFileName(wrapped.Path));
        using (var zip = ZipFile.OpenRead(shaderOutput))
            require(zip.GetEntry(shader) is { Length: > 0 } && zip.GetEntry("shaders/shaders.properties") != null &&
                zip.GetEntry(wrapper+shader) == null && zip.GetEntry("__MACOSX/._metadata") == null &&
                File.ReadAllBytes(wrapped.Path).SequenceEqual(wrappedBytes),
                "unwrap only the outer directory without changing the dropped archive");
        Expect(shaderOutput,Drop.ShaderPack);
        await Fails<InvalidDataException>(() => Install(mixed,custom),"mixed pack must be classified by the user");
        require(await Install(mixed with { Kind = Drop.ResourcePack },custom) &&
            File.Exists(Path.Combine(custom,Path.GetFileName(mixed.Path))),"explicit resource choice accepts a mixed package at a chosen path");

        var next = Expect(Zip(Path.Combine("next",Path.GetFileName(resource.Path)),("pack.mcmeta",classic),
            (asset,"""{"fixture":"replacement"}""")),Drop.ResourcePack);
        int prompts = 0;
        Task<bool> Answer(string dest,bool answer)
        {
            require(dest == output,"replacement confirmation identifies the actual target");
            prompts++;
            return Task.FromResult(answer);
        }
        require(!await Install(next,resources,path => Answer(path,false)) && prompts == 1 &&
            File.ReadAllBytes(output).SequenceEqual(source),"declining replacement keeps the installed package");
        using var cancel = new CancellationTokenSource();
        await Fails<OperationCanceledException>(() => Install(next,resources,path =>
        {
            cancel.Cancel();
            return Answer(path,true);
        },cancel.Token),"cancellation at confirmation prevents commit");
        require(prompts == 2 && Backups().Length == 0 && File.ReadAllBytes(output).SequenceEqual(source),
            "no backup or content change after rejection or cancellation");
        require(await Install(next,resources,path => Answer(path,true)) && prompts == 3 &&
            File.ReadAllBytes(output).SequenceEqual(File.ReadAllBytes(next.Path)) &&
            Backups() is [var backup] && File.ReadAllBytes(backup).SequenceEqual(source),"confirmed overwrite retains exactly one recoverable backup");
        await Fails<IOException>(() => Install(resource,resources,path =>
        {
            File.WriteAllText(path,"concurrent update");
            return Answer(path,true);
        }),"detect a changed target during confirmation");
        require(prompts == 4 && File.ReadAllText(output) == "concurrent update" && Backups().Length == 1 &&
            File.ReadAllBytes(resource.Path).SequenceEqual(source) && Directory.GetFiles(resources).SequenceEqual([output]),
            "concurrent content wins, original input remains intact and staging files are gone");

        // Minecraft 1.8 and later clients look up different spellings inside
        // the ZIP. Checking extracted files on Windows would collapse the pair.
        const string legacy = """{"pack":{"pack_format":1,"description":"§b经典材质（1.8）"}}""";
        const string lang = "assets/minecraft/lang/";
        const string upper = lang+"en_US.lang", lower = lang+"en_us.lang";
        const string english = "menu.singleplayer=Singleplayer\n", chinese = "menu.singleplayer=单人游戏\n";
        var legacyFolder = Path.Combine(root,"versions","1.8","resourcepacks");
        Directory.CreateDirectory(Path.GetDirectoryName(legacyFolder)!);
        var texturesOnly = Path.Combine(downloads,"textures-only.zip");
        using (var zip = ZipFile.Open(texturesOnly,ZipArchiveMode.Create))
        using (var png = zip.CreateEntry("assets/minecraft/textures/item/apple.png").Open())
            png.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var originalTextures = File.ReadAllBytes(texturesOnly);
        require(await Install(Expect(texturesOnly,Drop.ResourcePack),legacyFolder) &&
            File.ReadAllBytes(Path.Combine(legacyFolder,"textures-only.zip")).SequenceEqual(originalTextures) &&
            File.ReadAllBytes(texturesOnly).SequenceEqual(originalTextures),
            "textures without pack.mcmeta install byte-for-byte without adding synthetic metadata");
        foreach (var prefix in new[] { "", "§b经典材质（1.8）/" })
        {
            var name = prefix.Length == 0 ? "legacy.zip" : "legacy-wrapped.zip";
            var archive = Zip(name,(prefix+"pack.mcmeta",legacy),(prefix+upper,english),(prefix+lower,english),
                (prefix+lang+"zh_cn.lang",chinese),(prefix+lang+"zh_CN.lang",chinese));
            var before = File.ReadAllBytes(archive);
            var item = Expect(archive,Drop.ResourcePack,prefix);
            require(await Install(item,legacyFolder) && File.ReadAllBytes(archive).SequenceEqual(before),
                $"{name} installs without rewriting the original archive");
            var installed = Path.Combine(legacyFolder,name);
            Expect(installed,Drop.ResourcePack);
            using var zip = ZipFile.OpenRead(installed);
            require(zip.GetEntry("pack.mcmeta") != null && zip.Entries.Count(e => e.Name.EndsWith(".lang",StringComparison.Ordinal)) == 4,
                $"{name} keeps both spellings of each language at the pack root");
            foreach (var (path,text) in new[] { (upper,english),(lower,english),(lang+"zh_CN.lang",chinese),(lang+"zh_cn.lang",chinese) })
            {
                using var stream = zip.Entries.Single(e => e.FullName.Equals(path,StringComparison.Ordinal)).Open();
                using var contents = new MemoryStream();
                stream.CopyTo(contents);
                require(contents.ToArray().SequenceEqual(Encoding.UTF8.GetBytes(text)),$"{name} keeps exact language bytes at {path}");
            }
        }
        var different = Expect(Zip("different-lang.zip",("pack.mcmeta",legacy),(upper,"menu=Play"),(lower,"menu=Stop")),Drop.ResourcePack);
        require(await Install(different,legacyFolder) &&
            File.ReadAllBytes(Path.Combine(legacyFolder,"different-lang.zip")).SequenceEqual(File.ReadAllBytes(different.Path)),
            "case-sensitive resource ZIP retains different payloads without extracting either file");
        const string aux = "assets/example/textures/item/aux.png";
        var device = Expect(Zip("device.zip",("pack.mcmeta",legacy),(aux,"texture")),Drop.ResourcePack);
        require(await Install(device,legacyFolder) &&
            File.ReadAllBytes(Path.Combine(legacyFolder,"device.zip")).SequenceEqual(File.ReadAllBytes(device.Path)),
            "a device name inside assets is preserved in a ZIP without touching a device");
        Reject(Zip("device-world.zip",("level.dat","world"),(aux,"texture")),DroppedArchiveError.Unsafe);
        Reject(Zip("device-outside.zip",("pack.mcmeta",legacy),(asset,"{}"),("con.txt","bad")),DroppedArchiveError.Unsafe);
        await Fails<InvalidDataException>(() => Task.FromResult(ResourceFiles.Leaf("aux.png")),
            "host paths still reject Windows device names");
        Reject(Zip("duplicate-lang.zip",("pack.mcmeta",legacy),(upper,english),(upper,english)),DroppedArchiveError.Unsafe);
        Reject(Zip("repeated-alias.zip",("pack.mcmeta",legacy),(upper,english),(lower,english),(lower,english)),DroppedArchiveError.Unsafe);
        Reject(Zip("world-collision.zip",("level.dat","world"),(upper,english),(lower,english)),DroppedArchiveError.Unsafe);
        Reject(Zip("overrides-collision.mrpack",("modrinth.index.json",manifest),
            ("overrides/"+upper,english),("overrides/"+lower,english)),DroppedArchiveError.Unsafe);
        Reject(Zip("traversal-with-alias.zip",("pack.mcmeta",legacy),(upper,english),(lower,english),
            ("assets/../../outside.txt","unsafe")),DroppedArchiveError.Unsafe);
    }
}
