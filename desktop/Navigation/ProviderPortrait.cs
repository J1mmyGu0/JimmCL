#if !JIMMCL_ONLINE_ONLY
using System.Buffers.Binary;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Skins;

namespace JimmCL.Desktop;

internal sealed record ProviderPortrait(SkinTexture Face,SkinTexture? Hat)
{
    // A new login creates a new GameAccount, even for the same UUID. Keep only
    // the small cropped pixels while that session is alive, never a disk copy.
    static readonly ConditionalWeakTable<GameAccount,ProviderPortrait> Cache = new();
#if !SOCIAL_HEADLESS_TESTS
    static readonly HttpClient Anonymous = new(new WebPolicy.HttpsOnly(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false }));
#endif
    static readonly JsonDocumentOptions Json = new() { AllowDuplicateProperties = false, MaxDepth = 16 };

    internal static async Task<ProviderPortrait?> LoadAsync(DesktopContext context,GameAccount account,CancellationToken ct)
    {
        if (Cache.TryGetValue(account,out var cached)) return cached;
        if (account.AuthServer is not { } server) return null;
#if SOCIAL_HEADLESS_TESTS
        if (context.Accounts.ProviderFixture is not { } http) return null;
#else
        var http = Anonymous;
#endif
        var result = await FetchAsync(http,server,account.Uuid,account.Name,ct).ConfigureAwait(false);
        if (result != null && !ct.IsCancellationRequested) Cache.AddOrUpdate(account,result);
        return result;
    }

    static async Task<byte[]> GetAsync(HttpClient http,Uri address,int limit,CancellationToken ct)
    {
        using var response = await http.GetAsync(address,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK ||
            response.RequestMessage?.RequestUri is { } final && final != address)
            throw new InvalidDataException();
        await response.Content.LoadIntoBufferAsync(limit,ct).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    internal static async Task<ProviderPortrait?> FetchAsync(HttpClient http,string server,string uuid,string name,CancellationToken ct)
    {
        try
        {
            if (!Guid.TryParseExact(uuid,"N",out var id) || id == Guid.Empty) return null;
            var root = YggdrasilClient.Server(server);
            var profile = new Uri(root,"sessionserver/session/minecraft/profile/" + id.ToString("N"));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var token = timeout.Token;
            using var reply = JsonDocument.Parse(await GetAsync(http,profile,64*1024,token).ConfigureAwait(false),Json);
            var player = reply.RootElement;
            bool Matches(JsonElement value) => Guid.TryParse(value.GetString(),out var found) && found == id;
            if (!Matches(player.GetProperty("id")) || player.GetProperty("name").GetString() != name) return null;
            var property = player.GetProperty("properties").EnumerateArray()
                .Single(p => p.GetProperty("name").ValueEquals("textures"));
            using var data = JsonDocument.Parse(property.GetProperty("value").GetBytesFromBase64(),Json);
            var payload = data.RootElement;
            if (payload.TryGetProperty("profileId",out var owner) && !Matches(owner) ||
                payload.TryGetProperty("profileName",out var username) && username.GetString() != name) return null;
            var url = payload.GetProperty("textures").GetProperty("SKIN").GetProperty("url").GetString();
            if (!Uri.TryCreate(url,UriKind.Absolute,out var skin) || !WebPolicy.IsHttps(skin) ||
                !skin.IsWellFormedOriginalString() || skin.GetLeftPart(UriPartial.Authority).Contains('@') ||
                skin.Query.Length != 0 || skin.Fragment.Length != 0 || skin.Port != root.Port ||
                !skin.IdnHost.Equals(root.IdnHost,StringComparison.OrdinalIgnoreCase)) return null;

            token.ThrowIfCancellationRequested();
            var png = await GetAsync(http,skin,SkinImage.MaxFileBytes,token).ConfigureAwait(false);
            // Cap the raw image before inflating untrusted PNG data for a 64 DIP avatar.
            if (png.Length < 33 || !png.AsSpan(12,4).SequenceEqual("IHDR"u8) ||
                BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)) > 1024 ||
                BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)) > 1024) return null;
            var texture = SkinImage.Decode(png);
            return SkinImage.IsWardrobeLayout(texture) && MainWindow.PortraitPixels(texture) is { } pixels
                ? new(pixels.Face,pixels.Hat) : null;
        }
        // Optional, public metadata. Never expose the provider's response or interfere with sign-in.
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }
}
#endif
