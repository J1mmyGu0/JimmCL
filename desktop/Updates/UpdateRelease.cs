using System.Reflection;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Updates;

internal sealed record UpdateAsset(string Name, string Url, long Size, string? Digest);

internal sealed record UpdateReleaseInfo(string Tag, string Version, string PageUrl, string Owner,
    string Repository, string Notes, IReadOnlyList<UpdateAsset> Assets)
{
    // Set only by the parser for the explicitly selected API. An asset URL never selects its own trust domain.
    internal bool FromGitCode { get; init; }
}

internal sealed record UpdateCandidate(UpdateReleaseInfo Release, UpdateAsset Archive,
    UpdateAsset Checksum, string Platform, string Sha256)
{
    internal bool IsWindowsExe => Platform.StartsWith("win-", StringComparison.Ordinal) &&
        Archive.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
}

internal sealed class UpdatePlatform
{
    private static readonly UpdatePlatform[] Supported =
    [
        new("win-x64", ["win-x64", "windows-x64", "win-amd64", "windows-amd64", "windows-x86_64"]),
        new("win-arm64", ["win-arm64", "windows-arm64", "win-aarch64", "windows-aarch64"]),
        new("win-x86", ["win-x86", "windows-x86"]),
        new("linux-x64", ["linux-x64", "linux-amd64", "linux-x86_64"]),
        new("linux-arm64", ["linux-arm64", "linux-aarch64"]),
        new("linux-arm", ["linux-arm"]),
        new("osx-x64", ["osx-x64", "macos-x64", "mac-x64", "osx-x86_64", "macos-x86_64"]),
        new("osx-arm64", ["osx-arm64", "macos-arm64", "mac-arm64", "osx-aarch64", "macos-aarch64"])
    ];

    private UpdatePlatform(string id, string[] aliases)
    {
        Id = id;
        Aliases = aliases;
    }

    public string Id { get; }
    private string[] Aliases { get; }

    public static UpdatePlatform? Current()
    {
        string? os = OperatingSystem.IsWindows() ? "win" :
            OperatingSystem.IsMacOS() ? "osx" :
            OperatingSystem.IsLinux() ? "linux" : null;
        string? arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            Architecture.Arm => "arm",
            _ => null
        };
        if (os is null || arch is null) return null;
        string id = os + "-" + arch;
        return ForId(id);
    }

    internal static UpdatePlatform? ForId(string id) => Supported.FirstOrDefault(platform => platform.Id == id);

    public static bool MatchesAsset(string assetName, UpdatePlatform current)
    {
        bool hasCurrent = current.Aliases.Any(alias => HasToken(assetName, alias));
        if (!hasCurrent) return false;
        foreach (var platform in Supported)
        {
            if (ReferenceEquals(platform, current)) continue;
            if (platform.Aliases.Any(alias => HasToken(assetName, alias))) return false;
        }
        return true;
    }

    private static bool HasToken(string text, string token)
    {
        int index = 0;
        while (index < text.Length)
        {
            int found = text.IndexOf(token, index, StringComparison.OrdinalIgnoreCase);
            if (found < 0) return false;
            int end = found + token.Length;
            bool left = found == 0 || !char.IsLetterOrDigit(text[found - 1]);
            bool right = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (left && right) return true;
            index = end;
        }
        return false;
    }
}

internal static class UpdateReleaseParser
{
    internal const string RepositoryId = "1495679693";
    internal const string LatestReleaseUrl = "https://api.github.com/repositories/" + RepositoryId + "/releases/latest";
    internal const string DefaultReleasesUrl = "https://github.com/J1mmyGu0/JimmCL/releases";
    internal const string GitCodeLatestUrl = "https://api.gitcode.com/api/v5/repos/J1mmyGu0/JimmCL/releases/latest";
    internal const string GitCodeReleasesUrl = "https://gitcode.com/J1mmyGu0/JimmCL/releases";
    internal const long MaxArchiveSize = 1024L * 1024 * 1024;

