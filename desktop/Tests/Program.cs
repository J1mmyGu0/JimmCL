using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal static class LayoutTests
{
    private static int checks;
    [STAThread]
    public static void Main(string[] args)
    {
        bool skipRegistration = args.Contains("--no-registry");
        if (skipRegistration) args = args.Where(a => a != "--no-registry").ToArray();
        if (args is ["--crash-fixture"])
        {
            Console.Error.WriteLine("PRIVATE_FIXTURE");
            Console.Error.WriteLine("Caused by: java.lang.OutOfMemoryError: Java heap space");
            Environment.ExitCode = 23;
            return;
        }
        if (args is ["--playtime-test-process"]) { Console.ReadLine(); return; }
        Environment.SetEnvironmentVariable("PCL_MS_CLIENT_ID","test-client",EnvironmentVariableTarget.Process);
        Require(Accounts.Client == "6c7a72a2-eb07-4179-b567-bff878c9a4cb",
            "a legacy override changed the JimmCL registration");
        Environment.SetEnvironmentVariable("JIMMCL_CURSEFORGE_API_KEY",null,EnvironmentVariableTarget.Process);
        Environment.SetEnvironmentVariable("JIMMCL_BUILDER_MOD_API_KEY",null,EnvironmentVariableTarget.Process);
        var resources = typeof(DesktopContext).Assembly.GetManifestResourceNames();
        Require(!resources.Contains("JimmCL.CurseForge.zlib") && !resources.Contains("JimmCL.Builder.zlib"),
            "ordinary source builds should not contain distribution keys");
        CatalogChecks.CheckSourceKeys(Require);
        if (args.Contains("--catalog-keys-only"))
        {
            Console.WriteLine($"PASS {checks} offline catalog key assertions");
            return;
        }
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        {
            UseHeadlessDrawing = false, OverlayPopups = true, ShouldRenderOnUIThread = true
        }).SetupWithoutStarting();
        if (args.Contains("--version-repair-only"))
        {
            VersionRepairChecks.Run(Require);
            VersionRepairChecks.RunWindow(Require);
            Console.WriteLine($"PASS {checks} version repair assertions");
            return;
        }
        if (args.Contains("--extra-loaders-only"))
        {
            ExtraLoaderChecks.Run(Require);
            ExtraLoaderChecks.RunWindow(Require);
            Console.WriteLine($"PASS {checks} extra loader assertions");
            return;
        }
        if (args is ["--installer-download-live", ..])
        {
            Environment.ExitCode = Task.Run(() => InstallerPageChecks.Live(args.Skip(1).ToArray())).GetAwaiter().GetResult();
            return;
        }
        if (args.Contains("--online-only"))
        {
            Require(LaunchPolicy.OnlineOnly, "build with -p:JimmCLOnlineOnly=true");
            OnlineEditionChecks.CheckChannels(Require);
            PlatformUpdateChecks.Run(Require);
            ExternalLoginChecks.Run(Require);
            OnlineEditionChecks.Run(Require);
            if (OperatingSystem.IsWindows()) MicrosoftLoginChecks.Run(Require);
            Console.WriteLine($"PASS {checks} online sign-in and channel assertions");
            return;
        }
#if !JIMMCL_ONLINE_ONLY
        if (args.Length == 0 || args.Contains("--login-tabs-only"))
        {
            LoginStripChecks.Run(Require);
            if (args.Length != 0)
            {
                Console.WriteLine($"PASS {checks} login tab assertions");
                return;
            }
        }
#endif
        if (args.Length == 0 || args.Contains("--https-login-only"))
        {
            WebLinkChecks.Run(Require);
            ProviderPortraitChecks.Run(Require);
            ExternalLoginChecks.Run(Require);
            if (args.Length != 0)
            {
                BuilderChecks.Run(Require);
                Console.WriteLine($"PASS {checks} HTTPS and external sign-in assertions");
                return;
            }
        }
        if (args.Contains("--profile-glass-only"))
        {
            ProfileGlassChecks.Run(Require);
            Console.WriteLine($"PASS {checks} profile glass assertions");
            return;
        }
        if (args.Contains("--material-only"))
        {
            MaterialChecks.Run(Require);
            Console.WriteLine($"PASS {checks} material assertions");
            return;
        }
        if (args.Contains("--theme-styles-only"))
        {
            ThemeStyleChecks.Run(Require);
            Console.WriteLine($"PASS {checks} theme style assertions");
            return;
        }
        if (args.Contains("--community-theme-only"))
        {
            CommunityThemeChecks.Run(Require);
            Console.WriteLine($"PASS {checks} community theme assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--simple-home-only"))
        {
            SimpleHomeLayoutChecks.Run(Require);
            if (args.Length != 0)
            {
                Console.WriteLine($"PASS {checks} simple home layout assertions");
                return;
            }
        }
        if (args.Length == 0 || args.Contains("--home-rows-only"))
        {
            HomeRowStabilityChecks.Run(Require);
            if (args.Length != 0)
            {
                Console.WriteLine($"PASS {checks} home row stability assertions");
                return;
            }
        }
        if (args.Contains("--home-drop-only"))
        {
            HomeDragChecks.Run(Require);
            HomeDragChecks.CheckColumns(Require);
            Console.WriteLine($"PASS {checks} home column drag assertions");
            return;
        }
        if (args.Contains("--window-glass-only"))
        {
            WindowGlassChecks.Run(Require);
            Console.WriteLine($"PASS {checks} window glass assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--title-snow-only"))
        {
            TitleSnowChecks.Run(Require);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} snow assertions");
                return;
            }
        }
        if (args.Contains("--layout-only"))
        {
            Inspect(1,false);
            Inspect(1.5,true);
            Console.WriteLine($"PASS {checks} layout assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--saves-only") || args.Contains("--save-data-packs-only"))
        {
            SaveDataPackChecks.Run(Require);
            if (args.Contains("--save-data-packs-only"))
            {
                Console.WriteLine($"PASS {checks} world data pack assertions");
                return;
            }
        }
        if (args.Length == 0 || args.Contains("--saves-only"))
        {
            Inspect(1,false,savesOnly:true);
            Inspect(1.5,true,savesOnly:true);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} save manager assertions");
                return;
            }
        }
        if (args.Length == 0 || args.Contains("--installers-only"))
        {
            InstallerMetaChecks.Run(Require);
            InstallerForgeChecks.Run(Require);
            InstallerPageChecks.Files(Require);
            Inspect(1,false,installersOnly:true);
            Inspect(1.5,true,installersOnly:true);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} installer assertions");
                return;
            }
        }
        if (args.Length == 0 || args.Contains("--pack-only"))
        {
            Inspect(1,false,packOnly:true);
            Inspect(1.5,true,packOnly:true);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} pack install assertions");
                return;
            }
        }
        if (args.Length == 0 || args.Contains("--server-only"))
        {
            ServerSettingsChecks.Run(Require);
            ServerWorldChecks.Run(Require);
            if (args.Length > 0)
            {
                Inspect(1,false,serverOnly:true);
                Inspect(1.5,true,serverOnly:true);
                Console.WriteLine($"PASS {checks} server assertions");
                return;
            }
        }
        if (args.Length == 0 || args.Contains("--crash-only"))
        {
            CrashAnalysisChecks.Run(Require);
            CrashSessionChecks.Run(Require);
            if (args.Length > 0)
            {
                Inspect(1,false,crashOnly:true);
                Inspect(1.5,true,crashOnly:true);
                Console.WriteLine($"PASS {checks} crash diagnostics assertions");
                return;
            }
        }
        if (args.Length == 0 || args.Contains("--catalog-only"))
        {
            ResourceDescriptionChecks.Run(Require);
            OptionalPackChecks.Run(Require);
            CatalogFilterChecks.Run(Require);
            ResourceQuickChecks.Run(Require);
            if (args.Length > 0)
            {
                Inspect(1,false,catalogOnly:true);
                Inspect(1.5,true,catalogOnly:true);
                Console.WriteLine($"PASS {checks} community catalog assertions");
                return;
            }
        }
        if (args.Contains("--horizon-only"))
        {
            Inspect(1,false,horizonOnly:true);
            Inspect(1.5,true,horizonOnly:true);
            Console.WriteLine($"PASS {checks} Horizon assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--glass-buttons-only"))
        {
            GlassButtonChecks.Run(Require);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} glass button assertions");
                return;
            }
        }
        if (args.Contains("--appearance-switches-only"))
        {
            AppearanceSwitchChecks.Run(Require);
            Console.WriteLine($"PASS {checks} independent appearance assertions");
            return;
        }
        if (args.Contains("--palette-appearance-only"))
        {
            PaletteAppearanceChecks.Run(Require);
            Console.WriteLine($"PASS {checks} palette appearance assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--window-exit-only"))
        {
            WindowExitChecks.Run(Require);
            if (args.Length > 0)
            {
                FriendWindowChecks.CheckWindowMotion(Require);
                Console.WriteLine($"PASS {checks} window exit assertions");
                return;
            }
        }
        if (args.Length == 0 || args.Contains("--social-header-only"))
        {
            SocialHeaderChecks.Run(Require);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} dynamic social header assertions");
                return;
            }
        }
        if (args.Contains("--social-appearance-only"))
        {
            SocialAppearanceChecks.Run(Require);
            Console.WriteLine($"PASS {checks} social appearance assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--sidebar-scroll-only"))
        {
            SidebarScrollChecks.Run(Require);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} sidebar scroll assertions");
                return;
            }
        }
        if (args.Contains("--floating-sidebar-only"))
        {
            FloatingSidebarChecks.Run(Require);
            Console.WriteLine($"PASS {checks} floating sidebar assertions");
            return;
        }
        if (args.Contains("--glass-navigation-only"))
        {
            GlassNavigationChecks.Run(Require);
            Console.WriteLine($"PASS {checks} glass navigation assertions");
            return;
        }
        if (args.Contains("--legacy-glass-only"))
        {
            LegacyGlassChecks.Run(Require);
            Console.WriteLine($"PASS {checks} legacy glass assertions");
            return;
        }
        if (args.Contains("--liquid-background-only"))
        {
            LiquidBackdropChecks.Run(Require);
            Console.WriteLine($"PASS {checks} liquid background assertions");
            return;
        }
        if (args.Contains("--theme-presentation-only"))
        {
            ThemePresentationChecks.Run(Require);
            Console.WriteLine($"PASS {checks} theme presentation assertions");
            return;
        }
        if (args.Contains("--profile-page-only") || args.Contains("--profile-menu-only"))
        {
            ProfilePageChecks.Run(Require);
            Console.WriteLine($"PASS {checks} profile navigation and page assertions");
            return;
        }
        if (args.Contains("--statistics-only"))
        {
            PlayStatisticsChecks.Run(Require);
            HomeStatisticsChecks.Run(Require);
            Inspect(1,false,homeOnly:true);
            Inspect(1.5,true,homeOnly:true);
            Console.WriteLine($"PASS {checks} playtime and launch counter assertions");
            return;
        }
        if (args.Contains("--about-menu-only"))
        {
            AboutMenuChecks.Run(Require);
            Console.WriteLine($"PASS {checks} About and menu assertions");
            return;
        }
        if (args.Contains("--builder-only"))
        {
            BuilderChecks.Run(Require);
            Console.WriteLine($"PASS {checks} Builder assertions");
            return;
        }
        if (args.Contains("--layout-options-only"))
        {
            HomeDragChecks.CheckColumns(Require);
            LayoutOptionsChecks.Run(Require);
            Console.WriteLine($"PASS {checks} layout and drag assertions");
            return;
        }
        if (args.Contains("--wardrobe-only"))
        {
            WardrobeChecks.Run(Require);
            Console.WriteLine($"PASS {checks} wardrobe assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--drop-archives-only"))
        {
            DroppedArchiveChecks.Run(Require);
            DroppedArchiveUiChecks.Run(Require);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} dropped archive assertions");
                return;
            }
        }
        if (args.Contains("--drop-skins-only"))
        {
            DropSkinChecks.Run(Require);
            Console.WriteLine($"PASS {checks} drop and skin assertions");
            return;
        }
        if (args.Contains("--sidebar-only"))
        {
            Inspect(1,false,sidebarOnly:true);
            Inspect(1.5,true,sidebarOnly:true);
            Console.WriteLine($"PASS {checks} window and sidebar assertions");
            return;
        }
        if (args.Contains("--launch-transition-only"))
        {
            Inspect(1,false,launchOnly:true);
            Inspect(1.5,true,launchOnly:true);
            Console.WriteLine($"PASS {checks} launch transition assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--startup-log-only"))
        {
            StartupLogChecks.Run(Require);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} opt-in launcher log assertions");
                return;
            }
        }
        if (args.Contains("--startup-busy-only"))
        {
            StartupBusyChecks.Run(Require);
            CheckStartup();
            Console.WriteLine($"PASS {checks} startup and busy-login assertions");
            return;
        }
        if (args.Contains("--compact-launch-only"))
        {
            Inspect(1,false,compactOnly:true);
            Inspect(1.5,true,compactOnly:true);
            Console.WriteLine($"PASS {checks} compact launch assertions");
            return;
        }
        if (args.Contains("--home-window-only"))
        {
            Inspect(1,false);
            Inspect(1.5,true);
            Console.WriteLine($"PASS {checks} home and window assertions");
            return;
        }
        if (args.Length == 0 || args.Contains("--version-sidebar-only"))
        {
            VersionSidebarChecks.Run(Require);
            if (args.Length > 0)
            {
                Console.WriteLine($"PASS {checks} version sidebar assertions");
                return;
            }
        }
        if (args.Contains("--instance-edit-only"))
        {
            InstanceEditChecks.Run(Require);
            Console.WriteLine($"PASS {checks} instance edit assertions");
            return;
        }
        if (args.Contains("--version-flow-only"))
        {
            Inspect(1, false, versionOnly: true);
            Inspect(1.5, true, versionOnly: true);
            Console.WriteLine($"PASS {checks} version sidebar and modify assertions");
            return;
        }
        if (args.Contains("--gallery-only"))
        {
            Inspect(1.0, false, galleryOnly: true);
            Console.WriteLine($"PASS {checks} gallery assertions");
            return;
        }
        if (args.Contains("--gallery-motion"))
        {
            Inspect(1.5, true, galleryOnly: true);
            Console.WriteLine($"PASS {checks} gallery motion assertions");
            return;
        }
        if (args.Contains("--protocol-only"))
        {
            ProtocolChecks.Run(Require, skipRegistration);
            ProtocolChecks.RunWindow(Require);
            Console.WriteLine($"PASS {checks} protocol assertions");
            return;
        }
        if (args.Contains("--social-connection-only"))
        {
            SocialConnectionChecks.Run(Require);
            Console.WriteLine($"PASS {checks} social connection assertions");
            return;
        }
        DropSkinChecks.Run(Require);
        StartupBusyChecks.Run(Require);
        ProtocolChecks.Run(Require, skipRegistration);
        ProtocolChecks.RunWindow(Require);
        SocialConnectionChecks.Run(Require);
        BuilderChecks.Run(Require);
        if (args.Contains("--glass-only") || args.Length == 0)
        {
            ProfileGlassChecks.Run(Require);
            ThemePresentationChecks.Run(Require);
            CommunityThemeChecks.Run(Require);
            LegacyGlassChecks.Run(Require);
            LiquidBackdropChecks.Run(Require);
            WindowGlassChecks.Run(Require);
            GlassNavigationChecks.Run(Require);
            FloatingSidebarChecks.Run(Require);
            SocialAppearanceChecks.Run(Require);
            PaletteAppearanceChecks.Run(Require);
            AppearanceSwitchChecks.Run(Require);
            MaterialChecks.Run(Require);
            ThemeStyleChecks.Run(Require);
            if (args.Contains("--glass-only"))
            {
                Console.WriteLine($"PASS {checks} glass assertions");
                return;
            }
        }
        ReportedIssueChecks.Run(Require);
        if (args.Contains("--reported-issues-only"))
        {
            Console.WriteLine($"PASS {checks} reported issue assertions");
            return;
        }
        WindowChromeChecks.Run(Require);
        if (args.Contains("--window-chrome-only"))
        {
            Console.WriteLine($"PASS {checks} window chrome assertions");
            return;
        }
        OnlineEditionChecks.CheckChannels(Require);
        PlatformUpdateChecks.Run(Require);
        if (args.Contains("--platform-updates-only"))
        {
            Console.WriteLine($"PASS {checks} update channel and platform assertions");
            return;
        }
        NewsCardChecks.Run(Require);
        TriviaChecks.Run(Require);
        CommunityPageChecks.Run(Require);
        HomeDragChecks.Run(Require);
        HomeDragChecks.CheckColumns(Require);
        LayoutOptionsChecks.Run(Require);
        AboutMenuChecks.Run(Require);
        ProfilePageChecks.Run(Require);
        PlayStatisticsChecks.Run(Require);
        HomeStatisticsChecks.Run(Require);
        WardrobeChecks.Run(Require);
        RadminPlatformChecks.Run(Require);
        ModIconChecks.Run(Require);
        if (args.Contains("--mods-only"))
        {
            Inspect(1,false,modsOnly:true);
            Inspect(1.5,true,modsOnly:true);
            Console.WriteLine($"PASS {checks} startup, card, local mod and catalog assertions");
            return;
        }
        if (args.Contains("--cards-only"))
        {
            Console.WriteLine($"PASS {checks} startup, feed and card drag assertions");
            return;
        }
        LegacyFolderChecks.Run(Require);
        LegacyIsolationChecks.Run(Require);
        LegacyServiceChecks.Run(Require);
        LegacyMediaChecks.Run(Require);
        if (args.Contains("--legacy-only"))
        {
            Console.WriteLine($"PASS {checks} upgrade and data location assertions");
            return;
        }
        if (args.Contains("--terracotta-readiness"))
        {
            TerracottaReadinessChecks.Run(Require);
            Console.WriteLine($"PASS {checks} Terracotta readiness assertions");
            return;
        }
        if (OperatingSystem.IsWindows()) MicrosoftLoginChecks.Run(Require);
        if (args.Contains("--microsoft-login"))
        {
            Console.WriteLine($"PASS {checks} Microsoft account assertions");
            return;
        }
        Require(JimmCL.Desktop.Updates.UpdateReleaseParser.CurrentVersion() == "2.0.006" &&
            JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.005","1.3.007") &&
            JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.005","2.0.0") &&
            JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.005","2.0.001") &&
            JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.005","2.0.002") &&
            JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.005","2.0.003") &&
            JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.005","2.0.004") &&
            !JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.004","2.0.005") &&
            !JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.005","2.0.005") &&
            !JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.005","2.0.1") &&
            !JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.0","2.0.0") &&
            JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.0","1.3.007") &&
            JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.0","2.0.0-pre.4") &&
            !JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("2.0.0-pre.4","1.3.007") &&
            !JimmCL.Desktop.Updates.UpdateReleaseParser.IsNewerVersion("1.3.007","2.0.0-pre.4"),
            "stable label, upgrade from WPF, Avalonia and previews, no reinstall or downgrade");
        ProfileFaceChecks.Run(Require);
        FriendInvitationChecks.Run(Require);
        GamePresenceChecks.Run(Require);
        DirectTransportChecks.Run(Require);
        SocialServiceChecks.Run(Require);
        FriendWindowChecks.Run(Require);
        InputFocusChecks.Run(Require);
        if (Environment.GetEnvironmentVariable("JIMMCL_SOCIAL_ONLY") == "1")
        {
            Console.WriteLine($"PASS {checks} social assertions");
            return;
        }
        StartupSettingsChecks.Run(Require);
        ExtraLoaderChecks.Run(Require);
        ExtraLoaderChecks.RunWindow(Require);
        VersionRepairChecks.Run(Require);
        VersionRepairChecks.RunWindow(Require);
        if (args.Contains("--extra-loaders-only")) { Console.WriteLine("Extra loader checks passed."); return; }
        var diagnostic = StartupTrace.Describe(new Exception("outer-private",new IOException("path-private")));
        Require(diagnostic.Contains(nameof(IOException)) && !diagnostic.Contains("private"),"startup log must omit messages");
        var defaults = new DesktopSettings();
        Require(defaults.LaunchWidth == 854 && defaults.LaunchHeight == 480,
            "fresh game window defaults should match WPF 854x480");
        LaunchSettingChecks.Run(Require);
        UnixLaunchChecks.Run(Require);
        DownloadLimitChecks.Run(Require);
        var original = new Uri("https://libraries.minecraft.net/test/file.jar");
        Require(GameEngine.DownloadAddress(original,0,0,true).AbsoluteUri == "https://bmclapi2.bangbang93.com/maven/test/file.jar" &&
            GameEngine.DownloadAddress(original,0,1,true) == original &&
            GameEngine.DownloadAddress(original,1,0,true) == original &&
            GameEngine.DownloadAddress(original,1,1,true) != original &&
            GameEngine.DownloadAddress(original,2,1,true) == original &&
            GameEngine.DownloadAddress(original,0,0,false) == original,"file source preference and verification");
        foreach (var url in new[] {"https://custom.invalid/test","https://libraries.minecraft.net/test?signature=example",
            "https://libraries.minecraft.net:8080/test", "https://libraries.minecraft.net.example.org/test"})
            Require(GameEngine.DownloadAddress(new Uri(url),0,0,true).AbsoluteUri == url,"private or signed source changed");
        CheckStartup();
        Inspect(1.0,false);
        Inspect(1.5,true);
        InstanceEditChecks.Run(Require);
        DeviceCodeChecks.Run(Require);
        TransferChecks.Run(Require);
        var transfer = new JimmCL.Desktop.Game.TaskTransfer(_ => { });
        transfer.BeginBatch(1000);
        Parallel.For(0, 900, i => { transfer.RecordDownload(64); transfer.CompleteFile(); });
        Thread.Sleep(275);
        var sample = transfer.Snapshot();
        Require(sample.Fraction == .9 && sample.Remaining == 100 && sample.BytesPerSecond > 0, "concurrent file counts and rate");
        Require(transfer.Snapshot().BytesPerSecond == sample.BytesPerSecond, "cached transfer rate");
        Thread.Sleep(275);
        Require(transfer.Snapshot().BytesPerSecond == 0, "idle speed");
        transfer.BeginBatch(1);
        transfer.FileProgress(2048, 4096);
        Require(transfer.Snapshot() is { Fraction: .5, Remaining: 1 }, "single-file byte progress");
        transfer.CompleteFile();
        Require(transfer.Snapshot() is { Fraction: 1, Remaining: 0 }, "single-file completion");
        transfer.BeginBatch(0);
        Require(transfer.Snapshot().Fraction == null && transfer.Snapshot().Remaining == null, "stale batch progress");
        Console.WriteLine($"PASS {checks} geometry, motion and input assertions");
    }

    private static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        checks++;
    }

    private static void CheckStartup()
    {
        Require(StartupLogo.TryCreate(new() { ShowStartupLogo = false }) == null,"startup opt-out");
        foreach (var animate in new[]{false,true})
        {
            var splash = StartupLogo.TryCreate(new()) ?? throw new InvalidOperationException("missing original startup PNG");
            splash.Show();
            splash.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var image = (Image)splash.Content!;
            Require(splash.Topmost && !splash.ShowInTaskbar && !splash.ShowActivated &&
                splash.WindowDecorations == WindowDecorations.None && image.Source is Bitmap { PixelSize: { Width: 256, Height: 256 } },
                "startup logo chrome or source");
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is { Length: > 0 } folder && animate)
            {
                Directory.CreateDirectory(folder);
                using var snapshot = splash.CaptureRenderedFrame();
                using var file = File.Create(Path.Combine(folder,"startup-logo.png"));
                snapshot!.Save(file,new PngBitmapEncoderOptions());
            }
            var test = Directory.CreateTempSubdirectory("jimmcl-startup-sync-");
            var settings = new DesktopSettings
            {
                Root = test.FullName, Animations = animate, UpdateMode = 2, LegacyFoldersScanned = true,
                UpdateRelease = false, UpdateSnapshot = false
            };
            var main = new MainWindow(test.FullName,settings) { OpeningLogo = splash };
            try
            {
                main.Show();
                var surface = (Grid)main.Content!;
                var timer = Stopwatch.StartNew();
                bool intermediate = false, transparentTail = false;
                while (splash.IsVisible && timer.ElapsedMilliseconds < 4000)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    if (surface.Opacity is > .02 and < .98)
                    {
                        intermediate = true;
                        Require(Math.Abs(image.Opacity - (1 - surface.Opacity * 250 / 400)) < .001,
                            "the splash and launcher share one animation clock");
                    }
                    transparentTail |= splash.IsVisible && image.Opacity == 0 && surface.RenderTransform != null;
                    Thread.Sleep(4);
                }
                Require(!splash.IsVisible && intermediate == animate && transparentTail == animate &&
                    surface.CacheMode == null && surface.RenderTransform == null && surface.Opacity == 1,
                    "the logo is released after motion, leaving a live main window");
            }
            finally
            {
                settings.Animations = false;
                main.Close();
                splash.Dismiss();
                Dispatcher.UIThread.RunJobs();
                test.Delete(true);
            }
        }

        // Exercise the real handoff with a clean profile, including an early
        // main-window close while the topmost splash is fading.
        var root = Directory.CreateTempSubdirectory("jimmcl-boot-");
        using var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            App.StartDesktop(lifetime,root.FullName);
            Require(lifetime.MainWindow == null,"startup PNG should render before constructing the launcher");
            Dispatcher.UIThread.RunJobs();
            Require(lifetime.MainWindow is MainWindow { IsVisible: true },"startup handoff to main window");
            lifetime.MainWindow!.Close();
            Dispatcher.UIThread.RunJobs();
            Require(!lifetime.Windows.Any(w => w is StartupLogo && w.IsVisible),"startup window outlived the launcher");
        }
        finally
        {
            if (lifetime.MainWindow?.IsVisible == true) lifetime.MainWindow.Close();
            root.Delete(true);
        }
    }

    private static void Inspect(double scale,bool motion,bool modsOnly = false,bool sidebarOnly = false,bool homeOnly = false,bool galleryOnly = false,bool compactOnly = false,bool versionOnly = false,bool launchOnly = false,bool horizonOnly = false,bool savesOnly = false,bool installersOnly = false,bool packOnly = false,bool serverOnly = false,bool catalogOnly = false,bool crashOnly = false)
    {
        // Use a fresh window and profile. Never launch a game, request a real code,
        // use the clipboard, sign out a real user, import data or accept downloads.
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"isolated-"+Guid.NewGuid().ToString("N")));
        var settings = LocalState.Load(root.FullName);
        settings.UpdateMode = 2;
        settings.Language = "zh-CN";
        settings.Animations = motion;
        settings.Theme = motion ? 42 : 0; // Capture the reference star blue at 150%, original blue at 100%.
        settings.Microsoft = true;
        settings.PreferMicrosoft = true;
        settings.ProfileName = "Demo";
        settings.ProfileIssuer = Accounts.Client;
        settings.Version = sidebarOnly ? "26.3" : "Test-1";
        var directory = Directory.CreateDirectory(Path.Combine(settings.Root,"versions",settings.Version));
        File.WriteAllText(Path.Combine(directory.FullName,settings.Version + ".json"),sidebarOnly
            ? """{"id":"26.3","type":"release","mainClass":"net.minecraft.client.main.Main","libraries":[]}"""
            : """{"id":"Test-1","type":"release","libraries":[]}""");
        // Satisfy version picker discovery without consulting real Lunar installations.
        var lunar = Path.Combine(root.FullName,"lunarclient-fixture.txt");
        File.WriteAllText(lunar,"Layout fixture");
        File.WriteAllText(Path.Combine(root.FullName,"clients-settings.json"),JsonSerializer.Serialize(new { lunarLauncher = lunar }));
        LocalState.Save(root.FullName,settings);
        var captureDir = Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR");
        var frames = new Dictionary<string,Bitmap>();
        var w = new MainWindow(root.FullName);
        using (var context = new DesktopContext(w, root.FullName, settings))
        {
            settings.ProfileIssuer = "test-client";
            Require(!context.Accounts.HasProfile && context.Account.Name == settings.OfflineName,
                "a different application's cached profile was accepted");
            settings.ProfileIssuer = Accounts.Client;
            Require(context.Accounts.HasProfile && context.Account.Name == "Demo",
                "the JimmCL profile was not restored");
        }
        w.SetRenderScaling(scale);
        w.Show();
        var pointerAway = new Point(w.Width-65,110);
        IEnumerable<T> Visible<T>() where T : Control => w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        Button ButtonNamed(string name) => Visible<Button>().Where(b => b.IsEffectivelyEnabled)
            .OrderByDescending(b => b.Classes.Contains("chrome")).First(c => c.Content as string == name || AutomationProperties.GetName(c) == name);
        TextBlock Label(string value) => Visible<TextBlock>().First(t => t.Text == value);
        bool Has(string value) => Visible<TextBlock>().Any(t => t.Text == value);
        static bool AtRest(MyCard card) => Math.Abs(card.Opacity-1)<.001 &&
            (card.RenderTransform is not TranslateTransform shift || (Math.Abs(shift.X)<.1 && Math.Abs(shift.Y)<.1));
        Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),w)!.Value;

        // Actual transition code uses Stopwatch and RequestAnimationFrame. Merely
        // raising events or advancing many timer ticks in a tight loop misses it.
        void Tick()
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(4);
        }
        void Pump(int minimum = 16)
        {
            var watch = Stopwatch.StartNew();
            do { Tick(); } while (watch.ElapsedMilliseconds < minimum);
        }
        void Capture(string name)
        {
            if (string.IsNullOrWhiteSpace(captureDir) || frames.ContainsKey(name)) return;
            // Delay all PNG encoding and file I/O until timing measurements have finished.
            if (w.GetLastRenderedFrame() is { } snapshot) frames.Add(name,snapshot);
        }
        void WaitFor(Func<bool> test,string step)
        {
            var watch = Stopwatch.StartNew();
            while (!test() && watch.ElapsedMilliseconds < 3500) Tick();
            if (!test()) Console.WriteLine($"{scale}x {step}: {string.Join(" | ",Visible<TextBlock>().Take(14).Select(t=>t.Text))}");
            Require(test(),step);
        }
        void WaitPage(string marker)
        {
            WaitFor(() => Has(marker),"page content: " + marker);
            // A queued entry animation can initially leave a new card at opacity 1.
            if (motion) Pump(620);
            else Tick();
            WaitFor(() => Visible<MyCard>().All(AtRest),"unsettled cards: " + marker);
        }
        Point Aim(Control c)
        {
            var point = Center(c);
            w.MouseMove(point);
            if (c is Button b && b.Classes.Contains("chrome"))
            {
                Pump(motion ? 265 : 16);
                point = Center(c);
                w.MouseMove(point);
            }
            return point;
        }
        void Click(Control c)
        {
            if (motion && c.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Name == "PanBorder") is { } card)
                WaitFor(() => card.Opacity == 1 && card.RenderTransform is TransformGroup group &&
                    group.Children[1] is TranslateTransform shift && Math.Abs(shift.Y) < .01,"dialog entrance");
            var point = Aim(c);
            w.MouseDown(point,MouseButton.Left);
            w.MouseUp(point,MouseButton.Left);
            w.MouseMove(pointerAway);
        }
        void Escape()
        {
            w.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
        }
        void CheckButton(string name,double x,double y,double width,double height)
        {
            var button = ButtonNamed(name);
            var position = button.TranslatePoint(default,w)!.Value;
            Require(Math.Abs(position.X-x) <= 1 && Math.Abs(position.Y-y) <= 1 &&
                    Math.Abs(button.Bounds.Width-width) <= 1 && Math.Abs(button.Bounds.Height-height) <= 1,
                $"{name} misaligned at {scale}x: {position} {button.Bounds.Size}");
        }

        void CheckBrand()
        {
            var brand = Visible<Grid>().Single(c => c.Name == "PanTitleBrand");
            var prefix = Visible<Avalonia.Controls.Shapes.Path>().Single(c => c.Name == "ShapeTitlePrefix");
            var mark = Visible<Avalonia.Controls.Shapes.Path>().Single(c => c.Name == "ShapeTitleLogo");
            Require(brand.Width == 78 && prefix.Opacity == 0,"title should show only JimmCL at rest");
            w.MouseMove(Center(brand));
            if (motion) WaitFor(() => brand.Width is > 78 and < 131,"prefix slides");
            WaitFor(() => brand.Width > 130.99 && prefix.Opacity > .999,"title prefix reveal");
            Pump(28);
            var a = prefix.TranslatePoint(new Point(50,10),w)!.Value;
            var b = mark.TranslatePoint(new Point(0,10),w)!.Value;
            Require(Math.Abs(b.X-a.X-3)<.01 && Math.Abs(b.Y-a.Y)<.01,"title wordmark separation");
            Capture("brand-expanded");
            w.MouseMove(pointerAway);
            WaitFor(() => Math.Abs(brand.Width-78)<.01 && prefix.Opacity == 0,"title prefix retract");
        }

        void CheckHover()
        {
            var tab = ButtonNamed("启动");
            w.MouseMove(Center(tab));
            var widths = new List<double>();
            var watch = Stopwatch.StartNew();
            do
            {
                Tick();
                widths.Add(tab.Bounds.Width);
                if (tab.Bounds.Width is > 34 and < 56) Capture("tab-middle");
            } while (watch.ElapsedMilliseconds < 290);
            Require(tab.Bounds.Width > 50,"hover expansion");
            if (motion)
                Require(widths.Where(v => v > 32.1 && v < tab.Bounds.Width-.1).Distinct().Count() >= 2,
                    "title tab skipped intermediate widths");
            Require(tab.Presenter?.Background is ISolidColorBrush bg && bg.Color == Colors.White,
                "Fluent hover palette leaked onto active tab");
            Capture("tab-expanded");
            w.MouseMove(pointerAway);
            WaitFor(()=>Math.Abs(tab.Bounds.Width-32)<.1,"hover collapse");
        }

        void CheckPress()
        {
            // A normal outlined button, not the chrome/flat buttons excluded by ButtonMotion.
            var button = ButtonNamed("版本选择");
            var p = Aim(button);
            double Scale() => (button.Presenter?.RenderTransform as ScaleTransform)?.ScaleX ?? 1;
            w.MouseDown(p,MouseButton.Left);
            var samples = new List<double>();
            var watch = Stopwatch.StartNew();
            do
            {
                Tick();
                samples.Add(Scale());
                if (Scale() is < .99 and > .955) Capture("press-middle");
            } while (watch.ElapsedMilliseconds < 135);
            Require(button.IsPressed && Scale() is > .93 and < .97,"button did not compress while held");
            if (motion) Require(samples.Distinct().Count() > 1,"no intermediate press scale");
            else Require(Math.Abs(samples[0]-.955)<.001,"disabled press motion was delayed");
            Capture("press-held");
            // Releasing outside avoids navigation. Exercise release independently.
            w.MouseMove(pointerAway);
            w.MouseUp(pointerAway,MouseButton.Left);
            bool releasing = false;
            WaitFor(() =>
            {
                if (Scale() is > .962 and < .999) { releasing = true; Capture("press-release"); }
                return !button.IsPressed && Math.Abs(Scale()-1)<.0001;
            },"button did not recover after release");
            if (motion) Require(releasing,"button skipped release transition");
            Require(Has("启动游戏"),"release outside activated the picker");
        }

        void CheckPageTransition()
        {
            var old = ButtonNamed("启动游戏");
            var p = Aim(ButtonNamed("设置"));
            var fill = Visible<Border>().Single(b => b.Name == "RectLeftBackground");
            var widths = new List<double>();
            void WidthChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == Control.WidthProperty) widths.Add(fill.Width);
            }
            fill.PropertyChanged += WidthChanged;
            Capture("settings-before");
            w.MouseDown(p,MouseButton.Left);
            var watch = Stopwatch.StartNew();
            // Observe the old page leaving, the replacement, and the staggered cards.
            long swapped = -1, settled = -1;
            bool staggered = false;
            bool movingLeft = false, resizing = false;
            var samples = new HashSet<(double Alpha,double X,double Y)>();
            MyCard? first = null, second = null;
            void Observe()
            {
                long ms = watch.ElapsedMilliseconds;
                if (old.IsAttachedToVisualTree() && ms >= 35) Capture("settings-exit");
                movingLeft |= Visible<Button>().Any(button => button.Classes.Contains("side") &&
                    button.RenderTransform is TranslateTransform tr && Math.Abs(tr.X) > .25);
                resizing |= Visible<Border>().Any(b => b.Name == "RectLeftBackground" && b.Width is > 170 and < 299);
                if (first == null && Has("启动选项"))
                {
                    first = Label("启动选项").GetVisualAncestors().OfType<MyCard>().FirstOrDefault();
                    second = Visible<MyCard>().FirstOrDefault(c => c != first);
                    if (first != null) swapped = ms;
                }
                if (first != null)
                {
                    var shift = first.RenderTransform as TranslateTransform;
                    double x = shift?.X ?? 0, y = shift?.Y ?? 0;
                    if (first.Opacity is > .001 and < .999 || Math.Abs(x)+Math.Abs(y) is > .1 and < 30)
                    {
                        samples.Add((Math.Round(first.Opacity,3),Math.Round(x,2),Math.Round(y,2)));
                        if (first.Opacity is > .1 and < .95) Capture("settings-enter");
                    }
                    if (second != null && (Math.Abs(first.Opacity - second.Opacity) > .015 ||
                        Math.Abs(y - ((second.RenderTransform as TranslateTransform)?.Y ?? 0)) > .15))
                        staggered = true;
                    if (ms-swapped >= 120) Capture("settings-middle");
                    if (samples.Count > 1 && !old.IsAttachedToVisualTree() && Visible<MyCard>().All(AtRest))
                    {
                        settled = ms;
                        return;
                    }
                }
            }
            // One dispatcher drain may contain multiple compositor frames on a
            // loaded machine. Sample those frames as well as the manual ticks.
            bool watching = motion;
            void OnFrame(TimeSpan stamp)
            {
                if (!watching || settled >= 0) return;
                Observe();
                if (settled < 0) w.RequestAnimationFrame(OnFrame);
            }
            if (motion) w.RequestAnimationFrame(OnFrame);
            w.MouseUp(p,MouseButton.Left);
            w.MouseMove(pointerAway);
            Tick();
            if (!motion)
            {
                Capture("settings-instant");
                Require(!old.IsAttachedToVisualTree() && Has("启动选项") && Visible<MyCard>().All(AtRest),
                    "navigation was delayed with animations disabled. Visible: " +
                        string.Join(" | ",Visible<TextBlock>().Take(18).Select(t=>t.Text)));
                fill.PropertyChanged -= WidthChanged;
                return;
            }

            while (settled < 0 && watch.ElapsedMilliseconds < 1350)
            {
                Observe();
                if (settled < 0) Tick();
            }
            watching = false;
            Console.WriteLine($"Settings transition {scale}x, swapped {swapped} ms, settled {settled} ms, {samples.Count} intermediate states");
            Require(swapped >= 50,"home was replaced before the exit transition");
            Require(samples.Count >= 2,"missing intermediate settings card states");
            fill.PropertyChanged -= WidthChanged;
            resizing |= widths.Any(x => x > fill.Width+.01 && x < 299.99);
            Require(movingLeft && resizing,$"sidebar translation={movingLeft}, backdrop tween={resizing}");
            Require(staggered,"settings cards moved in lockstep");
            // Allow a frame/scheduling margin over the 600 ms animation budget.
            Require(settled > swapped && settled-swapped < 800,"settings cards failed to settle");
            Tick();
            Capture("settings-after");
        }

        void CheckFold()
        {
            foreach (var (from,to,ms) in new[] { (40, 1240,462), (40,4640,700), (4640,40,250), (40,95,150) })
            {
                var track = new MyCard.HeightTrack(from,to);
                Require(track.Duration == ms && Math.Abs(track.At(0)-from) < .01 &&
                    Math.Abs(track.At(ms)-to) < .01, $"card timing {from}->{to}");
                Require(Enumerable.Range(1, ms).All(i => (track.At(i) - track.At(i-1))*Math.Sign(to-from) >= -.0001),
                    $"card bounced at the join {from}->{to}");
            }
            var title = Label("离线皮肤");
            var viewer = title.GetVisualAncestors().OfType<ScrollViewer>().First();
            viewer.ScrollToEnd();
            Pump(80);
            var slider = Visible<Slider>().Single(x => x.Name == "SliderRamCustom");
            var grip = slider.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Thumb>().Single();
            var knob = grip.TranslatePoint(default,slider)!.Value;
            Require(knob.Y >= -.5 && knob.Y+grip.Bounds.Height <= slider.Bounds.Height+.5 &&
                Math.Abs(grip.Bounds.Height-10)<.8 && Math.Abs(knob.Y+(grip.Bounds.Height-slider.Bounds.Height)/2)<1,
                "memory thumb must be centred and fully visible");
            Pump(240);
            Capture("launch-memory");

            var card = title.GetVisualAncestors().OfType<MyCard>().First();
            Require(Math.Abs(card.Bounds.Height - 40)<.9 && !card.IsExpanded,"folded height");
            void Change(bool expand)
            {
                var heights = new HashSet<double>();
                void Record(object? sender,AvaloniaPropertyChangedEventArgs e)
                {
                    if (e.Property == Visual.BoundsProperty && double.IsFinite(card.Height) && card.Bounds.Height > 40)
                        heights.Add(card.Bounds.Height);
                }
                card.PropertyChanged += Record;
                Click(title);
                Tick();
                bool End() => card.IsExpanded == expand && (expand
                    ? double.IsNaN(card.Height) && card.Bounds.Height>40
                    : Math.Abs(card.Bounds.Height-40)<.9 && card.Height==40);
                if (!motion) Require(End(),"fold operation delayed while motion disabled");
                WaitFor(() =>
                {
                    if (double.IsFinite(card.Height) && card.Bounds.Height > 40)
                    {
                        heights.Add(card.Bounds.Height);
                        Capture(expand ? "fold-opening" : "fold-closing");
                    }
                    return End();
                },expand ? "expand" : "collapse");
                card.PropertyChanged -= Record;
                Console.WriteLine($"Fold {scale}x, expanded={expand}, distinct heights={heights.Count}, final={card.Bounds.Height}");
                if (motion) Require(heights.Count > 1,"fold height jumped directly to its destination");
                Pump();
            }
            Change(true);
            Capture("fold-open");
            if (motion)
            {
                // Async content growth (loader/version batch) must use the same
                // guarded height transition instead of jumping to its new size.
                var body = (Panel)((StackPanel)card.Child!).Children[1];
                double beforeGrowth = card.Bounds.Height;
                var growthHeights = new HashSet<double>();
                void GrowthChanged(object? sender,AvaloniaPropertyChangedEventArgs args)
                {
                    if (args.Property == Visual.BoundsProperty && double.IsFinite(card.Height))
                        growthHeights.Add(card.Bounds.Height);
                }
                card.PropertyChanged += GrowthChanged;
                body.Children.Add(new Border { Width = 2000, Height = 45 });
                WaitFor(() =>
                {
                    if (double.IsFinite(card.Height)) growthHeights.Add(card.Bounds.Height);
                    return double.IsNaN(card.Height) && card.Bounds.Height >= beforeGrowth + 30;
                }, "natural card content growth");
                card.PropertyChanged -= GrowthChanged;
                Require(growthHeights.Count > 1, "card content growth jumped to its new height");
                Console.WriteLine($"Fold growth {scale}x, distinct heights={growthHeights.Count}, final={card.Bounds.Height}");
            }
            Change(false);
            viewer.ScrollToHome();
            Pump(60);
        }

        void CheckLanguageMenu()
        {
            Click(ButtonNamed("语言"));
            WaitPage("区域格式");
            var box = Visible<ComboBox>().First(x => x.SelectedItem as string == "简体中文");
            int selected = box.SelectedIndex;
            Point origin = box.TranslatePoint(default,w)!.Value;
            Capture("language-closed");
            Click(box);
            WaitFor(() => box.IsDropDownOpen && Visible<ComboBoxItem>().Any(),"language menu opens");
            Pump(motion ? 300 : 20);
            var first = Visible<ComboBoxItem>().First();
            var popup = first.GetVisualAncestors().OfType<Control>().First(c => c.GetType().Name == "OverlayPopupHost");
            var actual = popup.TranslatePoint(default,w)!.Value;
            var width = popup.Bounds.Width;
            Capture("language-open");
            Require(Math.Abs(actual.X-origin.X) <= 1.1 && Math.Abs(width-box.Bounds.Width) <= 1.1,
                $"language popup x/width {actual.X:F2}/{width:F2} vs field {origin.X:F2}/{box.Bounds.Width:F2}");
            Require(Visible<ComboBoxItem>().Count() == box.ItemCount,"language menu missing choices");
            Escape();
            WaitFor(()=>!box.IsDropDownOpen && !Visible<ComboBoxItem>().Any(),"language menu closes");
            Require(box.SelectedIndex == selected,"Escape changed the language");
        }

        void CheckPickerMenu()
        {
            Click(ButtonNamed("版本选择"));
            WaitPage("文件夹列表");
            var folder = Visible<Button>().First(c => c.ContextMenu != null);
            var menu = folder.ContextMenu!;
            var p = Aim(folder);
            w.MouseDown(p,MouseButton.Right);
            w.MouseUp(p,MouseButton.Right);
            WaitFor(()=>menu.IsOpen && menu.IsEffectivelyVisible,"folder context menu");
            Pump(motion ? 250 : 20);
            var entries = menu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToArray();
            Require(new[] { "重命名","打开","刷新" }.All(label => entries.Contains(label)),"missing folder commands");
            Capture("folder-menu");
            Escape();
            WaitFor(()=>!menu.IsOpen,"context menu dismissal");
            Pump(motion ? 170 : 16);
            Require(Has("文件夹列表"),"Escape navigated away while dismissing menu");
            Click(ButtonNamed("返回"));
            WaitPage("启动游戏");
        }

        void CheckMorePage()
        {
            var language = Label("区域格式");
            var point = Aim(ButtonNamed("更多"));
            w.MouseDown(point,MouseButton.Left);
            var watch = Stopwatch.StartNew();
            w.MouseUp(point,MouseButton.Left);
            w.MouseMove(pointerAway);
            Tick();
            if (!motion)
                Require(!language.IsAttachedToVisualTree() && Has("数据迁移"),"More page was delayed with motion off");
            else
            {
                WaitFor(() =>
                {
                    if (language.IsAttachedToVisualTree() && watch.ElapsedMilliseconds >= 35) Capture("more-exit");
                    return Has("数据迁移") && !language.IsAttachedToVisualTree();
                },"More page replacement");
                Require(watch.ElapsedMilliseconds >= 50,"More skipped its exit animation");
                Pump(115);
                Capture("more-enter");
            }
            WaitPage("数据迁移");
            Require(!Has("反馈") && !Has("新功能投票") && !Has("Feedback") && !Has("Feature voting"),
                "removed Feedback / Feature voting entries reappeared in More");
            Capture("more");
            Click(ButtonNamed("数据迁移"));
            WaitPage("从 PCL 导入");
            Capture("migration");
            Require(Visible<MyCard>().Count()==1 && !Has("备份与恢复") && !Has("便携包") &&
                !Has("创建备份") && !Has("生成便携包"),"extra cards on migration page");
        }

        void CheckClassicDialog()
        {
            const string message = "是否要初始化本页的所有设置？该操作不可撤销。";
            var answer = w.PromptAsync(message,"JimmCL","确定",[]);
            Border Card() => Visible<Border>().Single(b => b.Name == "PanBorder");
            if (motion) Require(Card().Opacity == 0 && Card().RenderTransform is TransformGroup
                { Children: [RotateTransform { Angle: -4 }, TranslateTransform { Y: 40 }] },"WPF dialog entrance pose");
            Pump(motion ? 460 : 30);
            var card = Card();
            var button = ButtonNamed("确定");
            var caption = card.GetVisualDescendants().OfType<SelectableTextBlock>().Single();
            Require(Math.Abs(card.Bounds.Width - 400) < 2 && Math.Abs(card.Bounds.Height - 162) < 3 &&
                card.CornerRadius == new CornerRadius(7) && caption.FontSize == 15 && caption.LineHeight == 18 &&
                Math.Abs(button.Bounds.Height - 31) < 1 && button.Classes.Contains("highlight"),
                $"classic confirmation metrics: {card.Bounds.Size}, {button.Bounds.Size}");
            Require(card.GetVisualDescendants().OfType<Border>().Any(b => b.Height == 2 &&
                b.Background == Application.Current!.Resources["ColorBrush2"]),"classic title rule");
            Capture("classic-confirm");
            var pending = w.PromptAsync(message,"JimmCL","确定",[],warning:true);
            Escape();
            WaitFor(() => answer.IsCompleted && Visible<Button>().Any(b => b.Classes.Contains("warning")),"queued warning");
            Require(!answer.Result && !pending.IsCompleted && Card().GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.FontSize == 23 && t.Foreground is ISolidColorBrush ink && ink.Color == Color.Parse("#FF4C4C")),
                "dismissal leaked to the next dialog or lost warning styling");
            Click(ButtonNamed("取消"));
            WaitFor(() => pending.IsCompleted,"warning dismissed");
            var input = w.AskInstanceText("文件夹名称","Minecraft");
            Pump(motion ? 460 : 30);
            var field = Card().GetVisualDescendants().OfType<TextBox>().Single();
            Require(field.IsFocused && field.Bounds.Width >= 449,"classic input focus and width");
            field.Text = "  Demo  ";
            w.KeyPressQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            WaitFor(() => input.IsCompleted,"classic input submit");
            Require(input.Result == "Demo","keyboard input result");
            var scroll = w.PromptAsync(string.Join("\n",Enumerable.Repeat(message,70)),"JimmCL","确定",[]);
            Pump(motion ? 460 : 30);
            var viewer = Card().GetVisualDescendants().OfType<ScrollViewer>().Single();
            Require(viewer.Extent.Height > viewer.Viewport.Height && Card().Bounds.Height <= w.Height-68,
                "long caption must scroll within the owner");
            Click(ButtonNamed("取消"));
            WaitFor(() => scroll.IsCompleted,"scroll prompt cancel");
            Require(!scroll.Result && ButtonNamed("版本选择").IsEffectivelyEnabled,"modal did not restore input");
        }

        void CheckLoginDialog()
        {
            const string code = "TEST1234";
            int cancelled = 0;
            // This reserved host invokes the presentation-only branch; there is
            // no authentication request, external navigation or clipboard write.
            bool CodeShown() => Visible<TextBlock>().Any(t => t.Text?.Contains(code) == true) ||
                                Visible<TextBox>().Any(t => t.Text?.Contains(code) == true);
            using (w.ShowLoginOverlay(new Uri("https://example.invalid/"),code,() => cancelled++))
            {
                // The WPF/CE entrance takes 60 ms delay + 300 ms movement;
                // click only after the card has settled so the moving button
                // cannot slip away from the headless pointer.
                Pump(motion ? 520 : 20);
                Require(CodeShown(),"login challenge was not displayed");
                Capture("login-overlay");
                var close = Visible<Button>().First(b => b.IsEffectivelyEnabled &&
                    (b.Content?.ToString()?.Contains("取消") == true || AutomationProperties.GetName(b) == "取消"));
                var closePoint = Center(close);
                w.MouseMove(closePoint);
                w.MouseDown(closePoint, MouseButton.Left);
                w.MouseUp(closePoint, MouseButton.Left);
                w.MouseMove(pointerAway);
                WaitFor(() => cancelled == 1,"login cancellation callback");
                Pump();
            }
            WaitFor(()=>!CodeShown() && Has("Demo"),"login overlay cleanup");
            Require(ButtonNamed("版本选择").IsEffectivelyEnabled,"login overlay left input blocked");

            // Dispose is the success/logout cleanup path. Stopwatch/click dispatch
            // in headless mode can block past a transition, so drive it directly and
            // verify the WPF exit keeps the overlay mounted before cleanup.
            int secondCancelled = 0;
            var second = w.ShowLoginOverlay(new Uri("https://example.invalid/"), "TEST5678", () => secondCancelled++);
            Pump(motion ? 520 : 20);
            Require(Visible<TextBlock>().Any(t => t.Text?.Contains("TEST5678") == true),
                "second login challenge was not displayed");
            var overlayHost = (Grid)typeof(MainWindow).GetField("OverlayHost",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(w)!;
            second.Dispose();
            if (motion) Require(overlayHost.Children.Count > 1,
                "login overlay vanished before its WPF exit animation");
            WaitFor(() => !Visible<TextBlock>().Any(t => t.Text?.Contains("TEST5678") == true),
                "login overlay dispose cleanup");
            Require(second.Closed.IsCompletedSuccessfully && secondCancelled == 0, "login overlay closure was not reported");
            Require(ButtonNamed("版本选择").IsEffectivelyEnabled,"disposed login overlay left input blocked");
        }

        void CheckHints()
        {
            var host = Visible<StackPanel>().Single(c => c.Name == "PanHint");
            Require(!host.IsHitTestVisible && host.ClipToBounds && Grid.GetRowSpan(host) == 2, "hint host");
            // Home card actions leave their own notifications in this shared window.
            host.Children.Clear();
            w.Report("正在添加皮肤到衣柜……");
            var first = (Border)host.Children[^1];
            w.Report("正在添加皮肤到衣柜……");
            Require(host.Children.Count == 1 && ReferenceEquals(host.Children[0], first),
                "duplicate hint must reuse the same strip");
            w.Report("皮肤已添加到衣柜", HintKind.Green);
            var second = (Border)host.Children[^1];
            Require(host.Children.Count == 2, "hint queue dropped a message");
            if (motion)
            {
                WaitFor(() => second.Height is > 0 and < 26, "second strip must expand");
                Capture("hints-enter");
            }
            Pump(motion ? 400 : 20);
            var end = second.TranslatePoint(new Point(second.Bounds.Width,second.Bounds.Height),(Visual)host.Parent!)!;
            var frame = ((Control)host.Parent!).Bounds;
            Require(Math.Abs(end.Value.X-frame.Width)<1 && Math.Abs(end.Value.Y-frame.Height+20)<1,
                $"hint must touch right edge and sit 20 DIP above bottom: {end.Value} vs {frame.Size}");
            Require(Math.Abs(second.Bounds.Height-26)<.8 && second.CornerRadius == new CornerRadius(6,0,0,6) &&
                second.Child is TextBlock { FontSize:13, MaxLines:1 }, "WPF single-line hint dimensions");
            Require(second.Background is LinearGradientBrush gradient && gradient.GradientStops[0].Color == Color.FromArgb(215,33,177,33),
                "success hint gradient");
            Require(first.TranslatePoint(default,host)!.Value.Y < second.TranslatePoint(default,host)!.Value.Y,
                "new hints must stack from the bottom");
            Capture("hints");
            if (motion)
                WaitFor(() => second.Opacity is > 0 and < 1 && ((TranslateTransform)second.RenderTransform!).X > 0, "exit must slide and fade");
            WaitFor(() => host.Children.Count == 0, "expired hints removed");

            var completion = new TaskCompletionSource();
            JimmCL.Desktop.Game.TaskTransfer? progress = null;
            var task = w.Run(async _ =>
            {
                progress = w.TaskProgress();
                Require(progress.Snapshot().Remaining == null, "unknown file count should stay unknown");
                progress.BeginBatch(67);
                for (int i = 0; i < 64; i++) progress.CompleteFile();
                progress.RecordDownload(65536);
                progress.Report("Libraries · 64/67");
                await completion.Task;
                throw new IOException("下载失败");
            });
            Pump(50);
            Require(!task.IsCompleted && host.Children.Count == 0, "ongoing task leaked progress into hints");
            Pump(motion ? 570 : 24);
            Click(Visible<Button>().Single(b => b.Name == "BtnExtraDownload"));
            WaitPage("总进度");
            WaitFor(() => Has("支持库 · 64/67"), "progress unavailable in task manager");
            Require(host.Children.Count == 0 && !task.IsCompleted, "task view interrupted the download");
            Require(Has("剩余文件") && Has("3") && Has("下载速度"), "missing task statistics");
            w.MouseMove(new Point(40,180));
            Pump(motion ? 240 : 20);
            Capture("task-progress");
            Click(ButtonNamed("返回"));
            WaitPage("启动游戏");
            Require(!task.IsCompleted, "leaving task manager canceled the download");
            completion.SetResult();
            WaitFor(() => task.IsCompletedSuccessfully && host.Children.Count == 1, "missing download failure");
            Pump(motion ? 400 : 20);
            progress!.Report("Libraries · 67/67");
            Pump(25);
            Require(host.Children.Count == 1 && !Has("Libraries · 67/67"), "late task progress leaked into hints");
            var failure = (Border)host.Children[0];
            Require(failure.Child is TextBlock { Text:"下载失败" } && failure.Background is LinearGradientBrush red &&
                red.GradientStops[0].Color == Color.FromArgb(215,255,53,11), "task failure must use a red strip");
            Capture("hints-error");
            WaitFor(() => host.Children.Count == 0, "task error did not expire");
        }

        void CheckScroll()
        {
            var viewer = new ScrollViewer { Content = new Border { Height = 3000, Background = Brushes.White } };
            w.ShowDetail("滚动检查",viewer);
            WaitFor(() => viewer.Viewport.Height > 220,"scroll fixture mounted");
            Pump(motion ? 650 : 24);
            var back = w.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BtnExtraBack");
            Point center = Center(viewer);
            w.MouseMove(center);
            w.MouseWheel(center,new Vector(0,-1),RawInputModifiers.None);
            w.MouseWheel(center,new Vector(0,-1),RawInputModifiers.None);
            if (motion) WaitFor(() => viewer.Offset.Y is > 0 and < 240,"wheel motion");
            WaitFor(() => Math.Abs(viewer.Offset.Y-240)<.8,"wheel deltas accumulate");
            Pump(motion ? 320 : 24);
            var pointer = new Pointer(77,PointerType.Mouse,true);
            void Wheel(double delta) => viewer.RaiseEvent(new PointerWheelEventArgs(viewer,pointer,w,center,0,
                new PointerPointProperties(),KeyModifiers.None,new Vector(0,delta)));
            for (int i=0; i<24; i++) Wheel(-.1);
            WaitFor(() => Math.Abs(viewer.Offset.Y-528)<.8,"fractional impulses retain their full distance");
            Pump(motion ? 325 : 16);
            Wheel(-1);
            if (motion) WaitFor(() => viewer.Offset.Y is > 529 and < 647,"wheel starts before reversal");
            double reverseFrom = viewer.Offset.Y;
            Wheel(1);
            WaitFor(() => Math.Abs(viewer.Offset.Y-(reverseFrom-120))<.8,"reverse without stale momentum");
            Pump(motion ? 325 : 16);
            Wheel(-1);
            viewer.Offset = new Vector(0,355);
            Pump(motion ? 330 : 16);
            Require(Math.Abs(viewer.Offset.Y-355)<.8,"explicit thumb positioning must interrupt the wheel");
            viewer.Offset = new Vector(0,w.Bounds.Height+680);
            Pump(50);
            Require(!back.IsVisible,"back-to-top appeared too soon");
            viewer.Offset = new Vector(0,w.Bounds.Height+730);
            WaitFor(() => back.IsVisible && back.Bounds.Height > 39,"back-to-top reveal");
            Pump(motion ? 550 : 24);
            viewer.Offset = new Vector(0,w.Bounds.Height+80);
            Pump(60);
            Require(back.IsVisible && back.IsHitTestVisible,"back-to-top hysteresis");
            // The dispatcher may process several scroll frames per Tick.
            // Observe intermediate offsets even when the final one is already zero.
            bool returning = false;
            void OffsetChanged(object? sender,AvaloniaPropertyChangedEventArgs args)
            {
                if (args.Property == ScrollViewer.OffsetProperty && viewer.Offset.Y > 0 && viewer.Offset.Y < w.Bounds.Height+70)
                    returning = true;
            }
            viewer.PropertyChanged += OffsetChanged;
            try
            {
                Click(back);
                if (motion) WaitFor(() => returning,"smooth return");
                WaitFor(() => viewer.Offset.Y == 0 && !back.IsVisible,"return to top completed");
            }
            finally { viewer.PropertyChanged -= OffsetChanged; }
            w.Back();
            WaitPage("启动游戏");
        }

        void CheckLoadingAnimation()
        {
            var overlayHost = (Grid)typeof(MainWindow).GetField("OverlayHost",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(w)!;
            var loader = new MyLoading
            {
                Width = 160, Height = 120, IsHitTestVisible = false,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Text = "Loading fixture", Foreground = Brushes.Black
            };
            overlayHost.Children.Add(loader);
            Tick();
            var rotation = (RotateTransform)typeof(MyLoading).GetField("pickaxeRotation",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(loader)!;
            var angles = new HashSet<double>();
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < (motion ? 700 : 120))
            {
                Tick();
                angles.Add(Math.Round(rotation.Angle, 2));
            }
            if (motion) Require(angles.Count > 3,
                $"MyLoading pickaxe did not swing through intermediate angles: {angles.Count}, values={string.Join(',', angles.Take(5))}");
            else Require(angles.All(angle => Math.Abs(angle - 55) < .05), "MyLoading animated with motion disabled");
            var pick = loader.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(c => c.Name == "PathPickaxe");
            var cross = loader.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(c => c.Name == "PathError");
            Require(pick.RenderTransformOrigin == RelativePoint.TopLeft && rotation.CenterX == 30 && rotation.CenterY == 30,
                "pickaxe pivot must stay fixed at the end of the handle");
            Capture("my-loading");
            loader.Running = false;
            loader.IsError = true;
            loader.TextError = "离线，请重试";
            bool tween = false;
            WaitFor(() =>
            {
                var k = (ScaleTransform)cross.RenderTransform!;
                tween |= k.ScaleX > .61 && k.ScaleX < .99;
                return cross.Opacity == 1 && Math.Abs(k.ScaleX-1) < .00001;
            }, "loader error icon");
            Require(tween == motion && Has("离线，请重试"), "error transition or caption");
            Capture("my-loading-error");
            loader.IsError = false;
            loader.Running = true;
            WaitFor(() => cross.Opacity == 0 && Has("Loading fixture"), "retry removes error");
            loader.Running = false;
            overlayHost.Children.Remove(loader);
            WaitFor(() => overlayHost.Children.Count == 1, "MyLoading overlay cleanup");
        }

        void CheckLanguageSwitching()
        {
            // Verify all three interface languages rebuild the current page, navigation,
            // and the persisted update status instead of leaving stale translated text.
            Click(ButtonNamed("设置"));
            WaitPage("界面语言");
            WaitPage("区域格式");
            var language = Visible<ComboBox>().First(c => c.Name == "PresentationLanguage");

            language.SelectedIndex = 3; // English
            WaitFor(() => Has("Interface language") && Has("Regional format"), "English language switch");
            Require(!Has("界面语言") && !Has("区域格式"), "Chinese labels survived switching to English");
            Require(Visible<TextBlock>().Any(t => t.Text == "Language"), "English navigation was not rebuilt");
            WaitPage("Interface language");
            Capture("language-en");

            var updatesField = typeof(MainWindow).GetField("updates",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var updates = updatesField.GetValue(w)!;
            var setStatus = updates.GetType().GetMethod("SetStatus",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            setStatus.Invoke(updates, new object?[]
            {
                "当前已是本仓库的最新发布版本。",
                "JimmCL is up to date with the latest stable release.",
                "目前已是本儲存庫的最新發佈版本。",
                null, true, HintKind.Green
            });
            Pump(20);
            WaitFor(() => Has("JimmCL is up to date with the latest stable release."),
                "English update hint/status was not reported");
            Click(ButtonNamed("Updates"));
            WaitPage("Update settings");
            Require(Has("JimmCL is up to date with the latest stable release."),
                "update status was not translated to English");
            Require(!Has("当前已是本仓库的最新发布版本。"), "Chinese update status survived English switch");
            Capture("updates-en");

            Click(ButtonNamed("Language"));
            WaitPage("Interface language");
            language = Visible<ComboBox>().First(c => c.Name == "PresentationLanguage");
            setStatus.Invoke(updates, new object?[]
            {
                "当前已是本仓库的最新发布版本。",
                "JimmCL is up to date with the latest stable release.",
                "目前已是本儲存庫的最新發佈版本。",
                null, true, HintKind.Green
            });
            Pump(20);
            language.SelectedIndex = 2; // Traditional Chinese
            WaitFor(() => Has("介面語言") && Has("區域格式"), "Traditional Chinese language switch");
            Require(!Has("Interface language") && !Has("界面语言"), "English/Simplified labels survived Traditional Chinese switch");
            WaitFor(() => Has("目前已是本儲存庫的最新發佈版本。"),
                "update hint did not follow Traditional Chinese switch");
            Require(!Has("JimmCL is up to date with the latest stable release."),
                "English update hint survived Traditional Chinese switch");
            WaitPage("介面語言");
            Capture("language-tw");
            Click(ButtonNamed("軟體更新"));
            WaitPage("更新設定");
            Require(Has("目前已是本儲存庫的最新發佈版本。"),
                "update status was not translated to Traditional Chinese");
            Require(!Has("JimmCL is up to date with the latest stable release."),
                "English update status survived Traditional Chinese switch");

            Click(ButtonNamed("語言"));
            WaitPage("介面語言");
            language = Visible<ComboBox>().First(c => c.Name == "PresentationLanguage");
            setStatus.Invoke(updates, new object?[]
            {
                "当前已是本仓库的最新发布版本。",
                "JimmCL is up to date with the latest stable release.",
                "目前已是本儲存庫的最新發佈版本。",
                null, true, HintKind.Green
            });
            Pump(20);
            language.SelectedIndex = 1; // Simplified Chinese
            WaitFor(() => Has("界面语言") && Has("区域格式"), "Simplified Chinese language switch");
            WaitFor(() => Has("当前已是本仓库的最新发布版本。"),
                "update hint did not follow Simplified Chinese switch");
            Require(!Has("目前已是本儲存庫的最新發佈版本。"),
                "Traditional Chinese update hint survived Simplified Chinese switch");
            WaitPage("界面语言");
            Click(ButtonNamed("软件更新"));
            WaitPage("更新设置");
            Require(Has("当前已是本仓库的最新发布版本。"),
                "update status was not restored to Simplified Chinese");
            Require(!Has("目前已是本儲存庫的最新發佈版本。"),
                "Traditional Chinese update status survived restoring Simplified Chinese");
            Click(ButtonNamed("启动"));
            WaitPage("启动游戏");
        }

        void CheckInstallOptions()
        {
            // Call the real second-step builder directly with a local GameVersion fixture.
            // No manifest, loader list, Fabric API, download or game launch is requested.
            var factory = typeof(MainWindow).GetMethod("InstallOptions",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            int backs = 0;
            var options = (Control)factory.Invoke(w, new object?[]
            {
                new JimmCL.Desktop.Game.GameVersion("1.12.2", "release"), (Action)(() => backs++), null, null, null, null
            })!;
            var opened = w.SwitchPage(options, false, () => { });
            WaitFor(() => opened.IsCompleted, "install step two mounted");
            Pump(motion ? 620 : 16);
            WaitFor(() => Has("开始下载") && Visible<MyCard>().All(AtRest), "install step two settled");
            var download = ButtonNamed("开始下载");
            var nameBox = Visible<TextBox>().First(t => t.MaxLength == 70);
            Require(nameBox.Text == "1.12.2" && download.IsEffectivelyEnabled,
                "install step two default name/download state");
            Capture("install-options");

            Directory.CreateDirectory(Path.Combine(settings.Root, "versions", "Existing"));
            nameBox.Text = "Existing";
            WaitFor(() => Has("实例名称已存在") && !download.IsEffectivelyEnabled,
                "install duplicate name validation");
            Capture("install-options-existing");
            nameBox.Text = " ";
            WaitFor(() => Has("请输入实例名称") && !download.IsEffectivelyEnabled,
                "install empty name validation");
            nameBox.Text = "1.12.2";
            WaitFor(() => download.IsEffectivelyEnabled &&
                !Has("实例名称已存在") && !Has("请输入实例名称"),
                "install name validation recovery");
            Require(nameBox.Text == "1.12.2" && download.IsEffectivelyEnabled,
                "install name validation blocked a valid name");

            var back = Visible<Button>().First(b => b.IsEffectivelyEnabled &&
                ToolTip.GetTip(b) as string == "返回");
            Click(back);
            WaitFor(() => backs == 1, "install step two back button");
            w.ShowHome();
            WaitPage("启动游戏");
        }

        void CheckInterruptedTransition()
        {
            if (!motion) return;
            w.OpenPage("help");
            WaitFor(() => Has("数据迁移"), "interrupted transition: More page mounted");
            Pump(70);
            var card = Visible<MyCard>().FirstOrDefault(c => c.Opacity > .05 && c.Opacity < .98);
            Require(card != null, "More page entry did not expose an intermediate card opacity");
            double before = card!.Opacity;
            w.OpenPage("home");
            Tick();
            Require(card.IsAttachedToVisualTree(), "old page vanished before the interrupted exit swap");
            Require(card.Opacity <= before + .05,
                $"interrupted exit jumped from {before:F3} back to {card.Opacity:F3}");
            WaitPage("启动游戏");
        }

        try
        {
            var surface = (Grid)w.Content!;
            if (motion)
            {
                var stages = new HashSet<int>();
                bool rebound = false;
                WaitFor(() =>
                {
                    if (surface.RenderTransform is not TransformGroup pose) return true;
                    if (surface.Opacity is > 0 and < 1)
                    {
                        stages.Add((int)(surface.Opacity*100));
                        if (surface.Opacity > .45) Capture("window-arrival");
                    }
                    rebound |= pose.Children[0] is RotateTransform { Angle: > 0 } &&
                        pose.Children[1] is TranslateTransform { Y: < 0 };
                    return false;
                }, "window entrance completion");
                Require(stages.Count > 1 && rebound, "window must fade and overshoot during entry");
            }
            Require(surface.Opacity == 1 && surface.RenderTransform == null, "residual window entry transform");
            WaitFor(() => Has("已阅读并同意"),"first-run prompt");
            Click(ButtonNamed("已阅读并同意"));
            WaitPage("启动游戏");
            if (launchOnly)
            {
                LaunchChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (versionOnly)
            {
                InstanceMotionChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                VersionFlowChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (crashOnly)
            {
                CrashNoticeChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (catalogOnly)
            {
                ResourceFilterUiChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                CatalogChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (savesOnly)
            {
                InstanceSaveChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (installersOnly)
            {
                InstallerPageChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (packOnly)
            {
                ResourcePackInstallChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (serverOnly)
            {
                ServerChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (horizonOnly)
            {
                HorizonChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (galleryOnly)
            {
                GalleryChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            WindowChromeChecks.CheckWindow(w,Require,"main window");
            Require(!Has("Java Edition") && !Has("其他客户端"),"dashboard remnants");
            CheckButton("启动游戏",30,426,260,54);
            CheckButton("版本选择",30,490,125,35);
            CheckButton("版本设置",165,490,125,35);
            CheckButton("启动",w.Width/2 - 121,20.5,32,27);
            Require(Visible<Image>().Any(i=>Math.Abs(i.Bounds.Width-56)<.01),"avatar overlay missing");
            Capture("home");
            if (modsOnly)
            {
                ResourceChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                HorizonChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                CatalogChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                VersionFlowChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (compactOnly)
            {
                CompactLaunchChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
                return;
            }
            if (!sidebarOnly) HomeBoardChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            if (homeOnly) return;
            SidebarChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            if (sidebarOnly) return;
            CheckBrand();
            ExtraChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            CheckHints();
            CheckScroll();
            CardMotionChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            RenderChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            CheckLoadingAnimation();
            LaunchChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            CompactLaunchChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            CheckHover();
            CheckPress();
            CheckClassicDialog();
            CheckLoginDialog();
            for (int i=0; i<3; i++)
            {
                Click(ButtonNamed("离线"));
                WaitFor(()=>Visible<ComboBox>().Where(c=>c.Name == "ComboName").Count()==1 && !Has("Demo"),"offline name entry");
                Pump(motion ? 220 : 16);
                Capture("offline");
                Click(ButtonNamed("正版"));
                WaitFor(()=>Has("Demo") && !Visible<ComboBox>().Where(c=>c.Name == "ComboName").Any(),"profile switch");
                Pump(motion ? 220 : 16);
            }
            VersionScanChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            CheckPickerMenu();
            Click(ButtonNamed("版本设置"));
            WaitPage("概览");
            Click(ButtonNamed("返回"));
            WaitPage("启动游戏");
            CheckPageTransition();
            CheckFold();
            var windowMode = Visible<ComboBox>().Single(x => x.Name == "ComboArgumentWindowType");
            foreach (var (index,value) in new[] { (2,3),(3,2),(1,0) })
            {
                windowMode.SelectedIndex = index;
                Require(LocalState.Load(root.FullName).WindowMode == value,"launch size preference");
            }
            Click(ButtonNamed("其他"));
            WaitPage("速度限制");
            var files = Visible<ComboBox>().Single(x => x.Name == "ComboDownloadSource");
            var versions = Visible<ComboBox>().Single(x => x.Name == "ComboDownloadVersion");
            var threads = Visible<Slider>().Single(x => x.Name == "SliderDownloadThread");
            var speed = Visible<Slider>().Single(x => x.Name == "SliderDownloadSpeed");
            Require(files.SelectedIndex == 1 && versions.SelectedIndex == 1 && threads.Value == 63 && speed.Value == 42,
                "WPF source, thread and speed defaults");
            Capture("download-settings");
            void CheckThumb(Slider slider)
            {
                var thumb = slider.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Thumb>().Single();
                var pos = thumb.TranslatePoint(default,slider)!.Value;
                var bounds = thumb.Bounds;
                Require(Math.Abs(bounds.Width-10) < 0.8 && Math.Abs(bounds.Height-10) < 0.8 &&
                    pos.Y >= 0 && pos.Y + bounds.Height <= slider.Bounds.Height + .5 &&
                    pos.X >= -.5 && pos.X + bounds.Width <= slider.Bounds.Width + .5 &&
                    Math.Abs(pos.Y + bounds.Height/2 - slider.Bounds.Height/2) < 1,
                    $"slider thumb clipped or misaligned {slider.Name} {bounds} {pos} in {slider.Bounds}");
            }
            CheckThumb(threads); CheckThumb(speed);
            var grip = threads.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Thumb>().Single();
            var where = Center(grip);
            w.MouseMove(where); w.MouseDown(where,MouseButton.Left);
            w.MouseMove(where + new Point(100,0)); Tick();
            w.MouseUp(where + new Point(100,0),MouseButton.Left); Pump(45);
            Require(threads.Value > 63,"download slider did not drag");
            CheckThumb(threads);
            speed.Value = 0;
            Pump(45);
            CheckThumb(speed);
            files.SelectedIndex = 2; versions.SelectedIndex = 0; threads.Value = 7; speed.Value = 14;
            WaitFor(() => LocalState.Load(root.FullName).DownloadSpeed == 14, "debounced download settings");
            Require(LocalState.Load(root.FullName) is { DownloadThreads:8, DownloadSpeed:14, DownloadSource:2, VersionSource:0 },
                "download settings did not persist");
            files.SelectedIndex = 1; versions.SelectedIndex = 1; threads.Value = 63; speed.Value = 42;
            CheckLanguageMenu();
            CheckMorePage();
            Click(ButtonNamed("启动"));
            WaitPage("启动游戏");
            CheckLanguageSwitching();
            ResourceChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            HorizonChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            CatalogChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            CheckInstallOptions();
            CheckInterruptedTransition();
            ServerChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            Click(ButtonNamed("资源"));
            WaitFor(()=>Has("资源条款"),"resource consent");
            Click(ButtonNamed("取消"));
            WaitFor(()=>!Has("资源条款"),"dismiss");
            Require(!File.Exists(Path.Combine(root.FullName,"resources-consent.v1")) && Has("启动游戏"),"cancel changed destination");
            InstanceMotionChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            NavigationRegressionChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            DownloadListChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            HomeChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            HelpChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            ExportChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            VersionFlowChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            SkinActionChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            AppearanceChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            GalleryChecks.Run(w,scale,motion,Capture,Pump,Click,Require);
            using var bitmap = w.CaptureRenderedFrame();
            Require(bitmap?.PixelSize.Width >= 830*scale,"headless render");
            int closed = 0;
            w.Closed += (_,_) => closed++;
            w.Close();
            if (motion)
            {
                Require(w.IsVisible && !surface.IsHitTestVisible, "window closed before its exit");
                w.Close();
                bool shrinking = false;
                WaitFor(() =>
                {
                    if (surface.Opacity is > 0 and < 1 && surface.RenderTransform is TransformGroup pose &&
                        pose.Children[0] is RotateTransform { Angle: > 0 } &&
                        pose.Children[1] is TranslateTransform { Y: > 0 } &&
                        pose.Children[2] is ScaleTransform { ScaleX: < 1, ScaleY: < 1 })
                    {
                        shrinking = true;
                        Capture("window-exit");
                    }
                    return !w.IsVisible;
                }, "window exit completion");
                Require(shrinking && surface.Opacity == 0, "exit animation was interrupted");
            }
            Require(closed == 1 && !w.IsVisible, "window close should complete once");
        }
        finally
        {
            if (w.IsVisible)
            {
                w.Close();
                if (w.IsVisible) Pump(300);
            }
            try
            {
                if (!string.IsNullOrWhiteSpace(captureDir))
                {
                    Directory.CreateDirectory(captureDir);
                    foreach (var (name,bitmap) in frames)
                    {
                        using var file = File.Create(Path.Combine(captureDir,$"{scale*100:0}-{name}.png"));
                        bitmap.Save(file,new PngBitmapEncoderOptions());
                    }
                }
            }
            finally
            {
                foreach (var frame in frames.Values) frame.Dispose();
                root.Delete(true);
            }
        }
    }
}
