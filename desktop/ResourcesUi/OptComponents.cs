using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.ResourcesUi;

// Metadata formats and compatibility come from ModDownload.vb and PageDownloadInstall.
// Keep all URLs on the repositories used for each dependency, never a free-form URL
// taken from one of the version lists.
internal sealed record LiteBuild(string Game, string Version, string File, string Digest, string[] Libraries, string Url);
internal sealed record OptBuild(string Game, string Label, string File, string Forge, string Url, string? NeoForge = null)
{
    // The mirror identifies a NeoForge build by its full version or by the
    // last component (e.g. #119 means 26.3.0.119 for Minecraft 26.3).
    private bool AllowsNeoForge(string? build)
    {
        if (NeoForge == null || build == null || !Version.TryParse(Game, out _)) return false;
        string version = build.Split('-', '+')[0];
        string prefix = GameEngine.ForgePrefix("neoforge", Game);
        if (!version.StartsWith(prefix, StringComparison.Ordinal) || !Version.TryParse(version, out _)) return false;
        string number = version[prefix.Length..];
        return !number.Contains('.') && (NeoForge == version || NeoForge == number);
    }

    public bool Allows(string? loader, string? build) => loader switch
    {
        "NeoForge" => AllowsNeoForge(build),
        _ when NeoForge != null => false,
        "Forge" => Forge != "N/A" && Version.TryParse(Game, out var v) && (v < new Version(1, 13) || v > new Version(1, 14, 3)) &&
            (Forge == "" || (Forge.Contains('.') ? build?.Split('-')[0] : build?.Split('-')[0].Split('.').Last()) == Forge),
        "Fabric" => Version.TryParse(Game, out var f) && f >= new Version(1, 16) && f <= new Version(1, 20, 4),
        null => Version.TryParse(Game, out var s) && s >= new Version(1, 7) && s < new Version(1, 14),
        _ => false
    };
}

internal static class OptComponents
{
    private const string Mirror = "https://bmclapi2.bangbang93.com";
    private const string Wrapper = "net.minecraft:launchwrapper:1.12";
    private const string LiteTweaker = "com.mumfrey.liteloader.launch.LiteLoaderTweaker";
    private const string Vanilla = "https://libraries.minecraft.net/";
    private const string Maven = "https://repo.maven.apache.org/maven2/";
    private static readonly HttpClient Http = new(new WebPolicy.HttpsOnly(new HttpClientHandler { UseCookies = false }))
    {
        MaxResponseContentBufferSize = 32 * 1024 * 1024, Timeout = TimeSpan.FromSeconds(60),
        DefaultRequestHeaders = { { "User-Agent", $"JimmCL/{Updates.UpdateReleaseParser.CurrentVersion()} (+https://github.com/J1mmyGu0/JimmCL)" } }
    };

    public static async Task<List<OptBuild>> OptList(string game, CancellationToken token)
    {
        var root = JsonNode.Parse(await Http.GetStringAsync(Mirror + "/optifine/versionList", token).ConfigureAwait(false));
        return ParseOptList(game, root);
    }

