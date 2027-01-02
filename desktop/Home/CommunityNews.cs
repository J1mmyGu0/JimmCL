using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Light-Beacon's public news API. https://news.docs.bugjump.net/apis/version/latest.html
    internal sealed record CommunityEdition(string Version,bool Snapshot,string Intro,string Article,string Wiki);
    const int CommunityNewsLimit = 32 * 1024;
    readonly Queue<DateTimeOffset> communityRequests = new();
    CommunityEdition[] communityEditions = [];
    DateTimeOffset communityUpdated;

    internal static CommunityEdition[] ParseCommunityEditions(byte[] json)
    {
        if (json.Length is 0 or > CommunityNewsLimit) return [];
        using var doc = JsonDocument.Parse(json,new() { MaxDepth = 8 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];
        var rows = new List<CommunityEdition>(2);
        foreach (var key in new[] { "release","snapshot" })
        {
            if (!doc.RootElement.TryGetProperty(key,out var item) || item.ValueKind != JsonValueKind.Object) continue;
            string Field(string name) => item.TryGetProperty(name,out var field) && field.ValueKind == JsonValueKind.String
                ? field.GetString()!.Trim() : "";
            var version = Field("version-id");
            if (version.Length is 0 or > 64 || version.Any(char.IsControl) || rows.Any(r => r.Version == version)) continue;
            string Link(string name,bool wiki)
            {
                string value = Field(name);
                if (value.Length > 512 || !IsHomeUrl(value)) return "";
                var uri = new Uri(value);
                if (!uri.IsDefaultPort || uri.Query.Length != 0 || uri.Fragment.Length != 0) return "";
                if (wiki)
                    return uri.Host == "zh.minecraft.wiki" &&
                        Regex.IsMatch(Uri.UnescapeDataString(uri.AbsolutePath),@"\A/w/[\p{L}\p{N} ._()+-]{1,120}\z")
                        ? uri.AbsoluteUri : "";
                return uri.Host is "minecraft.net" or "www.minecraft.net" &&
                    Regex.IsMatch(uri.AbsolutePath,@"\A/(?:[a-z]{2}-[a-z]{2,4}/)?article/[a-zA-Z0-9_-]{1,150}/?\z")
                    ? MinecraftSite + uri.AbsolutePath : "";
            }
            string article = Link("official-link",false), wiki = Link("wiki-link",true);
            if (article.Length == 0 && wiki.Length == 0) continue;
            string intro = Field("intro").ReplaceLineEndings(" ");
            rows.Add(new(version,key == "snapshot",intro.Length <= 300 ? intro : "",article,wiki));
        }
        return rows.ToArray();
    }

    static async Task<byte[]> FetchCommunityNews(CancellationToken ct)
    {
        var url = CommunityCard.Find("mc-news")!.Url;
#if SOCIAL_HEADLESS_TESTS
        return Encoding.UTF8.GetBytes(CommunityFixture?.Invoke(url) ?? throw new InvalidDataException());
#else
        await homeDownloads.WaitAsync(ct);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,url);
            request.Headers.UserAgent.ParseAdd("JimmCL");
            using var response = await HomeClient.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(CommunityNewsLimit,ct);
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        finally { homeDownloads.Release(); }
#endif
    }

    internal Control CommunityNewsContent()
    {
        var list = new StackPanel();
        var status = new Border();
        var history = Click(T("版本记录","Version history","版本記錄"),() => ctx.Open(ctx.Language == "en-US"
            ? "https://minecraft.wiki/w/Java_Edition_version_history" : "https://zh.minecraft.wiki/w/Java版版本记录"));
        history.Name = "CommunityVersionHistory";
        history.Classes.Add("link");
        var credit = D.Caption(T("最亮的信标 · 新闻主页","Light-Beacon · News","最亮的信標 · 新聞主頁"),11.5,true);
        var root = new StackPanel { Name = "CommunityNews", Children = { list,status,D.Line("*,Auto",credit,history) } };
        var file = Path.Combine(ctx.Data,"community-news.json");
        CancellationTokenSource? pending = null;

        void Display()
        {
            list.Children.Clear();
            foreach (var entry in communityEditions)
            {
                string type = entry.Snapshot ? T("快照版","Snapshot","快照版") : T("正式版","Release","正式版");
                string title = T("Java 版 ","Java Edition ","Java 版 ") + entry.Version;
                string subtitle = entry.Intro.Length > 0 && ctx.Language != "en-US" ? type + " · " + entry.Intro : type;
                string link = entry.Wiki.Length > 0 && (ctx.Language != "en-US" || entry.Article.Length == 0)
                    ? entry.Wiki : entry.Article;
                var label = D.Caption(T("查看更新","View changes","查看更新"),12);
                label.Foreground = Blue;
                var body = D.Line("34,8,*,8,Auto,18",D.Icon(entry.Snapshot ? "Blocks/CommandBlock" : "Blocks/Grass",28),
                    new Border(),Words(CardHeading(title),D.Caption(subtitle,12,true)),new Border(),label,D.Glyph("M2,1 L6,5 2,9",4,8));
                var row = D.Surface(body,() => ctx.Open(link));
                row.Height = 46;
                HomeTip(row,title + " · " + subtitle);
                list.Children.Add(row);
            }
        }

        async Task Load()
        {
            if (disposed || pending != null || !S.HomeCards.Any(c => c.Kind == "mc-news" && !c.Hidden)) return;
            using var current = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            pending = current;
            current.CancelAfter(TimeSpan.FromSeconds(9));
            var ct = current.Token;
            status.Child = null;
            try
            {
                await WaitForWindowEntranceAsync(root,ct);
                if (communityEditions.Length == 0)
                {
                    status.Child = D.Caption(T("正在加载…","Loading…","正在載入…"),12,true);
                    try
                    {
                        var info = new FileInfo(file);
                        if (info.Exists && info.Length <= CommunityNewsLimit && !info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        {
                            await using var stream = File.OpenRead(file);
                            var bytes = new byte[CommunityNewsLimit+1];
                            int size = await stream.ReadAtLeastAsync(bytes,bytes.Length,false,ct);
                            var saved = ParseCommunityEditions(bytes[..size]);
                            ct.ThrowIfCancellationRequested();
                            communityEditions = saved;
                            communityUpdated = info.LastWriteTimeUtc;
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
                }
                Display();
                var now = DateTimeOffset.UtcNow;
                if (communityEditions.Length != 0 && communityUpdated <= now && now - communityUpdated < TimeSpan.FromMinutes(15))
                {
                    status.Child = null;
                    return;
                }
                // The publisher permits up to six polls per hour, including repeated card toggles.
                while (communityRequests.TryPeek(out var first) && now - first >= TimeSpan.FromHours(1)) communityRequests.Dequeue();
                if (communityRequests.Count >= 6)
                {
                    status.Child = D.Caption(T("请稍后再刷新","Refresh again later","請稍後再重新整理"),12,true);
                    return;
                }
                communityRequests.Enqueue(now);
                var json = await Task.Run(() => FetchCommunityNews(ct),ct);
                ct.ThrowIfCancellationRequested();
                var editions = ParseCommunityEditions(json);
                if (editions.Length == 0) throw new InvalidDataException();
                communityEditions = editions;
                communityUpdated = DateTimeOffset.UtcNow;
                Display();
                status.Child = null;
                try { LocalState.Write(file,json); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or JsonException
                or OperationCanceledException or InvalidOperationException or ArgumentException)
            {
                if (pending != current || closing.IsCancellationRequested) return;
                var retry = Click(T("重试","Retry","重試"),() => _ = Load());
                retry.Classes.Add("link");
                retry.Name = "RetryCommunityNews";
                var message = communityEditions.Length == 0 ? T("暂时无法获取新闻","News unavailable","暫時無法取得新聞")
                    : T("正在显示上次内容","Showing saved news","正在顯示上次內容");
                status.Child = D.Line("*,Auto",D.Caption(message,12,true),retry);
            }
            finally { if (pending == current) pending = null; }
        }
        root.AttachedToVisualTree += (_,_) => _ = Load();
        root.DetachedFromVisualTree += (_,_) => { pending?.Cancel(); pending = null; };
        return root;
    }
}
