using System.Diagnostics.CodeAnalysis;

namespace JimmCL.Desktop;

// Apply this at the transport boundary too. A pack or downloaded manifest
// may supply an address that never passed through a UI input validator.
internal static class WebPolicy
{
    internal static bool IsHttps([NotNullWhen(true)] Uri? address) =>
        address is { IsAbsoluteUri: true, Scheme: "https", Host.Length: > 0, UserInfo.Length: 0 };

    internal sealed class HttpsOnly(HttpMessageHandler transport) : DelegatingHandler(transport)
    {
        static void Check(HttpRequestMessage request)
        {
            if (!IsHttps(request.RequestUri))
                throw new HttpRequestException("An HTTPS address without credentials is required.");
        }

        // .NET 10 does not follow HTTPS -> HTTP redirects. Reject the returned
        // 3xx as well, so callers never process an insecure Location manually.
        static HttpResponseMessage Checked(HttpRequestMessage request, HttpResponseMessage response)
        {
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location &&
                (!Uri.TryCreate(request.RequestUri, location, out var redirect) || !IsHttps(redirect)))
            {
                response.Dispose();
                throw new HttpRequestException("Insecure redirect blocked.");
            }
            return response;
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Check(request);
            return Checked(request, base.Send(request, cancellationToken));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Check(request);
            return Checked(request, await base.SendAsync(request, cancellationToken).ConfigureAwait(false));
        }
    }
}
