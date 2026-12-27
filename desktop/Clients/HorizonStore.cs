using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Clients;

// Isolated Horizon storage, catalog, archive validation, instances and Mod
// management. This is a C# port of the original JimmCL HorizonIntegration.vb;
// all files stay under the JimmCL data folder's .horizionminecraft directory.
internal sealed partial class HorizonStore
{
    public const string ReleasesAddress = "https://dl.playhorizon.dev/dist/releases.json";
    public const string RegistryAddress = "https://dl.playhorizon.dev/dist/registry.json";
    public const string ReleaseBaseAddress = "https://dl.playhorizon.dev/{tag}/{file}";
    public const string RegistryBaseAddress = "https://dl.playhorizon.dev/mods/{tag}/{file}";
    private static readonly TimeSpan CacheFreshness = TimeSpan.FromMinutes(10);
    private static readonly Regex ModIdPattern = new(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,95}\z", RegexOptions.Compiled);
    private static readonly Regex SafeJsonNumber = new(@"^[ \t]*[-+]?(?:\d+(?:\.\d*)?|\.\d+)", RegexOptions.Compiled);
    private readonly DesktopContext context;

    public string Root { get; }
    public string VersionsDir { get; }
    public string ResourcesDir { get; }
    public string GameDir { get; }
    public string CacheDir { get; }

