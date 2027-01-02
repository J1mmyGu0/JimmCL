using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.Skins;

internal sealed record MinecraftSkinInfo(string State, string Url, string Variant)
{
    public bool IsActive => string.Equals(State, "ACTIVE", StringComparison.OrdinalIgnoreCase);
    public bool IsSlim => string.Equals(Variant, "SLIM", StringComparison.OrdinalIgnoreCase);
}

internal sealed record MinecraftCapeInfo(string Id, string Alias, string State, string Url)
{
    public bool IsActive => string.Equals(State, "ACTIVE", StringComparison.OrdinalIgnoreCase);
}

internal sealed record MinecraftProfile(
    string Id,
    string Name,
    IReadOnlyList<MinecraftSkinInfo> Skins,
    IReadOnlyList<MinecraftCapeInfo> Capes);

internal sealed class NoActiveSkinException() : InvalidOperationException("No active Minecraft skin.") { }
internal sealed class SkinSyncException() : InvalidOperationException("The latest skin is still syncing.") { }

internal sealed class MinecraftSkinClient(DesktopContext context)
{
    private const string Origin = "https://api.minecraftservices.com/minecraft/";
    private const string TextureHost = "textures.minecraft.net";
    private static readonly SemaphoreSlim MutationLock = new(1, 1);

    public static bool IsMicrosoftAccount(GameAccount? account) =>
        account is { Type: "msa" } && string.IsNullOrEmpty(account.AuthServer) &&
        !string.IsNullOrWhiteSpace(account.AccessToken) && !string.IsNullOrWhiteSpace(account.Uuid);

    public static string NormalizeUuid(string value) =>
        (value ?? "").Replace("-", "").Trim();

    public async Task<MinecraftProfile> GetProfileAsync(string token, string expectedUuid, CancellationToken ct)
    {
        JsonObject root = await GetProfileJsonAsync(token, expectedUuid, ct).ConfigureAwait(false);
        return ParseProfile(root);
    }

