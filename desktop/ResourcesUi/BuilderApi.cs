using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.ResourcesUi;

/* 凭证保护声明 / Credential Notice
 * 本文件涉及访问「构筑者·模组库」只读 API 的客户端凭证逻辑。
 * 未经授权，禁止对本客户端进行逆向工程、内存转储、抓包重放，
 * 或以任何方式提取、传播上述凭证；禁止将提取结果用于未授权访问、
 * 批量抓取或规避服务端限流。违反者需自行承担由此产生的全部后果。
 * 说明：本声明为告知性条款，不构成技术防护；
 * 凭证安全最终由服务端鉴权与限流保证。
 */

// 凭证方案（按提取成本从高到低）：
// 1. 首选：服务端下发的短期匿名令牌（绑定设备/会话、分钟到小时级过期）。
//    服务端开放令牌端点后，只需在本文件 GetAsync 发送前优先换取令牌并改用
//    Authorization 头，Catalog 及各调用方不需要改动。
// 2. 当前实现：优先读取运行环境（环境变量 JIMMCL_BUILDER_MOD_API_KEY），其次读取
//    系统凭据库（DPAPI / Keychain / Secret Service 的 catalog-builder 条目），最后回退到
//    内置的隐藏回退凭证（见 BuilderCredential.cs，拆段字节表、运行时拼装）。凭证不落字段、
//    不缓存，只在发送请求时临时拼进请求头。
// 3. 拆分、混淆、加壳只能增加时间成本，无法阻止有决心的人提取静态凭证，因此不宣称
//    “绝对安全”。若数据本身是公开只读目录，最彻底的做法是服务端零 Key + 按 IP 限流；
//    客户端侧首选仍是第 1 条的短期匿名令牌。
internal sealed class BuilderApi(DesktopContext context)
{
    internal const string Host = "www.ddmine.qd.je";
    private const string EnvironmentKey = "JIMMCL_BUILDER_MOD_API_KEY";
    private const string VaultKey = "catalog-builder";
    private const string MarkerFile = "has-builder";
    private static readonly Uri Base = new($"http://{Host}/api/launcher/v2/");

    private const int Attempts = 3;
    private static readonly HttpClient Api = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All,
        // The Builder server is reachable directly; bypass system proxies (e.g. accelerators)
        // and recycle idle sockets so a dropped keep-alive connection cannot fail a request.
        UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(25), PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 32 * 1024 * 1024
    };

    // Only checks whether a credential could be provided; it never reads or
    // decrypts the value, so listing the source stays free of secret material.
    internal bool HasCredential
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvironmentKey))) return true;
            try { if (File.Exists(Path.Combine(context.Data, MarkerFile))) return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return BuilderCredential.Available;
        }
    }

    // Resolved per request: environment first, then the OS credential vault, then the
    // obfuscated fallback embedded in BuilderCredential. The value is not cached in
    // a field; it only exists on the stack while building the request header.
    private async Task<string?> ReadCredentialAsync()
    {
        string? fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentKey);
        if (!string.IsNullOrWhiteSpace(fromEnvironment)) return fromEnvironment.Trim();
        try
        {
            if (File.Exists(Path.Combine(context.Data, MarkerFile)))
            {
                string? fromVault = await context.Vault.ReadAsync(VaultKey).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(fromVault)) return fromVault.Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        string? fallback = BuilderCredential.Reveal();
        return string.IsNullOrWhiteSpace(fallback) ? null : fallback.Trim();
    }

    internal async Task<JsonNode> GetAsync(string relative, CancellationToken ct)
    {
        string? credential = await ReadCredentialAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(credential))
            throw new InvalidOperationException(context.T("缺少构筑者目录 API 凭证", "Missing Builder catalog credential", "缺少構築者目錄 API 憑證"));

        Uri target = new(Base, relative);
        for (int attempt = 0; ; attempt++)
        {
            if (attempt > 0) await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), ct).ConfigureAwait(false);
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, target);
                message.Headers.UserAgent.ParseAdd("J1mmyGu0/JimmCL (+https://github.com/J1mmyGu0/JimmCL)");
                // 凭证只在发送时拼进请求头；不得把请求头写进日志、异常消息或崩溃报告。
                message.Headers.TryAddWithoutValidation("x-api-key", credential);
                using var response = await Api.SendAsync(message, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                    throw new InvalidOperationException(context.T("构筑者目录拒绝了访问凭证", "The Builder catalog rejected the credential", "構築者目錄拒絕了存取憑證"));
                if (!response.IsSuccessStatusCode)
                {
                    int status = (int)response.StatusCode;
                    if (attempt < Attempts - 1 && (status is 408 or 425 or 429 || status >= 500)) continue;
                    throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Builder catalog HTTP {0}", status));
                }
                string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return JsonNode.Parse(text) ?? throw new InvalidOperationException(context.T(
                    "构筑者目录返回了空的响应", "The Builder catalog returned an empty response", "構築者目錄回傳了空的回應"));
            }
            catch (HttpRequestException)
            {
                // Never surface the original message: it can contain request details.
                if (attempt < Attempts - 1) continue;
                throw new InvalidOperationException(context.T("无法连接到构筑者目录", "Could not reach the Builder catalog", "無法連線到構築者目錄"));
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                if (attempt < Attempts - 1) continue;
                throw new InvalidOperationException(context.T("构筑者目录请求超时", "The Builder catalog request timed out", "構築者目錄請求逾時"));
            }
            catch (JsonException)
            {
                throw new InvalidOperationException(context.T("构筑者目录返回了无法识别的数据", "The Builder catalog returned unreadable data", "構築者目錄回傳了無法辨識的資料"));
            }
        }
    }

    // Thumbnails are public files on the same host. Reuse the unified client with
    // retries, and cache validated image bytes on disk (the host allows 7-day caching)
    // so subsequent searches and restarts show icons immediately.
    internal static async Task<byte[]?> GetImageAsync(Uri uri, string dataDirectory, CancellationToken ct)
    {
        string cacheDirectory = Path.Combine(dataDirectory, "builder-icons");
        string cacheFile = Path.Combine(cacheDirectory,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri))) + ".img");
        try
        {
            var info = new FileInfo(cacheFile);
            if (info.Exists && info.Length > 0 && info.Length <= 2097152 &&
                DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromDays(7))
                return await File.ReadAllBytesAsync(cacheFile, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0) await Task.Delay(600, ct).ConfigureAwait(false);
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, uri);
                message.Headers.UserAgent.ParseAdd("J1mmyGu0/JimmCL (+https://github.com/J1mmyGu0/JimmCL)");
                using var response = await Api.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 2097152) return null;
                await response.Content.LoadIntoBufferAsync(2097152).WaitAsync(ct).ConfigureAwait(false);
                byte[] bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length == 0) return null;
                try
                {
                    Directory.CreateDirectory(cacheDirectory);
                    string temp = cacheFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
                    File.Move(temp, cacheFile, true);
                    var files = new DirectoryInfo(cacheDirectory).GetFiles("*.img")
                        .OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
                    for (int i = 200; i < files.Length; i++)
                    {
                        try { files[i].Delete(); } catch (Exception) { }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                return bytes;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or TaskCanceledException) { }
        }
        return null;
    }

    // Defense in depth: strip any credential occurrence from text that is about
    // to be shown in status messages, logs or crash reports.
    internal static string Redact(string text, string? credential) =>
        string.IsNullOrEmpty(credential) ? text : text.Replace(credential, "[redacted]", StringComparison.Ordinal);
}