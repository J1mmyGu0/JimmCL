using Avalonia.Controls;
using Avalonia.Media;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private string? selectedServer;
    private CancellationTokenSource? creating;
    private string WaitForServer => T("请等服务器启动完成", "Wait for the server to finish starting", "請等伺服器啟動完成");
    private string StopForChanges => T("请先停止服务器", "Stop the server first", "請先停止伺服器");

    public Control Servers()
    {
        var serverPanel = new ContentControl();
        var picker = new ComboBox { MinWidth = 230, MaxWidth = 420 };
        var empty = T("新建服务器", "New server", "新增伺服器");
        List<Profile> profiles = [];
        bool reloading = false;
        void SelectProfile()
        {
            updateServer = null;
            var index = picker.SelectedIndex - 1;
            var selected = index >= 0 && index < profiles.Count ? profiles[index] : null;
            selectedServer = selected?.Id;
            serverPanel.Content = ServerDetails(selected, Reload);
        }
        void Reload(string? id)
        {
            reloading = true;
            try
            {
                profiles = store.ListServers();
                picker.ItemsSource = new[] { empty }.Concat(profiles.Select(p => $"{p.Name} · {p.Core} {p.Version}")).ToList();
                picker.SelectedIndex = profiles.FindIndex(p => p.Id == id) + 1;
            }
            finally { reloading = false; }
            SelectProfile();
        }
        picker.SelectionChanged += (_, _) => { if (!reloading) SelectProfile(); };
        var view = Page(
            Row(picker,
                ActionButton(empty, () => Reload(null)),
                ActionButton(T("刷新", "Refresh", "重新整理"), () => Reload(selectedServer)),
                ActionButton(T("服务器目录", "Servers folder", "伺服器目錄"), () =>
                    Open(Directory.CreateDirectory(JimmServerStore.DefaultRoot).FullName))),
            serverPanel);
        Reload(selectedServer);
        return view;
    }

    private Control ServerDetails(Profile? saved, Action<string?> reload)
    {
        bool fresh = saved is null;
        var initial = saved ?? new Profile { Name = "Minecraft", Port = store.FindAvailablePort() };
        var name = Edit(initial.Name);
        name.MaxLength = 80;
        var core = Select(["Vanilla", "Fabric", "Paper", "Forge", "NeoForge", "Custom"], initial.Core);
        var version = Edit(initial.Version ?? context.Version, 145);
        var versions = new ComboBox { MinWidth = 135, MaxDropDownHeight = 270, IsVisible = false };
        versions.SelectionChanged += (_, _) => { if (versions.SelectedItem is string s) version.Text = s; };
        var fetch = ButtonFor(T("获取可用版本", "Load versions", "取得可用版本"), async () =>
        {
            string selected = (string)core.SelectedItem!;
            Status(T("正在获取版本…", "Loading versions…", "正在取得版本…"));
            var results = await Task.Run(() => store.Versions(selected), closing.Token);
            if (!Equals(core.SelectedItem, selected)) return;
            versions.ItemsSource = results;
            versions.IsVisible = results.Count > 0;
            versions.SelectedIndex = Math.Max(0, results.IndexOf(version.Text ?? ""));
            Status(results.Count + T(" 个版本", " releases", " 個版本"));
        });
        var jar = Edit();
        jar.IsReadOnly = true;
        var chooseJar = ButtonFor(T("选择服务端 JAR", "Choose server JAR", "選取伺服器 JAR"), async () =>
        {
            if (await context.ChooseFileAsync() is { } path) jar.Text = path;
        });
        var custom = Stack(chooseJar, jar, Text(T("仅运行来源可信、可独立启动的 JAR。",
            "Only use a standalone JAR from a trusted source.", "只執行來源可信、可獨立啟動的 JAR。")));
        custom.IsVisible = false;
        core.SelectionChanged += (_, _) =>
        {
            custom.IsVisible = Equals(core.SelectedItem, "Custom");
            versions.IsVisible = false;
            if (fresh) version.Text = "";
        };
        var port = Edit(initial.Port.ToString(), 100);
        var memory = Edit(initial.MemoryMb.ToString(), 110);
        var players = Edit(initial.MaxPlayers.ToString(), 105);
        var mode = Select(["survival", "creative", "adventure", "spectator"], initial.GameMode);
        var difficulty = Select(["peaceful", "easy", "normal", "hard"], initial.Difficulty);
        var pvp = new CheckBox { Content = "PvP", IsChecked = initial.Pvp };
        var whitelist = new CheckBox { Content = T("白名单", "Whitelist", "白名單"), IsChecked = initial.Whitelist };
        var lolia = new CheckBox { Content = T("使用 Lolia 公网映射", "Use Lolia forwarding", "使用 Lolia 公網映射"), IsChecked = initial.UseLolia };
        var motd = Edit(initial.Motd);
        motd.MaxLength = 256;
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontSize = 15 };
        if (!string.IsNullOrWhiteSpace(context.MotdFont)) preview.FontFamily = new FontFamily(context.MotdFont);
        void Preview() => Motd.Render(preview, motd.Text ?? "");
        motd.TextChanged += (_, _) => Preview();
        Preview();

        Profile ReadForm()
        {
            return new Profile
            {
                Id = initial.Id, Name = (name.Text ?? "").Trim(), Core = (string)core.SelectedItem!,
                Version = (version.Text ?? "").Trim(), CustomJar = jar.Text,
                Port = int.TryParse(port.Text, out int n) ? n : 0,
                MemoryMb = int.TryParse(memory.Text, out n) ? n : 0,
                MaxPlayers = int.TryParse(players.Text, out n) ? n : 0,
                GameMode = (string)mode.SelectedItem!, Difficulty = (string)difficulty.SelectedItem!,
                Pvp = pvp.IsChecked == true, Whitelist = whitelist.IsChecked == true,
                UseLolia = lolia.IsChecked == true, Motd = motd.Text
            };
        }

        var game = Row(Field(T("核心", "Software", "核心"), core),
                       Field(T("游戏版本", "Game version", "遊戲版本"), version), fetch, versions);
        game.IsVisible = fresh;
        var settings = Stack(Field(T("名称", "Name", "名稱"), name), game, custom,
            Row(Field(T("端口", "Port", "連接埠"), port),
                Field(T("内存 (MiB)", "RAM (MiB)", "記憶體 (MiB)"), memory),
                Field(T("人数上限", "Max players", "人數上限"), players)),
            Row(Field(T("游戏模式", "Game mode", "遊戲模式"), mode), Field(T("难度", "Difficulty", "難度"), difficulty)),
            Row(pvp, whitelist, lolia), Field("MOTD", motd), Motd.Frame(preview),
            Text(T("本机地址 127.0.0.1 · 正版验证已开启", "Loopback only · Online authentication enabled",
                "本機位址 127.0.0.1 · 已開啟正版驗證")));
        var form = Card(T("服务器设置", "Server settings", "伺服器設定"), settings);
        if (fresh)
        {
            var eula = new CheckBox { Content = T("我已阅读并同意 Minecraft EULA", "I have read and accept the Minecraft EULA", "我已閱讀並同意 Minecraft EULA") };
            var create = ButtonFor(T("创建服务器", "Create server", "建立伺服器"), async () =>
            {
                if (creating != null) return;
                var profile = ReadForm();
                if (eula.IsChecked != true) throw new InvalidOperationException(eula.Content?.ToString());
                using var operation = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                creating = operation;
                settings.IsEnabled = false;
                try
                {
                    var created = await Task.Run(() => store.Create(profile, true, Status, operation.Token), operation.Token);
                    if (!disposed) reload(created.Id);
                    Status(T("服务器已创建", "Server created", "已建立伺服器"));
                }
                finally { creating = null; settings.IsEnabled = true; }
            });
            return Stack(form, Row(eula, ActionButton("Minecraft EULA", () => Open("https://aka.ms/MinecraftEULA"))),
                Row(create, ActionButton(T("取消创建", "Cancel installation", "取消建立"), () => creating?.Cancel())));
        }

        var state = Text("");
        var addr = $"127.0.0.1:{initial.Port}";
        var start = ButtonFor(T("启动", "Start", "啟動"), async () =>
        {
            await Task.Run(() => store.Start(initial, Status, closing.Token), closing.Token);
            Status(WaitForServer);
        });
        var stop = ButtonFor(T("停止", "Stop", "停止"), async () =>
        {
            if (activeTunnelId == initial.Id) tunnelStop?.Cancel();
            if (hostId == initial.Id) await LeaveRoomAsync();
            store.StopServer(initial);
        });
        var manage = Row(start, stop,
            Copy(T("复制地址", "Copy address", "複製位址"), state, () => addr),
            ActionButton(T("打开目录", "Open folder", "開啟目錄"), () => Open(store.Folder(initial))));
        var logs = new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 188, TextWrapping = TextWrapping.Wrap };
        var command = Edit();
        command.MaxLength = 2048;
        void Send()
        {
            store.SendCommand(initial, command.Text ?? "");
            command.Text = "";
        }
        var send = ActionButton(T("发送命令", "Send command", "傳送指令"), Send);
        command.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter || !send.IsEnabled) return;
            e.Handled = true;
            try { Send(); } catch (Exception ex) { Status(ex.Message); }
        };
        var save = ActionButton(T("保存设置", "Save settings", "儲存設定"), () =>
        {
            store.Save(ReadForm());
            reload(initial.Id);
            Status(T("已保存", "Saved", "已儲存"));
        });
        var archive = ButtonFor(T("移入存档", "Archive", "移至封存"), async () =>
        {
            if (await context.ConfirmAsync(T("将整个服务器移到 Servers/Archive？", "Move this server and its worlds to Servers/Archive?",
                    "將整個伺服器移至 Servers/Archive？")))
            {
                store.Archive(initial);
                reload(null);
            }
        });
        var link = initial.UseLolia ? LoliaControls(initial) : RoomControls(initial);
        var panel = Stack(Card($"{initial.Name} · {addr}", state, manage), link.View,
            Card(T("控制台", "Console", "主控台"), logs, command, send),
            form, Row(save, archive));
        if (store.SupportsPlugins(initial)) panel.Children.Add(Plugins(initial));
        void Refresh()
        {
            bool running = store.IsRunning(initial), ready = store.IsReady(initial);
            state.Text = store.IsStopping(initial) ? T("正在停止…", "Stopping…", "正在停止…")
                : ready ? T("运行中", "Running", "執行中") : running ? T("正在启动…", "Starting…", "正在啟動…") : T("已停止", "Stopped", "已停止");
            stop.IsEnabled = running && !store.IsStopping(initial);
            settings.IsEnabled = start.IsEnabled = save.IsEnabled = archive.IsEnabled = !running;
            command.IsEnabled = send.IsEnabled = ready;
            var snapshot = store.LogText(initial);
            if (logs.Text != snapshot)
            {
                bool atEnd = logs.CaretIndex >= (logs.Text?.Length ?? 0);
                logs.Text = snapshot;
                if (atEnd) logs.CaretIndex = snapshot.Length;
            }
            link.Refresh();
        }
        Refresh();
        panel.AttachedToVisualTree += (_, _) => updateServer = Refresh;
        panel.DetachedFromVisualTree += (_, _) => { if (updateServer == Refresh) updateServer = null; };
        return panel;
    }
}