    public async Task<string> ApplySkinAsync(byte[] png, bool slim, string token, string expectedUuid,
        string source, CancellationToken ct, Func<bool> stillSelected)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(expectedUuid))
            throw new UnauthorizedAccessException("Please sign in to Microsoft first.");
        var texture = SkinImage.Decode(png);
        if (!SkinImage.IsJavaSkin(texture))
            throw new InvalidDataException("Minecraft Java requires a 64 × 64 or 64 × 32 skin.");

        return (await ApplySkinCoreAsync(png, slim, token, expectedUuid, source, ct, stillSelected).ConfigureAwait(false))!;
    }

    internal async Task<bool> ApplyCurrentModelAsync(bool slim, string token, string expectedUuid,
        CancellationToken ct, Func<bool> stillSelected)
    {
        var backup = await ApplySkinCoreAsync(null, slim, token, expectedUuid, slim ? "model:slim" : "model:classic",
            ct, stillSelected).ConfigureAwait(false);
        return backup is not null;
    }

    // A model-only change reuses the active PNG. Only that operation can be a no-op.
    private async Task<string?> ApplySkinCoreAsync(byte[]? png, bool slim, string token, string expectedUuid,
        string source, CancellationToken ct, Func<bool> stillSelected)
    {
        void CheckSelection()
        {
            ct.ThrowIfCancellationRequested();
            if (!stillSelected())
                throw new UnauthorizedAccessException("The selected account changed.");
        }

        await MutationLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (png is null) CheckSelection();
            JsonObject root = await GetProfileJsonAsync(token, expectedUuid, ct).ConfigureAwait(false);
            JsonObject? activeSkin = null;
            if (root["skins"] is JsonArray skins)
            {
                activeSkin = skins.OfType<JsonObject>().FirstOrDefault(skin =>
                    string.Equals(skin["state"]?.ToString(), "ACTIVE", StringComparison.OrdinalIgnoreCase));
            }

            if (png is null) CheckSelection();
            byte[]? previous = null;
            if (activeSkin is not null)
            {
                var recent = png is null ? context.RecentSkinUpload : null;
                var variant = activeSkin["variant"]?.ToString();
                if (recent is { } last && !string.Equals(variant, last.Slim ? "SLIM" : "CLASSIC", StringComparison.OrdinalIgnoreCase))
                    throw new SkinSyncException();
                if (png is null && string.Equals(variant, slim ? "SLIM" : "CLASSIC", StringComparison.OrdinalIgnoreCase))
                    return null;

                string previousUrl = activeSkin["url"]?.ToString() ?? "";
                previous = await MinecraftTextureAsync(previousUrl, ct).ConfigureAwait(false);
                var texture = SkinImage.Decode(previous);
                if (!SkinImage.IsJavaSkin(texture))
                    throw new InvalidDataException("The current skin is not a valid Java skin.");
                if (recent is { } applied && !texture.Pixels.AsSpan().SequenceEqual(SkinImage.Decode(applied.Png).Pixels))
                    throw new SkinSyncException();
                if (png is null) CheckSelection();
                png ??= previous;
            }
            else if (png is null) throw new NoActiveSkinException();

            string folder = Path.Combine(LegacyDirectories.Resolve(context.Data, "skins"),
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
                Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            JsonNode? previousSkin = activeSkin is null ? null : activeSkin.DeepClone();
            var metadata = new JsonObject
            {
                ["profileId"] = expectedUuid,
                ["previousSkin"] = previousSkin,
                ["restoreDefault"] = activeSkin is null,
                ["replacement"] = source
            };

            if (previous is not null)
                WriteDurable(Path.Combine(folder, "previous.png"), previous);
            // Write recovery metadata only after the old skin is safely stored.
            WriteDurable(Path.Combine(folder, "restore.json"), Encoding.UTF8.GetBytes(metadata.ToJsonString()));

            CheckSelection();

            using var upload = CreateBearerRequest(HttpMethod.Post, Origin + "profile/skins", token);
            var form = new MultipartFormDataContent();
            form.Add(new StringContent(slim ? "slim" : "classic"), "variant");
            var file = new ByteArrayContent(png);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "file", "skin.png");
            upload.Content = form;
            byte[] response = await SkinHttp.SendAsync(context, upload, ct, SkinHttp.MaxJsonBytes).ConfigureAwait(false);
            string textureUrl = "";
            try
            {
                if (response.Length > 0 && JsonNode.Parse(response) is JsonObject updated &&
                    string.Equals(NormalizeUuid(updated["id"]?.ToString() ?? ""), NormalizeUuid(expectedUuid),
                        StringComparison.OrdinalIgnoreCase))
                    textureUrl = TextureUri(ParseProfile(updated).Skins.FirstOrDefault(skin => skin.IsActive)?.Url ?? "")?.AbsoluteUri ?? "";
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { }
            // A successful upload must refresh locally even if the service
            // returns no profile or its public texture endpoint is delayed.
            await context.NotifySkinAppliedAsync(png, expectedUuid, textureUrl, stillSelected, slim).ConfigureAwait(false);
            return folder;
        }
        finally
        {
            MutationLock.Release();
        }
    }

    public async Task ChangeCapeAsync(string? capeId, string token, string expectedUuid,
        CancellationToken ct, Func<bool> stillSelected)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(expectedUuid))
            throw new UnauthorizedAccessException("Please sign in to Microsoft first.");
        await MutationLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            JsonObject root = await GetProfileJsonAsync(token, expectedUuid, ct).ConfigureAwait(false);
            var profile = ParseProfile(root);
            if (capeId is not null && !profile.Capes.Any(cape =>
                    string.Equals(cape.Id, capeId, StringComparison.Ordinal)))
                throw new UnauthorizedAccessException("This cape does not belong to the account.");
            ct.ThrowIfCancellationRequested();
            if (!stillSelected())
                throw new UnauthorizedAccessException("The selected account changed.");

            using var request = CreateBearerRequest(
                capeId is null ? HttpMethod.Delete : HttpMethod.Put,
                Origin + "profile/capes/active", token);
            if (capeId is not null)
            {
                request.Content = new StringContent(
                    new JsonObject { ["capeId"] = capeId }.ToJsonString(),
                    Encoding.UTF8, "application/json");
            }
            await SkinHttp.SendAsync(context, request, ct, SkinHttp.MaxJsonBytes).ConfigureAwait(false);
        }
        finally
        {
            MutationLock.Release();
        }
    }

    internal static Uri? TextureUri(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? url) ||
            (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp) ||
            !string.Equals(url.Host, TextureHost, StringComparison.OrdinalIgnoreCase) ||
            url.UserInfo.Length != 0 || !url.IsDefaultPort || url.Query.Length != 0 || url.Fragment.Length != 0 ||
            url.Segments.Length != 3 || url.Segments[1] != "texture/" ||
            url.Segments[2].Length is < 16 or > 64 || !url.Segments[2].All(Uri.IsHexDigit))
            return null;
        return new UriBuilder(url) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
    }

    public async Task<byte[]> MinecraftTextureAsync(string address, CancellationToken ct)
    {
        Uri secure = TextureUri(address) ?? throw new InvalidDataException("Unexpected Minecraft texture URL.");
        using var request = new HttpRequestMessage(HttpMethod.Get, secure);
        return await SkinHttp.SendAsync(context, request, ct).ConfigureAwait(false);
    }

    internal async Task<Uri?> PublicSkinAsync(string uuid, CancellationToken ct,HttpClient? client = null)
    {
        if (!Guid.TryParse(uuid, out var id)) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://sessionserver.mojang.com/session/minecraft/profile/" + id.ToString("N"));
        byte[] bytes = await SkinHttp.SendAsync(client ?? context.Http,request,ct,SkinHttp.MaxJsonBytes).ConfigureAwait(false);
        if (bytes.Length == 0 || JsonNode.Parse(bytes)?["properties"] is not JsonArray properties) return null;
        var encoded = properties.OfType<JsonObject>().FirstOrDefault(property =>
            property["name"]?.ToString() == "textures")?["value"]?.ToString();
        if (string.IsNullOrEmpty(encoded)) return null;
        var skin = JsonNode.Parse(Convert.FromBase64String(encoded))?["textures"]?["SKIN"]?["url"]?.ToString();
        return skin is null ? null : TextureUri(skin);
    }

    private async Task<JsonObject> GetProfileJsonAsync(string token, string expectedUuid, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(expectedUuid))
            throw new UnauthorizedAccessException("Please sign in to Microsoft first.");
        using var request = CreateBearerRequest(HttpMethod.Get, Origin + "profile", token);
        byte[] bytes = await SkinHttp.SendAsync(context, request, ct, SkinHttp.MaxJsonBytes).ConfigureAwait(false);
        string text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        if (JsonNode.Parse(text) is not JsonObject root)
            throw new InvalidDataException("Invalid Minecraft profile.");
        string profileId = root["id"]?.ToString() ?? "";
        if (!string.Equals(NormalizeUuid(profileId), NormalizeUuid(expectedUuid), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The selected account has changed.");
        return root;
    }

    private static MinecraftProfile ParseProfile(JsonObject root)
    {
        string id = root["id"]?.ToString() ?? "";
        string name = root["name"]?.ToString() ?? "";
        var skins = new List<MinecraftSkinInfo>();
        if (root["skins"] is JsonArray skinRows)
        {
            foreach (JsonObject skin in skinRows.OfType<JsonObject>())
            {
                skins.Add(new MinecraftSkinInfo(
                    skin["state"]?.ToString() ?? "",
                    skin["url"]?.ToString() ?? "",
                    skin["variant"]?.ToString() ?? ""));
            }
        }
        var capes = new List<MinecraftCapeInfo>();
        if (root["capes"] is JsonArray capeRows)
        {
            foreach (JsonObject cape in capeRows.OfType<JsonObject>())
            {
                capes.Add(new MinecraftCapeInfo(
                    cape["id"]?.ToString() ?? "",
                    cape["alias"]?.ToString() ?? "",
                    cape["state"]?.ToString() ?? "",
                    cape["url"]?.ToString() ?? ""));
            }
        }
        return new MinecraftProfile(id, name, skins, capes);
    }

    private static HttpRequestMessage CreateBearerRequest(HttpMethod method, string url, string token) =>
        SkinHttp.CreateBearerRequest(method, url, token);

    private static void WriteDurable(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes, 0, bytes.Length);
        file.Flush(flushToDisk: true);
    }
}
