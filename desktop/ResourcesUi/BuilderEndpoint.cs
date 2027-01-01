namespace JimmCL.Desktop.ResourcesUi;

// Builder serves the launcher API and assets over HTTP. Keep the exception
// local to this provider, including redirects and requests without credentials.
internal static class BuilderEndpoint
{
    const string Host = "www.ddmine.qd.je";
    internal const string Home = "http://" + Host + "/";
    internal static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 32 * 1024 * 1024
    };

    internal static bool Owns(Uri uri) => uri.Scheme is "http" or "https" && uri.Host == Host &&
        uri.UserInfo.Length == 0 && uri.IsDefaultPort;

    internal static bool IsJar(Uri uri) => Owns(uri) && uri.AbsolutePath.StartsWith("/links/dl/", StringComparison.Ordinal)
        && uri.AbsolutePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);

    internal static Uri Http(Uri address) => new UriBuilder(address) { Scheme = "http", Port = -1 }.Uri;
}
