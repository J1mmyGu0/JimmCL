using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JimmCL.Desktop.Skins;

namespace JimmCL.Desktop.Game;

internal sealed class Accounts(DesktopContext context)
{
    // JimmCL's public desktop registration also scopes the profile and refresh token.
    const string DefaultClient = "6c7a72a2-eb07-4179-b567-bff878c9a4cb";
    internal static readonly string Client = ReadClient();
    private static string ReadClient()
    {
        var registration = typeof(Accounts).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(a => a.Key == "JimmCL.DistributionRegistration")?.Value;
        if (registration != null) return Guid.ParseExact(registration, "D").ToString("D");
        return DefaultClient;
    }
    // Pre.4 used the default registration. Never submit an existing refresh
    // token under another client, even after installing a distribution build.
    static bool KnownIssuer(string issuer) => issuer == Client || issuer == DefaultClient;
    static string CredentialKey(string issuer,string slot) =>
        "msa-" + issuer + (slot.Length == 0 ? "" : "-" + Guid.ParseExact(slot, "N").ToString("N"));
    const string Authority = "https://login.microsoftonline.com/consumers/oauth2/v2.0/";
    const string Scope = "XboxLive.signin offline_access";
    const string Minecraft = "https://api.minecraftservices.com/";
    static readonly JsonSerializerOptions ServiceJson = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = null };
    readonly SemaphoreSlim gate = new(1);
    GameAccount? session;
    DateTimeOffset validUntil;
    internal event Action? ProfileChanged;

    internal bool HasProfile => context.Settings.Microsoft &&
        KnownIssuer(context.Settings.ProfileIssuer);
    internal IEnumerable<SavedMicrosoftProfile> SavedProfiles => context.Settings.MicrosoftProfiles
        .Where(profile => KnownIssuer(profile.Issuer)).DistinctBy(profile => (profile.Issuer,profile.Credential));
    bool Online => HasProfile && (LaunchPolicy.OnlineOnly || context.Settings.PreferMicrosoft != false);
    GameAccount? ActiveSession => !LaunchPolicy.OnlineOnly || session is { Type: "msa", AuthServer: null }
        ? session : null;
    public GameAccount Current => ActiveSession is { AuthServer: not null } provider ? provider : Online
        ? ActiveSession ?? new GameAccount(context.Settings.ProfileName, context.Settings.ProfileUuid, "") { ClientId = context.Settings.ProfileIssuer }
        : LaunchPolicy.OnlineOnly ? new GameAccount("", "", "", "signed-out") : Offline(context.Settings.OfflineName);

    static GameAccount Offline(string name)
    {
        var data = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        data[6] = (byte)((data[6] & 15) | 48);
        data[8] = (byte)((data[8] & 63) | 128);
        return new GameAccount(name, Convert.ToHexStringLower(data), "", "legacy");
    }

    public void SelectMode(bool microsoft)
    {
        if (!microsoft && LaunchPolicy.OnlineOnly) throw new InvalidOperationException(LaunchPolicy.Notice(context));
        if (gate.CurrentCount == 0) throw new InvalidOperationException("Sign-in in progress.");
        if (session?.AuthServer != null) session = null;
        if (!LaunchPolicy.OnlineOnly) context.Settings.PreferMicrosoft = microsoft;
        context.Save();
        ProfileChanged?.Invoke();
    }

    void Remember(string issuer,string slot,string name)
    {
        Forget(issuer,slot);
        context.Settings.MicrosoftProfiles.Insert(0, new(issuer,slot,name));
    }

    void Forget(string issuer,string slot) =>
        context.Settings.MicrosoftProfiles.RemoveAll(profile => profile.Issuer == issuer && profile.Credential == slot);

    async Task RememberActiveProfileAsync()
    {
        if (HasProfile && context.Settings.ProfileName.Length != 0 &&
            !string.IsNullOrEmpty(await context.Vault.ReadAsync(CredentialKey(context.Settings.ProfileIssuer,context.Settings.ProfileCredential))))
            Remember(context.Settings.ProfileIssuer,context.Settings.ProfileCredential, context.Settings.ProfileName);
    }

    void ClearProfile()
    {
        context.ClearAppliedSkin();
        session = null;
        context.Settings.Microsoft = false;
        context.Settings.ProfileIssuer = "";
        context.Settings.ProfileName = "";
        context.Settings.ProfileUuid = "";
        context.Settings.ProfileCredential = "";
        context.Settings.ProfileSkin = "";
    }

    public async Task SwitchMicrosoftAsync()
    {
        await gate.WaitAsync();
        try
        {
            await RememberActiveProfileAsync();
            ClearProfile();
            if (!LaunchPolicy.OnlineOnly) context.Settings.PreferMicrosoft = true;
            context.Save();
            ProfileChanged?.Invoke();
        }
        finally { gate.Release(); }
    }

    public async Task SignOut()
    {
        await gate.WaitAsync();
        try
        {
            if (session?.AuthServer != null) { session = null; ProfileChanged?.Invoke(); return; }
            if (HasProfile)
            {
                string slot = context.Settings.ProfileCredential;
                await context.Vault.DeleteAsync(CredentialKey(context.Settings.ProfileIssuer,slot));
                Forget(context.Settings.ProfileIssuer,slot);
            }
            ClearProfile();
            context.Save();
            ProfileChanged?.Invoke();
        }
        finally { gate.Release(); }
    }

    public void UseOffline(string name)
    {
        if (LaunchPolicy.OnlineOnly) throw new InvalidOperationException(LaunchPolicy.Notice(context));
        if (gate.CurrentCount == 0) throw new InvalidOperationException("Sign-in in progress.");
        if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_]{1,16}\z"))
            throw new ArgumentException(context.T("游戏名需为 1 至 16 位字母、数字或下划线。",
                "Use 1–16 letters, digits or underscores.", "遊戲名需為 1 至 16 位字母、數字或底線。"));
        if (session?.AuthServer != null) session = null;
        context.Settings.OfflineName = name;
        context.Settings.PreferMicrosoft = false;
        context.Settings.OfflineNames = context.Settings.OfflineNames.Prepend(name).Distinct().Take(20).ToList();
        context.Save();
        ProfileChanged?.Invoke();
    }

