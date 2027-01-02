using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    private static string LoaderApi(string loader) => loader.ToLowerInvariant() switch
    {
        "fabric" => "https://meta.fabricmc.net/v2/versions/loader",
        "quilt" => "https://meta.quiltmc.org/v3/versions/loader",
        "legacyfabric" => "https://meta.legacyfabric.net/v2/versions/loader",
        "forge" => "https://maven.minecraftforge.net/net/minecraftforge/forge",
        "neoforge" => "https://maven.neoforged.net/releases/net/neoforged/neoforge",
        _ => throw new ArgumentException($"Unknown loader: {loader}")
    };

    private static string ForgeRepository(string loader, string mcId) =>
        loader.Equals("neoforge", StringComparison.OrdinalIgnoreCase) && mcId == "1.20.1"
            ? "https://maven.neoforged.net/releases/net/neoforged/forge" : LoaderApi(loader);

    internal static string ForgePrefix(string loader, string mcId)
    {
        if (loader.Equals("forge", StringComparison.OrdinalIgnoreCase) || mcId == "1.20.1") return mcId + "-";
        bool legacy = mcId.StartsWith("1.", StringComparison.Ordinal);
        string game = legacy ? mcId[2..] : mcId;
        if (game.Count(c => c == '.') < (legacy ? 1 : 2)) game += ".0";
        return game + ".";
    }

    public Task<IReadOnlyList<string>> LoadersAsync(string mcId, string loader, CancellationToken ct) =>
        LoadersAsync(mcId, loader, JsonFromAsync, ct);

    internal async Task<IReadOnlyList<string>> LoadersAsync(string mcId, string loader,
        Func<string, CancellationToken, Task<JsonNode>> readJson, CancellationToken ct)
    {
        string kind = loader.ToLowerInvariant();
        if (kind is "fabric" or "quilt" or "legacyfabric")
        {
            string url = LoaderApi(loader) + "/" + Uri.EscapeDataString(FileName(mcId));
            JsonNode document;
            try
            {
                document = await readJson(url, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (kind == "legacyfabric" &&
                ex.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                // Legacy Fabric answers 400 for game versions it does not carry.
                // Return an empty build list so the version picker can explain
                // the incompatibility instead of exposing the raw HTTP error.
                return [];
            }
            var list = document.AsArray();
            var entries = list.Select(entry =>
            {
                var loaderInfo = entry?["loader"];
                string version = loaderInfo?["version"]?.ToString() ?? "";
                bool? stable = loaderInfo?["stable"] is JsonValue flag && flag.TryGetValue<bool>(out bool value) ? value : null;
                return (Version: version, Stable: stable);
            }).Where(entry => entry.Version.Length > 0);
            return SortLoaderVersions(entries);
        }
        if (kind == "cleanroom")
        {
            if (mcId != "1.12.2") return [];
            return (await CleanroomReleasesAsync(ct).ConfigureAwait(false)).Select(release => release.Tag).ToList();
        }
        string repo = ForgeRepository(loader, mcId);
        string prefix = ForgePrefix(loader, mcId);
        string xml = await Web.GetStringAsync(repo + "/maven-metadata.xml", ct).ConfigureAwait(false);
        return XDocument.Parse(xml).Descendants("version").Select(v => v.Value)
            .Where(v => v.StartsWith(prefix, StringComparison.Ordinal))
            .Select(v => prefix.EndsWith('-') ? v[prefix.Length..] : v)
            .OrderByDescending(v => Version.TryParse(v.Split('-')[0], out var version) ? version : new Version())
            .ThenBy(v => v.Contains('-')).ToList();
    }

    public async Task<string> InstallLoaderAsync(string mcId, string loader, string loaderVersion,
        IProgress<string> progress, CancellationToken ct)
    {
        string kind = loader.ToLowerInvariant();
        FileName(mcId);
        FileName(loaderVersion);
        if (kind is not ("fabric" or "quilt" or "legacyfabric" or "forge" or "neoforge" or "cleanroom"))
            throw new ArgumentException($"Unknown loader: {loader}");
        if (kind == "cleanroom" && mcId != "1.12.2") throw new InvalidDataException("Cleanroom only supports Minecraft 1.12.2.");
        string id = $"{mcId}-{kind}-{loaderVersion}";
        if (File.Exists(Metadata(id)))
        {
            await InstallAsync(id, progress, ct).ConfigureAwait(false);
            return id;
        }

        var profile = await BuildLoaderProfileAsync(mcId, loader, loaderVersion, id, progress, ct).ConfigureAwait(false);
        await WriteProfileAsync(Metadata(id), profile, ct).ConfigureAwait(false);
        return id;
    }

    // A modification stages the profile for the existing id instead of installing a second instance.
    internal async Task<JsonObject> BuildLoaderProfileAsync(string mcId, string loader, string loaderVersion,
        string id, IProgress<string> progress, CancellationToken ct)
    {
        string kind = loader.ToLowerInvariant();
        FileName(mcId);
        FileName(loaderVersion);
        FileName(id);
        if (kind is not ("fabric" or "quilt" or "legacyfabric" or "forge" or "neoforge" or "cleanroom"))
            throw new ArgumentException($"Unknown loader: {loader}");
        var vanilla = await PrepareAsync(mcId, true, progress, ct).ConfigureAwait(false);
        string java = kind == "cleanroom"
            ? await SelectJavaAsync(25, null, progress, ct).ConfigureAwait(false)
            : await SelectJavaAsync(vanilla.Major, vanilla.Component, progress, ct).ConfigureAwait(false);
        progress.Report($"{loader} · {loaderVersion}");
        JsonObject profile;
        if (kind is "fabric" or "quilt" or "legacyfabric")
        {
            string url = $"{LoaderApi(loader)}/{Uri.EscapeDataString(mcId)}/{Uri.EscapeDataString(loaderVersion)}/profile/json";
            profile = (await JsonFromAsync(url, ct).ConfigureAwait(false)).AsObject();
        }
        else if (kind == "cleanroom")
        {
            profile = await CleanroomProfileAsync(mcId, kind, loaderVersion, id, progress, ct).ConfigureAwait(false);
        }
        else
        {
            profile = await ForgeProfileAsync(mcId, kind, loaderVersion, vanilla, java, progress, ct).ConfigureAwait(false);
        }
        if (profile["inheritsFrom"] is { } parent && parent.ToString() != mcId)
            throw new InvalidDataException($"Expected Minecraft {mcId}, received {parent}.");
        profile["id"] = id;
        profile["inheritsFrom"] = mcId;
        await FetchAllAsync(SelectLibraries([profile]).Select(l => l.File), true, loader, progress, ct)
            .ConfigureAwait(false);
        return profile;
    }

    internal sealed record CleanroomRelease(string Tag, string InstallerUrl, long Size);

    private static List<CleanroomRelease>? cleanroomReleases;
    private static readonly SemaphoreSlim CleanroomGate = new(1, 1);

    /// <summary>Parse the GitHub Releases response without requiring a network call (used by tests).</summary>
    internal static IReadOnlyList<CleanroomRelease> ParseCleanroomReleases(string json)
    {
        var result = new List<CleanroomRelease>();
        var releases = JsonNode.Parse(json) as JsonArray ?? throw new InvalidDataException("Invalid Cleanroom releases response.");
        foreach (var release in releases.OfType<JsonObject>())
        {
            if (release["draft"]?.GetValue<bool>() == true) continue;
            string tag = release["tag_name"]?.ToString() ?? "";
            if (tag.Length == 0 || release["assets"] is not JsonArray assets) continue;
            foreach (var asset in assets.OfType<JsonObject>())
            {
                string name = asset["name"]?.ToString() ?? "", url = asset["browser_download_url"]?.ToString() ?? "";
                if (!name.EndsWith("-installer.jar", StringComparison.OrdinalIgnoreCase) || url.Length == 0) continue;
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                    !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                    !uri.AbsolutePath.StartsWith("/CleanroomMC/Cleanroom/releases/download/", StringComparison.Ordinal))
                    continue;
                result.Add(new(tag, url, asset["size"]?.GetValue<long>() ?? 0));
                break;
            }
        }
        return result.OrderByDescending(x => ReleaseKey(x.Tag)).ThenByDescending(x => x.Tag, StringComparer.Ordinal).ToList();
    }

    internal static List<string> SortLoaderVersions(IEnumerable<(string Version, bool? Stable)> entries)
    {
        static bool Stable(string version, bool? declared)
        {
            if (declared is { } flag) return flag;
            string lower = version.ToLowerInvariant();
            return !(lower.Contains("alpha") || lower.Contains("beta") || lower.Contains("rc"));
        }
        return entries.GroupBy(entry => entry.Version, StringComparer.OrdinalIgnoreCase).Select(group => group.First())
            .OrderBy(entry => Stable(entry.Version, entry.Stable) ? 0 : 1)
            .ThenByDescending(entry => Version.TryParse(entry.Version.TrimStart('v', 'V').Split('-', '+')[0], out var version) ? version : new Version())
            .ThenByDescending(entry => entry.Version, StringComparer.Ordinal)
            .Select(entry => entry.Version).ToList();
    }

    private static Version ReleaseKey(string tag)
    {
        string text = tag.TrimStart('v', 'V').Split('-', '+')[0];
        return Version.TryParse(text, out var version) ? version : new Version();
    }

    private async Task<IReadOnlyList<CleanroomRelease>> CleanroomReleasesAsync(CancellationToken ct)
    {
        if (cleanroomReleases is { } cached) return cached;
        await CleanroomGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (cleanroomReleases is { } ready) return ready;
            var json = (await JsonFromAsync("https://api.github.com/repos/CleanroomMC/Cleanroom/releases?per_page=100", ct)
                .ConfigureAwait(false)).ToJsonString();
            var parsed = ParseCleanroomReleases(json);
            if (parsed.Count == 0) throw new InvalidDataException("No Cleanroom installer builds are available.");
            return cleanroomReleases = parsed.ToList();
        }
        finally { CleanroomGate.Release(); }
    }

    // Cleanroom installers use the legacy Forge profile layout: install_profile.json points at a
    // version JSON inside the JAR and the loader itself is shipped under the installer's maven/ tree.
    private async Task<JsonObject> CleanroomProfileAsync(string mcId, string kind, string version, string id,
        IProgress<string> progress, CancellationToken ct)
    {
        var release = (await CleanroomReleasesAsync(ct).ConfigureAwait(false))
            .FirstOrDefault(item => item.Tag.Equals(version, StringComparison.Ordinal))
            ?? throw new InvalidDataException($"Cleanroom {version} is not an available installer build.");
        string temp = Directory.CreateDirectory(Path.Combine(home, "bin", "JimmCL-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string installerPath = Path.Combine(temp, "cleanroom-installer.jar");
            var transfer = progress as TaskTransfer;
            await FetchStandaloneAsync(new Artifact(installerPath, release.InstallerUrl, null,
                release.Size > 0 ? release.Size : 0), ct, transfer).ConfigureAwait(false);
            using var zip = ZipFile.OpenRead(installerPath);
            async Task<JsonObject> ReadZipJson(string name)
            {
                var entry = zip.GetEntry(name.TrimStart('/')) ?? throw new InvalidDataException("Missing " + name);
                await using var stream = entry.Open();
                return (await JsonNode.ParseAsync(stream, documentOptions: ReadOptions, cancellationToken: ct)
                    .ConfigureAwait(false))?.AsObject() ?? throw new InvalidDataException("Empty " + name);
            }
            var install = await ReadZipJson("install_profile.json").ConfigureAwait(false);
            if (install["minecraft"] is { } baseGame && baseGame.ToString() != mcId)
                throw new InvalidDataException($"Cleanroom installer requires Minecraft {baseGame}.");
            var profile = install["versionInfo"] as JsonObject ??
                await ReadZipJson(install["json"]?.ToString() ?? "version.json").ConfigureAwait(false);
            profile = profile.DeepClone().AsObject();
            profile["id"] = id;
            profile["inheritsFrom"] = mcId;
            foreach (var entry in zip.Entries.Where(entry => entry.Name.Length > 0 && entry.FullName.StartsWith("maven/", StringComparison.OrdinalIgnoreCase)))
            {
                ct.ThrowIfCancellationRequested();
                string path = RelativeFile(Libraries, entry.FullName[6..]);
                if (File.Exists(path)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path);
            }
            return profile;
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private string LibraryPath(string name) => RelativeFile(Libraries, MavenPath(name));

    private async Task<JsonObject> ForgeProfileAsync(string mcId, string loader, string version, Prepared vanilla,
        string java, IProgress<string> progress, CancellationToken ct)
    {
        string prefix = ForgePrefix(loader, mcId);
        string repository = ForgeRepository(loader, mcId);
        string build = prefix.EndsWith('-') && !version.StartsWith(prefix, StringComparison.Ordinal)
            ? prefix + version : version;
        if (!build.StartsWith(prefix, StringComparison.Ordinal) || !Regex.IsMatch(build, @"\A[0-9][a-zA-Z0-9._+-]*\z"))
            throw new InvalidDataException($"Invalid {loader} build for {mcId}.");
        string artifact = repository.Split('/').Last();
        string url = $"{repository}/{build}/{artifact}-{build}-installer.jar";
        string checksum = (await Web.GetStringAsync(url + ".sha256", ct).ConfigureAwait(false)).Trim().Split(' ')[0];
        if (checksum.Length != 64 || !checksum.All(Uri.IsHexDigit))
            throw new InvalidDataException($"Invalid {loader} installer SHA-256.");

        string temp = Directory.CreateDirectory(Path.Combine(home, "bin", "JimmCL-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string installer = Path.Combine(temp, "installer.jar");
            var transfer = progress as TaskTransfer;
            await FetchStandaloneAsync(new Artifact(installer, url, Sha256: checksum), ct, transfer).ConfigureAwait(false);
            using var zip = ZipFile.OpenRead(installer);
            async Task<JsonObject> ReadEntry(string name)
            {
                var entry = zip.GetEntry(name.TrimStart('/')) ?? throw new InvalidDataException("Missing " + name);
                await using var stream = entry.Open();
                var json = await JsonNode.ParseAsync(stream, documentOptions: ReadOptions, cancellationToken: ct)
                    .ConfigureAwait(false);
                return json!.AsObject();
            }

            var install = await ReadEntry("install_profile.json").ConfigureAwait(false);
            if (install["minecraft"] is { } baseGame && baseGame.ToString() != mcId)
                throw new InvalidDataException($"Installer requires Minecraft {baseGame}.");
            var profile = install["versionInfo"] as JsonObject ??
                await ReadEntry(install["json"]?.ToString() ?? "version.json").ConfigureAwait(false);
            foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0 && e.FullName.StartsWith("maven/")))
            {
                string path = RelativeFile(Libraries, entry.FullName[6..]);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (!File.Exists(path)) entry.ExtractToFile(path);
            }
            if (install["install"] is JsonObject legacy && legacy["filePath"] is { } embedded)
            {
                string path = LibraryPath(legacy["path"]!.ToString());
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (!File.Exists(path)) zip.GetEntry(embedded.ToString())!.ExtractToFile(path);
            }
            if (install["processors"] is not JsonArray processors) return profile;
            var libraries = SelectLibraries([install]).Select(lib => lib.File)
                .Where(file => !string.IsNullOrEmpty(file.Url));
            await FetchAllAsync(libraries, true, loader, progress, ct).ConfigureAwait(false);
            transfer?.BeginBatch(0);

            var variables = new Dictionary<string, string>
            {
                ["SIDE"] = "client", ["ROOT"] = home, ["MINECRAFT_JAR"] = vanilla.Client,
                ["MINECRAFT_VERSION"] = mcId, ["INSTALLER"] = installer, ["LIBRARY_DIR"] = Libraries
            };
            foreach (var (key, data) in install["data"]?.AsObject() ?? new JsonObject())
            {
                string? value = data?["client"]?.ToString();
                if (string.IsNullOrEmpty(value)) continue;
                if (value.StartsWith('[') && value.EndsWith(']')) value = LibraryPath(value[1..^1]);
                else if (value.StartsWith('/'))
                {
                    var entry = zip.GetEntry(value[1..]) ?? throw new InvalidDataException("Missing " + value);
                    value = RelativeFile(temp, value[1..]);
                    Directory.CreateDirectory(Path.GetDirectoryName(value)!);
                    entry.ExtractToFile(value, true);
                }
                else value = value.Trim('\'');
                variables[key] = value;
            }
            if (variables.TryGetValue("MOJMAPS", out var mappings) &&
                Last(vanilla.Chain, "downloads")?["client_mappings"] is { } mappingInfo)
                await FetchStandaloneAsync(Artifact.From(mappingInfo, mappings), ct, transfer).ConfigureAwait(false);

            string Expand(string value) => value.StartsWith('[') && value.EndsWith(']')
                ? LibraryPath(value[1..^1])
                : Regex.Replace(value, @"\{([A-Z0-9_]+)\}", m => variables.GetValueOrDefault(m.Groups[1].Value, m.Value));
            foreach (var processor in processors.OfType<JsonObject>())
            {
                if (processor["sides"] is JsonArray sides && !sides.Any(v => v?.ToString() == "client")) continue;
                string task = processor["jar"]!.ToString();
                progress.Report(task);
                string jar = LibraryPath(task);
                string main;
                using (var tool = ZipFile.OpenRead(jar))
                {
                    using var reader = new StreamReader(tool.GetEntry("META-INF/MANIFEST.MF")!.Open());
                    var manifest = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                    main = Regex.Match(manifest.Replace("\r\n ", ""), @"(?m)^Main-Class: (.+)$").Groups[1].Value.Trim();
                    if (main.Length == 0) throw new InvalidDataException($"Missing Main-Class for {task}");
                }
                var dependencies = processor["classpath"]!.AsArray().Select(node => LibraryPath(node!.ToString()));
                var process = new ProcessStartInfo(java) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = temp };
                process.ArgumentList.Add("-cp");
                process.ArgumentList.Add(string.Join(Path.PathSeparator.ToString(), dependencies.Prepend(jar)));
                process.ArgumentList.Add(main);
                foreach (var arg in processor["args"]!.AsArray()) process.ArgumentList.Add(Expand(arg!.ToString()));
                ct.ThrowIfCancellationRequested();
                using var job = Process.Start(process) ?? throw new InvalidOperationException("Could not start " + task);
                try { await job.WaitForExitAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException)
                {
                    if (!job.HasExited) job.Kill(true);
                    await job.WaitForExitAsync().ConfigureAwait(false);
                    throw;
                }
                if (job.ExitCode != 0) throw new InvalidDataException($"{task} failed ({job.ExitCode}).");
                foreach (var (name, digest) in processor["outputs"]?.AsObject() ?? new JsonObject())
                {
                    string expected = Expand(digest!.ToString()).Trim('\'');
                    string output = Expand(name);
                    if (expected.Length == 40 &&
                        !await MatchesAsync(new Artifact(output, Sha1: expected), output, true, ct).ConfigureAwait(false))
                        throw new InvalidDataException($"Invalid {task} output: {output}");
                }
            }
            return profile;
        }
        finally { CleanupNatives(temp); }
    }
}
