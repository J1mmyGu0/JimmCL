namespace JimmCL.Desktop.ResourcesUi;

// Only metadata may name the old host or scheme. All requests, including
// unauthenticated assets, stay on the canonical HTTPS origin without redirects.
internal static class BuilderEndpoint
{
    const string Host = "ddmine.qd.je";
    const string LegacyHost = "www." + Host;
    internal const string Home = "https://" + Host + "/";
    internal static readonly HttpClient Client = new(new WebPolicy.HttpsOnly(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
    {
        Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 32 * 1024 * 1024
    };

    internal static bool IsBuilderHost(Uri uri) => uri.Host.TrimEnd('.') is Host or LegacyHost;

    internal static Uri? NormalizeAsset(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.Host is not (Host or LegacyHost) || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
            return null;
        return new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Host = Host, Port = -1 }.Uri;
    }

    internal static bool Owns(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && uri.Host == Host &&
        uri.UserInfo.Length == 0 && uri.IsDefaultPort;

    internal static bool IsJar(Uri uri) => Owns(uri) && uri.AbsolutePath.StartsWith("/links/dl/", StringComparison.Ordinal)
        && uri.AbsolutePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
}
