using System.Diagnostics;
using System.Reflection;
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

    public static void Run(Action<bool, string> require)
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
        Valid("jimmcl://more/about/", false, "about", null);
        Valid("jimmcl://settings/language", false, "language", null);
        Valid("jimmcl://download/resourcepack?q=faithful", false, "resourcepack", "faithful");
        Valid("jimmcl://download?q=jei", false, "browse", "jei");
        Valid("jimmcl://browse?q=Fabric%20Loader", false, "browse", "Fabric Loader");
        Valid("jimmcl://pack?q=sky+block", false, "pack", "sky block");
        Valid("jimmcl://browse?q=%E6%A8%A1%E7%BB%84", false, "browse", "模组");

        string[] invalid =
        [
            "", " ", "JimmCL:download", "https://example.com/", "file:///C:/Windows/System32/cmd.exe",
            "JimmCL:///download", "JimmCL://download:80", "JimmCL://user@download", "JimmCL://download/unknown",
            "JimmCL://download//", "JimmCL://download?q=", "JimmCL://download?q=   ", "JimmCL://download?q=a&q=b",
            "JimmCL://download?q=x&y=1", "JimmCL://download?other=x", "JimmCL://download?q=" + new string('a', 81),
            "JimmCL://download?q=x#fragment", "JimmCL://more#fragment", "JimmCL://more?q=x", "JimmCL://open?x=1",
            "JimmCL://download/install?q=x", "jimmcl://download\n", " jimmcl://download", "jimmcl://download ",
            new string('a', 600)
        ];
        foreach (string uri in invalid)
            require(!JimmProtocolParser.Parse(uri).Valid, "JimmCL protocol rejects URI: " + uri.Replace("\n", "\\n"));
        require(JimmProtocolParser.IsSearchPage("browse") && JimmProtocolParser.IsSearchPage("plugin") &&
                !JimmProtocolParser.IsSearchPage("settings"), "JimmCL protocol search whitelist is limited to resource search pages");

        if (!OperatingSystem.IsWindows()) return;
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

        string pipeName = "JimmCL.Protocol.Checks." + Guid.NewGuid().ToString("N");
        using var received = new SemaphoreSlim(0);
        var messages = new List<string>();
        using (var channel = new JimmProtocolChannel(pipeName, message => { lock (messages) messages.Add(message); received.Release(); }))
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
    }

    /// <summary>Headless window check: real Allow-list to page change and real pending search state.</summary>
    public static void RunWindow(Action<bool, string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-protocol-window-");
        MainWindow? window = null;
        try
        {
            LocalState.Save(dir.FullName, new DesktopSettings { Root = dir.FullName, Language = "zh-CN", Animations = false, UpdateMode = 2 });
            File.WriteAllBytes(Path.Combine(dir.FullName, "launcher-consent.v1"), [1]);
            window = new MainWindow(dir.FullName);
            window.Show();
            var fieldAccepted = typeof(MainWindow).GetField("accepted", Instance)!;
            var fieldCurrent = typeof(MainWindow).GetField("current", Instance)!;
            var fieldResources = typeof(MainWindow).GetField("resources", Instance)!;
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

            _ = window.ApplyProtocolAsync(JimmProtocolParser.Parse("JimmCL://open"));
            Pump(80);
            require((string)fieldCurrent.GetValue(window)! == "home", "JimmCL://open only activates the existing page");

            _ = window.ApplyProtocolAsync(JimmProtocolParser.Parse("JimmCL://setup/language"));
            Wait(() => (string)fieldCurrent.GetValue(window)! == "language",
                "JimmCL protocol navigates a real window to setup/language");
            Wait(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "界面语言"),
                "JimmCL protocol navigated page is visible in the window");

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
        }
        finally
        {
            window?.Close();
            try { dir.Delete(true); } catch { }
        }
    }
}
