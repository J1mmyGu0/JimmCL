using System.Diagnostics;
using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Maintenance;
using JimmCL.Desktop.Updates;

internal static class OnlineEditionChecks
{
    internal static void CheckChannels(Action<bool,string> check)
    {
        check((typeof(Accounts).GetMethod("SignInServiceAsync") == null) == LaunchPolicy.OnlineOnly,
            "unexpected third-party sign-in availability");
        foreach (var parse in new Func<string,string,UpdateReleaseInfo?>[]
                 { UpdateReleaseParser.ParseLatest, UpdateReleaseParser.ParseGitCodeLatest })
        {
            foreach (string tag in new[] { "v2.0.0r", "v2.0.1r", "v9.0.0r" })
            foreach (string pre in new[] { "false", "true" })
                check(parse($$"""{"tag_name":"{{tag}}","prerelease":{{pre}}}""", "2.0.0") == null,
                    $"ordinary launcher detected {tag}");
            const string next = """{"tag_name":"v2.0.1"}""";
            check(parse(next,"2.0.0r") == null, "online edition detected a standard upgrade");
            check(parse(next,"2.0.0")?.Tag == "v2.0.1", "standard upgrade was lost");
        }
        if (!LaunchPolicy.OnlineOnly) CheckUnixUpdateLayout(check);
    }

