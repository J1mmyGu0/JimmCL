using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Navigation;
using JimmCL.Desktop.Social;

internal static class FriendWindowChecks
{
    static bool BetaSaved(string home) => File.Exists(Path.Combine(home,"friends-beta-notice.v1"));
    static bool BetaVisible(Window window) => window.GetVisualDescendants().OfType<TextBlock>()
        .Any(t => t.IsEffectivelyVisible && t.Text is "好友功能 · Beta" or "Friends · Beta");

    static void AcknowledgeBeta(MainWindow window,string home,string locale,Action<bool,string> check)
    {
        var (title,confirm,feedback) = locale switch
        {
            "en-US" => ("Friends · Beta","Got it","Report a bug or suggest a feature"),
            "zh-TW" => ("好友功能 · Beta","我知道了","回報問題或建議"),
            _ => ("好友功能 · Beta","我知道了","反馈问题或建议")
        };
        var heading = window.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(t => t.IsEffectivelyVisible && t.Text == title);
        check(heading != null && !BetaSaved(home),"first Friends visit awaits explicit Beta acknowledgement " + locale);
        var dialog = heading!.GetVisualAncestors().OfType<Grid>().First();
        var message = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Single().Text ?? "";
        check(message.Contains("bug",StringComparison.OrdinalIgnoreCase) &&
            message.Contains(locale == "en-US" ? "feature" : "功能") &&
            (locale == "en-US" ? !message.Contains('喵') : message.EndsWith('喵')),
            "Beta notice invites bug reports and suggestions in the selected language " + locale);
        var buttons = dialog.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Content is string).ToArray();
        var ok = buttons.Single(b => b.Classes.Contains("dialogAction") && !b.Classes.Contains("highlight") && b.Content as string == confirm);
        check(buttons.Length == 2 && ok.IsEffectivelyEnabled &&
            buttons.Any(b => b.Classes.Contains("link") && b.Content as string == feedback && b.IsEffectivelyEnabled),
            "Beta prompt has one acknowledgement and a feedback link " + locale);
        var point = ok.TranslatePoint(new Point(ok.Bounds.Width/2,ok.Bounds.Height/2),window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point,MouseButton.Left);
        window.MouseUp(point,MouseButton.Left);
        window.MouseMove(new Point(2,2));
    }

    public static void Run(Action<bool,string> check)
    {
        var today = new DateTime(2026,3,10,12,34,0);
        check(MainWindow.ChatTimestamp(today,today.Date) == today.ToString("t") &&
            MainWindow.ChatTimestamp(today.AddDays(-1),today.Date) == $"03-09 {today:t}" &&
            MainWindow.ChatTimestamp(today.AddYears(-1),today.Date) == $"2025-03-10 {today:t}",
            "private messages show the date before today and include the year for older years");
        CheckWindowMotion(check);
        using var networkFixture = new TestFriendNetwork();
        if (!OperatingSystem.IsWindows()) return; // The fixture must never write to a real OS keyring.
        var root = Directory.CreateTempSubdirectory("friends-ui-");
        var home = root.CreateSubdirectory("main").FullName;
        var config = LocalState.Load(home);
        config.Theme = 42;
        config.Animations = false;
        config.Language = "zh-CN";
        config.OfflineName = "OakPlayer";
        config.UpdateMode = 2;
        File.WriteAllText(Path.Combine(home,MainWindow.LauncherConsentFileName),"1");
        var window = new MainWindow(home,config);
        var peers = new List<(DesktopContext Context,SocialService Friends)>();
        var capture = Environment.GetEnvironmentVariable("JIMMCL_SOCIAL_CAPTURE");
        var host = window.Friends;
        Window Surface() => window.FriendsWindow ?? window;
        IEnumerable<T> Get<T>(Window? target = null) where T : Control =>
            (target ?? Surface()).GetVisualDescendants().OfType<T>().Where(v => v.IsEffectivelyVisible);
        Button? Find(string name,Window? target = null) => Get<Button>(target).FirstOrDefault(x => x.Content as string == name ||
            AutomationProperties.GetName(x) == name || x.Name == name);
        bool Ready(string name) => Find(name)?.IsEffectivelyEnabled == true;
        bool DesktopSays(string text) => window.DesktopNotices is { IsVisible:true } popup &&
            Get<TextBlock>(popup).Any(t => t.Text?.Contains(text,StringComparison.Ordinal) == true);
        bool Says(string text) => Get<TextBlock>().Any(t => t.Text?.Contains(text,StringComparison.Ordinal) == true);
        TextBox Box(string name) => Get<TextBox>().Single(t => t.Name == name);
        bool GuideStart() => Ready("我要邀请朋友") && Ready("我有邀请码");
        bool AdapterDetected() => Get<TextBlock>().Any(t => t.Name == "RadminStatus" && t.Text?.Contains("已检测到") == true);
        bool CodeError(string message) => Get<TextBlock>().Any(t => t.Name == "NetworkCodeError" && t.Text?.Contains(message) == true);
        Button? MainButton(string name,string style) => window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(x => x.IsEffectivelyVisible && x.Classes.Contains(style) && AutomationProperties.GetName(x) == name);
        bool Detached(string selected) => MainButton("网络","side") == null && MainButton(selected,"side")?.Classes.Contains("current") == true
            && !window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.IsEffectivelyVisible && x.Text == "网络已在独立窗口中打开");
        void Reload()
        {
            typeof(MainWindow).GetMethod("ReloadSetup",System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window,null);
            Pump();
        }
        void Tick()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            window.FriendsWindow?.UpdateLayout();
            window.DesktopNotices?.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(4);
        }
        void Wait(Func<bool> ready,string message)
        {
            var timer = Stopwatch.StartNew();
            do { Tick(); } while (!ready() && timer.ElapsedMilliseconds < 10000);
            check(ready(),message);
        }
        void Pump(int n = 6) { for (int i = 0; i < n; i++) Tick(); }
        void PressEnter(RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Surface().KeyPressQwerty(PhysicalKey.Enter,modifiers);
            Surface().KeyReleaseQwerty(PhysicalKey.Enter,modifiers);
            Pump(1);
        }
        void Click(string name,Window? target = null)
        {
            Pump();
            var button = Find(name,target) ?? throw new Exception("Missing button " + name);
            button.BringIntoView();
            Pump();
            var view = target ?? Surface();
            var pos = button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),view)!.Value;
            view.MouseMove(pos);
            Pump();
            pos = button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),view)!.Value;
            view.MouseDown(pos,MouseButton.Left);
            view.MouseUp(pos,MouseButton.Left);
            (target ?? Surface()).MouseMove(new Point(2,2));
            Pump();
        }
        void Capture(string file,Window? target = null)
        {
            if (string.IsNullOrEmpty(capture)) return;
            Pump();
            using var frame = (target ?? Surface()).CaptureRenderedFrame()!;
            Directory.CreateDirectory(capture);
            using var stream = File.Create(Path.Combine(capture,file+".png"));
            frame.Save(stream,new PngBitmapEncoderOptions());
        }
        void CheckFloatingThemes(Conversation? chat = null)
        {
            var popup = window.FriendsWindow!;
            var composer = chat == null ? null : Box("FriendMessageInput");
            Color BubbleColor() => ((ISolidColorBrush)Get<Border>().Single(b =>
                b.Child is SelectableTextBlock text && text.Text == chat!.Lines.Last().Text).Background!).Color;
            var previous = chat == null ? default : BubbleColor();
            window.OpenPage("appearance");
            Wait(() => Find("RadioLauncherTheme0",window) is RadioButton &&
                Find("RadioLauncherTheme42",window) is RadioButton { IsChecked:true },"open launcher themes beside the social window");
            foreach (var (id,theme) in new[] { (0,"original"), (42,"star") })
            {
                string choice = "RadioLauncherTheme" + id;
                Click(choice,window);
                Wait(() => config.Theme == id && Find(choice,window) is RadioButton { IsChecked:true },
                    "choose the launcher theme through its radio button " + id);
                check(window.FriendsWindow == popup && popup.IsVisible,"theme switch preserves the same floating window");
                var header = Get<Grid>().Single(g => g.Name == "SocialHeader");
                var mainHeader = MainButton("启动","chrome")!.GetVisualAncestors().OfType<Border>()
                    .First(b => b.Background is LinearGradientBrush);
                check(mainHeader.Background is LinearGradientBrush main && header.Background is LinearGradientBrush social &&
                    main.GradientStops.Count == 3 && main.GradientStops[1].Color == Color.Parse(id == 0 ? "#1277DD" : "#2A4AA8") &&
                    main.GradientStops.Select(s => (s.Offset,s.Color)).SequenceEqual(social.GradientStops.Select(s => (s.Offset,s.Color))),
                    "the floating header follows the launcher gradient " + id);
                int layers = id == 42 ? 1 : 0;
                check(header.GetVisualDescendants().OfType<TitleSnow>().Count() == layers &&
                    mainHeader.GetVisualDescendants().OfType<TitleSnow>().Count() == layers,
                    "both headers use exactly one snow overlay only in star blue");
                if (chat == null)
                {
                    var accent = Color.Parse(id == 0 ? "#127AE1" : "#2B4BAD");
                    bool Tinted(string label) => Get<TextBlock>().Any(t => t.Text == label &&
                        t.Foreground is ISolidColorBrush ink && ink.Color == accent);
                    check(Ready("我的群组") && Tinted("我的群组") && Tinted("在线成员") && Tinted("方块猫") && Tinted("在线"),
                        "group picker, online heading, member and status follow the launcher accent " + id);
                    Capture("theme-list-"+theme,popup);
                }
                else
                {
                    check(composer != null && Box("FriendMessageInput") == composer &&
                        composer.Text == "私聊草稿" && chat.Draft == composer.Text,"theme switch preserves the private composer and draft");
                    var current = BubbleColor();
                    check(previous != current && Application.Current!.Resources["ColorBrush7"] is ISolidColorBrush brush &&
                        current == brush.Color,"the existing outgoing private message adopts the current theme");
                    previous = current;
                    Capture("theme-"+theme,popup);
                    Capture("theme-"+theme+"-main",window);
                }
            }
            window.OpenPage("rooms");
            Wait(() => Detached("联机") && window.FriendsWindow == popup,"restore the detached launcher page after theme changes");
        }
        SocialService Peer(string name,int face,string game,bool pin = false,bool online = true)
        {
            var context = new DesktopContext(window,root.CreateSubdirectory(name).FullName);
            var service = new SocialService(context);
            peers.Add((context,service));
            var open = service.OpenAsync(name,face,true,false);
            Wait(() => open.IsCompleted,"start member");
            open.GetAwaiter().GetResult();
            service.SetGame(game);
            var enroll = service.EnrollAsync(host.Invitation()!,CancellationToken.None);
            Wait(() => enroll.IsCompleted,"group invitation");
            check(enroll.GetAwaiter().GetResult() && host.Chats.ContainsKey(service.Pin),"single code joins a group");
            if (pin) host.SetPinned(service.Pin,true);
            Wait(() => host.Chats[service.Pin].Online && host.Chats[service.Pin].Game == game &&
                service.Chats[host.Pin].Online,"mutual group presence");
            if (!online) service.Pause();
            return service;
        }
        try
        {
            window.SetRenderScaling(1.5);
            window.Show();
            Wait(() => Find("社交") != null,"Social title tab");
            check(!BetaVisible(window) && !BetaSaved(home),"startup does not show or acknowledge the Friends Beta notice");
            var adapter = RadminNetwork.TestAdapter;
            RadminNetwork.TestAdapter = () => null;
            Click("社交");
            Wait(() => BetaVisible(window) && Ready("我知道了"),"first Social visit shows the Beta notice");
            check(!GuideStart() && !BetaSaved(home),"the Beta notice blocks the guide until dismissed");
            Capture("friends-beta");
            window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            Wait(() => !BetaVisible(window) && GuideStart(),"Escape dismisses the Beta notice");
            check(!BetaSaved(home),"Escape does not acknowledge the Beta notice");
            window.ShowHome();
            Click("社交");
            Wait(() => BetaVisible(window),"the next visit retries an unacknowledged notice");
            AcknowledgeBeta(window,home,"zh-CN",check);
            Wait(() => !BetaVisible(window) && BetaSaved(home),"acknowledgement saves the Friends Beta revision");
            Wait(GuideStart,"first social page offers host and guest paths");
            check(!SocialStorage.Exists(home) && !host.Online,"network access is opt-in");
            check(Find("联机") != null && Find("服务器") != null,"existing sections preserved");
            Capture("guide-start");
            Click("网络和群组有什么区别？");
            Wait(() => Ready("返回") && !GuideStart() && Says("Radmin LAN") && Says("群组"),
                "the explainer distinguishes the virtual LAN and JimmCL group");
            Capture("guide-how");
            Click("让小红也加入 A");
            Wait(() => Says("三个人都加入了 A") && !host.Online && !SocialStorage.Exists(home),
                "illustration demonstrates a shared network without enabling social access");
            Capture("guide-example");
            Click("看原来的例子");
            Wait(() => Says("不会替他们转发"),"illustration resets independently of the real network");
            Click("返回");
            Wait(GuideStart,"return from explanation to both onboarding paths");
            Click("独立窗口");
            Wait(() => window.FriendsWindow is { IsVisible:true } && GuideStart(),"guide available in the floating window");
            check(!BetaVisible(window) && !BetaVisible(window.FriendsWindow!),"no repeat Beta notice in either window after pop-out");
            Capture("guide-window");
            Click("回到启动器");
            Wait(() => window.FriendsWindow == null && GuideStart(),"dock without enabling a network");
            check(!BetaVisible(window),"no repeat Beta notice on docking");
            Click("我要邀请朋友");
            Wait(() => Find("启用网络") != null && Get<TextBox>().Any(t => t.Name == "FriendNickname") &&
                Get<TextBox>().Any(t => t.Name == "NewGroupName"),"host profile and first group name");
            check(string.IsNullOrEmpty(Box("NewGroupName").Text) && !Ready("启用网络") &&
                host.ActiveNetwork == null,"a blank first group name blocks activation");
            Box("FriendNickname").Text = "OakPlayer";
            Box("NewGroupName").Text = "树屋小队";
            Wait(() => Ready("启用网络"),"a custom first group name enables activation");
            Click("FriendPresetAvatar2");
            check(Find("FriendPresetAvatar2")?.Content is Border { BorderBrush: ISolidColorBrush { Color.A: > 0 } } &&
                Find("FriendPresetAvatar0")?.Content is Border { BorderBrush: ISolidColorBrush { Color.A: 0 } },
                "the guide highlights only the chosen avatar");
            Click("FriendPresetAvatar0");
            Capture("guide-profile");
            Box("FriendNickname").Text = "Invalid name!";
            Click("启用网络");
            Wait(() => Says("昵称限") && Find("启用网络") != null,"explain an invalid nickname on the profile step");
            check(!host.Online && !SocialStorage.Exists(home) && Box("NewGroupName").Text == "树屋小队",
                "an invalid nickname preserves the unsaved group name without enabling the network");
            Box("FriendNickname").Text = "OakPlayer";
            Click("启用网络");
            Wait(() => Find("下载安装") != null || Find("打开 Radmin LAN") != null,"help when the virtual adapter is unavailable");
            check(SocialStorage.Exists(home) && host.Profile is { Name:"OakPlayer", Face:0 } &&
                !Ready("已创建网络，下一步"),"profile saved before adapter readiness and host confirmation");
            check(Says("公网 IP"),"IP visibility explained on the connection step");
            Capture("connection");
            RadminNetwork.TestAdapter = adapter;
            Wait(() => AdapterDetected() && Ready("已创建网络，下一步"),"adapter detected and host confirmation enabled");
            Capture("enable");
            Click("已创建网络，下一步");
            Wait(() => Ready("复制邀请码") && Ready("查看成员"),"host can share a code and open the member list");
            Capture("guide-invite");
            Click("查看成员");
            Wait(() => host.Online && Find("管理群组") != null,"network activated");
            var initial = host.ActiveNetwork!;
            check(initial.Name == "树屋小队" && initial.Owner == host.Pin && Find("添加好友") == null &&
                Find("好友请求") == null,"first activation creates the group named in the guide");
            check(Find("复制邀请码") != null && Find("加入群组") != null,"one-click invite on first activation");
            Capture("welcome");
            check(Ready("管理群组") && Ready("我的群组") && Find("OpenGroupChat") == null,
                "the toolbar retains group management without a shared conversation");
            Click("加入群组");
            Wait(() => Get<TextBox>().Any(t => t.Name == "NetworkCode" && t.IsFocused),"join shortcut focuses invitation field");
            check(!Get<TextBox>().Any(t => t.Name is "NetworkName" or "NetworkInvite"),"join shortcut only asks for an invite");
            Click("返回");
            Wait(() => Ready("管理群组") && Ready("加入群组"),"back from the join shortcut to the empty member list");
            Click("管理群组");
            string own = Box("NetworkInvite").Text!;
            check(own.StartsWith("JNET1-") && Box("NetworkInvite").IsReadOnly &&
                FriendInvitation.Open(own,DateTimeOffset.UtcNow)?.Network == initial,"invite includes the chosen group name and ID");
            Box("NetworkCode").Text = own;
            Wait(() => CodeError("自己的邀请码") && !Ready("加入群组"),"an owner cannot join with their own code");
            check(host.ActiveNetwork == initial,"cannot join self");
            Box("NetworkName").Text = "星蓝小队";
            Click("创建群组");
            Wait(() => host.ActiveNetwork?.Name == "星蓝小队" && Ready("切换") && Ready("修改群名"),"create a second group");
            var second = host.ActiveNetwork!;
            check(second.Id != initial.Id && second.Owner == host.Pin,"creating a group assigns a separate ID");
            Click("修改群名");
            Wait(() => Get<TextBox>().Any(t => t.Name == "EditGroupName"),"group owner can edit its name");
            Box("EditGroupName").Text = "星蓝工坊";
            Click("确认改名");
            Wait(() => host.ActiveNetwork?.Name == "星蓝工坊" && Ready("切换") && Says(initial.Name) && Says("星蓝工坊"),
                "the management page shows both groups after renaming");
            var renamed = host.ActiveNetwork!;
            check(renamed.Id == second.Id && renamed.Owner == second.Owner,"renaming preserves the group ID and owner");
            check(FriendInvitation.Open(Box("NetworkInvite").Text,DateTimeOffset.UtcNow)?.Network == renamed,
                "the invitation now identifies the renamed group");
            Find("切换")!.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault()?.ScrollToHome();
            Find("切换")!.BringIntoView();
            Capture("networks");
            Click("切换");
            Wait(() => host.ActiveNetwork == initial && Ready("管理群组") && Ready("我的群组"),"return to the initial group");
            Click("我的群组");
            Wait(() => Says("当前") && Says(initial.Name) && Ready(renamed.Name),"list the active and saved group by name");
            Capture("groups");
            Click(renamed.Name);
            Wait(() => host.ActiveNetwork == renamed && Ready("我的群组"),"select the renamed group from My groups");
            Click("我的群组");
            Wait(() => Says("当前") && Says(renamed.Name) && Ready(initial.Name),"the active marker follows the selected group");
            Click(initial.Name);
            Wait(() => host.ActiveNetwork == initial && Ready("管理群组") && host.Online,
                "switch back by name before inviting other members");
            var kai = Peer("Maple",1,"Fabric 26.3",true);
            kai.UpdateProfile("MapleNew",1,true);
            Wait(() => host.Profile!.Contacts.Any(x => x.Code.Pin == kai.Pin && x.Code.Name == "MapleNew"),"nickname broadcast");
            kai.UpdateProfile("Maple",1,true);
            Wait(() => host.Profile!.Contacts.Any(x => x.Code.Pin == kai.Pin && x.Code.Name == "Maple"),"nickname can be changed again");
            var lin = Peer("林间风",4,"",true);
            Peer("NorthStar",2,"",true);
            Peer("方块猫",5,"");
            var offlinePeer = Peer("岚",3,"",false,false);
            Wait(() => kai.Chats.GetValueOrDefault(lin.Pin)?.Online == true &&
                kai.Profile!.Contacts.Length == 5 && !host.Chats.Values.Last().Online,"non-owner roster and direct member links");
            Pump();
            Color Foreground(TextBlock t) => ((ISolidColorBrush)t.Foreground!).Color;
            bool BlueText(TextBlock t) => Foreground(t).B > Foreground(t).G && Foreground(t).B > Foreground(t).R;
            bool GreenText(TextBlock t) => Foreground(t).G > Foreground(t).B && Foreground(t).G > Foreground(t).R;
            bool Colored(string label,Func<TextBlock,bool> match)
            {
                var found = Get<TextBlock>().Where(t => t.Text == label &&
                    !t.GetVisualAncestors().OfType<Border>().Any(b => b.Name == "FriendToast")).ToArray();
                return found.Length > 0 && found.All(match);
            }
            check(Colored("在线",BlueText) && Colored("林间风",BlueText),"online text blue on snow and white surfaces");
            check(Colored("Maple",GreenText) && Colored("正在玩 Fabric 26.3",GreenText),"in-game names and status green");
            check(config.DesktopFriendNotifications && window.DesktopNotices is
                { IsVisible:true, Topmost:true, ShowActivated:false, ShowInTaskbar:false, Focusable:false,
                    CanResize:false, WindowDecorations:WindowDecorations.None, Owner:null },
                "desktop notices are unowned and do not activate or enter the taskbar");
            check(DesktopSays("已上线") && DesktopSays("开始玩 Fabric 26.3") && !Get<Border>().Any(b => b.Name == "FriendToast"),
                "online and game notices appear on desktop without duplicate cards");
            var notices = window.DesktopNotices!;
            check(Get<Border>(notices).Count(b => b.Name == "FriendToast") <= 3,"bounded desktop stack");
            check(MainWindow.NoticePosition(new PixelRect(-1920,30,1920,1000),1.5,new Size(332,88)) ==
                new PixelPoint(-498,898),"desktop position uses work area and monitor scale, including negative origins");
            check(MainWindow.NoticePosition(new PixelRect(100,200,300,160),2,new Size(150,80)) ==
                new PixelPoint(100,200),"desktop notices stay in a small work area");
            check(!DesktopSays("JimmCL") && notices.Title == "好友通知","no launcher wordmark in the desktop notification");
            Capture("presence-toast",notices);
            Wait(() => window.DesktopNotices == null,"last presence toast closes the native window");
            window.WindowState = WindowState.Minimized;
            config.Animations = true;
            check(lin.Send(host.Pin,"这边的树屋建好啦！"),"fixture sends toast preview");
            Wait(() => DesktopSays("这边的树屋建好啦！"),"message preview visible while launcher minimized");
            var noticeWindow = window.DesktopNotices!;
            var noticeRoot = (Grid)Get<Border>(noticeWindow).Single(b => b.Name == "FriendToast").Parent!;
            check(noticeRoot.RenderTransform is TransformGroup && noticeRoot.Opacity < 1 &&
                window.WindowState == WindowState.Minimized,"notification enters with launcher motion without restoring it");
            Wait(() => noticeRoot.Opacity == 1 && noticeRoot.RenderTransform == null,"notification settles");
            Capture("friend-toast",noticeWindow);
            Wait(() => noticeRoot.RenderTransform is TransformGroup { Children:[RotateTransform,TranslateTransform,ScaleTransform] },
                "desktop notice uses the JimmCL window exit animation");
            Wait(() => window.DesktopNotices == null,"message preview expires");
            config.Animations = false;
            window.WindowState = WindowState.Normal;
            // Feed the UI the address already verified by the LAN listener tests.
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var presence = (GamePresence)typeof(MainWindow).GetField("gamePresence",hidden)!.GetValue(window)!;
            using var process = Process.GetCurrentProcess();
            var world = new JimmCL.Desktop.Game.LanWorld(process);
            var running = new JimmCL.Desktop.Game.LaunchRun { World = world };
            var entered = typeof(MainWindow).GetMethod("FriendEnteredWorld",hidden)!;
            window.Hide();
            presence.Started(running);
            entered.Invoke(window,[world,System.Net.IPAddress.Parse("26.1.2.253")]);
            check(window.DesktopNotices == null,"a nonmember cannot trigger a friend arrival");
            entered.Invoke(window,[world,kai.LocalAddress!]);
            Wait(() => DesktopSays("Maple") && DesktopSays("进入了你的游戏") && !window.IsVisible,
                "a known player entering displays a notification while the launcher is hidden");
            Capture("player-joined",window.DesktopNotices);
            presence.Exited(running);
            window.Show();
            Pump();
            window.OpenPage("friends");
            Wait(() => Find("独立窗口") != null,"return to networks after hidden-window check");
            kai.UpdateProfile("Maple",1,true,join:FriendJoin.Ask);
            Pump();
            check(Find("JoinFriendGame") == null,"a game without an open LAN world has no join button");
            kai.SimulateWorld(51735);
            Wait(() => Ready("JoinFriendGame") && Find("JoinFriendGame")?.Content as string == "申请加入",
                "an open world offers an application on the member row");
            Capture("request-join");
            Click("JoinFriendGame");
            Wait(() => kai.Chats[host.Pin].JoinRequest != Guid.Empty && Find("JoinFriendGame")?.IsEnabled == false,
                "one click puts the button into pending state");
            kai.SimulateWorld(0);
            Wait(() => Find("JoinFriendGame") == null,"closing LAN withdraws the row action");
            kai.UpdateProfile("Maple",1,true,join:FriendJoin.Open);
            kai.SimulateWorld(51735);
            Wait(() => host.Chats[kai.Pin].RemoteJoin == FriendJoin.Open,"direct join availability visible");
            Capture("friends");
            var popOut = Find("独立窗口")!;
            check(popOut.Bounds.Height >= 28 && popOut.BorderThickness is { Left: > 0, Top: > 0, Right: > 0, Bottom: > 0 }
                && popOut.BorderBrush is ISolidColorBrush { Color.A: > 0, Opacity: > 0 },"pop-out button has a visible outline at rest");
            Color Fill() => (popOut.Background as ISolidColorBrush)?.Color ?? Colors.Transparent;
            var idle = Fill();
            var center = popOut.TranslatePoint(new Point(popOut.Bounds.Width/2,popOut.Bounds.Height/2),window)!.Value;
            window.MouseMove(center);
            Pump();
            var hover = Fill();
            check(popOut.IsPointerOver && hover != idle,"pop-out hover feedback");
            Capture("pop-out-hover");
            window.MouseDown(center,MouseButton.Left);
            Pump();
            check(popOut.IsPressed && Fill() != hover,"pop-out press feedback");
            window.MouseMove(new Point(2,2));
            window.MouseUp(new Point(2,2),MouseButton.Left);
            Pump();
            check(window.FriendsWindow == null && Fill() == idle,"cancelled pop-out press returns to idle");
            var tab = Find("社交")!;
            window.MouseMove(tab.TranslatePoint(new Point(8,10),window)!.Value);
            Pump();
            Capture("social-tab");
            window.MouseMove(new(2,2));
            check(Find("OpenGroupChat") == null && !Get<TextBlock>().Any(t => t.Name == "GroupUnreadCount"),
                "adding members does not enable a shared conversation or an unread badge");
            Click("岚");
            var offline = Box("FriendMessageInput");
            var offlineChat = host.Chats[offlinePeer.Pin];
            check(offline.IsFocused && !offline.AcceptsReturn && offline.TextWrapping == TextWrapping.NoWrap &&
                Says("最近 100 条消息") && Says("加密保存") && Says("退出后仍可查看"),
                "an offline member has a single-line composer and a local history notice");
            window.KeyTextInput("留到上线后");
            PressEnter();
            check(!Ready("发送") && offlineChat.Lines.Count == 0 && offlineChat.Draft == "留到上线后" &&
                offline.Text == offlineChat.Draft,"offline Enter preserves the draft");
            offline.Clear();
            Click("返回");
            offlineChat.HistoryUnavailable = true;
            Click("岚");
            check(Says("暂时无法读写") && !Says("退出后仍可查看"),
                "unavailable storage replaces the history promise with a warning");
            Click("返回");
            offlineChat.HistoryUnavailable = false;
            var direct = host.Chats[lin.Pin];
            var remote = lin.Chats[host.Pin];
            check(lin.Send(host.Pin,"我在出生点放了个箱子，里面有火把。"),"private message");
            Wait(() => direct.Unread > 0 && direct.Lines.Count == 2 && DesktopSays("我在出生点放了个箱子"),
                "an inactive private conversation shows a preview on the desktop");
            Click("林间风");
            Wait(() => direct.Unread == 0 && Find("发送") != null && !DesktopSays("我在出生点放了个箱子"),
                "opening the private chat clears its unread count and preview");
            check(Says("端到端加密") && Says("最近 100 条消息") && Says("加密保存") && Says("退出后仍可查看"),
                "an online chat explains encrypted local history");
            var privateInput = Box("FriendMessageInput");
            window.KeyTextInput("  ");
            PressEnter();
            check(!Ready("发送") && direct.Lines.Count == 2,"blank Enter sends nothing");
            privateInput.SelectAll();
            window.Clipboard!.SetTextAsync("甲\r\n乙\n丙\r丁\v戊\f己\u0085庚\u2028辛\u2029壬").GetAwaiter().GetResult();
            window.KeyPressQwerty(PhysicalKey.V,RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.V,RawInputModifiers.Control);
            Wait(() => privateInput.Text == "甲 乙 丙 丁 戊 己 庚 辛 壬" && direct.Draft == privateInput.Text,
                "pasting into a selection keeps every line in a single-line draft");
            PressEnter(RawInputModifiers.Shift);
            check(privateInput.Text == "甲 乙 丙 丁 戊 己 庚 辛 壬" && direct.Lines.Count == 2,
                "Shift+Enter neither sends nor inserts a newline");
            privateInput.SelectAll();
            window.KeyTextInput("现在出发吧，我已经准备好了。");
            window.KeyPressQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            check(privateInput.IsFocused && privateInput.Text == "" && direct.Draft == "","Enter clears and refocuses the private composer");
            window.KeyTextInput("私聊\r\n草稿");
            window.KeyPressQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            Wait(() => direct.Lines.Count == 3 && remote.Lines.Count == 3,
                "Enter sends to the selected member");
            check(privateInput.Text == "私聊 草稿" && remote.Lines.Last().Text == "现在出发吧，我已经准备好了。",
                "held Enter cannot submit the next draft");
            privateInput.Text = "在门口集合。";
            Click("发送");
            Wait(() => direct.Lines.Count == 4 && remote.Lines.Count == 4 && remote.Lines.Last().Text == "在门口集合。",
                "the Send button reaches the selected member");
            check(kai.Chats[host.Pin].Lines.Count == 0 && kai.Chats[lin.Pin].Lines.Count == 0,
                "other members receive neither side of a private chat");
            Capture("private");
            privateInput.Text = "私聊草稿";
            Click("独立窗口");
            Wait(() => Box("FriendMessageInput").Text == "私聊草稿","preserve private draft when detached");
            Capture("private-window");
            CheckFloatingThemes(direct);
            Click("回到启动器");
            Click("返回");
            Click("独立窗口");
            var pop = window.FriendsWindow!;
            WindowChromeChecks.CheckWindow(pop,check,"detached friends window");
            check(pop is { IsVisible:true } && Find("回到启动器") != null,"open floating window");
            check(pop.Content is Grid { Opacity:1, RenderTransform:null },"no entrance transform when animations are disabled");
            check(Detached("联机"),"pop-out removes Friends from the launcher and selects Multiplayer");
            Capture("detached",window);
            MainButton("启动","chrome")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            MainButton("社交","chrome")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            check(Detached("联机"),"tab changes keep Friends detached");
            Reload();
            check(Detached("联机") && window.FriendsWindow == pop,"presentation reload keeps Friends detached");
            pop.SetRenderScaling(1.5);
            pop.Height = 720;
            Pump();
            Capture("friends-window");
            CheckFloatingThemes();
            pop.Width = pop.MinWidth;
            Pump();
            check(kai.InviteToGame(host.Pin),"send game invite to a detached launcher");
            Wait(() => DesktopSays("邀请你一起玩 Fabric 26.3"),"real game invite shows on the desktop");
            Capture("game-invite",window.DesktopNotices);
            Click("Maple");
            Wait(() => Find("IgnoreGameInvite") != null && !DesktopSays("邀请你一起玩"),"chat replaces invite preview with controls");
            Click("IgnoreGameInvite");
            Wait(() => Find("IgnoreGameInvite") == null,"dismiss the received invitation");
            Wait(() => Find("发送") != null,"open chat");
            check(kai.Send(host.Pin,"新地图准备好了，要一起玩吗？"),"incoming text");
            Wait(() => host.Chats[kai.Pin].Lines.Count == 1,"receive chat");
            TextBox Input() => Box("FriendMessageInput");
            check(Input().Focus() && !Input().AcceptsReturn && Input().TextWrapping == TextWrapping.NoWrap,
                "floating direct chat uses a single-line composer");
            pop.KeyTextInput("好呀，你用的是哪");
            var ime = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
            Input().RaiseEvent(ime);
            ime.Client!.SetPreeditText("ge",2);
            PressEnter();
            check(Input().Text == "好呀，你用的是哪" && host.Chats[kai.Pin].Lines.Count == 1,
                "Enter during IME composition does not send the partial message");
            ime.Client.SetPreeditText(null,null);
            pop.KeyTextInput("个版本？");
            PressEnter();
            Wait(() => host.Chats[kai.Pin].Lines.Last().Receipt == Receipt.Delivered && Input().IsFocused &&
                Input().Text == "" && kai.Chats[host.Pin].Lines.Last().Text == "好呀，你用的是哪个版本？",
                "Enter sends the committed private message and receives an acknowledgement");
            check(kai.Send(host.Pin,"Fabric 26.3，我在出生点等你。"),"second text");
            Wait(() => host.Chats[kai.Pin].Lines.Count == 3,"receive again");
            Capture("chat-window");
            check(Colored("正在玩 Fabric 26.3",GreenText),"in-game chat status green");
            kai.SetGame("");
            Wait(() => Colored("在线",BlueText),"chat status returns to blue");
            kai.SetGame("Fabric 26.3");
            Wait(() => Colored("正在玩 Fabric 26.3",GreenText),"chat status turns green");
            check(Get<TextBlock>().Single(t => t.Text == "正在玩 Fabric 26.3").Bounds.Width >= 110,"narrow chat game status");
            Input().Text = "这条消息还是草稿";
            Pump();
            Click("回到启动器");
            check(window.FriendsWindow == null && Input().Text == "这条消息还是草稿","docking keeps draft");
            Input().Text = "";
            Capture("chat");
            host.UpdateProfile(host.Profile!.Name,host.Profile.Face,true,join:FriendJoin.Ask);
            host.SetGame("Fabric 26.3");
            host.SimulateWorld(51735);
            Wait(() => kai.Chats[host.Pin].RemoteJoin == FriendJoin.Ask && kai.Chats[host.Pin].Game.Length > 0,
                "join policy and game reach the guest");
            check(kai.RequestJoin(host.Pin),"guest requests to join");
            Wait(() => Find("同意加入") != null && Find("拒绝") != null,"join request buttons are visible");
            Capture("join-request");
            Click("拒绝");
            host.SetGame("");
            Click("管理成员");
            Click("取消置顶");
            check(!host.Profile!.Contacts.Single(x => x.Code.Pin == kai.Pin).Pinned,"unpin from chat");
            Click("返回");
            check(Find("独立窗口") != null,"back to list");
            Click("独立窗口");
            window.FriendsWindow!.Close();
            check(window.FriendsWindow == null,"closing without motion completes synchronously");
            Pump();
            check(MainButton("网络","side") != null && MainButton("联机","side")?.Classes.Contains("current") == true,"close restores Friends entry without taking over the current page");
            Click("网络");
            check(Find("独立窗口") != null && host.Chats[kai.Pin].Lines.Count == 3,"reopen Friends after closing floating window");
            Click("网络设置");
            Wait(() => Find("保存") != null && Find("本次下线") != null,"profile settings and session controls");
            check(Get<TextBlock>().Any(t => t.Name == "RadminStatus"),"Radmin connection controls");
            Capture("friend-settings");
            var desktop = Get<CheckBox>().Single(c => c.Name == "DesktopFriendNotifications");
            check(desktop.IsChecked == true && lin.Send(host.Pin,"测试桌面开关"),"desktop notifications initially enabled");
            Wait(() => DesktopSays("测试桌面开关"),"pending preview while in network settings");
            desktop.BringIntoView();
            Pump();
            Capture("desktop-settings");
            desktop.IsChecked = false;
            check(window.DesktopNotices == null && !LocalState.Load(home).DesktopFriendNotifications,
                "disable immediately clears native previews and persists across restarts");
            check(lin.Send(host.Pin,"只在启动器显示"),"send while desktop previews disabled");
            Wait(() => Says("只在启动器显示"),"disabled desktop option keeps in-window previews");
            check(window.DesktopNotices == null,"no desktop window while disabled");
            desktop.IsChecked = true;
            check(LocalState.Load(home).DesktopFriendNotifications,"desktop notification preference restored");
            var join = Get<ComboBox>().Single(c => c.Name == "FriendsJoinPolicy");
            var glyph = join.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(p => p.Name == "DropDownGlyph");
            var resting = glyph.Bounds;
            join.IsDropDownOpen = true;
            Wait(() => glyph.RenderTransform?.Value.M11 < -.99,"settings arrow flips");
            check(glyph.Bounds == resting && glyph.RenderTransformOrigin == RelativePoint.Center,
                "settings dropdown arrow rotates around the center of its fixed box");
            Capture("join-policy");
            join.IsDropDownOpen = false;
            Pump();
            var nickname = Get<TextBox>().Single(t => t.Name == "FriendNickname");
            nickname.Text = "星蓝";
            nickname.Focus();
            nickname.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent,Key = Key.Enter });
            Wait(() => host.Profile!.Name == "星蓝" && kai.Chats[host.Pin].Name == "星蓝" &&
                Find("网络设置") != null,"Enter saves nickname and updates the peer");
            Click("网络设置");
            string key = new('c',64);
            var avatars = Directory.CreateDirectory(Path.Combine(home,"avatars"));
            File.Copy(Path.Combine(AppContext.BaseDirectory,"Images","Skins","Kai.png"),Path.Combine(avatars.FullName,key+".png"));
            config.Microsoft = true;
            config.PreferMicrosoft = true;
            config.ProfileName = "OakPlayer";
            config.ProfileIssuer = JimmCL.Desktop.Game.Accounts.Client;
            config.ProfileSkin = "https://textures.minecraft.net/texture/" + key;
            CheckBox Follow() => Get<CheckBox>().Single(c => c.Name == "FollowProfile");
            check(Follow().IsChecked == false,"do not automatically share a skin before opt-in");
            Follow().IsChecked = true;
            var edited = Get<TextBox>().Single(t => t.Name == "FriendNickname");
            edited.Text = "雪见";
            Pump();
            check(Get<Button>().Where(b => b.Name?.StartsWith("FriendPresetAvatar",StringComparison.Ordinal) == true)
                .All(b => b.Content is Border { BorderBrush: ISolidColorBrush { Color.A: 0 } }),
                "auto portrait leaves the preset avatars unselected");
            Capture("profile");
            Click("保存");
            Wait(() => host.FacePixels.Length == 256 && kai.Chats[host.Pin].FacePixels == host.FacePixels &&
                kai.Chats[host.Pin].RemoteSkin == "0OakPlayer:cccccccccccccccc" &&
                kai.Chats[host.Pin].Name == "雪见" && Get<Image>().Any(i => i.Name == "ProfilePortrait"),
                "nickname and public Java profile hint reach the peer and both render the portrait");
            check(Get<Border>().Where(b => b.Name == "FriendToast").Any(b =>
                b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "昵称和头像已更新")),"profile saved toast");
            Capture("auto-avatar");
            Click("网络设置");
            check(Follow().IsChecked == true,"remember automatic skin selection");
            Click("本次下线");
            Wait(() => !host.Online && !lin.Chats[host.Pin].Online,"pause from UI");
            Click("上线");
            Wait(() => host.Online && host.Chats[kai.Pin].Online,"resume from UI");
            config.HideRooms = true;
            Reload();
            Click("独立窗口");
            check(Detached("服务器"),"pop-out falls back to Servers when Multiplayer is hidden");
            Click("回到启动器");
            check(MainButton("网络","side")?.Classes.Contains("current") == true,"dock returns to Friends from Servers");
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("JIMMCL_NETWORK_FRAMES")))
            {
                NetworkMotionPreview.Capture(window,config,Find("独立窗口")!,Tick);
                window.OpenPage("friends");
                Wait(() => Find("管理群组") != null,"return from the native window preview");
            }
            lin.CreateNetwork("橙色工坊");
            Wait(() => lin.Online && lin.Invitation() != null,"second creator connected");
            Click("新手引导");
            Wait(GuideStart,"reopen the guide with the saved profile");
            Click("我有邀请码");
            Wait(() => AdapterDetected() && Ready("已加入网络，下一步"),"returning guest goes straight to Radmin LAN");
            check(!Get<TextBox>().Any(t => t.Name == "FriendNickname") && host.Profile is { Name:"雪见", FollowProfile:true } &&
                host.ActiveNetwork == initial,"the guide reuses the profile without changing networks");
            Wait(() => !Get<Border>().Any(b => b.Name == "FriendToast"),"onboarding is unobstructed after the game notification");
            Capture("guide-guest");
            Click("已加入网络，下一步");
            Wait(() => Get<TextBox>().Any(t => t.Name == "NetworkCode" && t.IsFocused),"guest code field focused");
            Box("NetworkCode").Text = "not-an-invite";
            Wait(() => CodeError("邀请码格式") && !Ready("加入群组"),"bad code shows an inline explanation and blocks submission");
            var invite = lin.Invitation()!;
            Box("NetworkCode").Text = FriendInvitation.Create(invite.Contact,invite.Network,DateTimeOffset.UtcNow.AddHours(-1)).Code;
            Wait(() => CodeError("已过期") && !Ready("加入群组"),"expired invite asks for a fresh code");
            check(host.ActiveNetwork == initial,"invalid invites leave the existing network active");
            Box("NetworkCode").Text = invite.Code;
            Wait(() => !Get<TextBlock>().Any(t => t.Name == "NetworkCodeError") && Ready("加入群组") &&
                Get<TextBlock>().Any(t => t.Name == "NetworkCodePreview" && t.Text is { } preview &&
                    preview.Contains("橙色工坊") && preview.Contains("林间风")),"preview the group and inviter before joining");
            Capture("guide-code");
            Click("加入群组");
            Wait(() => host.ActiveNetwork == lin.ActiveNetwork && host.Chats.Count == 1 &&
                host.Chats[lin.Pin].Online && Find("管理群组") != null,"join another group from the launcher");
            check(host.Chats[lin.Pin] is { Lines.Count:0, Draft:"" },
                "no messages or drafts from the original group in the new room");
            Click("管理群组");
            check(Find("复制邀请码") == null && Find("修改群名") == null && Find("切换") != null,
                "a guest can switch groups but cannot issue invites or rename the owner's group");
            Wait(() => !Get<Border>().Any(b => b.Name == "FriendToast"),"new network shows a temporary presence notice");
            Capture("switch-networks");
            Click("返回");
            Click("我的群组");
            Wait(() => Says("橙色工坊") && Says("林间风") && Ready(initial.Name) && Ready(renamed.Name),
                "the group picker lists two owned groups and the active group from a different creator");
            Capture("group-list");
            Click("独立窗口");
            Wait(() => window.FriendsWindow != null && Ready(initial.Name),"group picker available in the detached window");
            var listWindow = window.FriendsWindow!;
            listWindow.SetRenderScaling(1.5);
            listWindow.Width = listWindow.MinWidth;
            Capture("group-list-window");
            Click(initial.Name);
            Wait(() => host.ActiveNetwork == initial && host.Chats[lin.Pin].Draft == "私聊草稿" &&
                host.Chats[lin.Pin].Lines.Any(line => line.Text == "在门口集合。") && Ready("我的群组"),
                "switching back restores the private draft and messages for this group");
            Click("回到启动器");
            Wait(() => host.Chats[kai.Pin].Online,"group connected before shutdown");
            check(kai.Send(host.Pin,"退出前的消息"),"send final preview");
            Wait(() => DesktopSays("退出前的消息"),"last notice visible before closing");
            window.Close();
            Dispatcher.UIThread.RunJobs();
            check(window.DesktopNotices == null,"exiting closes all desktop notification windows");

            // A first-time guest can start with only an invitation. Stopping
            // halfway through setup should not create a second, personal room.
            var guestHome = root.CreateSubdirectory("first-guest").FullName;
            var guestConfig = LocalState.Load(guestHome);
            guestConfig.Language = "zh-CN";
            guestConfig.Animations = false;
            guestConfig.UpdateMode = 2;
            guestConfig.OfflineName = "小山";
            File.WriteAllText(Path.Combine(guestHome,MainWindow.LauncherConsentFileName),"1");
            void StartGuestWindow()
            {
                window = new MainWindow(guestHome,guestConfig);
                window.SetRenderScaling(1.5);
                window.Show();
                host = window.Friends;
                window.OpenPage("friends");
            }
            void OpenGuest(bool firstVisit)
            {
                StartGuestWindow();
                if (firstVisit)
                {
                    Wait(() => BetaVisible(window),"a separate guest data folder gets its own Beta notice");
                    AcknowledgeBeta(window,guestHome,"zh-CN",check);
                    Wait(() => BetaSaved(guestHome),"guest acknowledgement saved before restart");
                }
                Wait(GuideStart,"fresh guest setup or saved guest without a group");
                check(!BetaVisible(window) && BetaSaved(guestHome),"guest acknowledgement persists across launcher restarts");
                Click("我有邀请码");
            }
            OpenGuest(firstVisit:true);
            Wait(() => Ready("启用网络") && Get<TextBox>().Any(t => t.Name == "FriendNickname"),"guest chooses their nickname");
            check(!Get<TextBox>().Any(t => t.Name == "NewGroupName"),"guests are never prompted for their own group name");
            Box("FriendNickname").Text = "小山";
            Capture("guest-profile");
            Click("启用网络");
            Wait(() => Ready("已加入网络，下一步") && host.Profile is { AwaitingInvite:true, Network:null },
                "a guest connects without creating a group");
            window.Close();
            Dispatcher.UIThread.RunJobs();
            OpenGuest(firstVisit:false);
            Wait(() => Ready("已加入网络，下一步") && host.Profile is { Name:"小山", AwaitingInvite:true },
                "returning guest skips profile setup even with no previous group");
            Click("已加入网络，下一步");
            Wait(() => Get<TextBox>().Any(t => t.Name == "NetworkCode"),"guest invitation step");
            Box("NetworkCode").Text = lin.Invitation()!.Code;
            Wait(() => Ready("加入群组"),"join only an existing friend's group");
            Click("加入群组");
            Wait(() => host.ActiveNetwork == lin.ActiveNetwork && host.Profile is { Others.Length:0, AwaitingInvite:false } &&
                host.Chats[lin.Pin].Online && Ready("我的群组"),"fresh guest has only the invited group");

            bool OwnerOffline() => !host.Chats[lin.Pin].Online && Get<Button>().Any(b =>
                AutomationProperties.GetName(b) == "林间风" &&
                b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "离线"));
            bool BothPortraits() => Get<Button>().Count(b => AutomationProperties.GetName(b) == "林间风" &&
                b.GetVisualDescendants().OfType<Image>().Any(i => i.Name == "ProfilePortrait")) == 2;
            void ReconnectOwner()
            {
                host.Chats[lin.Pin].LastNotice = default; // simulate the notification cooldown elapsing
                var reconnect = lin.OpenAsync("",0,false,restore:true);
                Wait(() => reconnect.IsCompleted,"resume the group owner");
                reconnect.GetAwaiter().GetResult();
            }
            Wait(() => DesktopSays("已上线") && lin.Chats[host.Pin].Online,"confirmed owner appears on the desktop");
            lin.SetGame("Fabric 26.3");
            check(lin.Send(host.Pin,"下线前的消息"),"owner sends a message before disconnecting");
            Wait(() => DesktopSays("开始玩 Fabric 26.3") && DesktopSays("下线前的消息"),"presence and chat previews coexist");
            lin.Pause();
            Wait(OwnerOffline,"the owner row turns offline while the virtual adapter stays up");
            check(!DesktopSays("已上线") && !DesktopSays("开始玩 Fabric 26.3") && DesktopSays("下线前的消息"),
                "disconnect removes live desktop status immediately and retains the real chat preview");

            lin.SetGame("");
            guestConfig.DesktopFriendNotifications = false;
            foreach (bool floating in new[] { false,true })
            {
                if (floating) Click("独立窗口");
                ReconnectOwner();
                Wait(() => Says("已上线"),"confirmed status appears in the active friends surface");
                lin.Pause();
                Wait(OwnerOffline,"offline owner in the active friends surface");
                check(!Says("已上线"),"no stale presence on the active friends surface");
            }
            bool queued = false;
            void DisconnectAtNotice(string pin,bool message)
            {
                if (message || pin != lin.Pin) return;
                queued = true;
                lin.Pause();
            }
            host.Notice += DisconnectAtNotice;
            ReconnectOwner();
            Wait(() => queued && OwnerOffline(),"owner disconnects while the notification is queued");
            host.Notice -= DisconnectAtNotice;
            Pump();
            check(!Says("已上线"),"a queued notice cannot resurrect an ended connection");
            Click("回到启动器");
            ReconnectOwner();
            Wait(() => host.Chats[lin.Pin].Online,"owner reconnects to share a portrait");
            host.SetPinned(lin.Pin,true);
            networkFixture.Device(host.Pin).Frame(lin.Pin,"skin","4AlexFixture:aaaaaaaaaaaaaaaa");
            Wait(BothPortraits,
                "the same downloaded portrait appears in both pinned and regular rows");
            var lastPortrait = host.Chats[lin.Pin].FacePixels;
            lin.Pause();
            Wait(OwnerOffline,"owner disconnects with the shared portrait visible");
            window.Close();
            Dispatcher.UIThread.RunJobs();
            StartGuestWindow();
            Wait(() => host.ActiveNetwork == lin.ActiveNetwork && OwnerOffline(),
                "the saved membership reopens while its owner is offline");
            check(host.Chats[lin.Pin].Unread == 0 && !Says("下线前的消息") && window.DesktopNotices == null,
                "restoring private history does not replay old notices");
            check(lastPortrait.Length == 256 && host.Chats[lin.Pin].FacePixels == lastPortrait && BothPortraits(),
                "offline portrait survives reopening on the pinned tile and the member row");
            Capture("offline-portrait");
            Click("林间风");
            Wait(() => Get<SelectableTextBlock>().Any(t => t.Text == "下线前的消息") &&
                Says("退出后仍可查看") && !Ready("发送"),"the guest can read the private transcript offline after restarting");
            Capture("offline-history");
            Click("返回");
            Click("我的群组");
            Box("NetworkName").Text = "山间小屋";
            Click("创建群组");
            Wait(() => host.ActiveNetwork is { Name:"山间小屋" } firstOwned && firstOwned.Owner == host.Pin &&
                host.Profile!.Others.Single().Info == lin.ActiveNetwork && Ready("修改群名"),
                "a member can create an additional group from the picker without losing their first membership");
        }
        finally
        {
            window.Close();
            foreach (var (context,service) in peers) { service.Dispose(); context.Dispose(); }
            Dispatcher.UIThread.RunJobs();
            root.Delete(true);
        }
    }

    internal static void CheckWindowMotion(Action<bool,string> check)
    {
        using var networkFixture = new TestFriendNetwork();
        LocalizedShell("en-US","Social","Networks","Invite friends","I have an invite",check);
        LocalizedShell("zh-TW","社交","網路","我要邀請朋友","我有邀請碼",check);
    }

    static void LocalizedShell(string locale,string tab,string section,string invite,string join,Action<bool,string> check)
    {
        var folder = Directory.CreateTempSubdirectory("friends-shell-");
        var config = LocalState.Load(folder.FullName);
        config.Language = locale;
        config.HideRooms = config.HideServers = true;
        config.UpdateMode = 2;
        config.Theme = 0;
        config.Animations = true;
        File.WriteAllText(Path.Combine(folder.FullName,MainWindow.LauncherConsentFileName),"1");
        var window = new MainWindow(folder.FullName,config);
        void Pump(int duration,Func<bool>? until = null)
        {
            var clock = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                if (window.IsVisible) window.UpdateLayout();
                window.FriendsWindow?.UpdateLayout();
            window.DesktopNotices?.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (until?.Invoke() == true) return;
                Thread.Sleep(5);
            } while (clock.ElapsedMilliseconds < duration);
        }
        IEnumerable<Button> Buttons() => window.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible);
        bool HasTab() => Buttons().Any(x => x.Classes.Contains("chrome") && AutomationProperties.GetName(x) == tab);
        Window PopOut(bool interrupt = false)
        {
            Buttons().Single(x => x.Classes.Contains("friendPopOut")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var popup = window.FriendsWindow!;
            var root = (Grid)popup.Content!;
            // The initial animation callback can already have set a tiny nonzero opacity.
            check(popup.IsVisible && root.Opacity <= .01 && root.RenderTransformOrigin == RelativePoint.Center &&
                root.RenderTransform is TransformGroup { Children:[RotateTransform { Angle:< 0 },TranslateTransform { Y:> 0 }] },
                "network window starts transparent, tilted and offset " + locale);
            bool entering = false;
            Pump(2500,() =>
            {
                entering |= root.Opacity is > .1 and < 1 &&
                    root.RenderTransform is TransformGroup { Children:[RotateTransform,TranslateTransform] };
                return interrupt && entering || root.RenderTransform == null;
            });
            check(entering && popup.IsVisible,"network window has an intermediate entrance frame " + locale);
            if (!interrupt)
                check(root.Opacity == 1 && root.RenderTransform == null,"network window settles without a transform " + locale);
            return popup;
        }
        void Exit(Window popup,bool dock = false)
        {
            var root = (Grid)popup.Content!;
            double start = root.Opacity, peak = start;
            var initialPose = root.RenderTransform?.Value ?? Matrix.Identity;
            var clock = Stopwatch.StartNew();
            long closedAt = 0;
            int closes = 0;
            bool shrinking = false;
            popup.Closed += (_,_) => { closes++; closedAt = clock.ElapsedMilliseconds; };
            root.PropertyChanged += (_,change) =>
            {
                if (change.Property != Visual.OpacityProperty) return;
                peak = Math.Max(peak,root.Opacity);
                if (!shrinking && root.Opacity > 0 && root.Opacity < start &&
                    root.RenderTransform is TransformGroup { Children:[RotateTransform,TranslateTransform,ScaleTransform { ScaleX:< 1,ScaleY:< 1 }] })
                    shrinking = popup.IsVisible && window.FriendsWindow == popup && !HasTab();
            };
            if (dock || start < 1)
            {
                string caption = dock ? "Dock in launcher" : "關閉";
                popup.GetVisualDescendants().OfType<Button>().Single(x => x.Classes.Contains("chrome") && AutomationProperties.GetName(x) == caption)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            else
            {
                popup.Close();
                popup.Close();
            }
            check(popup.IsVisible && !root.IsHitTestVisible && window.FriendsWindow == popup && !HasTab() &&
                root.RenderTransform?.Value.Equals(initialPose) == true && Math.Abs(root.Opacity-start) < .001,
                "close retains the current frame and delays navigation " + locale);
            Pump(2500,() => window.FriendsWindow == null);
            if (start < 1) Pump(650); // Let any stale entrance timeout run after the interrupted close.
            check(shrinking && root.Opacity == 0 && peak <= start + .001,"exit shrinks and fades without a flash " + locale);
            check(closes == 1 && closedAt >= 150 && !popup.IsVisible && window.FriendsWindow == null,
                "floating window closes exactly once after its animation " + locale);
            check(HasTab(),"close restores Social tab " + locale);
        }
        try
        {
            window.SetRenderScaling(1);
            window.Show();
            Pump(850);
            check(!BetaVisible(window) && !BetaSaved(folder.FullName),"no Beta notice on startup " + locale);
            window.OpenPage("friends");
            Pump(950);
            AcknowledgeBeta(window,folder.FullName,locale,check);
            Pump(2500,() => !BetaVisible(window) && BetaSaved(folder.FullName));
            check(!BetaVisible(window) && BetaSaved(folder.FullName),"localized Beta acknowledgement saved " + locale);
            var visible = window.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible).ToList();
            check(visible.Any(x => x.Classes.Contains("chrome") && AutomationProperties.GetName(x) == tab) &&
                  visible.Single(x => x.Classes.Contains("side")).GetValue(AutomationProperties.NameProperty) == section &&
                  visible.Any(x => AutomationProperties.GetName(x) == invite && x.IsEffectivelyEnabled) &&
                  visible.Any(x => AutomationProperties.GetName(x) == join && x.IsEffectivelyEnabled),
                  "localized animated Friends with hidden rooms and servers " + locale);
            check(!window.Friends.Online && !SocialStorage.Exists(folder.FullName),"no startup listener " + locale);
            var popup = PopOut();
            check(window.FriendsWindow != null && !Buttons().Any(x => x.Classes.Contains("side") || AutomationProperties.GetName(x) == tab)
                  && Buttons().Any(x => x.Classes.Contains("chrome") && x.Classes.Contains("current") && AutomationProperties.GetName(x) == (locale == "en-US" ? "Play" : "啟動")),
                  "pop-out falls back to Home and hides the empty Social tab " + locale);
            Exit(popup);
            window.OpenPage("friends");
            Pump(950);
            check(!BetaVisible(window),"no repeat Beta notice when returning to Friends " + locale);
            if (locale == "en-US")
            {
                Exit(PopOut(),dock:true);
                bool Docked() => Buttons().Any(x => x.Classes.Contains("side") && x.Classes.Contains("current") &&
                    AutomationProperties.GetName(x) == section) && Buttons().Any(x => x.Classes.Contains("friendPopOut"));
                Pump(2500,Docked);
                check(Docked(),"animated docking returns to the network page");
            }
            else Exit(PopOut(interrupt:true));
        }
        finally
        {
            window.Close();
            Pump(350);
            folder.Delete(true);
        }
    }
}
