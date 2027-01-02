using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    string? RadminUnavailableSummary
    {
        get
        {
            var platform = RadminPlatform.Current;
            return platform.Supported ? null : T($"小蓝盾不支持 {platform.Label}",
                $"Radmin LAN unavailable on {platform.Label}",$"小藍盾不支援 {platform.Label}");
        }
    }

    string ConnectionSummary()
    {
        if (RadminUnavailableSummary is { } unavailable) return unavailable;
        switch (Friends.ConnectionState)
        {
            case FriendConnectionState.Paused: return T("本次已下线","Offline for now","本次已下線");
            case FriendConnectionState.Loading: return T("正在读取网络…","Loading networks…","正在讀取網路…");
            case FriendConnectionState.Connecting: return T("正在连接 Radmin LAN…","Connecting to Radmin LAN…","正在連線至 Radmin LAN…");
            case FriendConnectionState.Disabled: return T("网络未启用","Networks not enabled","網路未啟用");
            case FriendConnectionState.Disconnected: return T("连接已断开","Disconnected","連線已中斷");
        }
        int connected = Friends.Chats.Values.Count(c => c.Online);
        int peers = Friends.Chats.Count;
        if (peers == 0) return T("本机就绪 · 等待成员","Ready · Waiting for members","本機就緒 · 等待成員");
        return T($"已连上 {connected} / {peers} 位成员",$"Connected to {connected} of {peers}",$"已連上 {connected} / {peers} 位成員");
    }

    Control ExplainNetworks()
    {
        var subtitle = Text(T("小蓝盾管连接，JimmCL 管群组","Radmin LAN connects PCs. JimmCL connects group members.",
            "小藍盾管連線，JimmCL 管群組"),17);
        subtitle.FontSize = 16;
        var names = FriendHelp(T("先在小蓝盾（Radmin LAN）里用网络名和密码连接电脑，再用邀请码加入同一个 JimmCL 群组。点成员名字即可私聊，其他成员看不到你们的消息。",
            "Connect your computers using the network name and password in Radmin LAN. Join the same JimmCL group with an invite. Select a member to start a private chat. Other members can’t read it.",
            "先在小藍盾（Radmin LAN）裡用網路名稱和密碼連線，再用邀請碼加入同一個 JimmCL 群組。點成員名稱即可私聊，其他成員看不到你們的訊息。"));
        var binding = Text(T("JimmCL 使用小蓝盾的虚拟网卡，不绑定某个网络名。切换群组不会让你退出或加入任何小蓝盾网络。",
            "JimmCL uses the Radmin LAN adapter without binding to one network name. Changing groups doesn’t change your LANs.",
            "JimmCL 使用小藍盾的虛擬網路卡，不綁定某個網路名稱。切換群組不會讓你退出或加入任何小藍盾網路。"));
        var details = FriendHelp("");
        details.Name = "NetworkSummary";
        refreshFriends = () =>
        {
            details.Text = Friends.ActiveNetwork is { } group
                ? T($"当前群组 · {group.Name}　{ConnectionSummary()}",$"Current group · {group.Name} · {ConnectionSummary()}",
                    $"目前群組 · {group.Name}　{ConnectionSummary()}")
                : T("还没有启用群组。","Groups are not enabled yet.","尚未啟用群組。");
        };
        var message = Text("");
        message.Name = "ExampleResult";
        var example = new Border();
        bool shared = false;
        var toggle = new Button();
        toggle.Click += (_,_) => { shared = !shared; Draw(); };
        toggle.Classes.Add("link");
        toggle.MinHeight = 24;

        Control Person(int face,string name,string network)
        {
            var tag = D.Caption(network,12);
            tag.Foreground = Blue;
            var user = D.Caption(name,13);
            var block = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (Control item in new Control[] { Face(face,26),user,tag })
            {
                item.HorizontalAlignment = HorizontalAlignment.Center;
                block.Children.Add(item);
            }
            return block;
        }
        void Draw()
        {
            Border Link(string label)
            {
                var tag = D.Caption(label,12);
                tag.HorizontalAlignment = HorizontalAlignment.Center;
                tag.Foreground = Blue;
                return new Border { VerticalAlignment = VerticalAlignment.Center, Child = tag };
            }
            example.Child = D.Line("*,Auto,*,Auto,*",
                Person(1,T("小明","Alex","小明"),"A"),Link("← A →"),
                Person(0,T("你","You","你"),"A + B"),Link(shared ? "← A →" : "← B →"),
                Person(4,T("小红","Kai","小紅"),shared ? "A + B" : "B"));
            message.Text = shared
                ? T("现在三个人都加入了 A。电脑能互通时，小明和小红就能直接私聊了。",
                    "All three now share A. If their computers can reach each other, Alex and Kai can chat privately.",
                    "現在三人都加入了 A。電腦能互通時，小明和小紅就能直接私聊了。")
                : T("你在 A 和 B，可以分别联系两人。小明和小红没有共同网络，可能收不到彼此的消息。你的电脑不会替他们转发。",
                    "You share A with Alex and B with Kai. They may not reach each other. Your PC doesn’t forward their messages.",
                    "你在 A 和 B，可以分別聯絡兩人。小明和小紅沒有共同網路，可能收不到彼此的訊息。你的電腦不會替他們轉送。");
            toggle.Content = shared ? T("看原来的例子","Reset example","看原來的例子")
                : T("让小红也加入 A","What if Kai also joins A?","讓小紅也加入 A");
        }
        Draw();
        var diagram = SocialCard(T("举个例子 · 三人都在「星蓝小队」","Example · Three people in the same group","舉個例子 · 三人都在「星藍小隊」"),
            example,message,toggle);
        var troubleshooting = SocialCard(T("为什么对方收不到私聊消息？","Why aren’t my messages getting through?","為什麼對方收不到私聊訊息？"),
            Text(T("请确认双方都在线，在小蓝盾里加入了同一个私有网络，并在 JimmCL 里选中了同一个群组。",
                "Make sure you’re both online, connected to the same private Radmin LAN network and using the same JimmCL group.",
                "請確認雙方都在線上，在小藍盾裡加入了同一個私人網路，並在 JimmCL 裡選取了同一個群組。")),
            FriendHelp(T("群组可以重名。请用同一位群主的邀请加入。",
                "Groups can have the same name. Use an invite from the same owner.",
                "群組可以同名。請使用同一位群主的邀請加入。")));
        var back = Click(T("我明白了","Got it","我明白了"),FriendsBack);
        back.Classes.Add("primary");
        return FriendSurface(FriendBar(T("连接说明","How it works","連線說明")),
            GuideFooter(FriendForm(subtitle,names,binding,diagram,troubleshooting),D.Line("*,Auto",details,back)));
    }
}