    public HorizonStore(DesktopContext context)
    {
        this.context = context;
        string data = string.IsNullOrWhiteSpace(context.Data) ? context.Root : context.Data;
        Root = Path.GetFullPath(Path.Combine(data, ".horizionminecraft"))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        VersionsDir = Path.Combine(Root, "versions");
        ResourcesDir = Path.Combine(Root, "resources");
        GameDir = Path.Combine(Root, "game");
        CacheDir = Path.Combine(Root, "cache");
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string Text(JsonNode? node, string key) =>
        node is JsonObject obj ? obj[key]?.ToString() ?? "" : "";

    private static long ToLong(JsonNode? node)
    {
        if (node is null) return 0;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<long>(out long integer)) return integer;
            if (value.TryGetValue<double>(out double number) && !double.IsNaN(number) && !double.IsInfinity(number))
                return (long)Math.Truncate(number);
        }
        string text = node.ToString();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
            !double.IsNaN(parsed) && !double.IsInfinity(parsed))
            return (long)Math.Truncate(parsed);
        Match match = SafeJsonNumber.Match(text);
        if (match.Success && double.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double leading) &&
            !double.IsNaN(leading) && !double.IsInfinity(leading))
            return (long)Math.Truncate(leading);
        return 0;
    }

    private static int ToInt(JsonNode? node)
    {
        long value = ToLong(node);
        return value > int.MaxValue ? int.MaxValue : value < int.MinValue ? int.MinValue : (int)value;
    }

    public static JsonObject DecodeEnvelope(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("The Horizon list is empty.");
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(text); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException)
        {
            throw new InvalidDataException("The Horizon list is not valid JSON.", ex);
        }
        if (parsed is not JsonObject envelope) throw new InvalidDataException("The Horizon list is not a JSON object.");
        if (envelope["payload"] is not JsonValue payloadValue || !payloadValue.TryGetValue<string>(out string? payload) ||
            payload is null)
            throw new InvalidDataException("The Horizon list has no payload.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(payload); }
        catch (FormatException ex) { throw new InvalidDataException("The Horizon list payload is not base64.", ex); }
        JsonNode? inner = JsonNode.Parse(Encoding.UTF8.GetString(bytes));
        return inner as JsonObject ?? throw new InvalidDataException("The Horizon payload is not a JSON object.");
    }

    private static string FillAddress(string? baseAddress, string tag, string file)
    {
        if (string.IsNullOrWhiteSpace(baseAddress) || !baseAddress.Contains("{tag}") || !baseAddress.Contains("{file}"))
            baseAddress = ReleaseBaseAddress;
        string result = baseAddress.Replace("{tag}", Uri.EscapeDataString(tag)).Replace("{file}", Uri.EscapeDataString(file));
        if (!Uri.TryCreate(result, UriKind.Absolute, out Uri? address) ||
            address.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(address.Host, "dl.playhorizon.dev", StringComparison.OrdinalIgnoreCase) ||
            !address.IsDefaultPort || address.UserInfo.Length != 0)
            throw new InvalidDataException("Horizon list names an untrusted download host.");
        return address.AbsoluteUri;
    }

    private static List<string> ReadListBases(JsonObject payload)
    {
        var result = new List<string>();
        if (payload["bases"] is JsonArray bases)
        {
            foreach (JsonNode? item in bases)
            {
                string text = item?.ToString().Trim() ?? "";
                if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) result.Add(text);
            }
        }
        if (result.Count == 0) result.Add(ReleaseBaseAddress);
        return result;
    }

    private async Task<string> GetTextAsync(string address, int maxBytes, CancellationToken ct)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Horizon requests must use HTTPS.");
        using HttpResponseMessage response = await context.Http
            .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength.GetValueOrDefault() > maxBytes)
            throw new InvalidDataException("The Horizon response is too large.");
        await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var memory = new MemoryStream();
        byte[] chunk = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), ct).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > maxBytes) throw new InvalidDataException("The Horizon response is too large.");
            memory.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(memory.ToArray());
    }

    private static string ExtendedPath(string value)
    {
        string full = Path.GetFullPath(value);
        if (!OperatingSystem.IsWindows()) return full;
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) return full;
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + full[2..];
        return @"\\?\" + full;
    }

    private static async Task<string> Sha256FileAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(ExtendedPath(path), FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        byte[] hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task<string> Sha1FileAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(ExtendedPath(path), FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        byte[] hash = await SHA1.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string Sha256File(string path)
    {
        using var stream = new FileStream(ExtendedPath(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string Sha1File(string path)
    {
        using var stream = new FileStream(ExtendedPath(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA1.HashData(stream)).ToLowerInvariant();
    }

    private static void WriteTextAtomic(string path, string text)
    {
        string? folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        string part = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(part, text, new UTF8Encoding(false));
            File.Move(part, path, true);
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
        }
    }

    private static bool IsFresh(string path)
    {
        try
        {
            return File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < CacheFreshness;
        }
        catch
        {
            return false;
        }
    }

    public async Task<long> DownloadVerifiedAsync(string address, string destination, long expectedSize,
        string expectedHash, string hashName, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? addressUri) ||
            (addressUri.Scheme != Uri.UriSchemeHttps &&
             !(addressUri.IsLoopback && addressUri.Scheme == Uri.UriSchemeHttp)))
            throw new InvalidDataException("Horizon downloads must use HTTPS.");
        string? folder = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        string part = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            long total = 0;
            using (HttpResponseMessage response = await context.Http
                .GetAsync(addressUri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                long? announced = response.Content.Headers.ContentLength;
                if (announced.HasValue && expectedSize >= 0 && announced.Value != expectedSize)
                    throw new InvalidDataException("Horizon download size does not match the catalog.");
                await using Stream source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var output = new FileStream(ExtendedPath(part), FileMode.Create, FileAccess.Write,
                    FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (expectedSize >= 0 && total > expectedSize)
                        throw new InvalidDataException("Horizon download is larger than the catalog says.");
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    progress?.Report((total, expectedSize));
                }
            }
            if (expectedSize >= 0 && total != expectedSize)
                throw new InvalidDataException("Horizon download is incomplete.");
            string actual = string.Equals(hashName, "SHA1", StringComparison.OrdinalIgnoreCase)
                ? await Sha1FileAsync(part, ct).ConfigureAwait(false)
                : await Sha256FileAsync(part, ct).ConfigureAwait(false);
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Horizon download checksum mismatch.");
            ct.ThrowIfCancellationRequested();
            File.Move(ExtendedPath(part), ExtendedPath(destination), true);
            return total;
        }
        catch
        {
            try { if (File.Exists(ExtendedPath(part))) File.Delete(ExtendedPath(part)); } catch { }
            throw;
        }
    }

    // ---- Version catalog -------------------------------------------------

    private static HarmonyCatalogBases GetReleaseBase(JsonObject payload)
    {
        var bases = ReadListBases(payload);
        string? baseAddress = bases.FirstOrDefault(value => value.Contains("{file}")) ?? ReleaseBaseAddress;
        return new HarmonyCatalogBases(bases, baseAddress);
    }

    private sealed record HarmonyCatalogBases(List<string> Bases, string BaseAddress);

    internal static List<HorizonRelease> ParseReleases(JsonObject payload)
    {
        HorizonPlatform platform = HorizonPlatform.Current;
        var bases = GetReleaseBase(payload);
        var result = new List<HorizonRelease>();
        if (payload["tags"] is not JsonArray tags) return result;
        foreach (JsonNode? node in tags)
        {
            if (node is not JsonObject token) continue;
            string tag = Text(token, "tag");
            string minecraft = Text(token, "minecraft");
            if (!ValidTag(tag) || !ValidTag(minecraft)) continue;
            if (token["files"] is not JsonArray files) continue;
            var fileObjects = files.OfType<JsonObject>().ToList();
            JsonObject? archive = null;
            string archiveName = "";
            foreach (JsonObject file in fileObjects)
            {
                string name = Text(file, "name");
                if (!platform.MatchesArchiveName(name)) continue;
                archive = file;
                archiveName = name;
                break;
            }
            if (archive is null)
            {
                JsonObject? otherPlatform = fileObjects.FirstOrDefault(file => platform.IsKnownArchiveName(Text(file, "name")));
                if (otherPlatform is not null)
                {
                    string title = Text(token, "title");
                    if (string.IsNullOrWhiteSpace(title)) title = tag;
                    string otherName = Text(otherPlatform, "name");
                    string otherSha = Text(otherPlatform, "sha256").ToLowerInvariant();
                    long otherSize = ToLong(otherPlatform["size"]);
                    result.Add(new HorizonRelease(tag, title, minecraft, otherName, "", otherSha, otherSize,
                        title.Contains("legacy", StringComparison.OrdinalIgnoreCase), false,
                        Text(token, "sums"), false));
                    continue;
                }
                // Retired nightlies may list only sdk.json. Never use the SDK as a game package.
                if (tag.StartsWith("nightly-", StringComparison.OrdinalIgnoreCase))
                {
                    string title = Text(token, "title");
                    if (string.IsNullOrWhiteSpace(title)) title = tag;
                    result.Add(new HorizonRelease(tag, title, minecraft, "", "", "", 0, true, true,
                        Text(token, "sums"), true));
                }
                continue;
            }
            string sha = Text(archive, "sha256").ToLowerInvariant();
            long size = ToLong(archive["size"]);
            if (sha.Length != 64 || !sha.All(Uri.IsHexDigit) || size <= 0) continue;
            string displayTitle = Text(token, "title");
            if (string.IsNullOrWhiteSpace(displayTitle)) displayTitle = tag;
            string url = FillAddress(bases.BaseAddress, tag, archiveName);
            result.Add(new HorizonRelease(tag, displayTitle, minecraft, archiveName, url, sha, size,
                displayTitle.Contains("legacy", StringComparison.OrdinalIgnoreCase), false,
                Text(token, "sums"), true));
        }
        return result;
    }

    private async Task<List<HorizonRelease>> ResolveCatalogAsync(JsonObject payload, CancellationToken ct)
    {
        var releases = ParseReleases(payload);
        string downloads = Path.Combine(CacheDir, "downloads");
        if (!Directory.Exists(downloads)) return releases;
        HorizonPlatform platform = HorizonPlatform.Current;
        for (int index = 0; index < releases.Count; index++)
        {
            HorizonRelease entry = releases[index];
            if (!entry.Archived) continue;
            try
            {
                if (!Directory.EnumerateFiles(downloads, entry.Tag + "-*.zip").Any()) continue;
                string expected = entry.ChecksumsHash;
                if (string.IsNullOrEmpty(expected) || expected.Length != 64 || !expected.All(Uri.IsHexDigit)) continue;
                string sumsFile = Path.Combine(downloads, entry.Tag + "-SHA256SUMS");
                string sums;
                if (File.Exists(sumsFile) &&
                    string.Equals(Sha256File(sumsFile), expected, StringComparison.OrdinalIgnoreCase))
                    sums = File.ReadAllText(sumsFile);
                else
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    sums = await GetTextAsync(FillAddress(ReleaseBaseAddress, entry.Tag, "SHA256SUMS"), 65536,
                        timeout.Token).ConfigureAwait(false);
                    byte[] sumsBytes = Encoding.UTF8.GetBytes(sums);
                    string actual = Convert.ToHexString(SHA256.HashData(sumsBytes));
                    if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) continue;
                    WriteTextAtomic(sumsFile, sums);
                }
                foreach (string candidate in platform.ArchiveNames)
                {
                    Match match = Regex.Match(sums,
                        "(?m)^([0-9a-fA-F]{64})[ \\t]+[*]?" + Regex.Escape(candidate) + "\\r?$");
                    if (!match.Success) continue;
                    string digest = match.Groups[1].Value.ToLowerInvariant();
                    string archive = Path.Combine(downloads, entry.Tag + "-" + digest.Substring(0, 12) + ".zip");
                    if (!File.Exists(archive) ||
                        !string.Equals(Sha256File(archive), digest, StringComparison.OrdinalIgnoreCase)) continue;
                    releases[index] = entry with
                    {
                        FileName = candidate,
                        Sha256 = digest,
                        Size = new FileInfo(archive).Length
                    };
                    break;
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Offline or invalid cache: keep this row visible without offering an install.
            }
        }
        return releases;
    }

    public async Task<List<HorizonRelease>> FetchCatalogAsync(bool force, CancellationToken ct)
    {
        string cache = Path.Combine(CacheDir, "horizon-releases.json");
        if (!force && IsFresh(cache))
        {
            try
            {
                JsonObject cachedPayload = DecodeEnvelope(File.ReadAllText(cache));
                return await ResolveCatalogAsync(cachedPayload, ct).ConfigureAwait(false);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
            }
        }
        try
        {
            string text = await GetTextAsync(ReleasesAddress, 1024 * 1024, ct).ConfigureAwait(false);
            var result = await ResolveCatalogAsync(DecodeEnvelope(text), ct).ConfigureAwait(false);
            if (result.Count == 0) throw new InvalidDataException("Horizon did not publish any game builds.");
            WriteTextAtomic(cache, text);
            return result;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            if (!File.Exists(cache)) throw;
            return await ResolveCatalogAsync(DecodeEnvelope(File.ReadAllText(cache)), ct).ConfigureAwait(false);
        }
    }

    public async Task<List<HorizonRelease>> FetchReleasesAsync(bool force, CancellationToken ct)
    {
        return (await FetchCatalogAsync(force, ct).ConfigureAwait(false))
            .Where(item => !item.Archived && item.SupportsCurrentPlatform).ToList();
    }

    internal static bool ValidTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || tag.Length > 96 || tag == "." || tag == "..") return false;
        return tag.All(ch => char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' || ch == '-');
    }

    // ---- Installed builds ------------------------------------------------

    private IEnumerable<string> InstalledFolders(string pattern = "*")
    {
        if (!Directory.Exists(VersionsDir)) return Enumerable.Empty<string>();
        HorizonPlatform platform = HorizonPlatform.Current;
        return Directory.EnumerateDirectories(VersionsDir, pattern)
            .Where(folder => !Path.GetFileName(folder).StartsWith(".", StringComparison.Ordinal) &&
                ValidTag(Path.GetFileName(folder)) &&
                File.Exists(Path.Combine(folder, platform.ClientBinary)) &&
                File.Exists(Path.Combine(folder, platform.PrepareBinary)) &&
                File.Exists(Path.Combine(folder, "research-lock.json")));
    }

    public bool HasInstalledBuild() => InstalledFolders().Any();

    public List<HorizonBuild> GetInstalledBuilds()
    {
        return InstalledFolders().Select(ReadInstalledBuild)
            .OrderByDescending(build => build.InstalledAtUtc)
            .ThenBy(build => build.Tag, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public HorizonBuild? GetInstalledBuild(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || !ValidTag(tag)) return null;
        string? folder = InstalledFolders(tag).FirstOrDefault(candidate =>
            string.Equals(Path.GetFileName(candidate), tag, StringComparison.OrdinalIgnoreCase));
        return folder is null ? null : ReadInstalledBuild(folder);
    }

    public List<HorizonBuild> GetInstancesForRelease(string buildTag)
    {
        if (string.IsNullOrWhiteSpace(buildTag)) return new List<HorizonBuild>();
        return GetInstalledBuilds()
            .Where(build => string.Equals(build.BuildTag, buildTag, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public HorizonBuild? GetPrimaryInstanceForRelease(string buildTag)
    {
        var matches = GetInstancesForRelease(buildTag);
        HorizonBuild? primary = matches.FirstOrDefault(build =>
            string.Equals(build.Tag, buildTag, StringComparison.OrdinalIgnoreCase));
        return primary ?? matches.OrderByDescending(build => build.InstalledAtUtc).FirstOrDefault();
    }

    private string ResolveGameDir(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return GameDir;
        try
        {
            if (Path.IsPathRooted(value)) return value;
            string relative = value.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            return Path.Combine(Root, relative);
        }
        catch
        {
            return GameDir;
        }
    }

    private HorizonBuild ReadInstalledBuild(string folder)
    {
        string tag = Path.GetFileName(folder);
        string name = tag;
        string minecraft = "";
        string buildTag = tag;
        string? gameDirValue = null;
        DateTime installed = Directory.GetCreationTimeUtc(folder);
        try
        {
            string metaPath = Path.Combine(folder, "jimm-horizon.json");
            if (File.Exists(metaPath))
            {
                if (JsonNode.Parse(File.ReadAllText(metaPath)) is JsonObject meta)
                {
                    string storedName = Text(meta, "name");
                    if (!string.IsNullOrWhiteSpace(storedName)) name = storedName;
                    string storedMinecraft = Text(meta, "minecraft");
                    if (!string.IsNullOrWhiteSpace(storedMinecraft)) minecraft = storedMinecraft;
                    string recordedBuildTag = Text(meta, "buildTag");
                    if (!string.IsNullOrWhiteSpace(recordedBuildTag)) buildTag = recordedBuildTag;
                    gameDirValue = meta["gameDir"]?.ToString();
                    if (long.TryParse(Text(meta, "installedAtUtcTicks"), out long ticks) && ticks > 0)
                        installed = new DateTime(ticks, DateTimeKind.Utc);
                }
            }
        }
        catch
        {
        }
        if (!ValidTag(buildTag)) buildTag = tag;
        if (string.IsNullOrWhiteSpace(minecraft))
        {
            try
            {
                JsonNode? lockRoot = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "research-lock.json")));
                minecraft = lockRoot?["minecraft"]?["version"]?.ToString() ?? "";
            }
            catch
            {
            }
        }
        return new HorizonBuild
        {
            Tag = tag,
            BuildTag = buildTag,
            Name = name,
            MinecraftVersion = minecraft,
            InstalledAtUtc = installed,
            VersionDir = folder,
            GameDir = ResolveGameDir(gameDirValue)
        };
    }

    public HorizonBuild SetDisplayName(string tag, string? displayName)
    {
        HorizonBuild build = GetInstalledBuild(tag) ??
            throw new InvalidOperationException("The Horizon build is not installed.");
        string name = displayName?.Trim() ?? "";
        if (name.Length == 0) name = build.Name;
        if (name.Length > 120) name = name.Substring(0, 120);
        string metaPath = Path.Combine(build.VersionDir, "jimm-horizon.json");
        JsonObject meta;
        try
        {
            meta = File.Exists(metaPath) && JsonNode.Parse(File.ReadAllText(metaPath)) is JsonObject existing
                ? existing : new JsonObject();
        }
        catch
        {
            meta = new JsonObject();
        }
        meta["name"] = name;
        meta["tag"] = build.Tag;
        meta["minecraft"] = build.MinecraftVersion;
        meta["installedAtUtcTicks"] = build.InstalledAtUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        WriteTextAtomic(metaPath, meta.ToJsonString());
        build.Name = name;
        return build;
    }

    private static void CopyVersionTree(string sourceDir, string destDir)
    {
        string sourceRoot = ExtendedPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string destRoot = ExtendedPath(destDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        Directory.CreateDirectory(destRoot);
        var pending = new Stack<string>();
        pending.Push(sourceRoot);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            foreach (string entry in Directory.GetFileSystemEntries(current))
            {
                string name = entry.Substring(current.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.IsNullOrEmpty(name)) continue;
                if (current == sourceRoot &&
                    (string.Equals(name, "game", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(name, "jimm-horizon.json", StringComparison.OrdinalIgnoreCase)))
                    continue;
                string target = Path.Combine(destRoot, name);
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.Directory) == FileAttributes.Directory)
                {
                    if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                    Directory.CreateDirectory(target);
                    pending.Push(entry);
                }
                else
                {
                    if (!TryCreateHardLink(target, entry)) File.Copy(entry, target, true);
                }
            }
        }
    }

    public HorizonBuild CreateInstance(HorizonBuild source, string? displayName = null)
    {
        HorizonBuild? origin = source is null ? null : GetInstalledBuild(source.Tag);
        if (origin is null) throw new InvalidOperationException("The Horizon build is not installed.");
        string baseTag = origin.BuildTag;
        string prefix = baseTag.Length > 72 ? baseTag.Substring(0, 72) : baseTag;
        int index = 1;
        string newTag;
        do
        {
            newTag = prefix + "-copy-" + index.ToString(CultureInfo.InvariantCulture);
            index++;
        }
        while (Directory.Exists(Path.Combine(VersionsDir, newTag)) || File.Exists(Path.Combine(VersionsDir, newTag)));
        var existing = GetInstalledBuilds();
        string chosenName = displayName?.Trim() ?? "";
        if (chosenName.Length == 0)
        {
            string baseName = origin.Name.Trim();
            int suffix = 1;
            do
            {
                string copyWord = context.T("副本", "Copy", "副本");
                chosenName = baseName + " " + copyWord +
                    (suffix > 1 ? " " + suffix.ToString(CultureInfo.InvariantCulture) : "");
                suffix++;
            }
            while (existing.Any(build => string.Equals(build.Name, chosenName, StringComparison.OrdinalIgnoreCase)));
        }
        if (chosenName.Length > 120) chosenName = chosenName.Substring(0, 120);
        string dest = Path.Combine(VersionsDir, newTag);
        try
        {
            CopyVersionTree(origin.VersionDir, dest);
            JsonObject? sourceMeta = null;
            try
            {
                string sourceMetaPath = Path.Combine(origin.VersionDir, "jimm-horizon.json");
                if (File.Exists(sourceMetaPath) && JsonNode.Parse(File.ReadAllText(sourceMetaPath)) is JsonObject obj)
                    sourceMeta = obj;
            }
            catch
            {
            }
            string gameRelative = "instances/" + newTag + "/game";
            Directory.CreateDirectory(Path.Combine(Root, "instances", newTag, "game"));
            var meta = new JsonObject
            {
                ["tag"] = newTag,
                ["buildTag"] = baseTag,
                ["name"] = chosenName,
                ["minecraft"] = origin.MinecraftVersion,
                ["sha256"] = sourceMeta is null ? "" : Text(sourceMeta, "sha256"),
                ["archive"] = sourceMeta is null ? HorizonPlatform.Current.ArchiveNames[0] : Text(sourceMeta, "archive"),
                ["gameDir"] = gameRelative,
                ["installedAtUtcTicks"] = DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture),
                ["copyOf"] = origin.Tag
            };
            WriteTextAtomic(Path.Combine(dest, "jimm-horizon.json"), meta.ToJsonString());
            return ReadInstalledBuild(dest);
        }
        catch
        {
            try { if (Directory.Exists(ExtendedPath(dest))) Directory.Delete(ExtendedPath(dest), true); } catch { }
            throw;
        }
    }

    public bool DeleteBuild(string tag)
    {
        HorizonBuild? build = GetInstalledBuild(tag);
        if (build is null) return false;
        string full = Path.GetFullPath(build.VersionDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string versionsFull = Path.GetFullPath(VersionsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
            Path.DirectorySeparatorChar;
        if (!(full + Path.DirectorySeparatorChar).StartsWith(versionsFull, PathComparison) ||
            !string.Equals(Path.GetFileName(full), build.Tag, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Refusing to delete a Horizon path outside the isolated versions folder.");
        string staging = Path.Combine(VersionsDir, ".deleting-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.Move(full, staging);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(context.T("删除 Horizon 版本失败：", "Could not delete Horizon version: ",
                "刪除 Horizon 版本失敗：") + ex.Message, ex);
        }
        try
        {
            if (Directory.Exists(ExtendedPath(staging))) Directory.Delete(ExtendedPath(staging), true);
        }
        catch
        {
        }
        var remainingSiblings = GetInstancesForRelease(build.BuildTag);
        if (remainingSiblings.Count == 0)
        {
            try
            {
                string prepared = Path.Combine(ResourcesDir, build.BuildTag);
                if (Directory.Exists(ExtendedPath(prepared))) Directory.Delete(ExtendedPath(prepared), true);
            }
            catch
            {
            }
            try
            {
                string downloads = Path.Combine(CacheDir, "downloads");
                if (Directory.Exists(downloads))
                {
                    foreach (string archive in Directory.GetFiles(downloads, build.BuildTag + "-*.zip"))
                    {
                        try { File.Delete(ExtendedPath(archive)); } catch { }
                    }
                }
            }
            catch
            {
            }
        }
        return true;
    }

    public string ReleaseArchivePath(HorizonRelease release)
    {
        if (release is null || !ValidTag(release.Tag))
            throw new ArgumentException("Invalid Horizon release tag.", nameof(release));
        if (string.IsNullOrWhiteSpace(release.Sha256) || release.Sha256.Length < 12)
            throw new ArgumentException("Invalid Horizon release checksum.", nameof(release));
        return Path.Combine(CacheDir, "downloads", release.Tag + "-" + release.Sha256.Substring(0, 12) + ".zip");
    }

    public bool IsReleaseArchiveValid(HorizonRelease release, string? archivePath = null)
    {
        try
        {
            archivePath ??= ReleaseArchivePath(release);
            return File.Exists(ExtendedPath(archivePath)) &&
                new FileInfo(ExtendedPath(archivePath)).Length == release.Size &&
                string.Equals(Sha256File(archivePath), release.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public async Task<HorizonBuild> InstallReleaseAsync(HorizonRelease release, string? displayName,
        IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        if (release is null || !ValidTag(release.Tag))
            throw new ArgumentException("Invalid Horizon release tag.", nameof(release));
        HorizonBuild? existing = GetInstalledBuild(release.Tag);
        if (existing is not null)
        {
            if (!string.IsNullOrWhiteSpace(displayName)) existing = SetDisplayName(existing.Tag, displayName);
            return existing;
        }
        if (!release.SupportsCurrentPlatform || !release.CanInstall)
            throw new PlatformNotSupportedException("No Horizon build is available for " +
                HorizonPlatform.Current.DisplayKey + ".");
        Directory.CreateDirectory(CacheDir);
        string archive = ReleaseArchivePath(release);
        if (!IsReleaseArchiveValid(release, archive))
        {
            if (release.Archived)
                throw new InvalidDataException(context.T("本地安装包不可用，请刷新版本列表。",
                    "The local installer is unavailable. Refresh the version list.",
                    "本機安裝包不可用，請重新整理版本清單。"));
            if (File.Exists(ExtendedPath(archive))) File.Delete(ExtendedPath(archive));
            await DownloadVerifiedAsync(release.DownloadUrl, archive, release.Size, release.Sha256, "SHA256",
                progress, ct).ConfigureAwait(false);
        }
        return InstallReleaseFromArchive(release, archive, displayName);
    }

    public HorizonBuild InstallReleaseFromArchive(HorizonRelease release, string archive, string? displayName = null)
    {
        if (release is null) throw new ArgumentNullException(nameof(release));
        return InstallReleaseArchiveCore(release, archive, displayName, release.Tag);
    }

    public HorizonBuild InstallAnotherReleaseInstance(HorizonRelease release, string archive, string? displayName = null)
    {
        if (release is null) throw new ArgumentNullException(nameof(release));
        if (GetInstancesForRelease(release.Tag).Count == 0) return InstallReleaseFromArchive(release, archive, displayName);
        return InstallReleaseArchiveCore(release, archive, displayName, AllocateInstanceTag(release.Tag));
    }

    public string SuggestInstanceName(HorizonRelease release)
    {
        if (release is null) return "";
        string baseName = "Horizon " + release.MinecraftVersion;
        var existingNames = new HashSet<string>(GetInstalledBuilds().Select(build => build.Name),
            StringComparer.OrdinalIgnoreCase);
        if (!existingNames.Contains(baseName)) return baseName;
        int index = 2;
        while (true)
        {
            string suffix = " (" + index.ToString(CultureInfo.InvariantCulture) + ")";
            string prefix = baseName;
            if (prefix.Length + suffix.Length > 70)
                prefix = prefix.Substring(0, Math.Max(1, 70 - suffix.Length)).TrimEnd();
            string candidate = prefix + suffix;
            if (!existingNames.Contains(candidate)) return candidate;
            index++;
        }
    }

    private string AllocateInstanceTag(string buildTag)
    {
        if (!ValidTag(buildTag)) throw new ArgumentException("Invalid Horizon release tag.", nameof(buildTag));
        string prefix = buildTag.Length > 84 ? buildTag.Substring(0, 84) : buildTag;
        int index = 2;
        while (true)
        {
            string candidate = prefix + "-" + index.ToString(CultureInfo.InvariantCulture);
            if (!Directory.Exists(Path.Combine(VersionsDir, candidate)) && !File.Exists(Path.Combine(VersionsDir, candidate)))
                return candidate;
            index++;
        }
    }

    private static bool IsZipSymlink(ZipArchiveEntry entry)
    {
        int unixMode = (entry.ExternalAttributes >> 16) & 0xFFFF;
        return (unixMode & 0xF000) == 0xA000;
    }

    private HorizonBuild InstallReleaseArchiveCore(HorizonRelease release, string archive, string? displayName,
        string instanceTag)
    {
        if (release is null || !ValidTag(release.Tag))
            throw new ArgumentException("Invalid Horizon release tag.", nameof(release));
        if (!ValidTag(instanceTag))
            throw new ArgumentException("Invalid Horizon instance tag.", nameof(instanceTag));
        HorizonPlatform platform = HorizonPlatform.Current;
        if (!release.SupportsCurrentPlatform || !release.CanInstall)
            throw new PlatformNotSupportedException("No Horizon build is available for " + platform.DisplayKey + ".");
        string finalDir = Path.Combine(VersionsDir, instanceTag);
        HorizonBuild? existing = GetInstalledBuild(instanceTag);
        if (existing is not null)
        {
            if (!string.IsNullOrWhiteSpace(displayName)) existing = SetDisplayName(existing.Tag, displayName);
            return existing;
        }
        if (!IsReleaseArchiveValid(release, archive))
            throw new InvalidDataException(context.T("Horizon 版本安装包不存在或 SHA-256 校验失败。",
                "The Horizon package is missing or its SHA-256 check failed.",
                "Horizon 版本安裝包不存在或 SHA-256 驗證失敗。"));
        Directory.CreateDirectory(VersionsDir);
        string staging = Path.Combine(VersionsDir, ".installing-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            string stagingFull = Path.GetFullPath(staging);
            string rootFull = stagingFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            using (ZipArchive zip = ZipFile.OpenRead(archive))
            {
                var entries = new List<(ZipArchiveEntry Entry, string Target, bool Directory)>();
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (string.IsNullOrEmpty(name)) continue;
                    if (IsZipSymlink(entry))
                        throw new InvalidDataException("The Horizon archive contains a symbolic link.");
                    bool directory = name.EndsWith("/", StringComparison.Ordinal);
                    string[] parts = name.TrimEnd('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0 || parts.Any(part => part == "." || part == ".." || part.IndexOfAny([':', '\0']) >= 0))
                        throw new InvalidDataException("The Horizon archive contains an unsafe path.");
                    if (Path.IsPathRooted(name))
                        throw new InvalidDataException("The Horizon archive contains an unsafe path.");
                    string target = Path.GetFullPath(Path.Combine(rootFull, Path.Combine(parts)));
                    if (!target.StartsWith(rootFull, PathComparison))
                        throw new InvalidDataException("The Horizon archive contains an unsafe path.");
                    entries.Add((entry, target, directory));
                }
                foreach (var item in entries)
                {
                    if (item.Directory)
                    {
                        Directory.CreateDirectory(ExtendedPath(item.Target));
                        continue;
                    }
                    string? parent = Path.GetDirectoryName(item.Target);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(ExtendedPath(parent));
                    using Stream input = item.Entry.Open();
                    using var output = new FileStream(ExtendedPath(item.Target), FileMode.Create, FileAccess.Write,
                        FileShare.None, 81920);
                    input.CopyTo(output);
                }
            }
            string source = staging;
            string[] children = Directory.GetFileSystemEntries(staging);
            if (children.Length == 1 && Directory.Exists(children[0])) source = children[0];
            if (!File.Exists(Path.Combine(source, platform.ClientBinary)) ||
                !File.Exists(Path.Combine(source, platform.PrepareBinary)) ||
                !File.Exists(Path.Combine(source, "research-lock.json")))
                throw new InvalidDataException("The Horizon archive does not contain a complete build for " +
                    platform.DisplayKey + ".");
            JsonNode? lockRoot = JsonNode.Parse(File.ReadAllText(Path.Combine(source, "research-lock.json")));
            string? pinnedVersion = lockRoot?["minecraft"]?["version"]?.ToString();
            if (!string.Equals(pinnedVersion, release.MinecraftVersion, StringComparison.Ordinal))
                throw new InvalidDataException("Horizon package does not match Minecraft " + release.MinecraftVersion);
            if (!OperatingSystem.IsWindows())
            {
                foreach (string binary in new[] { platform.ClientBinary, platform.PrepareBinary })
                {
                    string path = Path.Combine(source, binary);
                    try
                    {
                        UnixFileMode mode = File.GetUnixFileMode(path);
                        File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute |
                            UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                    }
                    catch
                    {
                    }
                }
            }
            if (Directory.Exists(finalDir)) throw new IOException("The Horizon build folder already exists.");
            Directory.Move(source, finalDir);
            if (Directory.Exists(ExtendedPath(staging))) Directory.Delete(ExtendedPath(staging), true);
            string gameRelative = "instances/" + instanceTag + "/game";
            Directory.CreateDirectory(Path.Combine(Root, "instances", instanceTag, "game"));
            var meta = new JsonObject
            {
                ["tag"] = instanceTag,
                ["buildTag"] = release.Tag,
                ["name"] = string.IsNullOrWhiteSpace(displayName) ? SuggestInstanceName(release) : displayName.Trim(),
                ["minecraft"] = release.MinecraftVersion,
                ["sha256"] = release.Sha256,
                ["archive"] = release.FileName,
                ["gameDir"] = gameRelative,
                ["installedAtUtcTicks"] = DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)
            };
            WriteTextAtomic(Path.Combine(finalDir, "jimm-horizon.json"), meta.ToJsonString());
            return ReadInstalledBuild(finalDir);
        }
        catch
        {
            try { if (Directory.Exists(ExtendedPath(staging))) Directory.Delete(ExtendedPath(staging), true); } catch { }
            throw;
        }
    }

    // ---- Installed Mods registry ----------------------------------------

    private string GameDirOf(string? gameDir = null)
    {
        if (string.IsNullOrWhiteSpace(gameDir)) return GameDir;
        return Path.GetFullPath(gameDir);
    }

    private void MigrateLegacyModRegistryIfNeeded()
    {
        try
        {
            string legacy = Path.Combine(Root, "installed-mods.json");
            string current = Path.Combine(GameDir, "installed-mods.json");
            if (File.Exists(legacy) && !File.Exists(current))
            {
                Directory.CreateDirectory(GameDir);
                File.Move(legacy, current);
            }
        }
        catch
        {
        }
    }

    private string InstalledModsPath(string? gameDir = null) =>
        Path.Combine(GameDirOf(gameDir), "installed-mods.json");

    public Dictionary<string, HorizonInstalledMod> GetInstalledMods(string? gameDir = null)
    {
        MigrateLegacyModRegistryIfNeeded();
        var result = new Dictionary<string, HorizonInstalledMod>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string path = InstalledModsPath(gameDir);
            if (!File.Exists(path)) return result;
            JsonNode? parsed = JsonNode.Parse(File.ReadAllText(path));
            if (parsed?["mods"] is not JsonObject mods) return result;
            foreach (var property in mods)
            {
                if (property.Value is not JsonObject item) continue;
                var installed = new HorizonInstalledMod
                {
                    Id = property.Key,
                    Name = Text(item, "name"),
                    Version = Text(item, "version"),
                    Sha256 = Text(item, "sha256"),
                    File = Text(item, "file"),
                    IconUrl = Text(item, "icon")
                };
                if (long.TryParse(Text(item, "installedAtUtcTicks"), out long ticks) && ticks > 0)
                    installed.InstalledAtUtc = new DateTime(ticks, DateTimeKind.Utc);
                result[installed.Id] = installed;
            }
        }
        catch
        {
        }
        return result;
    }

    public bool IsModInstalled(string projectId, string version, string sha256, string? gameDir = null)
    {
        if (!GetInstalledMods(gameDir).TryGetValue(projectId, out HorizonInstalledMod? item)) return false;
        if (!string.Equals(item.Version, version, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(item.Sha256, sha256, StringComparison.OrdinalIgnoreCase)) return false;
        return File.Exists(Path.Combine(GameDirOf(gameDir), item.File));
    }

    private static void UpdateModBrowserRecord(string gameDir, HorizonModProject project, HorizonModVersion version,
        string relativeFile, string verdict)
    {
        string recordPath = Path.Combine(gameDir, "mod-browser.json");
        var document = new JsonObject();
        if (File.Exists(recordPath))
        {
            try { document = JsonNode.Parse(File.ReadAllText(recordPath)) as JsonObject ?? new JsonObject(); }
            catch { document = new JsonObject(); }
        }
        var kept = new JsonArray();
        if (document["entries"] is JsonArray entries)
        {
            foreach (JsonNode? item in entries)
            {
                if (item is JsonObject token &&
                    string.Equals(Text(token, "source"), "horizon", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Text(token, "project"), project.Id, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (item is not null) kept.Add(item.DeepClone());
            }
        }
        kept.Add(new JsonObject
        {
            ["source"] = "horizon",
            ["project"] = project.Id,
            ["slug"] = project.Id,
            ["title"] = project.Name,
            ["kind"] = "mod",
            ["version"] = version.Version,
            ["number"] = version.Version,
            ["file"] = relativeFile,
            ["checksum"] = "SHA-256:" + version.File.Sha256,
            ["page"] = project.PageUrl,
            ["dependency"] = false,
            ["verdict"] = verdict,
            ["skipped"] = new JsonArray(),
            ["namespaces"] = new JsonArray(),
            ["required_deps"] = new JsonArray()
        });
        document["entries"] = kept;
        WriteTextAtomic(recordPath, document.ToJsonString());
    }

    private static void SetModActivation(string gameDir, string id, bool enabled)
    {
        Directory.CreateDirectory(gameDir);
        string listPath = Path.Combine(gameDir, "horizon-mods.txt");
        var lines = new List<string>();
        if (File.Exists(listPath))
        {
            foreach (string line in File.ReadAllLines(listPath))
            {
                if (line.TrimStart().StartsWith("mod." + id + ":", StringComparison.OrdinalIgnoreCase)) continue;
                lines.Add(line);
            }
        }
        lines.Add("mod." + id + ":" + (enabled ? "true" : "false"));
        WriteTextAtomic(listPath, string.Join("\n", lines) + "\n");
    }

    private static void RemoveModActivation(string gameDir, string id)
    {
        string listPath = Path.Combine(gameDir, "horizon-mods.txt");
        if (!File.Exists(listPath)) return;
        var lines = new List<string>();
        foreach (string line in File.ReadAllLines(listPath))
        {
            if (line.TrimStart().StartsWith("mod." + id + ":", StringComparison.OrdinalIgnoreCase)) continue;
            lines.Add(line);
        }
        WriteTextAtomic(listPath, lines.Count == 0 ? "" : string.Join("\n", lines) + "\n");
    }

    public bool IsModEnabled(string id, string? gameDir = null)
    {
        string listPath = Path.Combine(GameDirOf(gameDir), "horizon-mods.txt");
        if (!File.Exists(listPath)) return false;
        foreach (string line in File.ReadAllLines(listPath))
        {
            string trimmed = line.TrimStart();
            if (!trimmed.StartsWith("mod." + id + ":", StringComparison.OrdinalIgnoreCase)) continue;
            return string.Equals(trimmed.Substring(("mod." + id + ":").Length).Trim(), "true",
                StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    public void SetModEnabled(string id, bool enabled, string? gameDir = null)
    {
        var installed = GetInstalledMods(gameDir);
        if (!installed.TryGetValue(id, out HorizonInstalledMod? entry))
            throw new InvalidOperationException("The Horizon mod is not installed.");
        SetModActivation(GameDirOf(gameDir), entry.Id, enabled);
    }

    private static void SaveInstalledMods(Dictionary<string, HorizonInstalledMod> installed, string gameDir)
    {
        var mods = new JsonObject();
        foreach (var pair in installed)
        {
            mods[pair.Key] = new JsonObject
            {
                ["name"] = pair.Value.Name,
                ["version"] = pair.Value.Version,
                ["sha256"] = pair.Value.Sha256,
                ["file"] = pair.Value.File,
                ["icon"] = pair.Value.IconUrl,
                ["installedAtUtcTicks"] = pair.Value.InstalledAtUtc.Ticks.ToString(CultureInfo.InvariantCulture)
            };
        }
        WriteTextAtomic(Path.Combine(gameDir, "installed-mods.json"), new JsonObject { ["mods"] = mods }.ToJsonString());
    }

    private static void RemoveModBrowserRecord(string id, string gameDir)
    {
        string recordPath = Path.Combine(gameDir, "mod-browser.json");
        if (!File.Exists(recordPath)) return;
        JsonObject document;
        try
        {
            document = JsonNode.Parse(File.ReadAllText(recordPath)) as JsonObject ?? new JsonObject();
        }
        catch
        {
            return;
        }
        if (document["entries"] is not JsonArray entries) return;
        var kept = new JsonArray();
        foreach (JsonNode? item in entries)
        {
            if (item is JsonObject token &&
                string.Equals(Text(token, "source"), "horizon", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Text(token, "project"), id, StringComparison.OrdinalIgnoreCase))
                continue;
            if (item is not null) kept.Add(item.DeepClone());
        }
        document["entries"] = kept;
        WriteTextAtomic(recordPath, document.ToJsonString());
    }

    public bool RemoveMod(string id, string? gameDir = null)
    {
        var installed = GetInstalledMods(gameDir);
        if (!installed.TryGetValue(id, out HorizonInstalledMod? entry)) return false;
        string targetGameDir = GameDirOf(gameDir);
        string modsRoot = Path.GetFullPath(Path.Combine(targetGameDir, "horizon-mods"))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string normalized = entry.File.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        string target = Path.GetFullPath(Path.Combine(targetGameDir, normalized));
        if (!target.StartsWith(modsRoot, PathComparison))
            throw new InvalidDataException("Refusing to delete a Horizon mod outside the isolated mods folder.");
        if (File.Exists(ExtendedPath(target))) File.Delete(ExtendedPath(target));
        RemoveModActivation(targetGameDir, entry.Id);
        RemoveModBrowserRecord(entry.Id, targetGameDir);
        installed.Remove(entry.Id);
        SaveInstalledMods(installed, targetGameDir);
        return true;
    }

    public string ModCachePath(HorizonModVersion version)
    {
        if (version is null || version.File is null) throw new ArgumentNullException(nameof(version));
        if (string.IsNullOrWhiteSpace(version.File.Sha256) || version.File.Sha256.Length != 64)
            throw new ArgumentException("Invalid Horizon mod checksum.", nameof(version));
        return Path.Combine(CacheDir, "downloads", version.File.Sha256.ToLowerInvariant() + ".hmod");
    }

    public string? CachedModIconPath(string projectId)
    {
        if (string.IsNullOrEmpty(projectId) || !ModIdPattern.IsMatch(projectId)) return null;
        string iconPath = Path.Combine(CacheDir, "icons", projectId.ToLowerInvariant() + ".png");
        try
        {
            if (File.Exists(iconPath) && new FileInfo(iconPath).Length > 0) return iconPath;
        }
        catch
        {
        }
        return null;
    }

    public bool IsModCacheValid(HorizonModVersion version, string? cachedPath = null)
    {
        try
        {
            cachedPath ??= ModCachePath(version);
            return File.Exists(ExtendedPath(cachedPath)) &&
                new FileInfo(ExtendedPath(cachedPath)).Length == version.File.Size &&
                string.Equals(Sha256File(cachedPath), version.File.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void ValidateModInstallInputs(HorizonModProject project, HorizonModVersion version)
    {
        if (project is null || version is null || version.File is null)
            throw new ArgumentNullException(nameof(project));
        if (project.IsNative || version.IsNative)
            throw new NotSupportedException("Horizon native mods require Horizon Launcher's Rust build toolchain.");
        if (!string.Equals(project.Kind, "mod", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Only Horizon content mods can be installed here.");
        if (!ModIdPattern.IsMatch(project.Id)) throw new InvalidDataException("Invalid Horizon mod id.");
        string name = version.File.Name;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/') || name.Contains('\\'))
            throw new InvalidDataException("Invalid Horizon mod file name.");
        EnsureTrustedModUrl(version.File.DownloadUrl);
    }

    private static void EnsureTrustedModUrl(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? addressUri) || addressUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Horizon mod downloads must use HTTPS.");
        switch (addressUri.Host.ToLowerInvariant())
        {
            case "github.com":
                if (!addressUri.AbsolutePath.StartsWith("/horizon-rust/horizon-mods/releases/download/",
                    StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Untrusted Horizon mod download host.");
                break;
            case "objects.githubusercontent.com":
            case "release-assets.githubusercontent.com":
            case "dl.playhorizon.dev":
                break;
            default:
                throw new InvalidDataException("Untrusted Horizon mod download host.");
        }
    }

    private static string ValidateModArchive(string packagePath, HorizonModProject project, HorizonModVersion version)
    {
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(packagePath);
            ZipArchiveEntry? manifestEntry = archive.Entries.FirstOrDefault(entry =>
                string.Equals(entry.FullName, "horizon-mod.toml", StringComparison.OrdinalIgnoreCase));
            if (manifestEntry is null || manifestEntry.Length > 1024 * 1024)
                throw new InvalidDataException("The downloaded file is not a Horizon mod package.");
            string manifest;
            using (var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8, true))
                manifest = reader.ReadToEnd();
            Match idMatch = Regex.Match(manifest, "(?m)^\\s*id\\s*=\\s*\"([^\"]+)\"");
            Match versionMatch = Regex.Match(manifest, "(?m)^\\s*version\\s*=\\s*\"([^\"]+)\"");
            if (!idMatch.Success ||
                !string.Equals(idMatch.Groups[1].Value, project.Id, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The Horizon mod manifest does not match the registry id.");
            if (versionMatch.Success &&
                !string.Equals(versionMatch.Groups[1].Value, version.Version, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The Horizon mod manifest does not match the registry version.");
            return "Unsigned";
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("The downloaded file is not a valid Horizon mod package.", ex);
        }
    }

    public async Task<HorizonInstalledMod> InstallModAsync(HorizonModProject project, HorizonModVersion version,
        string? gameDir, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        ValidateModInstallInputs(project, version);
        string cached = ModCachePath(version);
        if (!IsModCacheValid(version, cached))
        {
            if (File.Exists(ExtendedPath(cached))) File.Delete(ExtendedPath(cached));
            string? folder = Path.GetDirectoryName(cached);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            await DownloadVerifiedAsync(version.File.DownloadUrl, cached, version.File.Size, version.File.Sha256,
                "SHA256", progress, ct).ConfigureAwait(false);
        }
        return InstallModFromArchive(project, version, cached, gameDir);
    }

    public HorizonInstalledMod InstallModFromArchive(HorizonModProject project, HorizonModVersion version,
        string cached, string? gameDir = null)
    {
        ValidateModInstallInputs(project, version);
        if (!IsModCacheValid(version, cached))
            throw new InvalidDataException(context.T("Horizon Mod 安装包不存在或 SHA-256 校验失败。",
                "The Horizon Mod package is missing or its SHA-256 check failed.",
                "Horizon Mod 安裝包不存在或 SHA-256 驗證失敗。"));
        string targetGameDir = GameDirOf(gameDir);
        string modsFolder = Path.Combine(targetGameDir, "horizon-mods");
        Directory.CreateDirectory(modsFolder);
        string relativeFile = "horizon-mods/" + project.Id + ".hmod";
        string target = Path.Combine(targetGameDir, "horizon-mods", project.Id + ".hmod");
        var installed = GetInstalledMods(targetGameDir);
        installed.TryGetValue(project.Id, out HorizonInstalledMod? existing);
        if (File.Exists(target) && existing is null)
            throw new IOException("A mod with this id already exists in horizon-mods. Move it away first.");
        string verdict = ValidateModArchive(cached, project, version);
        string targetPart = target + ".part";
        try
        {
            if (File.Exists(targetPart)) File.Delete(targetPart);
            File.Copy(cached, targetPart, true);
            if (File.Exists(target)) File.Replace(targetPart, target, null);
            else File.Move(targetPart, target);
        }
        catch
        {
            try { if (File.Exists(targetPart)) File.Delete(targetPart); } catch { }
            throw;
        }
        SetModActivation(targetGameDir, project.Id, true);
        UpdateModBrowserRecord(targetGameDir, project, version, relativeFile, verdict);
        var entry = new HorizonInstalledMod
        {
            Id = project.Id,
            Name = project.Name,
            Version = version.Version,
            Sha256 = version.File.Sha256,
            File = relativeFile,
            IconUrl = project.IconUrl,
            InstalledAtUtc = DateTime.UtcNow
        };
        installed[project.Id] = entry;
        SaveInstalledMods(installed, targetGameDir);
        return entry;
    }

    // ---- Native helpers used by preparation -----------------------------

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int LinkUnix([MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);

    private static bool TryCreateHardLink(string target, string source)
    {
        try
        {
            if (!File.Exists(ExtendedPath(source))) return false;
            if (OperatingSystem.IsWindows()) return CreateHardLinkW(ExtendedPath(target), ExtendedPath(source), IntPtr.Zero);
            return LinkUnix(ExtendedPath(source), ExtendedPath(target)) == 0;
        }
        catch
        {
            return false;
        }
    }
}
