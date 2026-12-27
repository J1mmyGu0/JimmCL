using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Clients;

internal sealed partial class HorizonStore
{
    internal static List<HorizonModProject> ParseModCatalog(string text, JsonArray? revoked = null)
    {
        JsonObject root = JsonNode.Parse(text) as JsonObject ??
            throw new InvalidDataException("The Horizon Mod index is not a JSON object.");
        revoked ??= root["revoked"] as JsonArray;
        var revokedShas = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var fullyRevoked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (revoked is not null)
        {
            foreach (JsonObject item in revoked.OfType<JsonObject>())
            {
                string id = Text(item, "id");
                string sha = Text(item, "sha256");
                if (string.IsNullOrWhiteSpace(id)) continue;
                if (string.IsNullOrWhiteSpace(sha))
                {
                    fullyRevoked.Add(id);
                }
                else
                {
                    if (!revokedShas.TryGetValue(id, out HashSet<string>? shas))
                    {
                        shas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        revokedShas[id] = shas;
                    }
                    shas.Add(sha);
                }
            }
        }
        var result = new List<HorizonModProject>();
        if (root["projects"] is not JsonArray projects) return result;
        foreach (JsonObject token in projects.OfType<JsonObject>())
        {
            string kind = Text(token, "kind");
            if (!string.Equals(kind, "mod", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(kind, "native-mod", StringComparison.OrdinalIgnoreCase))
                continue;
            string id = Text(token, "id");
            if (string.IsNullOrWhiteSpace(id) || fullyRevoked.Contains(id)) continue;
            var project = new HorizonModProject
            {
                Id = id,
                Kind = kind,
                Name = Text(token, "name"),
                Summary = Text(token, "summary"),
                Description = Text(token, "description"),
                License = Text(token, "license"),
                Source = Text(token, "source"),
                IconUrl = Text(token, "icon"),
                PageUrl = "https://playhorizon.dev/mods/" + id,
                Downloads = ToLong(token["downloads"]),
                Stars = ToInt(token["stars"])
            };
            ReadStrings(token, "authors", project.Authors);
            ReadStrings(token, "owners", project.Owners);
            ReadStrings(token, "categories", project.Categories);
            ReadStrings(token, "tags", project.Tags);
            if (token["versions"] is JsonArray versions)
            {
                foreach (JsonObject versionToken in versions.OfType<JsonObject>())
                {
                    if (versionToken["file"] is not JsonObject fileToken) continue;
                    string sha = Text(fileToken, "sha256").ToLowerInvariant();
                    if (revokedShas.TryGetValue(id, out HashSet<string>? blocked) && blocked.Contains(sha)) continue;
                    long size = ToLong(fileToken["size"]);
                    string url = Text(fileToken, "url");
                    if (sha.Length != 64 || !sha.All(Uri.IsHexDigit) || size <= 0 || string.IsNullOrWhiteSpace(url))
                        continue;
                    string game = Text(versionToken, "game");
                    if (!string.IsNullOrWhiteSpace(game) && game != "26.3") continue;
                    string api = Text(versionToken, "api");
                    var capabilities = new List<string>();
                    ReadStrings(versionToken, "capabilities", capabilities);
                    bool isNative = string.Equals(kind, "native-mod", StringComparison.OrdinalIgnoreCase) ||
                        api.StartsWith("native-1/", StringComparison.OrdinalIgnoreCase);
                    if (!isNative && capabilities.Any(capability =>
                        !string.Equals(capability, "registries", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    var versionInfo = new HorizonModVersion
                    {
                        Version = Text(versionToken, "version"),
                        Published = Text(versionToken, "published"),
                        Changelog = Text(versionToken, "changelog"),
                        Api = api,
                        Game = string.IsNullOrWhiteSpace(game) ? "26.3" : game,
                        Side = Text(versionToken, "side"),
                        IsNative = isNative,
                        File = new HorizonModFile
                        {
                            Name = Text(fileToken, "name"),
                            DownloadUrl = url,
                            Sha256 = sha,
                            Size = size
                        }
                    };
                    versionInfo.Capabilities.AddRange(capabilities);
                    project.Versions.Add(versionInfo);
                }
            }
            if (project.Versions.Count > 0 && !string.IsNullOrWhiteSpace(project.Name)) result.Add(project);
        }
        return result;
    }

    private static void ReadStrings(JsonObject token, string field, List<string> target)
    {
        if (token[field] is not JsonArray array) return;
        foreach (JsonNode? item in array)
        {
            string value = item?.ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(value)) target.Add(value);
        }
    }

    public async Task<List<HorizonModProject>> FetchModCatalogAsync(bool force, CancellationToken ct)
    {
        string cache = Path.Combine(CacheDir, "horizon-mods-index.json");
        if (!force && IsFresh(cache))
        {
            try
            {
                return ParseModCatalog(File.ReadAllText(cache));
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
            }
        }
        try
        {
            string registryText = await GetTextAsync(RegistryAddress, 1024 * 1024, ct).ConfigureAwait(false);
            JsonObject registry = DecodeEnvelope(registryText);
            if (registry["index"] is not JsonObject index)
                throw new InvalidDataException("Horizon registry index pin is invalid.");
            string sha = Text(index, "sha256").ToLowerInvariant();
            long size = ToLong(index["size"]);
            if (sha.Length != 64 || !sha.All(Uri.IsHexDigit) || size <= 0 || size > 16 * 1024 * 1024)
                throw new InvalidDataException("Horizon registry index pin is invalid.");
            var bases = ReadListBases(registry);
            string baseAddress = bases.FirstOrDefault(value => value.Contains("{file}")) ?? RegistryBaseAddress;
            string address = FillAddress(baseAddress, "objects", sha);
            if (!address.Contains("/mods/objects/", StringComparison.OrdinalIgnoreCase))
                address = FillAddress(RegistryBaseAddress, "objects", sha);
            using HttpResponseMessage response = await context.Http
                .GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength.HasValue &&
                response.Content.Headers.ContentLength.Value != size)
                throw new InvalidDataException("Horizon registry index size mismatch.");
            await using Stream source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var memory = new MemoryStream();
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
            {
                if (memory.Length + read > size)
                    throw new InvalidDataException("Horizon registry index is larger than pinned.");
                memory.Write(buffer, 0, read);
            }
            byte[] bytes = memory.ToArray();
            if (bytes.Length != size)
                throw new InvalidDataException("Horizon registry index size mismatch.");
            string actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (!string.Equals(actual, sha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Horizon registry index checksum mismatch.");
            string text = Encoding.UTF8.GetString(bytes);
            var projects = ParseModCatalog(text);
            WriteTextAtomic(cache, text);
            return projects;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            if (!File.Exists(cache)) throw;
            return ParseModCatalog(File.ReadAllText(cache));
        }
    }

    public async Task<string?> FetchModIconAsync(string projectId, string address, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(projectId) || !ModIdPattern.IsMatch(projectId)) return null;
        string? cached = CachedModIconPath(projectId);
        if (cached is not null) return cached;
        if (string.IsNullOrWhiteSpace(address)) return null;
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? iconUri) ||
            iconUri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(iconUri.Host, "horizon-rust.github.io", StringComparison.OrdinalIgnoreCase) ||
            !iconUri.AbsolutePath.StartsWith("/horizon-mods/icons/", StringComparison.OrdinalIgnoreCase))
            return null;
        string folder = Path.Combine(CacheDir, "icons");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, projectId.ToLowerInvariant() + ".png");
        string part = target + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using HttpResponseMessage response = await context.Http
                .GetAsync(iconUri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength.GetValueOrDefault() > 1024 * 1024)
                throw new InvalidDataException("The Horizon Mod icon is too large.");
            await using Stream source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (var output = new FileStream(ExtendedPath(part), FileMode.Create, FileAccess.Write,
                FileShare.None, 32768))
            {
                byte[] buffer = new byte[32768];
                int total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > 1024 * 1024) throw new InvalidDataException("The Horizon Mod icon is too large.");
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }
                if (total == 0) throw new InvalidDataException("The Horizon Mod icon is empty.");
            }
            ct.ThrowIfCancellationRequested();
            File.Move(ExtendedPath(part), ExtendedPath(target), true);
            return target;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try { if (File.Exists(ExtendedPath(part))) File.Delete(ExtendedPath(part)); } catch { }
            throw;
        }
        catch
        {
            try { if (File.Exists(ExtendedPath(part))) File.Delete(ExtendedPath(part)); } catch { }
            return null;
        }
    }
}
