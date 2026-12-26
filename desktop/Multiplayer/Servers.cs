using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private CancellationTokenSource? creating;
    private readonly Dictionary<string, CancellationTokenSource> preparing = [];
    private string WaitForServer => T("请等服务器启动完成", "Wait for the server to finish starting", "請等伺服器啟動完成");
    private string StopForChanges => T("请先停止服务器", "Stop the server first", "請先停止伺服器");
    private string NewServer => T("新建服务器", "New server", "新增伺服器");
    private string CoreName(string name) => name switch
    {
        "Vanilla" => T("原版", "Vanilla", "原版"),
        "Custom" => T("自定义 JAR", "Custom JAR", "自訂 JAR"),
        _ => name
    };
    private string StateOf(Profile server) =>
        store.IsStopping(server) ? T("停止中", "Stopping", "停止中") :
        store.IsReady(server) ? T("运行中", "Running", "執行中") :
        preparing.ContainsKey(server.Id) || store.IsRunning(server) ? T("启动中", "Starting", "啟動中") :
        T("已停止", "Stopped", "已停止");

    private static Control ServerSummary(string title, TextBlock state)
    {
        var caption = Text(title, 14);
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        return Line("Auto,*", 13, Glyph(ServerIcon, 19), Column(1, caption, state));
    }

    private string ServerTitle(Profile server) => T("服务器管理", "Manage server", "伺服器管理") + " - " + server.Name;
    private void ShowServer(Profile? server) =>
        context.ShowDetail(server == null ? NewServer : ServerTitle(server), ServerDetails(server));

    public Control Servers()
    {
        var rows = Column(0);
        var states = new Dictionary<Profile, TextBlock>();
        var create = Sized(ActionButton(NewServer, () => ShowServer(null)), 140, Blue);
        var browse = Sized(ActionButton(T("服务器目录", "Servers folder", "伺服器目錄"), () =>
            Open(Directory.CreateDirectory(JimmServerStore.DefaultRoot).FullName)));
        var logout = Sized(ButtonFor(T("退出 Lolia", "Sign out of Lolia", "登出 Lolia"), LogoutAsync));
        logout.Name = "BtnLoliaListLogout";
        logout.IsVisible = false;
        var body = Column(10, rows, Row(create, browse, logout));
        var view = Page(Card(T("我的服务器", "My servers", "我的伺服器"), body));
        void Refresh()
        {
            RefreshLogout(logout);
            create.IsEnabled = creating == null;
            foreach (var (p, state) in states)
                state.Text = $"{StateOf(p)}  ·  {CoreName(p.Core)} {p.Version}  ·  127.0.0.1:{p.Port}";
        }
        void Reload()
        {
            states.Clear();
            rows.Children.Clear();
            try
            {
                foreach (var p in store.ListServers())
                {
                    var state = Caption("");
                    states[p] = state;
                    var row = Link(ActionButton(p.Name, () => ShowServer(p)), 54);
                    row.Content = ServerSummary(p.Name, state);
                    row.HorizontalAlignment = row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    row.Padding = new Thickness(8, 0);
                    rows.Children.Add(row);
                }
                if (states.Count == 0)
                    rows.Children.Add(Text(T("还没有服务器", "No servers yet", "還沒有伺服器")));
            }
            catch (Exception ex) { rows.Children.Add(Text(ex.Message)); }
            Refresh();
            _ = CheckLoliaSessionAsync();
        }
        view.AttachedToVisualTree += (_, _) =>
        {
            updateServer = Refresh;
            reloadList = Reload;
            view.Offset = default;
            Reload();
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            if (updateServer == Refresh) updateServer = null;
            if (reloadList == Reload) reloadList = null;
        };
        return view;
    }

    private Action? reloadList;
    private async Task StartServerAsync(Profile server)
    {
        if (preparing.ContainsKey(server.Id) || store.IsRunning(server)) return;
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        preparing.Add(server.Id, pending);
        updateServer?.Invoke();
        try
        {
            await Task.Run(() => store.Start(server, Status, pending.Token), pending.Token);
            if (!disposed && store.IsRunning(server)) runningServers[server.Id] = server;
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception ex) { Status(ex.GetBaseException().Message); }
        finally { preparing.Remove(server.Id); updateServer?.Invoke(); }
    }

    private async Task StopServerAsync(Profile server)
    {
        try
        {
            if (preparing.TryGetValue(server.Id, out var starting)) starting.Cancel();
            if (activeTunnelId == server.Id) tunnelStop?.Cancel();
            if (hostId == server.Id) await LeaveRoomAsync();
            store.StopServer(server);
            updateServer?.Invoke();
        }
        catch (Exception ex) { Status(ex.Message); }
    }

    // The installer, version source and startup share one lifetime. Keep these
    // external operations separate from the editor and its navigation state.
    internal sealed record ServerInstall(Func<int> FindPort, Func<string,List<string>> Versions,
        Func<Profile,bool,Action<string>,CancellationToken,Profile> Create, Func<Profile,Task> Start);

    internal Control ServerDetails(Profile? saved, ServerInstall? install = null)
    {
        bool fresh = saved == null;
        install ??= new(() => store.FindAvailablePort(),store.Versions,store.Create,StartServerAsync);
        var initial = saved ?? new Profile { Name = T("我的服务器", "My server", "我的伺服器"), Port = install.FindPort() };
        if (fresh && store.ListServers().Count is > 0 and var count) initial.Name += $" {count + 1}";
        var name = Edit(initial.Name);
        name.MaxLength = 64;
        string[] cores = ["Vanilla", "Fabric", "Paper", "Forge", "NeoForge", "Custom"];
        var core = Select(cores.Select(CoreName).ToArray(), Array.IndexOf(cores, initial.Core));
        var versions = Select([]);
        var jar = Edit();
        jar.IsReadOnly = true;
        jar.PlaceholderText = T("可独立启动的 JAR", "Standalone JAR", "可獨立啟動的 JAR");
        var chooseJar = Sized(ButtonFor(T("选择文件", "Browse", "選擇檔案"), async () =>
        {
            if (await context.ChooseFileAsync() is { } path) jar.Text = path;
        }), 100);
        var custom = Field(T("服务端文件", "Server file", "伺服器檔案"), Line("*,Auto", 12, jar, chooseJar));
        custom.IsVisible = false;
        var status = Text("");
        void Message(string text)
        {
            status.Text = text;
            status.IsVisible = text.Length > 0;
        }
        Message("");
        int generation = 0;
        var submit = Sized(new Button(), 142, Blue);
        async Task LoadVersions()
        {
            if (!fresh || core.SelectedIndex < 0) return;
            int request = ++generation;
            string selected = cores[core.SelectedIndex];
            custom.IsVisible = selected == "Custom";
            string? previous = versions.SelectedItem as string;
            versions.ItemsSource = null;
            submit.IsEnabled = false;
            Message(T("正在获取可用版本……", "Loading available versions…", "正在取得可用版本……"));
            try
            {
                var results = await Task.Run(() => install.Versions(selected), closing.Token);
                if (request != generation || disposed) return;
                if (results.Count == 0) throw new InvalidOperationException(T("暂无可用版本，请刷新或切换核心。",
                    "No available versions. Refresh or try another server type.", "暫無可用版本，請重新整理或切換核心。"));
                versions.ItemsSource = results;
                versions.SelectedIndex = Math.Max(0, results.IndexOf(previous ?? ""));
                submit.IsEnabled = true;
                Message("");
            }
            catch (Exception ex) { if (request == generation) Message(ex.GetBaseException().Message); }
        }
        core.SelectionChanged += async (_, _) => await LoadVersions();
        var port = Edit(initial.Port.ToString());
        port.MaxLength = 5;
        var memory = Edit(initial.MemoryMb.ToString());
        memory.MaxLength = 7;
        var players = Edit(initial.MaxPlayers.ToString());
        players.MaxLength = 5;
        string[] modes = ["survival", "creative", "adventure", "spectator"];
        string[] difficulties = ["peaceful", "easy", "normal", "hard"];
        var mode = Select([T("生存", "Survival", "生存"), T("创造", "Creative", "創造"), T("冒险", "Adventure", "冒險"),
            T("旁观", "Spectator", "旁觀")], Array.IndexOf(modes, initial.GameMode));
        var difficulty = Select([T("和平", "Peaceful", "和平"), T("简单", "Easy", "簡單"), T("普通", "Normal", "普通"),
            T("困难", "Hard", "困難")], Array.IndexOf(difficulties, initial.Difficulty));
        var pvp = new CheckBox { Content = T("允许玩家互相攻击", "Enable PvP", "允許玩家互相攻擊"), IsChecked = initial.Pvp };
        var whitelist = new CheckBox { Content = T("启用白名单", "Enable whitelist", "啟用白名單"), IsChecked = initial.Whitelist };
        var sharing = Select([T("陶瓦联机（房间码）", "Terracotta (room code)", "陶瓦連線（房間碼）"),
            T("Lolia 公网映射", "Lolia forwarding", "Lolia 公網映射")], initial.UseLolia ? 1 : 0);
        var motd = Edit(initial.Motd);
        motd.MaxLength = 120;
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontSize = 15 };
        if (!string.IsNullOrWhiteSpace(context.MotdFont)) preview.FontFamily = new FontFamily(context.MotdFont);
        void Preview() => Motd.Render(preview, motd.Text ?? "");
        motd.TextChanged += (_, _) => Preview();
        Preview();
        var previewBox = Motd.Frame(preview);
        previewBox.IsVisible = false;
        motd.GotFocus += (_, _) => previewBox.IsVisible = true;
        motd.LostFocus += (_, _) => previewBox.IsVisible = false;

        Profile ReadForm() => new()
        {
            Id = initial.Id, Name = (name.Text ?? "").Trim(), Core = fresh ? cores[core.SelectedIndex] : initial.Core,
            Version = fresh ? versions.SelectedItem as string ?? "" : initial.Version, CustomJar = custom.IsVisible ? jar.Text : null,
            Port = int.TryParse(port.Text, out int n) ? n : 0, MemoryMb = int.TryParse(memory.Text, out n) ? n : 0,
            MaxPlayers = int.TryParse(players.Text, out n) ? n : 0, GameMode = modes[mode.SelectedIndex],
            Difficulty = difficulties[difficulty.SelectedIndex], Pvp = pvp.IsChecked == true, Whitelist = whitelist.IsChecked == true,
            UseLolia = sharing.SelectedIndex == 1, Motd = motd.Text
        };

        var fields = Column(12, Field(T("服务器名称", "Server name", "伺服器名稱"), name));
        if (fresh)
        {
            fields.Children.Add(Field(T("服务端核心", "Server type", "伺服器核心"), core));
            fields.Children.Add(Field(T("游戏版本", "Game version", "遊戲版本"), Line("*,Auto", 8, versions, ReloadButton(LoadVersions))));
            fields.Children.Add(custom);
        }
        fields.Children.Add(Field(T("端口", "Port", "連接埠"), Line("*,Auto,*", 14, port, Text(T("内存 (MB)", "RAM (MB)", "記憶體 (MB)")), memory)));
        fields.Children.Add(Field(T("联机方式", "Connection", "連線方式"), sharing));
        var eula = new CheckBox { Content = T("我已阅读并同意", "I have read and accept the", "我已閱讀並同意"), MinHeight = 0, Height = 24 };
        if (fresh)
        {
            var guide = Text("");
            guide.Opacity = .7;
            void Guide() => guide.Text = sharing.SelectedIndex == 1
                ? T("自动准备服务端和 Java。默认开启正版验证，启动后可登录 Lolia 开启公网映射。",
                    "Java and the server are installed automatically. After startup, sign in to Lolia for public forwarding.",
                    "自動準備伺服器和 Java。預設開啟正版驗證，啟動後可登入 Lolia 開啟公網映射。")
                : T("自动准备服务端和 Java。默认开启正版验证，好友可以通过陶瓦房间加入。",
                    "Java and the server are installed automatically. Online authentication is enabled. Friends can join via Terracotta.",
                    "自動準備伺服器和 Java。預設開啟正版驗證，好友可以透過陶瓦房間加入。");
            Guide();
            sharing.SelectionChanged += (_, _) => Guide();
            fields.Children.Add(guide);
            fields.Children.Add(Line("Auto,Auto,*", 5, eula, Link(ActionButton("Minecraft EULA", () => Open("https://aka.ms/MinecraftEULA")), 24)));
        }
        else
        {
            fields.Children.Add(Field(T("服务器描述", "Description", "伺服器描述"), motd));
            fields.Children.Add(previewBox);
            fields.Children.Add(Field(T("玩家上限", "Max players", "玩家上限"), players));
            fields.Children.Add(Field(T("游戏模式", "Game mode", "遊戲模式"), mode));
            fields.Children.Add(Field(T("难度", "Difficulty", "難度"), difficulty));
            fields.Children.Add(Row(pvp, whitelist));
        }

        var cancel = Sized(ActionButton(T("取消创建", "Cancel", "取消建立"), () => creating?.Cancel()));
        cancel.IsVisible = false;
        submit.Content = fresh ? T("创建并启动", "Create and start", "建立並啟動") : T("保存设置", "Save settings", "儲存設定");
        var form = Card(T("服务器设置", "Server settings", "伺服器設定"), Column(13, fields, status, Row(submit, cancel)));
        var createPage = fresh ? Page(form) : null;
        Profile? completed = null;
        bool scheduled = false;
        void OpenCompleted()
        {
            // WPF PageLinkServers replaces the bound form, even if the task
            // manager temporarily covers it. Never redirect the covering page.
            if (disposed || scheduled || completed == null || createPage == null ||
                !context.Window.IsCurrentDetail(createPage,out bool transitioning)) return;
            if (transitioning)
            {
                // Attachment happens during the 30 ms invisible mount. Retry
                // until the navigation settles or a different page takes over.
                scheduled = true;
                context.Window.RequestAnimationFrame(_ => { scheduled = false; OpenCompleted(); });
                return;
            }
            var created = completed;
            completed = null;
            try { context.ReplaceDetail(ServerTitle(created),ServerDetails(created)); }
            catch (Exception ex)
            {
                // The store has already committed this profile. Even if the
                // detail fails to build, never offer to submit the form again.
                Status(ex.GetBaseException().Message);
                context.Back();
            }
        }
        submit.Click += async (_, _) =>
        {
            try
            {
                var profile = ReadForm();
                if (!fresh)
                {
                    store.Save(profile);
                    context.ReplaceDetail(ServerTitle(profile),ServerDetails(profile));
                    Status(T("已保存", "Saved", "已儲存"));
                    return;
                }
                if (creating != null || !submit.IsEnabled || versions.SelectedItem == null) return;
                if (eula.IsChecked != true) { Message(eula.Content + " Minecraft EULA"); return; }
                using var operation = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                creating = operation;
                cancel.IsVisible = true;
                submit.IsEnabled = fields.IsEnabled = false;
                var progress = new Progress<string>(s =>
                {
                    if (creating == operation && !operation.IsCancellationRequested && !disposed) Message(s);
                });
                try
                {
                    completed = await Task.Run(() => install.Create(profile,true,((IProgress<string>)progress).Report,
                        operation.Token),operation.Token);
                }
                finally
                {
                    creating = null;
                    submit.IsEnabled = fields.IsEnabled = completed == null;
                    cancel.IsVisible = false;
                }
                if (disposed) return;
                Message("");
                var created = completed;
                OpenCompleted();
                _ = install.Start(created);
                reloadList?.Invoke();
            }
            catch (OperationCanceledException) { Message(T("已取消创建", "Cancelled", "已取消建立")); }
            catch (Exception ex) { Message(ex.GetBaseException().Message); }
        };
        if (createPage != null)
        {
            createPage.AttachedToVisualTree += (_,_) => OpenCompleted();
            _ = LoadVersions();
            return createPage;
        }

        var state = Caption("");
        var addr = $"127.0.0.1:{initial.Port}";
        var start = Sized(ActionButton("", () =>
        {
            if (preparing.ContainsKey(initial.Id) || store.IsRunning(initial)) { _ = StopServerAsync(initial); return; }
            var changed = ReadForm();
            if (changed.Name != initial.Name || changed.Port != initial.Port || changed.MemoryMb != initial.MemoryMb ||
                changed.MaxPlayers != initial.MaxPlayers || changed.GameMode != initial.GameMode || changed.Difficulty != initial.Difficulty ||
                changed.Pvp != initial.Pvp || changed.Whitelist != initial.Whitelist || changed.Motd != initial.Motd || changed.UseLolia != initial.UseLolia)
            {
                Status(T("请先保存设置，再启动服务器", "Save the settings before starting.", "請先儲存設定，再啟動伺服器"));
                return;
            }
            _ = StartServerAsync(initial);
        }));
        var share = Sized(ButtonFor(T("创建联机房间", "Create room", "建立連線房間"), async () =>
        {
            if (roomActive || entering != null) throw new InvalidOperationException(T("请先退出当前房间", "Leave your current room first", "請先離開目前房間"));
            context.Navigate("rooms");
            await StartRoomAsync(null, initial);
        }));
        share.IsVisible = !initial.UseLolia && !context.Settings.HideRooms;
        bool plugins = store.SupportsPlugins(initial);
        string pluginsTitle = T("插件管理", "Manage plugins", "外掛管理");
        var managePlugins = Sized(ActionButton(pluginsTitle, () => context.ShowDetail(pluginsTitle + " - " + initial.Name, Plugins(initial))));
        managePlugins.IsVisible = plugins;
        var actions = Row(start, share, Sized(Copy(T("复制本机地址", "Copy local IP", "複製本機位址"), state, () => addr)), managePlugins);
        var summary = Surface(Column(14, ServerSummary($"{CoreName(initial.Core)} {initial.Version}", state), actions), new Thickness(25, 14, 25, 16));
        var logs = new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 158, TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top, IsUndoEnabled = false, MaxLength = 0,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(2),
            FontSize = 12, FontFamily = new FontFamily("Consolas, Microsoft YaHei UI") };
        ScrollViewer.SetVerticalScrollBarVisibility(logs, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        var command = Edit();
        command.PlaceholderText = T("输入命令，按 Enter 发送", "Enter a command and press Enter", "輸入指令，按 Enter 傳送");
        command.MaxLength = 2048;
        void Send()
        {
            store.SendCommand(initial, command.Text ?? "");
            command.Text = "";
        }
        var send = Sized(ActionButton(T("发送", "Send", "傳送"), Send), 86);
        command.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !send.IsEnabled) return;
            e.Handled = true;
            try { Send(); } catch (Exception ex) { Status(ex.Message); }
        };
        var archive = Sized(ButtonFor(T("移至回收目录", "Archive", "移至回收目錄"), async () =>
        {
            if (await context.ConfirmAsync(T("将整个服务器移到 Servers/Archive？", "Move this server and its worlds to Servers/Archive?",
                    "將整個伺服器移至 Servers/Archive？")))
            {
                store.Archive(initial);
                context.Back();
            }
        }), 140, Red);
        var folder = Sized(ActionButton(T("服务器文件夹", "Server folder", "伺服器資料夾"), () => Open(store.Folder(initial))));
        var world = Sized(ActionButton(T("存档文件夹", "World folder", "存檔資料夾"), () =>
        {
            var path = Path.Combine(store.Folder(initial), "world");
            if (Directory.Exists(path)) Open(path);
            else Status(T("请等待服务器生成世界", "Wait for the server to generate the world.", "請等待伺服器生成世界"));
        }));
        var mods = Sized(ActionButton(plugins ? T("插件文件夹", "Plugin folder", "外掛資料夾") : T("Mod 文件夹", "Mods folder", "Mod 資料夾"), () =>
            Open(plugins ? store.PluginFolder(initial) : Directory.CreateDirectory(Path.Combine(store.Folder(initial), "mods")).FullName)));
        mods.IsVisible = plugins || initial.Core is "Fabric" or "Forge" or "NeoForge";
        var controls = new List<Control> { summary };
        Action? refreshLolia = null;
        if (initial.UseLolia)
        {
            var link = LoliaControls(initial);
            refreshLolia = link.Refresh;
            controls.Add(link.View);
        }
        controls.Add(Card(T("控制台", "Console", "主控台"), logs, Line("*,Auto", 12, command, send)));
        controls.Add(Card(T("服务器文件", "Server files", "伺服器檔案"), Row(folder, world, mods, archive)));
        controls.Add(form);
        var panel = Page(controls.ToArray());
        void Refresh()
        {
            bool running = store.IsRunning(initial), ready = store.IsReady(initial);
            bool starting = preparing.TryGetValue(initial.Id, out var pending);
            bool stopping = store.IsStopping(initial) || pending?.IsCancellationRequested == true;
            state.Text = $"{StateOf(initial)}  ·  {addr}";
            start.IsEnabled = !stopping;
            start.Content = stopping ? T("停止中", "Stopping", "停止中") :
                starting ? T("取消启动", "Cancel startup", "取消啟動") :
                running ? T("停止服务器", "Stop server", "停止伺服器") : T("启动服务器", "Start server", "啟動伺服器");
            start.Foreground = start.BorderBrush = starting || running ? Red : Blue;
            fields.IsEnabled = submit.IsEnabled = archive.IsEnabled = !running && !starting;
            managePlugins.IsEnabled = !starting;
            share.IsEnabled = command.IsEnabled = send.IsEnabled = ready && !stopping;
            var locked = T("停服后可修改设置", "Stop the server to change settings.", "停服後可修改設定");
            if (running) Message(locked); else if (status.Text == locked) Message("");
            var snapshot = store.LogText(initial);
            if (snapshot.Length == 0) snapshot = T("启动服务器后，这里将显示运行日志。", "Server logs appear here after startup.", "啟動伺服器後，這裡將顯示執行日誌。");
            if (logs.Text != snapshot)
            {
                bool atEnd = logs.CaretIndex >= (logs.Text?.Length ?? 0);
                logs.Text = snapshot;
                if (atEnd) logs.CaretIndex = snapshot.Length;
            }
            refreshLolia?.Invoke();
        }
        Refresh();
        panel.AttachedToVisualTree += (_, _) => { updateServer = Refresh; Refresh(); };
        panel.DetachedFromVisualTree += (_, _) => { if (updateServer == Refresh) updateServer = null; };
        return panel;
    }
}
