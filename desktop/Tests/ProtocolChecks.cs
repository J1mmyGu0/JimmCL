using System.Diagnostics;
using System.Reflection;
using System.IO.Pipes;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Multiplayer.Engine;
using JimmCL.Desktop.Platform;
using JimmCL.Desktop.ResourcesUi;

internal static class ProtocolChecks
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Run(Action<bool, string> require, bool skipRegistration = false)
    {
        void Valid(string uri, bool openOnly, string? page, string? search)
        {
            var request = JimmProtocolParser.Parse(uri);
            require(request.Valid && request.OpenOnly == openOnly && request.PageId == page && request.SearchQuery == search,
                "JimmCL protocol parses " + uri);
        }
        Valid("JimmCL://", true, null, null);
        Valid("jimmcl://open", true, null, null);
        Valid("JIMMCL://OPEN/", true, null, null);
        Valid("jimmcl://launch", false, "home", null);
        Valid("jimmcl://download", false, "install", null);
        Valid("jimmcl://resources", false, "install", null);
        Valid("jimmcl://setup", false, "settings", null);
        Valid("jimmcl://link", false, "rooms", null);
        Valid("jimmcl://multiplayer/servers", false, "servers", null);
        Valid("jimmcl://social/friends", false, "friends", null);
        Valid("jimmcl://more", false, "about", null);
        Valid("jimmcl://more/help", false, "help", null);
        Valid("jimmcl://more/about/", false, "about", null);
        Valid("jimmcl://settings/language", false, "language", null);
        Valid("jimmcl://download/resourcepack?q=faithful", false, "resourcepack", "faithful");
        Valid("jimmcl://download?q=jei", false, "browse", "jei");
        Valid("jimmcl://browse?q=Fabric%20Loader", false, "browse", "Fabric Loader");
        Valid("jimmcl://pack?q=sky+block", false, "pack", "sky block");
        Valid("jimmcl://browse?q=%E6%A8%A1%E7%BB%84", false, "browse", "模组");
        // Cover every sidebar page by its English label and by its original id.
        (string route,string id)[] labels =
        [
            ("play", "home"), ("play/select-version", "instances"), ("play/version-settings", "instance"),
            ("play/mods", "mods"), ("play/accounts", "accounts"), ("play/activity", "activity"),
            ("play/running-tasks", "online-tasks"), ("resources/minecraft", "install"),
            ("download/horizon", "horizon"), ("download/lunar", "lunar"), ("download/mod", "browse"),
            ("download/horizon-mod", "horizon-mod"), ("download/modpacks", "pack"),
            ("download/data-packs", "datapack"), ("download/resource-packs", "resourcepack"),
            ("download/shaders", "shader"), ("download/worlds", "world"), ("download/plugins", "plugin"),
            ("download/skins", "skins"), ("social/networks", "friends"), ("social/multiplayer", "rooms"),
            ("network/servers", "servers"), ("setting/launch", "settings"), ("setting/multiplayer", "link-settings"),
            ("settings/personalization", "appearance"), ("setting/other", "system"), ("setting/language", "language"),
            ("setting/updates", "updates"), ("more/help", "help"), ("more/about-and-credits", "about"),
            ("more/toolbox", "tools"), ("more/migration", "migration"), ("me", "profile"),
            ("wardrobe/skins", "wardrobe"), ("wardrobe/capes", "capes")
        ];
        foreach (var (route, id) in labels)
        {
            Valid("JimmCL://" + route, false, id, null);
            Valid("JimmCL://" + id, false, id, null);
        }
        Valid("JimmCL://NETWORK/", false, "friends", null);
        Valid("JimmCL://networks", false, "friends", null);
        Valid("JimmCL://social", false, "friends", null);
        Valid("JimmCL://network/multiplayer", false, "rooms", null);
        Valid("JimmCL://setting", false, "settings", null);
        Valid("JimmCL://setting/network", false, "link-settings", null);
        Valid("JimmCL://download/mods?q=jei", false, "browse", "jei");
        Valid("JimmCL://Resources/ModPacks/?Q=Sky+Factory", false, "pack", "Sky Factory");

        string[] invalid =
        [
            "", " ", "JimmCL:download", "https://example.com/", "file:///C:/Windows/System32/cmd.exe",
            "JimmCL:///download", "JimmCL://download:80", "JimmCL://user@download", "JimmCL://download/unknown",
            "JimmCL://download//", "JimmCL://download?q=", "JimmCL://download?q=   ", "JimmCL://download?q=a&q=b",
            "JimmCL://download?q=x&y=1", "JimmCL://download?other=x", "JimmCL://download?q=" + new string('a', 81),
            "JimmCL://download?q=x#fragment", "JimmCL://more#fragment", "JimmCL://more?q=x", "JimmCL://open?x=1",
            "JimmCL://download/install?q=x", "jimmcl://download\n", " jimmcl://download", "jimmcl://download ",
            "jimmcl://browse?q=%", "jimmcl://browse?q=%2", "jimmcl://browse?q=%GG",
            "jimmcl://browse?q=%00", "jimmcl://browse?q=%0A", "jimmcl://setup/../../tools",
            "jimmcl://browse?q=x&command=calc", "jimmcl://download?url=https://example.com/game.jar",
            "jimmcl://setting/mods", "jimmcl://network/download", "jimmcl://more/language",
            "jimmcl://wardrobe/capes?q=test", "jimmcl://network/servers/connect", "jimmcl://setting/network?q=address",
            "jimmcl://download/../about", "jimmcl://network/%2E%2E", "jimmcl://setting//language",
            new string('a', 600)
        ];
        foreach (string uri in invalid)
            require(!JimmProtocolParser.Parse(uri).Valid, "JimmCL protocol rejects URI: " + uri.Replace("\n", "\\n"));
        require(JimmProtocolParser.IsSearchPage("browse") && JimmProtocolParser.IsSearchPage("plugin") &&
                !JimmProtocolParser.IsSearchPage("settings"), "JimmCL protocol search whitelist is limited to resource search pages");

        if (!OperatingSystem.IsWindows()) return;
        if (skipRegistration) Console.WriteLine("SKIP temporary Windows URL protocol registry integration (--no-registry)");
        else CheckRegistration(require);

        string pipeName = "JimmCL.Protocol.Checks." + Guid.NewGuid().ToString("N");
        using var received = new SemaphoreSlim(0);
        var messages = new List<string>();
        using (var channel = new JimmProtocolChannel(pipeName, message => { lock (messages) messages.Add(message); received.Release(); return true; }))
        {
            channel.Start();
            require(channel.Send("JimmCL://more", 3000) && received.Wait(3000) && messages.SequenceEqual(["JimmCL://more"]),
                "JimmCL protocol pipe delivers a URI and waits for acceptance");
            require(channel.Send("JimmCL://open/", 3000) && received.Wait(3000) && messages.Count == 2 && messages[1] == "JimmCL://open/",
                "JimmCL protocol pipe accepts a second message after the first one");
            require(!channel.Send(new string('x', JimmProtocolChannel.MaxMessageBytes + 1), 300),
                "JimmCL protocol pipe rejects oversized messages before sending");
        }
        using var missing = new JimmProtocolChannel("JimmCL.Protocol.Checks.Missing." + Guid.NewGuid().ToString("N"));
        var watch = Stopwatch.StartNew();
        require(!missing.Send("JimmCL://more", 250) && watch.ElapsedMilliseconds < 2500,
            "JimmCL protocol forwarding fails quietly and quickly when no launcher is listening");

        using var rejected = new JimmProtocolChannel("JimmCL.Protocol.Reject." + Guid.NewGuid().ToString("N"), _ => false);
        rejected.Start();
        require(!rejected.Send("JimmCL://home", 3000), "protocol sender sees a rejected request instead of false success");

        // A server that connects but never acknowledges must not hang the second
        // process. Async pipe handles are required for cancellation on Windows.
        string stalledName = "JimmCL.Protocol.Stalled." + Guid.NewGuid().ToString("N");
        using var stallDone = new CancellationTokenSource();
        using var stalled = new NamedPipeServerStream(stalledName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var connected = stalled.WaitForConnectionAsync(stallDone.Token);
        using var stalledSender = new JimmProtocolChannel(stalledName);
        watch.Restart();
        require(!stalledSender.Send("JimmCL://home", 300) && watch.ElapsedMilliseconds < 2500,
            "protocol forwarding deadline covers a connected server with no acknowledgement");
        stallDone.Cancel();
        try { connected.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
    }

    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
    }

    /// <summary>Exercise startup, UI dispatch and the search field without a registered browser protocol.</summary>
    private static void CheckRegistration(Action<bool, string> require)
    {
        string testKey = @"Software\Classes\JimmCL.ProtocolChecks." + Guid.NewGuid().ToString("N");
        string exe = @"C:\Program Files\JimmCL Protocol Test\JimmCL.exe";
        try
        {
            require(JimmProtocolRegistration.EnsureRegistered(exe, testKey), "JimmCL protocol registers under the current user");
            require(JimmProtocolRegistration.RegisteredCommand(testKey) == JimmProtocolRegistration.BuildCommand(exe),
                "JimmCL protocol command quotes the EXE path and forwards %1");
            require(JimmProtocolRegistration.ReadValue(testKey, null, null) == "URL:JimmCL Protocol" &&
                    JimmProtocolRegistration.ReadValue(testKey, null, "URL Protocol") == "",
                "JimmCL protocol declares a URL Protocol handler");
            require(JimmProtocolRegistration.ReadValue(testKey, "DefaultIcon", null) == JimmProtocolRegistration.BuildIcon(exe),
                "JimmCL protocol points its icon at the packaged EXE");
            require(!JimmProtocolRegistration.Unregister(@"C:\Different\JimmCL.exe", testKey) &&
                    JimmProtocolRegistration.RegisteredCommand(testKey) is not null,
                "unregistering a different launcher copy leaves this registration untouched");
            require(JimmProtocolRegistration.Unregister(exe, testKey) &&
                    JimmProtocolRegistration.RegisteredCommand(testKey) is null,
                "JimmCL protocol unregisters only its own registration");
            require(JimmProtocolRegistration.ReadValue(testKey, null, null) is null,
                "JimmCL protocol test key is gone after unregister");
        }
        finally { JimmProtocolRegistration.Unregister(exe, testKey); }
    }

    public static void RunWindow(Action<bool, string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-protocol-window-");
        MainWindow? window = null;
        try
        {
            var config = new DesktopSettings { Root = dir.FullName, Language = "zh-CN", Animations = false,
                RoundedLayout = true, LayoutRadius = 22,
                UpdateMode = 2, ShowStartupLogo = false, UpdateRelease = false, UpdateSnapshot = false, HomeCards = [] };
            foreach (var file in new[] { MainWindow.LauncherConsentFileName, "resources-consent.v1", "friends-beta-notice.v1" })
                File.WriteAllBytes(Path.Combine(dir.FullName, file), [1]);
            var enqueue = typeof(JimmProtocolRuntime).GetMethod("Enqueue", BindingFlags.Static | BindingFlags.NonPublic)!;
            require((bool)enqueue.Invoke(null, ["JimmCL://setting"])!, "cold start accepts a settings link before the window exists");
            window = new MainWindow(dir.FullName, config, new Offline());
            window.PrepareFirstPage();
            window.Show();
            var fieldAccepted = typeof(MainWindow).GetField("accepted", Instance)!;
            var fieldCurrent = typeof(MainWindow).GetField("current", Instance)!;
            void Pump(int ms = 20)
            {
                var until = Stopwatch.StartNew();
                do
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(4);
                } while (until.ElapsedMilliseconds < ms);
            }
            void Wait(Func<bool> condition, string name)
            {
                var until = Stopwatch.StartNew();
                while (!condition() && until.ElapsedMilliseconds < 4000) Pump(8);
                require(condition(), name);
            }
            Wait(() => fieldAccepted.GetValue(window) is true, "JimmCL protocol headless window accepts its terms");
            string Current() => (string)fieldCurrent.GetValue(window)!;
            bool Visible(string name) => window.GetVisualDescendants().OfType<Control>().Any(c => c.IsEffectivelyVisible && c.Name == name);
            Wait(() => Current() == "settings" && Visible("TextArgumentTitle"), "cold start opens the launch settings page");
            void Go(string route, string id)
            {
                var navigation = window.ApplyProtocolAsync(JimmProtocolParser.Parse("JimmCL://" + route));
                Wait(() => navigation.IsCompleted && Current() == id && window.CanApplyProtocol, "real navigation to " + route);
                navigation.GetAwaiter().GetResult();
            }

            _ = window.ApplyProtocolAsync(JimmProtocolParser.Parse("JimmCL://open"));
            Pump(80);
            require(Current() == "settings", "JimmCL://open only activates the existing page");
            Go("setting/personalization", "appearance");
            Go("network", "friends");
            Wait(() => Visible("CurrentNetworkName") || window.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.IsEffectivelyVisible && t.Text == "你想怎么开始？"), "the real network page is visible");
            typeof(MainWindow).GetMethod("FloatFriends", Instance)!.Invoke(window, null);
            Wait(() => window.FriendsWindow?.IsVisible == true && Current() != "friends", "detach the network page");
            var floating = window.FriendsWindow!;
            WindowChromeChecks.CheckRadius(floating,22,require,"detached network");
            Go("setting", "settings");
            floating.WindowState = WindowState.Minimized;
            Go("network", "settings");
            require(window.FriendsWindow == floating && floating.WindowState != WindowState.Minimized,
                "a network link restores the detached window without replacing the main page");
            floating.Close();
            Go("network/servers", "servers");
            Go("social/multiplayer", "rooms");
            Go("setting/network", "link-settings");
            Go("more", "about");
            Go("more/help", "help");
            Go("more", "about");
            Go("more/about", "about");
            Go("me", "profile");
            require(Visible("MyProfilePage"), "profile link opens a full page");
            Go("play", "home");
            Go("wardrobe/capes", "home");
            Wait(() => Visible("WardrobeCapeHeader"), "the capes link opens the cape tab");
            Go("wardrobe/skins", "home");
            Wait(() => Visible("WardrobeSkins") && !Visible("WardrobeCapeHeader"), "the skins link switches wardrobe tabs");
            window.Back();
            Wait(() => !Visible("WardrobeRoot") && Current() == "home", "wardrobe tab links share a single history entry");
            Go("download/modpacks?q=sky+block", "pack");
            Wait(() => window.GetVisualDescendants().OfType<TextBox>().Any(b => b.IsEffectivelyVisible && b.Text == "sky block"),
                "English resource aliases fill the real query field");
            Go("setting", "settings");
            Go("download/modpacks?q=another", "pack");
            Wait(() => window.GetVisualDescendants().OfType<TextBox>().Any(b => b.IsEffectivelyVisible && b.Text == "another"),
                "a second URI replaces the cached page query");

            _ = window.ApplyProtocolAsync(JimmProtocolParser.Parse("JimmCL://setup/language"));
            Wait(() => (string)fieldCurrent.GetValue(window)! == "language",
                "JimmCL protocol navigates a real window to setup/language");
            Wait(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "界面语言"),
                "JimmCL protocol navigated page is visible in the window");

            _ = window.ApplyProtocolAsync(JimmProtocolParser.Parse("jimmcl://setup?command=calc"));
            Pump(40);
            require((string)fieldCurrent.GetValue(window)! == "language",
                "invalid protocol request leaves the visible page unchanged");

            var overlays = (Grid)typeof(MainWindow).GetField("OverlayHost", Instance)!.GetValue(window)!;
            var modal = new Border();
            overlays.Children.Add(modal);
            require(!window.CanApplyProtocol, "an open modal defers URI navigation");
            require((bool)enqueue.Invoke(null, ["JimmCL://setup"])!, "URI queue accepts a deferred navigation request");
            Task delivery = JimmProtocolRuntime.FlushPendingAsync(window);
            Pump(120);
            require(!delivery.IsCompleted && (string)fieldCurrent.GetValue(window)! == "language",
                "queued URI does not navigate through an open dialog");
            overlays.Children.Remove(modal);
            Wait(() => delivery.IsCompleted && (string)fieldCurrent.GetValue(window)! == "settings",
                "queued URI is delivered automatically after the dialog closes");
            delivery.GetAwaiter().GetResult();

            var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", Instance)!.GetValue(window)!;
            var queries = new List<Query>();
            var pages = new ResourcePages(ctx,
                (query, _, ct) => { queries.Add(query); return new TaskCompletionSource<HitPage>().Task.WaitAsync(ct); },
                (_, _) => Task.FromResult(new List<ResourceFile>()));
            require(pages.SearchOnNextOpen("pack", "sky block"), "JimmCL protocol query accepts a resource search page");
            require(!pages.SearchOnNextOpen("about", "sky block"), "JimmCL protocol query rejects a non-search page");
            var view = pages.PacksPage();
            _ = window.SwitchPage(view, false, () => { });
            Wait(() => queries.Count == 1, "JimmCL protocol pending search starts the catalog query");
            require(queries[0].Kind == Kind.Modpack && queries[0].Text == "sky block",
                "JimmCL protocol pending search fills the catalog query text: " + queries[0].Text);

            // Keep IPC queues bounded even while a modal prevents delivery.
            for (int i = 0; i < 32; i++)
                require((bool)enqueue.Invoke(null, ["JimmCL://home"])!, "protocol pending queue accepts bounded request " + i);
            require(!(bool)enqueue.Invoke(null, ["JimmCL://home"])!, "protocol pending queue rejects excess requests");
        }
        finally
        {
            window?.Close();
            JimmProtocolRuntime.StopHosting();
            try { dir.Delete(true); } catch { }
        }
    }
}
