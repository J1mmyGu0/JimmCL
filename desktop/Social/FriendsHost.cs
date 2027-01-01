using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Navigation;
using JimmCL.Desktop.Social;
using JimmCL.Desktop.Themes;
using Branding = JimmCL.Desktop.Multiplayer.Engine.JimmBranding;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal SocialService Friends { get; private set; } = null!;
    internal Window? FriendsWindow { get; private set; }
    enum FriendScreen { List, Chat, Networks, Groups, Settings, Manage, Guide, Explanation }
    FriendScreen friendScreen;
    string? selectedFriend;
    Border? friendsHost, floatingHost;
    Grid? socialHeader;
    Action? refreshFriends;
    bool friendUpdateQueued, dockAfterClose;
    string socialError = "";
    readonly TextBlock socialFeedback = D.HintText();
    readonly Border friendContent = new();
    readonly Border feedbackSlot = new();
    bool SocialGlass => WindowTheme?.WindowMaterial?.Kind == "glass" || WindowTheme?.Material.Kind == "glass";
    double SocialRadius => Math.Clamp(S.WindowShape.CornerRadius ??
        (RoundedLayout ? LayoutRadius : WindowTheme?.Material.CornerRadius ?? 5),0,32);
    IBrush SocialPanelBrush => SocialGlass ? Ink("#38FFFFFF") : Ink("#F7F9FE");
    IBrush SocialFooterBrush => SocialGlass ? Ink("#20FFFFFF") : Brushes.White;
    string FriendsTitle => T("网络","Networks","網路");
    readonly StackPanel floatingNotices = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0,0,0,18), ClipToBounds = true, IsHitTestVisible = false
    };

    const string UserOutline =
            "M9 2a5 5 0 1 0 0 10a5 5 0 1 0 0 -10Z M9 4.2a2.8 2.8 0 1 1 0 5.6a2.8 2.8 0 1 1 0 -5.6Z " +
            "M1 21v-1a6 6 0 0 1 6 -6h4a6 6 0 0 1 6 6v1a1.1 1.1 0 0 1 -2.2 0v-1a3.8 3.8 0 0 0 -3.8 -3.8H7a3.8 3.8 0 0 0 -3.8 3.8v1a1.1 1.1 0 0 1 -2.2 0Z ";

    static PathIcon FriendsGlyph(int size) => new()
    {
        Width = size, Height = size, Data = Geometry.Parse(UserOutline +
            "M16 3a1.1 1.1 0 0 0 -.2 2.2a2.6 2.6 0 0 1 0 5.1a1.1 1.1 0 0 0 .2 2.2A4.8 4.8 0 0 0 16 3Z " +
            "M18.5 14.3a1.1 1.1 0 0 0 -.6 2.1a3.9 3.9 0 0 1 2.9 3.8v.8a1.1 1.1 0 0 0 2.2 0v-.8a6.1 6.1 0 0 0 -4.5 -5.9Z")
    };

    void InitializeFriends()
    {
        Friends = new(ctx);
        ctx.SkinChanged += () => Friends.RefreshFace(true);
        ctx.Accounts.ProfileChanged += () =>
        {
            if (Dispatcher.UIThread.CheckAccess()) Friends.RefreshFace();
            else Dispatcher.UIThread.Post(() => Friends.RefreshFace());
        };
        Activated += (_,_) => refreshFriends?.Invoke();
        gamePresence.PlayerJoined += FriendEnteredWorld;
        Friends.Changed += () =>
        {
            if (DesktopNotices != null && (Friends.Paused || desktopNetwork != Friends.ActiveNetwork?.Id))
                DismissDesktopFriendNotices();
            DismissStalePresence();
            if (friendUpdateQueued || disposed) return;
            friendUpdateQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                friendUpdateQueued = false;
                if (!disposed) refreshFriends?.Invoke();
            },DispatcherPriority.Background);
        };
        Friends.Notice += (pin,message) =>
        {
            if (!message) QueueFriendPresence(pin);
            else if (!ChatVisible(pin) && Friends.Chats.TryGetValue(pin,out var chat) && chat.Lines.LastOrDefault() is { } line)
                _ = ShowFriendToast(pin,line.Text,tag:pin);
        };
        Friends.GameNotice += QueueFriendPresence;
        Friends.GameInvitation += pin =>
            _ = ShowFriendToast(pin,T("邀请你一起玩 ","Invited you to play ","邀請你一起玩 ") +
                Friends.Chats[pin].Game,true,pin);
        Friends.IncomingJoin += pin =>
        {
            if (!ChatVisible(pin)) _ = ShowFriendToast(pin,T("请求加入游戏","Wants to join your game","請求加入遊戲"),tag:pin);
        };
        Friends.DirectJoin += (pin,id) => _ = ReplyFriendGame(pin,id,true);
        Friends.JoinReady += (pin,label,room) => _ = FollowFriendGame(pin,label,room);
        Friends.JoinDeclined += pin => _ = ShowFriendToast(pin,T("未能加入游戏","Could not join the game","未能加入遊戲"));
        feedbackSlot.Child = D.Hint(socialFeedback,true);
        feedbackSlot.IsVisible = false;
        feedbackSlot.Margin = new Thickness(12,8);
    }

    // Only a confirmed login to our active Java world counts. Sending a
    // join address or approving an invitation does not mean the player arrived.
    void FriendEnteredWorld(Game.LanWorld world,System.Net.IPAddress address)
    {
        string endpoint = address.ToString();
        if (disposed || !Friends.Online || gamePresence.CurrentRun?.World != world ||
            Friends.Profile is not { } profile || RadminNetwork.Parse(endpoint) == null) return;
        var matches = profile.Contacts.Where(c => c.Code.LanAddress == endpoint &&
            Friends.Chats.GetValueOrDefault(c.Code.Pin)?.Online == true).Take(2).ToArray();
        if (matches.Length == 1)
            _ = ShowFriendToast(matches[0].Code.Pin,T("进入了你的游戏","Joined your game","進入了你的遊戲"),true);
    }

    void FriendHint(string text,HintKind kind)
    {
        if (FriendsWindow is not { IsVisible:true, WindowState: not WindowState.Minimized })
        {
            EnqueueHint(text,kind);
            return;
        }
        if (floatingNotices.Children.Count >= 4 || floatingNotices.Children.OfType<HintStrip>().Any(h => h.Message == text)) return;
        var strip = new HintStrip(text);
        floatingNotices.Children.Add(strip);
        strip.Show(kind,S.Animations);
    }

    partial void OnSocialGameChanged() => Friends.SetGame(SocialGame,gamePresence.CurrentRun?.World);

    bool ChatVisible(string pin) => selectedFriend == pin && friendScreen == FriendScreen.Chat &&
        TopLevel.GetTopLevel(friendContent) is Window { IsVisible:true, IsActive:true, WindowState: not WindowState.Minimized } &&
        friendContent.IsEffectivelyVisible;

    async Task RestoreFriendsAsync()
    {
        if (SocialStorage.Exists(ctx.Data)) await StartFriends("",0,false,true);
    }

    async Task StartFriends(string name,int face,bool share,bool restore = false,bool followProfile = false,FriendJoin join = FriendJoin.Closed,bool stayHere = false,string? groupName = null)
    {
        try
        {
            await Friends.OpenAsync(name,face,share,restore,followProfile,join,groupName);
            if (!disposed && !restore && !stayHere) ShowFriends(FriendScreen.List);
        }
        catch (Exception)
        {
            if (disposed) return;
            FriendError(T("无法启用网络。请检查系统密钥库和其他正在运行的 JimmCL。",
                "Could not start Networks. Check the system vault and other running copies of JimmCL.",
                "無法啟用網路。請檢查系統金鑰庫及其他執行中的 JimmCL。"));
            if (restore) EnqueueHint(socialError,HintKind.Red);
        }
    }

    void FriendError(string message = "")
    {
        socialError = message;
        socialFeedback.Text = message;
        feedbackSlot.IsVisible = message.Length != 0;
    }

    void RetryFriends()
    {
        try { if (Friends.Reconnect()) FriendError(); }
        catch (Exception)
        {
            FriendError(T("重连失败。请检查 Radmin LAN 是否运行，以及是否有其他 JimmCL 占用连接。",
                "Could not reconnect. Check Radmin LAN and other running copies of JimmCL.",
                "重新連線失敗。請檢查 Radmin LAN 是否執行，以及是否有其他 JimmCL 佔用連線。"));
        }
    }

    bool StoreFriendChange(Action action)
    {
        try { action(); FriendError(); return true; }
        catch (Exception)
        {
            FriendError(T("更改未保存，请检查数据目录和系统密钥库。","Changes were not saved. Check the data folder and system vault.",
                "變更未儲存，請檢查資料目錄和系統金鑰庫。"));
            return false;
        }
    }

    void CloseFriends()
    {
        DismissDesktopFriendNotices();
        gamePresence.StopTracking();
        FriendsWindow?.Close();
        refreshFriends = null;
        Friends.Dispose();
    }

    bool friendsBetaAcknowledged;

    async Task ShowFriendsBetaNoticeAsync()
    {
        const string marker = "friends-beta-notice.v1";
        string path = Path.Combine(ctx.Data,marker);
        if (friendsBetaAcknowledged || File.Exists(path)) return;

        bool acknowledged = await PromptAsync(
            T("好友功能还在测试中，可能会遇到不少意想不到的 Bug 喵\n\n遇到问题，或是有想加的功能，记得及时告诉我们喵",
              "Friends is still in beta, so you may run into unexpected bugs.\n\nIf something goes wrong or you have an idea for a new feature, let us know.",
              "好友功能還在測試中，可能會遇到不少意想不到的 Bug 喵\n\n遇到問題，或是有想加的功能，記得及時告訴我們喵"),
            T("好友功能 · Beta","Friends · Beta","好友功能 · Beta"),
            T("我知道了","Got it","我知道了"),
            [(T("反馈问题或建议","Report a bug or suggest a feature","回報問題或建議"),Branding.RepositoryUrl + "/issues")],
            singleButton:true);
        if (!acknowledged) return;

        friendsBetaAcknowledged = true;
        try { LocalState.Write(path,[1]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only profile can still use Friends and dismiss the notice for this session.
        }
    }

    Control FriendsPage()
    {
        if (friendsHost != null) return friendsHost;
        friendsHost = new Border { Margin = new Thickness(25) };
        friendsHost.AttachedToVisualTree += (_,_) => refreshFriends?.Invoke();
        friendsHost.KeyDown += FriendsKeys;
        MountFriends();
        return friendsHost;
    }

    void FriendsKeys(object? sender,KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape || friendScreen == FriendScreen.List) return;
        e.Handled = true;
        FriendsBack();
    }

    void FriendsBack()
    {
        if (friendScreen == FriendScreen.Explanation) ShowFriends(explanationReturn);
        else if (friendScreen == FriendScreen.Guide) GuideBack();
        else ShowFriends(friendScreen == FriendScreen.Manage ? FriendScreen.Chat : FriendScreen.List,selectedFriend);
    }

    void RefreshSocialPresentation()
    {
        if (friendsHost == null) return;
        if (FriendsWindow != null)
        {
            FriendsWindow.FontFamily = FontFamily;
            FriendsWindow.Title = "JimmCL · " + FriendsTitle;
            FriendsWindow.Classes.Set("motion",S.Animations);
            if (floatingHost != null) ApplyCompanionAppearance(FriendsWindow,floatingHost);
        }
        MountFriends();
    }

    // Move the same content between hosts. A draft and its selected recipient
    // stay together and there is only one live list and one message composer.
    void MountFriends()
    {
        if (friendsHost == null) return;
        if (friendsHost.Child is MyCard previous) previous.Child = null;
        if (floatingHost != null) floatingHost.Child = null;
        if (friendContent.Parent is Grid old) old.Children.Clear();
        var body = new Grid { Name = "SocialBody", RowDefinitions = new("*,Auto"),
            Background = SocialGlass ? Brushes.Transparent : Brushes.White };
        Grid.SetRow(feedbackSlot,1);
        body.Children.Add(friendContent);
        body.Children.Add(feedbackSlot);
        if (FriendsWindow == null)
        {
            var card = new MyCard { Name = "SocialCard", Child = new Border
                { Name = "SocialContentClip", Child = body, CornerRadius = new(SocialRadius), ClipToBounds = true } };
            if (WindowTheme?.Material is { } material) card.ApplyMaterial(material with { CornerRadius = SocialRadius });
            else if (S.WindowShape.CornerRadius != null)
                card.ApplyMaterial(new MaterialOptions { Kind = "solid", Opacity = 1, CornerRadius = SocialRadius });
            friendsHost.Child = card;
        }
        else
        {
            friendsHost.Child = null;
            floatingHost!.Child = body;
            PaintCompanion(FriendsWindow,floatingHost);
        }
        RenderFriendScreen();
    }

    string DockTitle => T("回到启动器","Dock in launcher","回到啟動器");
    string FloatTitle => T("独立窗口","Pop out","獨立視窗");
    void FloatFriends()
    {
        if (FriendsWindow != null) return;
        var win = new Window
        {
            Width = 392, Height = 650, MinWidth = 368, MinHeight = 460, Title = "JimmCL · " + FriendsTitle,
            Icon = Icon, FontFamily = FontFamily, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        win.Classes.Set("motion",S.Animations);
        floatingHost = new Border { Name = "SocialWindowFrame", ClipToBounds = true };
        TextOptions.SetTextRenderingMode(floatingHost,TextRenderingMode.Antialias);
        TextOptions.SetTextHintingMode(floatingHost,TextHintingMode.Light);
        var root = LauncherChrome.Create(win,floatingHost,floatingNotices);
        ApplyCompanionAppearance(win,floatingHost);
        win.Content = root;
        PrepareNetworkWindowMotion(win,root);
        win.KeyDown += ToggleHiddenFeatures;
        win.KeyDown += FriendsKeys;
        win.Closed += (_,_) =>
        {
            floatingNotices.Children.Clear();
            root.Children.Remove(floatingNotices);
            floatingHost.Child = null;
            floatingHost = null;
            FriendsWindow = null;
            if (!disposed)
            {
                MountFriends();
                RefreshFriendNavigation();
                if (dockAfterClose)
                {
                    dockAfterClose = false;
                    if (Hidden("friends")) return;
                    if (!IsVisible) Show();
                    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                    OpenPage("friends");
                    Activate();
                }
            }
        };
        win.Activated += (_,_) => refreshFriends?.Invoke();
        FriendsWindow = win;
        MountFriends();
        RefreshFriendNavigation();
        win.Show();
    }

    void DockFriends()
    {
        if (FriendsWindow is not { } window || dockAfterClose) return;
        dockAfterClose = true;
        window.Close();
    }

    void ShowFriends(FriendScreen screen,string? pin = null)
    {
        FriendError();
        if (screen == FriendScreen.Chat && pin != null) DismissMessagePreview(pin);
        if (screen is not (FriendScreen.Guide or FriendScreen.Explanation or FriendScreen.Networks))
            ClearNetworkInviteDraft();
        friendScreen = screen;
        selectedFriend = screen is FriendScreen.Chat or FriendScreen.Manage ? pin : null;
        RenderFriendScreen();
        if (S.Animations && friendContent.Child is { } view) PageMotion.Enter(view,false);
    }

    void RenderFriendScreen()
    {
        refreshFriends = null;
        var peer = Friends.Profile?.Contacts.FirstOrDefault(x => x.Code.Pin == selectedFriend);
        if (peer == null && friendScreen is FriendScreen.Chat or FriendScreen.Manage) friendScreen = FriendScreen.List;
        friendContent.Child = friendScreen switch
        {
            FriendScreen.Guide => SetupGuide(),
            FriendScreen.Explanation => ExplainNetworks(),
            FriendScreen.Groups => GroupsPage(),
            FriendScreen.Networks => NetworksPage(),
            FriendScreen.Chat => ChatPage(peer!),
            FriendScreen.Settings => FriendSettings(),
            FriendScreen.Manage => ManageFriend(peer!),
            _ => FriendList()
        };
        refreshFriends?.Invoke();
    }

    // A palette change must leave the active editor, selection and scroll position intact.
    void UpdateSocialHeader()
    {
        UpdateDesktopNoticeTheme();
        if (socialHeader is not { } bar) return;
        bar.Background = header.Background;
        if (bar.Children[0] is TitleSnow snow)
        {
            if (S.Theme != 42) bar.Children.Remove(snow);
        }
        else if (S.Theme == 42) bar.Children.Insert(0,new TitleSnow(S.Animations && !StaticGlass));
    }

    Grid FriendSurface(Control top,Control bottom)
    {
        socialHeader = new Grid { Name = "SocialHeader", ClipToBounds = true, Children = { top } };
        UpdateSocialHeader();
        var grid = new Grid { RowDefinitions = new("Auto,*"), Children = { socialHeader } };
        Grid.SetRow(bottom,1);
        grid.Children.Add(bottom);
        if (FriendsWindow is { } win) LauncherChrome.AttachTitleBar(win,socialHeader);
        return grid;
    }

    Control FriendWindowActions()
    {
        if (FriendsWindow is not { } win)
        {
            var icon = new PathIcon
            {
                Width = 13, Height = 13,
                Data = Geometry.Parse("M2 4H11V6H4V20H18V13H20V22H2Z M13 2H22V11H20V5.4L10.7 14.7L9.3 13.3L18.6 4H13Z")
            };
            var popOut = Bare("friendPopOut",FloatTitle,Line(7,icon,D.Caption(FloatTitle)));
            popOut.Click += (_,_) => FloatFriends();
            return popOut;
        }
        var dock = Bare("chrome",DockTitle,new PathIcon { Width = 15, Height = 15,
            Data = Geometry.Parse("M1 1H23V23H1Z M3.4 3.4V20.6H20.6V3.4Z M6 6H9V17H6Z M18 10.4V12.6H14.7L16.6 14.5L15 16.1L10.4 11.5L15 6.9L16.6 8.5L14.7 10.4Z") });
        dock.Width = dock.Height = 28;
        dock.IsVisible = !Hidden("friends");
        dock.Click += (_,_) => DockFriends();
        ToolTip.SetTip(dock,DockTitle);
        return Line(2,dock,
            ChromeButton(T("最小化","Minimize","最小化"),"BtnTitleMin",() => win.WindowState = WindowState.Minimized),
            ChromeButton(T("关闭","Close","關閉"),"BtnTitleClose",win.Close));
    }

    Grid FriendBar(string title)
    {
        var back = ChromeButton(T("返回","Back","返回"),"BtnTitleInner",FriendsBack,15.6);
        var label = D.Caption(title,14);
        label.Foreground = Brushes.White;
        label.Margin = new Thickness(7,0,4,0);
        var line = D.Line("Auto,*,Auto",back,label,FriendWindowActions());
        line.Height = 48;
        line.Margin = new Thickness(12,0);
        return line;
    }
}
