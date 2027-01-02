using System.IO.Compression;
using System.Security.Cryptography;
using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;
using static JimmCL.Desktop.ResourcesUi.ResourceQuickInstall;

internal static class ResourceQuickChecks
{
    private sealed class Fixture : HttpMessageHandler
    {
        internal readonly Dictionary<string, byte[]> Files = [];
        internal readonly List<string> Requests = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (request.RequestUri?.Host != "quick.invalid") throw new InvalidOperationException("Unexpected network request");
            var key = request.RequestUri.AbsolutePath.TrimStart('/');
            Requests.Add(key);
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Files[key]) });
        }

        internal ResourceFile File(string id, int day, params string[] required)
        {
            using var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
            using (var output = new StreamWriter(zip.CreateEntry(id switch { "Resourcepack" => "pack.mcmeta", "Shader" => "shaders/world0/main.fsh", _ => "fixture.txt" }).Open())) output.Write(id);
            var data = Files[id] = bytes.ToArray();
            return new(id, id, id + ".jar", "https://quick.invalid/" + id, data.Length,
                Convert.ToHexString(SHA512.HashData(data)), ["1.21.1"], ["fabric"], $"2026-01-{day:00}T00:00:00Z", "release", required);
        }
    }

    internal static void Run(Action<bool, string> require)
    {
        var temp = Directory.CreateTempSubdirectory("jimmcl-quick-");
        try { Task.Run(() => Check(temp.FullName, require)).GetAwaiter().GetResult(); }
        finally { temp.Delete(true); }
    }

    private static async Task Check(string root, Action<bool, string> require)
    {
        const string id = "fixture";
        var instance = Directory.CreateDirectory(Path.Combine(root, "versions", id)).FullName;
        File.WriteAllText(Path.Combine(instance, id + ".json"),
            """{"id":"fixture","inheritsFrom":"1.21.1","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.9"}]}""");
        var http = new Fixture();
        using var context = new DesktopContext(null!, Path.Combine(root, "data"),
            new DesktopSettings { Root = root, Version = id, Language = "en-US" }, http);
        context.For(id).Isolate = true;
        var location = context.CaptureInstance();
        var target = Locate(location, Kind.Mod)!;
        var folder = target.Folder;
        require(folder == Path.Combine(instance, "mods") && target.Loader == "Fabric" && target.Game == "1.21.1" &&
            Locate(location with { Custom = false }, Kind.Mod)!.Folder == Path.Combine(root, "mods") &&
            Locate(location with { Version = "" }, Kind.Mod) == null && !Directory.Exists(folder), "quick action instance resolution");

        var project = new Project(Kind.Mod, Source.Modrinth, "main", "Fixture", "", "", 0, "", "");
        var older = http.File("old", 1, "other");
        var current = http.File("current", 3, "library", "library") with { RequiredVersions = [("library", "pin")] };
        var pin = http.File("pin", 2, "main") with { RequiredVersions = [("", "child")] };
        var child = http.File("child", 1) with { Hash = Convert.ToHexString(SHA1.HashData(http.Files["child"])) };
        ResourceFile[] releases = [older, http.File("wrong-game", 6) with { Games = ["1.21.2"] },
            http.File("wrong-loader", 5) with { Loaders = ["Forge"] }, current];
        var deps = new Dictionary<string, List<ResourceFile>>
        {
            ["library"] = [http.File("unpinned", 4), pin], ["child-lib"] = [child], ["other"] = [http.File("other", 2)]
        };
        var installer = new ResourceQuickInstall(context, (p, _) =>
        {
            require(p.Source == project.Source, "quick dependency changed source");
            return Task.FromResult(deps[p.Id]);
        }, (source, version, _) => Task.FromResult(source == project.Source && version == "child" ? "child-lib" : ""));
        Task<Choice> Inspect() => installer.Inspect(target, Scan(target), project, releases, default);
        var first = await Inspect();
        require(first.Mode == Mode.Install && first.Best == current, "quick compatible release selection");
        var plan = await installer.Plan(target, [], project, new(first.Best, null), default);
        require(plan.Select(c => c.Name).SequenceEqual(["current.jar", "pin.jar", "child.jar"]) && !Directory.Exists(folder),
            "quick per-file transitive pins, duplicate and cyclic dependencies");

        static async Task<bool> Rejected(Func<Task> action)
        {
            try { await action(); return false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException) { return true; }
        }
        string PathFor(string name) => Path.Combine(folder, name);
        require(await Rejected(() => installer.Inspect(target, [], project, [current with { Url = "http://quick.invalid/insecure" }], default)) &&
            await Rejected(() => installer.Inspect(target, [], project with { Source = Source.Builder }, [current], default)) &&
            await Rejected(() => installer.Apply(target, [], plan, new CancellationToken(true))) &&
            http.Requests.Count == 0 && !Directory.Exists(folder), "quick reject unsafe or canceled requests before writing");
        var invalid = plan.ToArray();
        invalid[^1] = new(child with { Hash = new string('0', 40) }, null);
        require(await Rejected(() => installer.Apply(target, [], invalid, default)) && !Directory.EnumerateFileSystemEntries(folder).Any(),
            "quick invalid last dependency left partial files");
        require(await Rejected(() => installer.Apply(target, [], [new(current with { Name = "../escape.jar" }, null)], default)) &&
            !File.Exists(Path.Combine(instance, "escape.jar")), "quick invalid name");
        http.Requests.Clear();
        await installer.Apply(target, [], plan, default);
        var installed = await Inspect();
        require(installed.Mode == Mode.Installed && installed.Older.Single() == older &&
            http.Requests.SequenceEqual(["current", "pin", "child"]), "quick install, checksum and downgrade options");
        var incompatible = current with { RequiredVersions = [("library", "unpinned")] };
        require(await Rejected(() => installer.Plan(target, Scan(target), project, new(incompatible, installed.Current), default)) &&
            File.Exists(PathFor(pin.Name)) && http.Requests.Count == 3, "quick never silently replace a pinned installed dependency");

        File.Move(PathFor(current.Name), PathFor("renamed.jar.disabled"));
        var disabled = await Inspect();
        require(disabled.Mode == Mode.Enable, "quick detect renamed disabled mod by content");
        var enable = await installer.Plan(target, Scan(target), project, new(disabled.Best, disabled.Current, true), default);
        require(enable.Count == 1 && enable.Single().Name == "renamed.jar", "quick skip installed dependencies");
        await installer.Apply(target, Scan(target), enable, default);
        require(File.Exists(PathFor("renamed.jar")) && http.Requests.Count == 3, "quick enable without downloading");

        var downgrade = await installer.Plan(target, Scan(target), project, new(older, (await Inspect()).Current), default);
        require(downgrade.Select(x => x.Name).SequenceEqual(["old.jar", "other.jar"]), "quick downgrade follows selected version only");
        // A directory does not appear in the installed-file snapshot. It blocks
        // the final move after the main mod has already been replaced.
        Directory.CreateDirectory(PathFor("other.jar"));
        require(await Rejected(() => installer.Apply(target, Scan(target), downgrade, default)) &&
            File.ReadAllBytes(PathFor("renamed.jar")).SequenceEqual(http.Files["current"]) && !File.Exists(PathFor(older.Name)),
            "quick rollback after commit conflict");
        Directory.Delete(PathFor("other.jar"));
        await installer.Apply(target, Scan(target), downgrade, default);
        var update = await Inspect();
        require(update.Mode == Mode.Update && update.Best == current &&
            Directory.EnumerateFiles(PathFor(".jimmcl-backups"), "renamed.jar", SearchOption.AllDirectories).Count() == 1,
            "quick downgrade retains the original");
        var changes = await installer.Plan(target, Scan(target), project, new(update.Best, update.Current), default);
        var before = Scan(target);
        File.AppendAllText(PathFor(older.Name), "changed");
        require(await Rejected(() => installer.Apply(target, before, changes, default)) && !File.Exists(PathFor(current.Name)),
            "quick changed local file must survive");
        File.WriteAllBytes(PathFor(older.Name), http.Files["old"]);
        await installer.Apply(target, Scan(target), changes, default);
        require((await Inspect()).Mode == Mode.Installed && !File.Exists(PathFor(older.Name)) &&
            Directory.EnumerateFiles(PathFor(".jimmcl-backups"), older.Name, SearchOption.AllDirectories).Any(),
            "quick update backs up and refreshes state");

        foreach (var kind in new[] { Kind.Resourcepack, Kind.Shader })
        {
            var dest = Locate(location, kind)!;
            var wrong = http.File("wrong-kind", 1) with { Name = "unrelated.zip" };
            require(await Rejected(() => installer.Apply(dest, [], [new(wrong, null)], default)) &&
                !Directory.EnumerateFileSystemEntries(dest.Folder).Any(), "reject unrelated ZIP archives for " + kind);
            var pack = http.File(kind.ToString(), 1) with { Name = "pack.zip", Loaders = ["iris"] };
            var choice = await installer.Inspect(dest, [], project with { Kind = kind }, [pack], default);
            await installer.Apply(dest, [], [new(choice.Best, null)], default);
            require(File.Exists(Path.Combine(instance, kind == Kind.Shader ? "shaderpacks" : "resourcepacks", "pack.zip")),
                "quick pack target " + kind);
        }
    }
}
