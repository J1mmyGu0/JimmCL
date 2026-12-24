using Avalonia.Controls;
using Avalonia.Media;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private TerracottaIntegration.RoomState room = new();
    private bool roomActive, polling;
    private string? hostId;
    private string player = "";
    private string invite = "";
    private CancellationTokenSource? entering;
    private int roomGeneration;
    private string? roomError;

    public Control Rooms()
    {
        var nickname = Edit(player);
        nickname.MaxLength = 32;
        nickname.TextChanged += (_, _) => player = nickname.Text ?? "";
        var code = Edit(invite);
        code.MaxLength = 4096;
        code.TextChanged += (_, _) => invite = code.Text ?? "";
        var state = Text("");
        var ticket = new TextBox { IsReadOnly = true };
        var members = Text("");
        var host = ButtonFor(T("创建房间", "Host a room", "建立房間"), () => StartRoomAsync(null));
        var join = ButtonFor(T("加入房间", "Join room", "加入房間"), () => StartRoomAsync(invite));
        var leave = ButtonFor(T("退出房间", "Leave room", "離開房間"), LeaveRoomAsync);
        var copy = Copy(T("复制房间码或地址", "Copy invite or address", "複製房間碼或位址"), ticket, () => ticket.Text);
        var endpoint = Edit("127.0.0.1:25565");
        var result = Text("A Minecraft Server", 15);
        result.Foreground = Brushes.White;
        if (!string.IsNullOrWhiteSpace(context.MotdFont)) result.FontFamily = new FontFamily(context.MotdFont);
        var query = ButtonFor(T("读取服务器 MOTD", "Read server MOTD", "讀取伺服器 MOTD"), async () =>
        {
            var message = await Motd.QueryAsync(endpoint.Text ?? "", closing.Token);
            Motd.Render(result, message);
        });
        var view = Page(
            Card(T("陶瓦联机", "Terracotta", "陶瓦連線"),
                Text(T("进入单人世界，按 Esc 选择「对局域网开放」。创建房间后，把房间码发给好友。",
                    "In a singleplayer world, open the pause menu and choose Open to LAN. Create a room and share the code with your friends.",
                    "進入單人世界，按 Esc 選擇「開放至區域網路」。建立房間後，把房間碼傳給好友。")),
                Field(T("联机昵称（可选）", "Nickname (optional)", "連線暱稱（選填）"), nickname),
                Field(T("房间码或邀请消息", "Room code or invitation", "房間碼或邀請訊息"), code),
                Row(host, join, leave), state, ticket, members, Row(copy)),
            Card("Minecraft Java · MOTD", endpoint, query, Motd.Frame(result)),
            Card(T("连接说明", "Connection details", "連線說明"),
                Text(T("首次连接会下载并校验陶瓦。联机期间请保持启动器运行。加入后可在游戏中选择局域网世界或复制上方地址直连。",
                    "JimmCL downloads and verifies Terracotta on first use. Keep the launcher open. Join from the LAN list or use the address above in Direct Connection.",
                    "首次連線會下載並驗證陶瓦。連線期間請保持啟動器執行。加入後可從區域網路世界或上方位址直接連線。")),
                Row(ActionButton("Terracotta " + TerracottaIntegration.CoreVersion, () => Open("https://github.com/burningtnt/Terracotta")),
                    Text("© Burning_TNT · AGPL-3.0 + IPC exception"))));
        void Refresh()
        {
            state.Text = roomError ?? (entering != null ? T("正在连接…", "Connecting…", "正在連線…") : DescribeRoom());
            var value = string.IsNullOrEmpty(room.Address) ? room.Room : room.Address;
            if (ticket.Text != value) ticket.Text = value;
            ticket.IsVisible = copy.IsVisible = !string.IsNullOrWhiteSpace(value);
            members.Text = string.Join(" · ", room.Players);
            members.IsVisible = room.Players.Length != 0;
            host.IsEnabled = join.IsEnabled = !roomActive && entering == null;
            leave.IsEnabled = roomActive || entering != null;
        }
        Refresh();
        updateRoom = Refresh;
        view.AttachedToVisualTree += (_, _) => updateRoom = Refresh;
        view.DetachedFromVisualTree += (_, _) => { if (updateRoom == Refresh) updateRoom = null; };
        return view;
    }

    private string DescribeRoom() => room.State switch
    {
        "host-scanning" => T("正在寻找局域网世界…", "Looking for a LAN world…", "正在尋找區域網路世界…"),
        "host-starting" => T("正在创建房间…", "Creating room…", "正在建立房間…"),
        "host-ok" => T("房间已开放", "Room open", "房間已開放"),
        "guest-starting" or "guest-connecting" => T("正在加入房间…", "Joining room…", "正在加入房間…"),
        "guest-ok" => T("已连接", "Connected", "已連線"),
        "exception" => room.ErrorMessage,
        _ => T("尚未连接", "Disconnected", "尚未連線")
    };

    private async Task StartRoomAsync(string? invitation, Profile? profile = null)
    {
        if (roomActive || entering != null) throw new InvalidOperationException(T("请先退出房间", "Leave your current room first", "請先離開房間"));
        if (profile != null && !store.IsReady(profile)) throw new InvalidOperationException(WaitForServer);
        int generation = ++roomGeneration;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        entering = request;
        hostId = profile?.Id;
        roomError = null;
        try
        {
            var progress = new Progress<string>(Status);
            var current = invitation == null
                ? await TerracottaIntegration.HostAsync(player, progress, request.Token, profile?.Port ?? 0)
                : await TerracottaIntegration.JoinAsync(invitation, player, progress, request.Token);
            if (generation != roomGeneration) return;
            room = current;
            roomActive = true;
            Status(DescribeRoom());
        }
        catch
        {
            if (generation == roomGeneration) hostId = null;
            throw;
        }
        finally
        {
            if (entering == request) entering = null;
            updateRoom?.Invoke();
        }
    }

    private async Task LeaveRoomAsync()
    {
        ++roomGeneration;
        entering?.Cancel();
        roomActive = false;
        hostId = null;
        roomError = null;
        room = new();
        try { await TerracottaIntegration.LeaveAsync(); }
        catch (Exception ex) { Status(ex.Message); }
        updateRoom?.Invoke();
    }

    private async Task PollRoomAsync()
    {
        int generation = roomGeneration;
        polling = true;
        try
        {
            var current = await TerracottaIntegration.PollAsync();
            if (generation != roomGeneration) return;
            room = current;
            roomError = null;
            if (room.State is "exception" or "waiting")
            {
                var message = DescribeRoom();
                await LeaveRoomAsync();
                roomError = message;
                Status(message);
            }
        }
        catch (Exception ex)
        {
            if (generation == roomGeneration) roomError = ex.Message;
        }
        finally { polling = false; }
    }
}
