using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Social;

internal static class SocialConnectionChecks
{
    internal static void Run(Action<bool,string> require)
    {
        foreach (string language in new[] { "zh-CN","zh-TW","en-US" }) CheckConfirmation(language,require);
        // Real system keychains are deliberately not exercised by a headless run.
        if (OperatingSystem.IsWindows()) CheckReconnect(require);
    }

    static DesktopSettings Settings(string folder,string language) => new()
    {
        Root = folder, Language = language, Animations = false, ShowStartupLogo = false, UpdateMode = 2, HomeCards = []
    };
    static DesktopContext Context(MainWindow window) => (DesktopContext)typeof(MainWindow)
        .GetField("ctx",BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    static void Pump(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
    static void Wait(MainWindow window,Func<bool> ready,Action<bool,string> require,string message)
    {
        var clock = Stopwatch.StartNew();
        while (!ready() && clock.ElapsedMilliseconds < 5000) { Pump(window); Thread.Sleep(5); }
        require(ready(),message);
    }

    static void CheckConfirmation(string language,Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-join-confirm-");
        File.WriteAllBytes(Path.Combine(root.FullName,MainWindow.LauncherConsentFileName),[1]);
        var window = new MainWindow(root.FullName,Settings(root.FullName,language));
        try
        {
            window.Show();
            var context = Context(window);
            var messages = Enum.GetValues<RadminLinkProblem>().Select(reason => RadminConnectionText.Message(context,reason)).ToArray();
            require(messages.Distinct().Count() == messages.Length && messages.All(text => text.Length > 30 && text.Contains("Radmin LAN")),
                "five actionable, distinct local connection reasons: " + language);
            require(messages[0].Contains(language == "en-US" ? "Set up" : language == "zh-CN" ? "设置连接" : "設定連線") &&
                messages[2].Contains(language == "en-US" ? "Retry connection" : language == "zh-CN" ? "重试连接" : "重試連線"),
                "connection remedies use localized button names: " + language);
            var first = new GameEngine.InstalledVersion("First instance","1.21.4","Fabric","release",true,null);
            var second = first with { Id = "Second instance" };
            GameEngine.InstalledVersion[] entries = [first,second,first with { Id = "Wrong loader", Loader = "Forge" },
                first with { Id = "Wrong version", Minecraft = "1.21.3" },first with { Id = "Broken", Error = "fixture" }];
            var pending = window.ConfirmFriendVersionAsync("Fabric 1.21.4",entries,"unrelated",CancellationToken.None);
            RadioButton[] Options() => window.GetVisualDescendants().OfType<RadioButton>()
                .Where(item => item.Name == "FriendJoinVersion").ToArray();
            string launch = language == "en-US" ? "Launch and join" : language == "zh-CN" ? "启动并加入" : "啟動並加入";
            Button Confirm() => window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content,launch));
            Button Cancel() => window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content,language == "en-US" ? "Cancel" : "取消") && button.IsEffectivelyVisible);
            Wait(window,() => Options().Length == 2,require,"show only valid matching game and loader instances");
            require(!pending.IsCompleted && !Confirm().IsEnabled && Options().All(option => option.IsChecked != true),
                "ambiguous instances wait for a deliberate selection");
            require(window.GetVisualDescendants().OfType<SelectableTextBlock>().Any(text => text.Text?.Contains("Fabric 1.21.4") == true),
                "confirmation shows the host's game and loader");
            Options()[1].IsChecked = true;
            require(Confirm().IsEnabled,"selecting an instance enables launch confirmation");
            Confirm().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(window,() => pending.IsCompleted,require,"confirm chosen local instance");
            require(pending.GetAwaiter().GetResult() == second,"join returns the explicitly selected instance");

            pending = window.ConfirmFriendVersionAsync("Fabric 1.21.4",entries,first.Id,CancellationToken.None);
            Wait(window,() => Options().Length == 2,require,"show confirmation for the selected matching instance");
            require(Options()[0].IsChecked == true && !pending.IsCompleted,"selected instance is suggested but never auto-launched");
            Cancel().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(window,() => pending.IsCompleted,require,"cancel join confirmation");
            require(pending.GetAwaiter().GetResult() == null,"cancel performs no launch");

