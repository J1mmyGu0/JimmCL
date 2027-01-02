using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private TerracottaIntegration.RoomState room = new();
    private bool roomActive, polling, leaving;
    private string? hostId;
    private string invite = "";
    private CancellationTokenSource? entering;
    private int roomGeneration;
    private string? roomError;
    private string? roomProgress;

    public Control Rooms()
    {
        var nickname = Edit(context.Settings.LinkPlayerName, 155);
        nickname.PlaceholderText = T("联机昵称（可选）", "Nickname (optional)", "連線暱稱（選填）");
        nickname.MaxLength = 32;
        var mark = Glyph("M1 3 H11 V11 H1Z M13 3 H23 V11 H13Z M1 13 H6 V21 H1Z M8 13 H16 V21 H8Z M18 13 H23 V21 H18Z", 32, Blue);
        var title = Text(T("Terracotta 陶瓦联机", "Terracotta", "Terracotta 陶瓦連線"), 15);
        title.FontWeight = FontWeight.SemiBold;
        title.LineHeight = 18;
        var credits = Link(ActionButton("", () => Open("https://github.com/burningtnt/Terracotta")), 17);
        credits.Content = Text(T("© Burning_TNT 及贡献者", "© Burning_TNT and contributors", "© Burning_TNT 及貢獻者"));
        ToolTip.SetTip(credits, "Terracotta " + TerracottaIntegration.CoreVersion + " · AGPL-3.0 + IPC exception");
        var header = Surface(Line("Auto,*,Auto", 14, mark, Column(1, title, credits), nickname), new Thickness(22, 15));
        var code = Edit(invite);
        code.PlaceholderText = T("输入房间码或粘贴邀请消息", "Enter room code or paste an invitation", "輸入房間碼或貼上邀請訊息");
        code.MaxLength = 4096;
        code.TextChanged += (_, _) => invite = code.Text ?? "";
        var paste = Sized(ButtonFor(T("粘贴", "Paste", "貼上"), async () =>
        {
            var clipboard = TopLevel.GetTopLevel(code)?.Clipboard;
            if (clipboard != null && await clipboard.TryGetTextAsync() is { } text) code.Text = text.Trim();
            else Status(T("无法读取剪贴板，请手动输入邀请码", "Enter the invite code manually.", "無法讀取剪貼簿，請手動輸入邀請碼"));
        }), 76);
        string joinTitle = T("加入房间", "Join room", "加入房間");
        string createTitle = T("创建房间", "Create room", "建立房間");
        async Task Connect(bool join)
        {
            if (entering != null || roomActive || leaving) return;
            string? value = null;
            if (join)
            {
                value = TerracottaIntegration.NormalizeCode(code.Text ?? "");
                if (value == null)
                {
                    Status(T("房间码无效，请重新复制好友的邀请消息", "Invalid room code. Copy the invitation again.", "房間碼無效，請重新複製好友的邀請訊息"));
                    return;
                }
                code.Text = value;
            }
            context.Settings.LinkPlayerName = (nickname.Text ?? "").Trim();
            context.Save();
            await StartRoomAsync(value);
        }
        var join = Sized(ButtonFor(joinTitle, () => Connect(true)), 108, Blue);
        code.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            try { await Connect(true); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Status(ex.Message); }
        };
        var host = Sized(ButtonFor(createTitle, () => Connect(false)), 140, Blue);
        var servers = Sized(ActionButton(T("管理服务器", "Manage servers", "管理伺服器"), () => context.Navigate("servers")));
        servers.IsVisible = !context.Window.Hidden("servers");
        var guide = Text(T("进入单人世界，按 Esc 选择「对局域网开放」。创建房间后，把房间码发给好友。",
            "In a singleplayer world, press Esc and select Open to LAN. Create a room and share the code with your friends.",
            "進入單人世界，按 Esc 選擇「開放至區域網路」。建立房間後，把房間碼傳給好友。"));
        guide.LineHeight = 21;
        var idle = Column(15, Card(joinTitle, Line("*,Auto,Auto", 12, code, paste, join)),
            Card(createTitle, Column(12, guide, Row(host, servers))));
        var state = Text("");
        state.LineHeight = 21;
        var ticket = Edit();
        ticket.IsReadOnly = true;
        ticket.Height = 30;
        ticket.FontSize = 15;
        var members = Text("");
        string cancel = T("取消", "Cancel", "取消");
        var leave = Sized(ButtonFor(cancel, LeaveRoomAsync));
        var copy = Sized(Copy("", ticket, () => ticket.Text), 135, Blue);
        var result = Line("*,Auto", 14, ticket, copy);
        var session = Card(T("连接状态", "Connection", "連線狀態"), Column(12, state, result, members, leave));
        string tip = T("首次连接会自动下载并校验陶瓦联机。联机期间请保持启动器运行。",
            "Terracotta is downloaded and verified on first use. Keep the launcher running while connected.",
            "首次連線會自動下載並驗證陶瓦連線。連線期間請保持啟動器執行。");
        var note = Text(tip, 12);
        note.Opacity = 0.7;
        note.Margin = new Thickness(3, 0);
        var view = Page(header, idle, session, note);

        void Refresh()
        {
            bool active = entering != null || roomActive || leaving;
            session.IsVisible = active;
            idle.IsVisible = nickname.IsEnabled = !active;
            note.Text = roomError ?? tip;
            state.Text = leaving ? T("正在断开连接……", "Disconnecting…", "正在中斷連線……")
                : entering != null ? roomProgress ?? T("正在准备陶瓦联机……", "Preparing Terracotta…", "正在準備陶瓦連線……") : DescribeRoom();
            bool hosting = room.State == "host-ok", joined = room.State == "guest-ok";
            var value = hosting ? room.Room : joined ? room.Address : "";
            if (ticket.Text != value) ticket.Text = value;
            result.IsVisible = !string.IsNullOrEmpty(value);
            members.IsVisible = (hosting || joined) && room.Players is { Length: > 0 };
            members.Text = members.IsVisible ? T("房间成员", "Members", "房間成員") + "  ·  " + string.Join("  /  ", room.Players) : "";
            copy.Content = hosting ? T("复制房间码", "Copy code", "複製房間碼") : T("复制地址", "Copy address", "複製位址");
            leave.Content = hosting ? T("关闭房间", "Close room", "關閉房間") : joined ? T("退出房间", "Leave room", "離開房間") : cancel;
            leave.IsEnabled = !leaving;
        }
        Refresh();
        view.AttachedToVisualTree += (_, _) =>
        {
            if (entering == null && !roomActive && !leaving) nickname.Text = context.Settings.LinkPlayerName;
            updateRoom = Refresh;
            servers.IsVisible = !context.Window.Hidden("servers");
            view.Offset = default;
            Refresh();
        };
        view.DetachedFromVisualTree += (_, _) => { if (updateRoom == Refresh) updateRoom = null; };
        return view;
    }

    private string DescribeRoom() => room.State switch
    {
        "host-scanning" when hostId != null => T("正在连接本机服务器……", "Connecting to the local server…", "正在連接本機伺服器……"),
        "host-scanning" => T("正在寻找局域网世界，请在游戏中选择「对局域网开放」。", "Looking for a LAN world. Select Open to LAN in the game.", "正在尋找區域網路世界，請在遊戲中選擇「開放至區域網路」。"),
        "host-starting" => T("已找到世界，正在创建房间……", "World found. Creating room…", "已找到世界，正在建立房間……"),
        "host-ok" => T("房间已创建，将房间码发给好友即可加入。", "Room created. Share the room code with friends.", "房間已建立，將房間碼傳給好友即可加入。"),
        "guest-starting" or "guest-connecting" => T("正在连接房主……", "Connecting to host…", "正在連接房主……"),
        "guest-ok" => T("已加入房间，在游戏的「多人游戏」中选择局域网世界，或使用下方地址直接连接。",
            "Joined the room. Choose the LAN world in Multiplayer or use Direct Connection with the address below.",
            "已加入房間，在遊戲的「多人遊戲」中選擇區域網路世界，或使用下方位址直接連接。"),
        "exception" when !string.IsNullOrWhiteSpace(room.ErrorMessage) => room.ErrorMessage,
        _ => T("房间已断开，请重新连接。", "Room disconnected. Try connecting again.", "房間已中斷，請重新連線。")
    };

    private async Task StartRoomAsync(string? invitation, Profile? profile = null,CancellationToken cancellation = default)
    {
        if (roomActive || entering != null || leaving) throw new InvalidOperationException(T("请先退出房间", "Leave your current room first", "請先離開房間"));
        if (profile != null && !store.IsReady(profile)) throw new InvalidOperationException(WaitForServer);
        int generation = ++roomGeneration;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token,cancellation);
        entering = request;
        hostId = profile?.Id;
        roomError = null;
        roomProgress = null;
        updateRoom?.Invoke();
        try
        {
            var player = context.Settings.LinkPlayerName;
            var progress = new Progress<string>(s =>
            {
                if (entering != request) return;
                roomProgress = s;
                updateRoom?.Invoke();
            });
            var current = invitation == null
                ? await TerracottaIntegration.HostAsync(player, progress, request.Token, profile?.Port ?? 0)
                : await TerracottaIntegration.JoinAsync(invitation, player, progress, request.Token);
            if (generation != roomGeneration) return;
            room = current;
            roomActive = true;
            Status(DescribeRoom());
        }
        catch (Exception ex)
        {
            bool quiet = ex is OperationCanceledException && request.IsCancellationRequested;
            if (generation == roomGeneration)
            {
                hostId = null;
                if (!quiet && ex is not OperationCanceledException) roomError = ex.Message;
                try { await TerracottaIntegration.LeaveAsync(); } catch { }
            }
            if (!quiet) throw;
        }
        finally
        {
            if (entering == request) entering = null;
            updateRoom?.Invoke();
        }
    }

    private async Task LeaveRoomAsync()
    {
        if (leaving) return;
        ++roomGeneration;
        entering?.Cancel();
        leaving = true;
        updateRoom?.Invoke();
        try { await TerracottaIntegration.LeaveAsync(); }
        catch (Exception ex) { Status(ex.Message); }
        finally
        {
            leaving = false;
            roomActive = false;
            hostId = null;
            roomError = null;
            room = new();
            updateRoom?.Invoke();
        }
    }

    private async Task PollRoomAsync()
    {
        if (leaving) return;
        int generation = roomGeneration;
        polling = true;
        try
        {
            var current = await TerracottaIntegration.PollAsync();
            if (generation != roomGeneration) return;
            room = current;
            roomError = null;
            if (room.State is not ("host-scanning" or "host-starting" or "guest-starting" or "guest-connecting" or "host-ok" or "guest-ok"))
            {
                var message = DescribeRoom();
                await LeaveRoomAsync();
                roomError = message;
                Status(message);
            }
        }
        catch (Exception ex)
        {
            if (generation == roomGeneration)
            {
                await LeaveRoomAsync();
                roomError = ex.Message;
                Status(ex.Message);
            }
        }
        finally { polling = false; }
    }
}
