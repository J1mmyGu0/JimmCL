using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private const string RoomIcon = "M512 817c-48.601 0-88-39.399-88-88s39.399-88 88-88 88 39.399 88 88-39.399 88-88 88zM237.671 565.74C308.335 474.58 397.369 429 504.774 429c118.433 0 214.225 55.421 287.377 166.264l-53.407 30.369c-13.84 7.87-31.362 4.367-41.114-8.219-50.291-64.911-114.577-97.367-192.856-97.367-86.851 0-156.835 40.318-209.95 120.953l-47.995-28.02c-15.263-8.91-20.412-28.507-11.502-43.77a32 32 0 0 1 2.344-3.47zM107.691 419.47C205.24 278.491 337.805 208 505.379 208c178.77 0 317.694 80.224 416.772 240.672l-56.54 31.73c-13.686 7.68-30.922 4.303-40.697-7.975C735.581 360.213 629.07 303.009 505.38 300.815 373.997 298.485 261.637 362.88 168.3 494l-50.116-28.505c-15.362-8.738-20.732-28.275-11.994-43.637a32 32 0 0 1 1.5-2.387z";
    private const string TunnelIcon = "F1 M12,1 A11,11 0 1 1 12,23 A11,11 0 1 1 12,1 Z M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 Z M1,11 H23 V13 H1 Z M12,1 C19,4 19,20 12,23 C5,20 5,4 12,1 Z M12,3 C8,6 8,18 12,21 C16,18 16,6 12,3 Z";
    private readonly Dictionary<string, Profile> runningServers = [];
    public bool HasTasks => (!context.Settings.HideRooms && (roomActive || entering != null)) ||
        (!context.Settings.HideServers && (creating != null || preparing.Count > 0 || runningServers.Count > 0 || activeTunnelId != null));

    public Control Tasks()
    {
        var counters = new Grid { RowDefinitions = new RowDefinitions("*,Auto,0.6*,Auto,0.6*,Auto,*") };
        var summary = new Border { Background = Brushes.White, Padding = new Thickness(26, 0), Child = counters };
        string roomTitle = T("陶瓦房间", "Terracotta room", "陶瓦房間");
        string serverTitle = T("服务器", "Server", "伺服器");
        string tunnelTitle = T("Lolia 公网映射", "Lolia forwarding", "Lolia 公網映射");
        TextBlock Counter(string title, int position)
        {
            var label = Text(title, 14);
            label.Foreground = Blue;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var value = Text("0", 20);
            value.HorizontalAlignment = HorizontalAlignment.Center;
            var group = Column(6, label, new Border { Height = 2, Background = Blue }, value);
            Grid.SetRow(group, position);
            counters.Children.Add(group);
            return value;
        }
        var roomCount = Counter(roomTitle, 1);
        var serverCount = Counter(serverTitle, 3);
        var tunnelCount = Counter(tunnelTitle, 5);
        var rows = Column(0);
        var view = Line("200,*", 0, summary, Page(Card(T("联机任务", "Multiplayer tasks", "連線工作"), rows)));
        var taskTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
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
        void Refresh()
        {
            bool showServers = !context.Settings.HideServers;
            bool showRoom = !context.Settings.HideRooms && (roomActive || entering != null);
            var running = runningServers.Values.Where(s => showServers && store.IsRunning(s)).ToArray();
            bool tunnel = showServers && activeTunnelId != null;
            string snapshot = string.Join("|", running.Select(s => $"{s.Id}:{StateOf(s)}")) +
                $"{showRoom}:{showServers}:{roomGeneration}:{room.State}:{room.Room}:{room.Address}:{roomProgress}:{tunnelAddress}:{tunnelMessage}:{tunnel}:{entering != null}:{creating != null}:{preparing.Count}";
            if (previous == snapshot) return;
            previous = snapshot;
            rows.Children.Clear();
            roomCount.Text = showRoom ? "1" : "0";
            serverCount.Text = running.Length.ToString();
            tunnelCount.Text = tunnel ? "1" : "0";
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
            if (tunnel && activeTunnelId != null && runningServers.TryGetValue(activeTunnelId, out var mapped))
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
            if (rows.Children.Count == 0)
                rows.Children.Add(Text(T("当前没有正在运行的联机任务", "No active multiplayer tasks", "目前沒有執行中的連線工作")));
        }
        taskTimer.Tick += (_, _) => Refresh();
        view.AttachedToVisualTree += (_, _) => { previous = ""; Refresh(); taskTimer.Start(); };
        view.DetachedFromVisualTree += (_, _) => taskTimer.Stop();
        return view;
    }
}