    private static readonly Regex StableTag = new(@"\Av([0-9]+)\.([0-9]+)\.([0-9]+)\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex VersionText = new(@"\A[0-9]+\.[0-9]+\.[0-9]+\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex DigestText = new(@"\Asha256:[a-fA-F0-9]{64}\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex ChecksumLine = new(@"\A(?:sha256:)?([0-9a-fA-F]{64})(?:[ \t]+\*?(.+?))?[ \t]*\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static string CurrentVersion()
    {
        var assembly = typeof(UpdateService).Assembly;
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string normalized = NormalizeVersion(informational);
        if (normalized.Length > 0) return normalized;
        var version = assembly.GetName().Version;
        if (version is null) return "0.0.0";
        return $"{Math.Max(0, version.Major)}.{Math.Max(0, version.Minor)}.{Math.Max(0, version.Build)}";
    }

    private static string NormalizeVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        string text = value.Trim();
        int metadata = text.IndexOf('+');
        if (metadata >= 0) text = text[..metadata];
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        // Keep the edition suffix for display. StableTag and ReleaseOrder must stay numeric-only.
        if (Regex.IsMatch(text, @"\A[0-9]+\.[0-9]+\.[0-9]+(?:r|-pre\.[0-9]+)\z", RegexOptions.CultureInvariant))
            return text;
        int preRelease = text.IndexOf('-');
        if (preRelease > 0) text = text[..preRelease];
        var match = Regex.Match(text, @"\A([0-9]+)\.([0-9]+)\.([0-9]+)(?:\.0)?\z", RegexOptions.CultureInvariant);
        return match.Success ? $"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}" : "";
    }

    internal static Version? ReleaseOrder(string? text)
    {
        if (text is null || !VersionText.IsMatch(text)) return null;
        string[] parts = text.Split('.');
        if (!int.TryParse(parts[0], out int major) || !int.TryParse(parts[1], out int minor) ||
            !int.TryParse(parts[2], out int patch)) return null;
        return parts[2].StartsWith('0') ? new Version(major, minor, 0, patch) : new Version(major, minor, patch, 0);
    }

    internal static bool IsNewerVersion(string candidate, string installed)
    {
        var next = ReleaseOrder(candidate);
        // A final release supersedes a preview with the same numeric version.
        // Only stable candidates pass ReleaseOrder.
        var preview = Regex.Match(installed, @"\A([0-9]+\.[0-9]+\.[0-9]+)-pre\.[0-9]+\z", RegexOptions.CultureInvariant);
        var current = ReleaseOrder(preview.Success ? preview.Groups[1].Value : installed);
        return next is not null && current is not null && (next > current || preview.Success && next == current);
    }

    internal static UpdateReleaseInfo? ParseLatest(string json, string currentVersion) =>
        ParseRelease(json, currentVersion, gitCode: false);

    internal static UpdateReleaseInfo? ParseGitCodeLatest(string json, string currentVersion) =>
        ParseRelease(json, currentVersion, gitCode: true);

    private static UpdateReleaseInfo? ParseRelease(string json, string currentVersion, bool gitCode)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Invalid release metadata");
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;
        string tag = Str(root, "tag_name") ?? "";
        if (!StableTag.IsMatch(tag)) return null;
        var assets = new List<UpdateAsset>();
        if (root["assets"] is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is not JsonObject asset) throw new InvalidDataException("Invalid release asset");
                string name = Str(asset, "name") ?? "";
                if (!IsValidAssetName(name)) throw new InvalidDataException("Invalid release asset name");
                string url = Str(asset, "browser_download_url") ?? "";
                long size = Long(asset, "size");
                if (size < 0) throw new InvalidDataException("Invalid release asset size");
                string? digest = Str(asset, "digest");
                assets.Add(new UpdateAsset(name, url, size, digest));
            }
        }
        else if (root["assets"] is not null)
            throw new InvalidDataException("Invalid release assets");

        string pageText = Str(root, "html_url") ?? "";
        if (gitCode)
        {
            // GitCode v5 may omit html_url. Construct it from the pinned repository, never from metadata.
            string expectedPage = GitCodeReleasesUrl + "/tag/" + tag;
            if (pageText.Length > 0 && !string.Equals(pageText, expectedPage, StringComparison.Ordinal))
                throw new InvalidDataException("Invalid GitCode release identity");
            if (!IsNewerVersion(tag[1..], currentVersion)) return null;
            return new UpdateReleaseInfo(tag, tag[1..], expectedPage, "J1mmyGu0", "JimmCL",
                Str(root, "body") ?? "", assets) { FromGitCode = true };
        }
        if (string.IsNullOrWhiteSpace(pageText))
        {
            foreach (var asset in assets)
            {
                if (TryReadGitHubReleasePath(asset.Url, tag, out string owner, out string repository))
                {
                    pageText = $"https://github.com/{owner}/{repository}/releases/tag/{tag}";
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(pageText))
            pageText = DefaultReleasesUrl.TrimEnd('/') + "/tag/" + tag;
        if (!Uri.TryCreate(pageText, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps ||
            !page.IsDefaultPort || page.Host != "github.com" || page.UserInfo.Length > 0 ||
            page.Query.Length > 0 || page.Fragment.Length > 0)
            throw new InvalidDataException("Invalid release page address");
        string[] segments = page.AbsolutePath.Split('/');
        if (segments.Length != 6 || segments[1].Length == 0 || segments[2].Length == 0 ||
            segments[3] != "releases" || segments[4] != "tag" || segments[5] != tag)
            throw new InvalidDataException("Invalid release identity");
        string version = tag[1..];
        if (!IsNewerVersion(version, currentVersion)) return null;

        return new UpdateReleaseInfo(tag, version, page.AbsoluteUri, segments[1], segments[2],
            Str(root, "body") ?? "", assets);
    }

    private static bool TryReadGitHubReleasePath(string url, string tag, out string owner, out string repository)
    {
        owner = "";
        repository = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsDefaultPort || uri.Host != "github.com" || uri.UserInfo.Length > 0 ||
            uri.Query.Length > 0 || uri.Fragment.Length > 0) return false;
        string[] segments = uri.AbsolutePath.Split('/');
        if (segments.Length != 7 || segments[1].Length == 0 || segments[2].Length == 0 ||
            segments[3] != "releases" || segments[4] != "download" || segments[5] != tag ||
            segments[6].Length == 0) return false;
        owner = segments[1];
        repository = segments[2];
        return true;
    }

    internal static UpdateCandidate? MatchCandidate(UpdateReleaseInfo release, UpdatePlatform platform)
    {
        bool windows = platform.Id.StartsWith("win-", StringComparison.Ordinal);
        // The public Windows build has always used one unsuffixed x64 EXE.
        // Never install an alternate edition, Windows ZIP or source archive.
        var matches = release.Assets.Where(asset => windows
            ? platform.Id == "win-x64" && asset.Name == $"JimmCL-{release.Tag}.exe"
            : IsCompatibleArchive(asset.Name, release.Tag, release.Version, platform)).ToList();
        if (matches.Count > 1) throw new InvalidDataException("Ambiguous platform update asset");
        if (matches.Count == 0) return null;

        var archive = matches[0];
        if (archive.Size <= 0 || archive.Size > MaxArchiveSize)
            throw new InvalidDataException("Invalid update archive size");
        string fullSidecar = archive.Name + ".sha256";
        string shortSidecar = Path.GetFileNameWithoutExtension(archive.Name) + ".sha256";
        var sidecars = release.Assets
            .Where(asset => windows
                ? asset.Name == "SHA256SUMS.txt"
                : asset.Name == fullSidecar || asset.Name == shortSidecar)
            .ToList();
        if (sidecars.Count != 1)
            throw new InvalidDataException("The update requires exactly one matching SHA-256 asset");
        var checksum = sidecars[0];
        if (checksum.Size < 0 || checksum.Size > 4096)
            throw new InvalidDataException("Invalid SHA-256 asset size");
        ValidateAssetUrl(release, archive);
        ValidateAssetUrl(release, checksum);

        string? inlineDigest = null;
        if ((release.FromGitCode || windows) && string.IsNullOrEmpty(archive.Digest))
            throw new InvalidDataException("Release metadata has no SHA-256 digest");
        if (!string.IsNullOrEmpty(archive.Digest))
        {
            if (!DigestText.IsMatch(archive.Digest))
                throw new InvalidDataException("Invalid update SHA-256 digest");
            inlineDigest = archive.Digest[7..].ToLowerInvariant();
        }
        return new UpdateCandidate(release, archive, checksum, platform.Id, inlineDigest ?? "");
    }

    private static bool IsCompatibleArchive(string name, string tag, string version, UpdatePlatform platform)
    {
        if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
        if (!(name.StartsWith("JimmCL-", StringComparison.OrdinalIgnoreCase) ||
              name.StartsWith("JimmCL.", StringComparison.OrdinalIgnoreCase) ||
              name.StartsWith("JimmCL_", StringComparison.OrdinalIgnoreCase))) return false;
        if (!UpdatePlatform.MatchesAsset(name, platform)) return false;
        return HasToken(name, tag) || HasToken(name, version);
    }

    private static bool HasToken(string text, string token)
    {
        int index = 0;
        while (index < text.Length)
        {
            int found = text.IndexOf(token, index, StringComparison.OrdinalIgnoreCase);
            if (found < 0) return false;
            int end = found + token.Length;
            bool left = found == 0 || !char.IsLetterOrDigit(text[found - 1]);
            bool right = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (left && right) return true;
            index = end;
        }
        return false;
    }

    internal static string ParseChecksum(string text, string expectedFileName)
    {
        string normalized = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        string[] lines = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != 1) throw new InvalidDataException("Invalid SHA-256 file");
        var match = ChecksumLine.Match(lines[0]);
        if (!match.Success) throw new InvalidDataException("Invalid SHA-256 file");
        string fileName = match.Groups[2].Success ? match.Groups[2].Value.Trim() : "";
        if ((fileName.Length > 0 || expectedFileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) &&
            !string.Equals(fileName, expectedFileName, StringComparison.Ordinal))
            throw new InvalidDataException("SHA-256 file names another asset");
        return match.Groups[1].Value.ToLowerInvariant();
    }

    private static void ValidateAssetUrl(UpdateReleaseInfo release, UpdateAsset asset)
    {
        if (release.FromGitCode)
        {
            // Separate from GitHub, whose numeric repository ID can survive an owner/repository rename.
            string gitCodeAsset = $"{GitCodeReleasesUrl}/download/{release.Tag}/{Uri.EscapeDataString(asset.Name)}";
            if (release.Owner != "J1mmyGu0" || release.Repository != "JimmCL" ||
                !string.Equals(asset.Url, gitCodeAsset, StringComparison.Ordinal))
                throw new InvalidDataException("Invalid GitCode release attachment");
            return;
        }
        if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsDefaultPort || uri.Host != "github.com" || uri.UserInfo.Length > 0 ||
            uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new InvalidDataException("Invalid update attachment address");
        string expected = $"/{release.Owner}/{release.Repository}/releases/download/{release.Tag}/{Uri.EscapeDataString(asset.Name)}";
        if (!string.Equals(uri.AbsolutePath, expected, StringComparison.Ordinal))
            throw new InvalidDataException("Update attachment belongs to another release");
    }

    private static bool IsValidAssetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 240) return false;
        if (name.IndexOfAny(['/', '\\', '\0']) >= 0) return false;
        if (name.Any(char.IsControl)) return false;
        return name != "." && name != "..";
    }

    private static string? Str(JsonObject node, string name)
    {
        var value = node[name];
        if (value is null) return null;
        if (value is JsonValue json && json.TryGetValue<string>(out var text)) return text;
        throw new InvalidDataException("Invalid release field: " + name);
    }

    private static bool Bool(JsonObject node, string name)
    {
        var value = node[name];
        if (value is null) return false;
        if (value is JsonValue json && json.TryGetValue<bool>(out var flag)) return flag;
        throw new InvalidDataException("Invalid release field: " + name);
    }

    private static long Long(JsonObject node, string name)
    {
        var value = node[name];
        if (value is null) return 0;
        if (value is JsonValue json && json.TryGetValue<long>(out var number)) return number;
        if (value is JsonValue integer && integer.TryGetValue<int>(out var small)) return small;
        if (value is JsonValue text && long.TryParse(text.ToString(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var parsed)) return parsed;
        throw new InvalidDataException("Invalid release field: " + name);
    }

    internal static string? SelectReleaseNotes(string? body, string language)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        string text = body.Replace("\r\n", "\n").Replace('\r', '\n');
        var sections = Regex.Split(text,
            @"(?m)^[ \t]*(?:简体|简体中文|繁體|繁體中文|中文)[：:][ \t]*");
        var headers = Regex.Matches(text, @"(?m)^[ \t]*(简体|简体中文|繁體|繁體中文|中文)[：:]");
        string? simplified = null, traditional = null;
        static string Clean(string value) =>
            Regex.Replace(value, @"(?m)^[ \t]*Removed Herobrine[^\n]*$", "").Trim();
        for (int i = 0; i < headers.Count; i++)
        {
            string section = i + 1 < sections.Length ? sections[i + 1] : "";
            if (headers[i].Groups[1].Value.StartsWith("繁體", StringComparison.Ordinal))
                traditional = Clean(section);
            else simplified = Clean(section);
        }
        string baseline = Clean(sections[0]);
        string notes = language == "zh-TW" ? traditional ?? simplified ?? baseline :
            language == "zh-CN" ? simplified ?? traditional ?? baseline : baseline;
        if (string.IsNullOrWhiteSpace(notes)) return null;
        notes = Regex.Replace(notes, @"\[(?<label>[^\]\r\n]+)\]\(https?://[^)\s]+\)", "${label}");
        int lineCount = notes.Count(character => character == '\n') + 1;
        var lines = notes.Split('\n').Take(10).ToArray();
        notes = string.Join("\n", lines);
        if (notes.Length > 720) return notes[..720].TrimEnd() + "…";
        return lines.Length < lineCount ? notes + "…" : notes;
    }
}
