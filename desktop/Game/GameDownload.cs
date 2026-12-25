using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    private static readonly HttpClient Web = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        MaxConnectionsPerServer = 12
    })
    {
        Timeout = TimeSpan.FromMinutes(5),
        DefaultRequestHeaders = { { "User-Agent", "JimmCL/1.0 (https://github.com/J1mmyGu0/JimmCL)" } }
    };

    private sealed record Artifact(string Path, string? Url = null, string? Sha1 = null, long Size = 0, string? Sha256 = null)
    {
        public static Artifact From(JsonNode? node, string path, string? fallback = null) =>
            new(path, node?["url"]?.ToString() ?? fallback,
                node?["sha1"]?.ToString(), node?["size"]?.GetValue<long>() ?? 0);
    }

    private static async Task<JsonNode> JsonFromAsync(string url, CancellationToken ct)
    {
        var json = await Web.GetStringAsync(url, ct).ConfigureAwait(false);
        return JsonNode.Parse(json, documentOptions: ReadOptions) ?? throw new InvalidDataException("Empty metadata.");
    }

    private static async Task<bool> MatchesAsync(Artifact file, string path, bool verify, CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0 && file.Size != 0 ||
            file.Size > 0 && info.Length != file.Size) return false;
        if (!verify || file.Sha1 is null && file.Sha256 is null) return info.Length > 0 || file.Sha1 is not null;
        await using var stream = File.OpenRead(path);
        byte[] hash = file.Sha256 is null
            ? await SHA1.HashDataAsync(stream, ct).ConfigureAwait(false)
            : await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).Equals(file.Sha256 ?? file.Sha1, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task FetchAsync(Artifact file, bool verify, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (await MatchesAsync(file, file.Path, verify, ct).ConfigureAwait(false)) return;
        if (string.IsNullOrWhiteSpace(file.Url))
            throw new FileNotFoundException($"Missing local game file: {file.Path}", file.Path);
        if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException($"An HTTPS download is required for {Path.GetFileName(file.Path)}.");
        Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
        string temporary = file.Path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(TimeSpan.FromMinutes(10));
                    using var response = await Web.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                        .ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write,
                        FileShare.None, 81920, FileOptions.Asynchronous))
                        await response.Content.CopyToAsync(output, deadline.Token).ConfigureAwait(false);
                    if (!await MatchesAsync(file, temporary, true, ct).ConfigureAwait(false))
                        throw new InvalidDataException($"Download verification failed: {Path.GetFileName(file.Path)}");
                    ct.ThrowIfCancellationRequested();
                    File.Move(temporary, file.Path, true);
                    return;
                }
                catch (Exception error) when (attempt < 2 && !ct.IsCancellationRequested &&
                    error is HttpRequestException or OperationCanceledException or InvalidDataException)
                {
                    await Task.Delay(450 * (attempt + 1), ct).ConfigureAwait(false);
                }
            }
        }
        finally { File.Delete(temporary); }
    }

    private static async Task FetchAllAsync(IEnumerable<Artifact> source, bool verify, string label,
        IProgress<string> progress, CancellationToken ct, Action<int, int>? counts = null)
    {
        var files = source.DistinctBy(file => file.Path).ToArray();
        int done = 0;
        counts?.Invoke(0, files.Length);
        progress.Report($"{label} · 0/{files.Length}");
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = ct },
            async (file, token) =>
            {
                await FetchAsync(file, verify, token).ConfigureAwait(false);
                int count = Interlocked.Increment(ref done);
                if (count == files.Length || count % Math.Max(1, files.Length / 100) == 0)
                {
                    counts?.Invoke(count, files.Length);
                    progress.Report($"{label} · {count}/{files.Length}");
                }
            }).ConfigureAwait(false);
    }
}
