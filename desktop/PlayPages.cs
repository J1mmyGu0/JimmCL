using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Clients;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    GameEngine Game => new(ctx.Root);
    static string DisplayName(string id, InstanceSettings settings) => string.IsNullOrWhiteSpace(settings.Name) ? id : settings.Name;
    void Activate(string id)
    {
        ctx.SelectVersion(id);
        cached.Clear();
        _ = Navigate("home");
    }
    void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        ctx.Open(folder);
    }

    async Task MoveGameDirectory()
    {
        if (operation != null || runningGames != 0)
            throw new InvalidOperationException(T("请先关闭游戏并等待任务结束。","Close running games and finish active tasks first.","請先關閉遊戲並等候工作結束。"));
        var original = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ctx.Root));
        var parent = await ctx.ChooseFolderAsync();
        if (parent == null) return;
        var target = Path.GetFullPath(Path.Combine(parent, ".minecraft"));
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!Path.GetFileName(original).Equals(".minecraft",comparison) ||
            Directory.Exists(target) || File.Exists(target) ||
            target.StartsWith(original + Path.DirectorySeparatorChar,comparison) ||
            ctx.Data.StartsWith(original + Path.DirectorySeparatorChar,comparison))
            throw new InvalidOperationException(T("请选择同一磁盘上没有 .minecraft 的其他目录。",
                "Choose a different folder on the same volume without a .minecraft directory.","請選取同一磁碟上沒有 .minecraft 的其他資料夾。"));
        foreach (var path in new[] { original,parent })
            for (DirectoryInfo? dir = new(path); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(T("无法移动链接目录。","Cannot move linked folders.","無法移動連結目錄。"));
        if (!await ctx.ConfirmAsync(T("移动整个游戏目录（含所有存档）？共用此目录的其他启动器也需要重新选择位置。",
            "Move the entire game folder, including worlds? Other launchers sharing it will need the new location.",
            "移動整個遊戲目錄（含所有存檔）？共用此目錄的其他啟動器也需要重新選擇位置。") +
            "\n" + original + "\n→ " + target)) return;
        if (ctx.Root != original || operation != null || runningGames != 0) return;
        var oldProfiles = S.Instances;
        var oldFolders = S.Folders;
        var profiles = oldProfiles.ToDictionary(pair =>
            pair.Key.StartsWith(original + Path.DirectorySeparatorChar,comparison)
                ? Path.Combine(target, Path.GetRelativePath(original,pair.Key)) : pair.Key, pair => pair.Value);
        Directory.Move(original,target);
        try
        {
            S.Instances = profiles;
            S.Root = target;
            S.Folders = oldFolders.Where(f => !f.Equals(original,comparison)).ToList();
            ctx.Save();
        }
        catch
        {
            S.Instances = oldProfiles; S.Root = original; S.Folders = oldFolders;
            Directory.Move(target,original);
            throw;
        }
        cached.Clear();
        RefreshPage();
    }

    Control Home()
    {
        var engine = Game;
        var ids = engine.Installed().ToArray();
        if (!ids.Contains(S.Version)) ctx.SelectVersion(ids.FirstOrDefault() ?? "");
        var version = S.Version;
        var profile = ctx.For(version);
        var details = engine.Describe(version);
        var account = ctx.Account;
        var display = version == "" ? T("还没有游戏实例","No instances yet","尚無遊戲實例") : DisplayName(version, profile);
        var primary = ActionButton(version == "" ? T("安装 Minecraft","Install Minecraft","安裝 Minecraft")
            : T("启动游戏","Play","啟動遊戲"), () => version == "" ? Navigate("install") : Run(Launch),true);
        primary.Height = 52; primary.MinWidth = 175; primary.FontSize = 18;
        var buttons = Row(primary, ActionButton(T("实例选择","Instances","實例選擇"), () => Navigate("instances")));
        if (version != "") buttons.Children.Add(ActionButton(T("实例设置","Settings","實例設定"),() => Navigate("instance")));
        var accountMode = account.Type switch { "mojang" => account.AuthServer!, "msa" => "Microsoft",
            _ => T("离线模式","Offline","離線模式") };
        var clientMenu = Row(ActionButton("Horizon",() => Navigate("horizon")), ActionButton("Lunar Client",() => Navigate("lunar")));
        var selected = new ClientPreferences(ctx);
        string? selectedKind = selected.LunarSelectedProfileId.HasValue ? "lunar" :
            string.IsNullOrWhiteSpace(selected.HorizonSelectedTag) ? null : "horizon";
        if (selectedKind != null)
        {
            string label = selectedKind == "lunar" ? "Lunar Client" : "Horizon · " + selected.HorizonSelectedTag;
            clientMenu.Children.Add(ActionButton(T("启动上次选择的 ","Play selected ","啟動上次選擇的 ") + label, async () =>
            {
                await Navigate(selectedKind);
                if (current == selectedKind) await clients.LaunchSelectedAsync(selectedKind);
            }, true));
        }
        return Scroll(Card(Text(display,28),
                Text(version.Length == 0 ? T("选择游戏文件夹，或从资源页安装新版本。","Choose a game folder or install a version from Resources.","選擇遊戲資料夾，或從資源頁安裝新版本。")
                    : string.Join("  ·  ",new[] { "Minecraft " + details.Minecraft, details.Loader, ctx.Instance }.Where(x => x.Length > 0))),
                buttons),
            Card(Text(account.Name + "   ·   " + accountMode,18),
                Row(ActionButton(T("切换账号","Switch account","切換帳號"),() => Navigate("accounts")),
                    ActionButton(T("皮肤衣柜","Wardrobe","皮膚衣櫃"),() => Navigate("skins")),
                    ActionButton(T("Mod 管理","Mods","Mod 管理"),() => Navigate("mods")),
                    Click(T("游戏文件夹","Game folder","遊戲資料夾"),() => OpenFolder(ctx.Instance)))),
            Card(Text(T("其他客户端","Other clients","其他用戶端"),18),
                clientMenu),
            Card(Text(T("请支持 Minecraft 正版和原作者龙腾猫跃。","Support Minecraft and the original PCL author, 龙腾猫跃.","請支持 Minecraft 正版和原作者龙腾猫跃。")),
                Row(Click("Minecraft",() => ctx.Open("https://www.minecraft.net/")),
                    Click(T("赞助 PCL","Support PCL","贊助 PCL"),() => ctx.Open("https://meloong.com/afd/a/LTCat")))));
    }

    int runningGames;
    async Task Launch(CancellationToken token)
    {
        var engine = Game;
        string id = ctx.Version;
        var instance = ctx.For(id);
        string? address = null;
        int port = 25565;
        if (instance.Server.Trim() is { Length: > 0 } server)
        {
            var uri = new Uri("minecraft://" + server);
            address = uri.Host; port = uri.Port > 0 ? uri.Port : 25565;
        }
        var options = new GameOptions(string.IsNullOrWhiteSpace(instance.JavaPath) ? ctx.JavaPath : instance.JavaPath,
            instance.MemoryMb > 0 ? instance.MemoryMb : S.MemoryMb,
            instance.Isolate ?? S.Isolate, instance.Jvm, instance.Arguments)
        {
            Width = instance.Width, Height = instance.Height, FullScreen = instance.FullScreen,
            Server = address, ServerPort = port, OfflineSkinPath = ctx.Account.Type == "legacy" ? ctx.OfflineSkinPath : null
        };
        Report(T("正在准备游戏…","Preparing Minecraft…","正在準備遊戲…"));
        var account = await ctx.GetAccountAsync(token);
        var process = await engine.LaunchAsync(id, account, options, new Progress<string>(ctx.Status), token);
        runningGames++;
        playlist.OnGameStarted();
        Report(T("游戏已启动","Minecraft started","遊戲已啟動") + " · " + id);
        if (S.HideDuringPlay) Hide();
        _ = WaitForGame();
        async Task WaitForGame()
        {
            try
            {
                await process.WaitForExitAsync(closing.Token);
                if (disposed) return;
                runningGames--;
                playlist.OnGameExited();
                if (!IsVisible && runningGames == 0) Show();
                Report($"{id} · {T("游戏已退出","Game exited","遊戲已結束")} ({process.ExitCode})");
                if (process.ExitCode != 0 && await ctx.ConfirmAsync(T("要打开百宝箱分析崩溃日志吗？","Open Toolbox to inspect the crash log?","要開啟百寶箱分析當機記錄嗎？")))
                    await Navigate("tools");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Report(ex.Message); }
        }
    }

    Control Instances()
    {
        var roots = new ComboBox { ItemsSource = S.Folders.ToArray(), SelectedItem = S.Root, MaxWidth = 540 };
        var query = Field("",T("搜索版本或自定义名称","Search instances","搜尋版本或自訂名稱"));
        var list = Column();
        var engine = Game;
        var installed = engine.Installed().ToArray();
        int limit = 35;
        void Fill()
        {
            list.Children.Clear();
            var rows = installed.Select(id => (Id:id, Options:ctx.For(id)))
                .Where(r => (r.Id + " " + r.Options.Name).Contains(query.Text?.Trim() ?? "",StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.Options.Favorite).ThenByDescending(r => r.Id, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var row in rows.Take(limit))
            {
                var id = row.Id;
                var opts = row.Options;
                var favorite = Click(opts.Favorite ? "★" : "☆",() => { opts.Favorite = !opts.Favorite; ctx.Save(); Fill(); });
                var select = ActionButton(T("选择","Select","選取"), () => { Activate(id); return Task.CompletedTask; },id == S.Version);
                list.Children.Add(Card(Text(DisplayName(id,opts),18),Text(id),
                    Row(select,favorite,ActionButton(T("设置","Settings","設定"),async () =>
                    {
                        ctx.SelectVersion(id); cached.Clear(); await Navigate("instance");
                    }),Click(T("文件夹","Folder","資料夾"),() => ctx.Open(Path.Combine(ctx.Root,"versions",id))))));
            }
            if (rows.Count == 0) list.Children.Add(Text(T("没有匹配的实例","No matching instances","沒有符合的實例")));
            if (rows.Count > limit) list.Children.Add(Click(T("显示更多","Show more","顯示更多"), () => { limit += 35; Fill(); }));
        }
        async Task SetRoot(string? folder)
        {
            if (folder == null || !Directory.Exists(folder) || folder == S.Root) return;
            if (!await ctx.ConfirmAsync(T("使用这个游戏目录？其中的游戏文件将与其他启动器共享。","Use this folder? Its game files will be shared with other launchers.","使用這個遊戲目錄？其中的遊戲檔案將與其他啟動器共用。") + "\n" + folder)) return;
            S.Root = folder;
            ctx.SelectVersion("");
            cached.Clear();
            RefreshPage();
        }
        query.TextChanged += (_,_) => { limit = 35; Fill(); };
        Fill();
        return Scroll(Card(Text(T("游戏文件夹","Game folders","遊戲資料夾"),19),roots,
            Row(ActionButton(T("切换","Switch","切換"),() => SetRoot(roots.SelectedItem as string)),
                ActionButton(T("添加文件夹","Add folder","新增資料夾"),async () => await SetRoot(await ctx.ChooseFolderAsync())),
                ActionButton(T("移动当前目录","Move current folder","移動目前目錄"),MoveGameDirectory),
                ActionButton(T("安装新版本","Install version","安裝新版本"), () => Navigate("install")),
                ActionButton("Horizon",() => Navigate("horizon")), ActionButton("Lunar Client",() => Navigate("lunar"))),query),list);
    }

    static NumericUpDown Number(int value,int min,int max,int step = 1) =>
        new() { Minimum = min, Maximum = max, Increment = step, Value = Math.Clamp(value,min,max), MinWidth = 122, FormatString = "0" };

    Control InstanceOptions()
    {
        if (S.Version == "") return Scroll(ActionButton(T("选择实例","Select instance","選取實例"),() => Navigate("instances")));
        var id = S.Version;
        var option = ctx.For(id);
        var name = Field(option.Name,id);
        var isolated = new CheckBox { IsThreeState = true, IsChecked = option.Isolate,
            Content = T("实例隔离（横线表示跟随全局）","Isolate instance (dash inherits global setting)","實例隔離（橫線代表跟隨全域）") };
        var java = Field(option.JavaPath, T("留空跟随全局","Inherit global Java","留空跟隨全域"));
        var memory = Number(option.MemoryMb,0,1048576,256);
        var width = Number(option.Width,320,32768); var height = Number(option.Height,240,32768);
        var full = Check(T("全屏","Full screen","全螢幕"),option.FullScreen);
        var server = Field(option.Server,"example.org:25565");
        var jvm = Field(option.Jvm,"-XX:…"); var game = Field(option.Arguments,"--…");
        var save = ActionButton(T("保存设置","Save","儲存設定"),async () =>
        {
            option.Name = name.Text?.Trim() ?? ""; option.Isolate = isolated.IsChecked;
            option.JavaPath = java.Text?.Trim() ?? ""; option.MemoryMb = (int)memory.Value.GetValueOrDefault();
            option.Jvm = jvm.Text ?? ""; option.Arguments = game.Text ?? ""; option.Server = server.Text ?? "";
            option.Width = (int)(width.Value ?? 960); option.Height = (int)(height.Value ?? 540); option.FullScreen = full.IsChecked == true;
            ctx.Save(); cached.Clear(); await Navigate("home");
        },true);
        return Scroll(Card(Text(id,20), Text(T("自定义名称","Display name","自訂名稱")),name,isolated,
            Text(T("Java 路径","Java path","Java 路徑")),java,
            Row(Text(T("内存 MiB（0 跟随全局）","Memory MiB (0 inherits)","記憶體 MiB（0 跟隨全域）")),memory),
            Row(Text(T("窗口大小","Window size","視窗大小")),width,Text("×"),height,full),
            Text(T("自动加入服务器","Join server","自動加入伺服器")),server,Text("JVM"),jvm,
            Text(T("游戏参数","Game arguments","遊戲參數")),game,Row(save,ActionButton(T("管理 Mod","Manage mods","管理 Mod"), () => Navigate("mods")))),
            Card(Text(T("游戏目录","Game directories","遊戲目錄"),18),
                ActionButton(T("校验并补全游戏文件","Check and repair game files","校驗並補齊遊戲檔案"),
                    () => Run(async ct =>
                    {
                        await ctx.InstallAsync(id,ct);
                        Report(T("文件校验完成","Game files checked","檔案校驗完成"));
                    })),
                Row(new[]{"mods","saves","resourcepacks","shaderpacks","screenshots","logs"}.Select(folder =>
                    (Control)Click(folder,() => OpenFolder(Path.Combine(ctx.Instance,folder)))).ToArray())));
    }

    Control Install()
    {
        var query = Field("",T("输入版本号","Filter by version","輸入版本號"));
        var stable = Check(T("仅正式版","Releases only","僅正式版"),true);
        var versions = new ListBox { Height = 275 };
        var loader = new ComboBox { ItemsSource = new[] { T("原版","Vanilla","原版"), "Fabric","Quilt","Forge","NeoForge" }, SelectedIndex = 0 };
        var builds = new ComboBox { MinWidth = 195, IsVisible = false };
        IReadOnlyList<GameVersion> catalog = [];
        void Filter()
        {
            versions.ItemsSource = catalog.Where(v => (stable.IsChecked != true || v.Type == "release") &&
                v.Id.Contains(query.Text?.Trim() ?? "",StringComparison.OrdinalIgnoreCase)).ToArray();
            versions.SelectedIndex = 0;
        }
        Task Reload() => Run(async ct => { catalog = await Game.CatalogAsync(ct); Filter(); Report($"{catalog.Count} Minecraft"); });
        int generation = 0;
        async Task Loaders()
        {
            var currentLookup = ++generation;
            builds.ItemsSource = null;
            builds.IsVisible = loader.SelectedIndex > 0;
            if (!builds.IsVisible || versions.SelectedItem is not GameVersion game || loader.SelectedItem is not string type) return;
            try
            {
                var result = await Game.LoadersAsync(game.Id,type,closing.Token);
                if (currentLookup != generation) return;
                builds.ItemsSource = result;
                if (result.Count > 0) builds.SelectedIndex = 0;
                else Report(T("没有匹配的加载器","No compatible loader","沒有相符的載入器"));
            }
            catch (Exception e) { if (currentLookup == generation) Report(e.Message); }
        }
        versions.SelectionChanged += async (_,_) => await Loaders();
        loader.SelectionChanged += async (_,_) => await Loaders();
        query.TextChanged += (_,_) => Filter(); stable.IsCheckedChanged += (_,_) => Filter();
        var install = ActionButton(T("安装","Install","安裝"),()=>Run(async ct=>
        {
            if (versions.SelectedItem is not GameVersion game) return;
            var engine = Game;
            var id = game.Id;
            var root = ctx.Root;
            if (loader.SelectedIndex > 0)
            {
                if (builds.SelectedItem is not string build) throw new InvalidOperationException(T("请选择加载器版本","Select a loader version","請選取載入器版本"));
                id = await engine.InstallLoaderAsync(id,(string)loader.SelectedItem!,build,new Progress<string>(ctx.Status),ct);
            }
            else await engine.InstallAsync(id,new Progress<string>(ctx.Status),ct);
            if (ctx.Root == root) Activate(id);
            Report(T("安装完成","Installed","安裝完成") + " · " + id);
        }),true);
        var control = Scroll(Card(Text(T("安装 Minecraft","Install Minecraft","安裝 Minecraft"),21),
            Row(query,stable,ActionButton(T("刷新","Refresh","重新整理"), Reload)),versions,Row(loader,builds,install)),
            Card(ActionButton(T("搜索资源与导入整合包","Resources and modpacks","搜尋資源與匯入整合包"),() => Navigate("browse"))));
        control.Loaded += async (_,_) => { if (catalog.Count == 0) await Reload(); };
        return control;
    }
}
