using System.Diagnostics;
using System.Text.Json;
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

internal static class GlassButtonChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    static void Wallpaper(DirectoryInfo data)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(1440,960));
        using (var dc = bitmap.CreateDrawingContext())
        {
            void Layer(string shape,string top,string bottom) => dc.DrawGeometry(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(.3,0,RelativeUnit.Relative),
                EndPoint = new RelativePoint(.6,1,RelativeUnit.Relative),
                GradientStops = [new(Color.Parse(top),0),new(Color.Parse(bottom),1)]
            },null,Geometry.Parse(shape));
            Layer("M0 0 H1440 V960 H0 Z","#6599D7","#E1F6FF");
            Layer("M0 530 Q220 280 480 490 T940 420 T1440 380 V960 H0 Z","#9FCFEB","#C0DBF8");
            Layer("M0 630 Q310 370 670 640 T1440 520 V960 H0 Z","#689ED6","#AFD3F5");
            Layer("M0 740 Q180 590 470 770 T1030 720 T1440 660 V960 H0 Z","#496FB4","#7AACD8");
        }
        using var output = File.Create(Path.Combine(data.CreateSubdirectory("Pictures").FullName,"sky.png"));
        bitmap.Save(output,new PngBitmapEncoderOptions());
    }

    internal static void Run(Action<bool,string> require)
    {
        var data = Directory.CreateTempSubdirectory("jimmcl-glass-buttons-");
        MainWindow? host = null;
        try
        {
            Wallpaper(data);
            File.WriteAllBytes(Path.Combine(data.FullName,MainWindow.LauncherConsentFileName),[1]);
            string marker = Path.Combine(data.FullName,"lunarclient.fixture");
            File.WriteAllBytes(marker,[]);
            File.WriteAllBytes(Path.Combine(data.FullName,"clients-settings.json"),
                JsonSerializer.SerializeToUtf8Bytes(new { lunarLauncher = marker }));
            string game = data.CreateSubdirectory("game").FullName;
            string version = Directory.CreateDirectory(Path.Combine(game,"versions","1.21.4")).FullName;
            File.WriteAllText(Path.Combine(version,"1.21.4.json"),
                """{"id":"1.21.4","type":"release","mainClass":"net.minecraft.client.main.Main","libraries":[]}""");
            var settings = new DesktopSettings
            {
                Language = "zh-CN", Root = game, Folders = [game], LegacyFoldersScanned = true, Version = "1.21.4",
                OfflineName = "Alex", PreferMicrosoft = false, Theme = 42, RoundedLayout = true, LayoutRadius = 18,
                Animations = false, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
                HomeCards = [new("friends"),new("shortcuts"),new("launches")]
            };
            var window = host = new MainWindow(data.FullName,settings,new Offline()) { Width = 936, Height = 624 };
            var away = new Point(165,26);
            var baseline = new Dictionary<string,(Color Fill,Color? Edge)>();
            IEnumerable<T> Visible<T>() where T : Control =>
                window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            Button Named(string name) => Visible<Button>().Single(b => b.Name == name);
            Button Labeled(string text) => Visible<Button>().Single(b => b.Content as string == text);
            Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),window)!.Value;
            void Pump(int ms = 60)
            {
                var timer = Stopwatch.StartNew();
                do
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(3);
                } while (timer.ElapsedMilliseconds < ms);
            }
            void Wait(Func<bool> ready,string message)
            {
                var timer = Stopwatch.StartNew();
                do { Pump(20); } while (!ready() && timer.ElapsedMilliseconds < 5000);
                require(ready(),message);
                Pump();
            }
            void Capture(string name)
            {
                if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } output) return;
                Directory.CreateDirectory(output);
                using var image = window.CaptureRenderedFrame()!;
                using var file = File.Create(Path.Combine(output,"glass-buttons-"+name+"-150.png"));
                image.Save(file,new PngBitmapEncoderOptions());
            }
            static Control[] Rims(Button button) => button.GetVisualDescendants().OfType<Control>()
                .Where(c => c.Name == "GlassButtonRim" && c.IsEffectivelyVisible).ToArray();
            void Check(Button button,string label)
            {
                var face = button.Presenter!;
                var rims = Rims(button);
                require(button.Bounds.Width > 0 && button.Bounds.Height > 0 && face.CornerRadius == button.CornerRadius,
                    label+" keeps a sized presenter with matching corners");
                if (window.GlassFinish)
                {
                    require(face.Background is IGradientBrush gradient && gradient.GradientStops.Count >= 2 &&
                        gradient.GradientStops.Min(s => s.Color.A) < 100 && gradient.GradientStops.All(s => s.Color.A < 255),
                        label+" has a translucent gradient on the rendered button");
                    require(rims.Length == 1 && !rims[0].IsHitTestVisible &&
                        Math.Abs(rims[0].Bounds.Width-button.Bounds.Width) < 1 &&
                        Math.Abs(rims[0].Bounds.Height-button.Bounds.Height) < 1,
                        label+" has one full-size, non-interactive glass rim");
                    return;
                }
                require(rims.Length == 0 && face.Background is ISolidColorBrush,label+" uses the normal solid fill");
                var style = (((ISolidColorBrush)face.Background!).Color,(face.BorderBrush as ISolidColorBrush)?.Color);
                if (!baseline.TryAdd(label,style)) require(baseline[label] == style,label+" restores its original fill and edge");
            }
            void Feedback(Button target)
            {
                static Color[] ColorsOf(Button b) => b.Presenter?.Background switch
                {
                    IGradientBrush gradient => gradient.GradientStops.Select(s => s.Color).ToArray(),
                    ISolidColorBrush solid => [solid.Color],
                    _ => []
                };
                var start = ColorsOf(target);
                var bounds = target.Bounds;
                var center = Center(target);
                window.MouseMove(center); Pump();
                var hover = ColorsOf(target);
                require(target.IsPointerOver && hover.Length > 0 && !hover.SequenceEqual(start),"glass hover changes the visible tint");
                window.MouseDown(center,MouseButton.Left); Pump();
                var down = ColorsOf(target);
                require(target.IsPressed && down.Length > 0 && !down.SequenceEqual(hover) && target.Bounds == bounds,
                    "press changes the visible tint without changing layout");
                window.MouseMove(away); window.MouseUp(away,MouseButton.Left); Pump();
                require(!target.IsPointerOver && !target.IsPressed && ColorsOf(target).SequenceEqual(start),
                    "releasing outside the version picker restores the idle glass");
            }
            void Toggle(bool compact)
            {
                var point = Center(Named("BtnToggleSidebar"));
                window.MouseMove(point);
                window.MouseDown(point,MouseButton.Left);
                window.MouseUp(point,MouseButton.Left);
                window.MouseMove(away);
                Wait(() => Visible<Button>().Any(b => b.Name == "CompactLaunchGame") == compact &&
                    Visible<Button>().Any(b => b.Classes.Contains("launchAction")) != compact,"sidebar switches layout");
            }
            void Home(string stage,bool glass)
            {
                window.MouseMove(away);
                Wait(() => Visible<Button>().Any(b => b.Content as string == "查看好友") &&
                    Visible<Button>().Any(b => b.Classes.Contains("launchAction")),"local home and friend card loaded");
                require(window.GlassFinish == glass && Math.Abs(window.RenderScaling-1.5) < .01,"expected finish at 150%");
                var play = Visible<Button>().Single(b => b.Classes.Contains("launchAction"));
                require(AutomationProperties.GetName(play) == "启动游戏","the isolated local version is selected");
                Check(play,"启动游戏");
                Check(Labeled("版本选择"),"版本选择");
                Check(Labeled("版本设置"),"版本设置");
                Check(Labeled("查看好友"),"查看好友");
                Check(Named("BtnToggleSidebar"),"折叠侧栏");
                foreach (string style in new[] { "flat","chrome" })
                {
                    var buttons = Visible<Button>().Where(b => b.Classes.Contains(style)).ToArray();
                    require(buttons.Length > 0 && buttons.All(b => Rims(b).Length == 0),style+" controls stay free of extra rims");
                }
                Capture(stage);
                if (glass) Feedback(Labeled("版本选择"));
                Toggle(true);
                Check(Named("BtnToggleSidebar"),"展开侧栏");
                foreach (string id in new[] { "CompactLaunchGame","CompactVersions","CompactVersionSettings" }) Check(Named(id),id);
                if (glass) Capture("compact");
                Toggle(false);
            }
            window.SetRenderScaling(1.5);
            window.Show();
            Home("normal",false);
            foreach (bool glass in new[] { true,false })
            {
                window.OpenPage("appearance");
                Wait(() => Visible<ToggleSwitch>().Any(s => s.Name == "GlassFinishSwitch"),"appearance switch mounted");
                var toggle = Visible<ToggleSwitch>().Single(s => s.Name == "GlassFinishSwitch");
                toggle.IsChecked = glass;
                Wait(() => window.GlassFinish == glass && !toggle.IsAttachedToVisualTree(),"live finish switch rebuilt the page");
                window.ShowHome();
                Home(glass ? "glass" : "restored",glass);
            }
        }
        finally
        {
            host?.Close();
            Dispatcher.UIThread.RunJobs();
            data.Delete(true);
        }
    }
}
