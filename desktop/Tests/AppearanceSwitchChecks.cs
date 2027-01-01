using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class AppearanceSwitchChecks
{
    internal static void Run(Action<bool,string> require)
    {
        foreach (int blue in new[] { 0,42 }) new Fixture(blue,require).Run();
    }

    sealed class Fixture(int blue,Action<bool,string> require)
    {
        readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("jimmcl-appearance-switches-");
        readonly HomeCardSpec[] originalCards = Enumerable.Range(1,4).Select(i => new HomeCardSpec("custom",
            $"本地卡片 {i}",$"<TextBlock Text=\"离线内容 {i} · 保留自己的主页\" />")).ToArray();
        MainWindow window = null!;
        DesktopSettings settings = null!;
        GeometrySnapshot reference = null!;
        GeometrySnapshot defaultReference = null!;
        byte[]? plainTitle;
        string Background => Path.Combine(directory.FullName,"wallpaper.png");
        string State => $"blue{blue}-g{(window.GlassFinish ? 1 : 0)}-r{(window.RoundedLayout ? 1 : 0)}";

        internal void Run()
        {
            try
            {
                File.WriteAllBytes(Path.Combine(directory.FullName,"launcher-consent.v1"),[1]);
                CreateWallpaper();
                var baseline = Settings();
                var official = MainWindow.GlassThemeExample();
                official.BaseTheme = blue;
                official.Cards = originalCards.ToList();
                var store = new CommunityThemeStore(directory.FullName);
                store.Apply(baseline,store.Save(new(official,[])));
                KeepContent(baseline);
                Open(baseline);
                reference = Geometry();
                require(reference.Columns == 2,"official glass fixture has two columns at the review size");
                Capture("official-reference");
                window.Width=831; window.Height=555; Pump();
                defaultReference=Geometry();
                Capture("official-default-reference");
                Close();

                Open(Settings());
                Check(false,false);
                SetSwitch("GlassFinishSwitch",true);
                Check(true,false);
                SetSwitch("RoundedLayoutSwitch",true);
                Check(true,true);
                SetSwitch("GlassFinishSwitch",false);
                Check(false,true);
                Radius(4);
                Radius(18);
                SetSwitch("RoundedLayoutSwitch",false);
                Check(false,false);
                require(!window.GlassFinish && !window.RoundedLayout,"both switches can return to the original appearance");
            }
            finally
            {
                if (window is not null) Close();
                directory.Delete(true);
            }
        }

        DesktopSettings Settings()
        {
            var s = new DesktopSettings
            {
                Root = Path.Combine(directory.FullName,"game"),Language = "zh-CN",Theme = blue,
                Animations = false,ShowStartupLogo = false,UpdateMode = 2,UpdateRelease = false,
                UpdateSnapshot = false,OfflineName = "LocalPlayer",Version = "Fabric",PreferMicrosoft = false
            };
            var version = Directory.CreateDirectory(Path.Combine(s.Root,"versions","Fabric")).FullName;
            File.WriteAllText(Path.Combine(version,"Fabric.json"),
                """{"id":"Fabric","clientVersion":"1.20.1","mainClass":"net.fabricmc.loader.impl.launch.knot.KnotClient","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"}]}""");
            s.Instances[version] = new() { Isolate = true };
            KeepContent(s);
            return s;
        }

        void KeepContent(DesktopSettings s)
        {
            s.Theme = blue;
            s.Background = Background;
            s.Font = "Microsoft YaHei";
            s.LogoText = "原有标识";
            s.HomeCards = originalCards.ToList();
        }

        void CreateWallpaper()
        {
            using var bitmap = new WriteableBitmap(new PixelSize(96,64),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Opaque);
            using (var pixels = bitmap.Lock())
            {
                var bytes = new byte[pixels.RowBytes*pixels.Size.Height];
                for (int y=0;y<pixels.Size.Height;y++)
                    for (int x=0;x<pixels.Size.Width;x++)
                    {
                        int offset=y*pixels.RowBytes+x*4;
                        bytes[offset]=(byte)(236+y/5); bytes[offset+1]=(byte)(216+x/5);
                        bytes[offset+2]=(byte)(198+(x+y)/6); bytes[offset+3]=255;
                    }
                Marshal.Copy(bytes,0,pixels.Address,bytes.Length);
            }
            using var output = File.Create(Background);
            bitmap.Save(output,new PngBitmapEncoderOptions());
        }

        void Open(DesktopSettings s)
        {
            settings = s;
            window = new MainWindow(directory.FullName,s,new OfflineHandler()) { Width = 1000,Height = 700 };
            window.SetRenderScaling(1.5);
            window.Show();
            Home();
        }

        void Close()
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }

        IEnumerable<T> Visible<T>() where T : Control => window.GetVisualDescendants().OfType<T>()
            .Where(control => control.IsEffectivelyVisible);
        T Named<T>(string name) where T : Control => Visible<T>().Single(control => control.Name == name);

        void Pump(int milliseconds = 45)
        {
            var clock = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                foreach (var child in window.OwnedWindows) child.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(2);
            } while (clock.ElapsedMilliseconds < milliseconds);
        }

        void Wait(Func<bool> condition,string message)
        {
            var clock = Stopwatch.StartNew();
            while (!condition() && clock.ElapsedMilliseconds < 5000) Pump(10);
            require(condition(),State + ": " + message);
            Pump();
        }

        void Click(Control control)
        {
            control.BringIntoView(); Pump();
            var point = control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),window)
                ?? throw new InvalidOperationException("Detached click target " + control.Name);
            require(control.IsEffectivelyEnabled && control.Bounds.Width > 0,"real pointer target is usable: " + control.Name);
            window.MouseMove(point);
            window.MouseDown(point,MouseButton.Left);
            window.MouseUp(point,MouseButton.Left);
            window.MouseMove(new Point(400,12));
            Pump(90);
        }

        void Home()
        {
            window.ShowHome();
            Wait(() => Visible<Panel>().Any(p => p.Name == "HomeCards"),"offline home is ready");
        }

        void Appearance()
        {
            window.OpenPage("appearance");
            Wait(() => Visible<ToggleSwitch>().Any(t => t.Name == "GlassFinishSwitch"),"appearance switches are ready");
        }

        void SetSwitch(string name,bool value)
        {
            Appearance();
            var toggle = Named<ToggleSwitch>(name);
            require(toggle.IsChecked != value,"fixture changes the switch through pointer input: " + name);
            Click(toggle);
            Wait(() => name == "GlassFinishSwitch" ? window.GlassFinish == value : window.RoundedLayout == value,
                "clicked switch changes the independent appearance state");
            Appearance();
            require(Named<ToggleSwitch>(name).IsChecked == value,"rebuilt switch reflects the selected state");
        }

        void Preserved()
        {
            require(settings.Theme == blue,"switches preserve the selected original/star blue palette");
            require(settings.HomeCards.SequenceEqual(originalCards),"switches preserve all four custom cards and their order/content");
            require(settings.Background == Background && settings.Font == "Microsoft YaHei" && settings.LogoText == "原有标识",
                "switches preserve wallpaper, font and identity");
            require(settings.Version == "Fabric" && settings.OfflineName == "LocalPlayer" && settings.Language == "zh-CN",
                "switches preserve installed version, offline player and language");
        }

        void CheckArrow(bool compact, double radius)
        {
            var arrow = Named<Button>("BtnToggleSidebar");
            require(arrow.Bounds.Width == (compact ? 44 : 36) && arrow.Bounds.Height == 30 &&
                Math.Abs(arrow.CornerRadius.TopLeft - radius) < .01 && arrow.CornerRadius.TopLeft < arrow.Bounds.Height / 2,
                "sidebar arrow follows the radius but stays rectangular");
            require(arrow.GetVisualDescendants().OfType<ContentPresenter>()
                .Single(c => c.Name == "PART_ContentPresenter").CornerRadius == arrow.CornerRadius,
                "rendered arrow surface follows its control");
        }

        void CheckTitle(bool glass,bool rounded)
        {
            // Compare a full-height slice, outside the wordmark, navigation
            // highlight and frame corners. A leaking top rim changes row 0.
            var frame = Named<Border>("LauncherFrame");
            var start = frame.TranslatePoint(new Point(172,0),window)!.Value;
            double scale = window.RenderScaling;
            int x = (int)Math.Round(start.X*scale), y = (int)Math.Round(start.Y*scale);
            using var image = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No title frame");
            using var pixels = image.Lock();
            int row = 80*4;
            var sample = new byte[row*(int)(48*scale)];
            for (int i = 0; i < sample.Length/row; i++)
                Marshal.Copy(pixels.Address + (i+y)*pixels.RowBytes+x*4,sample,i*row,row);
            if (!glass && !rounded) plainTitle = sample;
            // The normal 10 DIP shadow gutter changes the gradient width.
            int drift = sample.Zip(plainTitle!, (a,b) => Math.Abs(a-b)).Max();
            require(drift <= 2,$"opaque title keeps its palette through row zero (maximum channel drift {drift})");
            if (glass && rounded)
                require(Named<MainWindow.GlassMenuIndicator>("GlassTopCapsule").Marker.Width > 0,
                    "the selected navigation button keeps its independent reflection");
        }

        static bool LightEdge(Button action) => action.Presenter is ContentPresenter
            { BorderBrush: ISolidColorBrush { Color: { R:255,G:255,B:255 } } };

        void Check(bool glass,bool rounded)
        {
            require(window.GlassFinish == glass && window.RoundedLayout == rounded,"both independent toggle values match");
            Preserved(); Home();
            var shape = Geometry();
            require(shape.Columns == (rounded ? 2 : 1),"rounded layout alone controls the home column count");
            require(glass == window.HasDesktopGlass,"glass finish alone controls native desktop glass");
            require(window.TransparencyLevelHint.First() == (glass ? WindowTransparencyLevel.AcrylicBlur : WindowTransparencyLevel.Transparent),
                "window requests the selected native finish");
            if (rounded) Compare(shape,reference,"rounded and combined layouts retain official glass geometry");
            require(!Visible<Control>().Any(c => c.BackdropEffect is BlurEffect),
                "desktop glass and solid layouts avoid per-control backdrop blur");
            CheckTitle(glass,rounded);
            require(!Visible<GlassLens>().Any() && glass == Visible<GlassRim>().Any(),
                "without a Pictures file only desktop glass has a reflective edge");
            if (glass) require(LightEdge(Visible<Button>().Single(b=>b.Classes.Contains("launchAction"))),
                "launch action has no dark border");
            Capture("home");
            window.Width=831; window.Height=555; Pump();
            Capture("default-size-home");
            require(Geometry().Columns == (rounded ? defaultReference.Columns : 1),
                "default 831 DIP expanded window retains official responsive columns");
            if (rounded) Compare(Geometry(),defaultReference,"default-size expanded layout matches the official reference");
            window.Width=1000; window.Height=700; Pump();
            var player = Named<ComboBox>("ComboName");
            var typed = player.Text;
            CheckArrow(false, rounded ? 10 : 6);
            Click(Named<Button>("BtnToggleSidebar"));
            Wait(() => Visible<Button>().Any(b => b.Name == "CompactLaunchGame"),"compact launch controls are visible");
            CheckArrow(true, rounded ? 10 : 6);
            foreach (string name in new[] { "CompactLaunchGame","CompactVersions","CompactVersionSettings" })
            {
                var button = Named<Button>(name);
                if (glass) require(LightEdge(button),name + " has no dark border");
                require(button.Bounds.Width == 44 && button.Bounds.Height == 44,
                    "compact action keeps its expected hit area: " + name);
                require(button.CornerRadius == new CornerRadius(rounded ? 22 : 6),
                    "compact action matches the selected geometry: " + name);
            }
            Capture("compact");
            window.Width=831; window.Height=555; Pump();
            require(Geometry().Columns == (rounded ? 2 : 1),"default 831 DIP compact window shows the selected column count");
            Capture("default-size-compact");
            window.Width=1000; window.Height=700; Pump();
            Click(Named<Button>("CompactVersions"));
            Wait(() => !Visible<Button>().Any(b => b.Name == "CompactLaunchGame"),"compact version action navigates");
            Home();
            Click(Named<Button>("BtnToggleSidebar"));
            Wait(() => Visible<ComboBox>().Any(c => c.Name == "ComboName"),"expanded offline editor returns");
            require(Named<ComboBox>("ComboName").Text == typed,"sidebar interactions preserve the offline editor");
            CheckPalette(glass,rounded);
            Appearance();
            require(Named<ToggleSwitch>("GlassFinishSwitch").IsChecked == glass &&
                Named<ToggleSwitch>("RoundedLayoutSwitch").IsChecked == rounded,"settings show both independent values");
            Capture("settings");
            Close();
            Open(LocalState.Load(directory.FullName));
            require(window.GlassFinish == glass && window.RoundedLayout == rounded,"restart restores the independent combination");
            require(Geometry().Columns == (rounded ? 2 : 1),"restart restores the expected card layout");
            if (rounded) Compare(Geometry(),reference,"restart retains the official rounded geometry");
            Preserved();
        }

        void CheckPalette(bool glass,bool rounded)
        {
            var hide = Named<Button>("BtnHideAddHomeCard");
            window.MouseMove(hide.TranslatePoint(new Point(12,12),window)!.Value); Pump();
            require(hide.CornerRadius == new CornerRadius(rounded ? 12 : 4),"add-card X keeps the expected hover radius");
            if (rounded) require(hide.Clip is RectangleGeometry { RadiusX: 12,RadiusY: 12 },"round X clips its hover surface");
            Capture("add-close-hover");
            Click(Named<Button>("BtnAddHomeCard"));
            Wait(() => window.OwnedWindows.Any(w => w.Name == "HomeCardWindow"),"real add-card click opens its palette");
            var palette = window.OwnedWindows.Single(w => w.Name == "HomeCardWindow");
            palette.SetRenderScaling(1.5); Pump();
            require(palette.TransparencyLevelHint.First() == (glass ? WindowTransparencyLevel.AcrylicBlur : WindowTransparencyLevel.Transparent),
                "palette follows the selected finish");
            require(!palette.GetVisualDescendants().Any(c => c.BackdropEffect is BlurEffect),"palette avoids individual element blur");
            if (rounded) require(palette.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HomePaletteFrame")
                .CornerRadius == new CornerRadius(18),"palette follows the independent rounded shape");
            Capture("palette",palette);
            // Escape closes and disposes the native test host on key-down.
            palette.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            Wait(() => !palette.IsVisible && !window.OwnedWindows.Contains(palette),"Escape closes the palette without closing the launcher");
        }

        void Radius(int radius)
        {
            Appearance();
            Click(Named<Button>("AdjustRounded"));
            var slider = Named<Slider>("WindowRadius");
            slider.Value = radius;
            var apply = Visible<Button>().Single(b => b.Name == "ApplyRounded" || b.Content is string text && text == "应用圆角");
            Click(apply);
            Home();
            require(window.LayoutRadius == radius,"radius slider applies " + radius);
            CheckArrow(false, 10 * Math.Min(1, radius / 18d));
            var hide = Named<Button>("BtnHideAddHomeCard");
            window.MouseMove(hide.TranslatePoint(new Point(12,12),window)!.Value); Pump();
            double expected = Math.Min(12,radius*2d/3);
            require(Math.Abs(hide.CornerRadius.TopLeft-expected) < .01 && hide.Clip is RectangleGeometry clip &&
                Math.Abs(clip.RadiusX-expected) < .01,"X shape and hover clip follow radius " + radius);
            var input = Named<ComboBox>("ComboName");
            require(input.CornerRadius == new CornerRadius(radius),"selection box follows radius " + radius);
            window.MouseMove(input.TranslatePoint(new Point(10,10),window)!.Value); Pump();
            require(input.GetVisualDescendants().OfType<Border>().Single(b=>b.Name=="Background").CornerRadius==new CornerRadius(radius),
                "selection template hover background follows radius " + radius);
            require(Named<Button>("BtnAddHomeCard").CornerRadius == new CornerRadius(radius),"add tile follows radius " + radius);
            Capture("radius-" + radius);
            Appearance();
            CheckArrow(false, 10 * Math.Min(1, radius / 18d));
            var checkBorders = Visible<CheckBox>().SelectMany(check=>check.GetVisualDescendants().OfType<Border>())
                .Where(border=>border.Name=="PART_CheckBorder").ToArray();
            require(checkBorders.Length > 0 && checkBorders.All(border=>border.CornerRadius==new CornerRadius(Math.Min(9,radius))),
                "selection checkbox templates follow radius " + radius);
            Capture("radius-settings-" + radius);
            Preserved();
        }

        GeometrySnapshot Geometry()
        {
            var cards = Named<HomeCardPanel>("HomeCards");
            var left = window.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "PanLaunchLeft");
            var pane = left.GetVisualAncestors().OfType<Control>().First(c => c.Name == "SidebarPane");
            Rect Bounds(Control c) => new(c.TranslatePoint(default,window)!.Value,c.Bounds.Size);
            return new(cards.ColumnCount,Bounds(pane),cards.Children.Select(Bounds).ToArray(),
                Named<Border>("LauncherFrame").CornerRadius,Named<Button>("BtnAddHomeCard").CornerRadius);
        }

        void Compare(GeometrySnapshot actual,GeometrySnapshot expected,string label)
        {
            bool Near(Rect a,Rect b) => Math.Abs(a.X-b.X)<.1 && Math.Abs(a.Y-b.Y)<.1 &&
                Math.Abs(a.Width-b.Width)<.1 && Math.Abs(a.Height-b.Height)<.1;
            require(Near(actual.Sidebar,expected.Sidebar),label + ": sidebar bounds");
            require(actual.Cards.Length == expected.Cards.Length && actual.Cards.Zip(expected.Cards).All(p => Near(p.First,p.Second)),
                label + ": card bounds and two-column order");
            require(actual.FrameRadius == expected.FrameRadius && actual.AddRadius == expected.AddRadius,label + ": corner radii");
        }

        void Capture(string phase,Window? target = null)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } folder) return;
            Directory.CreateDirectory(folder);
            Pump();
            using var frame = (target ?? window).CaptureRenderedFrame() ?? throw new InvalidOperationException("No switch test frame.");
            using var output = File.Create(Path.Combine(folder,$"switches-{State}-{phase}-zh-CN-150.png"));
            frame.Save(output,new PngBitmapEncoderOptions());
        }
    }

    sealed record GeometrySnapshot(int Columns,Rect Sidebar,Rect[] Cards,CornerRadius FrameRadius,CornerRadius AddRadius);
    sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}
