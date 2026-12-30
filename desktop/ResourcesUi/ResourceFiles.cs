using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.ResourcesUi;

internal static class ResourceFiles
{
    public static readonly StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;
    private const long MaxDownload = 4L * 1024 * 1024 * 1024;
    // Number of resource files that may download at the same time. Configured by Setup.
    public static int ResourceParallelism { get; set; } = 3;

    internal static bool IsTransient(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: null } => true,
        HttpRequestException { StatusCode: { } status } => status is System.Net.HttpStatusCode.RequestTimeout
            or System.Net.HttpStatusCode.TooManyRequests || (int)status is 425 || (int)status >= 500,
        TaskCanceledException => true,
        IOException => true,
        _ => false
    };

    public static string Leaf(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 240 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.IndexOfAny(['/', '\\', ':', '"', '<', '>', '?', '*', '|']) >= 0 || name.Any(char.IsControl) ||
            Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase))
            throw new InvalidDataException("Invalid resource filename: " + name);
        return name;
    }

    public static string Resolve(string folder, string path)
    {
        var root = Path.GetFullPath(folder);
        var absolute = root;
        CheckLink(absolute);
        foreach (string part in path.Replace('\\', '/').Split('/'))
        {
            absolute = Path.Combine(absolute, Leaf(part));
            CheckLink(absolute);
        }
        return absolute;
    }

    private static void CheckLink(string path)
    {
        if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Symbolic link: " + path);
    }

    public static string DirectoryFor(string root, string path)
    {
        string target = Resolve(root, path);
        Directory.CreateDirectory(target);
        return target;
    }

    public static string TempIn(string folder) => Path.Combine(folder, ".jimmcl-" + Guid.NewGuid().ToString("N"));

    // Runs independent file downloads with bounded concurrency. The first failure
    // cancels the remaining work so callers can clean their staging folder safely.
    public static async Task ForEachParallelAsync<T>(IReadOnlyList<T> items, int parallelism,
        Func<T, int, CancellationToken, Task> action, CancellationToken ct)
    {
        if (items.Count == 0) return;
        int limit = Math.Clamp(parallelism, 1, 8);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var semaphore = new SemaphoreSlim(limit, limit);
        var tasks = new Task[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            int index = i;
            tasks[i] = Task.Run(async () =>
            {
                await semaphore.WaitAsync(linked.Token).ConfigureAwait(false);
                try
                {
                    linked.Token.ThrowIfCancellationRequested();
                    await action(items[index], index, linked.Token).ConfigureAwait(false);
                }
                catch
                {
                    linked.Cancel();
                    throw;
                }
                finally { semaphore.Release(); }
            }, linked.Token);
        }
        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch
        {
            var failure = tasks.Where(t => t.IsFaulted).SelectMany(t => t.Exception!.InnerExceptions)
                .FirstOrDefault(e => e is not OperationCanceledException);
            if (failure != null) throw failure;
            throw;
        }
    }
    public static bool IsMod(string filename) => Path.GetExtension(filename).ToLowerInvariant() is ".jar" or ".zip" or ".litemod";

    public static void VerifyArchive(string filename, Kind kind)
    {
        using var archive = ZipFile.OpenRead(filename);
        if (archive.Entries.Count is 0 or > 100000) throw new InvalidDataException("Invalid archive");
        if (kind == Kind.Plugin)
        {
            var descriptor = archive.GetEntry("paper-plugin.yml") ?? archive.GetEntry("plugin.yml");
            if (descriptor is null || descriptor.Length is 0 or > 131072)
                throw new InvalidDataException("Missing plugin.yml or paper-plugin.yml");
        }
    }

    // Downloads support HTTP Range resume: a partial file left by a failed attempt
    // (or a previous launch) is continued instead of restarting from zero. Transient
    // network/HTTP errors are retried automatically with short backoff.
    public static async Task Fetch(HttpClient client, ResourceFile file, string target, CancellationToken ct, Game.TaskTransfer? transfer = null)
    {
        if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var link) ||
            !(link.Scheme == Uri.UriSchemeHttps ||
              (link.Scheme == Uri.UriSchemeHttp && link.Host.Equals(BuilderApi.Host, StringComparison.OrdinalIgnoreCase))) ||
            !link.IsDefaultPort || link.UserInfo.Length > 0 || link.IsLoopback)
            throw new InvalidDataException("No HTTPS download: " + file.Name);
        if (file.Hash.Length is not (40 or 128) || !file.Hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Missing file checksum: " + file.Name);
        if (file.Size > MaxDownload || file.Size < 0) throw new InvalidDataException(file.Name);

        const int attempts = 3;
        Exception? last = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (attempt > 0) await Task.Delay(400 * attempt, ct).ConfigureAwait(false);
            try
            {
                await FetchAttempt(client, link, file, target, ct, transfer).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && IsTransient(ex))
            {
                last = ex;
                if (attempt < attempts - 1) continue;
                throw;
            }
            catch (InvalidDataException)
            {
                // A bad/partial response is never resumed: remove it before retrying or failing.
                try { File.Delete(target); } catch (Exception) { }
                throw;
            }
            catch (HttpRequestException)
            {
                try { File.Delete(target); } catch (Exception) { }
                throw;
            }
        }
        throw last ?? new InvalidOperationException(file.Name);
    }

    private static async Task FetchAttempt(HttpClient client, Uri link, ResourceFile file, string target, CancellationToken ct,
        Game.TaskTransfer? transfer)
    {
        long existing = File.Exists(target) ? new FileInfo(target).Length : 0;
        if (existing > 0)
        {
            if ((file.Size > 0 && existing > file.Size) || existing > MaxDownload)
            {
                File.Delete(target);
                existing = 0;
            }
            else if (file.Size > 0 && existing == file.Size && await HashMatches(target, file, ct).ConfigureAwait(false))
            {
                transfer?.FileProgress(existing, existing);
                return;
            }
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, link);
        if (existing > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (existing > 0 && response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            // Server no longer accepts our partial range (file changed or stale part): restart cleanly.
            File.Delete(target);
            throw new HttpRequestException("Range restart");
        }
        long offset = 0;
        if (existing > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.From != existing)
            {
                File.Delete(target);
                throw new HttpRequestException("Invalid partial response");
            }
            offset = existing;
        }
        else
        {
            response.EnsureSuccessStatusCode();
            if (existing > 0) File.Delete(target);
        }
        if (response.Content.Headers.ContentLength is > MaxDownload) throw new InvalidDataException(file.Name);
        if (file.Size > 0 && offset + response.Content.Headers.ContentLength > file.Size)
            throw new InvalidDataException("File verification failed: " + file.Name);
        using var hash = IncrementalHash.CreateHash(file.Hash.Length == 40 ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA512);
        byte[] buffer = new byte[81920];
        if (offset > 0)
        {
            await using var previous = File.OpenRead(target);
            int carried;
            while ((carried = await previous.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                hash.AppendData(buffer, 0, carried);
        }
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = new FileStream(target, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 81920, true);
        output.SetLength(offset);
        output.Position = offset;
        long size = offset;
        long total = file.Size > 0 ? file.Size : offset + response.Content.Headers.ContentLength ?? 0;
        transfer?.FileProgress(size, total);
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            transfer?.RecordDownload(read);
            size += read;
            transfer?.FileProgress(size, total);
            if (size > MaxDownload || (file.Size > 0 && size > file.Size)) throw new InvalidDataException(file.Name);
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
        await output.FlushAsync(ct).ConfigureAwait(false);
        if (size == 0 || (file.Size > 0 && size != file.Size) || !Convert.ToHexString(hash.GetHashAndReset()).Equals(file.Hash, IgnoreCase))
            throw new InvalidDataException("File verification failed: " + file.Name);
    }

    private static async Task<bool> HashMatches(string path, ResourceFile file, CancellationToken ct)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            byte[] digest = file.Hash.Length == 40
                ? await SHA1.HashDataAsync(stream, ct).ConfigureAwait(false)
                : await SHA512.HashDataAsync(stream, ct).ConfigureAwait(false);
            return Convert.ToHexString(digest).Equals(file.Hash, IgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static async Task<string> Download(HttpClient client, ResourceFile file, string dest, Kind kind, CancellationToken ct, Game.TaskTransfer? transfer = null,
        bool resetBatch = true)
    {
        string name = Leaf(file.Name);
        bool allowed = kind switch
        {
            Kind.Mod => IsMod(name),
            Kind.Plugin => name.EndsWith(".jar", IgnoreCase),
            Kind.Modpack => name.EndsWith(".mrpack", IgnoreCase) || name.EndsWith(".zip", IgnoreCase),
            _ => name.EndsWith(".zip", IgnoreCase)
        };
        if (!allowed) throw new InvalidDataException(name);
        string path = Resolve(dest, name);
        if (File.Exists(path)) throw new IOException("File exists: " + path);
        // Stable partial path lets a cancelled/interrupted download resume on the next attempt.
        string temp = path + ".jimmcl-part";
        bool keepPartial = false;
        try
        {
            if (resetBatch) transfer?.BeginBatch(1);
            await Fetch(client, file, temp, ct, transfer);
            VerifyArchive(temp, kind);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path);
            transfer?.CompleteFile();
            return path;
        }
        catch (Exception ex) when (ex is OperationCanceledException || IsTransient(ex))
        {
            keepPartial = true;
            throw;
        }
        finally { if (!keepPartial) File.Delete(temp); }
    }

    public static async Task<string> Sha1(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA1.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
    }

    // PCL LocalResourceFile.CurseForgeHash: CurseForge fingerprints use MurmurHash2
    // over the file without whitespace. Count first to keep memory bounded for large mods.
    public static uint CurseFingerprint(string path, CancellationToken ct)
    {
        const uint multiplier = 0x5bd1e995;
        using var input = File.OpenRead(path);
        byte[] buffer = new byte[81920];
        uint length = 0;
        int count;
        while ((count = input.Read(buffer)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < count; i++) if (buffer[i] is not (9 or 10 or 13 or 32)) length++;
        }
        input.Position = 0;
        uint state = 1 ^ length, block = 0;
        int bits = 0;
        unchecked
        {
            while ((count = input.Read(buffer)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                for (int i = 0; i < count; i++)
                {
                    byte value = buffer[i];
                    if (value is 9 or 10 or 13 or 32) continue;
                    block |= (uint)value << bits;
                    bits += 8;
                    if (bits < 32) continue;
                    block *= multiplier;
                    state = state * multiplier ^ (block ^ (block >> 24)) * multiplier;
                    bits = 0;
                    block = 0;
                }
            }
            if (bits != 0) state = (state ^ block) * multiplier;
            state = (state ^ (state >> 13)) * multiplier;
            return state ^ (state >> 15);
        }
    }

    public static async Task ImportMod(string source, string folder, CancellationToken ct)
    {
        string name = Leaf(Path.GetFileName(source));
        if (!IsMod(name)) throw new InvalidDataException(name);
        string temp = TempIn(folder);
        try
        {
            await using (var input = File.OpenRead(source))
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                await input.CopyToAsync(output, ct);
            VerifyArchive(temp, Kind.Mod);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, Resolve(folder, name));
        }
        finally { File.Delete(temp); }
    }

    public static async Task ReplaceMod(HttpClient client, string folder, LocalMod mod, CancellationToken ct)
    {
        var file = mod.Update ?? throw new InvalidOperationException(mod.Name);
        if (!IsMod(file.Name)) throw new InvalidDataException(file.Name);
        string target = Resolve(folder, Leaf(file.Name) + (mod.Enabled ? "" : ".disabled"));
        string original = Resolve(folder, mod.Name);
        var temp = TempIn(folder);
        try
        {
            await Fetch(client, file, temp, ct);
            VerifyArchive(temp, Kind.Mod);
            if (!mod.Hash.Equals(await Sha1(original, ct), IgnoreCase)) throw new IOException("Mod changed: " + original);
            ct.ThrowIfCancellationRequested();
            var backup = Path.Combine(DirectoryFor(folder, ".jimmcl-backups"), Guid.NewGuid().ToString("N") + "-" + mod.Name);
            File.Move(original, backup);
            try { File.Move(temp, target); }
            catch
            {
                if (!File.Exists(original)) File.Move(backup, original);
                throw;
            }
        }
        finally { File.Delete(temp); }
    }

    public static string ReadText(ZipArchiveEntry entry, int limit = 1 << 20)
    {
        if (entry.Length > limit) throw new InvalidDataException(entry.FullName);
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    internal sealed record ModSnapshot(string Folder, Dictionary<string, (long Size, DateTime Modified)> Files,
        List<LocalMod> Items);

    public static List<LocalMod> EnumerateMods(string folder, CancellationToken ct, IProgress<double>? progress = null) =>
        ScanMods(folder, ct, progress, null).Items;

    // PageInstanceMod.ReloadModList skips parsing unchanged jars on tab re-entry.
    // Check files individually because an in-place write need not touch the directory timestamp.
    internal static ModSnapshot ScanMods(string folder, CancellationToken ct, IProgress<double>? progress, ModSnapshot? previous)
    {
        var stamps = new Dictionary<string, (long, DateTime)>(StringComparer.Ordinal);
        var files = new List<(FileInfo File, string Name, string ActiveName)>();
        foreach (var diskFile in new DirectoryInfo(folder).EnumerateFiles())
        {
            ct.ThrowIfCancellationRequested();
            if ((diskFile.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            string name = diskFile.Name;
            string activeName = name.EndsWith(".old", IgnoreCase) || name.EndsWith(".disabled", IgnoreCase)
                ? Path.GetFileNameWithoutExtension(name) : name;
            if (!IsMod(activeName)) continue;
            files.Add((diskFile, name, activeName));
            stamps.Add(name, (diskFile.Length, diskFile.LastWriteTimeUtc));
        }
        ct.ThrowIfCancellationRequested();
        if (previous != null && previous.Folder == folder && previous.Files.Count == stamps.Count &&
            previous.Items.Count == stamps.Count && stamps.All(p => previous.Files.TryGetValue(p.Key, out var stamp) && p.Value == stamp))
            return previous;
        var items = new List<LocalMod>(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (diskFile, name, activeName) = files[i];
            var item = new LocalMod(name, activeName) { ArchivePath = diskFile.FullName };
            try
            {
                using var zip = ZipFile.OpenRead(diskFile.FullName);
                item.ReadMetadata(zip);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
                or NotSupportedException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
            {
                item.Description = e.Message;
                stamps.Remove(name); // Retry locked or incomplete downloads on the next visit.
            }
            items.Add(item);
            progress?.Report((i + 1d) / files.Count);
        }
        return new ModSnapshot(folder, stamps, items.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    public static (string Game, string Loader, string LoaderVersion) Profile(DesktopContext context)
    {
        string current = context.Version;
        string loader = context.Loader ?? "", loaderVersion = "", game = current;
        try
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (current.Length != 0 && visited.Add(current) && visited.Count <= 12)
            {
                var id = Leaf(current);
                string path = Resolve(context.Root, $"versions/{id}/{id}.json");
                if (!File.Exists(path)) break;
                var root = JsonNode.Parse(File.ReadAllText(path));
                foreach (var item in root?["libraries"].Rows() ?? [])
                {
                    var coords = item.Field("name").Split(':');
                    if (coords.Length < 3) continue;
                    var kind = coords[1] switch
                    {
                        "fabric-loader" => "fabric", "quilt-loader" => "quilt", "forge" => "forge",
                        "neoforge" => "neoforge", _ => ""
                    };
                    if (kind.Length == 0 || loaderVersion.Length != 0) continue;
                    loader = kind;
                    loaderVersion = kind == "forge" && coords[2].Contains('-') ? coords[2].Split('-', 2)[1] : coords[2];
                }
                string parent = root.Field("inheritsFrom");
                game = parent.Length > 0 ? parent : root.Field("clientVersion") is { Length: > 0 } client ? client : current;
                current = parent;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException) { }
        return (game, loader.ToLowerInvariant(), loaderVersion);
    }
}

internal sealed partial class LocalMod(string name, string activeName)
{
    public string Name => name;
    public string ActiveName => activeName;
    public bool Enabled => name == activeName;
    public string Title { get; private set; } = Path.GetFileNameWithoutExtension(activeName);
    public string Version { get; private set; } = "";
    public string Description { get; set; } = "";
    public string Authors { get; private set; } = "";
    public string ModId { get; private set; } = "";
    internal string[] IconEntries { get; private set; } = [];
    public string Hash { get; set; } = "";
    public uint Fingerprint { get; set; }
    public ResourceFile? Update { get; set; }
    public bool Selected { get; set; }
    public string Caption => string.Join(" · ", new[] { Title, Version, Authors }.Where(x => !string.IsNullOrEmpty(x)));

    public void ReadMetadata(ZipArchive zip)
    {
        JsonNode? icon = null;
        string? logoFile = null;
        if ((zip.GetEntry("fabric.mod.json") ?? zip.GetEntry("quilt.mod.json") ??
            zip.GetEntry("mcmod.info") ?? zip.GetEntry("litemod.json")) is { } json)
        {
            var root = ReadModJson(ResourceFiles.ReadText(json));
            if (root is JsonArray) root = root.Rows().FirstOrDefault();
            if (root?["modList"] is JsonArray items) root = items.Rows().FirstOrDefault();
            var body = root?["quilt_loader"] ?? root;
            var meta = body?["metadata"] ?? body;
            if (meta.Field("name").Length > 0) Title = meta.Field("name");
            ModId = body.Field("id").Length > 0 ? body.Field("id") : body.Field("modid");
            Version = body.Field("version");
            Description = meta.Field("description");
            Authors = string.Join(", ", (meta?["authors"] ?? meta?["authorList"]).Rows()
                .Select(a => a is JsonObject ? a.Field("name") : a.ToString()));
            if (Authors.Length == 0 && meta?["contributors"] is JsonObject team)
                Authors = string.Join(", ", team.Select(x => x.Key));
            icon = meta?["icon"] ?? meta?["iconFile"] ?? meta?["logo"];
            logoFile = IconPath(meta?["logoFile"]);
        }
        else if ((zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml")) is { } toml)
        {
            var text = ResourceFiles.ReadText(toml);
            string Value(string field) => Regex.Match(text, "(?m)^\\s*" + field + """\s*=\s*['"]+([^'"\r\n]+)""").Groups[1].Value.Trim();
            if (Value("displayName") is { Length: > 0 } title) Title = title;
            ModId = Value("modId");
            Authors = Value("authors");
            Version = Value("version");
            Description = Value("description");
            logoFile = Value("logoFile");
            if (Version.Contains("file.jarVersion") && zip.GetEntry("META-INF/MANIFEST.MF") is { } manifest)
                Version = Regex.Match(ResourceFiles.ReadText(manifest), @"(?m)^Implementation-Version: (.+)$").Groups[1].Value.Trim();
        }
        IconEntries = FindIconEntries(zip, icon, logoFile);
    }

    private static JsonNode? ReadModJson(string text)
    {
        static JsonNode? Parse(string value) => JsonNode.Parse(value, documentOptions: new() {
            AllowTrailingCommas = true, CommentHandling = System.Text.Json.JsonCommentHandling.Skip });
        try { return Parse(text); }
        catch (System.Text.Json.JsonException)
        {
            // Some published Fabric manifests contain literal newlines in descriptions.
            // Escape whitespace inside strings only, preserving comments and existing escapes.
            const string tokens = @"//[^\r\n]*|/\*.*?\*/|""(?:[^""\\]|\\.)*""";
            var repaired = Regex.Replace(text, tokens, m => m.Value[0] == '"'
                ? m.Value.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t")
                : m.Value, RegexOptions.Singleline | RegexOptions.NonBacktracking);
            if (repaired == text) throw;
            return Parse(repaired);
        }
    }

    private static string? IconPath(JsonNode? node)
    {
        // JsonElement defers decoding escaped strings until the value is requested.
        try { return node is JsonValue value && value.TryGetValue<string>(out var path) ? path : null; }
        catch (InvalidOperationException) { return null; }
    }

    private string[] FindIconEntries(ZipArchive zip, JsonNode? icon, string? logoFile)
    {
        // Keep only exact archive keys. Image decoding is deferred until a row is visible.
        var found = new List<string>(4);
        void Add(string? path)
        {
            if (found.Count == 4 || string.IsNullOrWhiteSpace(path) || path.Length > 512) return;
            path = path.Replace('\\', '/');
            while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
            if (path.Contains(':') || path.Any(char.IsControl) ||
                path.Split('/').Any(part => part is "" or "." or "..")) return;
            if (zip.GetEntry(path) is { } entry && !found.Contains(entry.FullName))
                found.Add(entry.FullName);
        }

        if (icon is JsonObject sizes)
        {
            try
            {
                // Prefer the smallest image that covers 64 px, then the largest smaller image.
                var variants = sizes.Take(64)
                    .Select(pair => (Size: int.TryParse(pair.Key, out int n) ? n : 0, pair.Value))
                    .Where(x => x.Size > 0)
                    .OrderBy(x => x.Size < 64).ThenBy(x => x.Size >= 64 ? x.Size : -x.Size);
                foreach (var variant in variants)
                {
                    Add(IconPath(variant.Value));
                    if (found.Count == 4) break;
                }
            }
            // Duplicate or invalid size keys must not invalidate the mod.
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
        }
        else Add(IconPath(icon));
        Add(logoFile);
        var id = ModId.Length > 0 ? ModId : Path.GetFileNameWithoutExtension(activeName);
        if (id.Length is > 0 and <= 128 && id.IndexOfAny(['/', '\\']) < 0) Add($"assets/{id}/icon.png");
        Add("icon.png");
        return [.. found];
    }
}
