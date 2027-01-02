#if !JIMMCL_ONLINE_ONLY
using System.Diagnostics;
using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class LoginStripChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> check)
    {
        double clock = 0;
        try
        {
            MainWindow.GlassReducedMotionFixture = () => false;
            MainWindow.NavigationClockFixture = () => clock;
            foreach (bool glass in new[] { false,true })
            {
                Exercise(glass,1,"en-US");
                Exercise(glass,1.5,"zh-CN");
            }
        }
        finally
        {
            MainWindow.GlassReducedMotionFixture = null;
            MainWindow.NavigationClockFixture = null;
        }

        void Exercise(bool glass,double scale,string language)
        {
            var dir = Directory.CreateTempSubdirectory("jimmcl-login-tabs-");
            var settings = new DesktopSettings
            {
                Language = language, Root = Directory.CreateDirectory(Path.Combine(dir.FullName,"game")).FullName,
                Animations = false, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false,
                UpdateSnapshot = false, PreferMicrosoft = false, OfflineName = "Player", Version = "Test-1",
                HomeCards = [new("playtime"),new("launches")]
            };
            if (glass)
            {
                var preset = MainWindow.BuiltInAppearance(true,true,18);
                settings.RoundedLayout = true;
                settings.CommunityTheme = preset;
                settings.WindowShape = preset.WindowShape!;
            }
            var version = Directory.CreateDirectory(Path.Combine(settings.Root,"versions","Test-1")).FullName;
            File.WriteAllText(Path.Combine(version,"Test-1.json"),"""{"id":"Test-1","type":"release","libraries":[]}""");
            File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
            var w = new MainWindow(dir.FullName,settings,new Offline()) { Width = 831, Height = 555 };
            w.SetRenderScaling(scale);
            T Find<T>(string id) where T:Control => w.GetVisualDescendants().OfType<T>().Single(c => c.IsEffectivelyVisible && c.Name == id);
            Button Tab(string id) => Find<Button>(id);
            Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),w)!.Value;
            void Tick(double advance)
            {
                Dispatcher.UIThread.RunJobs();
                clock += advance;
                w.InvalidateVisual();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
            }
            void Settle(int ms = 300)
            {
                var timer = Stopwatch.StartNew();
                do { Tick(16); Thread.Sleep(4); } while (timer.ElapsedMilliseconds < ms);
            }
            void Hover(Button b) { w.MouseMove(Center(b)); Tick(0); }
            void Click(Button b)
            {
                var p = Center(b);
                w.MouseMove(p);
                w.MouseDown(p,MouseButton.Left);
                w.MouseUp(p,MouseButton.Left);
                Tick(0);
            }
            void Aligned(Button b,bool compact = false)
            {
                check(b.Classes.Contains("current"),b.Name + " is selected");
                if (!glass) return;
                var lens = Find<MainWindow.GlassMenuIndicator>(compact ? "GlassCompactLoginCapsule" : "GlassLoginCapsule");
                var p = b.TranslatePoint(default,lens)!.Value;
                check(Math.Abs(p.X-lens.Marker.X)<.1 && Math.Abs(p.Y-lens.Marker.Y)<.1 &&
                    Math.Abs(lens.Marker.Width-b.Bounds.Width)<.1 && Math.Abs(lens.Marker.Height-b.Bounds.Height)<.1,
                    $"{b.Name} lens matches its hit area {lens.Marker} at {p}");
            }
            try
            {
                w.Show();
                Settle(240);
                var offline = Tab("OfflineLoginTab");
                var toggle = Tab("BtnToggleSidebar");
                var ms = Tab("MicrosoftLoginTab");
                var provider = Tab("ExternalLoginTab");
                var tabs = new[] { ms,offline,provider };
                var text = provider.GetVisualDescendants().OfType<TextBlock>().Single();
                bool MenuOpen() => w.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "CompactLoginMenu" && b.IsEffectivelyVisible);
                void WidePanel(Button selected)
                {
                    Aligned(selected);
                    check(tabs.All(b => b.IsEffectivelyVisible) && Center(ms).X < Center(offline).X &&
                        Center(offline).X < Center(provider).X,"expanded panel keeps three fixed, independent choices");
                }
                string? captures = Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR");
                int index = 0;
                var film = scale == 1.5 ? Environment.GetEnvironmentVariable("JIMMCL_LOGIN_FRAMES") : null;
                void Save(string path)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var bmp = w.CaptureRenderedFrame()!;
                    using var file = File.Create(path);
                    bmp.Save(file,new PngBitmapEncoderOptions());
                }
                void Shot(string name)
                {
                    if (scale == 1.5 && !string.IsNullOrEmpty(captures))
                        Save(Path.Combine(captures,(glass ? "glass-" : "normal-")+name+".png"));
                }
                void Record(int frames)
                {
                    if (string.IsNullOrEmpty(film)) { Tick(40); Tick(frames*40); return; }
                    for (int n=0; n<frames; n++)
                    {
                        var timer = Stopwatch.StartNew();
                        Tick(40);
                        Save(Path.Combine(film,glass ? "glass" : "normal",$"frame-{index++:000}.png"));
                        Thread.Sleep(Math.Max(0,40-(int)timer.ElapsedMilliseconds));
                    }
                }
                WidePanel(offline);
                settings.Animations = true;
                Hover(provider); Tick(40);
                var early = provider.Bounds.Width;
                Tick(80);
                check(early > 32 && early < provider.Bounds.Width && text.Opacity is > 0 and < 1 &&
                    !settings.PreferProvider,"expanded panel retains independent title hover");
                Tick(240);
                check(text.Opacity == 1 && provider.TranslatePoint(new Point(provider.Bounds.Width,0),w)!.Value.X + 6
                    <= toggle.TranslatePoint(default,w)!.Value.X,"provider avoids the collapse button");
                Click(provider); Settle(); Tick(260);
                WidePanel(provider);
                check(Find<TextBox>("ProviderServer").Text == "" && settings.PreferProvider,"switch to provider");
                w.MouseMove(new Point(500,140)); Settle(); Tick(300);
                WidePanel(provider);
                check(text.Opacity == 0 && tabs.All(b => b.Bounds.Width == 32),"leaving the panel preserves all three icons");
                settings.Animations = false;
                Click(offline); Settle(100);
                w.MouseMove(new Point(500,140)); Settle(100);
                WidePanel(offline);
                Shot("expanded");
                Click(toggle); Settle(100);
                settings.Animations = true;
                var trigger = Tab("CompactLoginMode");
                bool Choice(Button b) => b.Name is "CompactMicrosoft" or "CompactOffline" or "CompactProvider";
                void Closed(string caption)
                {
                    check(!MenuOpen() && !w.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && Choice(b)) &&
                        AutomationProperties.GetName(trigger) == caption && trigger.IsEffectivelyVisible &&
                        trigger.Bounds is { Width:37, Height:34 },"single closed login icon: " + caption);
                    Aligned(trigger,true);
                }
                void Menu(string selected)
                {
                    var border = Find<Border>("CompactLoginMenu");
                    var list = border.GetVisualDescendants().OfType<Button>().Where(Choice).OrderBy(b => Center(b).X).ToArray();
                    check(list.Length == 3 && list[1].Name == selected && list[1].Classes.Contains("current") &&
                        list.All(b => Math.Abs(Center(b).Y-Center(trigger).Y)<2 &&
                            !b.GetVisualDescendants().OfType<TextBlock>().Any(t => !string.IsNullOrEmpty(t.Text))) &&
                        Center(list[0]).X > Center(trigger).X + 56 && Center(list[2]).X < w.Width - 24,
                        $"three icon-only choices in one row beside {Center(trigger)}; menu at {Center(border)}, current {selected}");
                }
                var labels = tabs.Select(b => AutomationProperties.GetName(b)!).ToArray();
                var external = language == "en-US" ? "External sign-in" : "外置登录";
                w.MouseMove(new Point(520,355)); Tick(260);
                Closed(labels[1]);
                Shot("closed");
                Record(8); Hover(trigger); Record(6);
                Closed(labels[1]);
                Click(trigger); Record(8);
                Menu("CompactOffline");
                Shot("open");
                Hover(Tab("CompactMicrosoft")); Record(6);
                Click(Tab("CompactMicrosoft")); Record(13);
                Closed(labels[0]);
                Click(trigger); Record(10); Menu("CompactMicrosoft");
                Hover(Tab("CompactProvider")); Record(6);
                Click(Tab("CompactProvider")); Record(13); Closed(external);
                Click(trigger); Record(10); Menu("CompactProvider");
                Hover(Tab("CompactOffline")); Record(6);
                Click(Tab("CompactOffline")); Record(14); Closed(labels[1]);
                Settle();
                Click(trigger); Tick(250); Tick(250);
                w.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
                Settle(80); Closed(labels[1]);
                Click(trigger); Tick(200); Tick(200);
                var outside = new Point(525,220);
                w.MouseMove(outside); w.MouseDown(outside,MouseButton.Left); w.MouseUp(outside,MouseButton.Left);
                Settle(80); Closed(labels[1]);
                settings.Animations = false;
                Click(trigger); Settle(50); Menu("CompactOffline");
                Click(Tab("CompactProvider")); Settle(75); Closed(external);
                Click(toggle); Settle(120); WidePanel(provider);
                check(Find<TextBox>("ProviderServer").IsVisible,"compact choice synchronizes to the expanded form");

                // Use a local test profile for both presentations of the same account actions.
                settings.Microsoft = true;
                settings.ProfileIssuer = JimmCL.Desktop.Game.Accounts.Client;
                settings.ProfileName = "Demo";
                Click(ms); Settle(120);
                void CheckTray(Border tray)
                {
                    var actions = tray.GetVisualDescendants().OfType<Button>().ToArray();
                    check(tray.CornerRadius == new CornerRadius(glass ? 15 : 5) &&
                        Math.Abs(tray.Bounds.Height - 30) < 1 && actions.Length == 3 &&
                        actions.All(b => b.Bounds is { Width: 24, Height: 24 } &&
                            b.Presenter?.CornerRadius == new CornerRadius(glass ? 12 : 3)),
                        $"account tray and its three hit targets at {scale}x, glass={glass}");
                    Hover(actions[1]); Settle(130);
                    check(actions[1].IsPointerOver && tray.Opacity == 1 && tray.IsHitTestVisible,
                        "the middle account action remains reachable");
                }
                if (glass && scale == 1.5)
                {
                    // Exercise the light tray over dark acrylic as well as the opaque headless fallback.
                    var backdrop = Find<JimmCL.Desktop.Themes.LiquidBackdrop>("LiquidWindowBackground");
                    ((Grid)backdrop.Parent!).Background = Brush.Parse("#1C1D20");
                    var material = settings.CommunityTheme!.WindowMaterial!;
                    backdrop.Configure(null,settings.Theme,material,
                        MainWindow.WindowBackdropOpacity(material,WindowTransparencyLevel.AcrylicBlur));
                }
                var expanded = Find<Border>("AccountTray");
                w.MouseMove(Center(expanded)); Settle(100);
                CheckTray(expanded);
                Shot("account-expanded-hover");
                w.MouseMove(Center(expanded) - new Point(0,40)); Settle(120);
                Shot("account-expanded");
                Click(toggle); Settle(120);
                Click(Tab("CompactAccountOptions")); Settle(120);
                CheckTray(Find<Border>("CompactAccountTray"));
                Shot("account-compact");
                w.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
                Settle(75);
                Click(toggle); Settle(120);
                Click(provider); Settle(120);
                if (glass)
                {
                    settings.Animations = true;
                    MainWindow.GlassReducedMotionFixture = () => true;
                    Click(toggle); Settle(80);
                    Click(trigger); Tick(0); Menu("CompactProvider");
                    check(Find<Border>("CompactLoginMenu").Opacity == 1,"reduced motion opens instantly");
                    Click(Tab("CompactMicrosoft")); Tick(0); Closed(labels[0]);
                }
            }
            finally
            {
                settings.Animations = false;
                w.Close();
                Settle(40);
                MainWindow.GlassReducedMotionFixture = () => false;
                dir.Delete(true);
            }
        }
    }
}
#endif
