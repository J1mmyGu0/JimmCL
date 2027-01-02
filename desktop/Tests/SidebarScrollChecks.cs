using System.Diagnostics;
using System.Net;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;
using JimmCL.Desktop.Navigation;

internal static class SidebarScrollChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":[]}""") });
    }

    internal static void Run(Action<bool,string> require)
    {
        foreach (double scale in new[] { 1d, 1.5 })
            foreach (bool glass in new[] { true, false }) Check(scale,glass,require);
    }

    static void Check(double scale,bool glass,Action<bool,string> require)
    {
        var data = Directory.CreateTempSubdirectory("JimmCL-sidebar-");
        var settings = new DesktopSettings
        {
            Language = "zh-CN", Root = data.CreateSubdirectory("game").FullName, LegacyFoldersScanned = true,
            Animations = false, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
            HomeCards = [new("playtime"),new("launches")]
        };
        if (glass)
        {
            var theme = MainWindow.BuiltInAppearance(true,true,18);
            settings.CommunityTheme = theme;
            settings.WindowShape = theme.WindowShape!;
        }
        foreach (var consent in new[] { MainWindow.LauncherConsentFileName,"resources-consent.v1" })
            File.WriteAllBytes(Path.Combine(data.FullName,consent),[1]);
        var window = new MainWindow(data.FullName,settings,new Offline());
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.SetRenderScaling(scale);
        string tag = $"sidebar-scroll-{scale*100:0}-{(glass ? "glass" : "plain")}";
        void Pump(int milliseconds = 50)
        {
            var timer = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(3);
            } while (timer.ElapsedMilliseconds < milliseconds);
        }
        T Named<T>(string name) where T:Control => window.GetVisualDescendants().OfType<T>()
            .Single(c => c.IsEffectivelyVisible && c.Name == name);
        Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),window)!.Value;
        void Click(Button button)
        {
            var p = Center(button);
            window.MouseMove(p); window.MouseDown(p,MouseButton.Left); window.MouseUp(p,MouseButton.Left);
            Pump();
        }
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key,RawInputModifiers.None);
            window.KeyReleaseQwerty(key,RawInputModifiers.None);
            Pump();
        }
        void Capture(string stage)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length:>0 } output) return;
            Directory.CreateDirectory(output);
            using var image = window.CaptureRenderedFrame()!;
            using var stream = File.Create(Path.Combine(output,$"{tag}-{stage}.png"));
            image.Save(stream,new PngBitmapEncoderOptions());
        }
        try
        {
            window.Show(); Pump(120);
            // Keep the real resource menu, but supply a local catalog to the download page.
            var cache = (Dictionary<string,Control>)typeof(MainWindow).GetField("cached",
                BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            cache["install"] = window.DownloadVersionPage(_ => Task.FromResult<IReadOnlyList<GameVersion>>(
                [new("1.21.4","release"),new("1.21.3","release")]));
            window.InstallerListFixture = (page, _) => Task.FromResult<InstallerGroup[]>(
                [new("1.12", [new("1.12.2","测试版","liteloader-installer-1.12.2-00-SNAPSHOT.jar",
                    ["https://installer.invalid/liteloader.jar"],Icon:"Blocks/Egg")])]);
            window.OpenPage("install"); Pump(120);
            var first = Named<Button>("NavigationItem_install");
            var last = Named<Button>("NavigationItem_liteloader");
            var skin = Named<Button>("NavigationItem_skins");
            var installer = Named<Button>("NavigationItem_optifine");
            require(skin.Bounds.Bottom < installer.Bounds.Top && installer.Bounds.Top < last.Bounds.Top,
                $"{tag} existing resources stay above the installer group");
            var menu = last.GetVisualAncestors().OfType<ScrollViewer>().First();
            var pane = Named<Grid>("SidebarPane");
            Control frame = glass ? Named<Border>("FloatingSidebarFrame") : pane;
            require(window.GlassFinish == glass && Math.Abs(window.RenderScaling-scale) < .01 &&
                window.Bounds.Height <= window.MinHeight + 1 && menu.Extent.Height > menu.Viewport.Height,
                $"{tag} minimum height overflows the resource list");
            void CheckBottom(string stage)
            {
                double bottom = last.TranslatePoint(new Point(0,last.Bounds.Height),frame)!.Value.Y;
                double gap = frame.Bounds.Height - bottom;
                double remaining = menu.Extent.Height - menu.Viewport.Height - menu.Offset.Y;
                require(gap >= 5 && Math.Abs(remaining) < 1 && last.IsEffectivelyEnabled,
                    $"{tag}-{stage} last item clears frame, gap={gap}, remaining={remaining}, extent={menu.Extent.Height}, viewport={menu.Viewport.Height}");
                var bar = menu.GetTemplateDescendants().OfType<ScrollBar>()
                    .Single(c => c.Orientation == Avalonia.Layout.Orientation.Vertical);
                if (glass)
                {
                    require(bar.Opacity == 0 && bar.Bounds.Width <= .5 && !bar.IsHitTestVisible && !bar.Focusable,
                        $"{tag}-{stage} no visible or interactive scrollbar, opacity={bar.Opacity}, width={bar.Bounds.Width}");
                }
                else
                {
                    require(bar.IsEffectivelyVisible && bar.Opacity > 0 && bar.Bounds.Width >= 7 && bar.IsHitTestVisible,
                        $"{tag}-{stage} keep the normal scrollbar visible and interactive");
                    double right = bar.TranslatePoint(new Point(bar.Bounds.Width,0),frame)!.Value.X;
                    require(right <= frame.Bounds.Width+.5,$"{tag}-{stage} scrollbar stays inside the frame, overhang={right-frame.Bounds.Width}");
                }
            }
            foreach (bool compact in new[] { false,true })
            {
                string stage = compact ? "compact" : "expanded";
                if (compact)
                {
                    first.Focus(NavigationMethod.Tab);
                    Key(PhysicalKey.Space);
                    Click(Named<Button>("BtnToggleSidebar"));
                }
                require((pane.Bounds.Width == 72) == compact,$"{tag}-{stage} menu width");
                menu.ScrollToHome(); Pump();
                var point = Center(menu);
                window.MouseMove(point);
                // Exercise the full menu even as new resource groups increase its height.
                int limit = (int)Math.Ceiling(menu.Extent.Height/25);
                for (int i = 0; i < limit && menu.Offset.Y + menu.Viewport.Height < menu.Extent.Height - .5; ++i)
                    window.MouseWheel(point,new Vector(0,-1),RawInputModifiers.None);
                Pump(120);
                Capture(stage+"-wheel");
                CheckBottom(stage+"-wheel");
                if (!compact)
                {
                    Click(Named<Button>("BtnToggleSidebar"));
                    Click(Named<Button>("BtnToggleSidebar"));
                    CheckBottom("unchanged-selection");
                }
                int clicks = 0;
                void Received(object? sender,Avalonia.Interactivity.RoutedEventArgs e) => clicks++;
                last.Click += Received;
                Click(last);
                last.Click -= Received;
                require(clicks == 1 && last.Classes.Contains("current"),$"{tag}-{stage} last item opens by pointer");
                require(window.GetVisualDescendants().OfType<MyCard>().Any(c => c.Name == "InstallerGroup" && c.IsEffectivelyVisible),
                    $"{tag}-{stage} last menu item mounted its installer versions");
                Capture(stage);
                last.Focus();
                Key(PhysicalKey.Home);
                require(first.IsFocused && menu.Offset.Y < 1,$"{tag}-{stage} Home moves focus to the first item");
                Key(PhysicalKey.Space);
                require(first.Classes.Contains("current"),$"{tag}-{stage} keyboard activates first item");
                Key(PhysicalKey.PageDown);
                require(menu.Offset.Y > 0,$"{tag}-{stage} Page Down scrolls the menu");
                menu.ScrollToHome(); Pump();
                Key(PhysicalKey.End);
                CheckBottom(stage+"-end");
                Key(PhysicalKey.Space);
                require(last.IsFocused && last.Classes.Contains("current"),$"{tag}-{stage} keyboard can activate last item");
            }
            Click(Named<Button>("BtnToggleSidebar"));
            CheckBottom("restored");
            window.OpenPage("language"); Pump();
            var settingsScroll = Named<Button>("NavigationItem_language").GetVisualAncestors().OfType<ScrollViewer>().First();
            require(ReferenceEquals(menu,settingsScroll) && menu.Offset.Y == 0,
                $"{tag} short settings group returns to the top");
            window.OpenPage("liteloader"); Pump();
            var restored = Named<Button>("NavigationItem_liteloader");
            require(restored.Classes.Contains("current") && restored.TranslatePoint(new Point(0,restored.Bounds.Height),frame)!.Value.Y
                <= frame.Bounds.Height-5,$"{tag} direct navigation reveals the selected row below the fold");
        }
        finally { window.Close(); Pump(); data.Delete(true); }
    }
}
