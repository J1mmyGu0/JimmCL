using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Social;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Only keep a parsed invite in memory while the user checks the connection.
    // Never save arbitrary text (e.g. a Radmin password) in settings or history.
    FriendInvitation? networkInviteDraft;
    void ClearNetworkInviteDraft() => networkInviteDraft = null;

    void FocusNetworkCode() => Dispatcher.UIThread.Post(() =>
    {
        if (disposed) return;
        var field = friendContent.GetVisualDescendants().OfType<TextBox>()
            .FirstOrDefault(t => t.Name == "NetworkCode" && t.IsEffectivelyVisible);
        field?.BringIntoView();
        field?.Focus();
        field?.SelectAll();
    },DispatcherPriority.Loaded);

    Control JoinNetworkForm(bool guided)
    {
        if (!RadminPlatform.Current.Supported) return RadminConnectionCard(false);
        var help = FriendHelp(T("粘贴群主发来的 JNET1- 开头的 JimmCL 邀请码。网络名和密码只在小蓝盾（Radmin LAN）里输入。",
            "Paste the group owner’s JimmCL invite starting with JNET1-. Enter the network name and password only in Radmin LAN (the blue shield).",
            "貼上群主傳來的 JNET1- 開頭的 JimmCL 邀請碼。網路名稱和密碼只在小藍盾（Radmin LAN）裡輸入。"));
        var code = Field(networkInviteDraft?.Code ?? "",T("粘贴 JimmCL 邀请码","Paste a JimmCL invite","貼上 JimmCL 邀請碼"));
        code.Name = "NetworkCode";
        code.MaxLength = 520;
        code.MinWidth = 0;
        code.IsUndoEnabled = false;
        var preview = Text("");
        preview.Name = "NetworkCodePreview";
        var error = Text("");
        error.Name = "NetworkCodeError";
        error.Foreground = Ink("#B32C30");
        string joinText = T("加入群组","Join group","加入群組");
        var join = new Button { Name = "JoinNetwork", Content = joinText, IsEnabled = false };
        join.Classes.Add("primary");
        var check = Click(T("检查连接","Check connection","檢查連線"),() => ShowConnectionHelp(false));
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { join,check } };
        var card = SocialCard(T("加入 JimmCL 群组","Join a JimmCL group","加入 JimmCL 群組"),help,code,preview,error,actions);

        CancellationTokenSource? pending = null;
        var expiry = new DispatcherTimer();
        string failure = "";
        bool attached = false, online = Friends.Online;
        void Validate()
        {
            if (disposed || !attached || pending != null) return;
            expiry.Stop();
            var now = DateTimeOffset.UtcNow;
            var text = code.Text?.Trim() ?? "";
            var offer = FriendInvitation.Open(text,now,out bool expired);
            bool own = offer != null && offer.Contact.Pin == Friends.Pin;
            networkInviteDraft = own ? null : offer;
            preview.IsVisible = networkInviteDraft != null;
            if (networkInviteDraft is { } draft)
            {
                preview.Text = T($"待核对 · 群名 {draft.Network.Name} · 邀请人 {draft.Contact.Name}",
                    $"Please verify · Group {draft.Network.Name} · Invited by {draft.Contact.Name}",
                    $"待核對 · 群名 {draft.Network.Name} · 邀請人 {draft.Contact.Name}");
                expiry.Interval = draft.Expires - now + TimeSpan.FromMilliseconds(1);
                expiry.Start();
            }
            else preview.Text = "";

            online = Friends.Online;
            string message = "";
            if (expired)
                message = T("邀请码已过期，请让群主重新发送。","This invite expired. Ask the owner for a new one.","邀請碼已過期，請讓群主重新傳送。");
            else if (text.Length > 0 && offer == null)
                message = T("邀请码格式不对，请完整复制以 JNET1- 开头的那一串。","Copy the entire invite starting with JNET1-.",
                    "邀請碼格式不對，請完整複製以 JNET1- 開頭的那一串。");
            else if (own)
                message = T("这是你自己的邀请码，请粘贴其他群主发来的邀请码。","This is your invite. Paste one from another group owner.",
                    "這是你自己的邀請碼，請貼上其他群主傳來的邀請碼。");
            else if (offer != null && Friends.Profile is { } profile && profile.Others.Length >= SocialProfile.MaxGroups-1 &&
                Friends.ActiveNetwork?.Id != offer.Network.Id && !profile.Others.Any(n => n.Info.Id == offer.Network.Id))
                message = T("最多可保存 25 个群组。","You can save up to 25 groups.","最多可儲存 25 個群組。");
            else if (!online)
                message = T("连接尚未就绪。请点「检查连接」，确认已在小蓝盾加入群主的网络。",
                    "Select Check connection and make sure you joined the owner’s network in Radmin LAN.",
                    "連線尚未就緒。請按「檢查連線」，確認已在小藍盾加入群主的網路。");
            join.IsEnabled = offer != null && message.Length == 0;
            error.Text = message.Length > 0 ? message : failure;
            error.IsVisible = !string.IsNullOrEmpty(error.Text);
        }

        async Task Submit()
        {
            if (!attached || pending != null || disposed || !card.IsEffectivelyVisible) return;
            Validate();
            if (!join.IsEnabled || networkInviteDraft is not { } offer) return;
            using var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            request.CancelAfter(TimeSpan.FromSeconds(15));
            pending = request;
            expiry.Stop();
            code.IsReadOnly = true;
            check.IsEnabled = join.IsEnabled = error.IsVisible = false;
            join.Content = T("正在加入…","Joining…","正在加入…");
            bool joined = false, timedOut = false;
            try { joined = await Friends.EnrollAsync(offer,request.Token); }
            catch (Exception e)
            {
                // The transport has a shorter deadline. Never show raw network or key-store errors.
                timedOut = e is OperationCanceledException or TimeoutException or
                    System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.TimedOut };
            }
            if (pending != request || disposed || closing.IsCancellationRequested) return;
            pending = null;
            if (joined)
            {
                ClearNetworkInviteDraft();
                ShowFriends(FriendScreen.List);
                FriendHint(T($"已加入 {offer.Network.Name}",$"Joined {offer.Network.Name}",$"已加入 {offer.Network.Name}"),HintKind.Green);
                return;
            }
            failure = timedOut || request.IsCancellationRequested
                ? T("连接超时。请确认群主在线，双方已加入同一个小蓝盾网络，再重试。",
                    "Timed out. Make sure the owner is online and you are in the same Radmin LAN network, then retry.",
                    "連線逾時。請確認群主在線，雙方已加入同一個小藍盾網路，再重試。")
                : T("加入失败。请检查连接，确认群主在线、群未满，并向群主索取最新邀请码。",
                    "Check the connection, ask the owner to confirm the group has room and request a fresh invite.",
                    "加入失敗。請檢查連線，確認群主在線、群未滿，並向群主索取最新邀請碼。");
            code.IsReadOnly = false;
            check.IsEnabled = true;
            join.Content = joinText;
            Validate();
        }

        void RefreshConnection()
        {
            if (online != Friends.Online) Validate();
        }
        code.TextChanging += (_,_) => { failure = ""; Validate(); };
        expiry.Tick += (_,_) => Validate();
        join.Click += async (_,_) => await Submit();
        code.KeyDown += (_,e) =>
        {
            if (e.Key != Key.Enter || !join.IsEffectivelyEnabled) return;
            e.Handled = true;
            join.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        card.AttachedToVisualTree += (_,_) =>
        {
            attached = true;
            Friends.Changed += RefreshConnection;
            Validate();
            if (guided) FocusNetworkCode();
        };
        card.DetachedFromVisualTree += (_,_) =>
        {
            attached = false;
            Friends.Changed -= RefreshConnection;
            expiry.Stop();
            var request = pending;
            pending = null;
            request?.Cancel();
            code.IsReadOnly = false;
            check.IsEnabled = true;
            join.Content = joinText;
        };
        return card;
    }
}
