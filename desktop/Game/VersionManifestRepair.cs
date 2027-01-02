using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Game;

internal delegate Task VersionRepairDownloader(VersionRepairDownload download, string destination,
    IProgress<string>? progress, CancellationToken ct);

/// <summary>
/// The first registered version repair: a Mojang version manifest index was
/// written over a version's own launch JSON.
/// </summary>
internal sealed class VersionManifestRepairer : IVersionRepair
{
    internal const string KeyValue = "manifest-index";
    private const long MaxOriginalBytes = 16 * 1024 * 1024;
    private const long MaxOfficialBytes = 8 * 1024 * 1024;
    private const string OfficialManifestHost = "piston-meta.mojang.com";
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };
    private readonly Func<CancellationToken, Task<JsonObject>>? manifestSource;
    private readonly VersionRepairDownloader? downloader;

    internal VersionManifestRepairer() { }

    internal VersionManifestRepairer(Func<CancellationToken, Task<JsonObject>> manifestSource,
        VersionRepairDownloader downloader)
    {
        this.manifestSource = manifestSource;
        this.downloader = downloader;
    }

    public string Key => KeyValue;

    public bool CanRepair(VersionRepairContext context) =>
        TryReadVersionManifestIndex(context, context.MetadataPath, out _);

    public async Task<VersionRepairResult> RepairAsync(VersionRepairContext context,
        IProgress<string>? progress, CancellationToken ct)
    {
        if (!TryReadVersionManifestIndex(context, context.MetadataPath, out var original))
            return new(VersionRepairStatus.NotApplicable);
        byte[] originalBytes = original;
        byte[] originalHash = SHA256.HashData(originalBytes);
        string backupPath = "";
        string stage = context.MetadataPath + "." + Guid.NewGuid().ToString("N") + ".jimmcl-repair.tmp";
        try
        {
            JsonObject manifest;
            try
            {
                manifest = manifestSource is null
                    ? await GameEngine.FetchOfficialVersionManifestAsync(ct).ConfigureAwait(false)
                    : await manifestSource(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or
                IOException or JsonException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
                return new(VersionRepairStatus.SourceUnavailable);
            }

            if (!TryFindOfficialVersion(manifest, context.Id, out var download))
                return new(VersionRepairStatus.SourceInvalid);

            progress?.Report("Repair version metadata");
            try
            {
                if (downloader is null)
                    await new GameEngine(context.Root).DownloadVersionRepairFileAsync(download, stage, progress, ct)
                        .ConfigureAwait(false);
                else
                    await downloader(download, stage, progress, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is InvalidDataException or JsonException)
            {
                return new(VersionRepairStatus.SourceInvalid);
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or
                IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                return new(VersionRepairStatus.SourceUnavailable);
            }

            ct.ThrowIfCancellationRequested();
            byte[]? downloadedBytes = await ReadBoundedAsync(stage, MaxOfficialBytes, ct).ConfigureAwait(false);
            if (downloadedBytes is null || !HashEquals(SHA1.HashData(downloadedBytes), download.Sha1) ||
                !TryValidateOfficialVersion(downloadedBytes, context.Id))
                return new(VersionRepairStatus.SourceInvalid);

            // The file was not touched while the official version JSON was in flight.
            if (!TryReadVersionManifestIndex(context, context.MetadataPath, out byte[] current) ||
                !CryptographicOperations.FixedTimeEquals(SHA256.HashData(current), originalHash))
                return new(VersionRepairStatus.FileChanged);

            backupPath = await WriteBackupAsync(context, originalBytes, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            try
            {
                File.Move(stage, context.MetadataPath, true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return new(VersionRepairStatus.Failed, backupPath);
            }
            byte[]? installed = await ReadBoundedAsync(context.MetadataPath, MaxOfficialBytes, ct).ConfigureAwait(false);
            if (installed is null || !HashEquals(SHA1.HashData(installed), download.Sha1) ||
                !TryValidateOfficialVersion(installed, context.Id))
            {
                await TryRestoreAsync(context.MetadataPath, originalBytes).ConfigureAwait(false);
                return new(VersionRepairStatus.Failed, backupPath);
            }
            return new(VersionRepairStatus.Repaired, backupPath);
        }
        finally
        {
            try { if (File.Exists(stage)) File.Delete(stage); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static bool IsVersionManifestIndex(JsonObject root, string id)
    {
        if (!ValidId(id)) return false;
        foreach (var (name, _) in root)
            if (name != "latest" && name != "versions" && name != "id") return false;
        if (root["latest"] is not JsonObject latest || !NonEmptyString(latest["release"], out _) ||
            !NonEmptyString(latest["snapshot"], out _)) return false;
        if (root["id"] is { } declared && (!NonEmptyString(declared, out string value) || value != id)) return false;
        if (root["versions"] is not JsonArray versions || versions.Count == 0) return false;
        foreach (var node in versions)
        {
            if (node is not JsonObject entry || !NonEmptyString(entry["id"], out _) ||
                !NonEmptyString(entry["type"], out _) || !NonEmptyString(entry["sha1"], out string sha) ||
                sha.Length != 40 || !sha.All(Uri.IsHexDigit) ||
                !NonEmptyString(entry["url"], out string url) ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsOfficialPackageUrl(uri))
                return false;
        }
        return true;
    }

    internal static bool TryFindOfficialVersion(JsonObject manifest, string id,
        out VersionRepairDownload download)
    {
        download = null!;
        if (!ValidId(id) || manifest["versions"] is not JsonArray versions) return false;
        foreach (var node in versions)
        {
            if (node is not JsonObject entry || !NonEmptyString(entry["id"], out string entryId) || entryId != id)
                continue;
            if (!NonEmptyString(entry["sha1"], out string sha) || sha.Length != 40 || !sha.All(Uri.IsHexDigit) ||
                !NonEmptyString(entry["url"], out string url) ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsOfficialPackageUrl(uri)) return false;
            download = new(uri, sha.ToLowerInvariant());
            return true;
        }
        return false;
    }

    private static bool TryReadVersionManifestIndex(VersionRepairContext context, string path, out byte[] bytes)
    {
        bytes = [];
        try
        {
            if (!File.Exists(path)) return false;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(context.VersionDirectory) & FileAttributes.ReparsePoint) != 0) return false;
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaxOriginalBytes) return false;
            var candidate = File.ReadAllBytes(path);
            if (candidate.Length > MaxOriginalBytes) return false;
            if (!TryDecodeVersionManifestIndex(candidate, context.Id)) return false;
            bytes = candidate;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool TryDecodeVersionManifestIndex(byte[] bytes, string id)
    {
        try
        {
            return JsonNode.Parse(bytes, documentOptions: ReadOptions) is JsonObject root &&
                IsVersionManifestIndex(root, id);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    private static bool TryValidateOfficialVersion(byte[] bytes, string id)
    {
        try
        {
            if (bytes.Length == 0 || bytes.Length > MaxOfficialBytes ||
                JsonNode.Parse(bytes, documentOptions: ReadOptions) is not JsonObject profile ||
                !NonEmptyString(profile["id"], out string profileId) || profileId != id ||
                !NonEmptyString(profile["mainClass"], out _) ||
                profile["libraries"] is not JsonArray libraries || libraries.Count == 0 ||
                profile["latest"] is not null || profile["versions"] is not null) return false;
            return true;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    private static bool NonEmptyString(JsonNode? node, out string value)
    {
        value = "";
        if (node is JsonValue json && json.TryGetValue<string>(out var text) &&
            !string.IsNullOrWhiteSpace(text))
        {
            value = text;
            return true;
        }
        return false;
    }

    private static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id) && id is not "." and not ".." &&
        id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id.IndexOfAny(['/', '\\', ':']) < 0 &&
        id == id.TrimEnd(' ', '.');

    private static bool IsOfficialPackageUrl(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        string.Equals(uri.Host, OfficialManifestHost, StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith("/v1/packages/", StringComparison.Ordinal);

    private static bool HashEquals(byte[] hash, string hex)
    {
        if (hex.Length == 0 || hex.Length % 2 != 0) return false;
        try { return CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(hex)); }
        catch (FormatException) { return false; }
    }

    private static async Task<byte[]?> ReadBoundedAsync(string path, long limit, CancellationToken ct)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= 0 || info.Length > limit) return null;
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var memory = new MemoryStream((int)info.Length);
            byte[] buffer = new byte[81920];
            while (await stream.ReadAsync(buffer, ct).ConfigureAwait(false) is int read && read > 0)
            {
                if (memory.Length + read > limit) return null;
                memory.Write(buffer, 0, read);
            }
            return memory.ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static async Task<string> WriteBackupAsync(VersionRepairContext context, byte[] original,
        CancellationToken ct)
    {
        string directory = Path.Combine(context.Root, ".jimmcl-repair-backups", context.Id);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory,
            context.Id + "." + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" +
            Guid.NewGuid().ToString("N")[..8] + ".json");
        try
        {
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous))
                await output.WriteAsync(original, ct).ConfigureAwait(false);
            if (!(await ReadBoundedAsync(path, MaxOriginalBytes, ct).ConfigureAwait(false) is { } copy) ||
                !CryptographicOperations.FixedTimeEquals(SHA256.HashData(copy), SHA256.HashData(original)))
                throw new IOException("Could not verify the version repair backup.");
            return path;
        }
        catch
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static async Task TryRestoreAsync(string path, byte[] original)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".jimmcl-restore.tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, original).ConfigureAwait(false);
            File.Move(temp, path, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

public sealed partial class GameEngine
{
    internal static async Task<JsonObject> FetchOfficialVersionManifestAsync(CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        var data = await JsonFromAsync(ManifestUrl, deadline.Token).ConfigureAwait(false);
        return data as JsonObject ?? throw new InvalidDataException("Invalid official Minecraft version manifest.");
    }

    internal Task DownloadVersionRepairFileAsync(VersionRepairDownload download, string destination,
        IProgress<string>? progress, CancellationToken ct) =>
        FetchStandaloneAsync(new Artifact(destination, download.Url.AbsoluteUri, Sha1: download.Sha1),
            ct, progress as TaskTransfer);
}
