using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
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

            // Older nightlies can retain only sdk.json after the Windows binary is retired.
            var retiredTag = "nightly-2026-11-22-f1bb66f";
            var retiredZip = Encoding.UTF8.GetBytes("cached archive");
            var retiredHash = Hex(retiredZip, "SHA256").ToLowerInvariant();
            var sumsBytes = Encoding.UTF8.GetBytes(retiredHash + "  horizon-windows-x64.zip\n");
            var history = (JObject)releaseJson.DeepClone();
            ((JArray)history["tags"]).Add(new JObject {
                ["tag"] = retiredTag, ["minecraft"] = "26.3", ["sums"] = Hex(sumsBytes, "SHA256"),
                ["files"] = new JArray(new JObject { ["name"] = "sdk.json" })
            });
            Func<object> retired = () => Items(storeType.GetMethod("ResolveCatalog", F).Invoke(store, new object[] { history })).Last();
            var historicalBuild = retired();
            var canInstall = releaseType.GetProperty("CanInstall", F);
            check(Text(historicalBuild, "Tag") == retiredTag && !(bool)canInstall.GetValue(historicalBuild) && Get(historicalBuild, "DownloadUrl") == null,
                  "SDK-only Horizon nightlies stay visible without a fake game download");
            var cacheDownloads = Path.Combine(root, "cache", "downloads");
            WriteFile(cacheDownloads, retiredTag + "-SHA256SUMS", sumsBytes);
            var cachedArchive = WriteFile(cacheDownloads, retiredTag + "-" + retiredHash.Substring(0, 12) + ".zip", retiredZip);
            check((bool)canInstall.GetValue(retired()), "A verified old Horizon ZIP is installable from cache");
            File.WriteAllBytes(cachedArchive, Encoding.UTF8.GetBytes("damaged archive"));
            check(!(bool)canInstall.GetValue(retired()), "Horizon history rejects a corrupted cached ZIP");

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
            Set(release, "MinecraftVersion", "test-other");
            bool mismatch = false;
            try { installRelease.Invoke(store, new object[] { release, null, null }); }
            catch (TargetInvocationException ex) { mismatch = ex.InnerException is InvalidDataException; }
            check(mismatch && !Directory.Exists(Path.Combine(root, "versions", tag)), "Horizon rejects a mismatched game lock before installation");
            Set(release, "MinecraftVersion", "26.3");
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

            // Managed Java runtime paths accept normal manifest entries and reject traversal or invalid Windows names.
            var runtimeFilePath = storeType.GetMethod("RuntimeFilePath", F);
            var runtimeFixture = Path.Combine(Path.GetTempPath(), "jimmcl-java-fixture");
            check((string)runtimeFilePath.Invoke(null, new object[] { runtimeFixture, "bin/java.exe" }) == Path.Combine(runtimeFixture, "bin", "java.exe"),
                  "Horizon managed Java runtime resolves manifest file paths under its isolated runtime folder");
            var runtimeTraversalRejected = false;
            try { runtimeFilePath.Invoke(null, new object[] { runtimeFixture, "../outside.exe" }); }
            catch (TargetInvocationException ex) { runtimeTraversalRejected = ex.InnerException is InvalidDataException; }
            check(runtimeTraversalRejected, "Horizon managed Java runtime rejects path traversal in Mojang manifests");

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

            var gameDir = Text(installed, "GameDir");
            Directory.CreateDirectory(Path.Combine(gameDir, "horizon-mods"));
            WriteFile(gameDir, "horizon-mods.txt", Encoding.UTF8.GetBytes("mod.keep:false\nmod.demo:false\n"));
            WriteFile(gameDir, "mod-browser.json", Encoding.UTF8.GetBytes("{\"entries\":[{\"source\":\"modrinth\",\"project\":\"keep\",\"file\":\"mods/keep.jar\"}]}"));
            var modCache = Path.Combine(Text(store, "CacheDir"), "downloads", modSha + ".hmod");
            WriteFile(Path.GetDirectoryName(modCache), Path.GetFileName(modCache), modFile);
            var installMod = storeType.GetMethod("InstallMod", F);
            var installedMod = installMod.Invoke(store, new object[] { demo, demoVersion, null, gameDir });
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
            check((bool)isInstalled.Invoke(store, new object[] { "demo", "1.0.0", modSha, gameDir }) && !(bool)isInstalled.Invoke(store, new object[] { "demo", "9.9.9", modSha, gameDir }), "Horizon Mod installed state is tracked by id, version and digest");
            var nativeRejected = false;
            try { installMod.Invoke(store, new object[] { nativeProject, nativeVersion, null, gameDir }); }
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
            try { installMod.Invoke(store, new object[] { demo, badVersion, null, gameDir }); }
            catch (TargetInvocationException ex) { manifestRejected = ex.InnerException is InvalidDataException; }
            check(manifestRejected && File.ReadAllBytes(targetMod).SequenceEqual(modFile), "Horizon Mod install rejects a package whose manifest id does not match the registry");
            var isModEnabled = storeType.GetMethod("IsModEnabled", F);
            var setModEnabled = storeType.GetMethod("SetModEnabled", F);
            check((bool)isModEnabled.Invoke(store, new object[] { "demo", gameDir }), "Horizon Mod manager reads installed Mods as enabled");
            setModEnabled.Invoke(store, new object[] { "demo", false, gameDir });
            check(!(bool)isModEnabled.Invoke(store, new object[] { "demo", gameDir }) && File.ReadAllText(Path.Combine(gameDir, "horizon-mods.txt")).Contains("mod.demo:false") &&
                  !File.ReadAllText(Path.Combine(gameDir, "horizon-mods.txt")).Contains("mod.demo:true"),
                  "Horizon Mod manager disables a content Mod through horizon-mods.txt");
            setModEnabled.Invoke(store, new object[] { "demo", true, gameDir });
            check((bool)isModEnabled.Invoke(store, new object[] { "demo", gameDir }), "Horizon Mod manager re-enables a content Mod");

            // The version picker persists the Horizon selection through JimmCL's registered settings.
            var settingsType = asm.GetType("PCL.Settings");
            var settingsEntries = (IDictionary)settingsType.GetField("Entries", F).GetValue(null);
            check(settingsEntries.Contains("SystemJimmHorizonVersion"), "Horizon selection is registered in JimmCL settings");
            var setSetting = settingsType.GetMethods(F).First(m => m.Name == "Set" && !m.IsGenericMethod && m.GetParameters().Length == 3);
            var getSetting = settingsType.GetMethods(F).First(m => m.Name == "Get" && m.IsGenericMethod && m.GetParameters().Length == 2).MakeGenericMethod(typeof(string));
            setSetting.Invoke(null, new object[] { "SystemJimmHorizonVersion", "nightly-test", null });
            check((string)getSetting.Invoke(null, new object[] { "SystemJimmHorizonVersion", null }) == "nightly-test", "Horizon selection can be saved without a KeyNotFoundException");
            setSetting.Invoke(null, new object[] { "SystemJimmHorizonVersion", "", null });
            var integrationType = asm.GetType("PCL.HorizonIntegration");
            var selectBuild = integrationType.GetMethod("SelectBuild", F);
            var selectionFailed = false;
            var basePath = (string)AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "MeloongCore").GetType("MeloongCore.Paths").GetProperty("Base").GetValue(null, null);
            var defaultRoot = Path.Combine(basePath, ".horizionminecraft");
            try { if (Directory.Exists(defaultRoot)) Directory.Delete(defaultRoot, true); } catch { }
            var defaultVersion = Path.Combine(defaultRoot, "versions", "nightly-select-test");
            WriteFile(defaultVersion, "horizon-client.exe", new byte[] { 1 });
            WriteFile(defaultVersion, "horizon-prepare.exe", new byte[] { 1 });
            WriteFile(defaultVersion, "research-lock.json", Encoding.UTF8.GetBytes("{\"minecraft\":{\"version\":\"26.3\"}}"));
            var rawGetSetting = settingsType.GetMethods(F).First(m => m.Name == "Get" && !m.IsGenericMethod && m.GetParameters().Length == 2);
            var oldLoginType = rawGetSetting.Invoke(null, new object[] { "LoginType", null });
            setSetting.Invoke(null, new object[] { "LoginType", 0, null });
            try
            {
                selectBuild.Invoke(null, new object[] { "nightly-select-test" });
                var chosen = integrationType.GetMethod("SelectedBuild", F).Invoke(null, null);
                check(chosen != null && Text(chosen, "Tag") == "nightly-select-test" && (string)getSetting.Invoke(null, new object[] { "SystemJimmHorizonVersion", null }) == "nightly-select-test",
                      "selecting an installed Horizon build persists its string tag without InvalidCastException");
                var versionListType = asm.GetType("PCL.HorizonVersionList");
                var versionList = Activator.CreateInstance(versionListType);
                versionListType.GetMethod("ReloadBuilds", F).Invoke(versionList, null);
                var listRows = (System.Windows.Controls.StackPanel)versionListType.GetField("Rows", F).GetValue(versionList);
                var rowButtons = listRows.Children.Count == 1 ? listRows.Children[0].GetType().GetProperty("Buttons", F).GetValue(listRows.Children[0]) : null;
                check(rowButtons != null && ((IEnumerable)rowButtons).Cast<object>().Count() == 2,
                      "Horizon version-picker rows expose favorite and delete buttons");
                var hiddenManageType = asm.GetType("PCL.PageHorizonManage");
                var hiddenManagePage = (FrameworkElement)Activator.CreateInstance(hiddenManageType, new[] { chosen });
                var overviewPanel = (StackPanel)hiddenManageType.GetField("OverviewPanel", F).GetValue(hiddenManagePage);
                var translateCard = asm.GetType("PCL.PageDownloadSkin").GetMethod("L", F);
                var removedTitles = new[] { "正版登录", "文件位置" }.Select(title => (string)translateCard.Invoke(null, new object[] { title })).ToArray();
                var overviewTitles = overviewPanel.Children.Cast<object>().Select(card => card.GetType().GetProperty("Title", F)?.GetValue(card, null) as string).Where(title => title != null).ToArray();
                check(!overviewTitles.Any(title => removedTitles.Contains(title)), "Horizon overview removes the unused sign-in and file-location cards");
                var expectedOverviewTitles = new[] { "", "个性化", "快捷方式", "高级管理" }
                    .Select(title => (string)translateCard.Invoke(null, new object[] { title }));
                check(overviewTitles.SequenceEqual(expectedOverviewTitles),
                    "Horizon overview uses the original version header, personalization, shortcuts and advanced management sections");
                var overviewPreview = Environment.GetEnvironmentVariable("JIMMCL_HORIZON_OVERVIEW_PREVIEW");
                if (!string.IsNullOrEmpty(overviewPreview))
                {
                    var width = 700;
                    var height = 440;
                    foreach (FrameworkElement card in overviewPanel.Children)
                        card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                    var surface = new Border {
                        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(222, 228, 244)),
                        Child = hiddenManagePage
                    };
                    surface.Measure(new Size(width, height));
                    surface.Arrange(new Rect(0, 0, width, height));
                    surface.UpdateLayout();
                    var image = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96,
                        System.Windows.Media.PixelFormats.Pbgra32);
                    image.Render(surface);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                    using (var stream = File.Create(overviewPreview)) encoder.Save(stream);
                    return;
                }
                var launchPageType = asm.GetType("PCL.PageLaunchLeft");
                var launchPage = (FrameworkElement)Activator.CreateInstance(launchPageType);
                var optionsField = asm.GetType("PCL.ModLaunch").GetField("CurrentLaunchOptions", F);
                var oldOptions = optionsField.GetValue(null);
                try
                {
                    var launchOptionsType = asm.GetType("PCL.ModLaunch").GetNestedType("McLaunchOptions", BindingFlags.Public) ??
                                            asm.GetTypes().First(t => t.Name == "McLaunchOptions");
                    optionsField.SetValue(null, Activator.CreateInstance(launchOptionsType));
                    launchPageType.GetMethod("PageChangeToLaunching", F).Invoke(launchPage, null);
                    check(((TextBlock)launchPage.FindName("LabLaunchingName")).Text == "Horizon · nightly-select-test" &&
                          ((TextBlock)launchPage.FindName("LabLaunchingMethod")).Text == (string)asm.GetType("PCL.PageDownloadSkin").GetMethod("L", F).Invoke(null, new object[] { "Horizon 正版登录" }) &&
                          ((FrameworkElement)launchPage.FindName("PanLaunching")).Visibility == Visibility.Visible,
                          "Horizon launch uses the native launching page with its own name and Microsoft sign-in");
                    var trimmedLaunchLabels = new[] { "LabLaunchingName", "LabLaunchingStage", "LabLaunchingMethod", "LabLaunchingProgress", "LabLaunchingDownload" }
                        .Select(name => (TextBlock)launchPage.FindName(name)).ToArray();
                    var launchInfo = (Grid)launchPage.FindName("PanLaunchingInfo");
                    check(trimmedLaunchLabels.All(label => label.TextTrimming == TextTrimming.CharacterEllipsis) && launchInfo.Margin.Left == 30 && launchInfo.Margin.Right == 30,
                          "long Horizon launch names and current steps use character ellipsis instead of overflowing the panel");
                }
                finally { optionsField.SetValue(null, oldOptions); }
                // Complete the real Horizon launch loader without starting the game GUI: cmd.exe
                // stands in for horizon-prepare/horizon-client and exits successfully after launch.
                var CommandInterpreter = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                File.Copy(CommandInterpreter, Path.Combine(defaultVersion, "horizon-client.exe"), true);
                File.Copy(CommandInterpreter, Path.Combine(defaultVersion, "horizon-prepare.exe"), true);
                var queue = asm.GetType("PCL.ModMain").GetField("WaitingMyMsgBox", F).GetValue(null);
                var before = Items(queue).Count();
                launchPageType.GetMethod("LaunchHorizonBuild", F).Invoke(launchPage, new object[] { chosen });
                var notice = Items(queue).Skip(before).Single();
                var compliance = asm.GetType("PCL.JimmCompliance");
                var translateNotice = asm.GetType("PCL.LauncherPresentation").GetMethod("Translate", F);
                var language = (string)asm.GetType("PCL.LauncherPresentation").GetMethod("CurrentLanguage", F).Invoke(null, null);
                string NoticeText(string key) => (string)translateNotice.Invoke(null, new object[] { compliance.GetField(key, F).GetRawConstantValue(), language });
                check(Text(notice, "Text") == NoticeText("OfflineLaunchBlockedMessage") && Text(notice, "Title") == NoticeText("OfflineLaunchBlockedTitle") &&
                      !(bool)integrationType.GetProperty("LaunchBusy", F).GetValue(null, null) &&
                      launchPageType.GetField("HorizonLaunchLoader", F).GetValue(launchPage) == null,
                      "Offline Horizon launch queues the compliance notice before creating a launch task");
                setSetting.Invoke(null, new object[] { "LoginType", 2, null });
                before = Items(queue).Count();
                launchPageType.GetMethod("LaunchHorizonBuild", F).Invoke(launchPage, new object[] { chosen });
                var thirdPartyNotice = Items(queue).Skip(before).Single();
                check(Text(thirdPartyNotice, "Title") == (string)translateNotice.Invoke(null, new object[] { "Rust 版不支持离线启动", language }) &&
                      !(bool)integrationType.GetProperty("LaunchBusy", F).GetValue(null, null) &&
                      launchPageType.GetField("HorizonLaunchLoader", F).GetValue(launchPage) == null,
                      "Non-Microsoft third-party Horizon launches keep the edition restriction");
                // Fully exercise the Microsoft-account path using a cached, unexpired fake session.
                var loginKeys = new[] { "LoginType", "CacheMsV2Access", "CacheMsV2OAuthRefresh", "CacheMsV2Uuid", "CacheMsV2Name", "CacheMsV2ProfileJson", "CacheMsV2Expires" };
                var oldLoginValues = loginKeys.ToDictionary(k => k, k => rawGetSetting.Invoke(null, new object[] { k, null }));
                var mcLoginLoader = asm.GetType("PCL.ModLaunch").GetField("McLoginLoader", F).GetValue(null);
                var mcLoginLoaderStateProperty = mcLoginLoader.GetType().GetProperty("State", F);
                var oldMcLoginState = mcLoginLoaderStateProperty.GetValue(mcLoginLoader, null);
                var mcLoginLoaderOutputField = mcLoginLoader.GetType().GetField("Output", F);
                var oldMcLoginOutput = mcLoginLoaderOutputField.GetValue(mcLoginLoader);
                var loginOptionField = asm.GetType("PCL.ModLaunch").GetField("CurrentLaunchOptions", F);
                var oldOnlineOptions = loginOptionField.GetValue(null);
                try
                {
                    setSetting.Invoke(null, new object[] { "LoginType", 5, null });
                    setSetting.Invoke(null, new object[] { "CacheMsV2OAuthRefresh", "fake-refresh-token", null });
                    setSetting.Invoke(null, new object[] { "CacheMsV2Access", "fake-access-token", null });
                    setSetting.Invoke(null, new object[] { "CacheMsV2Uuid", "069a79f444e94726a5befca90e38aaf5", null });
                    setSetting.Invoke(null, new object[] { "CacheMsV2Name", "FakeMSUser", null });
                    setSetting.Invoke(null, new object[] { "CacheMsV2ProfileJson", "{}", null });
                    setSetting.Invoke(null, new object[] { "CacheMsV2Expires", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(), null });
                    var onlineOptionsType = asm.GetType("PCL.ModLaunch").GetNestedType("McLaunchOptions", BindingFlags.Public) ?? asm.GetTypes().First(t => t.Name == "McLaunchOptions");
                    loginOptionField.SetValue(null, Activator.CreateInstance(onlineOptionsType));
                    using (var onlineHost = new IsolatedMainHost(asm))
                    {
                        try
                        {
                            var onlineLeft = (FrameworkElement)asm.GetType("PCL.ModMain").GetField("FrmLaunchLeft", F).GetValue(null);
                            var onlineCurrentField = onlineLeft.GetType().GetField("PageCurrent", F);
                            onlineCurrentField.SetValue(onlineLeft, Enum.Parse(onlineCurrentField.FieldType, "Ms"));
                            onlineLeft.GetType().GetMethod("PageChangeToLaunching", F).Invoke(onlineLeft, null);
                            check(((TextBlock)onlineLeft.FindName("LabLaunchingMethod")).Text == (string)asm.GetType("PCL.PageDownloadSkin").GetMethod("L", F).Invoke(null, new object[] { "Horizon 正版登录" }),
                                  "Horizon launching page identifies the Microsoft account launch mode");
                            onlineLeft.GetType().GetMethod("LaunchHorizonBuild", F).Invoke(onlineLeft, new object[] { chosen });
                            Action pumpOnline = () =>
                            {
                                var frame = new DispatcherFrame();
                                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                                Dispatcher.PushFrame(frame);
                            };
                            var onlineUntil = DateTime.UtcNow.AddSeconds(40);
                            var onlineBusy = integrationType.GetProperty("LaunchBusy", F);
                            while ((bool)onlineBusy.GetValue(null, null) && DateTime.UtcNow < onlineUntil) { pumpOnline(); Thread.Sleep(30); }
                            for (var settle = 0; settle < 12; settle++) { pumpOnline(); Thread.Sleep(30); }
                            var onlineLoader = onlineLeft.GetType().GetField("HorizonLaunchLoader", F).GetValue(onlineLeft);
                            var onlineSession = onlineLeft.GetType().GetField("HorizonLaunchSession", F).GetValue(onlineLeft);
                            var onlinePlan = onlineLeft.GetType().GetField("HorizonLaunchPlan", F).GetValue(onlineLeft);
                            check(!(bool)onlineBusy.GetValue(null, null) &&
                                  onlineLoader.GetType().GetProperty("State").GetValue(onlineLoader, null).ToString() == "Finished" &&
                                  onlineSession != null && Text(onlineSession, "Name") == "FakeMSUser" && Text(onlineSession, "AccessToken") == "fake-access-token" &&
                                  onlinePlan != null && Text(onlinePlan, "Arguments").Contains("--session-stdin") && !Text(onlinePlan, "Arguments").Contains("fake-access-token"),
                                  "Horizon online launch refreshes the cached Microsoft account and passes its session over stdin");
                        }
                        finally
                        {
                            try
                            {
                                var launchedOnline = asm.GetType("PCL.ModLaunch").GetField("McLaunchProcess", F).GetValue(null) as Process;
                                if (launchedOnline != null && !launchedOnline.HasExited) launchedOnline.Kill();
                            }
                            catch { }
                        }
                    }
                }
                finally
                {
                    try { loginOptionField.SetValue(null, oldOnlineOptions); } catch { }
                    foreach (var pair in oldLoginValues) { try { setSetting.Invoke(null, new object[] { pair.Key, pair.Value, null }); } catch { } }
                    try { mcLoginLoaderStateProperty.SetValue(mcLoginLoader, oldMcLoginState, null); } catch { }
                    try { mcLoginLoaderOutputField.SetValue(mcLoginLoader, oldMcLoginOutput); } catch { }
                }
                // Exercise the full Horizon settings page with a real legacy Mod registry and cached icon.
                var defaultGame = Path.Combine(defaultRoot, "game");
                WriteFile(defaultGame, "horizon-mods/fps_overlay.hmod", new byte[] { 1, 2, 3 });
                WriteFile(defaultRoot, "installed-mods.json", Encoding.UTF8.GetBytes("{\"mods\":{\"fps_overlay\":{\"name\":\"FPS Counter\",\"version\":\"3.0.2\",\"sha256\":\"098e7f2f7392d593bada2668be95ee1101d7c070dbf2632d520d7bca8b66f72f\",\"file\":\"horizon-mods/fps_overlay.hmod\",\"installedAtUtcTicks\":\"639332334450704157\"}}}"));
                WriteFile(defaultGame, "horizon-mods.txt", Encoding.UTF8.GetBytes("mod.fps_overlay:true\n"));
                WriteFile(defaultRoot, "cache/icons/fps_overlay.png", Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
                hiddenManageType.GetMethod("ShowMods", F).Invoke(hiddenManagePage, null);
                var migratedRegistry = Path.Combine(defaultGame, "installed-mods.json");
                check(File.Exists(migratedRegistry) && !File.Exists(Path.Combine(defaultRoot, "installed-mods.json")),
                      "legacy Horizon Mod registry migrates into the instance game folder without losing entries");
                var managedRows = (IDictionary)hiddenManageType.GetField("ModRows", F).GetValue(hiddenManagePage);
                check(managedRows.Count == 1 && managedRows.Contains("fps_overlay"), "Horizon Mod management lists Mods from the instance game folder");
                var firstRow = managedRows["fps_overlay"];
                var firstLogo = (string)firstRow.GetType().GetProperty("Logo", F).GetValue(firstRow);
                check(!string.IsNullOrEmpty(firstLogo) && firstLogo.EndsWith(".png", StringComparison.OrdinalIgnoreCase),
                      "Horizon Mod management automatically resolves a cached Mod icon");
                firstRow.GetType().GetProperty("Checked", F).SetValue(firstRow, true);
                var selectBar = (FrameworkElement)hiddenManageType.GetField("ModSelectBar", F).GetValue(hiddenManagePage);
                var selectLabel = (TextBlock)hiddenManageType.GetField("LabModSelect", F).GetValue(hiddenManagePage);
                check(selectBar.Visibility == Visibility.Visible && selectLabel.Text.Contains("1"),
                      "selecting Horizon Mods opens the floating multi-selection actions");
                hiddenManageType.GetMethod("ClearModSelection", F).Invoke(hiddenManagePage, null);
                check(selectBar.Visibility == Visibility.Collapsed, "clearing Mod selection hides the floating actions");
                var detailType = asm.GetType("PCL.PageHorizonModDetail");
                var detailPage = (FrameworkElement)Activator.CreateInstance(detailType, new[] { demo });
                var detailRows = (System.Windows.Controls.Panel)detailPage.FindName("PanDetailVersions");
                check(detailRows != null && detailRows.Children.Count > 0 && ((TextBlock)detailPage.FindName("LabDetailTitle")).Text == "Demo Mod" &&
                      Enum.GetNames(asm.GetType("PCL.FormMain").GetNestedType("PageType")).Contains("HorizonModDetail"),
                      "Horizon Mod detail is a native subpage with version installation buttons and its own back animation");
                selectBuild.Invoke(null, new object[] { null });
                selectBuild.Invoke(null, new object[] { "missing-build" });
                check((string)getSetting.Invoke(null, new object[] { "SystemJimmHorizonVersion", null }) == "",
                      "clearing Horizon selection from Lunar or folder selection never throws KeyNotFoundException");
            }
            catch (TargetInvocationException) { selectionFailed = true; }
            finally
            {
                try { selectBuild.Invoke(null, new object[] { null }); } catch { }
                try { if (Directory.Exists(defaultRoot)) Directory.Delete(defaultRoot, true); } catch { }
                try { setSetting.Invoke(null, new object[] { "LoginType", oldLoginType, null }); } catch { }
            }
            check(!selectionFailed, "Horizon selection helpers complete without exceptions for valid, missing and empty selections");

            // Downloading the same release again creates a new instance instead of reusing the first one.
            var resourcesDir = Path.Combine(Text(store, "ResourcesDir"), tag);
            WriteFile(resourcesDir, "prepared/horizon-resources.json", Encoding.UTF8.GetBytes("{}"));
            setDisplay.Invoke(store, new object[] { tag, "Horizon 26.3" });
            var suggestName = storeType.GetMethod("SuggestInstanceName", F);
            var repeatName = (string)suggestName.Invoke(store, new object[] { release });
            check(repeatName == "Horizon 26.3 (2)", "a repeated Horizon download suggests a distinct default name");
            var installAnother = storeType.GetMethod("InstallAnotherReleaseInstance", F);
            var repeatArchive = ReleaseArchive(storeType, store, tag, releaseArchive, releaseSha, releaseArchive.LongLength);
            var second = installAnother.Invoke(store, new object[] { release, repeatArchive, repeatName });
            var copyTag = Text(second, "Tag");
            var copyDir = Text(second, "VersionDir");
            var copyGameDir = Text(second, "GameDir");
            check(copyTag == tag + "-2" && Text(second, "BuildTag") == tag && Text(second, "Name") == "Horizon 26.3 (2)" &&
                  Directory.Exists(copyGameDir) && copyGameDir != gameDir &&
                  File.Exists(Path.Combine(copyDir, "horizon-client.exe")) &&
                  !File.Exists(Path.Combine(copyGameDir, "horizon-mods", "demo.hmod")) &&
                  Items(storeType.GetMethod("GetInstancesForRelease", F).Invoke(store, new object[] { tag })).Count() == 2,
                  "downloading the same Horizon release again creates a second isolated instance");
            check((bool)isInstalled.Invoke(store, new object[] { "demo", "1.0.0", modSha, gameDir }) &&
                  !(bool)isInstalled.Invoke(store, new object[] { "demo", "1.0.0", modSha, copyGameDir }),
                  "repeated Horizon downloads keep independent installed Mod state");

            // Favorites and Microsoft session JSON/launch plumbing.
            var setFavorite = integrationType.GetMethod("SetFavorite", F);
            var isFavorite = integrationType.GetMethod("IsFavorite", F);
            setFavorite.Invoke(null, new object[] { copyTag, true });
            check((bool)isFavorite.Invoke(null, new object[] { copyTag }) && ((IEnumerable)integrationType.GetMethod("FavoriteIds", F).Invoke(null, null)).Cast<string>().Contains(copyTag),
                  "Horizon versions can be favorited in JimmCL settings");
            var sessionType = storeType.GetNestedType("LaunchSession", BindingFlags.Public);
            var session = Activator.CreateInstance(sessionType);
            Set(session, "Name", "Session Name"); Set(session, "Uuid", "069a79f4-44e9-4726-a5be-fca90e38aaf5"); Set(session, "AccessToken", "secret-token-value");
            var sessionJson = JObject.Parse((string)storeType.GetMethod("BuildSessionJson", F).Invoke(null, new object[] { session }));
            check((string)sessionJson["name"] == "Session Name" && (string)sessionJson["uuid"] == "069a79f444e94726a5befca90e38aaf5" &&
                  (string)sessionJson["access_token"] == "secret-token-value" && (string)sessionJson["user_type"] == "msa",
                  "Horizon Microsoft session JSON matches the signed-in account format");
            var launch = storeType.GetMethod("Launch", F);
            foreach (var invalid in new[] { null, "Legacy", "Incomplete" })
            {
                Set(session, "UserType", invalid == "Legacy" ? "legacy" : "msa");
                Set(session, "AccessToken", invalid == "Incomplete" ? " " : "secret-token-value");
                try
                {
                    launch.Invoke(store, new object[] { installed, null, null, "Ignored", false, "prepared", invalid == null ? null : session });
                    throw new Exception("Invalid Horizon session accepted");
                }
                catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException || e.InnerException is ArgumentException)
                {
                    check(true, "Horizon rejects " + (invalid ?? "missing") + " session before preparing resources");
                }
            }
            Set(session, "AccessToken", "secret-token-value");
            var sessionPlan = launch.Invoke(store, new object[] { installed, null, null, "Ignored", false, "C:\\prepared\\resources", session });
            check(Text(sessionPlan, "Arguments").Contains("--session-stdin") && !Text(sessionPlan, "Arguments").Contains("secret-token-value") &&
                  Text(sessionPlan, "WorkingDirectory") == gameDir,
                  "Horizon Microsoft launch uses --session-stdin without putting the token on the command line");
            setFavorite.Invoke(null, new object[] { copyTag, false });
            var deleteBuild = storeType.GetMethod("DeleteBuild", F);
            check((bool)deleteBuild.Invoke(store, new object[] { copyTag }) && !Directory.Exists(copyDir) && Directory.Exists(copyGameDir) && Directory.Exists(resourcesDir),
                  "deleting one repeated-download instance keeps its game data and shared build resources for the remaining instance");

            // Deleting an installed Horizon build removes its binaries, prepared resources and download cache,
            // while leaving the shared Horizon game folder (saves and Mods) untouched.
            check((bool)deleteBuild.Invoke(store, new object[] { tag }), "Horizon installed build can be deleted");
            check(!Directory.Exists(installedDir) && !Directory.Exists(resourcesDir) &&
                  !Directory.GetFiles(Path.Combine(Text(store, "CacheDir"), "downloads"), tag + "-*.zip").Any() &&
                  File.Exists(targetMod), "deleting a Horizon version removes its files, resources and archive but keeps saves and Mods");
            check(!(bool)deleteBuild.Invoke(store, new object[] { tag }), "deleting an unknown Horizon version reports not installed");

            var removeMod = storeType.GetMethod("RemoveMod", F);
            check((bool)removeMod.Invoke(store, new object[] { "demo", gameDir }) && !File.Exists(targetMod) &&
                  !File.ReadAllText(Path.Combine(gameDir, "horizon-mods.txt")).Contains("mod.demo:") &&
                  File.ReadAllText(Path.Combine(gameDir, "horizon-mods.txt")).Contains("mod.keep:false") &&
                  ((JArray)JObject.Parse(File.ReadAllText(Path.Combine(gameDir, "mod-browser.json")))["entries"]).Count == 1,
                  "Horizon Mod manager removes the .hmod, activation line and browser record without touching other Mods");

            var manageType = asm.GetType("PCL.PageHorizonManage");
            var managePage = (System.Windows.FrameworkElement)Activator.CreateInstance(manageType, new[] { installed });
            var manageSidebar = (System.Windows.Controls.Panel)manageType.GetField("Sidebar", F).GetValue(managePage);
            var manageTabs = manageSidebar.Children.OfType<System.Windows.Controls.StackPanel>().First().Children.OfType<System.Windows.FrameworkElement>()
                .Select(tab => PropText(tab, "Title")).ToArray();
            var presentationType = asm.GetType("PCL.LauncherPresentation");
            var currentLanguage = presentationType.GetMethod("CurrentLanguage", F).Invoke(null, null);
            var translateText = presentationType.GetMethod("Translate", F);
            var expectedTabs = new[] { "概览", "Mod 管理" }.Select(text => (string)translateText.Invoke(null, new object[] { text, currentLanguage })).ToArray();
            check(manageTabs.SequenceEqual(expectedTabs), "Horizon version settings expose overview and native Mod management tabs: " + string.Join(",", manageTabs));
            check(Enum.GetNames(asm.GetType("PCL.FormMain").GetNestedType("PageType")).Contains("HorizonManage"), "Horizon version settings is registered as a secondary page");

            // UI integration: resources navigation gets Horizon directly below vanilla, before Lunar,
            // and Horizion Mod after the original Mod tab.
            var sidebar = (System.Windows.FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageDownloadLeft"));
            var itemInstall = (System.Windows.FrameworkElement)sidebar.FindName("ItemInstall");
            var itemLunar = (System.Windows.FrameworkElement)sidebar.FindName("ItemLunar");
            var itemHorizon = (System.Windows.FrameworkElement)sidebar.FindName("ItemHorizon");
            var itemMod = (System.Windows.FrameworkElement)sidebar.FindName("ItemMod");
            var itemHorizonMod = (System.Windows.FrameworkElement)sidebar.FindName("ItemHorizonMod");
            check(itemHorizon != null && itemHorizonMod != null && PropText(itemHorizon, "Title") == "Horizon" && PropText(itemHorizonMod, "Title") == "Horizion Mod",
                  "Resources navigation adds Horizon and Horizion Mod entries");
            var menu = (System.Windows.Controls.Panel)itemHorizon.Parent;
            check(menu.Children.IndexOf(itemHorizon) == menu.Children.IndexOf(itemInstall) + 1 && menu.Children.IndexOf(itemLunar) == menu.Children.IndexOf(itemHorizon) + 1 &&
                  menu.Children.IndexOf(itemHorizonMod) == menu.Children.IndexOf(itemMod) + 1, "Horizon sits directly under vanilla above Lunar and Horizion Mod sits beside the original Mod entry");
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
            check(PropText(itemHorizon, "Logo").EndsWith("Icons/Horizon.png"), "Horizon uses its own sidebar icon");
            var gamePage = (FrameworkElement)horizonPage;
            var gameCard = gamePage.FindName("CardHorizonGame");
            var games = (StackPanel)gamePage.FindName("PanHorizonGames");
            var gameHeader = (TextBlock)gamePage.FindName("LabHorizonGame");
            var folded = gameCard.GetType().GetProperty("IsSwapped", F);
            var choose = horizonPage.GetType().GetMethod("HorizonGameSelected", F);
            var targets = (System.Collections.IList)Get(horizonPage, "HorizonReleases");
            var otherGame = NewRelease(releaseType, "other", "Other", releaseSha, releaseArchive.LongLength);
            Set(otherGame, "MinecraftVersion", "test-other");
            targets.Add(otherGame); targets.Add(badRelease); targets.Add(release);
            Set(horizonPage, "_HorizonRelease", release);
            horizonPage.GetType().GetMethod("PopulateHorizonGames", F).Invoke(horizonPage, null);
            check((bool)folded.GetValue(gameCard) && (bool)gameCard.GetType().GetProperty("CanSwap", F).GetValue(gameCard) &&
                  (bool)gameCard.GetType().GetProperty("SwapLogoRight", F).GetValue(gameCard) && gameHeader.Text == "26.3",
                  "Minecraft starts as a folded loader-style card with a right arrow and the selected version");
            check(games.Children.Count == 2 && ReferenceEquals(((FrameworkElement)games.Children[1]).Tag, release),
                  "Horizon groups builds by Minecraft version and preserves the selected nightly");
            folded.SetValue(gameCard, false);
            choose.Invoke(horizonPage, new object[] { games.Children[0], null });
            check(ReferenceEquals(Get(horizonPage, "_HorizonRelease"), otherGame) && gameHeader.Text == "test-other" && (bool)folded.GetValue(gameCard),
                  "Changing Minecraft selects the matching Horizon package and folds the card");
            folded.SetValue(gameCard, false);
            choose.Invoke(horizonPage, new object[] { games.Children[1], null });
            check(ReferenceEquals(Get(horizonPage, "_HorizonRelease"), release) && gameHeader.Text == "26.3" && (bool)folded.GetValue(gameCard),
                  "Switching back restores the original nightly");
            check(horizonModPage != null && horizonModPage.GetType().Name == "PageDownloadHorizonMod" &&
                  ((System.Windows.FrameworkElement)horizonModPage).FindName("TextSearchName") != null && ((System.Windows.FrameworkElement)horizonModPage).FindName("ComboSearchTag") != null && ((System.Windows.FrameworkElement)horizonModPage).FindName("PanDetailVersions") != null,
                  "Horizon Mod resource tab exposes search, category filter, results and version detail controls");

            var translate = asm.GetType("PCL.LauncherPresentation").GetMethod("Translate", F);
            var setupStageLabels = new[] { "正在下载 Horizon 所需的 Java 运行时……", "正在下载 Horizon 所需的 Minecraft 版本清单……", "正在生成 Horizon 游戏资源……" };
            check(setupStageLabels.All(key => !string.Equals((string)translate.Invoke(null, new object[] { key, "en-US" }), key, StringComparison.Ordinal)),
                  "new Horizon setup progress labels have English translations");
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
                // Exercise the same native LoaderDownload engine that the UI uses for GitHub-hosted .hmod files.
                var zoomProject = liveMods.Single(p => Text(p, "Id") == "zoom");
                var zoomVersion = Items(Get(zoomProject, "Versions")).First();
                var zoomCache = (string)storeType.GetMethod("ModCachePath", F).Invoke(live, new object[] { zoomVersion });
                if (File.Exists(zoomCache)) File.Delete(zoomCache);
                var netFileType = asm.GetTypes().Single(t => t.Name == "NetFile");
                var loaderDownloadType = asm.GetTypes().Single(t => t.Name == "LoaderDownload");
                var checkerType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("MeloongCore.FileChecker")).First(t => t != null);
                var checker = Activator.CreateInstance(checkerType);
                Set(checker, "ActualSize", (long)Get(Get(zoomVersion, "File"), "Size"));
                Set(checker, "Hash", Text(Get(zoomVersion, "File"), "Sha256"));
                var netFile = netFileType.GetConstructor(new[] { typeof(IEnumerable<string>), typeof(string), checkerType, typeof(bool) })
                    .Invoke(new object[] { new[] { Text(Get(zoomVersion, "File"), "DownloadUrl") }, zoomCache, checker, false });
                var files = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(netFileType));
                files.Add(netFile);
                var loaderDownload = loaderDownloadType.GetConstructors().Single(c => c.GetParameters().Length == 2)
                    .Invoke(new object[] { "Horizon integration Mod download", files });
                loaderDownloadType.GetMethod("Start").Invoke(loaderDownload, new object[] { null, false });
                var stateProperty = loaderDownloadType.GetProperty("State");
                var deadline = DateTime.UtcNow.AddSeconds(120);
                while (stateProperty.GetValue(loaderDownload, null).ToString() == "Loading" && DateTime.UtcNow < deadline) System.Threading.Thread.Sleep(100);
                check(stateProperty.GetValue(loaderDownload, null).ToString() == "Finished" && File.Exists(zoomCache) &&
                      Hex(File.ReadAllBytes(zoomCache), "SHA256") == Text(Get(zoomVersion, "File"), "Sha256"),
                      "native PCL LoaderDownload fetches a GitHub Horizon Mod and verifies its SHA-256");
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
                      "integration: horizon-prepare creates complete Minecraft 26.3 game resources, reusing local files when available");
                var launch = storeType.GetMethod("Launch", F);
                var testSession = Activator.CreateInstance(storeType.GetNestedType("LaunchSession", BindingFlags.Public));
                Set(testSession, "Name", "Integration Tester");
                Set(testSession, "Uuid", "069a79f444e94726a5befca90e38aaf5");
                Set(testSession, "AccessToken", "test-only");
                var plan = launch.Invoke(live, new object[] { installed, null, null, "Integration Tester", false, Type.Missing, testSession });
                check(Text(plan, "WorkingDirectory") == Text(installed, "GameDir") && Text(plan, "Arguments").Contains("--resources") && Text(plan, "Arguments").Contains(Text(installed, "GameDir")) &&
                      Text(plan, "Arguments").Contains("--session-stdin"), "integration: prepared Horizon build produces a direct isolated launch plan without starting the GUI");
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
