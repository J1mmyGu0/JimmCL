using Avalonia.Controls;
using Avalonia.Threading;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    /// <summary>Current room and managed server tasks, refreshed only while visible.</summary>
    public Control Tasks()
    {
        var cards = Stack();
        var view = Page(cards);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var servers = new Dictionary<string, Profile>();
        string previous = "";
        void Refresh()
        {
            bool showServers = !context.Settings.HideServers;
            bool showRooms = !context.Settings.HideRooms;
            var running = servers.Values.Where(s => showServers && store.IsRunning(s)).ToArray();
            string snapshot = string.Join("|", running.Select(s =>
                $"{s.Id}:{store.IsReady(s)}:{store.IsStopping(s)}")) +
                $"{showRooms}:{showServers}:{roomGeneration}:{room.State}:{room.Room}:{room.Address}:{tunnelAddress}:{tunnelMessage}:{entering != null}:{creating != null}";
            if (previous == snapshot) return;
            previous = snapshot;
            cards.Children.Clear();
            if (showServers && creating != null) cards.Children.Add(Card(T("创建服务器", "Installing a server", "建立伺服器"),
                ActionButton(T("取消创建", "Cancel installation", "取消建立"), () => creating?.Cancel())));
            if (showRooms && (roomActive || entering != null))
            {
                var label = Text(entering == null ? DescribeRoom() : T("正在连接…", "Connecting…", "正在連線…"));
                string code = string.IsNullOrEmpty(room.Address) ? room.Room : room.Address;
                var actions = Row(ButtonFor(T("退出房间", "Leave room", "離開房間"), LeaveRoomAsync));
                if (!string.IsNullOrEmpty(code))
                    actions.Children.Add(Copy(T("复制房间码或地址", "Copy invite or address", "複製房間碼或位址"), label, () => code));
                cards.Children.Add(Card("Terracotta", label, Text(code), actions));
            }
            foreach (var server in running)
            {
                var summary = Text(store.IsStopping(server) ? T("正在停止…", "Stopping…", "正在停止…")
                    : store.IsReady(server) ? T("运行中", "Running", "執行中") : WaitForServer);
                var addr = "127.0.0.1:" + server.Port;
                cards.Children.Add(Card($"{server.Name} · {addr}", summary,
                    Row(Copy(T("复制本机地址", "Copy local address", "複製本機位址"), summary, () => addr),
                        ActionButton(T("停止服务器", "Stop server", "停止伺服器"), () => store.StopServer(server)))));
            }
            if (showServers && activeTunnelId != null)
            {
                var status = Text(tunnelMessage + "  " + tunnelAddress);
                cards.Children.Add(Card("Lolia FRP", status,
                    Row(Copy(T("复制公网地址", "Copy public address", "複製公網位址"), status, () => tunnelAddress),
                        ActionButton(T("停止映射", "Stop forwarding", "停止映射"), () => tunnelStop?.Cancel()))));
            }
            if (cards.Children.Count == 0)
                cards.Children.Add(Text(T("当前没有正在运行的联机任务", "No active multiplayer tasks", "目前沒有執行中的連線工作")));
        }
        timer.Tick += (_, _) => Refresh();
        view.AttachedToVisualTree += (_, _) =>
        {
            servers = context.Settings.HideServers ? [] : store.ListServers().ToDictionary(s => s.Id);
            previous = "";
            Refresh();
            timer.Start();
        };
        view.DetachedFromVisualTree += (_, _) => timer.Stop();
        return view;
    }
}
