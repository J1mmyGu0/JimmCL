using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private const string RoomIcon = "M512 817c-48.601 0-88-39.399-88-88s39.399-88 88-88 88 39.399 88 88-39.399 88-88 88zM237.671 565.74C308.335 474.58 397.369 429 504.774 429c118.433 0 214.225 55.421 287.377 166.264l-53.407 30.369c-13.84 7.87-31.362 4.367-41.114-8.219-50.291-64.911-114.577-97.367-192.856-97.367-86.851 0-156.835 40.318-209.95 120.953l-47.995-28.02c-15.263-8.91-20.412-28.507-11.502-43.77a32 32 0 0 1 2.344-3.47zM107.691 419.47C205.24 278.491 337.805 208 505.379 208c178.77 0 317.694 80.224 416.772 240.672l-56.54 31.73c-13.686 7.68-30.922 4.303-40.697-7.975C735.581 360.213 629.07 303.009 505.38 300.815 373.997 298.485 261.637 362.88 168.3 494l-50.116-28.505c-15.362-8.738-20.732-28.275-11.994-43.637a32 32 0 0 1 1.5-2.387z";
    private const string TunnelIcon = "F1 M12,1 A11,11 0 1 1 12,23 A11,11 0 1 1 12,1 Z M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 Z M1,11 H23 V13 H1 Z M12,1 C19,4 19,20 12,23 C5,20 5,4 12,1 Z M12,3 C8,6 8,18 12,21 C16,18 16,6 12,3 Z";
    private readonly Dictionary<string, Profile> runningServers = [];
    public bool HasTasks => (!context.Window.Hidden("rooms") && (roomActive || entering != null)) ||
        (!context.Window.Hidden("servers") && (creating != null || preparing.Count > 0 || runningServers.Count > 0 || activeTunnelId != null));

    public Control Tasks() => context.Window.BuildNetworkTasks(this);

    // The task manager owns the single PageSpeedLeft pane and its 300 ms
    // watcher. Return counts from the same snapshot that supplies CardLinks.
    internal MyCard Tasks(out Func<(int Rooms, int Servers, int Tunnels)> refresh)
    {
        string roomTitle = T("陶瓦房间", "Terracotta room", "陶瓦房間");
        string serverTitle = T("服务器", "Server", "伺服器");
        string tunnelTitle = T("Lolia 公网映射", "Lolia forwarding", "Lolia 公網映射");
        var heading = Text(T("联机任务", "Multiplayer tasks", "連線工作"));
        heading.Margin = new Thickness(15, 12, 0, 0);
        heading.VerticalAlignment = VerticalAlignment.Top;
        heading.FontWeight = FontWeight.Bold;
        var rows = new StackPanel { Name = "PanLinks", Margin = new Thickness(15, 36, 22, 12) };
        string previous = "";
        void Add(string icon, string title, string description, Action open, string? copyLabel, string? value, string stopLabel, Func<Task> stop)
        {
            var label = Text(title, 14);
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            var button = Link(ActionButton(title, open), 54);
            button.HorizontalContentAlignment = button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Content = Line("Auto,*", 12, Glyph(icon, 18), Column(1, label, Caption(description)));
            ToolTip.SetTip(button, description);
            var cancel = new MenuItem { Header = stopLabel };
            cancel.Click += async (_, _) =>
            {
                try { await stop(); }
                catch (Exception ex) { Status(ex.Message); }
            };
            button.ContextMenu = new ContextMenu { Items = { cancel } };
            var copy = Link(Copy(copyLabel ?? "", button, () => value), 30);
            copy.IsVisible = !string.IsNullOrEmpty(value);
            rows.Children.Add(Line("*,Auto", 9, button, copy));
        }
        (int Rooms, int Servers, int Tunnels) Refresh()
        {
            bool showServers = !context.Window.Hidden("servers");
            bool showRoom = !context.Window.Hidden("rooms") && (roomActive || entering != null);
            var running = runningServers.Values.Where(s => showServers && store.IsRunning(s)).ToArray();
            var mapped = activeTunnelId == null ? null : running.FirstOrDefault(s => s.Id == activeTunnelId);
            int servers = showServers ? running.Length + preparing.Count + (creating != null ? 1 : 0) : 0;
            var counts = (showRoom ? 1 : 0, servers, mapped != null ? 1 : 0);
            string snapshot = string.Join("|", running.Select(s => $"{s.Id}:{StateOf(s)}")) +
                $"{showRoom}:{showServers}:{roomGeneration}:{room.State}:{room.Room}:{room.Address}:{roomProgress}:{tunnelAddress}:{tunnelMessage}:{mapped?.Id}:{entering != null}:{creating != null}:{preparing.Count}";
            if (previous == snapshot) return counts;
            previous = snapshot;
            rows.Children.Clear();
            if (showRoom)
            {
                string code = room.State == "host-ok" ? room.Room : room.Address;
                Add(RoomIcon, roomTitle, entering == null ? DescribeRoom() : roomProgress ?? T("正在连接…", "Connecting…", "正在連線…"),
                    () => context.Navigate("rooms"), room.State == "host-ok" ? T("复制房间码", "Copy code", "複製房間碼") :
                    T("复制地址", "Copy address", "複製位址"), code, T("退出房间", "Leave room", "離開房間"), LeaveRoomAsync);
            }
            foreach (var server in running)
            {
                string address = $"127.0.0.1:{server.Port}";
                Add(ServerIcon, $"{serverTitle} · {server.Name}", $"{StateOf(server)}  ·  {CoreName(server.Core)} {server.Version}  ·  {address}",
                    () => ShowServer(server), T("复制本机地址", "Copy local IP", "複製本機位址"), address,
                    T("停止服务器", "Stop server", "停止伺服器"), () => StopServerAsync(server));
            }
            if (mapped != null)
            {
                Add(TunnelIcon, $"{tunnelTitle} · {mapped.Name}", $"{tunnelMessage}  ·  {tunnelAddress}", () => ShowServer(mapped),
                    T("复制公网地址", "Copy public IP", "複製公網位址"), tunnelAddress, T("停止映射", "Stop forwarding", "停止映射"),
                    () => { tunnelStop?.Cancel(); return Task.CompletedTask; });
            }
            if (showServers && creating != null)
                rows.Children.Add(Line("*,Auto", 10, Text(T("创建服务器", "Installing server", "建立伺服器")),
                    Link(ActionButton(T("取消创建", "Cancel installation", "取消建立"), () => creating?.Cancel()))));
            if (showServers && preparing.Count != 0)
                rows.Children.Add(Text(T("正在启动服务器……", "Starting server…", "正在啟動伺服器……")));
            return counts;
        }
        refresh = Refresh;
        return new MyCard { Name = "CardLinks", Child = new Grid { Children = { heading, rows } } };
    }
}
