using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Updates;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    const string MinecraftNews = "https://launchercontent.mojang.com/v2/news.json";
    const string MinecraftSite = "https://www.minecraft.net";
    sealed record HomeStory(string Label,string Title,string Summary,string Link);
    readonly Dictionary<(string Language,int Source,bool Auto),(DateTimeOffset Time,HomeStory[] Stories)> homeFeeds = [];
#if SOCIAL_HEADLESS_TESTS
    internal static Func<string,string?>? HomeFeedFixture { get; set; }
#endif

    internal Control HomeNewsContent() => HomeFeed(false);
    internal Control HomeChangesContent() => HomeFeed(true);

    Control HomeFeed(bool releases)
    {
        string language = ctx.Language;
        int source = releases ? HomeReleaseSource() : 0;
        bool automaticSource = releases && S.UpdateSource == 0;
        var key = (language,source,automaticSource);
        string all = releases ? ReleaseIndex(source) :
            MinecraftSite + T("/zh-hans/article","/en-us/article","/zh-hant/article");
        string name = releases ? "HomeChanges" : "HomeNews";
        var list = new StackPanel();
        var state = D.Caption("",11.5,true);
        state.HorizontalAlignment = HorizontalAlignment.Right;
        var more = new Button
        {
            Content = releases ? T("全部版本","All releases","所有版本") : T("全部新闻","All news","所有新聞"),
            FontSize = 12, Padding = new Thickness(5,0), MinHeight = 0, Height = 27, Classes = { "link" }
        };
        more.Click += (_,_) => ctx.Open(all);
        var refresh = new Button
        {
            Name = "Refresh" + name, Height = 27, Width = 27, MinHeight = 0, Padding = new Thickness(0),
            Margin = new Thickness(5,0,0,0), Classes = { "flat","surface" },
            Content = D.Glyph("M14,7 A6,6 0 1 0 14,11 M14,2 V7 H9",13,13)
        };
        HomeTip(refresh,T("刷新","Refresh","重新整理"));
        var footer = D.Line("Auto,*,Auto",more,state,refresh);
        footer.Margin = new Thickness(0,3,0,0);
        var root = new StackPanel { Name = name + "Feed", Children = { list,footer } };
        CancellationTokenSource? pending = null;
        refresh.Click += (_,_) => _ = Refresh(true);

        void Display(HomeStory[] stories)
        {
            list.Children.Clear();
            foreach (var story in stories)
            {
                var label = CardHeading(story.Label,12);
                label.Foreground = Blue;
                label.Margin = new Thickness(5,0,10,0);
                var title = D.Caption(story.Title,13);
                var arrow = D.Glyph("M2,1 L6,5 2,9",4,8);
                var body = D.Line("Auto,*,20",label,title,arrow);
                var row = D.Surface(body,() =>
                {
                    if (story.Summary.Length == 0) ctx.Open(story.Link);
                    else _ = PromptAsync(story.Summary,releases ? "JimmCL " + story.Label : story.Title,
                        T("关闭","Close","關閉"),[(T("阅读原文","Read full article","閱讀原文"),story.Link)],singleButton:true);
                });
                row.Height = 34;
                AutomationProperties.SetName(row,story.Label + " " + story.Title);
                ToolTip.SetTip(row,story.Title);
                list.Children.Add(row);
            }
        }

        async Task Refresh(bool manual)
        {
            if (disposed || pending != null ||
                !S.HomeCards.Any(card => !card.Hidden && card.Kind == (releases ? "changes" : "news"))) return;
            bool cached = homeFeeds.TryGetValue(key,out var previous);
            if (!manual && (cached && DateTimeOffset.UtcNow - previous.Time < TimeSpan.FromMinutes(30) ||
                releases && (S.UpdateMode == 2 || LaunchPolicy.OnlineOnly))) return;
#if SOCIAL_HEADLESS_TESTS
            if (HomeFeedFixture == null) return;
#endif
            using var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            pending = request;
            refresh.IsEnabled = false;
            state.Text = T("刷新中…","Refreshing…","重新整理中…");
            try
            {
                int[] order = automaticSource ? [source,3-source] : [source];
                foreach (int site in order)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(7));
                    try
                    {
                        var stories = await Task.Run(() => ReadHomeFeed(site,language,timeout.Token),timeout.Token);
                        if (request.IsCancellationRequested || request != pending) return;
                        if (stories.Length == 0) continue;
                        homeFeeds[key] = (DateTimeOffset.UtcNow,stories);
                        Display(stories);
                        state.Text = "";
                        return;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
                        IOException or InvalidDataException or JsonException or ArgumentException or InvalidOperationException)
                    {
                        if (request.IsCancellationRequested) return;
                    }
                }
                state.Text = cached ? T("上次内容","Cached","上次內容") : T("离线精选","Offline picks","離線精選");
            }
            finally
            {
                if (request == pending)
                {
                    refresh.IsEnabled = true;
                    pending = null;
                }
            }
        }

        Display(homeFeeds.TryGetValue(key,out var saved) ? saved.Stories : HomeHighlights(releases,all));
        root.AttachedToVisualTree += (_,_) => _ = Refresh(false);
        root.DetachedFromVisualTree += (_,_) =>
        {
            pending?.Cancel();
            pending = null;
            refresh.IsEnabled = true;
            state.Text = "";
        };
        return root;
    }

    int HomeReleaseSource()
    {
        if (S.UpdateSource is 1 or 2) return S.UpdateSource;
        try
        {
            var region = string.IsNullOrWhiteSpace(S.Region) ? RegionInfo.CurrentRegion : new RegionInfo(S.Region);
            return region.TwoLetterISORegionName == "CN" ? 2 : 1;
        }
        catch (ArgumentException) { return 1; }
    }

    static string ReleaseIndex(int source) => source == 2
        ? UpdateReleaseParser.GitCodeReleasesUrl : UpdateReleaseParser.DefaultReleasesUrl;

    // Only read public metadata. HomeClient disables cookies and redirects.
    // The update checker and installer are intentionally absent from this path.
    static async Task<HomeStory[]> ReadHomeFeed(int source,string language,CancellationToken token)
    {
        var latest = source == 2 ? UpdateReleaseParser.GitCodeLatestUrl : UpdateReleaseParser.LatestReleaseUrl;
        string url = source == 0 ? MinecraftNews : latest[..^"/latest".Length] + "?per_page=10";
#if SOCIAL_HEADLESS_TESTS
        string json = HomeFeedFixture?.Invoke(url) ?? throw new InvalidDataException();
        using var response = new HttpResponseMessage { Content = new StringContent(json) };
#else
        using var request = new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.UserAgent.ParseAdd("JimmCL");
        using var response = await HomeClient.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
#endif
        if (response.Content.Headers.ContentLength > MaxHomeBytes) return [];
        await response.Content.LoadIntoBufferAsync(MaxHomeBytes,token);
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var document = await JsonDocument.ParseAsync(stream,new() { MaxDepth = 16 },token);
        var items = document.RootElement;
        if (source == 0)
        {
            if (items.ValueKind != JsonValueKind.Object || !items.TryGetProperty("entries",out var entries)) return [];
            items = entries;
        }
        if (items.ValueKind != JsonValueKind.Array) return [];
        var rows = new List<HomeStory>(3);
        foreach (var item in items.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (item.ValueKind != JsonValueKind.Object) continue;
            string Field(string key) => item.TryGetProperty(key,out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!.Trim() : "";
            HomeStory story;
            if (source == 0)
            {
                string title = Field("title").ReplaceLineEndings(" "), text = Field("text");
                if (title.Length is 0 or > 160 || text.Length > 2000 ||
                    !DateOnly.TryParseExact(Field("date"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date) ||
                    !Uri.TryCreate(Field("readMoreLink"),UriKind.Absolute,out var article) ||
                    article.Scheme != "https" || article.Host is not ("www.minecraft.net" or "minecraft.net") ||
                    !article.IsDefaultPort || article.UserInfo.Length != 0 ||
                    !Regex.IsMatch(article.AbsolutePath,@"\A/(?:[a-z]{2}-[a-z]{2,4}/)?article/[a-zA-Z0-9_-]{1,150}/?\z")) continue;
                story = new(date.ToString("MM.dd",CultureInfo.InvariantCulture),title,text,MinecraftSite + article.AbsolutePath);
            }
            else
            {
                string tag = Field("tag_name"), body = Field("body");
                if (tag.Length is < 6 or > 24 || !tag.StartsWith('v') || body.Length > 32768 ||
                    item.TryGetProperty("draft",out var draft) && draft.ValueKind == JsonValueKind.True ||
                    item.TryGetProperty("prerelease",out var pre) && pre.ValueKind == JsonValueKind.True ||
                    tag.EndsWith('r') != LaunchPolicy.OnlineOnly ||
                    UpdateReleaseParser.ReleaseOrder(LaunchPolicy.OnlineOnly ? tag[1..^1] : tag[1..]) == null) continue;
                // The 2.0 announcement uses Markdown headings, earlier releases use language labels.
                var parts = Regex.Split(body,@"(?m)^## (?:English|繁體中文)\s*$");
                if (parts.Length == 3) body = parts[language == "en-US" ? 1 : language == "zh-TW" ? 2 : 0];
                string notes = (UpdateReleaseParser.SelectReleaseNotes(body,language) ?? "")
                    .Replace("**","").Replace("`","").TrimStart('#',' ');
                string headline = notes.Split('\n')[0].TrimStart('-',' ');
                story = new(tag,headline.Length > 0 ? headline : "JimmCL " + tag,notes,ReleaseIndex(source) + "/tag/" + tag);
            }
            if (rows.Any(r => r.Link == story.Link)) continue;
            rows.Add(story);
            if (rows.Count == 3) break;
        }
        return rows.ToArray();
    }

    HomeStory[] HomeHighlights(bool releases,string index)
    {
        if (!releases) return
        [
            new("12.26",T("雪球大作战","Snowball Showdown","雪球大作戰"),
                T("在基岩版的雪球赛场上，选一支队伍，用雪球发射器和队友一起得分。",
                  "Pick a team and use snowball blasters in a Bedrock arena.",
                  "在基岩版的雪球賽場上，選一支隊伍，用雪球發射器和隊友一起得分。"),
                MinecraftSite + "/en-us/article/snowball-showdown"),
            new("12.17",T("Java 版 26.4.1 修复内容","Java 26.4.1 fixes","Java 版 26.4.1 修正內容"),
                T("这次修复了地下下雨的问题，也处理了部分崩溃和 Realms 故障。",
                  "This Java patch fixes rain underground, crashes and issues with Realms.",
                  "這次修正了地下下雨的問題，也處理了部分當機和 Realms 故障。"),
                MinecraftSite + "/en-us/article/minecraft-java-edition-26-4-1"),
            new("12.08",T("Java 版 26.4 的冰洞探险","Ice caves in Java 26.4","Java 版 26.4 的冰洞探險"),
                T("走进冰洞，收集新的建筑方块。探索时记得躲开迎面飞来的冰球。",
                  "Explore ice caves for new building blocks and watch for flying ice balls.",
                  "走進冰洞，收集新的建築方塊。探索時記得躲開迎面飛來的冰球。"),
                MinecraftSite + "/en-us/article/minecraft-java-edition-26-4")
        ];
        var page = index + "/tag/v2.0.001";
        return
        [
            new("v2.0.001",T("主页卡片和可收起的侧栏","Home cards and collapsible sidebars","首頁卡片與可收合的側欄"),
                T("挑选新闻、版本和快捷入口，拖动卡片调整顺序。侧栏也能收起来喵",
                  "Pick news, versions and shortcuts, drag cards into place and collapse the sidebar.",
                  "挑選新聞、版本與快速入口，拖曳卡片調整順序。側欄也能收起來喵"),page),
            new("v2.0.001",T("退出后也能看私聊","Private history after restart","離開後也能看私訊"),
                T("每段私聊最近 100 条消息加密保存在本机。离线成员也能显示上次的头像喵",
                  "The last 100 messages per chat stay encrypted on this device. Offline members keep their last known avatar.",
                  "每段私訊最近 100 則訊息加密儲存在本機。離線成員也會顯示上次的頭像喵"),page),
            new("v2.0.0",T("保留衣柜和本地媒体","Keeping skins and media","保留衣櫃和本機媒體"),
                T("新版会查找原有的皮肤备份、图片和音乐目录。请保留原来的 JimmCL 文件夹。",
                  "The launcher looks for your existing skin backups, images and music. Keep the old JimmCL folder in place.",
                  "新版會尋找原有的造型備份、圖片和音樂目錄。請保留原來的 JimmCL 資料夾。"),index + "/tag/v2.0.0")
        ];
    }
}
