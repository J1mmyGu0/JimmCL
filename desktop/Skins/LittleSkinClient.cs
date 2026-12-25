using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Skins;

internal sealed record LittleSkinEntry(
    int Id,
    string Name,
    string Author,
    int AuthorId,
    long Likes,
    SkinModel Model,
    string Hash = "",
    bool IsHd = false)
{
    public bool IsSlim => Model == SkinModel.Slim;
    public string SiteUrl => "https://littleskin.cn/skinlib/show/" + Id.ToString(CultureInfo.InvariantCulture);
}

internal sealed record LittleSkinPage(IReadOnlyList<LittleSkinEntry> Entries, bool HasNext);

internal sealed class LittleSkinClient(DesktopContext context)
{
    private const string Origin = "https://littleskin.cn";
    private readonly SemaphoreSlim _images = new(4, 4);
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, byte[]> _imageCache = new(StringComparer.Ordinal);

    public static string SearchUrl(string keyword, string sort, int page)
    {
        if (sort != "likes" && sort != "time")
            throw new ArgumentException("Unsupported sort.", nameof(sort));
        if (page < 1)
            throw new ArgumentOutOfRangeException(nameof(page));
        return $"{Origin}/skinlib/list?filter=skin&sort={sort}&page={page.ToString(CultureInfo.InvariantCulture)}&keyword={Uri.EscapeDataString((keyword ?? "").Trim())}";
    }

    public static LittleSkinPage ParsePage(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject root)
            throw new InvalidDataException("Invalid LittleSkin page.");
        bool hasNext = root["next_page_url"] is not null;
        var entries = new List<LittleSkinEntry>();
        if (root["data"] is JsonArray rows)
        {
            foreach (JsonNode? node in rows.Take(100))
            {
                if (node is not JsonObject item)
                    continue;
                string type = item["type"]?.ToString() ?? "";
                if (type != "alex" && type != "steve")
                    continue;
                if (!int.TryParse(item["tid"]?.ToString(), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out int id) || id < 1)
                    continue;
                string name = item["name"]?.ToString() ?? "";
                string author = item["nickname"]?.ToString() ?? "";
                int authorId = int.TryParse(item["uploader"]?.ToString(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int uploader) ? uploader : 0;
                long likes = long.TryParse(item["likes"]?.ToString(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long count) ? count : 0;
                entries.Add(new LittleSkinEntry(id, name, author, authorId, likes,
                    type == "alex" ? SkinModel.Slim : SkinModel.Classic));
            }
        }
        return new LittleSkinPage(entries, hasNext);
    }

    public async Task<LittleSkinPage> SearchAsync(string keyword, string sort, int page, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, SearchUrl(keyword, sort, page));
        byte[] bytes = await SkinHttp.SendAsync(context, request, ct).ConfigureAwait(false);
        return ParsePage(DecodeText(bytes));
    }

    public async Task<LittleSkinEntry> DetailsAsync(LittleSkinEntry entry, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{Origin}/skinlib/info/{entry.Id.ToString(CultureInfo.InvariantCulture)}");
        byte[] bytes = await SkinHttp.SendAsync(context, request, ct).ConfigureAwait(false);
        if (JsonNode.Parse(DecodeText(bytes)) is not JsonObject info)
            throw new InvalidDataException("This skin is unavailable.");
        string hash = info["hash"]?.ToString() ?? "";
        string model = info["type"]?.ToString() ?? "";
        if (!Regex.IsMatch(hash, @"\A[a-f0-9]{64}\z") || (model != "alex" && model != "steve") ||
            !BoolField(info, "public"))
            throw new InvalidDataException("This skin is unavailable.");
        string name = info["name"]?.ToString() ?? entry.Name;
        int uploader = IntField(info, "uploader", entry.AuthorId);
        long likes = LongField(info, "likes", entry.Likes);
        return entry with
        {
            Name = name,
            AuthorId = uploader,
            Likes = likes,
            Model = model == "alex" ? SkinModel.Slim : SkinModel.Classic,
            Hash = hash,
            IsHd = BoolField(info, "hd")
        };
    }

    public async Task<byte[]> SkinFileAsync(LittleSkinEntry entry, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(entry.Hash))
            entry = await DetailsAsync(entry, ct).ConfigureAwait(false);
        if (!Regex.IsMatch(entry.Hash, @"\A[a-f0-9]{64}\z"))
            throw new InvalidDataException("Invalid skin hash.");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Origin}/textures/{entry.Hash}");
        byte[] bytes = await SkinHttp.SendAsync(context, request, ct).ConfigureAwait(false);
        string digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(digest, entry.Hash, StringComparison.Ordinal))
            throw new InvalidDataException("Skin checksum does not match LittleSkin metadata.");
        if (bytes.Length < 24 || bytes[0] != 137 || bytes[1] != 80)
            throw new InvalidDataException("Not a PNG skin.");
        SkinImage.Decode(bytes);
        return bytes;
    }

    public async Task<byte[]> ImageBytesAsync(int id, bool avatar, CancellationToken ct)
    {
        string url = avatar
            ? $"{Origin}/avatar/user/{id.ToString(CultureInfo.InvariantCulture)}?png=1"
            : $"{Origin}/preview/{id.ToString(CultureInfo.InvariantCulture)}?png=1";
        lock (_cacheLock)
        {
            if (_imageCache.TryGetValue(url, out byte[]? cached))
                return cached;
        }
        await _images.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (_cacheLock)
            {
                if (_imageCache.TryGetValue(url, out byte[]? cached))
                    return cached;
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            byte[] data = await SkinHttp.SendAsync(context, request, ct).ConfigureAwait(false);
            lock (_cacheLock)
            {
                if (_imageCache.Count >= 40)
                    _imageCache.Clear();
                _imageCache[url] = data;
            }
            return data;
        }
        finally
        {
            _images.Release();
        }
    }

    private static int IntField(JsonObject item, string name, int fallback) =>
        int.TryParse(item[name]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : fallback;

    private static long LongField(JsonObject item, string name, long fallback) =>
        long.TryParse(item[name]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value)
            ? value
            : fallback;

    private static bool BoolField(JsonObject item, string name)
    {
        if (item[name] is JsonValue value)
        {
            if (value.TryGetValue<bool>(out bool result))
                return result;
            if (bool.TryParse(value.ToString(), out result))
                return result;
        }
        return false;
    }

    private static string DecodeText(byte[] bytes) =>
        Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
}
