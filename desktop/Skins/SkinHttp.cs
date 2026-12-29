using System.Net;
using System.Net.Http.Headers;

namespace JimmCL.Desktop.Skins;

internal static class SkinHttp
{
    public const int DefaultMaxBytes = 2 * 1024 * 1024;
    public const int MaxJsonBytes = 1024 * 1024;

    public static Task<byte[]> SendAsync(DesktopContext context, HttpRequestMessage request,
        CancellationToken ct, int maxBytes = DefaultMaxBytes) => SendAsync(context.Http,request,ct,maxBytes);

    internal static async Task<byte[]> SendAsync(HttpClient client,HttpRequestMessage request,
        CancellationToken ct,int maxBytes = DefaultMaxBytes)
    {
        request.Headers.UserAgent.ParseAdd($"JimmCL/{Updates.UpdateReleaseParser.CurrentVersion()}");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using HttpResponseMessage response = await client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException("Please sign in to Microsoft again.");
        response.EnsureSuccessStatusCode();
        if (response.StatusCode == HttpStatusCode.NoContent)
            return [];

        HttpContent? content = response.Content;
        if (content is null)
            return [];
        long? contentLength = content.Headers.ContentLength;
        if (contentLength.HasValue && contentLength.Value > maxBytes)
            throw new InvalidDataException("Response is too large.");
        await using Stream stream = await content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            if (read == 0)
                break;
            if (output.Length + read > maxBytes)
                throw new InvalidDataException("Response is too large.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    public static HttpRequestMessage CreateBearerRequest(HttpMethod method, string url, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new UnauthorizedAccessException("Please sign in to Microsoft first.");
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }
}