#if !JIMMCL_ONLINE_ONLY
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
            var authenticated = new GameAccount(profile["name"]!.GetValue<string>(),profile["id"]!.GetValue<string>(),
                json!["accessToken"]!.GetValue<string>(), "mojang")
                { AuthServer = server.AbsoluteUri, ClientId = "", ServiceUsername = username };
            context.Settings.PreferMicrosoft = null;
            session = authenticated;
            context.Save();
            ProfileChanged?.Invoke();
        }
        finally { gate.Release(); }
    }

#endif
    sealed class MicrosoftSignInExpiredException(string message) : InvalidOperationException(message);

    public async Task<GameAccount> ResolveAsync(CancellationToken ct, Func<Uri,string,Task>? present = null,
        SavedMicrosoftProfile? saved = null, Action<int>? progress = null)
    {
        await gate.WaitAsync(ct);
        try
        {
            progress?.Invoke(5);
            if (present == null)
            {
                var activeSession = ActiveSession;
                if (activeSession?.AuthServer != null) return activeSession;
                if (!Online)
                {
                    if (LaunchPolicy.OnlineOnly) throw new InvalidOperationException(LaunchPolicy.Notice(context));
                    var account = Current;
                    if (!Regex.IsMatch(account.Name, @"\A[A-Za-z0-9_]{1,16}\z"))
                        throw new InvalidOperationException(context.T("游戏名需为 1 至 16 位字母、数字或下划线。",
                            "Use 1–16 letters, digits or underscores for the player name.", "遊戲名需為 1 至 16 位字母、數字或底線。"));
                    return account;
                }
                if (activeSession != null && validUntil > DateTimeOffset.UtcNow.AddMinutes(3)) return activeSession;
            }

            JsonNode? tokens = null;
            var selected = saved != null && SavedProfiles.Contains(saved) ? saved : null;
            string issuer = present == null ? context.Settings.ProfileIssuer : selected?.Issuer ?? Client;
            string? slot = present == null ? context.Settings.ProfileCredential : selected?.Credential;
            if (slot != null)
            {
                var refresh = await context.Vault.ReadAsync(CredentialKey(issuer,slot));
                if (!string.IsNullOrEmpty(refresh))
                {
                    try
                    {
                        tokens = await Form(issuer,"token", new() {
                            ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["scope"] = Scope
                        }, ct);
                    }
                    catch (MicrosoftSignInExpiredException) when (present != null) { }
                }
            }
            if (tokens == null)
            {
                if (present == null) throw new InvalidOperationException(context.T(
                    "请先登录微软账号。", "Please sign in with Microsoft.", "請先登入微軟帳號。"));
                slot = null; // Reauthorization can select a different account.
                issuer = Client;
                var device = await Form(issuer,"devicecode", new() { ["tenant"] = "/consumers", ["scope"] = Scope }, ct);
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
                    tokens = await Form(issuer,"token", new() {
                        ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                        ["device_code"] = device["device_code"]!.GetValue<string>()
                    }, ct);
                    var error = tokens["error"]?.ToString();
                    if (error == "slow_down") delay += 5;
                    else if (error != "authorization_pending") break;
                }
            }
            progress?.Invoke(25);
            var access = tokens["access_token"]!.GetValue<string>();
            var xbox = await Post("https://user.auth.xboxlive.com/user/authenticate", new
            {
                Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com",
                    RpsTicket = access.StartsWith("d=", StringComparison.Ordinal) ? access : "d=" + access },
                RelyingParty = "http://auth.xboxlive.com", TokenType = "JWT"
            }, ct);
            progress?.Invoke(40);
            var xsts = await Post("https://xsts.auth.xboxlive.com/xsts/authorize", new
            {
                Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xbox["Token"]!.GetValue<string>() } },
                RelyingParty = "rp://api.minecraftservices.com/", TokenType = "JWT"
            }, ct);
            progress?.Invoke(55);
            var claims = xsts["DisplayClaims"]!["xui"]![0]!;
            var game = await Post(Minecraft + "authentication/login_with_xbox", new
            {
                identityToken = $"XBL3.0 x={claims["uhs"]};{xsts["Token"]}"
            }, ct);
            progress?.Invoke(70);
            var bearer = game["access_token"]!.GetValue<string>();
            using var request = new HttpRequestMessage(HttpMethod.Get, Minecraft + "minecraft/profile");
            request.Headers.Authorization = new("Bearer", bearer);
            using var response = await context.Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Minecraft profile · HTTP {(int)response.StatusCode}");
            var profile = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
            if (!Guid.TryParse(profile?["id"]?.ToString(), out var uuid))
                throw new InvalidDataException("Invalid Minecraft profile ID.");
            string profileId = uuid.ToString("N");
            if (slot is { Length: > 0 } && slot != profileId)
                throw new InvalidDataException("The saved Microsoft account returned a different Minecraft profile.");
            var result = new GameAccount(profile!["name"]!.GetValue<string>(), profileId, bearer)
                { Xuid = claims["xid"]?.ToString() ?? "", ClientId = issuer };
            ct.ThrowIfCancellationRequested();
            LaunchPolicy.RequireOnline(result);
            progress?.Invoke(98);
            bool usedSavedCredential = slot != null;
            slot ??= profileId;
            if (slot != context.Settings.ProfileCredential || issuer != context.Settings.ProfileIssuer) await RememberActiveProfileAsync();
            string? newRefresh = tokens["refresh_token"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(newRefresh) && !await context.Vault.SaveAsync(CredentialKey(issuer,slot), newRefresh))
                context.Status(context.T("系统钥匙串不可用，仅本次登录有效。", "Keyring unavailable. Signed in for this session only.", "系統鑰匙圈無法使用，僅本次登入有效。"));
            if (usedSavedCredential || !string.IsNullOrEmpty(newRefresh)) Remember(issuer,slot,result.Name);
            session = result;
            validUntil = DateTimeOffset.UtcNow.AddSeconds(game["expires_in"]?.GetValue<int>() ?? 3600);
            context.Settings.Microsoft = true;
            context.Settings.ProfileIssuer = issuer;
            context.Settings.ProfileName = result.Name;
            context.Settings.ProfileUuid = profileId;
            context.Settings.ProfileCredential = slot;
            if (!LaunchPolicy.OnlineOnly) context.Settings.PreferMicrosoft = true;
            var active = (profile["skins"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(s =>
                string.Equals(s["state"]?.ToString(), "ACTIVE", StringComparison.OrdinalIgnoreCase));
            context.Settings.ProfileSkin = MinecraftSkinClient.TextureUri(active?["url"]?.ToString() ?? "")?.AbsoluteUri ?? "";
            context.Save();
            ProfileChanged?.Invoke();
            progress?.Invoke(100);
            return result;
        }
        finally { gate.Release(); }
    }

    async Task<JsonNode> Form(string issuer,string endpoint, Dictionary<string,string> values, CancellationToken ct)
    {
        values["client_id"] = issuer;
        using var content = new FormUrlEncodedContent(values);
        using var response = await context.Http.PostAsync(Authority + endpoint, content, ct);
        var body = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
        if (!response.IsSuccessStatusCode)
        {
            var error = body?["error"]?.ToString();
            if (values.ContainsKey("refresh_token") && error == "invalid_grant")
                throw new MicrosoftSignInExpiredException(context.T("登录已过期，请重新登录。",
                    "Sign-in expired. Please sign in again.", "登入已過期，請重新登入。"));
            if (!values.ContainsKey("device_code") || error is not ("authorization_pending" or "slow_down"))
                throw new InvalidOperationException($"Microsoft · HTTP {(int)response.StatusCode} · {error}");
        }
        return body ?? throw new InvalidDataException("Microsoft");
    }
    async Task<JsonNode> Post(string url, object data, CancellationToken ct)
    {
        var address = new Uri(url);
        bool xbox = address.Host is "user.auth.xboxlive.com" or "xsts.auth.xboxlive.com";
        using var request = new HttpRequestMessage(HttpMethod.Post, address)
        {
            Content = JsonContent.Create(data, options: ServiceJson)
        };
        request.Headers.Accept.ParseAdd("application/json");
        if (xbox) request.Headers.Add("x-xbl-contract-version", "1");
        using var response = await context.Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            string error = $"{address.Host} · HTTP {(int)response.StatusCode}";
            if (xbox)
            {
                try
                {
                    var body = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
                    if (body is JsonObject details && uint.TryParse(details["XErr"]?.ToString(), out uint code))
                        error += $" · XErr {code}";
                }
                catch (JsonException) { } // Xbox can return an empty or non-JSON body.
            }
            throw new InvalidOperationException(error);
        }
        return await response.Content.ReadFromJsonAsync<JsonNode>(ct) ?? throw new InvalidDataException("Xbox");
    }
}