    private static void CheckUnixUpdateLayout(Action<bool,string> check)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-update-");
        try
        {
            string prefix = OperatingSystem.IsMacOS() ? "JimmCL.app/Contents/MacOS/" : "";
            string folder = root.CreateSubdirectory("Installed App/" + prefix).FullName;
            if (OperatingSystem.IsMacOS()) File.WriteAllText(Path.Combine(folder, "..", "Info.plist"), "plist");
            string launcher = Path.Combine(folder, "JimmCL");
            string native = launcher + ".native";
            void RejectIncomplete()
            {
                try { UpdateInstaller.UnixTargetPath(native); }
                catch (IOException) { return; }
                check(false, "accepted an incomplete or linked lite launcher");
            }
            File.WriteAllText(launcher, "entry");
            File.WriteAllText(launcher + ".dll", "assembly");
            check(UpdateInstaller.UnixTargetPath(launcher) == launcher, "changed the self-contained update target");
            File.WriteAllText(native, "apphost");
            RejectIncomplete();
            File.WriteAllText(launcher + ".portable.json", "{}");
            check(UpdateInstaller.UnixTargetPath(native) == launcher, "lite update targeted the private apphost");
            check(UpdateInstaller.UnixTargetPath(native + ".test") == native + ".test", "redirected an unrelated host");
            if (OperatingSystem.IsWindows()) return;

            foreach (bool lite in new[] { true, false })
            {
                string archive = Path.Combine(root.FullName, $"{lite}.zip");
                using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                {
                    void Add(string name)
                    {
                        var entry = zip.CreateEntry(name);
                        entry.ExternalAttributes = 0x1A4 << 16; // 0644, exercise mode restoration
                        using var stream = entry.Open();
                        stream.WriteByte(1);
                    }
                    if (OperatingSystem.IsMacOS()) Add("JimmCL.app/Contents/Info.plist");
                    Add(prefix + "JimmCL");
                    Add(prefix + "JimmCL.dll");
                    Add(prefix + "JimmCL.portable.json");
                    if (lite) Add(prefix + "JimmCL.native");
                }
                var payload = UpdateInstaller.ExtractAsync(archive, archive + ".out", launcher, default)
                    .GetAwaiter().GetResult();
                string entrypoint = Path.Combine(payload.PayloadRoot, payload.LauncherRelative);
                check(payload.LauncherRelative == (OperatingSystem.IsMacOS() ? "Contents/MacOS/JimmCL" : "JimmCL") &&
                    File.GetUnixFileMode(entrypoint).HasFlag(UnixFileMode.UserExecute) &&
                    (!lite || File.GetUnixFileMode(entrypoint + ".native").HasFlag(UnixFileMode.UserExecute)),
                    "wrong Unix launcher path or missing executable bit after update");
            }
            File.Delete(launcher);
            File.CreateSymbolicLink(launcher, native);
            RejectIncomplete();
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            throw new HttpRequestException("Unexpected HTTP request");
        }
    }

    internal static void Run(Action<bool,string> check)
    {
        check(UpdateReleaseParser.CurrentVersion() == "2.0.006r", "wrong online version");
        var folder = Directory.CreateTempSubdirectory("jimmcl-online-");
        var root = folder.FullName;
        MainWindow? window = null;
        void Blocked(Action action, string reason)
        {
            try { action(); }
            catch (InvalidOperationException) { check(true, reason); return; }
            check(false, reason);
        }
        try
        {
            var settings = new DesktopSettings
            {
                Root = root, Language = "zh-CN", Animations = false, PreferMicrosoft = false,
                OfflineName = "OldPlayer", OfflineNames = ["OldPlayer"], UpdateMode = 2,
                PreferProvider = true, LastProvider = ExternalLogin.LittleSkin
            };
            File.WriteAllText(Path.Combine(root, MainWindow.LauncherConsentFileName), "1");
            window = new MainWindow(root, settings, new OfflineHandler());
            var http = new OfflineHandler();
            using var context = new DesktopContext(window,root,settings,http);
            var accounts = context.Accounts;
            var help = HelpCatalog.Load(context);
            if (help.BundledArchiveAvailable)
                check(help.BuiltInCount > 20 && !help.Items.Any(item => item.BuiltIn &&
                    item.RelativePath.Replace('\\','/') is "启动器/LittleSkin 外置登录使用教程.json" or "启动器/指定登录方式.json"),
                    "unsupported sign-in tutorials were offered");
            check(accounts.Current.Type == "signed-out", "stale offline profile was selected");
            Blocked(() => accounts.UseOffline("Player"), "offline profile creation");
            Blocked(() => accounts.SelectMode(false), "offline selection");
            Blocked(() => context.GetAccountAsync(default).GetAwaiter().GetResult(), "silent fallback");
            check(settings.PreferMicrosoft == false && settings.OfflineName == "OldPlayer" &&
                settings.OfflineNames.SequenceEqual(["OldPlayer"]), "changed saved offline preferences");
            settings.Microsoft = true;
            settings.ProfileIssuer = Accounts.Client;
            settings.ProfileName = "Cached";
            check(accounts.Current.Type == "msa", "saved online profile ignored");
            Blocked(() => context.GetAccountAsync(default).GetAwaiter().GetResult(), "missing login credential");
            accounts.SwitchMicrosoftAsync().GetAwaiter().GetResult();
            check(settings.PreferMicrosoft == false && accounts.Current.Type == "signed-out",
                "switching an account changed the standard edition's preference");

            var msa = new GameAccount("Player",Guid.NewGuid().ToString("N"),"fixture");
            var provider = msa with { Type = "mojang", AuthServer = "https://provider.invalid/" };
            LaunchPolicy.RequireOnline(msa);
            foreach (var invalid in new[] { msa with { AccessToken = "" }, msa with { AccessToken = "0" },
                         msa with { Type = "legacy" }, msa with { Type = "signed-out" }, msa with { Uuid = "" },
                         provider, provider with { AuthServer = null }, provider with { Type = "msa" } })
                Blocked(() => LaunchPolicy.RequireOnline(invalid), "invalid session reached launch");

            // A local-only game fixture reaches the shared Login step without Java or network I/O.
            var version = Directory.CreateDirectory(Path.Combine(root,"versions","Fixture"));
            File.WriteAllText(Path.Combine(version.FullName,"Fixture.json"),
                """{"id":"Fixture","type":"release","libraries":[]}""");
            var engine = new GameEngine(root);
            var opts = new GameOptions("unused-java", 1024, true, "", "");
            var legacy = msa with { Type = "legacy", AccessToken = "" };
            var progress = new Progress<string>();
            var requested = false;
            Blocked(() => engine.LaunchAsync("Fixture",legacy,opts,progress,default).GetAwaiter().GetResult(), "direct launch");
            Blocked(() => engine.LaunchAsync("Fixture",provider,opts,progress,default).GetAwaiter().GetResult(), "provider launch");
            Blocked(() => engine.LaunchAsync("Fixture",opts,_ => { requested = true; return Task.FromResult(legacy); },
                progress,new LaunchRun(),default).GetAwaiter().GetResult(), "resolved launch");
            check(requested && !Directory.Exists(Path.Combine(root,"bin")), "did not stop during login");

            var updates = new UpdateService(context);
            foreach (int source in new[] { 0,1,2 })
            foreach (int mode in new[] { 0,1 })
            {
                settings.UpdateSource = source;
                settings.UpdateMode = mode;
                updates.CheckOnStartupAsync(default).GetAwaiter().GetResult();
                check(http.Calls == 0 && settings.UpdateSource == source && settings.UpdateMode == mode,
                    "checked the stable feed or changed standard settings");
            }
            updates.OnExit();
            check(!UpdateInstaller.VerifyStaged(new(),out _) && !UpdateInstaller.LaunchInstaller(new(),out _),
                "enabled update installation");
            var sentinel = folder.CreateSubdirectory("Updates");
            UpdateInstaller.TryDeleteDirectory(sentinel.FullName);
            check(Directory.Exists(sentinel.FullName), "changed a standard edition update directory");
            settings.UpdateMode = 2;

            window.Show();
            IEnumerable<T> Visible<T>() where T:Control =>
                window.GetVisualDescendants().OfType<T>().Where(x => x.IsEffectivelyVisible);
            void Wait(Func<bool> done, string message)
            {
                var timer = Stopwatch.StartNew();
                while (!done() && timer.Elapsed < TimeSpan.FromSeconds(5))
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(5);
                }
                check(done(),message);
            }
            Wait(() => Visible<Button>().Any(b => b.Name == "BtnLogin"), "Microsoft sign-in missing");
            check(!Visible<ComboBox>().Any(b => b.Name == "ComboName") &&
                !Visible<Button>().Any(b => b.Name is "ExternalLoginTab" or "ProviderSubmit" or "CompactProvider") &&
                !Visible<TextBlock>().Any(t => t.Text is "离线" or "外置登录" or "第三方登录"),
                "unexpected sign-in option on the home page");
            window.OpenPage("accounts");
            Wait(() => Visible<TextBlock>().Any(b => b.Text == "Microsoft · Minecraft"), "Microsoft card missing");
            check(!Visible<TextBox>().Any() && !Visible<TextBlock>().Any(t =>
                t.Text is "离线账号" or "外置登录" or "Yggdrasil API"), "alternative sign-in card present");
            window.OpenPage("updates");
            Wait(() => Visible<Control>().Any(c => c.Name == "OnlineOnlyUpdateNotice"), "independent channel notice");
            check(!Visible<ComboBox>().Any(), "enabled shared update settings");
        }
        finally
        {
            window?.Close();
            Dispatcher.UIThread.RunJobs();
            folder.Delete(true);
        }
    }
}
