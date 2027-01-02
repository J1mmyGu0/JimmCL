using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal static class YggdrasilChecks
{
#if JIMMCL_ONLINE_ONLY
    internal static Task Run(DesktopContext context, Action<bool, string> check)
    {
        check(typeof(Accounts).Assembly.GetType("JimmCL.Desktop.Game.YggdrasilClient") == null,
            "Online edition contains a third-party login client");
        return Task.CompletedTask;
    }
#else
    private sealed class Handler(Func<HttpRequestMessage, JsonElement, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            return respond(request, json.RootElement);
        }
    }

    internal static async Task Run(DesktopContext context, Action<bool, string> check)
    {
        const string root = "https://provider.example:9443/api/yggdrasil/";
        const string marker = "fixture-only-private";
        var server = YggdrasilClient.Server(" " + root.TrimEnd('/') + " ");
        check(server.AbsoluteUri == root && YggdrasilClient.Server(root) == server,
            "Yggdrasil changed the server path or custom HTTPS port");
        foreach (string value in new[] { "http://provider.example/", "provider.example", "/relative/",
                     "https://name@provider.example", root + "?a=b", root + "#fragment", "https://provider.example:0/" })
        {
            try { YggdrasilClient.Server(value); }
            catch (ArgumentException) { continue; }
            check(false, "Invalid Yggdrasil server accepted");
        }

        var first = new { id = "1234567890abcdef1234567890abcdef", name = "First_Player" };
        var second = new { id = "abcdef1234567890abcdef1234567890", name = "Player2" };
        static HttpResponseMessage Ok(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
        int calls = 0;
        string client = "";
        async Task<GameAccount?> Login(Func<int, HttpResponseMessage> respond,
            Func<IReadOnlyList<string>, Task<int?>>? choose = null, CancellationToken ct = default, Uri? address = null,
            bool switchBound = false)
        {
            calls = 0;
            address ??= server;
            using var http = new HttpClient(new Handler((request, body) =>
            {
                calls++;
                bool authenticate = calls == 1 || (switchBound && calls == 2);
                check(request.Method == HttpMethod.Post && calls <= (switchBound ? 3 : 2) &&
                    request.RequestUri?.AbsoluteUri == address.AbsoluteUri + (authenticate ? "authserver/authenticate" : "authserver/refresh"),
                    "Unexpected Yggdrasil request");
                string? token = body.GetProperty("clientToken").GetString();
                if (authenticate)
                {
                    check(Guid.TryParseExact(token, "N", out _) && client != token &&
                        body.GetProperty("agent").GetProperty("name").GetString() == "Minecraft" &&
                        body.GetProperty("agent").GetProperty("version").GetInt32() == 1 &&
                        !body.TryGetProperty("accessToken", out _) && !body.TryGetProperty("selectedProfile", out _) &&
                        body.GetProperty("username").GetString() == (calls == 1 ? "fixture" : second.name) &&
                        body.GetProperty("password").GetString() == marker, "Invalid authentication payload");
                    client = token!;
                }
                else
                {
                    var profile = body.GetProperty("selectedProfile");
                    check(!body.TryGetProperty("username", out _) && !body.TryGetProperty("password", out _) &&
                        body.GetProperty("accessToken").GetString() == (switchBound ? "new-unbound" : marker) && token == client &&
                        profile.GetProperty("id").GetString() == second.id && profile.GetProperty("name").GetString() == second.name,
                        "Refresh did not bind the chosen profile or sent the password again");
                }
                return respond(calls);
            }));
            return await new YggdrasilClient(context, http).LoginAsync(address, "fixture", marker,
                choose ?? (_ => throw new Exception("Unexpected profile picker")), ct);
        }
        async Task Reject(Func<int, HttpResponseMessage> respond, Uri? address = null)
        {
            try { await Login(respond, address: address); }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                check(!ex.ToString().Contains(marker, StringComparison.Ordinal), "Login error exposed private information");
                return;
            }
            check(false, "Invalid Yggdrasil response accepted");
        }

        var direct = await Login(_ => Ok(new { accessToken = marker, clientToken = client, selectedProfile = first }));
        check(calls == 1 && direct is { AuthServer: root, Type: "mojang", ServiceUsername: "fixture", AccessToken: marker }
            && direct.Name == first.name && direct.Uuid == first.id, "Selected profile was not used directly");

        var littleSkin = YggdrasilClient.Server("https://littleskin.cn/api/yggdrasil");
        HttpResponseMessage Bound() => Ok(new
        {
            accessToken = marker, clientToken = client, selectedProfile = first, availableProfiles = new[] { second, first }
        });
        foreach (string other in new[] { root, "https://littleskin.cn.example/api/yggdrasil/",
                     "https://littleskin.cn:9443/api/yggdrasil/", "https://littleskin.cn/api/other/" })
        {
            var existing = await Login(_ => Bound(), address: new Uri(other));
            check(calls == 1 && existing?.Uuid == first.id, "A different service offered LittleSkin profile switching");
        }
        var kept = await Login(_ => Bound(), names =>
        {
            check(names.SequenceEqual(new[] { first.name, second.name }), "Bound LittleSkin profile must be first");
            return Task.FromResult<int?>(0);
        }, address: littleSkin);
        check(calls == 1 && kept?.Uuid == first.id && kept.AccessToken == marker, "Keeping the bound role sent a second login");
        var unchanged = await Login(_ => Bound(), _ => Task.FromResult<int?>(null), address: littleSkin);
        check(unchanged == null && calls == 1, "Canceling a LittleSkin selection sent another login");

        Task<GameAccount?> Switch(Func<int, HttpResponseMessage> next) =>
            Login(n => n == 1 ? Bound() : next(n), _ => Task.FromResult<int?>(1), address: littleSkin, switchBound: true);
        var switched = await Switch(_ => Ok(new { accessToken = "new-bound", clientToken = client,
            selectedProfile = second, availableProfiles = new[] { first, second } }));
        check(calls == 2 && switched?.Uuid == second.id && switched.Name == second.name &&
            switched.AccessToken == "new-bound" && switched.ServiceUsername == "fixture",
            "LittleSkin did not switch using a fresh authentication for the chosen profile");
        var rebound = await Switch(n => n == 2
            ? Ok(new { accessToken = "new-unbound", clientToken = client, availableProfiles = new[] { first, second } })
            : Ok(new { accessToken = "new-bound", clientToken = client, selectedProfile = second }));
        check(calls == 3 && rebound == switched, "LittleSkin did not bind the new unbound token to the chosen profile");
        foreach (var invalid in new[] { new { first.id, second.name }, new { second.id, first.name }, first })
        {
            try
            {
                await Switch(_ => Ok(new { accessToken = marker, clientToken = client, selectedProfile = invalid }));
                check(false, "Accepted a different profile after LittleSkin reauthentication");
            }
            catch (InvalidDataException) { check(calls == 2, "Retried a mismatched bound profile"); }
        }
        try
        {
            await Switch(_ => Ok(new { accessToken = "new-unbound", clientToken = client, availableProfiles = new[] { first } }));
            check(false, "Accepted a new token without the requested LittleSkin profile");
        }
        catch (InvalidDataException) { check(calls == 2, "Attempted to bind a missing LittleSkin profile"); }

        HttpResponseMessage Unbound(bool multiple) => Ok(new
        {
            accessToken = marker, clientToken = client, selectedProfile = (object?)null,
            availableProfiles = multiple ? new[] { first, second } : new[] { second }
        });
        HttpResponseMessage Refresh() => Ok(new { accessToken = "rotated", clientToken = client, selectedProfile = second });
        var single = await Login(n => n == 1 ? Unbound(false) : Refresh());
        check(calls == 2 && single?.Uuid == second.id && single.AccessToken == "rotated",
            "One unbound profile must be refreshed automatically");
        var chosen = await Login(n => n == 1 ? Unbound(true) : Refresh(), names =>
        {
            check(names.SequenceEqual(new[] { first.name, second.name }), "Profile names were reordered");
            return Task.FromResult<int?>(1);
        });
        check(calls == 2 && chosen == single, "Profile choice or rotated token was lost");
        var canceled = await Login(_ => Unbound(true), _ => Task.FromResult<int?>(null));
        check(canceled == null && calls == 1, "A canceled choice triggered a refresh");
        using var stop = new CancellationTokenSource();
        try
        {
            await Login(_ => Unbound(true), _ => { stop.Cancel(); return Task.FromResult<int?>(1); }, stop.Token);
            check(false, "Login ignored cancellation during profile selection");
        }
        catch (OperationCanceledException) { check(calls == 1, "Refresh sent after cancellation"); }

        await Reject(_ => throw new Exception("Credentials sent over HTTP"), new Uri("http://provider.example/"));
        await Reject(_ => new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
            { Headers = { Location = new Uri("https://other.example/") }, ReasonPhrase = marker });
        await Reject(_ => new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent(marker), ReasonPhrase = marker });
        await Reject(_ => throw new HttpRequestException(marker));
        await Reject(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(marker) });
        await Reject(_ => Ok(new { accessToken = marker, clientToken = "wrong", selectedProfile = first }));
        await Reject(_ => Ok(new { accessToken = marker, selectedProfile = first }));
        await Reject(_ => Ok(new { accessToken = "bad token", clientToken = client, selectedProfile = first }));
        await Reject(_ => Ok(new { accessToken = marker, clientToken = client, availableProfiles = Array.Empty<object>() }));
        await Reject(_ => Ok(new { accessToken = marker, clientToken = client, selectedProfile = new { id = "invalid", first.name } }));
        await Reject(_ => Ok(new { accessToken = marker, clientToken = client, selectedProfile = new { first.id, name = "bad\nname" } }));
        await Reject(n => n == 1 ? Unbound(false) : Ok(new { accessToken = marker, clientToken = client, selectedProfile = first }));
        await Reject(n => n == 1 ? Unbound(false) : Ok(new { accessToken = marker, clientToken = "wrong", selectedProfile = second }));
    }
#endif
}
