using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Control ChatPage(Contact member) => ConversationPage(Friends.Chats[member.Code.Pin],member.Code);

    Control GroupPage() => ConversationPage(Friends.Group,null);

    static void BindChatInput(TextBox input,Action send)
    {
        // A multiline TextBox consumes Enter before a regular KeyDown handler runs.
        input.AcceptsReturn = false;
        input.TextWrapping = TextWrapping.NoWrap;
        bool enterDown = false;
        input.KeyDown += (_,e) =>
        {
            if (e.Key != Key.Enter) return;
            bool repeat = enterDown;
            enterDown = true;
            if (input.FindDescendantOfType<TextPresenter>()?.PreeditText is { Length: > 0 }) return;
            e.Handled = true;
            if (!repeat && e.KeyModifiers == KeyModifiers.None) send();
        };
        input.KeyUp += (_,e) => { if (e.Key == Key.Enter) enterDown = false; };
        input.LostFocus += (_,_) => enterDown = false;

        // Avalonia truncates single-line input at the first newline, including on paste.
        input.AddHandler(InputElement.TextInputEvent,(_,e) =>
        {
            if (e.Text is "\r" or "\n" or "\r\n") e.Handled = true;
            else if (e.Text != null) e.Text = SocialService.SingleLine(e.Text);
        },RoutingStrategies.Tunnel);
        input.PastingFromClipboard += async (_,e) =>
        {
            e.Handled = true;
            var owner = TopLevel.GetTopLevel(input);
            if (owner?.Clipboard is not { } clipboard) return;
            string? text;
            try { text = await clipboard.TryGetTextAsync(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return; }
            if (text is { Length: > 0 } && TopLevel.GetTopLevel(input) == owner)
                input.SelectedText = SocialService.SingleLine(text);
        };
    }

    Control ConversationPage(Conversation chat,FriendCode? peer)
    {
        var back = ChromeButton(T("返回","Back","返回"),"BtnTitleInner",FriendsBack,15.6);
        var status = SnowText("",12);
        var title = SnowText("",15);
        title.FontWeight = FontWeight.SemiBold;
        Grid headerRow;
        Action? refreshGame = null;
        Control? gameActions = null;
        if (peer == null)
        {
            var groupIcon = FriendsGlyph(24);
            groupIcon.Foreground = Brushes.White;
            headerRow = D.Line("36,40,*,Auto",back,groupIcon,Words(title,status),FriendWindowActions());
        }
        else
        {
            var options = ChromeButton(ManageTitle,"BtnTitleSelect3",() => ShowFriends(FriendScreen.Manage,peer.Pin),17);
            headerRow = D.Line("36,44,*,Auto,Auto",back,FriendHead(peer,32),Words(title,status),options,FriendWindowActions());
            ToolTip.SetTip(title,peer.CheckDigits);
            gameActions = FriendGameActions(peer.Pin,chat,out refreshGame);
        }
        headerRow.Height = 66;
        headerRow.Margin = new Thickness(9,0,12,0);
        var privacy = FriendHelp("");
        privacy.FontSize = 12;
        privacy.TextAlignment = TextAlignment.Center;
        privacy.Margin = new Thickness(15,12,15,0);
        var lines = new StackPanel { Spacing = 13, Margin = new Thickness(16,12,16,16) };
        var scroll = new ScrollViewer { Name = peer == null ? "GroupTranscript" : "FriendTranscript", Content = lines };
        var input = Field(SocialService.SingleLine(chat.Draft));
        input.Name = peer == null ? "GroupMessageInput" : "FriendMessageInput";
        input.MaxLength = 2000;
        input.MinWidth = 0;
        input.Height = 34;
        input.VerticalContentAlignment = VerticalAlignment.Center;
        input.Margin = new Thickness(0,0,9,0);
        bool AtBottom() => scroll.Offset.Y >= scroll.Extent.Height-scroll.Viewport.Height-10;

        void Send()
        {
            string message = input.Text?.Trim() ?? "";
            if (message.Length == 0 || !chat.Online) return;
            bool sent = peer == null ? Friends.SendGroup(message) : Friends.Send(peer.Pin,message);
            if (!sent)
            {
                FriendError(T("未发送，请检查连接和消息内容。","Not sent. Check the connection and message.","未傳送，請檢查連線及訊息內容。"));
                return;
            }
            FriendError();
            input.Text = "";
            input.Focus();
        }
        var send = Click(T("发送","Send","傳送"),Send);
        send.Classes.Add("primary");
        send.Height = 34;
        send.VerticalAlignment = VerticalAlignment.Bottom;
        BindChatInput(input,Send);
        input.TextChanging += (_,_) =>
        {
            var value = input.Text ?? "";
            chat.Draft = SocialService.SingleLine(value);
            if (chat.Draft != value) input.Text = chat.Draft;
            send.IsEnabled = chat.Online && !string.IsNullOrWhiteSpace(chat.Draft);
        };

        var composer = D.Line("*,Auto",input,send);
        composer.Margin = new Thickness(15,9,15,15);
        var controls = gameActions == null ? VerticalRows("Auto,*,Auto",privacy,scroll,composer)
            : VerticalRows("Auto,Auto,*,Auto",privacy,gameActions,scroll,composer);
        var rendered = new List<ChatLine>();
        void Refresh()
        {
            if (peer == null)
            {
                if (GroupVisible()) chat.Unread = 0;
                var members = Friends.Profile?.Contacts ?? [];
                int online = members.Count(c => Friends.Chats.GetValueOrDefault(c.Code.Pin)?.Online == true) +
                    (Friends.Online ? 1 : 0);
                int total = members.Length + 1;
                title.Text = Friends.ActiveNetwork?.Name ?? T("群聊","Group chat","群組聊天");
                ToolTip.SetTip(title,title.Text);
                status.Text = T($"群聊 · {online} 人在线 / {total} 名成员",$"Group chat · {online}/{total} online",
                    $"群組聊天 · {online} 人上線 / {total} 名成員");
                status.Foreground = PresenceBrush(Friends.Online,"",true);
                privacy.Text = chat.Online
                    ? T("端到端加密 · 仅发给在线成员 · 退出后清空","End-to-end encrypted · Online members only · Cleared on exit",
                        "端對端加密 · 僅傳送給線上成員 · 離開後清空")
                    : Friends.Online
                        ? T("其他成员上线后即可发送消息。","Send a message when another member comes online.","其他成員上線後即可傳送訊息。")
                        : T("连接网络后即可参与群聊。","Connect to the network to chat.","連線至網路後即可參與群組聊天。");
            }
            else
            {
                if (ChatVisible(peer.Pin)) chat.Unread = 0;
                status.Text = StatusOf(chat);
                title.Text = Friends.NameOf(peer);
                refreshGame?.Invoke();
                title.Foreground = status.Foreground = PresenceBrush(chat.Online,chat.Game,true);
                privacy.Text = chat.Online
                    ? T("端到端加密 · 消息仅保留到退出启动器","End-to-end encrypted · Messages clear on exit",
                        "端對端加密 · 訊息僅保留到退出啟動器")
                    : T("请确认双方已上线并加入同一网络。","Check that both members are online in the same network.",
                        "請確認雙方已上線並加入同一網路。");
            }
            input.PlaceholderText = chat.Online ?
                T("输入消息，按 Enter 发送","Message · Enter to send","輸入訊息，按 Enter 傳送")
                : T("离线时可保留草稿","Write a draft while offline","離線時可保留草稿");
            send.IsEnabled = chat.Online && !string.IsNullOrWhiteSpace(input.Text);
            if (rendered.SequenceEqual(chat.Lines)) return;
            bool follow = rendered.Count == 0 || AtBottom() ||
                chat.Lines.LastOrDefault() is { Receipt: not Receipt.Incoming } last && last.Id != rendered[^1].Id;
            if (rendered.Count > 0 && (chat.Lines.Count == 0 || rendered[0].Id != chat.Lines[0].Id))
            {
                int removed = chat.Lines.Count == 0 ? rendered.Count : rendered.FindIndex(x => x.Id == chat.Lines[0].Id);
                if (removed < 0) removed = rendered.Count;
                rendered.RemoveRange(0,removed);
                lines.Children.RemoveRange(0,removed);
            }
            for (int i = 0; i < chat.Lines.Count; i++)
            {
                var entry = chat.Lines[i];
                if (i == rendered.Count)
                {
                    lines.Children.Add(MessageLine(entry,peer));
                    rendered.Add(entry);
                }
                else if (rendered[i] != entry)
                {
                    lines.Children[i] = MessageLine(entry,peer);
                    rendered[i] = entry;
                }
            }
            if (follow) Dispatcher.UIThread.Post(scroll.ScrollToEnd,DispatcherPriority.Loaded);
        }
        refreshFriends = Refresh;
        controls.AttachedToVisualTree += (_,_) =>
        {
            chat.Unread = 0;
            Dispatcher.UIThread.Post(() =>
            {
                scroll.ScrollToEnd();
                if (input.IsEffectivelyVisible) input.Focus();
            },DispatcherPriority.Loaded);
        };
        return FriendSurface(headerRow,controls);
    }

    Grid MessageLine(ChatLine line,FriendCode? peer)
    {
        bool incoming = line.Receipt == Receipt.Incoming;
        var sender = incoming ? peer ?? Friends.Profile?.Contacts.FirstOrDefault(c => c.Code.Pin == line.AuthorPin)?.Code : null;
        var face = incoming && sender == null ? Face(0,28) : FriendHead(sender,28);
        face.VerticalAlignment = VerticalAlignment.Top;
        var delivery = line.Receipt switch
        {
            Receipt.Incoming => peer == null ? line.AuthorName : Friends.NameOf(peer),
            Receipt.Unconfirmed when peer == null => T("有成员未收到","Some members missed this message","有成員未收到"),
            _ when peer == null => T("已发送","Sent","已傳送"),
            Receipt.Pending => T("等待回执","Awaiting receipt","等待回執"),
            Receipt.Delivered => T("已送达","Delivered","已送達"),
            _ => T("未确认送达","Unconfirmed","未確認送達")
        };
        var align = incoming ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        var time = D.Caption(incoming ? $"{delivery}   {line.Time:t}" : $"{line.Time:t}   {delivery}",11,true);
        time.HorizontalAlignment = align;
        var message = new SelectableTextBlock { Text = line.Text, TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        var bubble = new Border
        {
            Background = incoming ? Ink("#F5F5F5") : (IBrush)Application.Current!.Resources["ColorBrush7"]!,
            CornerRadius = new(5), HorizontalAlignment = align, Padding = new Thickness(11,7), Child = message
        };
        var content = Words(time,bubble);
        content.Spacing = 4;
        content.Margin = new Thickness(incoming ? 0 : 34,0,incoming ? 34 : 0,0);
        return incoming ? D.Line("42,*",face,content) : D.Line("*,42",content,face);
    }
}
