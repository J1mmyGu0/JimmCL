using Avalonia.Controls;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    string JoinGameTitle => T("加入游戏","Join game","加入遊戲");
    string AskJoinTitle => T("请求加入","Request to join","請求加入");

    void RequestFriendGame(string pin)
    {
        if (Friends.RequestJoin(pin)) return;
        FriendError(T("暂时无法加入该成员的游戏，或请求仍在等待。","The game is unavailable or a request is pending.",
            "暫時無法加入該成員的遊戲，或請求仍在等待。"));
    }

    async Task ReplyFriendGame(string pin,Guid id,bool accept)
    {
        var network = Friends.ActiveNetwork;
        if (!Friends.TakeJoinRequest(pin,id)) return;
        if (!accept || Friends.LocalAddress is not { } local || gamePresence.CurrentRun?.World is not { } world)
        {
            Friends.JoinReply(pin,id,0);
            return;
        }
        int port = 0;
        try
        {
            port = await Task.Run(() => world.VerifiedPort(local),closing.Token);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { return; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        if (disposed || Friends.ActiveNetwork != network) return;
        if (world != gamePresence.CurrentRun?.World || !local.Equals(Friends.LocalAddress) ||
            Friends.Game.Length == 0 || Friends.Profile?.Join is not (FriendJoin.Ask or FriendJoin.Open))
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
        var network = Friends.ActiveNetwork;
        if (isLaunching || operation != null || gamePresence.Count > 0)
        {
            FriendHint(T("请先关闭当前游戏，再加入对方的世界。","Close your current game before joining.","請先關閉目前遊戲，再加入對方的世界。"),HintKind.Blue);
            return;
        }
        await Run(async token =>
        {
            var entries = await Task.Run(() => installedVersions.Scan(ctx.Root,false,token),token);
            var compatible = entries.Where(v => !v.Invalid && GamePresence.Label(v.Minecraft,v.Loader) == label).ToArray();
            var version = compatible.FirstOrDefault(v => v.Id == ctx.Version) ?? (compatible.Length == 1 ? compatible[0] : null);
            if (version == null)
                throw new InvalidOperationException(T("请先安装与房主相同的游戏版本。如果有多个同版本实例，请先选中要使用的实例。",
                    "Install the host's version. If several instances match, select the one to use first.",
                    "請先安裝與房主相同的遊戲版本。如果有多個同版本實例，請先選取要使用的實例。"));
            if (ctx.Account.Type == "legacy" && !ctx.Accounts.HasProfile)
                ctx.Accounts.UseOffline(S.OfflineName);
            var unavailable = T("房主的网络连接或游戏状态已改变，请重新请求加入。",
                "The host's network connection or game changed. Request to join again.",
                "房主的網路連線或遊戲狀態已變更，請重新要求加入。");
            if (Friends.ActiveNetwork != network) throw new InvalidOperationException(unavailable);
            var endpoint = Friends.GameEndpoint(pin,port) ?? throw new InvalidOperationException(unavailable);
            // Account refresh and game preparation may take several minutes.
            // Recheck the same network member's link just before spawning Java.
            var run = new LaunchRun
            {
                ValidateFriendConnection = async () => await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (disposed || Friends.ActiveNetwork != network || Friends.Chats.GetValueOrDefault(pin)?.Game != label ||
                        !endpoint.Equals(Friends.GameEndpoint(pin,port)))
                        throw new InvalidOperationException(unavailable);
                },DispatcherPriority.Normal,token)
            };
            await Launch(token,run,version.Id,endpoint);
        });
    }

    Control FriendGameActions(string pin,Conversation chat,out Action refresh)
    {
        var join = Click(JoinGameTitle,() => RequestFriendGame(pin));
        var accept = ActionButton(T("同意加入","Approve","同意加入"),() => ReplyFriendGame(pin,chat.JoinRequest,true),true);
        var reject = ActionButton(T("拒绝","Decline","拒絕"),() => ReplyFriendGame(pin,chat.JoinRequest,false));
        var request = FriendHelp("");
        var bar = Row(join,request,accept,reject);
        bar.Margin = new Avalonia.Thickness(15,6,15,0);
        refresh = () =>
        {
            join.IsVisible = chat.Online && chat.Game.Length > 0 && chat.RemoteJoin != FriendJoin.Closed;
            join.Content = chat.RemoteJoin == FriendJoin.Ask ? AskJoinTitle : JoinGameTitle;
            request.IsVisible = accept.IsVisible = reject.IsVisible = chat.Online && chat.JoinRequest != Guid.Empty;
            request.Text = T("该成员想加入你的游戏","Wants to join your game","該成員想加入你的遊戲");
            bar.IsVisible = join.IsVisible || request.IsVisible;
        };
        return bar;
    }
}