            var single = window.ConfirmFriendVersionAsync("Fabric 1.21.4",[first],"",CancellationToken.None);
            Wait(window,() => Options().Length == 1,require,"unique matching instance still requires confirmation");
            require(Confirm().IsEnabled && !single.IsCompleted,"one compatible instance also waits for the user");
            Cancel().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(window,() => single.IsCompleted,require,"cancel single instance");
            var missing = window.ConfirmFriendVersionAsync("Fabric 1.20.1",entries,"",CancellationToken.None);
            require(missing.IsFaulted && missing.Exception?.GetBaseException() is InvalidOperationException error &&
                error.Message.Contains("Fabric 1.20.1") && Options().Length == 0,"missing version reports the exact required version without starting a dialog");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            require(window.ConfirmFriendVersionAsync("Fabric 1.21.4",entries,"",cancelled.Token).IsCanceled,
                "cancelled operation never opens a join dialog");
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(); root.Delete(true); }
    }

    static void CheckReconnect(Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-connection-retry-");
        var window = new MainWindow(root.FullName,Settings(root.FullName,"en-US"));
        var previousPlatform = RadminPlatform.TestPlatform;
        var previousFactory = SocialService.TestLinkFactory;
        var previousPortraits = FriendPortraits.TestLookup;
        var links = new List<FixtureLink>();
        var identities = new List<(string Pin,Guid Network)>();
        try
        {
            RadminPlatform.TestPlatform = new(OSPlatform.Windows,Architecture.X64);
            FriendPortraits.TestLookup = (_,_) => Task.FromResult("");
            SocialService.TestLinkFactory = (pin,network) =>
            {
                identities.Add((pin,network));
                var next = new FixtureLink();
                links.Add(next);
                return next;
            };
            var service = window.Friends;
            require(service.ConnectionState == FriendConnectionState.Disabled && !service.Reconnect(),"retry does not create a new identity before setup");
            var peer = new FriendCode(new string('A',64),"RetryPeer",1,"26.1.2.2");
            RadminFriendLink retired;
            using (var store = SocialStorage.OpenAsync(Context(window)).GetAwaiter().GetResult())
            {
                store.Save(new SocialProfile("Local",0,false,[new Contact(peer)])
                { Network = new(Guid.NewGuid(),"Retry group",DirectTransport.Fingerprint(store.Identity)) });
                retired = new RadminFriendLink(Context(window),store.Identity,Guid.NewGuid());
            }
            retired.Dispose();
            // Simulate a delayed adapter result after shutdown. The identity is
            // already disposed, so the old implementation fails before binding
            // any real socket; the fixed link must return without touching it.
            Exception? lateBindError = null;
            try { typeof(RadminFriendLink).GetMethod("Bind",BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(retired,[IPAddress.Loopback]); }
            catch (TargetInvocationException error) { lateBindError = error.InnerException; }
            require(lateBindError == null && !retired.Online && retired.Address == null,
                "retired transport ignores delayed bind without accessing identity or opening a listener");
            var states = new List<FriendConnectionState>();
            service.Changed += () => states.Add(service.ConnectionState);
            var open = service.OpenAsync("",0,false,true);
            Wait(window,() => open.IsCompleted,require,"restore saved connection fixture");
            open.GetAwaiter().GetResult();
            require(states.Contains(FriendConnectionState.Loading) && service.ConnectionState == FriendConnectionState.Connecting &&
                !service.Reconnect() && links.Count == 1,"loading and pending connection states prevent duplicate links");
            var first = links[0];
            first.SetStatus(true,"");
            first.Peer(peer.Pin,true);
            first.Presence(peer.Pin);
            Pump(window);
            require(service.ConnectionState == FriendConnectionState.Ready && service.Chats[peer.Pin].Online,
                "adapter and member readiness become visible");
            var chat = service.Chats[peer.Pin];
            chat.Draft = "unsent draft";
            chat.Lines.Add(new(Guid.NewGuid(),"local history",DateTime.Now,Receipt.Delivered));
            chat.Joining = chat.GameInvite = chat.RemoteWorld = Guid.NewGuid();
            var oldConnection = chat.ConnectionId;
            first.SetStatus(false,"Fixture adapter disconnected. Retry connection.");
            Pump(window);
            require(service.ConnectionState == FriendConnectionState.Disconnected && service.Problem.Contains("disconnected") &&
                !chat.Online && chat.Joining == Guid.Empty && chat.GameInvite == Guid.Empty && chat.RemoteWorld == Guid.Empty,
                "disconnect shows a reason and invalidates stale invitations and worlds");
            var profile = service.Profile;
            var view = (Control)typeof(MainWindow).GetMethod("FriendList",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window,null)!;
            ((Action)typeof(MainWindow).GetField("refreshFriends",BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!)();
            var retry = view.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "RetrySocial");
            require(retry.IsVisible && retry.IsEnabled && view.GetLogicalDescendants().OfType<TextBlock>().Any(text => text.Text == service.Problem),
                "offline card exposes the connection reason and retry action together");
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            require(links.Count == 2 && first.Disposed && service.ConnectionState == FriendConnectionState.Connecting,
                "retry button replaces only the failed link");
            require(ReferenceEquals(profile,service.Profile) && identities.Distinct().Count() == 1 &&
                ReferenceEquals(chat,service.Chats[peer.Pin]) && chat.Draft == "unsent draft" && chat.Lines.Single().Text == "local history",
                "retry preserves identity, group membership, chat history and draft");
            require(!service.Reconnect() && links.Count == 2,"repeat retry while connecting cannot create duplicate transports");
            first.SetStatus(true,"");
            first.Peer(peer.Pin,true);
            first.Presence(peer.Pin);
            Pump(window);
            require(!chat.Online && service.ConnectionState == FriendConnectionState.Connecting,"retired transport callbacks cannot revive a disconnected member");
            links[1].SetStatus(true,"");
            links[1].Peer(peer.Pin,true);
            links[1].Presence(peer.Pin);
            Pump(window);
            require(service.ConnectionState == FriendConnectionState.Ready && chat.Online && chat.ConnectionId != oldConnection,
                "successful retry establishes a new member session");
            require(!service.Reconnect() && links.Count == 2,"ready connection is not needlessly restarted");
            service.Pause();
            require(service.ConnectionState == FriendConnectionState.Paused && links[1].Disposed,"pause remains explicit and disposes the active transport");
            require(service.Reconnect() && links.Count == 3 && identities.Distinct().Count() == 1,"resume reuses the same saved network identity");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            SocialService.TestLinkFactory = previousFactory;
            RadminPlatform.TestPlatform = previousPlatform;
            FriendPortraits.TestLookup = previousPortraits;
            root.Delete(true);
        }
    }

    sealed class FixtureLink : IFriendLink
    {
        public bool Online { get; private set; }
        public IPAddress? Address => Online ? IPAddress.Parse("26.1.2.1") : null;
        public string Problem { get; private set; } = "";
        internal bool Disposed { get; private set; }
        public event Action? AvailabilityChanged;
        public event Action<string,bool>? ConnectionChanged;
        public event Action<string,string>? Received;
        public void Start() { }
        public void SetPeers(IEnumerable<FriendCode> contacts) { }
        public bool TrySend(string pin,string data) => Online;
        public void SetEnrollment(Func<string,string,FriendCode,Task<bool>> accept) { }
        public Task<bool> EnrollAsync(FriendCode peer,string action,FriendCode own,CancellationToken token) => Task.FromResult(false);
        internal void SetStatus(bool online,string message) { Online = online; Problem = message; AvailabilityChanged?.Invoke(); }
        internal void Peer(string pin,bool online) => ConnectionChanged?.Invoke(pin,online);
        internal void Presence(string pin) => Received?.Invoke(pin,System.Text.Json.JsonSerializer.Serialize(
            new { Kind = "presence", Id = Guid.Empty, Text = "" }));
        public void Dispose() { Disposed = true; SetStatus(false,""); }
    }
}
