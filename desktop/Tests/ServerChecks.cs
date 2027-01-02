using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Multiplayer;
using JimmCL.Desktop.Multiplayer.Engine;

internal static class ServerChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture,
        Action<int> pump, Action<Button> click, Action<bool,string> require)
    {
        // Use the real form, detail history and management page. Never bind a
        // port, fetch a version, write an EULA, download a JAR or start Java.
        var pages = (MultiplayerPages)typeof(MainWindow).GetField("network",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        // No platform keychain calls, even on macOS / Linux where storage is
        // outside the test profile. The fake contains no token to restore.
        var probe = new Button();
        MultiplayerPages.RefreshLogout(probe,true,false,false);
        require(probe.IsVisible && probe.IsEnabled,"session-only account can sign out");
        MultiplayerPages.RefreshLogout(probe,true,true,true);
        require(probe.IsVisible && !probe.IsEnabled,"active logout is locked");
        bool saved = false, fail = false;
        int deletes = 0, reads = 0;
        var restore = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forgotten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool>? lookup = null;
        pages.Sessions = new(() => lookup?.Task ?? Task.FromResult(saved),
            () => { reads++; return restore.Task; }, async () =>
            {
                deletes++;
                await forgotten.Task;
                if (fail) throw new IOException("offline test");
                saved = false;
            });
        w.OpenPage("servers");
        Wait(() => Has("我的服务器"),"list");
        pump(motion ? 460 : 16);
        require(ButtonFor("退出 Lolia") == null && reads == 0,"signed-out server list");
        saved = true;
        _ = pages.CheckLoliaSessionAsync();
        Wait(() => ButtonFor("退出 Lolia") is { IsEnabled:true, Width:140, Height:35 },"saved session");
        pump(40);
        capture("server-saved-session");
        require(reads == 0,"server list tried to restore the account");
        lookup = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayedLookup = pages.CheckLoliaSessionAsync();
        var logout = ButtonFor("退出 Lolia")!;
        click(logout);
        require(deletes == 1 && !logout.IsEnabled,"logout must prevent duplicate clicks");
        forgotten.SetResult();
        Wait(() => !logout.IsVisible,"logout completed");
        lookup.SetResult(true);
        Wait(() => delayedLookup.IsCompletedSuccessfully,"delayed session lookup");
        require(!logout.IsVisible && !saved,"late lookup resurrected cleared session");
        lookup = null;
        saved = fail = true;
        _ = pages.CheckLoliaSessionAsync();
        logout.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => logout.IsEnabled && logout.IsVisible && deletes == 2,"failed logout remains retryable");
        fail = false;
        foreach (var scenario in new[] { "direct", "covered", "cancel" })
        {
            using var finish = new ManualResetEventSlim();
            int starts = 0;
            Action<string>? delayed = null;
            var fake = new MultiplayerPages.ServerInstall(() => 25565, _ => ["1.21.1"],
                (item,_,report,token) =>
                {
                    item.Id = Guid.NewGuid().ToString("N");
                    item.UseLolia = scenario == "direct";
                    delayed = report;
                    report("100%");
                    if (!finish.Wait(8000,token)) throw new TimeoutException();
                    return item;
                },
                _ => { starts++; return Task.CompletedTask; });
            var editor = pages.ServerDetails(null,fake);
            w.ShowDetail("新建服务器",editor);
            Wait(() => w.IsCurrentDetail(editor,out var switching) && !switching &&
                ButtonFor("创建并启动") is { IsEnabled:true },"form");
            var submit = ButtonFor("创建并启动")!;
            editor.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Name == "ServerEula").IsChecked = true;
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => Has("100%"),"progress");
            require(!submit.IsEnabled && starts == 0,"server started before installer completion");
            if (scenario == "cancel")
            {
                ButtonFor("取消创建")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => submit.IsEnabled && Has("已取消创建"),"cancellation");
                require(starts == 0,"cancelled server started");
            }
            else
            {
                // A detail covers the editor just like the task manager.
                var cover = new TextBlock { Text = "覆盖页" };
                if (scenario == "covered")
                {
                    w.ShowDetail("任务管理",cover);
                    Wait(() => w.IsCurrentDetail(cover,out var switching) && !switching,"cover");
                }
                finish.Set();
                Wait(() => starts == 1,"automatic startup");
                delayed!("迟到的进度");
                pump(20);
                require(!submit.IsEnabled && !editor.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text is "100%" or "迟到的进度"),"stale completed form");
                if (scenario == "covered")
                {
                    require(w.IsCurrentDetail(cover,out _),"completion hijacked another detail");
                    w.Back();
                }
                Wait(() => Has("控制台") && Has("服务器管理 - 我的服务器"),"management");
                pump(motion ? 530 : 16);
                require(!editor.IsAttachedToVisualTree() && starts == 1 && ButtonFor("保存设置") != null,
                    "server completion did not replace the form exactly once");
                capture(scenario == "direct" ? "server-lolia-restore" : "server-management");
                if (scenario == "direct")
                {
                    Wait(() => reads == 1 && ButtonFor("退出登录") != null && ButtonFor("取消") != null,
                        "logout and cancel visible while restoring");
                    ButtonFor("取消")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Wait(() => ButtonFor("重试登录") != null && ButtonFor("退出登录") != null,
                        "cancel did not preserve the stored session");
                    ButtonFor("重试登录")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Wait(() => reads == 2 && ButtonFor("取消") != null,"saved session retry");
                    ButtonFor("退出登录")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Wait(() => ButtonFor("退出登录") == null && ButtonFor("登录 Lolia") != null,
                        "detail sign-out");
                    restore.SetResult(null);
                    pump(40);
                    require(!saved && deletes == 3 && ButtonFor("退出登录") == null,"detail logout during restore");
                }
            }
            click(ButtonFor("返回")!);
            Wait(() => Has("我的服务器") && !editor.IsAttachedToVisualTree(),"back to list");
            pump(motion ? 430 : 16);
            require(ButtonFor("创建并启动") == null,"Back resurrected the submitted form");
        }
        w.ShowHome();
        Wait(() => ButtonFor("启动游戏") != null,"back to home");
        pump(motion ? 450 : 16);
        CheckExistingServer();

        void CheckExistingServer()
        {
            var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
            require(Path.GetRelativePath(AppContext.BaseDirectory,ctx.Data).StartsWith("isolated-",StringComparison.Ordinal) &&
                ctx.Settings.UpdateMode == 2,"server management requires an isolated profile with updates disabled");
            const string oldName = "松林生存服", newName = "云杉群岛", first = "晨光山谷", second = "海岛新城";
            const string url = "https://assets.example.invalid/spruce-islands.zip";
            const string hash = "0123456789abcdef0123456789abcdef01234567";
            string root = Path.Combine(ctx.Data,"Servers");
            var store = new JimmServerStore(root);
            var server = new JimmServerStore.Profile
            {
                Id = Guid.NewGuid().ToString("N"), Name = oldName, Core = "Paper", Version = "1.21.4",
                LevelName = first, OnlineMode = false, Motd = "欢迎来到松林生存服", MemoryMb = 4096
            };
            string folder = Directory.CreateDirectory(store.Folder(server)).FullName;
            string json = Path.Combine(folder,"jimmcl-server.json");
            string properties = Path.Combine(folder,"server.properties");
            File.WriteAllText(json,JsonSerializer.Serialize(server));
            string firstLevel = World(first), secondLevel = World(second);
            byte[] originalFirst = File.ReadAllBytes(firstLevel), originalSecond = File.ReadAllBytes(secondLevel);
            store.Save(server);
            var wasRounded = ctx.Settings.RoundedLayout;
            var theme = ctx.Settings.CommunityTheme;
            var reduced = MainWindow.GlassReducedMotionFixture;
            var reload = typeof(MainWindow).GetMethod("ReloadSetup",BindingFlags.NonPublic | BindingFlags.Instance)!;
            try
            {
                if (scale == 1.5)
                {
                    MainWindow.GlassReducedMotionFixture = () => false;
                    ctx.Settings.RoundedLayout = true;
                    ctx.Settings.CommunityTheme = MainWindow.BuiltInAppearance(true,true,18);
                    reload.Invoke(w,null);
                    Wait(() => w.GlassFinish,"glass server management");
                    Settle();
                }
                w.OpenPage("servers");
                OpenServer(oldName);
                capture("server-overview");
                Press("重命名");
                var name = Field<TextBox>("ServerName");
                require(!name.IsReadOnly && name.Text == oldName,"rename opens the existing server name");
                name.Text = newName;

                var lens = Field<MainWindow.GlassMenuIndicator>("ServerTabsCapsule");
                var before = lens.Marker;
                var priorClock = MainWindow.NavigationClockFixture;
                try
                {
                    double clock = 0;
                    MainWindow.NavigationClockFixture = () => clock;
                    click(FindAction("世界存档")!);
                    pump(48);
                    clock = 350; // even a delayed first layout must show movement
                    pump(52);
                    var during = lens.Marker;
                    capture("server-tab-switch");
                    clock = 650;
                    Settle();
                    var after = lens.Marker;
                    require(after.Width > 0 && before.X > after.X &&
                        (motion ? before.X > during.X && during.X > after.X : during == after),
                        $"server capsule motion={motion}, enabled={ctx.Settings.Animations}, before={before}, during={during}, after={after}");
                }
                finally { MainWindow.NavigationClockFixture = priorClock; }
                require(Has(first) && FindAction("保存设置") == null && FindAction("打开备份") != null &&
                    Field<Button>("ServerWorldReplaceFolder").IsEnabled && Field<Button>("ServerWorldReplaceZip").IsEnabled &&
                    !w.GetVisualDescendants().OfType<ComboBox>().Any(c => c.IsEffectivelyVisible && c.Name == "ServerWorldPicker"),
                    "worlds offers replacement and backups without a next-start selector");
                capture("server-worlds");

                if (motion && Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_MOTION") == "1")
                {
                    // Step only the navigation clock, so encoding a frame or a busy
                    // test machine cannot skip a portion of the real lens path.
                    int frame = 0;
                    double sampleClock = 0;
                    void Sample(int count)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            pump(15);
                            capture($"server-motion-{frame++:D3}");
                            sampleClock += 1000d / 60;
                        }
                    }
                    try
                    {
                        MainWindow.NavigationClockFixture = () => sampleClock;
                        Sample(6);
                        foreach (string tab in new[] { "服务器设置", "资源包", "世界存档" })
                        {
                            click(FindAction(tab)!);
                            var stops = new HashSet<double>();
                            for (int j = 0; j < 22; j++)
                            {
                                Sample(1);
                                stops.Add(Math.Round(lens.Marker.X,1));
                            }
                            require(stops.Count >= 8, "server tab glide has intermediate positions");
                        }
                    }
                    finally { MainWindow.NavigationClockFixture = priorClock; }
                }
                Press("服务器设置");
                var online = Field<CheckBox>("ServerOnlineMode");
                require(online.IsChecked == false,"previous online-mode setting is loaded");
                online.GetVisualAncestors().OfType<ScrollViewer>().First().ScrollToEnd();
                Settle();
                capture("server-permissions");
                online.IsChecked = true;
                Press("服务器设置");
                Settle();
                capture("server-settings");

                Press("资源包");
                Field<TextBox>("ServerPackUrl").Text = url;
                Field<TextBox>("ServerPackSha1").Text = hash;
                Field<CheckBox>("ServerPackRequired").IsChecked = true;
                Settle();
                capture("server-pack");
                Press("概览");
                require(Read() is { Name:oldName,LevelName:first,OnlineMode:false,ResourcePack:"" },
                    "changing tabs keeps the pending edits off disk");
                Press("保存设置");
                Wait(() => Has("服务器管理 - " + newName) && Has("控制台"),"saved overview uses the new server name");
                var savedProfile = Read();
                require(savedProfile is { Name:newName,LevelName:first,OnlineMode:true,ResourcePack:url,
                        ResourcePackSha1:hash,RequireResourcePack:true,MemoryMb:4096 } &&
                    store.Folder(savedProfile) == folder && File.ReadAllLines(properties).Contains("online-mode=true") &&
                    File.ReadAllBytes(firstLevel).SequenceEqual(originalFirst) &&
                    File.ReadAllBytes(secondLevel).SequenceEqual(originalSecond) &&
                    !File.Exists(Path.Combine(folder,"eula.txt")),"save persists all tabs without moving or changing either world");
                Press("返回");
                OpenServer(newName);
                Press("世界存档");
                require(Has(first) && !Has(second),"reopen the same world after changing server settings");
                var replacement = Directory.CreateDirectory(Path.Combine(ctx.Data,"新世界"));
                File.WriteAllBytes(Path.Combine(replacement.FullName,"level.dat"),originalSecond);
                pages.WorldSourceFixture = zip => zip ? null : replacement.FullName;
                try
                {
                    Press("从文件夹替换");
                    Wait(() => FindAction("替换存档") != null,"show replacement confirmation");
                    capture("server-replace-confirm");
                    Press("取消");
                    Wait(() => FindAction("从文件夹替换")?.IsEffectivelyEnabled == true,"unlock after cancellation");
                    require(File.ReadAllBytes(firstLevel).SequenceEqual(originalFirst) &&
                        !Directory.Exists(ServerWorlds.BackupFolder(store,server)),"canceled replacement does not touch the world");
                    Press("从文件夹替换");
                    Press("替换存档");
                    Wait(() => FindAction("从文件夹替换")?.IsEffectivelyEnabled == true,"unlock after replacement");
                    var backup = Directory.GetDirectories(ServerWorlds.BackupFolder(store,server)).Single();
                    require(Read().LevelName == first && File.ReadAllBytes(firstLevel).SequenceEqual(originalSecond) &&
                        File.ReadAllBytes(Path.Combine(backup,first,"level.dat")).SequenceEqual(originalFirst) &&
                        File.ReadAllBytes(secondLevel).SequenceEqual(originalSecond),"UI replaces only the current world and backs it up");
                    capture("server-replaced");
                }
                finally { pages.WorldSourceFixture = null; }
                Press("服务器设置");
                require(Field<CheckBox>("ServerOnlineMode").IsChecked == true,"reopen the saved online-mode setting");
                Press("资源包");
                require(Field<TextBox>("ServerPackUrl").Text == url && Field<TextBox>("ServerPackSha1").Text == hash &&
                    Field<CheckBox>("ServerPackRequired").IsChecked == true,"reopen the saved resource pack settings");
                Press("返回");
                Wait(() => Has(newName),"return to the renamed server in the list");
                w.ShowHome();
                Wait(() => ButtonFor("启动游戏") != null,"return from server management");
                Settle();
            }
            finally
            {
                if (scale == 1.5)
                {
                    MainWindow.GlassReducedMotionFixture = reduced;
                    ctx.Settings.RoundedLayout = wasRounded;
                    ctx.Settings.CommunityTheme = theme;
                    reload.Invoke(w,null);
                    Settle();
                }
            }

            JimmServerStore.Profile Read() => new JimmServerStore(root).ListServers().Single(p => p.Id == server.Id);
            string World(string title)
            {
                // A minimal gzipped NBT root with a Data compound and its LevelName.
                string path = Path.Combine(Directory.CreateDirectory(Path.Combine(folder,title)).FullName,"level.dat");
                using var file = File.Create(path);
                using var level = new GZipStream(file,CompressionLevel.Fastest);
                var bytes = System.Text.Encoding.UTF8.GetBytes(title);
                level.Write([10,0,0,10,0,4]);
                level.Write("Data"u8);
                level.Write([8,0,9]);
                level.Write("LevelName"u8);
                level.Write([0,checked((byte)bytes.Length)]);
                level.Write(bytes);
                level.Write([0,0]);
                return path;
            }
            void Settle() => pump(motion ? 540 : 24);
            void OpenServer(string title)
            {
                Wait(() => Has(title) && Has("我的服务器"),"list contains " + title);
                Settle();
                click(FindAction(title)!);
                Wait(() => Has("服务器管理 - " + title) && Has("控制台"),"open existing server overview");
                Settle();
            }
            Button? FindAction(string title) => ButtonFor(title) ?? w.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Text == title)
                .SelectMany(t => t.GetVisualAncestors().OfType<Button>()).FirstOrDefault();
            void Press(string title)
            {
                Wait(() => FindAction(title) is { IsEffectivelyEnabled:true },"find " + title);
                var button = FindAction(title)!;
                button.BringIntoView();
                pump(24);
                click(button);
                Settle();
            }
            T Field<T>(string id) where T : Control
            {
                T? Find() => w.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && c.Name == id);
                Wait(() => Find() is { IsEffectivelyEnabled:true },"editable field " + id);
                return Find()!;
            }
        }

        Button? ButtonFor(string text) => w.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && (b.Content as string == text || AutomationProperties.GetName(b) == text));
        bool Has(string text) => w.GetVisualDescendants().OfType<TextBlock>()
            .Any(t => t.IsEffectivelyVisible && t.Text == text);
        void Wait(Func<bool> ready, string label)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.ElapsedMilliseconds < 3500) pump(10);
            require(ready(),$"server {scale}x {label}");
        }
    }
}
