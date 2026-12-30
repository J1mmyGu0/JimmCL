using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class NewsCardChecks
{
    static void CheckCommunityLinks(Action<bool,string> require)
    {
        var unsafeLinks = MainWindow.ParseCommunityEditions("""
            {"release":{"version-id":"26.4.1","official-link":"https://minecraft.net.example.org/article/minecraft-java-edition-26-4-1"},
             "snapshot":{"version-id":"26w11a","wiki-link":"http://zh.minecraft.wiki/w/26w11a"}}
            """u8.ToArray());
        require(unsafeLinks.Length == 0,"ignore lookalike domains and insecure community links");
        var mixed = MainWindow.ParseCommunityEditions("""
            {"release":{"version-id":"26.4.1","official-link":"https://minecraft.net/article/minecraft-java-edition-26-4-1"},
             "snapshot":{"version-id":"26w11a","wiki-link":"not a URL"},
             "preview":{"version-id":"26w12a","wiki-link":"https://zh.minecraft.wiki/w/26w12a"}}
            """u8.ToArray());
        require(mixed is [{ Version:"26.4.1" }],"skip malformed links and unknown editions without losing a valid release");
    }

    internal static void Run(Action<bool,string> require)
    {
        const string news = """
            {"entries":[
              {"title":"Blocked","date":"2026-01-01","readMoreLink":"https://www.minecraft.net.example.org/article/a"},
              {"title":"Insecure","date":"2026-01-01","readMoreLink":"http://www.minecraft.net/article/a"},
              {"title":"Story","date":"2026-12-26","text":"First article","readMoreLink":"https://www.minecraft.net/article/a?source=launcher"},
              {"title":"Duplicate","date":"2026-01-01","readMoreLink":"https://www.minecraft.net/article/a"}
            ]}
            """;
        const string changes = """
            [{"tag_name":"v9.1.0","draft":true},{"tag_name":"v9.0.0","prerelease":true},
             {"tag_name":"v8.0.0r","body":"Wrong edition"},{"tag_name":"not-a-tag"},
             {"tag_name":"v2.0.1","body":"中文\n## English\nEnglish notes\n## 繁體中文\n繁體內容"}]
            """;
        var calls = new ConcurrentQueue<string>();
        var folder = Directory.CreateTempSubdirectory("jimmcl-feed-");
        var host = new Window { Width = 234,Height = 340 };
        MainWindow? main = null;
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            host.UpdateLayout();
        }
        void Wait(Func<bool> ready,string reason)
        {
            var clock = Stopwatch.StartNew();
            do { Pump(); Thread.Sleep(5); }
            while (!ready() && clock.Elapsed < TimeSpan.FromSeconds(4));
            require(ready(),reason);
        }
        static bool Has(Control root,string text) =>
            root.GetVisualDescendants().OfType<TextBlock>().Any(c => c.Text == text);
        static Button Refresh(Control root) => root.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Name?.StartsWith("RefreshHome",StringComparison.Ordinal) == true);
        try
        {
            MainWindow.HomeFeedFixture = url =>
            {
                calls.Enqueue(url);
                return url.Contains("mojang.com",StringComparison.Ordinal) ? news : changes;
            };
            var settings = LocalState.Load(folder.FullName);
            settings.Animations = false;
            settings.UpdateSource = 1;
            settings.UpdateMode = 2;
            settings.Language = "en-US";
            main = new MainWindow(folder.FullName,settings);
            var cards = new StackPanel { Children = { main.HomeNewsContent(),main.HomeChangesContent() } };
            host.Content = cards;
            host.Show();
            Pump();
            require(calls.IsEmpty && cards.Children.All(c => Refresh(c).IsEnabled),
                "previews without saved cards never start a feed request");
            settings.HomeCards.Add(new("news",Hidden:true));
            Refresh(cards.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            require(calls.IsEmpty && Refresh(cards.Children[0]).IsEnabled,"hidden cards cannot start a request");
            settings.HomeCards[0] = new("news");
            settings.HomeCards.Add(new("changes"));
            var articles = main.HomeNewsContent();
            var releases = main.HomeChangesContent();
            require(calls.IsEmpty,"constructing feed cards does not fetch content");
            host.Content = new StackPanel { Children = { articles,releases } };
            Wait(() => Refresh(articles).IsEnabled && Has(articles,"Story"),"read the Mojang news fixture");
            require(Has(releases,"v2.0.003") && Has(releases,"Player name field") &&
                Has(releases,"v2.0.002") && Has(releases,"Linux x64 support") &&
                Has(releases,"Mac window resizing"),
                "offline release highlights should show the current desktop changes");
            require(calls.SequenceEqual(["https://launchercontent.mojang.com/v2/news.json"]) &&
                !Has(articles,"Blocked") && !Has(articles,"Insecure") && !Has(articles,"Duplicate"),
                "allow only official articles and omit duplicate links and automatic release checks");
            Refresh(releases).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => Refresh(releases).IsEnabled && Has(releases,"English notes"),"read localized release notes on demand");
            foreach (string number in new[] { "12.26","v2.0.1" })
                require(host.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text == number && t.Classes.Contains("versionHeading")),
                    "date and release numbers use the legible numeric face: " + number);
            require(calls.Count == 2 && calls.Last() == "https://api.github.com/repositories/1495679693/releases?per_page=10" &&
                !Has(releases,"v9.1.0") && !Has(releases,"v9.0.0") && !Has(releases,"Wrong edition"),
                "read only the configured repository metadata and standard stable notes");
            MainWindow.HomeFeedFixture = _ => "{invalid";
            Refresh(articles).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => Refresh(articles).IsEnabled && Has(articles,"Cached") && Has(articles,"Story"),
                "a failed refresh preserves the last good result");
            host.Content = articles = main.HomeNewsContent();
            Pump();
            require(Refresh(articles).IsEnabled && Has(articles,"Story") && !Has(articles,"Cached"),
                "a fresh cache survives recreating the view without another request");
            settings.Language = "zh-TW";
            MainWindow.HomeFeedFixture = _ => new string('x',512 * 1024 + 1);
            host.Content = articles = main.HomeNewsContent();
            Wait(() => Refresh(articles).IsEnabled && Has(articles,"離線精選") && Has(articles,"雪球大作戰"),
                "oversized metadata is discarded and localized offline articles remain available");

            CheckCommunityLinks(require);
            const string endpoint = "https://news.bugjump.net/apis/versions/latest";
            const string editions = """
                {"release":{"version-id":"26.4.1","official-link":"https://minecraft.net/article/minecraft-java-edition-26-4-1"},
                 "snapshot":{"version-id":"26w11a","intro":"Demo","wiki-link":"https://zh.minecraft.wiki/w/26w11a"},
                 "other":{"version-id":"26w12a","wiki-link":"https://zh.minecraft.wiki/w/26w12a"}}
                """;
            calls.Clear();
            MainWindow.CommunityFixture = url =>
            {
                calls.Enqueue(url);
                if (calls.Count == 1) throw new HttpRequestException("fixture",null,System.Net.HttpStatusCode.Forbidden);
                return editions;
            };
            settings.HomeCards = [new("mc-news",Hidden:true)];
            host.Content = main.CommunityNewsContent();
            Pump();
            require(calls.IsEmpty,"a hidden community news card never requests versions");
            settings.HomeCards[0] = new("mc-news");
            var community = main.CommunityNewsContent();
            Button? VisibleButton(string name) => community.GetVisualDescendants().OfType<Button>()
                .SingleOrDefault(b => b.IsEffectivelyVisible && b.Name == name);
            bool Shows(string part) => community.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.IsEffectivelyVisible && t.Text?.Contains(part,StringComparison.Ordinal) == true);
            host.Content = community;
            Wait(() => VisibleButton("RetryCommunityNews")?.IsEnabled == true,"offer retry on a cold 403");
            require(calls.SequenceEqual([endpoint]) && VisibleButton("CommunityVersionHistory")?.IsEnabled == true &&
                !Shows("403"),"a failed community request offers version history without a raw HTTP error");
            VisibleButton("RetryCommunityNews")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => Shows("26.4.1") && Shows("26w11a"),"retry loads the community release and snapshot");
            require(calls.SequenceEqual([endpoint,endpoint]) && !Shows("26w12a") && VisibleButton("RetryCommunityNews") == null,
                "retry reads only the selected feed and replaces the failure state");
            host.Content = community = main.CommunityNewsContent();
            Pump();
            require(calls.Count == 2 && Shows("26.4.1") && Shows("26w11a"),
                "a fresh community cache survives remounting without another request");
            var cache = Path.Combine(folder.FullName,"community-news.json");
            require(File.Exists(cache),"successful community news is saved outside user settings");
            File.SetLastWriteTimeUtc(cache,DateTime.UtcNow.AddHours(-2));
            MainWindow.CommunityFixture = _ => "{invalid";
            host.Content = null;
            main.Close();
            main = new MainWindow(folder.FullName,settings);
            host.Content = community = main.CommunityNewsContent();
            Wait(() => VisibleButton("RetryCommunityNews") != null && Shows("26.4.1"),
                "a stale cache survives restart and a malformed server response");
            require(File.ReadAllText(cache) == editions,"bad data never replaces the last valid news");
        }
        finally
        {
            host.Close();
            main?.Close();
            MainWindow.HomeFeedFixture = null;
            MainWindow.CommunityFixture = null;
            Dispatcher.UIThread.RunJobs();
            folder.Delete(true);
        }
    }
}
