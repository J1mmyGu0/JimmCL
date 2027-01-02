using System.Text;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using JimmCL.Desktop.Maintenance;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
#if SOCIAL_HEADLESS_TESTS
    internal static Func<string,string>? CommunityFixture { get; set; }
#endif
    // A group of enabled cards must not flood the connection on each visit.
    static readonly SemaphoreSlim homeDownloads = new(2);
    private const int MaxHomeBytes = 512 * 1024;
    private static readonly HttpClient HomeClient = new(new WebPolicy.HttpsOnly(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, MaxResponseHeadersLength = 32
    }));

    internal static bool IsHomeUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps &&
        url.UserInfo.Length == 0 && url.HostNameType == UriHostNameType.Dns && !url.IsLoopback &&
        url.Host.Contains('.') && !value.Contains('\\') && !value.Any(char.IsControl);

    internal static async Task<string> ReadHomeAsync(Stream source, CancellationToken ct)
    {
        byte[] bytes = new byte[MaxHomeBytes + 1];
        int length = await source.ReadAtLeastAsync(bytes, bytes.Length, false, ct).ConfigureAwait(false);
        if (length > MaxHomeBytes) throw new InvalidDataException();
        return ParseHomeMarkup(new UTF8Encoding(false, true).GetString(bytes, 0, length),ct);
    }

    static XElement HomeDocument(string source,CancellationToken ct)
    {
        if (source.Length > MaxHomeBytes) throw new InvalidDataException();
        var xaml = source.TrimStart('\uFEFF', ' ', '\r', '\t', '\n');
        if (xaml.StartsWith("<?xml ", StringComparison.Ordinal) && xaml.IndexOf("?>", StringComparison.Ordinal) is >= 0 and var end)
            xaml = xaml[(end + 2)..];
        // WPF pages are fragments. Prefixes resolve to ordinary XML names only.
        // Never pass these documents to a XAML loader.
        using var input = new StringReader("<Root xmlns:local='urn:jimmcl-help' xmlns:my='urn:jimmcl-help' " +
            "xmlns:sys='urn:sys' xmlns:core='urn:core' xmlns:corewpf='urn:corewpf' " +
            "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" + xaml + "</Root>");
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxHomeBytes + 256,
            IgnoreComments = true, IgnoreProcessingInstructions = true
        });
        var root = XElement.Load(reader);
        int count = 0;
        foreach (var node in root.Descendants())
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 512 || node.Ancestors().Take(33).Count() > 32) throw new InvalidDataException();
        }
        if (count == 0 || root.Descendants().Any(e => e.Name.LocalName.Equals("html",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException();
        return root;
    }

    static string ParseHomeMarkup(string source,CancellationToken ct,bool inline = false)
    {
        var root = HomeDocument(source,ct);
        foreach (var node in root.Descendants())
        {
            var action = node.Attribute("EventType");
            var data = node.Attribute("EventData");
            if (inline && (node.Name.LocalName is not ("TextBlock" or "Run" or "Bold" or "Span" or "LineBreak" or
                    "StackPanel" or "WrapPanel" or "MyHint" or "MyButton" or "MyTextButton" or "MyListItem" or "MyCard") ||
                (action != null || data != null) && (action?.Value != "打开网页" || !IsHomeUrl(data?.Value))))
                throw new InvalidDataException();
            if (action?.Value != "打开网页" || !IsHomeUrl(data?.Value))
            {
                action?.Remove();
                data?.Remove();
            }
        }
        return string.Concat(root.Nodes().Select(n => n.ToString(SaveOptions.DisableFormatting)));
    }

    private static async Task<string> LoadHomeAsync(string? path, string url, CancellationToken ct)
    {
        if (path != null)
        {
            var info = new FileInfo(path);
            if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > MaxHomeBytes)
                throw new InvalidDataException();
            await using var file = File.OpenRead(path);
            return await ReadHomeAsync(file, ct).ConfigureAwait(false);
        }
        return ParseHomeMarkup(await FetchCommunityText(url,ct).ConfigureAwait(false),ct);
    }

    internal static async Task<string> FetchCommunityText(string url,CancellationToken ct)
    {
        if (!IsHomeUrl(url)) throw new InvalidDataException();
#if SOCIAL_HEADLESS_TESTS
        if (CommunityFixture == null) throw new InvalidDataException();
        await Task.CompletedTask;
        ct.ThrowIfCancellationRequested();
        string fixture = CommunityFixture(url);
        if (Encoding.UTF8.GetByteCount(fixture) > MaxHomeBytes) throw new InvalidDataException();
        return fixture;
#else
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        for (int attempt = 0; ; attempt++)
        {
            // A failed host must not hold a download slot while other cards are queued.
            await homeDownloads.WaitAsync(timeout.Token).ConfigureAwait(false);
            int delay;
            try
            {
                if (attempt == 0) timeout.CancelAfter(TimeSpan.FromSeconds(12));
                using var request = new HttpRequestMessage(HttpMethod.Get,url);
                request.Headers.UserAgent.ParseAdd("JimmCL");
                using var response = await HomeClient.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaxHomeBytes) throw new InvalidDataException();
                await response.Content.LoadIntoBufferAsync(MaxHomeBytes,timeout.Token).ConfigureAwait(false);
                byte[] bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
                return new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
            }
            catch (HttpRequestException ex) when (attempt < 3 && ex.HttpRequestError == HttpRequestError.NameResolutionError)
            {
                delay = attempt switch { 0 => 900, 1 => 3200, _ => 4600 };
            }
            catch (HttpRequestException ex) when (attempt == 0 &&
                (ex.StatusCode is System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable
                or System.Net.HttpStatusCode.GatewayTimeout || ex.StatusCode == null &&
                ex.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.ResponseEnded))
            {
                delay = 500;
            }
            finally { homeDownloads.Release(); }
            await Task.Delay(delay,timeout.Token).ConfigureAwait(false);
        }
#endif
    }

    Control? LegacyHomeContent() => S.HomeMode switch
    {
        1 => HomeSource(LegacyDirectories.Resolve(ctx.Data,"Custom.xaml"),""),
        2 => HomeSource(null,S.HomeUrl),
        _ => null
    };

    Control UnavailableHomeSource(Exception error,Action retry)
    {
        string reason = error switch
        {
            FileNotFoundException or DirectoryNotFoundException =>
                T("找不到 Custom.xaml","Custom.xaml was not found","找不到 Custom.xaml"),
            OperationCanceledException => T("连接超时","The connection timed out","連線逾時"),
            HttpRequestException { StatusCode: { } status } =>
                T($"来源网站未提供内容（HTTP {(int)status}）",$"The site returned HTTP {(int)status}",$"來源網站未提供內容（HTTP {(int)status}）"),
            HttpRequestException =>
                T("暂时无法连接到来源网站","Cannot reach the source website","暫時無法連線到來源網站"),
            XmlException or InvalidDataException =>
                T("卡片内容格式不受支持","Unsupported card format","不支援此卡片格式"),
            _ => T("暂时无法显示这张卡片","This card is currently unavailable","暫時無法顯示這張卡片")
        };
        var again = Click(T("重试","Retry","重試"),retry);
        again.Name = "RetryHomeSource";
        again.Classes.Add("link");
        return D.Line("*,Auto",D.Caption(reason,13,true),again);
    }

    Control HomeSource(string? path,string url)
    {
        var view = new Border();
        CancellationTokenSource? request = null;
        async Task Refresh()
        {
            request?.Cancel();
            using var current = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            request = current;
            current.CancelAfter(TimeSpan.FromSeconds(12));
            var ct = current.Token;
            view.Child = D.Caption(T("正在加载…","Loading…","正在載入…"),12,true);
            try
            {
                await WaitForWindowEntranceAsync(view,ct);
                string page = await Task.Run(() => LoadHomeAsync(path,url,ct),ct);
                if (request != current) return;
                ct.ThrowIfCancellationRequested();
                view.Child = HelpRenderer.Render(new HelpItem { Xaml = page }, HelpCatalog.ForHome(ctx.Language),
                    ctx, _ => { }, message => Report(message));
            }
            catch (Exception error)
            {
                if (request == current && !closing.IsCancellationRequested)
                    view.Child = UnavailableHomeSource(error,() => _ = Refresh());
            }
            finally { if (request == current) request = null; }
        }
        view.AttachedToVisualTree += (_, _) => _ = Refresh();
        view.DetachedFromVisualTree += (_, _) =>
        {
            var previous = request;
            request = null;
            previous?.Cancel();
        };
        return view;
    }
}
