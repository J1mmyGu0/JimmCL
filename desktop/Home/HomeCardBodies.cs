using System.Xml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Maintenance;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Control HomeBody(HomeCardSpec spec) => spec.Kind switch
    {
        "news" => HomeNewsContent(),
        "mc-news" => CommunityNewsContent(),
        "mc-facts" => CommunityTrivia(),
        "changes" => HomeChangesContent(),
        "version" => HomeVersion(),
        "friends" => HomeFriends(),
        "shortcuts" => HomeShortcuts(),
        "simple-home" => SimpleHome(),
        "playtime" => WeeklyPlaytimeCard(),
        "launches" => LaunchCountsCard(),
        "saved-home" => LegacyHomeContent() ?? new Border(),
        _ when CommunityCard.Find(spec.Kind) is { } source => CommunityPage(source),
        _ => InlineCard(spec.Markup) ?? Text(BadCardText)
    };

    string BadCardText => T("请检查标签、引号和网页链接，仅支持 HTTPS 网页。",
        "Check tags, quotes and links. Only HTTPS links are supported.",
        "請檢查標籤、引號和網頁連結，僅支援 HTTPS 網頁。");

    Control? InlineCard(string markup)
    {
        try
        {
            if (markup.Length > HomeCardSpec.MaxMarkup) return null;
            string page = ParseHomeMarkup(markup,default,inline:true);
            return HelpRenderer.Render(new HelpItem { Xaml = page },HelpCatalog.ForHome(ctx.Language),
                ctx,_ => {},message => Report(message));
        }
        catch (Exception e) when (e is XmlException or InvalidDataException) { return null; }
    }

    Control SimpleHome()
    {
        var overview = new StackPanel { Name = "SimpleHome", Spacing = 12, Children = { HomeVersion() } };
        if (!Hidden("top-install"))
        {
            overview.Children.Add(new Border { Height = 1, Background = Ink("#E5E9F2") });
            overview.Children.Add(HomeShortcuts());
        }
        return SimpleWelcome(overview);
    }

    Control HomeShortcuts()
    {
        var group = new Grid { ColumnDefinitions = new("*,*,*,*") };
        void Link(string id,string icon,string label)
        {
            var stack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center,
                Children = { D.Icon("Blocks/" + icon,26),D.Caption(label) } };
            var button = D.Surface(stack,() => OpenPage(id));
            button.Name = "HomeGo_" + id;
            button.Height = 62;
            HomeTip(button,label);
            Grid.SetColumn(button,group.Children.Count);
            group.Children.Add(button);
        }
        Link("install","Grass",T("下载游戏","Install","下載遊戲"));
        Link("browse","Anvil",T("下载 Mod","Find mods","下載 Mod"));
        Link("pack","CommandBlock",T("整合包","Modpacks","整合包"));
        Link("world","GrassPath",T("世界","Worlds","世界"));
        return group;
    }

    Control HomeVersion()
    {
        var client = clients.Selected();
        var id = S.Version;
        var choose = T("选择版本","Select version","選擇版本");
        var current = client?.Name ?? (id.Length == 0 ? T("还没有选择版本","No version selected","還沒選擇版本") :
            DisplayName(id,ctx.For(id)));
        string icon = client?.Kind switch { "lunar" => "Lunar", "horizon" => "Horizon", _ => "Grass" };
        string description = choose;
        if (client == null && id.Length > 0 && Game.IsInstalled(id))
        {
            try
            {
                var info = ctx.Describe(id);
                icon = JavaIconName(id);
                description = string.Join(" · ", new[] { info.Loader,info.Minecraft }.Where(x => x.Length != 0));
            }
            catch (Exception) { /* Keep the version picker available for incomplete installations. */ }
        }
        var pick = Click(choose,() => OpenPage("instances"));
        return D.Line("36,10,*,8,Auto", VersionIcon(icon,32),new Border(),
            Words(D.Caption(current,14),D.Caption(description == choose ? "" : description,12,true)),new Border(),pick);
    }

    Control HomeFriends()
    {
        var panel = new StackPanel { Spacing = 3 };
        void OpenNetwork()
        {
            if (FriendsWindow is not { } window) { OpenPage("friends"); return; }
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }
        void Update()
        {
            panel.Children.Clear();
            var online = Friends.Profile?.Contacts
                .Where(x => Friends.Chats.GetValueOrDefault(x.Code.Pin)?.Online == true)
                .OrderByDescending(x => Friends.Chats[x.Code.Pin].Game.Length > 0)
                .ThenByDescending(x => x.Pinned).ToArray() ?? [];
            foreach (var person in online.Take(3))
            {
                var chat = Friends.Chats[person.Code.Pin];
                var label = D.Caption(Friends.NameOf(person.Code),13.5);
                var status = D.Caption(StatusOf(chat),12);
                status.Foreground = label.Foreground = PresenceBrush(true,chat.Game);
                var row = D.Surface(D.Line("36,*,Auto",FriendHead(person.Code,26),label,status),OpenNetwork);
                row.Height = 35;
                panel.Children.Add(row);
            }
            var summary = RadminUnavailableSummary ?? (!Friends.Configured ? T("创建或加入群组，和好友一起玩","Create or join a group to play together","建立或加入群組，和好友一起玩") :
                !Friends.Online ? T("等待小蓝盾连接","Waiting for Radmin LAN","等待小藍盾連線") :
                T($"{online.Length} 位好友在线",$"{online.Length} online",$"{online.Length} 位好友在線"));
            panel.Children.Add(D.Line("*,Auto",D.Caption(summary,13,true),
                Click(T("查看好友","Friends","查看好友"),OpenNetwork)));
        }
        panel.AttachedToVisualTree += (_,_) => { Friends.Changed += Update; Update(); };
        panel.DetachedFromVisualTree += (_,_) => Friends.Changed -= Update;
        return panel;
    }
}
