using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Skins;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    static readonly string[] FriendFaces = ["Steve","Alex","Ari","Efe","Kai","Makena","Noor","Sunny","Zuri"];
    string ManageGroupsTitle => T("管理群组","Manage groups","管理群組");
    string SettingsTitle => T("网络设置","Network settings","網路設定");
    string OnlineTitle => T("在线","Online","線上");
    string OfflineTitle => T("离线","Offline","離線");
    string DefaultFriendName => FriendCode.ValidName(ctx.Account.Name) ? ctx.Account.Name : "Player";
    string StatusOf(Conversation chat) => !chat.Online ? OfflineTitle :
        chat.Game == "" ? OnlineTitle : T("正在玩 ","Playing ","正在玩 ") + chat.Game;

    // Keep the same semantic colors on white and on the two blue title gradients.
    IBrush PresenceBrush(bool online,string game,bool onBlue = false)
    {
        if (!online) return onBlue ? Ink("#DFE3EC") : D.Grey;
        if (game.Length > 0) return onBlue ? Ink("#A0FFBB") : Ink("#18764C");
        return onBlue ? Ink("#A6E2FF") : Blue;
    }

    Control Face(int index,int size)
    {
        var key = "social-" + FriendFaces[index];
        if (!icons.TryGetValue(key,out var source))
        {
            var path = Path.Combine(AppContext.BaseDirectory,"Images","Skins",FriendFaces[index]+".png");
            try { icons[key] = source = new Bitmap(path); }
            catch (Exception) { return new Grid { Width = size, Height = size, Children = { Glyph("BtnSkin",size*.7) } }; }
        }
        var unit = source.PixelSize.Width / 8;
        var image = new Image { Width = size, Height = size, Source = new CroppedBitmap(source,new(unit,unit,unit,unit)),
            VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapInterpolationMode(image,BitmapInterpolationMode.None);
        return image;
    }

    // A mounted head follows changes without recreating the message editor.
    Control FriendHead(FriendCode? peer,int size)
    {
        var slot = new Border { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        WriteableBitmap? portrait = null;
        string? last = null;
        int fallback = -1;
        void Refresh()
        {
            var chat = peer == null ? null : Friends.Chats.GetValueOrDefault(peer.Pin);
            string current = peer == null ? Friends.FacePixels : chat?.FacePixels ?? "";
            int face = chat?.FaceOverride ?? peer?.Face ?? Friends.Profile?.Face ?? 0;
            if (last == current && fallback == face) return;
            last = current;
            fallback = face;
            var old = portrait;
            portrait = null;
            if (current.Length == 0) slot.Child = Face(face,size);
            else
            {
                portrait = SkinImage.CreateBitmap(ProfileFace.Decode(current),false);
                var image = new Image { Source = portrait, Width = size, Height = size, Name = "ProfilePortrait" };
                RenderOptions.SetBitmapInterpolationMode(image,BitmapInterpolationMode.None);
                slot.Child = image;
            }
            old?.Dispose();
        }
        slot.AttachedToVisualTree += (_,_) => { Friends.FaceChanged += Refresh; Refresh(); };
        slot.DetachedFromVisualTree += (_,_) =>
        {
            Friends.FaceChanged -= Refresh;
            slot.Child = null;
            portrait?.Dispose();
            portrait = null;
            last = null;
        };
        return slot;
    }

    static TextBlock SnowText(string value,double size = 13)
    {
        var label = D.Caption(value,size);
        label.Foreground = Brushes.White;
        return label;
    }

    static StackPanel Words(Control first,Control second) => new()
    {
        Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { first,second }
    };

    static Grid VerticalRows(string sizes,params Control[] parts)
    {
        var grid = new Grid { RowDefinitions = new(sizes) };
        for (int i = 0; i < parts.Length; i++) { Grid.SetRow(parts[i],i); grid.Children.Add(parts[i]); }
        return grid;
    }

    Control FriendList()
    {
        var name = SnowText("",17);
        name.FontWeight = FontWeight.SemiBold;
        var state = SnowText("");
        var avatar = FriendHead(null,44);
        avatar.Margin = new Thickness(0,0,13,0);
        var settings = ChromeButton(SettingsTitle,"BtnTitleSelect3",() => ShowFriends(FriendScreen.Settings),17);
        var profile = D.Line("Auto,*,Auto,Auto",avatar,Words(name,state),settings,FriendWindowActions());
        profile.Margin = new Thickness(19,15,12,14);
        var pinned = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var pinScroll = new ScrollViewer { Content = pinned, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(12,0,12,9) };
        var pinCaption = SnowText(T("置顶","Pinned","置頂"),12);
        pinCaption.Margin = new Thickness(19,0,0,5);
        pinCaption.Opacity = .82;
        var top = VerticalRows("Auto,Auto,Auto",profile,pinCaption,pinScroll);

        var networkName = D.Caption("",15);
        networkName.Name = "CurrentNetworkName";
        networkName.FontWeight = FontWeight.SemiBold;
        var members = D.Caption("",12,true);
        members.Name = "NetworkMemberCount";
        var groups = D.Caption(MyGroupsTitle,12);
        groups.Foreground = Blue;
        var arrow = new PathIcon { Width = 9,Height = 6,Foreground = Blue,
            Data = Geometry.Parse("M0 1.5L1.5 0L6 4.5L10.5 0L12 1.5L6 7.5Z") };
        // The picker sits directly on the panel. Use the translucent flat-button
        // states and keep both lines inside the corners even at the minimum width.
        var networkLabel = Bare("flat",MyGroupsTitle,Words(networkName,D.Line("Auto,*",Line(4,groups,arrow),members)));
        networkLabel.Click += (_,_) => ShowFriends(FriendScreen.Groups);
        members.Margin = new Thickness(8,0,0,0);
        networkLabel.Padding = new Thickness(9,5);
        networkLabel.CornerRadius = new(Math.Min(8,SocialRadius));
        networkLabel.Margin = new Thickness(0,0,8,0);
        networkLabel.HorizontalAlignment = HorizontalAlignment.Left;
        networkLabel.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(networkLabel,MyGroupsTitle);
        var manage = Click(ManageGroupsTitle,() => ShowFriends(FriendScreen.Networks));
        manage.Name = "ManageNetworks";
        manage.Margin = new Thickness(0,5);
        var toolbar = D.Line("*,Auto",networkLabel,manage);
        toolbar.Margin = new Thickness(8,7,16,1);
        var rows = new StackPanel { Margin = new Thickness(8,0,8,13) };
        var scroll = new ScrollViewer { Content = rows };
        var connection = D.Caption("",12,true);
        connection.Name = "GroupConnections";
        var explain = GuideLink(T("连接说明","How it works","連線說明"),OpenExplanation);
        var guide = GuideLink(GuideTitle,() => { quickJoin = false; GoToStep(GuideStep.Choose); });
        var foot = new Border
        {
            BorderBrush = Ink("#E5E9F2"), BorderThickness = new Thickness(0,1,0,0),
            Padding = new Thickness(17,5), Child = D.Line("*,Auto",connection,Line(13,explain,guide))
        };
        var list = VerticalRows("Auto,*,Auto",toolbar,scroll,foot);
        var bottom = new Border();
        (bool Active,bool Busy)? shown = null;

        void UpdateRows(SocialProfile user)
        {
            rows.Children.Clear();
            var contacts = user.Contacts
                .OrderByDescending(x => Friends.Chats[x.Code.Pin].Unread)
                .ThenBy(x => Friends.NameOf(x.Code),StringComparer.CurrentCultureIgnoreCase).ToList();
            GroupRows(T("游戏中","In game","遊戲中"),contacts.Where(x => Friends.Chats[x.Code.Pin] is { Online:true, Game.Length: > 0 }));
            GroupRows(T("在线成员","Online members","線上成員"),contacts.Where(x => Friends.Chats[x.Code.Pin] is { Online:true, Game:"" }));
            GroupRows(T("离线成员","Offline members","離線成員"),contacts.Where(x => !Friends.Chats[x.Code.Pin].Online));
            if (rows.Children.Count == 0 && Friends.Online)
            {
                var empty = Text(T("邀请成员加入群组","Invite people to your group","邀請成員加入群組"));
                empty.FontSize = 16;
                empty.FontWeight = FontWeight.SemiBold;
                var hint = FriendHelp(T("先在小蓝盾里加入同一网络，再把群邀请码私发给朋友。","Join the same private Radmin network, then share the invite privately.",
                    "先在小藍盾裡加入同一網路，再把群邀請碼私下傳給朋友。"));
                hint.TextAlignment = TextAlignment.Center;
                var copy = ActionButton(T("复制邀请码","Copy invite","複製邀請碼"),() => CopyNetworkInvite(),true);
                var join = Click(T("加入群组","Join group","加入群組"),() =>
                {
                    quickJoin = true;
                    guideOwner = false;
                    GoToStep(GuideStep.Finish);
                });
                var actions = Row(copy,join);
                var welcome = Column(empty,hint,actions);
                empty.HorizontalAlignment = hint.HorizontalAlignment = actions.HorizontalAlignment = HorizontalAlignment.Center;
                welcome.Margin = new Thickness(9,28);
                rows.Children.Add(welcome);
            }
        }

        void GroupRows(string title,IEnumerable<Contact> items)
        {
            var group = items.ToList();
            if (group.Count == 0) return;
            var groupTitle = D.Caption(title,14);
            groupTitle.FontWeight = FontWeight.SemiBold;
            var first = Friends.Chats[group[0].Code.Pin];
            groupTitle.Foreground = PresenceBrush(first.Online,first.Game);
            var caption = Line(6,groupTitle,D.Caption($"({group.Count})",12,true));
            caption.Margin = new Thickness(9,10,8,5);
            rows.Children.Add(caption);
            foreach (var friend in group) rows.Children.Add(FriendRow(friend));
        }

        void Refresh()
        {
            var user = Friends.Profile;
            name.Text = user?.Name ?? DefaultFriendName;
            state.Text = Friends.Busy || Friends.Connecting ? T("连接中…","Connecting…","連線中…") : !Friends.Online ? OfflineTitle :
                Friends.Game == "" ? OnlineTitle : T("正在玩 ","Playing ","正在玩 ") + Friends.Game;
            state.Foreground = PresenceBrush(Friends.Online,Friends.Game,true);
            bool active = user?.RadminEnabled == true;
            settings.IsVisible = active;
            pinned.Children.Clear();
            if (user is { RadminEnabled:true })
                foreach (var entry in user.Contacts.Where(c => c.Pinned)) pinned.Children.Add(PinTile(entry));
            pinCaption.IsVisible = pinScroll.IsVisible = pinned.Children.Count > 0;
            if (shown != (active,Friends.Busy))
            {
                shown = (active,Friends.Busy);
                bottom.Child = active ? list : Friends.Busy
                    ? D.Caption(T("正在读取网络…","Loading networks…","正在讀取網路…"))
                    : ChooseGuide();
            }
            if (user is not { RadminEnabled:true }) return;
            var current = Friends.ActiveNetwork;
            connection.Text = ConnectionSummary();
            ToolTip.SetTip(connection,connection.Text);
            networkName.Text = current?.Name ?? T("未加入群组","No group","尚未加入群組");
            if (current != null && current.Owner != Friends.Pin)
                networkName.Text += " · " + Friends.NameOf(user.Contacts.Single(m => m.Code.Pin == current.Owner).Code);
            ToolTip.SetTip(networkName,networkName.Text);
            int total = user.Contacts.Length + 1;
            members.Text = T($"{total} 位成员",total == 1 ? "1 member" : $"{total} members",$"{total} 位成員");
            members.IsVisible = current != null;
            UpdateRows(user);
            if (!RadminPlatform.Current.Supported)
            {
                rows.Children.Insert(0,RadminConnectionCard(false));
            }
            else if (!Friends.Online)
            {
                var hint = FriendHelp(Friends.Paused ?
                    T("本次已下线，下次启动自动上线。","Offline for this session. You'll reconnect on startup.","本次已下線，下次啟動自動上線。") :
                    Friends.Problem.Length > 0 ? Friends.Problem :
                    Friends.Connecting ? T("正在连接 Radmin LAN…","Connecting to Radmin LAN…","正在連線至 Radmin LAN…") :
                    T("请检查 Radmin LAN 连接。","Check the Radmin LAN connection.","請檢查 Radmin LAN 連線。"));
                var resume = ActionButton(T("上线","Go online","上線"),() => StartFriends("",0,false),true);
                resume.Name = "ResumeSocial";
                resume.IsVisible = Friends.Paused;
                var retry = Click(T("重试连接","Retry connection","重試連線"),RetryFriends);
                retry.Name = "RetrySocial";
                retry.IsVisible = !Friends.Paused && !Friends.Connecting;
                retry.IsEnabled = !Friends.Busy;
                var setup = Click(T("设置连接","Set up","設定連線"),() => { quickJoin = false; GoToStep(GuideStep.Choose); });
                setup.IsVisible = !Friends.Paused && !Friends.Connecting;
                var actions = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                actions.Children.Add(resume);
                actions.Children.Add(retry);
                actions.Children.Add(setup);
                var status = Column(hint,actions);
                status.Margin = new Thickness(9,10,8,6);
                rows.Children.Insert(0,status);
            }
        }
        refreshFriends = Refresh;
        return FriendSurface(top,bottom);
    }

    Control FriendRow(Contact friend)
    {
        var code = friend.Code;
        var chat = Friends.Chats[code.Pin];
        var status = D.Caption(StatusOf(chat),12,true);
        var title = D.Caption(Friends.NameOf(code),14);
        title.Foreground = status.Foreground = PresenceBrush(chat.Online,chat.Game);
        var avatar = FriendHead(code,32);
        if (!chat.Online) avatar.Opacity = .58;
        var unread = D.Caption(chat.Unread > 99 ? "99+" : chat.Unread.ToString(),12);
        unread.Foreground = Brushes.White;
        var count = new Border { Background = Blue, CornerRadius = new(10), Padding = new Thickness(7,1),
            Child = unread, IsVisible = chat.Unread > 0, VerticalAlignment = VerticalAlignment.Center };
        var row = D.Line("46,*,Auto",avatar,Words(title,status),count);
        row.Margin = new Thickness(3,0,8,0);
        var button = D.Surface(row,() => ShowFriends(FriendScreen.Chat,code.Pin));
        button.Height = 48;
        AutomationProperties.SetName(button,Friends.NameOf(code));
        ToolTip.SetTip(button,Friends.NameOf(code) + " · " + status.Text);
        var pin = new MenuItem { Header = PinTitle(friend) };
        pin.Click += (_,_) => StoreFriendChange(() => Friends.SetPinned(code.Pin,!friend.Pinned));
        var manage = new MenuItem { Header = ManageTitle };
        manage.Click += (_,_) => ShowFriends(FriendScreen.Manage,code.Pin);
        var menu = new ContextMenu { Items = { pin,manage } };
        button.ContextMenu = menu;
        if (!CanJoinFriend(chat)) return button;

        var world = chat.RemoteWorld;
        void Join() => RequestFriendGame(code.Pin,world);
        var label = FriendJoinLabel(chat);
        var join = Click(label,Join);
        join.Name = "JoinFriendGame";
        join.Classes.Add("primary");
        join.VerticalAlignment = VerticalAlignment.Center;
        join.Margin = new Thickness(6,0,8,0);
        join.Padding = new Thickness(9,3);
        join.IsEnabled = chat.Joining == Guid.Empty;
        AutomationProperties.SetName(join,Friends.NameOf(code) + " · " + label);
        var joinItem = new MenuItem { Header = label, IsEnabled = join.IsEnabled };
        joinItem.Click += (_,_) => Join();
        menu.Items.Insert(0,joinItem);
        return D.Line("*,Auto",button,join);
    }

    string PinTitle(Contact friend) => friend.Pinned ? T("取消置顶","Unpin","取消置頂") : T("置顶","Pin","置頂");
    string ManageTitle => T("管理成员","Manage member","管理成員");

    Button PinTile(Contact entry)
    {
        var code = entry.Code;
        var chat = Friends.Chats[code.Pin];
        var head = FriendHead(code,32);
        var caption = SnowText(Friends.NameOf(code),12);
        caption.Foreground = PresenceBrush(chat.Online,chat.Game,true);
        caption.TextAlignment = TextAlignment.Center;
        if (!chat.Online) head.Opacity = caption.Opacity = .62;
        var panel = new StackPanel { Spacing = 3, Width = 64, Margin = new Thickness(3,4),
            Children = { head, caption } };
        var button = Bare("chrome",Friends.NameOf(code),panel);
        button.Height = 62;
        button.CornerRadius = new CornerRadius(4);
        button.Click += (_,_) => ShowFriends(FriendScreen.Chat,code.Pin);
        ToolTip.SetTip(button,Friends.NameOf(code) + " · " + StatusOf(chat));
        var toggle = new MenuItem { Header = PinTitle(entry) };
        toggle.Click += (_,_) => StoreFriendChange(() => Friends.SetPinned(code.Pin,!entry.Pinned));
        button.ContextMenu = new ContextMenu { Items = { toggle } };
        return button;
    }
}
