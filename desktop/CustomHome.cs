using System.Text;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Maintenance;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // PageLaunchRight's IDs are persisted. Only list presets that can be
    // displayed as read-only cards without commands or launcher variables.
    internal static readonly (int Id, string Name, string Url)[] HomePresets =
    [
        (0, "你知道吗", ""),
        (2, "Minecraft 新闻", "https://mcnews.meloong.com"),
        (3, "简单主页", "https://pclhomeplazaoss.lingyunawa.top:26994/d/Homepages/MFn233/Custom.xaml"),
        (4, "每日整合包推荐", "https://pclsub.sodamc.com/"),
        (5, "Minecraft 皮肤推荐", "https://forgepixel.com/pcl_sub_file"),
        (8, "更新日志", "https://pclhomeplazaoss.lingyunawa.top:26994/d/Homepages/Joker2184/UpdateHomepage.xaml"),
        (9, "PCL 新功能说明书", "https://raw.gitcode.com/WForst-Breeze/WhatsNewPCL/raw/main/Custom.xaml"),
        (11, "杂志主页", "https://magazine.neclyon.dev"),
        (13, "PCL 更新摘要", "https://raw.gitcode.com/ENC_Euphony/PCL-AI-Summary-HomePage/raw/master/Custom.xaml"),
        (14, "今日新闻热点", "https://pcl.wyc-w.top/index.xaml"),
        (15, "Minecraft 芝士站", "https://mkss-services.awaeric.xyz"),
        (20, "模组推荐", "https://pcl.xn--9iq209asnop94b.top/download/ModPage.xaml")
    ];

    private const int MaxHomeBytes = 512 * 1024;
    private static readonly HttpClient HomeClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, MaxResponseHeadersLength = 32
    });

    internal static bool IsHomeUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps &&
        url.UserInfo.Length == 0 && url.HostNameType == UriHostNameType.Dns && !url.IsLoopback &&
        url.Host.Contains('.') && !value.Contains('\\') && !value.Any(char.IsControl);

    internal static async Task<string> ReadHomeAsync(Stream source, CancellationToken ct)
    {
        byte[] bytes = new byte[MaxHomeBytes + 1];
        int length = await source.ReadAtLeastAsync(bytes, bytes.Length, false, ct).ConfigureAwait(false);
        if (length > MaxHomeBytes) throw new InvalidDataException();
        var xaml = new UTF8Encoding(false, true).GetString(bytes, 0, length).TrimStart('\uFEFF', ' ', '\r', '\t', '\n');
        if (xaml.StartsWith("<?xml ", StringComparison.Ordinal) && xaml.IndexOf("?>", StringComparison.Ordinal) is >= 0 and var end)
            xaml = xaml[(end + 2)..];
        // Parse as data, never as a CLR/Avalonia object graph. Apply the more
        // restrictive home-page event policy before handing off to HelpRenderer.
        using var input = new StringReader("<Root xmlns:local='urn:jimmcl-help' xmlns:my='urn:jimmcl-help' " +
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
            var action = node.Attribute("EventType");
            var data = node.Attribute("EventData");
            if (action?.Value != "打开网页" || !IsHomeUrl(data?.Value))
            {
                action?.Remove();
                data?.Remove();
            }
        }
        if (count == 0) throw new InvalidDataException();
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
        if (!IsHomeUrl(url)) throw new InvalidDataException();
        using var response = await HomeClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxHomeBytes) throw new InvalidDataException();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await ReadHomeAsync(stream, ct).ConfigureAwait(false);
    }

    internal Control? CustomHome()
    {
        if (S.HomeMode is < 1 or > 3) return null;
        var view = new ScrollViewer { Name = "PanCustomHome", Padding = new Thickness(25) };
        if (S.HomeMode == 3 && S.HomePreset == 0)
        {
            var hint = new TextBlock { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(25,38,23,15) };
            void Next() => hint.Text = RandomLaunchHint();
            Next();
            var refresh = D.Surface(D.Glyph("M14,7 A6,6 0 1 0 14,11 M14,2 V7 H9", 13,13), Next);
            refresh.Margin = new Thickness(9);
            refresh.Width = refresh.Height = 22;
            refresh.HorizontalAlignment = HorizontalAlignment.Right;
            refresh.VerticalAlignment = VerticalAlignment.Top;
            ToolTip.SetTip(refresh, T("刷新主页","Refresh home","重新整理主頁"));
            var title = new TextBlock { Text = T("你知道吗？","Did you know?","你知道嗎？"), FontWeight = FontWeight.Bold,
                FontSize = 13, Height = 40, LineHeight = 40, Margin = new Thickness(15,0), VerticalAlignment = VerticalAlignment.Top };
            view.Content = D.Card(new Grid { Children = { title, hint, refresh } }, default(Thickness));
            return view;
        }
        string? path = S.HomeMode == 1 ? LegacyDirectories.Resolve(ctx.Data,"Custom.xaml") : null;
        string url = S.HomeMode == 3 ? HomePresets.FirstOrDefault(p => p.Id == S.HomePreset).Url ?? "" : S.HomeUrl;
        CancellationTokenSource? request = null;
        async Task Refresh()
        {
            request?.Cancel();
            using var current = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            request = current;
            current.CancelAfter(TimeSpan.FromSeconds(12));
            var ct = current.Token;
            try
            {
                string page = await Task.Run(() => LoadHomeAsync(path,url,ct),ct);
                if (ct.IsCancellationRequested || request != current) return;
                view.Content = HelpRenderer.Render(new HelpItem { Xaml = page }, HelpCatalog.ForHome(ctx.Language),
                    ctx, _ => { }, message => Report(message));
            }
            catch (Exception)
            {
                if (request == current && !closing.IsCancellationRequested)
                    view.Content = MyLoading.Inline(T("主页加载失败，点击重试", "Could not load home. Click to retry.",
                        "主頁載入失敗，點擊重試"), () => _ = Refresh());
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
