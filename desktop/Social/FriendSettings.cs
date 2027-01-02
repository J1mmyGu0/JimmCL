using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    static TextBlock FriendHelp(string value)
    {
        var label = Text(value);
        label.Foreground = D.Grey;
        return label;
    }

    static ScrollViewer FriendForm(params Control[] content) => new()
    {
        Content = new Border { Padding = new Thickness(19,15,19,20), Child = Column(content) }
    };

    Control FriendSettings() => FriendSurface(FriendBar(SettingsTitle),ConfigureProfile(Friends.Profile,!Friends.Online && !Friends.Paused));

    Control ConfigureProfile(SocialProfile? saved,bool connectionFirst = false,bool guided = false)
    {
        int face = saved?.Face ?? 0;
        var field = Field(saved?.Name ?? DefaultFriendName,T("昵称","Nickname","暱稱"));
        field.Name = "FriendNickname";
        field.MaxLength = 24;
        var share = Check(T("向成员显示游戏版本","Share game version with members","向成員顯示遊戲版本"),saved?.ShareGame ?? true);
        var follow = Check(T("自动使用正版头像","Use my Minecraft skin","自動使用正版頭像"),saved?.FollowProfile ?? false);
        follow.Name = "FollowProfile";
        var accountHint = FriendHelp(T("会向成员共享 Java 用户名，用于查询正版头像。",
            "Shares your Java username with members to look up your avatar.",
            "會向成員分享 Java 使用者名稱，以便查詢正版頭像。"));
        accountHint.IsVisible = follow.IsChecked == true;
        if (guided)
        {
            face = setupFace ?? face;
            field.Text = setupName ?? field.Text;
            field.MinWidth = 0;
            share.IsChecked = setupShare ?? share.IsChecked;
            follow.IsChecked = setupFollow ?? follow.IsChecked;
            accountHint.IsVisible = follow.IsChecked == true;
            field.TextChanging += (_,_) => { setupName = field.Text; FriendError(); };
            share.IsCheckedChanged += (_,_) => setupShare = share.IsChecked;
            follow.IsCheckedChanged += (_,_) => setupFollow = follow.IsChecked;
        }
        var join = new ComboBox
        {
            Name = "FriendsJoinPolicy",
            ItemsSource = new[] { T("不允许加入","Closed","不允許加入"),T("请求后加入","Ask first","請求後加入"),
                T("成员可直接加入","Members can join","成員可直接加入") },
            SelectedIndex = (int)(saved?.Join ?? FriendJoin.Closed)
        };
        join.IsEnabled = share.IsChecked == true;
        share.IsCheckedChanged += (_,_) => join.IsEnabled = share.IsChecked == true;
        var faces = new WrapPanel();
        void RefreshAvatarChoice()
        {
            for (var i = 0; i < faces.Children.Count; i++)
            {
                var border = (Border)((Button)faces.Children[i]).Content!;
                border.BorderBrush = follow.IsChecked != true && i == face ? Blue : Brushes.Transparent;
            }
        }
        for (int i = 0; i < FriendFaces.Length; i++)
        {
            int next = i;
            var slot = new Border { BorderThickness = new Thickness(2), Padding = new Thickness(2), CornerRadius = new(3), Child = Face(i,24) };
            var choice = D.Surface(slot,() =>
            {
                face = next;
                if (guided) setupFace = face;
                follow.IsChecked = false;
                RefreshAvatarChoice();
            });
            choice.Name = "FriendPresetAvatar" + i;
            choice.Margin = new Thickness(0,0,3,3);
            choice.HorizontalAlignment = HorizontalAlignment.Left;
            ToolTip.SetTip(choice,FriendFaces[i]);
            faces.Children.Add(choice);
        }
        follow.IsCheckedChanged += (_,_) =>
        {
            accountHint.IsVisible = follow.IsChecked == true;
            RefreshAvatarChoice();
        };
        RefreshAvatarChoice();
        bool naming = guided && guideOwner && saved?.Network == null;
        var group = GroupField("NewGroupName",setupGroup ?? "");
        string title = saved?.Network == null ? T("启用网络","Enable network","啟用網路") : T("保存","Save","儲存");
        var save = ActionButton(title,async () =>
        {
            var nick = field.Text?.Trim();
            if (!FriendCode.ValidName(nick))
            {
                FriendError(T("昵称限 1–24 个字母、汉字、数字或 . - _","Use 1–24 letters, digits, periods, hyphens or underscores.",
                    "暱稱限 1–24 個字母、漢字、數字或 . - _"));
                return;
            }
            if (guided)
            {
                if (Friends.Busy || disposed) return;
                var groupName = naming ? group.Text?.Trim() : null;
                if (naming && !NetworkInfo.ValidName(groupName)) { FriendError(GroupNameHelp); return; }
                if (saved == null)
                    await StartFriends(nick!,face,share.IsChecked == true,followProfile:follow.IsChecked == true,stayHere:true,groupName:groupName);
                else if (!StoreFriendChange(() => Friends.UpdateProfile(nick!,face,share.IsChecked == true,follow.IsChecked == true,groupName:groupName)))
                    return;
                if (!disposed && Friends.Configured && friendScreen == FriendScreen.Guide && guideStep == GuideStep.Profile)
                {
                    setupName = setupGroup = null;
                    setupFace = null;
                    setupShare = setupFollow = null;
                    GoToStep(GuideStep.Connect);
                }
                return;
            }
            if (saved == null)
                await StartFriends(nick!,face,share.IsChecked == true,followProfile:follow.IsChecked == true,join:(FriendJoin)join.SelectedIndex);
            else if (StoreFriendChange(() => Friends.UpdateProfile(nick!,face,share.IsChecked == true,follow.IsChecked == true,
                join:(FriendJoin)join.SelectedIndex)))
            {
                bool renamed = saved.Name != nick;
                bool avatarChanged = saved.Face != face || saved.FollowProfile != (follow.IsChecked == true);
                FriendsBack();
                if (renamed || avatarChanged)
                {
                    string summary = renamed && avatarChanged
                        ? T("昵称和头像已更新","Nickname and avatar updated","暱稱和頭像已更新")
                        : renamed ? T("昵称已更新","Nickname updated","暱稱已更新")
                        : T("头像已更新","Avatar updated","頭像已更新");
                    _ = ShowFriendToast(null,summary);
                }
            }
        },true);
        save.Name = "SaveFriendsProfile";
        SubmitWithEnter(field,save);
        if (naming)
        {
            save.IsEnabled = !string.IsNullOrWhiteSpace(group.Text);
            group.TextChanging += (_,_) =>
            {
                setupGroup = group.Text;
                save.IsEnabled = !string.IsNullOrWhiteSpace(group.Text);
                FriendError();
            };
            SubmitWithEnter(group,save);
        }
        var pause = Click(T("本次下线","Go offline for now","本次下線"),() =>
        {
            Friends.Pause();
            FriendsBack();
        });
        var titleText = saved == null ? T("设置个人资料","Set up your profile","設定個人資料") : T("我的资料","My profile","我的資料");
        var identity = D.Line("Auto,*",Text(T("昵称　","Name   ","暱稱　")),field);
        if (guided)
        {
            var personal = SocialCard(T("群里的人会这样看到你","Your group profile","群裡的人會這樣看到你"),
                identity,faces,follow,accountHint,share);
            var groupRow = D.Line("Auto,*",Text(T("群组名称　","Group name   ","群組名稱　"),17),group);
            groupRow.IsVisible = naming;
            var info = FriendHelp(T("个人资料只需设置一次。以后打开 JimmCL 会自动上线。",
                "Set up your profile once. JimmCL will reconnect on startup.",
                "個人資料只需設定一次。以後開啟 JimmCL 會自動上線。"));
            var privacy = FriendHelp(T("直连时对方可能看到你的公网 IP，请只邀请信任的人。",
                "Direct connections may reveal your public IP. Only invite people you trust.",
                "直連時對方可能看到你的公網 IP，請只邀請信任的人。"));
            privacy.FontSize = 12;
            return GuideFooter(FriendForm(groupRow,personal,Words(info,privacy)),D.Line("*,Auto",GuideLink(T("上一步","Back","上一步"),GuideBack),save));
        }
        var buttons = saved != null && Friends.Configured ? Row(save,pause) : Row(save);
        var profile = SocialCard(titleText,identity,faces,follow,accountHint);
        var play = SocialCard(T("游戏与加入","Game and joining","遊戲與加入"),share,join,
            FriendHelp(T("双方需连上同一个小蓝盾网络。房主允许加入并在游戏中选择「对局域网开放」后，成员列表会自动显示加入按钮。",
                "Connect to the same Radmin LAN network. Once the host allows joining and selects Open to LAN in Minecraft, a join button appears next to their name.",
                "雙方需連上同一個小藍盾網路。房主允許加入並在遊戲中選擇「開放至區域網路」後，成員名單會自動顯示加入按鈕。")));
        var desktop = Check(T("桌面通知","Desktop notifications","桌面通知"),S.DesktopFriendNotifications);
        desktop.Name = "DesktopFriendNotifications";
        desktop.IsCheckedChanged += (_,_) =>
        {
            S.DesktopFriendNotifications = desktop.IsChecked == true;
            if (!S.DesktopFriendNotifications) DismissDesktopFriendNotices();
            ctx.Save();
        };
        var notices = SocialCard(T("好友动态与消息","Friend activity and messages","好友動態與訊息"),desktop,
            FriendHelp(T("在桌面右下角显示好友动态和消息预览。关闭后仅在启动器内提示。",
                "Show activity and message previews at the bottom right of your desktop. Turn off to keep alerts inside JimmCL.",
                "在桌面右下角顯示好友動態和訊息預覽。關閉後僅在啟動器內提示。")));
        var connection = RadminConnectionCard(saved?.Network == null);
        var scroll = saved?.Network == null || connectionFirst
            ? FriendForm(connection,profile,play,notices) : FriendForm(profile,play,notices,connection);
        var footer = new Border
        {
            Name = "SocialFooter", Background = SocialFooterBrush, BorderBrush = Ink("#E5E9F2"),
            BorderThickness = new Thickness(0,1,0,0), Padding = new Thickness(19,9,19,6), Child = buttons
        };
        return VerticalRows("*,Auto",scroll,footer);
    }

    Control RadminConnectionCard(bool firstUse,bool? hosting = null,Action<bool>? ready = null)
    {
        var platform = RadminPlatform.Current;
        if (!platform.Supported)
        {
            var notice = FriendHelp(platform.Unavailable(ctx));
            notice.Name = "RadminStatus";
            var unavailable = SocialCard("Radmin LAN",notice);
            unavailable.Name = "RadminConnection";
            return unavailable;
        }
        bool wizard = hosting.HasValue;
        bool installing = false;
        bool? lastDetection = null;
        int checkVersion = 0;
        CancellationTokenSource? watcher = null;
        var status = FriendHelp(T("正在检测 Radmin LAN…","Checking for Radmin LAN…","正在偵測 Radmin LAN…"));
        status.Name = "RadminStatus";
        var welcome = Text(T("请先在 Radmin LAN 创建或加入同一个私有网络。",
            "Create or join the same private network in Radmin LAN first.",
            "請先在 Radmin LAN 建立或加入同一個私人網路。"));
        welcome.IsVisible = !wizard && firstUse;
        var privacy = FriendHelp(T("成员可见你的虚拟地址。直连时，无法保证隐藏公网 IP。",
            "Members can see your virtual address. Direct connections may reveal your public IP.",
            "成員可見你的虛擬位址。直連時，無法保證隱藏公網 IP。"));
        privacy.IsVisible = !wizard;
        var setupMessage = T("正在准备安装，请按安装向导完成设置。",
            "Preparing setup. Follow the installer to finish.","正在準備安裝，請依安裝精靈完成設定。");
        var install = ActionButton(T("下载安装","Download and install","下載安裝"),async () =>
        {
            installing = true;
            status.Text = setupMessage;
            try
            {
                if (!await RadminClient.InstallAsync(closing.Token) && !disposed)
                    FriendHint(T("尚未完成安装，可以前往官网下载。","Setup did not finish. Download from the official site.",
                        "尚未完成安裝，可以前往官網下載。"),HintKind.Red);
            }
            finally
            {
                installing = false;
                status.Text = T("正在检测 Radmin LAN…","Checking for Radmin LAN…","正在偵測 Radmin LAN…");
            }
        },true);
        install.Name = "RadminInstall";
        var open = ActionButton(T("打开 Radmin LAN","Open Radmin LAN","開啟 Radmin LAN"),async () =>
        {
            if (!await RadminClient.OpenAsync(closing.Token) && !disposed)
                FriendHint(T("无法打开 Radmin LAN，请检查安装。","Could not open Radmin LAN. Check the installation.",
                    "無法開啟 Radmin LAN，請檢查安裝。"),HintKind.Red);
        });
        open.Name = "RadminOpen";
        var terms = Click(T("服务条款","Terms","服務條款"),() => ctx.Open(RadminClient.TermsPage));
        terms.Name = "RadminTerms";
        terms.Classes.Add("link");
        var website = Click(T("官网","Official site","官網"),() => ctx.Open(RadminClient.DownloadPage));
        website.Name = "RadminDownloadPage";
        website.Classes.Add("link");
        var actions = new WrapPanel { ItemSpacing = 14, LineSpacing = 6, Children = { install,open,terms,website } };
        var recheck = ActionButton(T("重新检测","Check again","重新偵測"),CheckAdapter);
        recheck.Name = "RadminRecheck";
        recheck.Classes.Add("link");
        var heading = D.Line("*,Auto",Text($"Radmin LAN · {platform.Label}",17),recheck);
        install.IsVisible = open.IsVisible = terms.IsVisible = website.IsVisible = false;
        var card = new Border
        {
            Name = "RadminConnection", Background = SocialPanelBrush, CornerRadius = new(Math.Min(16,SocialRadius)),
            Padding = new Thickness(13,10), MinHeight = wizard ? 100 : 0,
            Child = new StackPanel { Spacing = 7, Children = { heading,welcome,status,privacy,actions } }
        };

        async Task CheckAdapter()
        {
            if (watcher is not { IsCancellationRequested:false } || disposed) return;
            int version = ++checkVersion;
            var (installed,detected) = await Task.Run(() =>
                (RadminClient.IsInstalled,RadminNetwork.Current() != null));
            if (version != checkVersion || disposed) return;

            install.IsVisible = terms.IsVisible = !installed && !detected;
            open.IsVisible = installed;
            website.IsVisible = !detected;
            actions.IsVisible = installed || !detected;
            status.Foreground = detected ? Ink("#18764C") : D.Grey;
            if (detected)
                status.Text = T("已检测到 Radmin LAN 网卡，无需重复安装。",
                    "Radmin LAN adapter detected. No reinstall needed.","已偵測到 Radmin LAN 網路卡，無需重複安裝。");
            else if (installing)
                status.Text = setupMessage;
            else if (installed)
                status.Text = T("网卡尚未就绪。打开客户端，点击电源按钮开启连接。",
                    "Adapter unavailable. Open the client and turn on the connection.",
                    "網路卡尚未就緒。開啟用戶端，按電源按鈕啟用連線。");
            else
                status.Text = T("请先安装 Radmin LAN。下载即表示同意服务条款。",
                    "Install Radmin LAN. By downloading, you agree to its terms.",
                    "請先安裝 Radmin LAN。下載即表示同意服務條款。");
            if (lastDetection == detected) return;
            lastDetection = detected;
            ready?.Invoke(detected);
        }

        card.AttachedToVisualTree += async (_,_) =>
        {
            using var scope = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            watcher = scope;
            lastDetection = null;
            try
            {
                while (!scope.IsCancellationRequested)
                {
                    await CheckAdapter();
                    await Task.Delay(TimeSpan.FromSeconds(3),scope.Token);
                }
            }
            catch (OperationCanceledException) when (scope.IsCancellationRequested) { }
            finally { if (watcher == scope) watcher = null; }
        };
        card.DetachedFromVisualTree += (_,_) =>
        {
            watcher?.Cancel();
            checkVersion++;
        };
        return card;
    }

    Control SocialCard(string title,params Control[] content) => new Border
    {
        Name = "SocialInnerCard", Background = SocialPanelBrush,
        CornerRadius = new CornerRadius(Math.Min(16,SocialRadius)), Padding = new Thickness(13,10),
        Child = Column([Text(title,17), ..content])
    };

    Control ManageFriend(Contact friend)
    {
        var code = friend.Code;
        var pin = Click(PinTitle(friend),() =>
        {
            if (StoreFriendChange(() => Friends.SetPinned(code.Pin,!friend.Pinned))) FriendsBack();
        });
        return FriendSurface(FriendBar(ManageTitle),FriendForm(
            D.Line("56,*",FriendHead(code,40),D.Caption(Friends.NameOf(code),16)),
            Text(T("成员指纹","Member fingerprint","成員指紋"),17),Text(code.CheckDigits),Row(pin)));
    }
}
