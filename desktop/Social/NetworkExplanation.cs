using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    string ConnectionSummary()
    {
        if (Friends.Paused) return T("本次已下线","Offline for now","本次已下線");
        if (!Friends.Online) return T("等待小蓝盾连接","Waiting for Radmin LAN","等待小藍盾連線");
        int connected = Friends.Chats.Values.Count(c => c.Online);
        int peers = Friends.Chats.Count;
        if (peers == 0) return T("本机就绪 · 等待成员","Ready · Waiting for members","本機就緒 · 等待成員");
        return T($"已连上 {connected} / {peers} 位成员",$"Connected to {connected} of {peers}",$"已連上 {connected} / {peers} 位成員");
    }

    Control ExplainNetworks()
    {
        var subtitle = Text(T("小蓝盾管连接，JimmCL 管群聊","Radmin LAN connects PCs. JimmCL connects group members.",
            "小藍盾管連線，JimmCL 管群聊"),17);
        subtitle.FontSize = 16;
        var names = FriendHelp(T("在小蓝盾（Radmin LAN）里用网络名和密码连接电脑。在 JimmCL 里用邀请码加入群聊。只加小蓝盾网络，别人看不到你的群消息和游戏状态。",
            "Use a network name and password in Radmin LAN, then an invite in JimmCL. Joining a LAN alone won’t let anyone see your messages or status.",
            "在小藍盾（Radmin LAN）裡用網路名稱和密碼連線。在 JimmCL 裡用邀請碼加入群聊。只加小藍盾網路，別人看不到你的群訊息和遊戲狀態。"));
        var binding = Text(T("JimmCL 使用小蓝盾的虚拟网卡，不绑定某个网络名。切换群聊不会让你退出或加入任何小蓝盾网络。",
            "JimmCL uses the Radmin LAN adapter without binding to one network name. Changing groups doesn’t change your LANs.",
            "JimmCL 使用小藍盾的虛擬網路卡，不綁定某個網路名稱。切換群聊不會讓你退出或加入任何小藍盾網路。"));
        var details = FriendHelp("");
        details.Name = "NetworkSummary";
        refreshFriends = () =>
        {
            details.Text = Friends.ActiveNetwork is { } group
                ? T($"当前群聊 · {group.Name}　{ConnectionSummary()}",$"Current group · {group.Name} · {ConnectionSummary()}",
                    $"目前群聊 · {group.Name}　{ConnectionSummary()}")
                : T("还没有启用群聊。","Groups are not enabled yet.","尚未啟用群聊。");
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
                ? T("现在三个人都加入了 A，电脑能互通时，谁发消息另两人都能收到。",
                    "All three now share A. If the PCs can reach each other, everyone can exchange messages.",
                    "現在三人都加入了 A，電腦能互通時，誰傳訊息另外兩人都能收到。")
                : T("你在 A 和 B，可以分别联系两人。小明和小红没有共同网络，可能收不到彼此的消息。你的电脑不会替他们转发。",
                    "You share A with Alex and B with Kai. They may not reach each other. Your PC doesn’t forward their messages.",
                    "你在 A 和 B，可以分別聯絡兩人。小明和小紅沒有共同網路，可能收不到彼此的訊息。你的電腦不會替他們轉送。");
            toggle.Content = shared ? T("看原来的例子","Reset example","看原來的例子")
                : T("让小红也加入 A","What if Kai also joins A?","讓小紅也加入 A");
        }
        Draw();
        var diagram = SocialCard(T("举个例子 · 三人都在「星蓝小队」","Example · Three people in the same group","舉個例子 · 三人都在「星藍小隊」"),
            example,message,toggle);
        var troubleshooting = SocialCard(T("为什么群里有人收不到消息？","Missing messages?","為什麼群裡有人收不到訊息？"),
            Text(T("群消息只发给你当前连上的成员。请大家打开小蓝盾，核对是否加入了同一个私有网络。再回到 JimmCL，确认都选中了同一个群聊。",
                "Messages go only to connected members. Check that everyone shares a private Radmin LAN network and has selected the same JimmCL group.",
                "群訊息只傳給你目前連上的成員。請大家在小藍盾核對是否加入同一個私人網路，再確認都選了同一個 JimmCL 群聊。")),
            FriendHelp(T("可以建多个群，只有当前群会收发消息。同名的群也可能是两个群，请用同一位群主的邀请加入。",
                "You can have multiple groups. Only the selected group exchanges messages. Names can repeat, so use the same owner’s invite.",
                "可以建立多個群聊，只有目前選取的群聊會收發訊息。同名也可能是不同群聊，請使用同一位群主的邀請。")));
        var back = Click(T("我明白了","Got it","我明白了"),FriendsBack);
        back.Classes.Add("primary");
        return FriendSurface(FriendBar(T("连接说明","How it works","連線說明")),
            GuideFooter(FriendForm(subtitle,names,binding,diagram,troubleshooting),D.Line("*,Auto",details,back)));
    }
}
