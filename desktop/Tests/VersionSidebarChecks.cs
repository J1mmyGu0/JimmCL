using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class VersionSidebarChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> require)
    {
        var data = Directory.CreateTempSubdirectory("JimmCL-");
        var previousClock = MainWindow.NavigationClockFixture;
        var previousMotion = MainWindow.GlassReducedMotionFixture;
        double clock = 0;
        MainWindow? host = null;
        try
        {
            string MakeGame(string name,string id)
            {
                string game = data.CreateSubdirectory(name).FullName;
                string folder = Directory.CreateDirectory(Path.Combine(game,"versions",id)).FullName;
                File.WriteAllBytes(Path.Combine(folder,id+".json"),JsonSerializer.SerializeToUtf8Bytes(new
                {
                    id, type = "release", mainClass = "net.minecraft.client.main.Main", libraries = Array.Empty<object>()
                }));
                return game;
            }
            const string first = "日常生存", second = "建筑世界";
            string a = MakeGame(first,"1.21.4"), b = MakeGame(second,"1.21.8");
            File.WriteAllBytes(Path.Combine(data.FullName,MainWindow.LauncherConsentFileName),[1]);
            // A local, non-executable marker satisfies FindLauncher before the
            // platform registry or the user's application folders are consulted.
            string marker = Path.Combine(data.FullName,"lunarclient.fixture");
            File.WriteAllBytes(marker,[]);
            File.WriteAllBytes(Path.Combine(data.FullName,"clients-settings.json"),
                JsonSerializer.SerializeToUtf8Bytes(new { lunarLauncher = marker }));
            var theme = MainWindow.BuiltInAppearance(true,true,18);
            var settings = new DesktopSettings
            {
                Language = "zh-CN", Root = a, Folders = [a,b], Version = "1.21.4", LegacyFoldersScanned = true,
                Animations = false, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
                Theme = 42, RoundedLayout = true, LayoutRadius = 18, CommunityTheme = theme, WindowShape = theme.WindowShape!,
                HomeCards = [new("playtime"),new("launches")]
            };
            MainWindow.GlassReducedMotionFixture = () => false;
            MainWindow.NavigationClockFixture = () => clock;
            var window = host = new MainWindow(data.FullName,settings,new Offline()) { Width = 920, Height = 585 };
            window.SetRenderScaling(1.5);
            IEnumerable<T> Visible<T>() where T : Control =>
                window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            T Named<T>(string name) where T : Control => Visible<T>().Single(c => c.Name == name);
            Button Side(string name) => Named<ScrollViewer>("PanVersionLeft").GetVisualDescendants().OfType<Button>()
                .Single(x => x.Classes.Contains("side") && AutomationProperties.GetName(x) == name);
            Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),window)!.Value;
            void Frame(int ms = 16)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                clock += ms;
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Thread.Sleep(3);
            }
            void Pump(int ms = 90)
            {
                var timer = Stopwatch.StartNew();
                double start = clock;
                do { Frame(); } while (timer.ElapsedMilliseconds < ms || clock - start < ms);
            }
            void Wait(Func<bool> ready,string reason)
            {
                var timer = Stopwatch.StartNew();
                while (!ready() && timer.ElapsedMilliseconds < 5000) Frame();
                require(ready(),reason);
            }
            void Capture(string name)
            {
                if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } output) return;
                Directory.CreateDirectory(output);
                using var image = window.CaptureRenderedFrame()!;
                using var file = File.Create(Path.Combine(output,"version-sidebar-"+name+".png"));
                image.Save(file,new PngBitmapEncoderOptions());
            }
            void Click(Button button)
            {
                var point = Center(button);
                window.MouseMove(point);
                window.MouseDown(point,MouseButton.Left);
                window.MouseUp(point,MouseButton.Left);
            }
            void Leave() { window.MouseMove(new Point(810,500)); Pump(240); }
            MainWindow.GlassMenuIndicator Capsule(string prefix) => Named<MainWindow.GlassMenuIndicator>(prefix+"Capsule");
            void Aligned(string prefix,Button button)
            {
                var lens = Capsule(prefix);
                var p = button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),lens)!.Value;
                require(button.Classes.Contains("current") && !lens.IsHitTestVisible &&
                    Math.Abs(lens.Marker.Center.X-p.X) < 1 && Math.Abs(lens.Marker.Center.Y-p.Y) < 1 &&
                    lens.Marker.Width > 0 && lens.Marker.Width < button.Bounds.Width &&
                    Math.Abs(lens.Marker.Height - (button.Bounds.Height-4)) < 1,
                    prefix+" capsule centered on the selected row");
            }
            void Glide(string prefix,string from,string to)
            {
                var target = Side(to);
                var lens = Capsule(prefix);
                Aligned(prefix,Side(from));
                double start = lens.Marker.Center.Y, height = lens.Marker.Height;
                double end = target.TranslatePoint(new Point(0,target.Bounds.Height/2),lens)!.Value.Y;
                Click(target);
                Frame(0);
                double last = 0;
                int steps = 0;
                bool stretched = false;
                for (int i = 0; i < 16; i++)
                {
                    Frame(32);
                    double fraction = (lens.Marker.Center.Y - start)/(end - start);
                    require(fraction >= last - .01 && fraction <= 1.01, prefix+" travels toward the clicked row without reversing");
                    if (fraction is > .01 and < .99 && fraction - last > .01) steps++;
                    stretched |= lens.Marker.Height > height + 1;
                    last = fraction;
                }
                require(steps >= 3 && stretched, $"{prefix} rendered intermediate stretched frames ({steps})");
                Leave();
                Aligned(prefix,target);
            }
            void Collapse(string prefix,string active)
            {
                var pane = Named<Grid>("SidebarPane");
                var backdrop = pane.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FloatingSidebarFrame");
                var toggle = Named<Button>("BtnToggleSidebar");
                double previous = pane.Bounds.Width;
                int steps = 0;
                Click(toggle);
                window.MouseMove(new Point(810,500));
                for (int i = 0; i < 16; i++)
                {
                    // Headless input can drain the first renders while the fixture
                    // clock is frozen. Request a paint for each simulated tick.
                    toggle.InvalidateVisual();
                    Frame();
                    double width = pane.Bounds.Width;
                    require(width <= previous + .01 && width >= 71 && backdrop.IsEffectivelyVisible &&
                        Math.Abs(backdrop.Bounds.Width + backdrop.Margin.Left + backdrop.Margin.Right - width) < 1,
                        prefix+" floating background follows the shrinking pane");
                    if (width > 73 && width < previous - .5) steps++;
                    previous = width;
                }
                require(steps >= 3 && Math.Abs(pane.Bounds.Width-72) < 1 &&
                    Math.Abs(backdrop.Bounds.Width-56) < 1, prefix+" floating pane finishes collapsing");
                Pump(80);
                var row = Side(active);
                var left = Named<ScrollViewer>("PanVersionLeft");
                require(Math.Abs(left.Bounds.Width-72) < 1 && Math.Abs(Center(row).X-Center(left).X) < 1 &&
                    !row.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible),
                    prefix+" collapses to a centered icon rail");
                Aligned(prefix,row);
            }
            void FolderSymbol(Button row,bool gear)
            {
                var icons = row.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible &&
                    c.Name is "VersionFolderGear" or "VersionFolderIcon").ToArray();
                require(icons.Length == 1 && icons[0].Name == (gear ? "VersionFolderGear" : "VersionFolderIcon") &&
                    Math.Abs(Center(icons[0]).X-Center(row).X) < 1 && Math.Abs(Center(icons[0]).Y-Center(row).Y) < 1 &&
                    !Visible<Button>().Any(c => c.Name == "VersionFolderOptions"),
                    "compact folder row shows one centered "+(gear ? "gear" : "folder"));
            }
            window.Show(); Pump(240);
            window.OpenPage("instance"); Pump(180);
            require(window.GlassFinish && Math.Abs(window.RenderScaling-1.5) < .01,"glass version sidebar at 150%");
            settings.Animations = true;
            Glide("GlassInstance","概览","设置");
            Pump(450); Capture("instance");
            Collapse("GlassInstance","设置");
            Glide("GlassInstance","设置","概览");
            var icon = Side("概览").GetVisualDescendants().OfType<PathIcon>().Single(x => x.IsEffectivelyVisible);
            require(Math.Abs(Center(icon).X-Center(Side("概览")).X) < 1,"compact instance icon is centered");
            Pump(450); Capture("instance-compact");

            settings.Animations = false;
            window.OpenPage("instances");
            Wait(() => Visible<TextBlock>().Any(t => t.Text == "1.21.4") &&
                Visible<Control>().Any(c => c.Name == "GlassFoldersCapsule"), "isolated version picker loaded");
            Pump();
            settings.Animations = true;
            Glide("GlassFolders",first,second);
            Wait(() => settings.Root == b && settings.Version == "1.21.8" &&
                Visible<TextBlock>().Any(t => t.Text == "1.21.8"),"second folder's version list loaded");
            Pump(450); Capture("folders");
            Collapse("GlassFolders",second);
            var active = Side(second);
            var inactive = Side(first);
            FolderSymbol(active,false); FolderSymbol(inactive,false);
            Capture("folders-compact");
            window.MouseMove(Center(inactive)); Pump(250);
            require(inactive.IsPointerOver,"the unselected folder receives hover");
            FolderSymbol(inactive,false); FolderSymbol(active,false);
            window.MouseMove(Center(active)); Pump(250);
            FolderSymbol(active,true);
            require(ToolTip.GetTip(active) as string == "文件夹设置","selected folder advertises its options");
            Capture("gear");
            Click(active);
            Wait(() => active.ContextMenu?.IsOpen == true,"clicking the gear opens the folder's context menu");
            active.ContextMenu!.Close();
            Wait(() => !active.ContextMenu.IsOpen,"folder menu closes");
            Leave();
            FolderSymbol(active,false);
            require(settings.Root == b && ToolTip.GetTip(active) as string == second+"\n"+b,
                "leaving restores the selected folder without changing the instance");
            Glide("GlassFolders",second,first);
            require(settings.Root == a && settings.Version == "1.21.4","compact selection switches folders");
            FolderSymbol(inactive,false);
            window.MouseMove(Center(inactive)); Pump(250);
            FolderSymbol(inactive,true); FolderSymbol(active,false);
        }
        finally
        {
            host?.Close();
            Dispatcher.UIThread.RunJobs();
            MainWindow.NavigationClockFixture = previousClock;
            MainWindow.GlassReducedMotionFixture = previousMotion;
            data.Delete(true);
        }
    }
}
