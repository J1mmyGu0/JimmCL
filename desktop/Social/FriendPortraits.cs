using System.Net;
using System.Text.Json;
using JimmCL.Desktop.Skins;

namespace JimmCL.Desktop.Social;

// Called on the UI thread. Repeated presence frames reuse a cached portrait
// or the same pending lookup. The public requests carry no account tokens.
internal sealed class FriendPortraits(DesktopContext context) : IDisposable
{
    private sealed record Entry(string Pixels,DateTimeOffset Until);
    private static readonly HttpClient PublicHttp = new(new WebPolicy.HttpsOnly(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }));
    private readonly CancellationTokenSource stop = new();
    private readonly Dictionary<string,Entry> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Task<string>> pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<DateTimeOffset> requests = new();
#if SOCIAL_HEADLESS_TESTS
    internal static Func<string,CancellationToken,Task<string>>? TestLookup { get; set; }
#endif

    internal Task<string> GetAsync(string name,string revision)
    {
        string key = name + ":" + revision;
        var now = DateTimeOffset.UtcNow;
        if (stop.IsCancellationRequested || !ProfileFace.ValidName(name) || !ProfileFace.ValidRevision(revision))
            return Task.FromResult("");
        if (cache.TryGetValue(key,out var entry) && entry.Until > now) return Task.FromResult(entry.Pixels);
        if (pending.TryGetValue(key,out var active)) return active;
        while (requests.TryPeek(out var oldest) && now-oldest >= TimeSpan.FromMinutes(1)) requests.Dequeue();
        if (requests.Count >= 20 || pending.Count >= 6) return Task.FromResult("");
        requests.Enqueue(now);
        return pending[key] = FetchAsync(key,name);
    }

    private async Task<string> FetchAsync(string key,string name)
    {
        // Publish the pending task before an immediate cache or fixture result completes.
        await Task.Yield();
        string pixels = "";
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            pixels = await LookupAsync(name,deadline.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or ArgumentException or FormatException
            or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or OperationCanceledException
            or OverflowException or KeyNotFoundException)
        {
            // A public profile may be unavailable or have no uploaded skin.
        }
        finally { pending.Remove(key); }
        if (!stop.IsCancellationRequested)
        {
            if (cache.Count >= 128 && !cache.ContainsKey(key))
                cache.Remove(cache.MinBy(x => x.Value.Until).Key);
            cache[key] = new(pixels,DateTimeOffset.UtcNow.AddMinutes(pixels.Length == 0 ? 1 : 15));
        }
        return pixels;
    }

    private async Task<string> LookupAsync(string name,CancellationToken token)
    {
#if SOCIAL_HEADLESS_TESTS
        if (TestLookup is { } fixture) return await fixture(name,token);
#endif
        using var profileRequest = new HttpRequestMessage(HttpMethod.Get,
            "https://api.minecraftservices.com/minecraft/profile/lookup/name/" + Uri.EscapeDataString(name));
        var profile = await SkinHttp.SendAsync(PublicHttp,profileRequest,token,8192).ConfigureAwait(false);
        if (profile.Length == 0) return "";
        using var parsed = JsonDocument.Parse(profile);
        if (!parsed.RootElement.TryGetProperty("id",out var id) || !Guid.TryParse(id.GetString(),out var uuid))
            return "";
        var texture = await new MinecraftSkinClient(context).PublicSkinAsync(uuid.ToString("N"),token,PublicHttp).ConfigureAwait(false);
        if (texture == null) return "";
        using var imageRequest = new HttpRequestMessage(HttpMethod.Get,texture);
        var png = await SkinHttp.SendAsync(PublicHttp,imageRequest,token,64 * 1024).ConfigureAwait(false);
        return ProfileFace.FromPng(png);
    }

    public void Dispose() => stop.Cancel();
}
