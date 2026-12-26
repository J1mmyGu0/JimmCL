using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Game;

internal sealed class Accounts(DesktopContext context)
{
    // Match the public configuration contract of ModSecret.vb. Read it once so
    // a change during device authorization cannot switch the client or cache key.
    // Local JimmCL builds use the official public desktop client ID supplied
    // for this port. Environment/assembly metadata can still override it.
    const string DefaultPublicClientId = "00000000402b5328";
    static readonly string ConfiguredClient = (Environment.GetEnvironmentVariable("PCL_MS_CLIENT_ID") ??
        typeof(Accounts).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "PCL_MS_CLIENT_ID")?.Value ?? "").Trim();
    internal static readonly string Client = ConfiguredClient.Length > 0 ? ConfiguredClient : DefaultPublicClientId;
    static readonly string Key = "msa-" + Client;
    const string Authority = "https://login.microsoftonline.com/consumers/oauth2/v2.0/";
    const string Scope = "XboxLive.signin offline_access";
    const string Minecraft = "https://api.minecraftservices.com/";
    readonly SemaphoreSlim gate = new(1);
    GameAccount? session;
    DateTimeOffset validUntil;

    internal bool HasProfile => context.Settings.Microsoft && Client.Length > 0 &&
        string.Equals(context.Settings.ProfileIssuer, Client, StringComparison.Ordinal);
    bool Online => HasProfile && context.Settings.PreferMicrosoft != false;
    public GameAccount Current => session?.AuthServer != null ? session : Online
        ? session ?? new GameAccount(context.Settings.ProfileName, "", "")
        : Offline(context.Settings.OfflineName);

    static GameAccount Offline(string name)
    {
        var data = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        data[6] = (byte)((data[6] & 15) | 48);
        data[8] = (byte)((data[8] & 63) | 128);
        return new GameAccount(name, Convert.ToHexStringLower(data), "", "legacy");
    }

    public void SelectMode(bool microsoft)
    {
        if (gate.CurrentCount == 0) throw new InvalidOperationException("Sign-in in progress.");
        if (session?.AuthServer != null) session = null;
        context.Settings.PreferMicrosoft = microsoft;
        context.Save();
    }

    public async Task SignOut()
    {
        await gate.WaitAsync();
        try
        {
            bool external = session?.AuthServer != null;
            session = null;
            if (external) return;
            bool clear = HasProfile;
            context.Settings.Microsoft = false;
            context.Settings.ProfileIssuer = "";
            context.Settings.ProfileName = "";
            context.Settings.ProfileSkin = "";
            context.Save();
            if (clear) await context.Vault.DeleteAsync(Key);
        }
        finally { gate.Release(); }
    }

    public void UseOffline(string name)
    {
        if (gate.CurrentCount == 0) throw new InvalidOperationException("Sign-in in progress.");
        if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_]{1,16}\z"))
            throw new ArgumentException(context.T("游戏名需为 1 至 16 位字母、数字或下划线。",
                "Use 1–16 letters, digits or underscores.", "遊戲名需為 1 至 16 位字母、數字或底線。"));
        if (session?.AuthServer != null) session = null;
        context.Settings.OfflineName = name;
        context.Settings.PreferMicrosoft = false;
        context.Settings.OfflineNames = context.Settings.OfflineNames.Prepend(name).Distinct().Take(20).ToList();
        context.Save();
    }

    public async Task SignInServiceAsync(Uri server, string username, string password, CancellationToken ct)
    {
        if (!server.IsAbsoluteUri || server.Scheme != "https" || server.UserInfo != "" || server.Query != "" || server.Fragment != "")
            throw new ArgumentException("HTTPS");
        await gate.WaitAsync(ct);
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            using var response = await http.PostAsJsonAsync(new Uri(server,"authserver/authenticate"), new
            {
                agent = new { name = "Minecraft", version = 1 }, username, password, clientToken = Guid.NewGuid().ToString("N")
            },ct);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
            var profile = json?["selectedProfile"];
            if (profile == null) throw new InvalidOperationException(context.T("请在外置登录服务中选择角色。",
                "Select a character at your account provider.", "請在外部登入服務中選擇角色。"));
            context.Settings.PreferMicrosoft = null;
            session = new GameAccount(profile["name"]!.GetValue<string>(),profile["id"]!.GetValue<string>(),
                json!["accessToken"]!.GetValue<string>(), "mojang")
                { AuthServer = server.AbsoluteUri, ClientId = "", ServiceUsername = username };
            context.Save();
        }
        finally { gate.Release(); }
    }

    public async Task<GameAccount> ResolveAsync(CancellationToken ct, Func<Uri,string,Task>? present = null)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (present == null)
            {
                if (session?.AuthServer != null) return session;
                if (!Online)
                {
                    var account = Current;
                    if (!Regex.IsMatch(account.Name, @"\A[A-Za-z0-9_]{1,16}\z"))
                        throw new InvalidOperationException(context.T("游戏名需为 1 至 16 位字母、数字或下划线。",
                            "Use 1–16 letters, digits or underscores for the player name.", "遊戲名需為 1 至 16 位字母、數字或底線。"));
                    return account;
                }
                if (session != null && validUntil > DateTimeOffset.UtcNow.AddMinutes(3)) return session;
            }

            JsonNode tokens;
            if (present != null)
            {
                var device = await Form("devicecode", new() { ["tenant"] = "/consumers", ["scope"] = Scope }, ct);
                var url = new Uri(device["verification_uri"]!.GetValue<string>());
                if (url.Scheme != "https" || !(url.Host is "microsoft.com" or "www.microsoft.com" or "login.microsoftonline.com" or "microsoft.com.cn"))
                    throw new InvalidDataException("Unexpected Microsoft verification address.");
                await present(url, device["user_code"]!.GetValue<string>());
                var delay = Math.Max(device["interval"]?.GetValue<int>() ?? 5, 2);
                var until = DateTimeOffset.UtcNow.AddSeconds(device["expires_in"]?.GetValue<int>() ?? 900);
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(delay), ct);
                    if (DateTimeOffset.UtcNow >= until) throw new TimeoutException("Microsoft sign-in expired.");
                    tokens = await Form("token", new() {
                        ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                        ["device_code"] = device["device_code"]!.GetValue<string>()
                    }, ct);
                    var error = tokens["error"]?.ToString();
                    if (error == "slow_down") delay += 5;
                    else if (error != "authorization_pending") break;
                }
            }
            else
            {
                var refresh = await context.Vault.ReadAsync(Key);
                if (string.IsNullOrEmpty(refresh)) throw new InvalidOperationException(context.T(
                    "请先登录微软账号。", "Please sign in with Microsoft.", "請先登入微軟帳號。"));
                // WPF MsLoginStep1Refresh uses the live OAuth endpoint for
                // refresh tokens, while device-code polling uses the v2 token
                // endpoint (MyMsgLogin.xaml.vb:108-115).
                using var refreshRequest = new HttpRequestMessage(HttpMethod.Post, "https://login.live.com/oauth20_token.srf")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["client_id"] = Client,
                        ["refresh_token"] = refresh,
                        ["grant_type"] = "refresh_token",
                        ["scope"] = Scope
                    })
                };
                refreshRequest.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.5");
                refreshRequest.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
                using var refreshResponse = await context.Http.SendAsync(refreshRequest, ct);
                string body = await refreshResponse.Content.ReadAsStringAsync(ct);
                if (!refreshResponse.IsSuccessStatusCode)
                {
                    bool expired = body.Contains("must sign in again", StringComparison.OrdinalIgnoreCase) ||
                        body.Contains("is not valid", StringComparison.OrdinalIgnoreCase) ||
                        body.Contains("expired", StringComparison.OrdinalIgnoreCase);
                    throw new InvalidOperationException(expired
                        ? context.T("登录已过期，请重新登录。", "Sign-in expired. Please sign in again.", "登入已過期，請重新登入。")
                        : $"Microsoft OAuth · HTTP {(int)refreshResponse.StatusCode}");
                }
                tokens = JsonNode.Parse(body) ?? throw new InvalidDataException("Empty Microsoft OAuth response.");
            }

            var access = tokens["access_token"]!.GetValue<string>();
            var xbox = await Post("https://user.auth.xboxlive.com/user/authenticate", new
            {
                Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = "d=" + access },
                RelyingParty = "http://auth.xboxlive.com", TokenType = "JWT"
            }, ct);
            var xsts = await Post("https://xsts.auth.xboxlive.com/xsts/authorize", new
            {
                Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xbox["Token"]!.GetValue<string>() } },
                RelyingParty = "rp://api.minecraftservices.com/", TokenType = "JWT"
            }, ct);
            var claims = xsts["DisplayClaims"]!["xui"]![0]!;
            var game = await Post(Minecraft + "authentication/login_with_xbox", new
            {
                identityToken = $"XBL3.0 x={claims["uhs"]};{xsts["Token"]}"
            }, ct);
            var bearer = game["access_token"]!.GetValue<string>();
            using var request = new HttpRequestMessage(HttpMethod.Get, Minecraft + "minecraft/profile");
            request.Headers.Authorization = new("Bearer", bearer);
            using var response = await context.Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Minecraft profile · HTTP {(int)response.StatusCode}");
            var profile = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
            var result = new GameAccount(profile!["name"]!.GetValue<string>(), profile["id"]!.GetValue<string>(), bearer)
                { Xuid = claims["xid"]?.ToString() ?? "", ClientId = Client };
            if (tokens["refresh_token"] is JsonNode newRefresh && !await context.Vault.SaveAsync(Key, newRefresh.GetValue<string>()))
                context.Status(context.T("系统钥匙串不可用，仅本次登录有效。", "Keyring unavailable. Signed in for this session only.", "系統鑰匙圈無法使用，僅本次登入有效。"));
            session = result;
            validUntil = DateTimeOffset.UtcNow.AddSeconds(game["expires_in"]?.GetValue<int>() ?? 3600);
            context.Settings.Microsoft = true;
            context.Settings.ProfileIssuer = Client;
            context.Settings.ProfileName = result.Name;
            context.Settings.PreferMicrosoft = true;
            var active = (profile["skins"] as JsonArray)?.FirstOrDefault(s => s?["state"]?.ToString() == "ACTIVE");
            context.Settings.ProfileSkin = active?["url"]?.ToString() ?? "";
            context.Save();
            return result;
        }
        finally { gate.Release(); }
    }

    async Task<JsonNode> Form(string endpoint, Dictionary<string,string> values, CancellationToken ct)
    {
        values["client_id"] = Client;
        using var content = new FormUrlEncodedContent(values);
        using var response = await context.Http.PostAsync(Authority + endpoint, content, ct);
        var body = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
        if (!response.IsSuccessStatusCode && body?["error"]?.ToString() is not ("authorization_pending" or "slow_down"))
            throw new InvalidOperationException($"Microsoft · HTTP {(int)response.StatusCode} · {body?["error"]}");
        return body ?? throw new InvalidDataException("Microsoft");
    }
    async Task<JsonNode> Post(string url, object data, CancellationToken ct)
    {
        using var response = await context.Http.PostAsJsonAsync(url, data, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"{new Uri(url).Host} · HTTP {(int)response.StatusCode}");
        return await response.Content.ReadFromJsonAsync<JsonNode>(ct) ?? throw new InvalidDataException("Xbox");
    }
}
