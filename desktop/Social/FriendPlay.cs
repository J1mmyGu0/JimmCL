using Avalonia.Controls;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    string JoinGameTitle => T("加入游戏","Join game","加入遊戲");
    string AskJoinTitle => T("申请加入","Request to join","申請加入");

    bool CanJoinFriend(Conversation chat) => chat.Joinable && Friends.Online && gamePresence.Count == 0;
    string FriendJoinLabel(Conversation chat) => chat.Joining != Guid.Empty ? T("等待中","Pending","等候中")
        : chat.RemoteJoin == FriendJoin.Ask ? AskJoinTitle : JoinGameTitle;

    void RequestFriendGame(string pin,Guid expectedWorld)
    {
        if (isLaunching || operation != null || gamePresence.Count != 0)
        {
            FriendHint(T("请先关闭当前游戏或等待任务完成。","Close your game or wait for the current task to finish.",
                "請先關閉目前遊戲或等待工作完成。"),HintKind.Blue);
            return;
        }
        if (Friends.Chats.TryGetValue(pin,out var member) && member.RemoteWorld == expectedWorld && Friends.RequestJoin(pin))
        {
            FriendError();
            if (Friends.Chats[pin].RemoteJoin == FriendJoin.Ask)
                FriendHint(T("申请已发送，等待房主同意。","Request sent. Waiting for the host.","申請已送出，等候房主同意。"),HintKind.Blue);
            return;
        }
        FriendError(T("暂时无法加入该成员的游戏，或请求仍在等待。","The game is unavailable or a request is pending.",
            "暫時無法加入該成員的遊戲，或請求仍在等待。"));
    }

    async Task ReplyFriendGame(string pin,Guid id,bool accept)
    {
        if (!Friends.Chats.TryGetValue(pin,out var member)) return;
        var connection = member.ConnectionId;
        var offered = Friends.HostedWorld;
        if (!Friends.TakeJoinRequest(pin,id)) return;
        if (!accept || Friends.LocalAddress is not { } local || gamePresence.CurrentRun?.World is not { } world)
        {
            Friends.JoinReply(pin,id,0);
            return;
        }
        long session = world.Session;
        int port = 0;
        try
        {
            port = await Task.Run(() => world.VerifiedPort(local),closing.Token);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { return; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        if (disposed || !Friends.SameConnection(pin,connection)) return;
        if (world != gamePresence.CurrentRun?.World || session != world.Session || !local.Equals(Friends.LocalAddress) ||
            offered != Friends.HostedWorld || !Friends.CanHost)
        {
            Friends.JoinReply(pin,id,0);
            return;
        }
        if (port != world.Port) port = 0;
        Friends.JoinReply(pin,id,port);
        if (port == 0)
            FriendHint(T("未检测到开放的世界。请在游戏里按 Esc，选择「对局域网开放」后让对方重试。",
                "No shared world detected. Press Esc in Minecraft, select Open to LAN and ask the other player to try again.",
                "未偵測到開放的世界。請在遊戲中按 Esc，選擇「開放至區域網路」後讓對方再試一次。"),HintKind.Blue);
    }

    async Task FollowFriendGame(string pin,string label,int port)
    {
        if (!Friends.Chats.TryGetValue(pin,out var member) || Friends.GameEndpoint(pin,port) is not { } endpoint) return;
        var connection = member.ConnectionId;
        var offered = member.RemoteWorld;
        void Validate()
        {
            if (disposed || !Friends.SameConnection(pin,connection) || member.Game != label ||
                member.RemoteWorld != offered || !endpoint.Equals(Friends.GameEndpoint(pin,port)))
                throw new InvalidOperationException(T("房主的网络连接或游戏状态已改变，请重新请求加入。",
                    "The host's network connection or game changed. Request to join again.",
                    "房主的網路連線或遊戲狀態已變更，請重新要求加入。"));
        }
        if (isLaunching || operation != null || gamePresence.Count > 0)
        {
            FriendHint(T("请先关闭当前游戏，再加入对方的世界。","Close your current game before joining.","請先關閉目前遊戲，再加入對方的世界。"),HintKind.Blue);
            return;
        }
        await Run(async token =>
        {
            var entries = await Task.Run(() => installedVersions.Scan(ctx.Root,false,token),token);
            Validate();
            var version = await ConfirmFriendVersionAsync(label,entries,ctx.Version,token);
            if (version == null) return;
            Validate();
            if (LaunchPolicy.OnlineOnly)
                LaunchPolicy.RequireOnline(await ctx.GetAccountAsync(token));
            // ResolveLaunchAsync validates the target version's offline name.
            // Selecting its mode here would also switch the version currently on Play.
            Validate();
            // Account refresh and game preparation may take several minutes.
            // Recheck the same network member's link just before spawning Java.
            var run = new LaunchRun
            {
                ValidateFriendConnection = async () => await Dispatcher.UIThread.InvokeAsync(Validate,DispatcherPriority.Normal,token)
            };
            await Launch(token,run,version.Id,endpoint);
        });
    }

    internal async Task<GameEngine.InstalledVersion?> ConfirmFriendVersionAsync(string label,
        IReadOnlyList<GameEngine.InstalledVersion> entries,string selected,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var compatible = entries.Where(v => !v.Invalid && GamePresence.Label(v.Minecraft,v.Loader) == label).ToArray();
        if (compatible.Length == 0)
            throw new InvalidOperationException(T($"请先安装与房主相同的游戏版本和加载器：{label}",
                $"Install the host's Minecraft version and loader first: {label}",
                $"請先安裝與房主相同的遊戲版本和載入器：{label}"));
        var chosen = compatible.FirstOrDefault(v => v.Id == selected) ?? (compatible.Length == 1 ? compatible[0] : null);
        var content = new StackPanel { Spacing = 8, Name = "FriendJoinVersionChoices" };
        content.Children.Add(DialogCaption(T($"房主的游戏：{label}",$"Host's game: {label}",$"房主的遊戲：{label}")));
        content.Children.Add(DialogCaption(T("选择要启动的本地实例，确认后加入对方的局域网世界。",
            "Choose a local instance to launch and join the host's LAN world.",
            "選取要啟動的本機實例，確認後加入對方的區域網路世界。")));
        string group = "friend-version-" + Guid.NewGuid().ToString("N");
        foreach (var version in compatible)
        {
            var option = new RadioButton
            {
                Content = version.Id, GroupName = group, IsChecked = version == chosen, Name = "FriendJoinVersion",
                ContentTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((text,_) => DialogCaption(text ?? ""))
            };
            option.IsCheckedChanged += (_,_) => { if (option.IsChecked == true) chosen = version; };
            content.Children.Add(option);
        }
        bool confirmed = await PromptAsync("",T("确认游戏版本","Confirm game version","確認遊戲版本"),
            T("启动并加入","Launch and join","啟動並加入"),[],content:content);
        token.ThrowIfCancellationRequested();
        return confirmed ? chosen : null;
    }

    Control FriendGameActions(string pin,Conversation chat,out Action refresh)
    {
        // Never apply a click to a different request queued since the last UI refresh.
        Guid displayedWorld = default, displayedInvite = default, displayedRequest = default;
        var join = Click(JoinGameTitle,() => RequestFriendGame(pin,displayedWorld));
        var invite = Click(T("邀请玩游戏","Invite to game","邀請玩遊戲"),() =>
        {
            if (gamePresence.CurrentRun?.World?.Port is not > 0)
            {
                FriendError(T("请先在游戏里按 Esc，选择「对局域网开放」。",
                    "Press Esc in Minecraft and select Open to LAN first.","請先在遊戲中按 Esc，選擇「開放至區域網路」。"));
                return;
            }
            if (Friends.InviteToGame(pin)) FriendError();
            else FriendError(T("暂时无法邀请，请检查连接和游戏状态。","Check your connection and game before inviting.",
                "暫時無法邀請，請檢查連線和遊戲狀態。"));
        });
        invite.Name = "InviteToGame";
        var invitation = FriendHelp("");
        var acceptInvite = Click(T("接受邀请","Accept invite","接受邀請"),() =>
        {
            if (isLaunching || operation != null || gamePresence.Count > 0)
            {
                FriendError(T("请先关闭当前游戏或等待任务完成。","Close your game or wait for the current task to finish.",
                    "請先關閉目前遊戲或等待工作完成。"));
                return;
            }
            if (Friends.RespondToGameInvite(pin,displayedInvite,true))
            {
                FriendError();
                if (chat.RemoteJoin == FriendJoin.Ask)
                    FriendHint(T("已请求加入，等待对方同意。","Join requested. Waiting for approval.","已要求加入，等待對方同意。"),HintKind.Blue);
            }
            else FriendError(T("邀请已过期或连接已中断。","The invite expired or the connection was lost.","邀請已過期或連線已中斷。"));
        });
        acceptInvite.Name = "AcceptGameInvite";
        acceptInvite.Classes.Add("primary");
        var ignore = Click(T("忽略","Ignore","忽略"),() =>
        {
            if (Friends.RespondToGameInvite(pin,displayedInvite,false)) FriendError();
        });
        ignore.Name = "IgnoreGameInvite";
        var accept = ActionButton(T("同意加入","Approve","同意加入"),() => ReplyFriendGame(pin,displayedRequest,true),true);
        var reject = ActionButton(T("拒绝","Decline","拒絕"),() => ReplyFriendGame(pin,displayedRequest,false));
        var request = FriendHelp("");
        var actions = Row(join,invite);
        var incoming = Row(invitation,acceptInvite,ignore);
        var approval = Row(request,accept,reject);
        var bar = Column(incoming,approval,actions);
        bar.Spacing = 0;
        bar.Margin = new Avalonia.Thickness(15,6,15,0);
        refresh = () =>
        {
            displayedWorld = chat.RemoteWorld;
            displayedInvite = chat.GameInvite;
            displayedRequest = chat.JoinRequest;
            incoming.IsVisible = chat.Online && chat.Invited;
            invitation.Text = T($"邀请你玩 {chat.Game}",$"Invited you to play {chat.Game}",$"邀請你玩 {chat.Game}");
            join.IsVisible = !incoming.IsVisible && CanJoinFriend(chat);
            join.Content = FriendJoinLabel(chat);
            join.IsEnabled = chat.Joining == Guid.Empty;
            approval.IsVisible = chat.Online && chat.JoinRequest != Guid.Empty;
            request.Text = T("该成员想加入你的游戏","Wants to join your game","該成員想加入你的遊戲");
            invite.IsVisible = !approval.IsVisible && chat.Online && Friends.CanHost;
            invite.IsEnabled = chat.InvitedUntil <= DateTimeOffset.UtcNow;
            invite.Content = invite.IsEnabled ? T("邀请玩游戏","Invite to game","邀請玩遊戲")
                : T("已发送邀请","Invite sent","已傳送邀請");
            actions.IsVisible = join.IsVisible || invite.IsVisible;
            bar.IsVisible = actions.IsVisible || approval.IsVisible || incoming.IsVisible;
        };
        return bar;
    }
}