    internal static List<OptBuild> ParseOptList(string game, JsonNode? root)
    {
        var rows = new List<OptBuild>();
        foreach (var row in root.Rows())
        {
            string mc = row.Field("mcversion");
            if (mc != game && !(game is "1.8" or "1.9" && mc == game + ".0")) continue;
            string type = row.Field("type"), patch = row.Field("patch"), file = row.Field("filename");
            if (!Regex.IsMatch(type, @"\AHD_U(?:_[A-Z][0-9]+)?\z") || !Regex.IsMatch(patch, @"\A[a-zA-Z0-9_]+\z")) continue;
            string tag = $"{mc}_{type}_{patch}";
            if (file != $"OptiFine_{tag}.jar" && file != $"preview_OptiFine_{tag}.jar") continue;
            // Both loaders share the "forge" field. Never strip "Forge "
            // from inside "NeoForge " or treat a missing marker as NeoForge.
            string requirement = row.Field("forge").Trim();
            string? neo = null;
            if (requirement.StartsWith("NeoForge", StringComparison.OrdinalIgnoreCase))
            {
                var match = Regex.Match(requirement, @"\ANeoForge\s+([#]?[0-9]+(?:\.[0-9]+){0,3})\z", RegexOptions.IgnoreCase);
                if (!match.Success) continue;
                neo = match.Groups[1].Value.TrimStart('#');
            }
            string forge = neo == null ? requirement.Replace("Forge ", "").Replace("#", "").Trim() : "N/A";
            rows.Add(new(game, $"{type}_{patch}", file, forge, $"{Mirror}/optifine/{mc}/{type}/{patch}", neo));
        }
        // Numeric sorting keeps e.g. an I10 build ahead of I9 and pre10 ahead of pre9.
        string SortKey(OptBuild entry) => Regex.Replace(entry.Label, "[0-9]+", n => n.Value.PadLeft(8, '0'));
        return rows.OrderByDescending(x => SortKey(x).Split('_').ElementAtOrDefault(2), StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.File.StartsWith("preview_")).ThenByDescending(SortKey, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<LiteBuild?> Lite(string game, CancellationToken token)
    {
        if (!Version.TryParse(game, out var v) || v < new Version(1, 7) || v >= new Version(1, 13)) return null;
        const string path = "com/mumfrey/liteloader/";
        var json = JsonNode.Parse(await Http.GetStringAsync($"{Mirror}/maven/{path}versions.json", token).ConfigureAwait(false));
        var group = json?["versions"]?[game];
        var entry = (group?["artefacts"] ?? group?["snapshots"])?["com.mumfrey:liteloader"]?["latest"];
        if (entry == null) return null;
        string version = entry.Field("version"), md5 = entry.Field("md5"), file = entry.Field("file");
        string[] libs = entry["libraries"].Rows().Select(row => row.Field("name")).ToArray();
        if (entry.Field("tweakClass") != LiteTweaker || !version.StartsWith(game, StringComparison.Ordinal) ||
            !Regex.IsMatch(version, @"\A[0-9.]+(?:_[0-9]+|-SNAPSHOT)?\z") ||
            file != $"liteloader-{version.Split('_')[0]}.jar" || md5.Length != 32 || !md5.All(Uri.IsHexDigit) ||
            !libs.Any(l => l.StartsWith("net.minecraft:launchwrapper:")) || !libs.All(Dependency))
            throw new InvalidDataException("Invalid LiteLoader metadata");
        return new(game, version, file, md5, libs, $"{Mirror}/maven/{path}{version.Split('_')[0]}/{file}");
    }

    private static bool Dependency(string name) => name is "net.minecraft:launchwrapper:1.9" or
        "net.minecraft:launchwrapper:1.11" or Wrapper or "org.ow2.asm:asm-all:4.1" or
        "org.ow2.asm:asm-all:5.0.3" or "org.ow2.asm:asm-all:5.2";

    private static string Relative(string name)
    {
        string[] p = name.Split(':');
        return $"{p[0].Replace('.', '/')}/{p[1]}/{p[2]}/{p[1]}-{p[2]}.jar";
    }

    // The source manifest supplies an MD5 for LiteLoader and no digest for OptiFine.
    // Verify the expected archive structure and size as well. The calculated SHA-1
    // in the profile lets GameEngine recheck locally installed libraries on repair.
    private static async Task<string> Download(string url, string path, string? md5, string? sha1,
        string? marker, int minSize, CancellationToken token)
    {
        byte[] data = await Http.GetByteArrayAsync(url, token).ConfigureAwait(false);
        string actual = Convert.ToHexString(SHA1.HashData(data));
        if (data.Length < minSize || md5 != null && !Convert.ToHexString(MD5.HashData(data)).Equals(md5, StringComparison.OrdinalIgnoreCase)
            || sha1 != null && !actual.Equals(sha1, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("File verification failed: " + Path.GetFileName(path));
        using (var zip = new ZipArchive(new MemoryStream(data, writable: false)))
        {
            if (zip.Entries.Count is < 1 or > 100000 || marker != null && zip.GetEntry(marker) == null ||
                marker == null && !zip.Entries.Any(x => x.FullName is "optifine/Installer.class" or "optifine/OptiFineTweaker.class"))
                throw new InvalidDataException("Invalid archive: " + Path.GetFileName(path));
        }
        if (File.Exists(path))
        {
            if (actual.Equals(await ResourceFiles.Sha1(path, token), StringComparison.OrdinalIgnoreCase)) return actual;
            throw new IOException("File exists: " + path);
        }
        string temporary = ResourceFiles.TempIn(Path.GetDirectoryName(path)!);
        try
        {
            await File.WriteAllBytesAsync(temporary, data, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path);
        }
        finally { File.Delete(temporary); }
        return actual;
    }

    internal static async Task Apply(string root, string stage, JsonObject profile, LiteBuild? lite, OptBuild? opt,
        bool asMod, CancellationToken token)
    {
        var libs = new JsonArray();
        async Task Add(string coordinate, string url, string? md5, string? sha1, string marker, int minSize)
        {
            string relative = Relative(coordinate);
            string file = ResourceFiles.Resolve(root, "libraries/" + relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string hash = await Download(url, file, md5, sha1, marker, minSize, token).ConfigureAwait(false);
            libs.Add(new JsonObject
            {
                ["name"] = coordinate, ["downloads"] = new JsonObject { ["artifact"] = new JsonObject
                {
                    ["path"] = relative, ["url"] = url, ["sha1"] = hash, ["size"] = new FileInfo(file).Length
                }}
            });
        }
        if (opt != null && asMod)
        {
            string folder = ResourceFiles.DirectoryFor(stage, lite == null ? "mods" : "mods/" + lite.Game);
            await Download(opt.Url, ResourceFiles.Resolve(folder, opt.File), null, null, null, 64 * 1024, token);
        }
        if (lite == null && (opt == null || asMod)) return;
        foreach (string name in lite?.Libraries ?? [Wrapper])
        {
            bool wrapper = name.StartsWith("net.minecraft:");
            string url = (wrapper ? Vanilla : Maven) + Relative(name);
            string hash = (await Http.GetStringAsync(url + ".sha1", token).ConfigureAwait(false)).Trim().Split(' ')[0];
            if (hash.Length != 40 || !hash.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid library checksum");
            await Add(name, url, null, hash, wrapper ? "net/minecraft/launchwrapper/Launch.class" : "org/objectweb/asm/ClassReader.class", 1024);
        }
        if (lite != null)
            await Add("com.mumfrey:liteloader:" + lite.Version, lite.Url, lite.Digest, null,
                "com/mumfrey/liteloader/launch/LiteLoaderTweaker.class", 64 * 1024);
        else if (opt != null)
            await Add("optifine:OptiFine:" + Path.GetFileNameWithoutExtension(opt.File).Replace("preview_", "").Replace("OptiFine_", ""),
                opt.Url, null, null, "optifine/OptiFineTweaker.class", 300 * 1024);
        profile["libraries"] = libs;
        profile["mainClass"] = "net.minecraft.launchwrapper.Launch";
        profile["minimumLauncherVersion"] = 18;
        profile["arguments"] = new JsonObject { ["game"] = new JsonArray("--tweakClass", lite != null ? LiteTweaker : "optifine.OptiFineTweaker") };
    }
}
