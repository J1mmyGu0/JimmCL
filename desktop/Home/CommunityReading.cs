using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop.Maintenance;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // These are five publishers' document formats. Extract their readable fields
    // only. Neither WPF styles nor event handlers are applied to the controls.
    internal Control? CommunityReading(string kind, XElement root)
    {
        var page = new StackPanel { Spacing = 15 };
        string credit;
        string source;
        switch (kind)
        {
            case "headlines":
                ReadingHeadlines(page,root);
                credit = "EYicheng · CC BY-NC-SA 4.0";
                source = "https://github.com/EYicheng/PCL2-TodayHomepage";
                break;
            case "magazine":
                ReadingMagazine(page,root);
                credit = "正源 Neclyon · CC BY-NC-SA 3.0";
                source = "https://github.com/Neclyon/Magazine-Homepage-PCL";
                break;
            case "community-log":
                ReadingArticles(page,root,kind);
                credit = "Joker2184 · " + T("最亮的信标","Light-Beacon","最亮的信標") + " · CC BY-NC-SA 4.0";
                source = "https://github.com/Joker2184/UpdateHomepage";
                break;
            case "pcl-features":
                ReadingArticles(page,root,kind);
                credit = "WForst-Breeze · MIT";
                source = "https://github.com/WForst-Breeze/Whats-New-PCL2";
                break;
            case "pcl-digest":
                ReadingArticles(page,root,kind);
                credit = "pynickle · Minecraft";
                source = "https://gitcode.com/ENC_Euphony/PCL-AI-Summary-HomePage";
                break;
            default: return null;
        }
        if (page.Children.Count == 0) return null;
        var attribution = ReadingLink(credit,source);
        attribution.FontSize = 11.5;
        page.Children.Add(attribution);
        return page;
    }

    static string ReadingText(XElement element, string field = "Text", int limit = 1600)
    {
        string? value = (string?)element.Attribute(field);
        if (value == null && field == "Text")
        {
            // A FlowDocument heading can be a Run with a Text attribute.
            value = string.Concat(element.Nodes().Select(node => node switch
            {
                XText text => text.Value,
                XElement inline when inline.Name.LocalName is "Run" or "Bold" or "Italic" or "Span"
                    => (string?)inline.Attribute("Text") ?? string.Concat(inline.Nodes().OfType<XText>().Select(t => t.Value)),
                XElement line when line.Name.LocalName == "LineBreak" => "\n",
                _ => ""
            }));
        }
        value = value?.Trim() ?? "";
        if (value.Length > limit || value.StartsWith('{') || value.Contains('<') ||
            value.Any(c => char.IsControl(c) && !char.IsWhiteSpace(c))) return "";
        return value;
    }

    static IEnumerable<XElement> ReadingElements(XElement root,string name) =>
        root.Descendants().Where(e => e.Name.LocalName == name &&
            e.Ancestors().TakeWhile(a => a != root).All(a => a.Name.LocalName is
                "StackPanel" or "Grid" or "UniformGrid" or "WrapPanel" or "Border" or "MyCard" or
                "TabControl" or "TabItem" or "FlowDocumentScrollViewer" or "FlowDocument" or
                "Section" or "List" or "ListItem"));

    static MyCard ReadingFold(XElement source,string title,Action<StackPanel> populate)
    {
        var body = D.Content();
        body.Spacing = 6;
        var fold = MyCard.Collapsible(title,body,populate:() => populate(body));
        var flag = (string?)source.Attribute("IsSwapped") ?? (string?)source.Attribute("IsSwaped");
        fold.Expand(!bool.TryParse(flag,out var closed) || !closed);
        return fold;
    }

    void ReadingParagraphs(StackPanel body,XElement[] paragraphs)
    {
        foreach (var element in paragraphs)
        {
            string value = ReadingText(element);
            if (value.Length == 0) continue;
            bool heading = (string?)element.Attribute("Style") is "{StaticResource H2}" or "{StaticResource H3}" ||
                (string?)element.Attribute("FontSize") is "14" or "15" or "16" ||
                (string?)element.Attribute("FontWeight") == "Bold";
            if (element.Parent?.Name.LocalName == "ListItem") value = "•  " + value;
            var text = heading ? CardHeading(value,13.5) : D.Caption(value);
            text.TextWrapping = TextWrapping.Wrap;
            text.LineHeight = 19;
            if (heading)
            {
                text.Foreground = Blue;
                if (body.Children.Count > 0) text.Margin = new Thickness(0,5,0,0);
            }
            body.Children.Add(text);
        }
    }

    void ReadingArticles(StackPanel page,XElement root,string kind)
    {
        bool log = kind == "community-log";
        bool digest = kind == "pcl-digest";
        var cards = ReadingElements(root,"MyCard").Take(20).ToArray();
        foreach (var card in cards)
        {
            string title = ReadingText(card,"Title",96);
            if (title.Length == 0) continue;
            var paragraphs = ReadingElements(card,log ? "Paragraph" : "TextBlock")
                .Where(e => e.Ancestors().FirstOrDefault(a => a.Name.LocalName == "MyCard") == card &&
                    ReadingText(e).Length > 0).Take(80).ToArray();
            if (paragraphs.Length == 0) continue;
            page.Children.Add(ReadingFold(card,title,body =>
            {
                ReadingParagraphs(body,paragraphs);
                if (kind == "pcl-features" && !Hidden("top-help") && !Hidden("help"))
                    ReadingTutorials(body,card);
                foreach (var link in ReadingElements(card,"MyButton").Concat(ReadingElements(card,"MyTextButton"))
                    .Where(e => (string?)e.Attribute("EventType") == "打开网页").Take(6))
                {
                    var text = ReadingText(link,"Text",64);
                    var url = ReadingUrl(link);
                    if (text.Length == 0 || url == null) continue;
                    // The guide also offers launcher downloads and local help
                    // files. Only show web articles and project discussions.
                    if (url.Host == "github.com" && Regex.IsMatch(url.AbsolutePath,
                            @"\A/(?:Hex-Dragon/PCL2|Meloong-Git/PCL|WForst-Breeze/Whats-New-PCL2)/(?:releases/tag/[\w.-]+|issues|pulls|discussions/\d+)/?\z") ||
                        url.Host == "www.bilibili.com" && Regex.IsMatch(url.AbsolutePath,@"\A/opus/[0-9]+/?\z"))
                        body.Children.Add(ReadingLink(text,url.GetLeftPart(UriPartial.Path)));
                }
            }));
        }
        // The digest's outer card holds the game version, with separate
        // collapsible sections for changes, improvements and fixes.
        if (digest && page.Children.Count > 0 && cards.Length > 1)
        {
            string version = ReadingText(cards[0],"Title",96);
            if (version.Length > 0 && ReadingElements(cards[0],"MyCard").Any())
            {
                var children = page.Children.ToArray();
                page.Children.Clear();
                page.Children.Add(ReadingFold(cards[0],version,body =>
                {
                    body.Spacing = 15;
                    foreach (var child in children) body.Children.Add(child);
                    body.Children.Add(ReadingLink("Minecraft Wiki",ctx.Language == "en-US"
                        ? "https://minecraft.wiki/" : "https://zh.minecraft.wiki/"));
                }));
            }
        }
    }

    // Only the five matching built-in tutorials are supported. The downloaded
    // template never gets to select a local file, an executable or a command.
    void ReadingTutorials(StackPanel body,XElement card)
    {
        foreach (var path in ReadingElements(card,"MyListItem")
            .Where(node => (string?)node.Attribute("EventType") == "打开帮助")
            .Select(node => (string?)node.Attribute("EventData")).Distinct())
        {
            string caption = path switch
            {
                "Minecraft/资源包安装.json" => T("安装资源包","Install resource packs","安裝資源包"),
                "Minecraft/安装光影.json" => T("安装光影","Install shaders","安裝光影"),
                "Minecraft/数据包安装.json" => T("安装数据包","Install data packs","安裝資料包"),
                "Minecraft/导出整合包.json" => T("导出整合包","Export a modpack","匯出整合包"),
                "Minecraft/安装 Mod.json" => T("安装 Mod","Install mods","安裝 Mod"),
                _ => ""
            };
            if (caption.Length == 0 || path == null) continue;
            var link = ActionButton(caption,async () =>
            {
                var catalog = await Task.Run(() => HelpCatalog.Load(ctx));
                if (!body.IsAttachedToVisualTree() || disposed) return;
                void Open(HelpItem entry)
                {
                    var content = HelpRenderer.Render(entry,catalog,ctx,Open,text => Report(text));
                    ctx.ShowDetail(entry.Title,new ScrollViewer
                    {
                        Content = new Border { Padding = new Thickness(25,25,25,10),Child = content }
                    });
                }
                if (catalog.FindByPath(path) is { BuiltIn:true,IsEvent:false } item) Open(item);
                else OpenPage("help");
            });
            link.Name = "CommunityTutorial";
            link.Classes.Add("link");
            link.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(link);
        }
    }

    static Uri? ReadingUrl(XElement item)
    {
        string? data = (string?)item.Attribute("EventData");
        if (data is not { Length: > 0 and <= 2048 } || !IsHomeUrl(data)) return null;
        var url = new Uri(data);
        return url.IsDefaultPort && url.Fragment.Length == 0 ? url : null;
    }

    Button ReadingLink(string title,string url)
    {
        var button = Click(title,() => { if (IsHomeUrl(url)) ctx.Open(url); });
        button.Classes.Add("link");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Height = 24;
        HomeTip(button,url);
        return button;
    }

    sealed record ReadingStory(string Title,string Info,string Link);

    Control ReadingRows(IEnumerable<ReadingStory> stories)
    {
        var list = new StackPanel();
        foreach (var item in stories)
        {
            if (!IsHomeUrl(item.Link)) continue;
            var text = D.Caption(item.Title,13.5);
            var description = D.Caption(item.Info,12,true);
            Control words = item.Info.Length == 0 ? text : Words(text,description);
            var row = D.Surface(D.Line("*,22",words,D.Glyph("M2,1 L6,5 2,9",4,8)),() => ctx.Open(item.Link));
            row.Height = item.Info.Length == 0 ? 33 : 45;
            HomeTip(row,item.Title + (item.Info.Length == 0 ? "" : "\n" + item.Info));
            list.Children.Add(row);
        }
        return list;
    }

    // Use the same native filter buttons as the resource browser. Populate a
    // category on first selection and keep expanded sections when switching.
    void ReadingTabs(StackPanel page,List<(string Label,Func<Control> Create)> sections)
    {
        if (sections.Count == 0) return;
        var tabs = new WrapPanel { ItemSpacing = 3, LineSpacing = 4 };
        var content = new Border();
        Control?[] views = new Control?[sections.Count];
        void Select(int index)
        {
            foreach (var tab in tabs.Children.OfType<Button>())
                tab.Classes.Set("current",tab == tabs.Children[index]);
            content.Child = views[index] ??= sections[index].Create();
        }
        foreach (var section in sections)
        {
            int index = tabs.Children.Count;
            var tab = Click(section.Label,() => Select(index));
            tab.Classes.Add("pill");
            tabs.Children.Add(tab);
        }
        if (sections.Count > 1) page.Children.Add(tabs);
        page.Children.Add(content);
        Select(0);
    }

    void ReadingHeadlines(StackPanel page,XElement root)
    {
        var groups = new Dictionary<string,List<ReadingStory>>();
        foreach (var item in ReadingElements(root,"MyListItem").Take(80))
        {
            // Some feeds assign 打开网页 via a shared style instead of the row.
            if ((string?)item.Attribute("EventType") is not (null or "打开网页")) continue;
            string title = ReadingText(item,"Title",180);
            var url = ReadingUrl(item);
            if (title.Length == 0 || url == null) continue;
            string label = url.Host switch
            {
                "s.weibo.com" when url.AbsolutePath == "/weibo" => T("微博热搜","Weibo","微博熱搜"),
                "www.toutiao.com" when Regex.IsMatch(url.AbsolutePath,@"\A/trending/[0-9]+/?\z") =>
                    T("头条热榜","Toutiao","頭條熱榜"),
                "view.inews.qq.com" when Regex.IsMatch(url.AbsolutePath,@"\A/a/[a-zA-Z0-9]+\z") =>
                    T("腾讯新闻","Tencent","騰訊新聞"),
                "m.163.com" when Regex.IsMatch(url.AbsolutePath,@"\A/news/article/[a-zA-Z0-9]+\.html\z") =>
                    T("网易新闻","NetEase","網易新聞"),
                _ => ""
            };
            if (label.Length == 0) continue;
            string link = url.Host == "s.weibo.com" ? "https://s.weibo.com/weibo?q=" + Uri.EscapeDataString(title)
                : url.GetLeftPart(UriPartial.Path);
            string info = ReadingText(item,"Info",480);
            if (!groups.TryGetValue(label,out var rows)) groups[label] = rows = [];
            rows.Add(new(title,info == "🔥" ? "" : info,link));
        }
        var sections = new List<(string,Func<Control>)>();
        foreach (var (label,rows) in groups)
            sections.Add((label,() => ReadingRows(rows)));
        if (sections.Count == 0) return;
        var date = ReadingElements(root,"TextBlock").Select(e => ReadingText(e,"Text",64))
            .FirstOrDefault(s => s.StartsWith("今天是",StringComparison.Ordinal));
        if (date != null) page.Children.Add(D.Caption(date,12,true));
        ReadingTabs(page,sections);
    }

    static string? ReadingMagazineLink(XElement item)
    {
        var url = ReadingUrl(item);
        if (url == null) return null;
        var action = (string?)item.Attribute("EventType");
        if (action == "打开网页" && url.Host == "baike.baidu.com" && url.AbsolutePath.StartsWith("/item/",StringComparison.Ordinal))
            return url.GetLeftPart(UriPartial.Path);
        if (action != "打开帮助") return null;
        // PCL's help JSON isn't a readable web page. Deep Dives IDs are the
        // corresponding 苦力怕论坛 translation thread IDs.
        if (url.Host == "magazine.neclyon.dev" &&
            Regex.Match(url.AbsolutePath,@"\A/deep-dives/([0-9]{1,12})\.json\z") is { Success:true } thread)
            return $"https://klpbbs.com/thread-{thread.Groups[1].Value}-1-1.html";
        if (url.Host != "mcnews.meloong.com") return null;
        if (url.AbsolutePath == "/VersionArchiveList.json") return "https://zh.minecraft.wiki/w/Java版版本记录";
        if (url.AbsolutePath == "/VersionDetail.json" &&
            Regex.Match(url.Query,@"\A\?ver=([A-Za-z0-9._-]{1,50})\z") is { Success:true } version)
            return "https://zh.minecraft.wiki/w/Java版" + version.Groups[1].Value;
        return null;
    }

    void ReadingMagazine(StackPanel page,XElement root)
    {
        var sections = new List<(string,Func<Control>)>();
        foreach (var tab in ReadingElements(root,"TabItem").Take(6))
        {
            string label = ReadingText(tab,"Header",30);
            if (label.Length == 0) continue;
            var parts = new List<Func<Control>>();
            var paragraphs = ReadingElements(tab,"Paragraph").Where(e => ReadingText(e).Length > 0).Take(60).ToArray();
            if (paragraphs.Length > 0)
            {
                parts.Add(() =>
                {
                    var article = new StackPanel { Spacing = 6 };
                    ReadingParagraphs(article,paragraphs);
                    var wiki = ReadingElements(tab,"MyIconTextButton")
                        .Where(e => (string?)e.Attribute("EventType") == "打开网页").Select(ReadingUrl)
                        .FirstOrDefault(u => u?.Host == "zh.minecraft.wiki" && u.AbsolutePath.StartsWith("/w/",StringComparison.Ordinal));
                    if (wiki != null) article.Children.Add(ReadingLink("Minecraft Wiki",wiki.GetLeftPart(UriPartial.Path)));
                    return article;
                });
            }
            foreach (var group in ReadingElements(tab,"MyListItem").Take(90)
                .GroupBy(e => e.Ancestors().FirstOrDefault(a => a.Name.LocalName == "MyCard")))
            {
                var rows = new List<ReadingStory>();
                foreach (var item in group)
                {
                    string title = ReadingText(item,"Title",180);
                    string? link = ReadingMagazineLink(item);
                    if (title.Length > 0 && link != null && rows.All(r => r.Link != link))
                        rows.Add(new(title,ReadingText(item,"Info",480),link));
                }
                if (rows.Count == 0) continue;
                var card = group.Key;
                var heading = card == null ? "" : ReadingText(card,"Title",96);
                parts.Add(() => card != null && heading.Length > 0
                    ? ReadingFold(card,heading,body => body.Children.Add(ReadingRows(rows))) : ReadingRows(rows));
            }
            if (parts.Count == 0) continue;
            sections.Add((label,() =>
            {
                var body = new StackPanel { Spacing = 15 };
                foreach (var create in parts) body.Children.Add(create());
                return body;
            }));
        }
        ReadingTabs(page,sections);
    }
}
