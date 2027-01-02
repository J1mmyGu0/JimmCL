#if !JIMMCL_ONLINE_ONLY
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace JimmCL.Desktop.Game;

// The caller supplies a dedicated client with automatic redirects and cookies disabled.
internal sealed class YggdrasilClient(DesktopContext context, HttpClient http)
{
    private sealed record Profile(string Id, string Name);
    private sealed class Reply
    {
        public string? ClientToken { get; init; }
        public string? AccessToken { get; init; }
        public Profile? SelectedProfile { get; init; }
        public Profile[]? AvailableProfiles { get; init; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false
    };

    internal static Uri Server(string value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) || !WebPolicy.IsHttps(uri) ||
            !uri.IsWellFormedOriginalString() || uri.Port <= 0 ||
            uri.GetLeftPart(UriPartial.Authority).Contains('@') || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("HTTPS", nameof(value));
        return uri.AbsolutePath.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
    }

    private InvalidDataException InvalidReply() => new(context.T(
        "登录服务返回的令牌或角色信息无效。", "The provider returned an invalid token or profile.",
        "登入服務傳回的權杖或角色資訊無效。"));

    private Profile Validate(Profile? profile)
    {
        if (profile?.Name is not { Length: > 0 and <= 16 } name ||
            !name.All(c => char.IsLetterOrDigit(c) || c == '_') ||
            profile.Id is not { Length: 32 or 36 } uuid ||
            !Guid.TryParseExact(uuid, uuid.Length == 32 ? "N" : "D", out var id) || id == Guid.Empty)
            throw InvalidReply();
        return new Profile(id.ToString("N"), name);
    }

    private Profile[] Profiles(Reply reply)
    {
        var profiles = (reply.AvailableProfiles ?? []).Select(Validate).ToArray();
        if (profiles.DistinctBy(p => p.Id).Count() != profiles.Length ||
            profiles.DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Count() != profiles.Length)
            throw InvalidReply();
        return profiles;
    }

    internal async Task<GameAccount?> LoginAsync(Uri server, string username, string password,
        Func<IReadOnlyList<string>, Task<int?>> choose, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try { server = Server(server.OriginalString); }
        catch (ArgumentException)
        {
            throw new ArgumentException(context.T("请输入有效的 HTTPS 登录服务地址。",
                "Enter a valid HTTPS sign-in address.", "請輸入有效的 HTTPS 登入服務位址。"));
        }
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            throw new ArgumentException(context.T("请输入外置账号和密码。", "Enter your provider account and password.",
                "請輸入外部帳號和密碼。"));

        Task<Reply> Authenticate(string login)
        {
            string clientToken = Guid.NewGuid().ToString("N");
            return PostAsync(new Uri(server, "authserver/authenticate"), new
            {
                agent = new { name = "Minecraft", version = 1 }, username = login, password, clientToken
            }, clientToken, ct);
        }

        var reply = await Authenticate(username);
        var bound = reply.SelectedProfile == null ? null : Validate(reply.SelectedProfile);
        var selected = bound;
        if (bound == null || (server.AbsoluteUri == ExternalLogin.LittleSkin.Server &&
                              reply.AvailableProfiles is { Length: > 1 }))
        {
            var profiles = Profiles(reply);
            if (profiles.Length == 0)
                throw new InvalidOperationException(context.T("请先在登录服务中创建角色。",
                    "Create a profile with your provider first.", "請先在登入服務中建立角色。"));
            if (bound != null)
            {
                if (!profiles.Contains(bound)) throw InvalidReply();
                profiles = profiles.OrderByDescending(p => p == bound).ToArray();
            }

            ct.ThrowIfCancellationRequested();
            int? index = profiles.Length == 1 ? 0 : await choose(profiles.Select(p => p.Name).ToArray());
            ct.ThrowIfCancellationRequested();
            if (!index.HasValue) return null;
            if ((uint)index.Value >= (uint)profiles.Length) throw InvalidReply();
            selected = profiles[index.Value];

            // A bound token cannot switch profiles via refresh. LittleSkin accepts
            // a profile name for a fresh login during this same password submission.
            if (bound != null && selected != bound)
            {
                reply = await Authenticate(selected.Name);
                if (reply.SelectedProfile == null && !Profiles(reply).Contains(selected)) throw InvalidReply();
            }
        }
        if (reply.SelectedProfile == null)
        {
            string clientToken = reply.ClientToken!;
            reply = await PostAsync(new Uri(server, "authserver/refresh"), new
            {
                accessToken = reply.AccessToken, clientToken, selectedProfile = selected
            }, clientToken, ct);
        }
        if (selected == null || Validate(reply.SelectedProfile) != selected) throw InvalidReply();
        ct.ThrowIfCancellationRequested();
        return new GameAccount(selected.Name, selected.Id, reply.AccessToken!, "mojang")
            { AuthServer = server.AbsoluteUri, ServiceUsername = username };
    }

    private async Task<Reply> PostAsync<T>(Uri endpoint, T payload, string clientToken, CancellationToken ct)
    {
        // Never propagate a server-supplied error, reason phrase, or parse diagnostic to the UI or logs.
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(payload) };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if ((int)response.StatusCode is >= 300 and < 400 ||
                response.RequestMessage?.RequestUri is { } target && target != endpoint)
                throw new InvalidOperationException(context.T("登录服务请求了重定向，请核对服务地址。",
                    "The provider requested a redirect. Check the sign-in address.", "登入服務要求重新導向，請核對服務位址。"));
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new InvalidOperationException(context.T("登录被拒绝，请检查外置账号和密码。",
                    "Sign-in was denied. Check your provider account and password.", "登入遭拒，請檢查外部帳號和密碼。"));
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException(context.T("登录服务请求失败，请核对地址或稍后重试。",
                    "Sign-in failed. Check the provider address or try again later.", "登入服務請求失敗，請核對位址或稍後重試。"));

            await response.Content.LoadIntoBufferAsync(1024 * 1024, timeout.Token);
            var reply = JsonSerializer.Deserialize<Reply>(await response.Content.ReadAsByteArrayAsync(timeout.Token), Json);
            if (reply == null || reply.ClientToken != clientToken || reply.AccessToken is not { Length: > 0 and <= 16384 } token ||
                token == "0" || token.Any(c => c < '!' || c > '~'))
                throw InvalidReply();
            return reply;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (JsonException) { throw InvalidReply(); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            throw new InvalidOperationException(context.T("无法连接登录服务，请检查网络和服务地址。",
                "Could not reach the provider. Check the connection and sign-in address.",
                "無法連線至登入服務，請檢查網路和服務位址。"));
        }
    }
}
#endif
