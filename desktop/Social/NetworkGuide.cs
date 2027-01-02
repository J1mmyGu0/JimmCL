using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    enum GuideStep { Choose, Profile, Connect, Finish }
    GuideStep guideStep;
    FriendScreen explanationReturn;
    bool guideOwner, quickJoin;
    string? setupName, setupGroup;
    int? setupFace;
    bool? setupShare, setupFollow;

    string GuideTitle => T("新手引导","Getting started","新手引導");

    void GoToStep(GuideStep step)
    {
        guideStep = step;
        ShowFriends(FriendScreen.Guide);
    }

    void GuideBack()
    {
        if (Friends.Busy) return;
        if (guideStep == GuideStep.Choose || quickJoin && guideStep == GuideStep.Finish)
            ShowFriends(FriendScreen.List);
        else if (guideStep == GuideStep.Finish) GoToStep(GuideStep.Connect);
        else if (guideStep == GuideStep.Connect && quickJoin) GoToStep(GuideStep.Finish);
        else GoToStep(GuideStep.Choose);
    }

    void ShowConnectionHelp(bool hosting)
    {
        quickJoin = friendScreen == FriendScreen.Networks || quickJoin && friendScreen == FriendScreen.Guide;
        guideOwner = hosting;
        GoToStep(GuideStep.Connect);
    }

    Button GuideLink(string title,Action action)
    {
        var button = Click(title,action);
        button.Classes.Add("link");
        button.MinHeight = 23;
        return button;
    }

    Button ExplanationLink() => GuideLink(T("网络和群组有什么区别？","How do networks and groups work?","網路和群組有什麼區別？"),OpenExplanation);

    void OpenExplanation()
    {
        explanationReturn = friendScreen;
        ShowFriends(FriendScreen.Explanation);
    }

    Control GuideChoice(string title,string description,bool hosting)
    {
        var icon = new PathIcon
        {
            Width = 23, Height = 23, Foreground = Blue,
            Data = Geometry.Parse(hosting
                ? "M11 3H13V11H21V13H13V21H11V13H3V11H11Z"
                : "M2 4H22V20H2Z M4 8V18H20V8L12 14Z M5 6L12 11.4L19 6Z")
        };
        var tile = new Border { Width = 42, Height = 42, CornerRadius = new(8), Child = icon,
            Background = Ink("#E7EDFF"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var heading = Text(title,17);
        heading.FontSize = 15;
        var sub = FriendHelp(description);
        sub.FontSize = 12;
        var content = Words(heading,sub);
        content.Spacing = 4;
        var arrow = new PathIcon { Width = 8, Height = 14, Foreground = Blue,
            Data = Geometry.Parse("M1 0L8 7L1 14L0 12.5L5.5 7L0 1.5Z") };
        var layout = D.Line("56,*,24",tile,content,arrow);
        layout.Margin = new Thickness(15,13,12,13);
        var choice = D.Surface(layout,() =>
        {
            ClearNetworkInviteDraft();
            guideOwner = hosting;
            quickJoin = false;
            bool ready = Friends.ActiveNetwork != null || !hosting && Friends.Profile?.AwaitingInvite == true;
            GoToStep(ready ? GuideStep.Connect : GuideStep.Profile);
        });
        AutomationProperties.SetName(choice,title);
        choice.CornerRadius = new(Math.Min(16,SocialRadius));
        return new Border { Name = "SocialGuideChoice", Background = SocialPanelBrush,
            CornerRadius = new(Math.Min(16,SocialRadius)), Child = choice };
    }

    Control ChooseGuide()
    {
        if (!RadminPlatform.Current.Supported) return FriendForm(RadminConnectionCard(true),ExplanationLink());
        var title = Text(T("你想怎么开始？","How would you like to start?","想怎麼開始？"),17);
        title.FontSize = 18;
        var lead = FriendHelp(T("小蓝盾（Radmin LAN）让电脑互相连通。加入同一个 JimmCL 群组后，点成员名字就能私聊或联机。",
            "Radmin LAN connects your computers. Join the same JimmCL group and select a member to chat privately or play together.",
            "小藍盾（Radmin LAN）讓電腦互相連通。加入同一個 JimmCL 群組後，點成員名稱就能私聊或連線遊玩。"));
        var intro = Column(title,lead);
        intro.Spacing = 5;
        intro.Margin = new Thickness(0,4,0,6);
        var host = GuideChoice(T("我要邀请朋友","Invite friends","我要邀請朋友"),Friends.ActiveNetwork == null
            ? T("给群起个名字，连好网络，再邀请朋友。","Name a group, connect and invite friends.","幫群組取名，連上網路，再邀請朋友。")
            : T("检查连接，邀请朋友加入当前群组。","Check your connection and invite friends to this group.","檢查連線，邀請朋友加入目前的群組。"),true);
        var guest = GuideChoice(T("我有邀请码","I have an invite","我有邀請碼"),
            T("朋友发来了网络名、密码或群邀请码。","Use the network details or group invite a friend sent you.","朋友傳來了網路名稱、密碼或群邀請碼。"),false);
        var link = ExplanationLink();
        link.HorizontalAlignment = HorizontalAlignment.Center;
        link.Margin = new Thickness(0,7,0,0);
        return FriendForm(intro,host,guest,link);
    }

    Control Steps(int active)
    {
        var labels = new[] { guideOwner ? T("群名和资料","Group & profile","群名和資料") : T("个人资料","Profile","個人資料"), T("连接电脑","Connect","連接電腦"),
            guideOwner ? T("邀请朋友","Invite","邀請朋友") : T("加入群组","Join","加入群組") };
        Control Label(int index)
        {
            var number = D.Caption(index < active ? "✓" : (index+1).ToString(),12);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.Foreground = index <= active ? Brushes.White : D.Grey;
            var dot = new Border { Background = index <= active ? Blue : Ink("#EDF0F6"), Child = number,
                Width = 21, Height = 21, CornerRadius = new(12) };
            var name = D.Caption(labels[index],12);
            name.Foreground = index <= active ? Blue : D.Grey;
            if (index == active) name.FontWeight = FontWeight.SemiBold;
            return Line(5,dot,name);
        }
        Border Rule(int n) => new() { Margin = new Thickness(7,0), Height = 1, Background = n < active ? Blue : Ink("#DBE1F2") };
        var steps = D.Line("Auto,*,Auto,*,Auto",Label(0),Rule(0),Label(1),Rule(1),Label(2));
        steps.Margin = new Thickness(19,16,19,0);
        return steps;
    }

    Control SetupGuide()
    {
        if (guideStep == GuideStep.Choose || !RadminPlatform.Current.Supported)
            return FriendSurface(FriendBar(GuideTitle),ChooseGuide());
        var title = guideOwner ? T("邀请朋友","Invite friends","邀請朋友") : T("加入群组","Join a group","加入群組");
        if (guideStep == GuideStep.Finish && Friends.ActiveNetwork == null && (guideOwner || Friends.Profile?.AwaitingInvite != true))
            guideStep = GuideStep.Profile;
        var content = guideStep switch
        {
            GuideStep.Profile => ConfigureProfile(Friends.Profile,guided:true),
            GuideStep.Connect => GuideConnect(),
            _ => guideOwner ? ShareWithFriends() : GuideJoin()
        };
        if (!quickJoin)
            content = VerticalRows("Auto,*",Steps((int)guideStep-1),content);
        return FriendSurface(FriendBar(title),content);
    }

    Control GuideFooter(Control body,Control actions)
    {
        var footer = new Border
        {
            Name = "SocialFooter", Background = SocialFooterBrush, BorderBrush = Ink("#E5E9F2"), BorderThickness = new Thickness(0,1,0,0),
            Padding = new Thickness(19,10), Child = actions
        };
        return VerticalRows("*,Auto",body,footer);
    }

    Control GuideConnect()
    {
        bool host = guideOwner, adapter = false;
        var next = Click(host ? T("已创建网络，下一步","Network created","已建立網路，下一步")
            : T("已加入网络，下一步","Network joined","已加入網路，下一步"),() => GoToStep(GuideStep.Finish));
        next.Classes.Add("primary");
        next.IsEnabled = false;
        var later = GuideLink(T("稍后再说","Later","稍後再說"),() => ShowFriends(FriendScreen.List));
        var resume = ActionButton(T("上线","Go online","上線"),async () =>
        {
            await StartFriends("",0,false,stayHere:true);
            if (!disposed && friendScreen == FriendScreen.Guide) refreshFriends?.Invoke();
        },true);
        var hint = FriendHelp("");
        void Refresh()
        {
            resume.IsVisible = Friends.Paused;
            next.IsVisible = !Friends.Paused;
            next.IsEnabled = adapter && Friends.Online;
            hint.IsVisible = adapter && !Friends.Online;
            hint.Text = Friends.Paused ? T("已暂停连接，请先上线。","Go online to continue.","已暫停連線，請先上線。") :
                Friends.Problem.Length > 0 ? Friends.Problem : T("正在连接…","Connecting…","正在連線…");
        }
        refreshFriends = Refresh;
        var card = RadminConnectionCard(false,host,ready => { adapter = ready; Refresh(); });
        var action = host ? T("在小蓝盾里点「创建网络」","In Radmin LAN, select Create network","在小藍盾按「建立網路」")
            : T("在小蓝盾里点「加入网络」","In Radmin LAN, select Join network","在小藍盾按「加入網路」");
        var instruction = host
            ? T("设置网络名和密码，点「创建」，把这两项私发给朋友。已经在同一网络就直接下一步。","Set a network name and password, select Create and share both privately. Already on the same network? Continue below.",
                "設定網路名稱和密碼，按「建立」，把這兩項私下傳給朋友。已在同一網路就直接下一步。")
            : T("输入朋友给的网络名和密码，点「加入」。只有群邀请码？先向朋友要这两项。已在同一网络可直接继续。","Enter the network name and password from your friend and select Join. Ask them for both if you only have a group invite. Already connected? Continue below.",
                "輸入朋友給的網路名稱和密碼，按「加入」。只有群邀請碼？先向朋友要這兩項。已在同一網路可直接繼續。");
        var instructions = SocialCard(action,Text(instruction),FriendHelp(T("JimmCL 看不到你加入的网络名，请在小蓝盾里核对。",
            "Check the name in Radmin LAN. JimmCL cannot see which network you joined.","JimmCL 看不到你加入的網路名稱，請在小藍盾裡核對。")));
        var privacy = FriendHelp(T("只和信任的人组网。直连时，对方可能看到你的公网 IP。",
            "Only connect with people you trust. Direct connections may reveal your public IP.",
            "只和信任的人組網。直連時，對方可能看到你的公網 IP。"));
        privacy.FontSize = 12;
        var actions = Line(8,resume,next);
        return GuideFooter(FriendForm(card,instructions,privacy,hint),D.Line("*,Auto",later,actions));
    }

    Control GuideJoin()
    {
        var intro = FriendHelp(T("加入后就会进入朋友的群，不用先建群。已有的群会保留，点「我的群组」就能切换。",
            "Join directly without creating a group. Use My groups to switch back to any saved group.",
            "加入後就會進入朋友的群組，不必先建立群組。已有的群組會保留，按「我的群組」即可切換。"));
        return FriendForm(JoinNetworkForm(true),intro,ExplanationLink());
    }

    Control ShareWithFriends()
    {
        var current = Friends.ActiveNetwork!;
        var done = Click(T("查看成员","View members","查看成員"),() => ShowFriends(FriendScreen.List));
        if (current.Owner != Friends.Pin)
        {
            var owner = Friends.Profile!.Contacts.Single(c => c.Code.Pin == current.Owner);
            var name = Friends.NameOf(owner.Code);
            return FriendForm(SocialCard(current.Name,
                Text(T($"这个群由 {name} 创建。请让群主发送邀请码，或在「管理群组」里新建自己的群。",
                    $"Ask {name}, the group owner, for an invite or create one in Manage groups.",
                    $"這個群由 {name} 建立。請讓群主傳送邀請碼，或在「管理群組」中建立自己的群組。")),
                Row(Click(ManageGroupsTitle,() => ShowFriends(FriendScreen.Networks)),done)));
        }
        var copy = ActionButton(T("复制邀请码","Copy invite","複製邀請碼"),() => CopyNetworkInvite(),true);
        var check = Click(T("检查连接","Check connection","檢查連線"),() => ShowConnectionHelp(true));
        var count = FriendHelp("");
        var heading = Text(T($"邀请朋友加入「{current.Name}」",$"Invite friends to {current.Name}",$"邀請朋友加入「{current.Name}」"),17);
        heading.FontSize = 17;
        var invite = SocialCard(T("把这两样私发给朋友","Send these privately","把這兩樣私下傳給朋友"),
            Text(T("1.  小蓝盾的网络名和密码，让朋友先加入同一网络。","1.  The Radmin LAN name and password to join your network.",
                "1.  小藍盾的網路名稱和密碼，讓朋友先加入同一網路。")),
            Text(T("2.  JimmCL 群邀请码，让朋友点「我有邀请码」后粘贴。","2.  Your JimmCL invite. Ask them to select I have an invite and paste it.",
                "2.  JimmCL 群邀請碼，讓朋友按「我有邀請碼」後貼上。")),Row(copy,check));
        refreshFriends = () =>
        {
            copy.IsVisible = Friends.Online;
            check.IsVisible = !Friends.Online;
            count.Text = Friends.Online ? ConnectionSummary() : OfflineTitle;
        };
        return FriendForm(heading,invite,
            FriendHelp(T("邀请码 20 分钟内可供多人使用。等朋友加入前，请保持在线并留在这个群。","The same invite works for 20 minutes. Stay online in this group until your friends join.",
                "邀請碼 20 分鐘內可供多人使用。等朋友加入前，請保持在線並留在這個群。")),count,Row(done));
    }
}
