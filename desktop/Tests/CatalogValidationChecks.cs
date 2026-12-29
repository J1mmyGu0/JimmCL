using System.Net;
using JimmCL.Desktop.ResourcesUi;

internal static class CatalogValidationChecks
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        internal int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(respond(request, ct));
        }
    }

    internal static void Run(Action<bool, string> require)
    {
        string key = "$test$" + Guid.NewGuid().ToString("N");
        const string url = "https://api.curseforge.com/v1/mods/search?gameId=432&classId=6&pageSize=1&index=0";
        const string mod = """{"data":[{"id":10,"gameId":432,"classId":6,"name":"Demo"}]}""";

        CatalogKeyStatus Check(Handler handler, CancellationToken ct = default) =>
            Catalog.ValidateCurseForgeKeyAsync(key, ct, handler).GetAwaiter().GetResult();

        using var blocked = new Handler((_, _) => throw new InvalidOperationException());
        foreach (string candidate in new[] { "", " ", "a b", "a\t", "a\r\nb", "a\0", "a\u007f", "a\u00e9", new string('x', 1025) })
            require(Catalog.ValidateCurseForgeKeyAsync(candidate, default, blocked).GetAwaiter().GetResult()
                == CatalogKeyStatus.Invalid, "invalid key format");
        require(blocked.Calls == 0, "invalid key rejected before transport");

        bool sentHeaderOnly = false;
        using var success = new Handler((request, _) =>
        {
            sentHeaderOnly = request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == url &&
                request.Content == null && request.Headers.GetValues("x-api-key").SequenceEqual([key]) &&
                request.Headers.All(h => h.Key.Equals("x-api-key", StringComparison.OrdinalIgnoreCase) ||
                    h.Value.All(value => !value.Contains(key, StringComparison.Ordinal)));
            return new(HttpStatusCode.OK) { Content = new StringContent(mod) };
        });
        require(Check(success) == CatalogKeyStatus.Valid && sentHeaderOnly && success.Calls == 1,
            "one official Minecraft mod request with a header-only key");

        void Expect(HttpStatusCode code, string body, CatalogKeyStatus status, string label)
        {
            using var handler = new Handler((_, _) => new(code) { Content = new StringContent(body) });
            require(Check(handler) == status && handler.Calls == 1, label);
        }

        Expect(HttpStatusCode.Unauthorized, key, CatalogKeyStatus.Invalid, "unauthorized");
        Expect(HttpStatusCode.Forbidden, key, CatalogKeyStatus.Invalid, "forbidden");
        Expect(HttpStatusCode.TooManyRequests, mod, CatalogKeyStatus.RateLimited, "rate limited");
        Expect(HttpStatusCode.Redirect, mod, CatalogKeyStatus.Unavailable, "redirect rejected");
        Expect(HttpStatusCode.BadGateway, mod, CatalogKeyStatus.Unavailable, "upstream failure");
        foreach (string body in new[]
        {
            "<html>Offline</html>", "null", "{}", """{"data":[]}""", """{"data":[{}]}""",
            mod.Replace("432", "433"), mod.Replace(":6", ":12"), mod.Replace(":10", ":0"),
            mod.Replace("Demo", " "), mod + new string(' ', 1024 * 1024)
        })
            Expect(HttpStatusCode.OK, body, CatalogKeyStatus.Unavailable, "unexpected or oversized response");

        using var error = new Handler((_, _) => throw new HttpRequestException(key));
        using var timeout = new Handler((_, _) => throw new TaskCanceledException(key));
        require(Check(error) == CatalogKeyStatus.Unavailable && Check(timeout) == CatalogKeyStatus.Unavailable,
            "handler errors and timeouts do not propagate sensitive details");

        using var cancellation = new CancellationTokenSource();
        using var cancelled = new Handler((_, ct) =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(key, ct);
        });
        bool sanitized = false;
        try { Check(cancelled, cancellation.Token); }
        catch (OperationCanceledException ex)
        {
            sanitized = ex.CancellationToken == cancellation.Token && !ex.ToString().Contains(key, StringComparison.Ordinal);
        }
        require(sanitized, "caller cancellation preserved without handler details");
    }
}
