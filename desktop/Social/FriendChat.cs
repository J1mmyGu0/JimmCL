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

    Control ChatPage(Contact member)
    {
        var peer = member.Code;
        var chat = Friends.Chats[peer.Pin];
        var back = ChromeButton(T("返回","Back","返回"),"BtnTitleInner",FriendsBack,15.6);
        var status = SnowText("",12);
        var title = SnowText("",15);
        title.FontWeight = FontWeight.SemiBold;
        var options = ChromeButton(ManageTitle,"BtnTitleSelect3",() => ShowFriends(FriendScreen.Manage,peer.Pin),17);
        var headerRow = D.Line("36,44,*,Auto,Auto",back,FriendHead(peer,32),Words(title,status),options,FriendWindowActions());
        ToolTip.SetTip(title,peer.CheckDigits);
        var gameActions = FriendGameActions(peer.Pin,chat,out var refreshGame);
        headerRow.Height = 66;
        headerRow.Margin = new Thickness(9,0,12,0);
        var privacy = FriendHelp("");
        privacy.FontSize = 12;
        privacy.TextAlignment = TextAlignment.Center;
        privacy.Margin = new Thickness(15,12,15,0);
        var lines = new StackPanel { Spacing = 13, Margin = new Thickness(16,12,16,16) };
        var scroll = new ScrollViewer { Name = "FriendTranscript", Content = lines };
        var input = Field(SocialService.SingleLine(chat.Draft));
        input.Name = "FriendMessageInput";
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
            if (!Friends.Send(peer.Pin,message))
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
        var controls = VerticalRows("Auto,Auto,*,Auto",privacy,gameActions,scroll,composer);
        var history = T($"本机加密保存最近 {Conversation.HistoryLimit} 条消息，退出后仍可查看",
            $"The last {Conversation.HistoryLimit} messages stay encrypted on this device.",
            $"本機加密儲存最近 {Conversation.HistoryLimit} 則訊息，離開後仍可查看");
        var historyError = T("本机私聊记录暂时无法读写，退出后可能丢失消息。",
            "Chat history is unavailable on this device. Messages may be lost when you exit.",
            "本機私聊紀錄暫時無法讀寫，離開後可能遺失訊息。");
        var rendered = new List<ChatLine>();
        void Refresh()
        {
            if (ChatVisible(peer.Pin)) chat.Unread = 0;
            status.Text = StatusOf(chat);
            title.Text = Friends.NameOf(peer);
            refreshGame();
            title.Foreground = status.Foreground = PresenceBrush(chat.Online,chat.Game,true);
            privacy.Text = (chat.Online
                ? T("端到端加密","End-to-end encrypted","端對端加密")
                : T("请确认双方已上线并加入同一网络。","Check that both members are online in the same network.",
                    "請確認雙方已上線並加入同一網路。")) + "\n" + (chat.HistoryUnavailable ? historyError : history);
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

    internal static string ChatTimestamp(DateTime sent,DateTime today) =>
        sent.Date == today.Date ? sent.ToString("t") :
        sent.Year == today.Year ? $"{sent:MM-dd} {sent:t}" : $"{sent:yyyy-MM-dd} {sent:t}";

    Grid MessageLine(ChatLine line,FriendCode peer)
    {
        bool incoming = line.Receipt == Receipt.Incoming;
        var face = FriendHead(incoming ? peer : null,28);
        face.VerticalAlignment = VerticalAlignment.Top;
        var delivery = line.Receipt switch
        {
            Receipt.Incoming => Friends.NameOf(peer),
            Receipt.Pending => T("等待回执","Awaiting receipt","等待回執"),
            Receipt.Delivered => T("已送达","Delivered","已送達"),
            _ => T("未确认送达","Unconfirmed","未確認送達")
        };
        var align = incoming ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        var timestamp = ChatTimestamp(line.Time,DateTime.Today);
        var time = D.Caption(incoming ? $"{delivery}   {timestamp}" : $"{timestamp}   {delivery}",11,true);
        time.HorizontalAlignment = align;
        var message = new SelectableTextBlock { Text = line.Text, TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        var bubble = new Border
        {
            Background = incoming ? Ink("#292E36") : (IBrush)Application.Current!.Resources["ColorBrush7"]!,
            CornerRadius = new(5), HorizontalAlignment = align, Padding = new Thickness(11,7), Child = message
        };
        var content = Words(time,bubble);
        content.Spacing = 4;
        content.Margin = new Thickness(incoming ? 0 : 34,0,incoming ? 34 : 0,0);
        return incoming ? D.Line("42,*",face,content) : D.Line("*,42",content,face);
    }
}
