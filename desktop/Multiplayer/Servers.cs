using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Multiplayer.Engine;
using JimmCL.Desktop.Navigation;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
#if SOCIAL_HEADLESS_TESTS
    internal Func<bool,string?>? WorldSourceFixture;
#endif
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
            Open(Directory.CreateDirectory(serversRoot).FullName)));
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
        name.Name = "ServerName";
        name.MaxLength = 80;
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
        motd.MaxLength = 256;
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontSize = 15 };
        if (!string.IsNullOrWhiteSpace(context.MotdFont)) preview.FontFamily = new FontFamily(context.MotdFont);
        void Preview() => Motd.Render(preview, motd.Text ?? "");
        motd.TextChanged += (_, _) => Preview();
        Preview();
        var previewBox = Motd.Frame(preview);
        previewBox.IsVisible = false;
        motd.GotFocus += (_, _) => previewBox.IsVisible = true;
        motd.LostFocus += (_, _) => previewBox.IsVisible = false;

        var online = new CheckBox { Name = "ServerOnlineMode", Content = T("开启正版验证", "Verify Minecraft accounts", "開啟正版驗證"), IsChecked = initial.OnlineMode };
        var warning = Text(T("已允许离线账号加入。玩家身份可能被冒用，仅建议在可信网络中使用。",
            "Offline accounts can join. Players can impersonate others. Use only on trusted networks.",
            "已允許離線帳號加入。玩家身分可能被冒用，僅建議在可信網路中使用。"),12);
        warning.Foreground = Red;
        warning.IsVisible = !initial.OnlineMode;
        online.IsCheckedChanged += (_,_) => warning.IsVisible = online.IsChecked != true;
        var flight = new CheckBox { Content = T("允许飞行", "Allow flight", "允許飛行"), IsChecked = initial.AllowFlight };
        var view = Edit(initial.ViewDistance.ToString());
        var simulation = Edit(initial.SimulationDistance.ToString());
        var protection = Edit(initial.SpawnProtection.ToString());
        var pack = Edit(initial.ResourcePack);
        pack.Name = "ServerPackUrl";
        pack.PlaceholderText = "https://example.com/pack.zip";
        var checksum = Edit(initial.ResourcePackSha1);
        checksum.Name = "ServerPackSha1";
        checksum.PlaceholderText = T("可选，40 位十六进制校验值", "Optional, 40 hexadecimal characters", "選填，40 位十六進位校驗值");
        var required = new CheckBox { Name = "ServerPackRequired", Content = T("玩家必须接受资源包才能加入",
            "Require players to accept the resource pack", "玩家必須接受資源包才能加入"), IsChecked = initial.RequireResourcePack };
        pack.TextChanging += (_,_) =>
        {
            if (pack.Text?.Trim() != initial.ResourcePack && checksum.Text == initial.ResourcePackSha1) checksum.Text = "";
            if (string.IsNullOrWhiteSpace(pack.Text)) { checksum.Text = ""; required.IsChecked = false; }
        };

        Profile ReadForm() => new()
        {
            Id = initial.Id, Name = (name.Text ?? "").Trim(), Core = fresh ? cores[core.SelectedIndex] : initial.Core,
            Version = fresh ? versions.SelectedItem as string ?? "" : initial.Version, CustomJar = custom.IsVisible ? jar.Text : null,
            Port = int.TryParse(port.Text, out int n) ? n : 0, MemoryMb = int.TryParse(memory.Text, out n) ? n : 0,
            MaxPlayers = int.TryParse(players.Text, out n) ? n : 0, GameMode = modes[mode.SelectedIndex],
            Difficulty = difficulties[difficulty.SelectedIndex], Pvp = pvp.IsChecked == true, Whitelist = whitelist.IsChecked == true,
            UseLolia = sharing.SelectedIndex == 1, Motd = motd.Text,
            LevelName = initial.LevelName, OnlineMode = online.IsChecked == true,
            AllowFlight = flight.IsChecked == true, ResourcePack = pack.Text?.Trim() ?? "",
            ResourcePackSha1 = checksum.Text?.Trim() ?? "", RequireResourcePack = required.IsChecked == true,
            ViewDistance = int.TryParse(view.Text, out n) ? n : -1, SimulationDistance = int.TryParse(simulation.Text, out n) ? n : -1,
            SpawnProtection = int.TryParse(protection.Text, out n) ? n : -1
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
        var eula = new CheckBox { Name = "ServerEula", Content = T("我已阅读并同意", "I have read and accept the", "我已閱讀並同意"), MinHeight = 0, Height = 24 };
        if (fresh)
        {
            var guide = Text("");
            guide.Opacity = .7;
            void Guide() => guide.Text = sharing.SelectedIndex == 1
                ? T("自动准备服务端和 Java。默认开启正版验证，启动后可登录 Lolia 开启公网映射。",
                    "Java and the server are installed automatically. After startup, sign in to Lolia for public forwarding.",
                    "自動準備伺服器和 Java。預設開啟正版驗證，啟動後可登入 Lolia 開啟公網映射。")
                : T("自动准备服务端和 Java。默认开启正版验证，好友可以通过陶瓦房间加入。",
                    "Java and the server are installed automatically. Online authentication is enabled by default. Friends can join via Terracotta.",
                    "自動準備伺服器和 Java。預設開啟正版驗證，好友可以透過陶瓦房間加入。");
            Guide();
            sharing.SelectionChanged += (_, _) => Guide();
            fields.Children.Add(guide);
            fields.Children.Add(online);
            fields.Children.Add(warning);
            fields.Children.Add(Line("Auto,Auto,*", 5, eula, Link(ActionButton("Minecraft EULA", () => Open("https://aka.ms/MinecraftEULA")), 24)));
        }
        else
        {
            fields.Children.Add(Field(T("服务器描述", "Description", "伺服器描述"), motd));
            fields.Children.Add(previewBox);
            fields.Children.Add(Caption(T("名称仅在启动器中显示，玩家在游戏中看到的是服务器描述。", "The name is local. Players see the description in their server list.", "名稱僅在啟動器中顯示，玩家在遊戲中看到的是伺服器描述。")));
        }

        var cancel = Sized(ActionButton(T("取消创建", "Cancel", "取消建立"), () => creating?.Cancel()));
        cancel.IsVisible = false;
        submit.Content = fresh ? T("创建并启动", "Create and start", "建立並啟動") : T("保存设置", "Save settings", "儲存設定");
        var createPage = fresh ? Page(Card(T("服务器设置", "Server settings", "伺服器設定"),
            Column(13, fields, status, Row(submit, cancel)))) : null;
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
                    if (!submit.IsEnabled) return;
                    store.Save(profile);
                    reloadList?.Invoke();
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
                changed.Pvp != initial.Pvp || changed.Whitelist != initial.Whitelist || changed.Motd != initial.Motd || changed.UseLolia != initial.UseLolia ||
                changed.OnlineMode != initial.OnlineMode || changed.AllowFlight != initial.AllowFlight ||
                changed.ViewDistance != initial.ViewDistance || changed.SimulationDistance != initial.SimulationDistance ||
                changed.SpawnProtection != initial.SpawnProtection || changed.ResourcePack != initial.ResourcePack ||
                changed.ResourcePackSha1 != initial.ResourcePackSha1 || changed.RequireResourcePack != initial.RequireResourcePack)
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
        share.IsVisible = !initial.UseLolia && !context.Window.Hidden("rooms");
        bool plugins = store.SupportsPlugins(initial);
        string pluginsTitle = T("插件管理", "Manage plugins", "外掛管理");
        var managePlugins = Sized(ActionButton(pluginsTitle, () => context.ShowDetail(pluginsTitle + " - " + initial.Name, Plugins(initial))));
        managePlugins.IsVisible = plugins;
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
            if (await context.WarnAsync(T("将整个服务器移到 Servers/Archive？", "Move this server and its worlds to Servers/Archive?",
                    "將整個伺服器移至 Servers/Archive？")))
            {
                store.Archive(initial);
                context.Back();
            }
        }), 140, Red);
        var folder = Sized(ActionButton(T("服务器文件夹", "Server folder", "伺服器資料夾"), () => Open(store.Folder(initial))));
        var world = Sized(ActionButton(T("存档文件夹", "World folder", "存檔資料夾"), () =>
        {
            var path = ServerWorlds.PathFor(store,initial,initial.LevelName);
            if (Directory.Exists(path)) Open(path);
            else Status(T("请等待服务器生成世界", "Wait for the server to generate the world.", "請等待伺服器生成世界"));
        }));
        var mods = Sized(ActionButton(plugins ? T("插件文件夹", "Plugin folder", "外掛資料夾") : T("Mod 文件夹", "Mods folder", "Mod 資料夾"), () =>
            Open(plugins ? store.PluginFolder(initial) : Directory.CreateDirectory(Path.Combine(store.Folder(initial), "mods")).FullName)));
        mods.IsVisible = plugins || initial.Core is "Fabric" or "Forge" or "NeoForge";
        var controls = new List<Control>();
        Action? refreshLolia = null;
        if (initial.UseLolia)
        {
            var link = LoliaControls(initial);
            refreshLolia = link.Refresh;
            controls.Add(link.View);
        }
        controls.Add(Card(T("控制台", "Console", "主控台"), logs, Line("*,Auto", 12, command, send)));
        controls.Add(Card(T("服务器文件", "Server files", "伺服器檔案"), Row(folder, mods, archive)));
        bool busy = false;
        Action? refreshControls = null;
        async Task ProcessFile(bool zip, bool importing)
        {
            if (busy || !submit.IsEnabled) return;
            busy = true;
            refreshControls?.Invoke();
            try
            {
                string? source;
#if SOCIAL_HEADLESS_TESTS
                if (importing && WorldSourceFixture != null) source = WorldSourceFixture(zip);
                else
#endif
                source = zip ? await context.ChooseFileAsync() : await context.ChooseFolderAsync();
                if (source == null || disposed) return;
                if (zip && !source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(T("请选择 ZIP 压缩包。", "Choose a ZIP file.", "請選擇 ZIP 壓縮檔。"));
                var token = closing.Token;
                if (importing)
                {
                    string incoming = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
                    if (!await context.WarnAsync(T(
                        $"用「{incoming}」替换「{initial.LevelName}」？原存档会自动备份，替换后立即生效。",
                        $"Replace “{initial.LevelName}” with “{incoming}”? The current world will be backed up automatically. This takes effect immediately.",
                        $"用「{incoming}」替換「{initial.LevelName}」？原存檔會自動備份，替換後立即生效。"),
                        T("替换世界存档","Replace world","替換世界存檔"),T("替换存档","Replace","替換存檔")) || disposed) return;
                    Message(T("正在检查并替换存档……","Checking and replacing world…","正在檢查並替換存檔……"));
                    string backup = await ServerWorlds.ReplaceAsync(store,initial,source,zip,token);
                    if (disposed) return;
                    Message("");
                    Status(backup.Length == 0 ? T("已放入新存档","World installed","已放入新存檔") :
                        T("已替换世界存档，原存档已备份","World replaced. The previous world was backed up.","已替換世界存檔，原存檔已備份"));
                }
                else
                {
                    Message(T("正在计算校验值……", "Calculating checksum…", "正在計算校驗值……"));
                    await using var stream = new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,81920,true);
                    var digest = await System.Security.Cryptography.SHA1.HashDataAsync(stream,token);
                    checksum.Text = Convert.ToHexStringLower(digest);
                    Message("");
                }
            }
            catch (OperationCanceledException) { Message(""); }
            catch (Exception e)
            {
                Message((importing ? T("存档替换失败。","World replacement failed. ","存檔替換失敗。") : "") + e.GetBaseException().Message);
            }
            finally { busy = false; if (!disposed) refreshControls?.Invoke(); }
        }

        var replaceFolder = Sized(ButtonFor(T("从文件夹替换","Use folder","從資料夾替換"), () => ProcessFile(false,true)),140,Blue);
        replaceFolder.Name = "ServerWorldReplaceFolder";
        var replaceZip = Sized(ButtonFor(T("从 ZIP 替换","Use ZIP","從 ZIP 替換"), () => ProcessFile(true,true)),130);
        replaceZip.Name = "ServerWorldReplaceZip";
        var backups = Sized(ActionButton(T("打开备份","Backups","開啟備份"), () =>
        {
            var path = ServerWorlds.BackupFolder(store,initial);
            if (Directory.Exists(path)) Open(path);
            else Status(T("还没有存档备份","No world backups yet.","還沒有存檔備份"));
        }),116);
        var worldsForm = Row(replaceFolder,replaceZip);
        var worlds = Card(T("世界存档", "Worlds", "世界存檔"),
            Line("*,Auto",12,Field(T("当前存档", "Current world", "目前存檔"), Text(initial.LevelName)),world),
            Text(T("停服后，选择包含 level.dat 的存档文件夹或 ZIP 压缩包。替换时会自动备份原存档，服务器的存档目录保持不变。",
                "Stop the server and choose a world folder or ZIP containing level.dat. The current world is backed up and the folder name stays the same.",
                "停服後，選擇含有 level.dat 的存檔資料夾或 ZIP 壓縮檔。替換時會自動備份原存檔，伺服器的存檔目錄保持不變。"),13),
            worldsForm);
        var settings = Column(15, Card(T("基本信息", "General", "基本資訊"),fields),
            Card(T("玩家与权限", "Players and permissions", "玩家與權限"),
                Field(T("玩家上限", "Max players", "玩家上限"),players), Row(online,whitelist,pvp,flight),warning),
            Card(T("游戏规则", "Gameplay", "遊戲規則"),
                Field(T("游戏模式", "Game mode", "遊戲模式"),Line("*,Auto,*",14,mode,Text(T("难度","Difficulty","難度")),difficulty)),
                Field(T("视距（区块）", "View (chunks)", "視距（區塊）"),Line("*,Auto,*",14,view,Text(T("模拟距离","Simulation","模擬距離")),simulation)),
                Field(T("出生点保护", "Spawn radius", "出生點保護"),protection),
                Text(T("视距和模拟距离为 2 至 32 个区块。出生点保护以方块为单位，设为 0 可关闭。",
                    "Use 2 to 32 chunks for both distances. Spawn protection is in blocks. Set it to 0 to disable it.",
                    "視距和模擬距離為 2 至 32 個區塊。出生點保護以方塊為單位，設為 0 可關閉。"),12)));
        var packs = Card(T("默认资源包（材质包）", "Server resource pack", "預設資源包（材質包）"),
            Text(T("玩家加入时会收到资源包。请填写可直接下载 ZIP 的 HTTPS 地址。",
                "Joining players get this pack. Enter a direct HTTPS link to the ZIP file.",
                "玩家加入時會收到資源包。請填寫可直接下載 ZIP 的 HTTPS 位址。")),
            Field(T("下载地址", "Download URL", "下載位址"),pack),
            Field("SHA-1",Line("*,Auto",10,checksum,
                Sized(ButtonFor(T("从 ZIP 计算", "Hash ZIP", "從 ZIP 計算"),() => ProcessFile(true,false)),116))),
            required,
            Row(Sized(ActionButton(T("清除资源包", "Clear pack", "清除資源包"), () =>
                { pack.Text = checksum.Text = ""; required.IsChecked = false; })),
                Text(T("计算校验值只读取本地文件，不会上传。", "The ZIP is read locally and never uploaded.", "計算校驗值只讀取本機檔案，不會上傳。"),12)));
        Control[] sections = [Column(15,controls.ToArray()),worlds,settings,packs];
        string[] titles = [T("概览","Overview","概覽"),T("世界存档","Worlds","世界存檔"),
            T("服务器设置","Settings","伺服器設定"),T("资源包","Resource pack","資源包")];
        var tabs = titles.Select(title => new Button { Content = title, HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0, Padding = new Thickness(4,0),Height = 32 }).ToArray();
        foreach (var tab in tabs) tab.Classes.Add("flat");
        var menu = new MainWindow.GlassMenuPresenter(context.Window,Line("*,*,*,*",6,tabs),true,prefix:"ServerTabs");
        int current = -1;
        void Switch(int next)
        {
            if (current == next) return;
            menu.Select(tabs[next],current >= 0);
            submit.IsVisible = next != 1;
            backups.IsVisible = next == 1;
            for (int i = 0; i < sections.Length; i++)
            {
                if (i == next) tabs[i].Foreground = Blue;
                else tabs[i].ClearValue(Button.ForegroundProperty);
                sections[i].IsVisible = i == next;
            }
            if (current >= 0)
            {
                PageMotion.Reset(sections[current]);
                PageMotion.Enter(sections[next],false);
            }
            current = next;
        }
        for (int i = 0; i < tabs.Length; i++)
        {
            int index = i;
            tabs[i].Click += (_,_) => Switch(index);
        }
        Switch(0);
        var rename = Sized(ActionButton(T("重命名","Rename","重新命名"), () =>
        {
            Switch(2);
            name.Focus();
            name.SelectAll();
        }),90);
        var summary = Surface(Column(12,
            Line("*,Auto,Auto",12,ServerSummary(initial.Name,state),rename,start),
            Row(share,Sized(Copy(T("复制本机地址", "Copy local IP", "複製本機位址"), state, () => addr)),managePlugins)),
            new Thickness(18,14));
        submit.Width = 116;
        var toolbar = Surface(Column(8,Line("*,116",16,menu,new Grid { Children = { submit,backups } }),status),new Thickness(10,7));
        var panel = Page(summary,toolbar,Column(15,sections));
        void Refresh()
        {
            bool running = store.IsRunning(initial), ready = store.IsReady(initial);
            bool starting = preparing.TryGetValue(initial.Id, out var pending);
            bool stopping = store.IsStopping(initial) || pending?.IsCancellationRequested == true;
            state.Text = $"{StateOf(initial)}  ·  {CoreName(initial.Core)} {initial.Version}  ·  {addr}";
            start.IsEnabled = !stopping && !busy;
            start.Content = stopping ? T("停止中", "Stopping", "停止中") :
                starting ? T("取消启动", "Cancel startup", "取消啟動") :
                running ? T("停止服务器", "Stop server", "停止伺服器") : T("启动服务器", "Start server", "啟動伺服器");
            start.Foreground = start.BorderBrush = starting || running ? Red : Blue;
            settings.IsEnabled = packs.IsEnabled = worldsForm.IsEnabled = rename.IsEnabled =
                submit.IsEnabled = archive.IsEnabled = !running && !starting && !stopping && !busy;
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
        refreshControls = Refresh;
        Refresh();
        panel.AttachedToVisualTree += (_, _) => { updateServer = Refresh; Refresh(); };
        panel.DetachedFromVisualTree += (_, _) => { if (updateServer == Refresh) updateServer = null; };
        return panel;
    }
}
