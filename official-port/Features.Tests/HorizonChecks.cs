using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

static class HorizonChecks
{
    const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static string Hex(byte[] bytes, string algorithm)
    {
        using (var hash = algorithm == "SHA1" ? (HashAlgorithm)SHA1.Create() : SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }
    static void Set(object value, string name, object fieldValue) => value.GetType().GetField(name, F).SetValue(value, fieldValue);
    static object Get(object value, string name) => value.GetType().GetField(name, F).GetValue(value);
    static string Text(object value, string name) => (string)Get(value, name);
    static string PropText(object value, string name) => (string)value.GetType().GetProperty(name, F).GetValue(value);
    static IEnumerable<object> Items(object list) => ((IEnumerable)list).Cast<object>();
    static string WriteFile(string folder, string relative, byte[] bytes)
    {
        var target = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        File.WriteAllBytes(target, bytes);
        return target;
    }
    static byte[] Zip(params Tuple<string, string>[] entries)
    {
        using (var memory = new MemoryStream())
        {
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
                foreach (var entry in entries)
                {
                    var item = zip.CreateEntry(entry.Item1, CompressionLevel.NoCompression);
                    using (var stream = item.Open())
                    {
                        var bytes = Encoding.UTF8.GetBytes(entry.Item2 ?? "");
                        stream.Write(bytes, 0, bytes.Length);
                    }
                }
            return memory.ToArray();
        }
    }
    static object NewStore(Type storeType, string root) => Activator.CreateInstance(storeType, new object[] { root });
    static string ReleaseArchive(Type storeType, object store, string tag, byte[] archive, string sha, long size)
    {
        var cache = Text(store, "CacheDir");
        var path = Path.Combine(cache, "downloads", tag + "-" + sha.Substring(0, 12) + ".zip");
        WriteFile(Path.GetDirectoryName(path), Path.GetFileName(path), archive);
        return path;
    }
    static object NewRelease(Type releaseType, string tag, string title, string sha, long size)
    {
        var release = Activator.CreateInstance(releaseType);
        Set(release, "Tag", tag); Set(release, "Title", title); Set(release, "MinecraftVersion", "26.3");
        Set(release, "FileName", "horizon-windows-x64.zip"); Set(release, "DownloadUrl", "https://dl.playhorizon.dev/" + tag + "/horizon-windows-x64.zip");
        Set(release, "Sha256", sha); Set(release, "Size", size); Set(release, "IsLegacy", false);
        return release;
    }
    static void Serve(HttpClient client, byte[] body, Action<Uri> run)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(() =>
        {
            using (var accepted = listener.AcceptTcpClient())
            using (var stream = accepted.GetStream())
            {
                var header = new MemoryStream();
                while (!Encoding.ASCII.GetString(header.ToArray()).EndsWith("\r\n\r\n"))
                {
                    var b = stream.ReadByte();
                    if (b < 0) break;
                    header.WriteByte((byte)b);
                }
                var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                stream.Write(response, 0, response.Length);
                stream.Write(body, 0, body.Length);
            }
        });
        try
        {
            run(new Uri("http://127.0.0.1:" + port + "/payload"));
            server.GetAwaiter().GetResult();
        }
        finally
        {
            listener.Stop();
            try { server.GetAwaiter().GetResult(); } catch { }
        }
    }
    static void DeleteTree(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            Directory.Delete(Environment.OSVersion.Platform == PlatformID.Win32NT ? "\\\\?\\" + full : full, true);
        }
        catch { try { Directory.Delete(path, true); } catch { } }
    }

    public static void Run(Assembly asm, Action<bool, string> check, bool network, bool integration, bool forceFallback)
    {
        var storeType = asm.GetType("PCL.HorizonStore");
        var releaseType = storeType.GetNestedType("ReleaseInfo", BindingFlags.Public);
        var installedBuildType = storeType.GetNestedType("InstalledBuild", BindingFlags.Public);
        var modProjectType = storeType.GetNestedType("ModProjectInfo", BindingFlags.Public);
        var modVersionType = storeType.GetNestedType("ModVersionInfo", BindingFlags.Public);
        check(storeType != null && releaseType != null && modProjectType != null && modVersionType != null, "Horizon store and data types compile into JimmCL");
        var decode = storeType.GetMethod("DecodeEnvelope", F);
        var parseReleases = storeType.GetMethod("ParseReleases", F);
        var parseCatalog = storeType.GetMethod("ParseModCatalog", F);

        var root = Path.Combine(Path.GetTempPath(), "jimmcl-horizon-tests-" + Guid.NewGuid().ToString("N"), ".horizionminecraft");
        try
        {
            var store = NewStore(storeType, root);
            check(Path.GetFullPath(root).TrimEnd('\\') == Text(store, "Root"), "Horizon store keeps a dedicated .horizionminecraft root");
            check(Path.GetDirectoryName(Text(store, "VersionsDir")) == Text(store, "Root") &&
                  Path.GetFileName(Text(store, "GameDir")) == "game" && Path.GetFileName(Text(store, "ResourcesDir")) == "resources",
                  "Horizon versions, prepared resources and game files are separate subfolders of the isolated root");

            var releaseJson = new JObject
            {
                ["format"] = 2, ["role"] = "releases",
                ["bases"] = new JArray("https://dl.playhorizon.dev/{tag}/{file}"),
                ["tags"] = new JArray(
                    new JObject { ["tag"] = "launcher@0.2.110", ["title"] = "Horizon launcher", ["files"] = new JArray(new JObject { ["name"] = "horizon-launcher-windows-x64.zip", ["sha256"] = new string('a', 64), ["size"] = 10 }) },
                    new JObject { ["tag"] = "nightly-2026-12-13-7ec3f5b", ["title"] = "Nightly 2026-12-13 · 7ec3f5b", ["minecraft"] = "26.3", ["files"] = new JArray(new JObject { ["name"] = "horizon-windows-x64.zip", ["sha256"] = new string('b', 64), ["size"] = 123456 }) },
                    new JObject { ["tag"] = "sdk-7ec3f5b", ["title"] = "Mod SDK", ["files"] = new JArray(new JObject { ["name"] = "sdk.json", ["sha256"] = new string('c', 64), ["size"] = 1 }) },
                    new JObject { ["tag"] = "nightly-2026-12-06-11cd443", ["title"] = "Nightly 2026-12-06 · 11cd443 · legacy (built off GitHub)", ["minecraft"] = "26.3", ["files"] = new JArray(new JObject { ["name"] = "horizon-windows-x64.zip", ["sha256"] = new string('d', 64), ["size"] = 999 }) }
                )
            };
            var envelope = new JObject { ["payload"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(releaseJson.ToString())), ["signatures"] = new JArray("not-used") };
            var decoded = decode.Invoke(null, new object[] { envelope.ToString() });
            var releases = Items(parseReleases.Invoke(null, new[] { decoded })).ToList();
            check(releases.Count == 2 && Text(releases[0], "Tag") == "nightly-2026-12-13-7ec3f5b" && Text(releases[0], "MinecraftVersion") == "26.3",
                  "Horizon release parser keeps only Windows x64 game builds");
            check(Text(releases[0], "DownloadUrl") == "https://dl.playhorizon.dev/nightly-2026-12-13-7ec3f5b/horizon-windows-x64.zip" && (long)Get(releases[0], "Size") == 123456 &&
                  Text(releases[1], "Tag") == "nightly-2026-12-06-11cd443" && (bool)Get(releases[1], "IsLegacy"),
                  "Horizon release parser carries the pinned asset URL, size and legacy flag");

            var clientField = storeType.GetField("Client", F);
            var downloadVerified = storeType.GetMethod("DownloadVerified", F);
            byte[] payload = Encoding.UTF8.GetBytes("Horizon verified payload 12345");
            var goodHash = Hex(payload, "SHA256");
            var downloadDir = Path.Combine(root, "download-tests");
            var downloaded = Path.Combine(downloadDir, "payload.bin");
            using (var http = new HttpClient())
            {
                Serve(http, payload, uri =>
                {
                    try { downloadVerified.Invoke(null, new object[] { http, uri.AbsoluteUri, downloaded, (long)payload.Length, new string('0', 64), "SHA256", null }); check(false, "Horizon download rejects a SHA-256 mismatch"); }
                    catch (TargetInvocationException ex) { check(ex.InnerException is InvalidDataException, "Horizon download rejects a SHA-256 mismatch"); }
                    check(!File.Exists(downloaded) && !File.Exists(downloaded + ".part"), "rejected Horizon download leaves no partial file");
                });
                Serve(http, payload, uri =>
                {
                    long reported = 0;
                    var action = new Action<long, long>((done, total) => reported = done);
                    var total = (long)downloadVerified.Invoke(null, new object[] { http, uri.AbsoluteUri, downloaded, (long)payload.Length, goodHash, "SHA256", action });
                    check(total == payload.Length && reported == payload.Length && File.ReadAllBytes(downloaded).SequenceEqual(payload), "Horizon pinned download writes only after size and checksum match");
                });
            }
            try { downloadVerified.Invoke(null, new object[] { new HttpClient(), "http://example.com/payload", Path.Combine(downloadDir, "remote.bin"), 1L, goodHash, "SHA256", null }); check(false, "non-loopback HTTP Horizon download is rejected"); }
            catch (TargetInvocationException ex) { check(ex.InnerException is InvalidDataException, "non-loopback HTTP Horizon download is rejected"); }

            // Install a complete x64 archive from the verified local cache (no network needed);
            // the archive's single top folder must be stripped.
            var clientBytes = Encoding.UTF8.GetBytes("horizon client");
            var prepareBytes = Encoding.UTF8.GetBytes("horizon prepare");
            var lockBytes = Encoding.UTF8.GetBytes("{\"minecraft\":{\"version\":\"26.3\",\"java_major\":25}}");
            var releaseArchive = Zip(
                Tuple.Create("horizon-windows-x64/horizon-client.exe", Encoding.UTF8.GetString(clientBytes)),
                Tuple.Create("horizon-windows-x64/horizon-prepare.exe", Encoding.UTF8.GetString(prepareBytes)),
                Tuple.Create("horizon-windows-x64/research-lock.json", Encoding.UTF8.GetString(lockBytes)),
                Tuple.Create("horizon-windows-x64/data/readme.txt", "payload"));
            var tag = "nightly-test-abcdef0";
            var releaseSha = Hex(releaseArchive, "SHA256");
            ReleaseArchive(storeType, store, tag, releaseArchive, releaseSha, releaseArchive.LongLength);
            var release = NewRelease(releaseType, tag, "Nightly test", releaseSha, releaseArchive.LongLength);
            var installRelease = storeType.GetMethod("InstallRelease", F);
            var installed = installRelease.Invoke(store, new object[] { release, "My Horizon", null });
            var installedDir = Path.Combine(root, "versions", tag);
            check(Text(installed, "Tag") == tag && Text(installed, "Name") == "My Horizon" && Text(installed, "MinecraftVersion") == "26.3" &&
                  File.Exists(Path.Combine(installedDir, "horizon-client.exe")) && File.Exists(Path.Combine(installedDir, "jimm-horizon.json")) &&
                  !Directory.Exists(Path.Combine(installedDir, "horizon-windows-x64")),
                  "Horizon archive installs under .horizionminecraft/versions and strips its top folder");
            check(!File.Exists(Path.Combine(root, "horizon-client.exe")) && !Directory.Exists(Path.Combine(root, "mods")), "Horizon archive never places runtime files beside the Java instance root");
            var reinstall = installRelease.Invoke(store, new object[] { release, null, null });
            check(ReferenceEquals(installed, null) == false && Text(reinstall, "Name") == "My Horizon", "installing an existing Horizon build keeps its display name");
            var setDisplay = storeType.GetMethod("SetDisplayName", F);
            check(Text(setDisplay.Invoke(store, new object[] { tag, "Renamed Horizon" }), "Name") == "Renamed Horizon" && Text(Items(storeType.GetMethod("GetInstalledBuilds", F).Invoke(store, null)).Single(), "Name") == "Renamed Horizon",
                  "Horizon build display names persist in isolated metadata");

            var traversal = Zip(Tuple.Create("horizon-windows-x64/horizon-client.exe", "x"), Tuple.Create("horizon-windows-x64/horizon-prepare.exe", "y"), Tuple.Create("horizon-windows-x64/research-lock.json", "z"), Tuple.Create("../escaped.txt", "bad"));
            var badTag = "nightly-traversal-0000000";
            var badSha = Hex(traversal, "SHA256");
            ReleaseArchive(storeType, store, badTag, traversal, badSha, traversal.LongLength);
            var badRelease = NewRelease(releaseType, badTag, "Bad", badSha, traversal.LongLength);
            var traversalRejected = false;
            try { installRelease.Invoke(store, new object[] { badRelease, null, null }); }
            catch (TargetInvocationException ex) { traversalRejected = ex.InnerException is InvalidDataException; }
            check(traversalRejected && !File.Exists(Path.Combine(root, "versions", "escaped.txt")) && !Directory.Exists(Path.Combine(root, "versions", badTag)), "Horizon archive extraction rejects path traversal");

            // Launch arguments stay direct, use the isolated resource/game directories, and never invoke Java or pass memory switches.
            var quote = storeType.GetMethod("QuoteArgument", F);
            check((string)quote.Invoke(null, new object[] { "C:\\Path With Spaces\\" }) == "\"C:\\Path With Spaces\\\\\"" && (string)quote.Invoke(null, new object[] { "a\"b" }) == "\"a\\\"b\"", "Horizon command arguments quote spaces, quotes and trailing slashes");
            var buildArgs = storeType.GetMethod("BuildLaunchArguments", F);
            var args = (string)buildArgs.Invoke(null, new object[] { "C:\\Games\\My Horizon\\resources", "C:\\Games\\My Horizon\\game", "Alex" });
            check(args.Contains("--resources \"C:\\Games\\My Horizon\\resources\"") && args.Contains("--game-dir \"C:\\Games\\My Horizon\\game\"") &&
                  args.Contains("--home \"C:\\Games\\My Horizon\\game\"") && args.Contains("--name \"Alex\""), "Horizon direct launch passes resources, isolated game/home and player name");
            check(!args.Contains("--session") && !args.Contains("-Xmx") && !args.Contains("--developer-single-player"), "Horizon launch does not require Java heap flags or the nonstandard offline switch");

            var baseRoot = Path.Combine(Path.GetTempPath(), "jimmcl-horizon-mc-" + Guid.NewGuid().ToString("N"));
            try
            {
                var weak = Path.Combine(baseRoot, "weak");
                var strong = Path.Combine(baseRoot, "strong");
                WriteFile(weak, "versions/99.99.test/99.99.test.json", Encoding.UTF8.GetBytes("{}"));
                WriteFile(strong, "versions/99.99.test/99.99.test.json", Encoding.UTF8.GetBytes("{}"));
                WriteFile(strong, "versions/99.99.test/99.99.test.jar", new byte[] { 1 });
                WriteFile(strong, "libraries/example/lib.jar", new byte[] { 1 });
                WriteFile(strong, "assets/indexes/x.json", Encoding.UTF8.GetBytes("{}"));
                var foundBase = storeType.GetMethod("FindMinecraftBase", F);
                var selected = (string)foundBase.Invoke(null, new object[] { "99.99.test", new[] { weak, strong }, null });
                check(Path.GetFullPath(selected) == Path.GetFullPath(strong), "Horizon preparation prefers a complete Minecraft game directory with libraries and assets");
            }
            finally { try { Directory.Delete(baseRoot, true); } catch { } }

            // Horizon modifier catalog: only content/native mods, 26.3 versions, revoked versions removed, capabilities respected.
            var modFile = Zip(Tuple.Create("horizon-mod.toml", "id = \"demo\"\nname = \"Demo\"\nversion = \"1.0.0\"\napi = \"0.2\"\ncapabilities = [\"registries\"]\n"), Tuple.Create("assets/demo/test.txt", "ok"));
            var modSha = Hex(modFile, "SHA256");
            var revSha = new string('e', 64);
            var index = new JObject
            {
                ["schema"] = 1,
                ["projects"] = new JArray(
                    new JObject { ["id"] = "demo", ["kind"] = "mod", ["name"] = "Demo Mod", ["summary"] = "A demo minimap", ["description"] = "Long description", ["authors"] = new JArray("Alice"), ["owners"] = new JArray("Alice"), ["license"] = "MIT", ["source"] = "https://example.invalid/demo", ["icon"] = "https://example.invalid/icon.png", ["categories"] = new JArray("utility"), ["tags"] = new JArray("minimap"), ["downloads"] = 42, ["stars"] = 2,
                        ["versions"] = new JArray(new JObject { ["version"] = "1.0.0", ["published"] = "2026-12-10", ["changelog"] = "First", ["api"] = "0.2", ["game"] = "26.3", ["side"] = "client", ["capabilities"] = new JArray("registries"),
                            ["file"] = new JObject { ["name"] = "demo.hmod", ["url"] = "https://github.com/horizon-rust/horizon-mods/releases/download/demo-1.0.0/demo.hmod", ["size"] = modFile.LongLength, ["sha256"] = modSha } }) },
                    new JObject { ["id"] = "native_demo", ["kind"] = "native-mod", ["name"] = "Native Demo", ["summary"] = "Native source", ["description"] = "Native", ["authors"] = new JArray("Bob"), ["categories"] = new JArray("technology"), ["tags"] = new JArray("native"), ["downloads"] = 7,
                        ["versions"] = new JArray(new JObject { ["version"] = "0.2.0", ["published"] = "2026-12-11", ["api"] = "native-1/abc/def", ["game"] = "26.3", ["file"] = new JObject { ["name"] = "native.hmod", ["url"] = "https://github.com/horizon-rust/horizon-mods/releases/download/native-0.2.0/native.hmod", ["size"] = 10, ["sha256"] = new string('f', 64) } }) },
                    new JObject { ["id"] = "shader_demo", ["kind"] = "shader", ["name"] = "Shader Demo", ["summary"] = "Not a mod", ["versions"] = new JArray(new JObject { ["version"] = "1.0.0", ["game"] = "26.3", ["api"] = "0.2", ["file"] = new JObject { ["name"] = "x.hshader", ["url"] = "https://github.com/horizon-rust/horizon-mods/releases/download/x/x.hshader", ["size"] = 1, ["sha256"] = new string('1', 64) } }) },
                    new JObject { ["id"] = "partial_demo", ["kind"] = "mod", ["name"] = "Partial Demo", ["summary"] = "Partial", ["categories"] = new JArray("utility"), ["versions"] = new JArray(
                        new JObject { ["version"] = "1.0.0", ["api"] = "0.2", ["game"] = "26.3", ["capabilities"] = new JArray("registries"), ["file"] = new JObject { ["name"] = "a.hmod", ["url"] = "https://github.com/horizon-rust/horizon-mods/releases/download/p1/a.hmod", ["size"] = 1, ["sha256"] = revSha } },
                        new JObject { ["version"] = "1.0.1", ["api"] = "0.2", ["game"] = "26.3", ["capabilities"] = new JArray("registries"), ["file"] = new JObject { ["name"] = "b.hmod", ["url"] = "https://github.com/horizon-rust/horizon-mods/releases/download/p2/b.hmod", ["size"] = 1, ["sha256"] = new string('2', 64) } }) },
                    new JObject { ["id"] = "gone", ["kind"] = "mod", ["name"] = "Gone", ["versions"] = new JArray(new JObject { ["version"] = "1.0.0", ["game"] = "26.3", ["api"] = "0.2", ["file"] = new JObject { ["name"] = "g.hmod", ["url"] = "https://github.com/horizon-rust/horizon-mods/releases/download/g/g.hmod", ["size"] = 1, ["sha256"] = new string('3', 64) } }) },
                    new JObject { ["id"] = "future_cap", ["kind"] = "mod", ["name"] = "Future Cap", ["versions"] = new JArray(new JObject { ["version"] = "1.0.0", ["game"] = "26.3", ["api"] = "0.2", ["capabilities"] = new JArray("registries", "net"), ["file"] = new JObject { ["name"] = "c.hmod", ["url"] = "https://github.com/horizon-rust/horizon-mods/releases/download/c/c.hmod", ["size"] = 1, ["sha256"] = new string('4', 64) } }) }
                ),
                ["revoked"] = new JArray(new JObject { ["id"] = "gone", ["reason"] = "Taken down" }, new JObject { ["id"] = "partial_demo", ["sha256"] = revSha, ["reason"] = "Bad version" })
            };
            var projects = Items(parseCatalog.Invoke(null, new object[] { index.ToString(), null })).ToList();
            check(projects.Count == 3 && projects.Any(p => Text(p, "Id") == "native_demo") && projects.All(p => Text(p, "Kind") != "shader"), "Horizon Mod catalog keeps content and native mods from Horizon only");
            var partial = projects.Single(p => Text(p, "Id") == "partial_demo");
            check(Items(Get(partial, "Versions")).Count() == 1 && Text(Items(Get(partial, "Versions")).Single(), "Version") == "1.0.1", "Horizon Mod catalog removes revoked hashes but keeps Browsable replacements");
            check(!projects.Any(p => Text(p, "Id") == "future_cap") && Text(projects.Single(p => Text(p, "Id") == "demo"), "PageUrl") == "https://playhorizon.dev/mods/demo",
                  "Horizon Mod catalog skips unsupported capabilities and keeps the official project page");
            var demo = projects.Single(p => Text(p, "Id") == "demo");
            var demoVersion = Items(Get(demo, "Versions")).Single();
            var nativeProject = projects.Single(p => Text(p, "Id") == "native_demo");
            var nativeVersion = Items(Get(nativeProject, "Versions")).Single();

            var gameDir = Text(store, "GameDir");
            Directory.CreateDirectory(Path.Combine(gameDir, "horizon-mods"));
            WriteFile(gameDir, "horizon-mods.txt", Encoding.UTF8.GetBytes("mod.keep:false\nmod.demo:false\n"));
            WriteFile(gameDir, "mod-browser.json", Encoding.UTF8.GetBytes("{\"entries\":[{\"source\":\"modrinth\",\"project\":\"keep\",\"file\":\"mods/keep.jar\"}]}"));
            var modCache = Path.Combine(Text(store, "CacheDir"), "downloads", modSha + ".hmod");
            WriteFile(Path.GetDirectoryName(modCache), Path.GetFileName(modCache), modFile);
            var installMod = storeType.GetMethod("InstallMod", F);
            var installedMod = installMod.Invoke(store, new object[] { demo, demoVersion, null });
            var targetMod = Path.Combine(gameDir, "horizon-mods", "demo.hmod");
            check(File.Exists(targetMod) && File.ReadAllBytes(targetMod).SequenceEqual(modFile) && Text(installedMod, "Version") == "1.0.0", "Horizon content Mod installs as an intact .hmod in the isolated game folder");
            var enabled = File.ReadAllText(Path.Combine(gameDir, "horizon-mods.txt"));
            check(enabled.Contains("mod.demo:true") && !enabled.Contains("mod.demo:false") && enabled.Contains("mod.keep:false"), "Horizon Mod install enables only its own mod.<id> line");
            var browser = JObject.Parse(File.ReadAllText(Path.Combine(gameDir, "mod-browser.json")));
            var entries = (JArray)browser["entries"];
            check(entries.Count == 2 && entries.Any(e => (string)e["source"] == "modrinth" && (string)e["project"] == "keep") &&
                  entries.Any(e => (string)e["source"] == "horizon" && (string)e["project"] == "demo" && (string)e["file"] == "horizon-mods/demo.hmod" && (string)e["checksum"] == "SHA-256:" + modSha && (string)e["page"] == "https://playhorizon.dev/mods/demo"),
                  "Horizon Mod install records the official browser entry without disturbing existing records");
            var isInstalled = storeType.GetMethod("IsModInstalled", F);
            check((bool)isInstalled.Invoke(store, new object[] { "demo", "1.0.0", modSha }) && !(bool)isInstalled.Invoke(store, new object[] { "demo", "9.9.9", modSha }), "Horizon Mod installed state is tracked by id, version and digest");
            var nativeRejected = false;
            try { installMod.Invoke(store, new object[] { nativeProject, nativeVersion, null }); }
            catch (TargetInvocationException ex) { nativeRejected = ex.InnerException is NotSupportedException; }
            check(nativeRejected && !File.Exists(Path.Combine(gameDir, "horizon-native-mods", "native_demo.hmod")), "Horizon native Mods are browsable but refused without the Rust build toolchain");

            var badManifest = Zip(Tuple.Create("horizon-mod.toml", "id = \"wrong\"\nversion = \"2.0.0\"\napi = \"0.2\"\ncapabilities = [\"registries\"]\n"));
            var badManifestSha = Hex(badManifest, "SHA256");
            var badManifestEntry = new JObject { ["version"] = "2.0.0", ["api"] = "0.2", ["game"] = "26.3", ["capabilities"] = new JArray("registries"), ["file"] = new JObject { ["name"] = "bad.hmod", ["url"] = "https://github.com/horizon-rust/horizon-mods/releases/download/demo-2.0.0/bad.hmod", ["size"] = badManifest.LongLength, ["sha256"] = badManifestSha } };
            ProjectModVersion(demo, badManifestEntry, asm);
            var badVersion = Items(Get(demo, "Versions")).First(v => Text(v, "Version") == "2.0.0");
            var badCache = Path.Combine(Text(store, "CacheDir"), "downloads", badManifestSha + ".hmod");
            WriteFile(Path.GetDirectoryName(badCache), Path.GetFileName(badCache), badManifest);
            var manifestRejected = false;
            try { installMod.Invoke(store, new object[] { demo, badVersion, null }); }
            catch (TargetInvocationException ex) { manifestRejected = ex.InnerException is InvalidDataException; }
            check(manifestRejected && File.ReadAllBytes(targetMod).SequenceEqual(modFile), "Horizon Mod install rejects a package whose manifest id does not match the registry");

            // UI integration: resources navigation gets Horizon after Lunar and Horizion Mod after the original Mod tab.
            var sidebar = (System.Windows.FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageDownloadLeft"));
            var itemInstall = (System.Windows.FrameworkElement)sidebar.FindName("ItemInstall");
            var itemLunar = (System.Windows.FrameworkElement)sidebar.FindName("ItemLunar");
            var itemHorizon = (System.Windows.FrameworkElement)sidebar.FindName("ItemHorizon");
            var itemMod = (System.Windows.FrameworkElement)sidebar.FindName("ItemMod");
            var itemHorizonMod = (System.Windows.FrameworkElement)sidebar.FindName("ItemHorizonMod");
            check(itemHorizon != null && itemHorizonMod != null && PropText(itemHorizon, "Title") == "Horizon" && PropText(itemHorizonMod, "Title") == "Horizion Mod",
                  "Resources navigation adds Horizon and Horizion Mod entries");
            var menu = (System.Windows.Controls.Panel)itemHorizon.Parent;
            check(menu.Children.IndexOf(itemLunar) == menu.Children.IndexOf(itemInstall) + 1 && menu.Children.IndexOf(itemHorizon) == menu.Children.IndexOf(itemLunar) + 1 &&
                  menu.Children.IndexOf(itemHorizonMod) == menu.Children.IndexOf(itemMod) + 1, "Horizon sits under vanilla and Horizion Mod sits beside the original Mod entry");
            var resourceNavItem = sidebar.GetType().GetMethod("ResourceNavItem", F);
            var subType = asm.GetType("PCL.FormMain+PageSubType");
            var horizonSub = Enum.Parse(subType, "DownloadHorizon");
            var horizonModSub = Enum.Parse(subType, "DownloadHorizonMod");
            check(ReferenceEquals(resourceNavItem.Invoke(sidebar, new[] { horizonSub }), itemHorizon) && ReferenceEquals(resourceNavItem.Invoke(sidebar, new[] { horizonModSub }), itemHorizonMod),
                  "Horizon navigation items keep unique existing page-subtype values");
            var pageGet = sidebar.GetType().GetMethod("PageGet", F);
            var horizonPage = pageGet.Invoke(sidebar, new[] { horizonSub });
            var horizonModPage = pageGet.Invoke(sidebar, new[] { horizonModSub });
            check(horizonPage != null && horizonPage.GetType().Name == "PageDownloadInstall" && (bool)horizonPage.GetType().GetField("_HorizonMode", F).GetValue(horizonPage),
                  "Horizon resource tab reuses the original vanilla install page in Horizon mode");
            check(horizonModPage != null && horizonModPage.GetType().Name == "PageDownloadHorizonMod" &&
                  ((System.Windows.FrameworkElement)horizonModPage).FindName("TextSearchName") != null && ((System.Windows.FrameworkElement)horizonModPage).FindName("ComboSearchTag") != null && ((System.Windows.FrameworkElement)horizonModPage).FindName("PanDetailVersions") != null,
                  "Horizon Mod resource tab exposes search, category filter, results and version detail controls");

            var translate = asm.GetType("PCL.LauncherPresentation").GetMethod("Translate", F);
            check((string)translate.Invoke(null, new object[] { "搜索 Horizion Mod", "en-US" }) == "Search Horizion Mod" &&
                  ((string)translate.Invoke(null, new object[] { "尚未安装 Horizon 版本。请先在资源页的 Horizon 页面下载。", "en-US" })).Contains("No Horizon versions"),
                  "Horizon UI has English catalog entries");
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(root), true); } catch { }
        }

        if (network)
        {
            var liveRoot = Path.Combine(Path.GetTempPath(), "jimmcl-horizon-live-" + Guid.NewGuid().ToString("N"), ".horizionminecraft");
            try
            {
                var live = NewStore(storeType, liveRoot);
                var liveReleases = Items(storeType.GetMethod("FetchReleases", F).Invoke(live, new object[] { true })).ToList();
                check(liveReleases.Count > 0 && liveReleases.All(r => !string.IsNullOrWhiteSpace(Text(r, "Tag")) && Text(r, "MinecraftVersion") == "26.3" && (long)Get(r, "Size") > 0 && Text(r, "Sha256").Length == 64),
                      "live Horizon release catalog returns pinned Windows x64 game builds");
                check(liveReleases.Any(r => Text(r, "Tag").StartsWith("nightly-") && Text(r, "DownloadUrl").StartsWith("https://dl.playhorizon.dev/")), "live Horizon catalog includes a nightly download");
                var liveMods = Items(storeType.GetMethod("FetchModCatalog", F).Invoke(live, new object[] { true })).ToList();
                check(liveMods.Count > 50 && liveMods.All(p => Text(p, "Kind") == "mod" || Text(p, "Kind") == "native-mod") && liveMods.Any(p => Text(p, "Id") == "zoom"),
                      "live Horizon registry index verifies size and SHA-256 and parses Mod entries");
                check(liveMods.Any(p => Text(p, "Id") == "zoom" && Items(Get(p, "Versions")).All(v => Text(v, "Game") == "26.3")) && liveMods.All(p => Text(p, "PageUrl").StartsWith("https://playhorizon.dev/mods/")),
                      "live Horizon registry entries keep 26.3 versions and official project links");
                check(File.Exists(Path.Combine(Text(live, "CacheDir"), "horizon-releases.json")) && File.Exists(Path.Combine(Text(live, "CacheDir"), "horizon-mods-index.json")),
                      "live Horizon lists are cached only inside .horizionminecraft/cache");
            }
            finally { try { Directory.Delete(Path.GetDirectoryName(liveRoot), true); } catch { } }
        }

        if (integration)
        {
            var integrationRoot = Path.Combine(Path.GetTempPath(), "jimmcl-horizon-integration-" + Guid.NewGuid().ToString("N"), ".horizionminecraft");
            try
            {
                var live = NewStore(storeType, integrationRoot);
                var liveReleases = Items(storeType.GetMethod("FetchReleases", F).Invoke(live, new object[] { true })).ToList();
                var targetRelease = liveReleases.First(r => !(bool)Get(r, "IsLegacy"));
                var installed = storeType.GetMethod("InstallRelease", F).Invoke(live, new object[] { targetRelease, "Horizon integration", null });
                check(File.Exists(Path.Combine(Text(installed, "VersionDir"), "horizon-client.exe")) && File.Exists(Path.Combine(Text(installed, "VersionDir"), "horizon-prepare.exe")),
                      "integration: real Horizon nightly archive downloads, verifies its SHA-256 and installs in isolation");
                var prepare = storeType.GetMethod("PrepareResources", F);
                var overrideBase = forceFallback ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft") : null;
                var resources = (string)prepare.Invoke(live, new object[] { installed, overrideBase, null, null, forceFallback });
                check(Directory.Exists(resources) && File.Exists(Path.Combine(resources, "horizon-resources.json")) && Directory.GetFiles(resources, "*", SearchOption.AllDirectories).Length > 1000,
                      "integration: horizon-prepare creates complete game resources from the local Minecraft 26.3 files");
                var launch = storeType.GetMethod("Launch", F);
                var plan = launch.Invoke(live, new object[] { installed, null, null, "Integration Tester", false });
                check(Text(plan, "WorkingDirectory") == Text(live, "GameDir") && Text(plan, "Arguments").Contains("--resources") && Text(plan, "Arguments").Contains(Text(live, "GameDir")) &&
                      !Text(plan, "Arguments").Contains("--session"), "integration: prepared Horizon build produces a direct isolated launch plan without starting the GUI");
            }
            finally { DeleteTree(Path.GetDirectoryName(integrationRoot)); }
        }
    }

    static void ProjectModVersion(object project, JObject versionJson, Assembly asm)
    {
        var versions = (IList)Get(project, "Versions");
        var versionType = versions.GetType().GetGenericArguments()[0];
        var fileField = versionType.GetField("File", F);
        var value = Activator.CreateInstance(versionType);
        var file = Activator.CreateInstance(fileField.FieldType);
        foreach (var pair in versionJson.Properties())
        {
            if (pair.Name == "file") continue;
            var field = versionType.GetField(pair.Name == "capabilities" ? "Capabilities" : Char.ToUpperInvariant(pair.Name[0]) + pair.Name.Substring(1), F);
            if (field == null) continue;
            if (pair.Name == "capabilities") { foreach (var cap in (JArray)pair.Value) ((IList)field.GetValue(value)).Add((string)cap); }
            else field.SetValue(value, pair.Value.ToObject(field.FieldType));
        }
        var fileJson = (JObject)versionJson["file"];
        Set(file, "Name", (string)fileJson["name"]); Set(file, "DownloadUrl", (string)fileJson["url"]); Set(file, "Sha256", (string)fileJson["sha256"]); Set(file, "Size", (long)fileJson["size"]);
        fileField.SetValue(value, file);
        versions.Add(value);
    }
}
