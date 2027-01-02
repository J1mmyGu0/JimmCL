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
using JimmCL.Desktop.Navigation;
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
        string State => $"blue{blue}-g{(window.GlassFinish ? 1 : 0)}-r{(window.RoundedLayout ? 1 : 0)}-c{(settings.TwoColumnHome ? 2 : 1)}";

        internal void Run()
        {
            try
            {
                File.WriteAllBytes(Path.Combine(directory.FullName,"launcher-consent.v1"),[1]);
                CreateWallpaper();
                // The preview 6 settings predate WindowShape and the glass preset.
                var baseline = Settings();
                baseline.RoundedLayout = baseline.TwoColumnHome = true;
                baseline.LayoutRadius = 18;
                Open(baseline);
                reference = Geometry();
                require(!window.GlassFinish && window.RoundedLayout && reference.Columns == 2 &&
                    reference.Sidebar.Width == 300 && reference.FrameRadius == new CornerRadius(18),
                    "preview 6 restores its own floating sidebar, radius and two columns without a theme");
                Capture("preview6-reference");
                window.Width=831; window.Height=555; Pump();
                defaultReference=Geometry();
                require(defaultReference.Columns == 1,"narrow preview 6 falls back to a single column");
                Capture("preview6-default-reference");
                Close();

                Open(Settings());
                Check(false,false,false);
                SetSwitch("GlassFinishSwitch",true);
                Check(true,false,false);
                SetSwitch("RoundedLayoutSwitch",true);
                CheckLayout(true,true,false);
                SetSwitch("TwoColumnHomeSwitch",true);
                Check(true,true,true);
                SetSwitch("RoundedLayoutSwitch",false);
                CheckLayout(true,false,true);
                SetSwitch("RoundedLayoutSwitch",true);
                SetSwitch("GlassFinishSwitch",false);
                Check(false,true,true);
                Radius(4);
                Radius(18);
                SetSwitch("TwoColumnHomeSwitch",false);
                CheckLayout(false,true,false);
                SetSwitch("RoundedLayoutSwitch",false);
                SetSwitch("TwoColumnHomeSwitch",true);
                CheckLayout(false,false,true);
                SetSwitch("TwoColumnHomeSwitch",false);
                Check(false,false,false);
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
            Wait(() => name switch
            {
                "GlassFinishSwitch" => window.GlassFinish == value && !toggle.IsAttachedToVisualTree() &&
                    Visible<ToggleSwitch>().Any(t => t.Name == name),
                "RoundedLayoutSwitch" => window.RoundedLayout == value && toggle.IsAttachedToVisualTree(),
                "TwoColumnHomeSwitch" => settings.TwoColumnHome == value && toggle.IsAttachedToVisualTree(),
                _ => false
            },"clicked switch changes the independent appearance state: " + name);
            require(Named<ToggleSwitch>(name).IsChecked == value,"switch reflects the selected state");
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

        void CheckArrow(bool compact, double radius, bool home = true)
        {
            var arrow = Named<Button>("BtnToggleSidebar");
            require(arrow.Bounds.Width == (compact ? 44 : home ? 28 : 36) && arrow.Bounds.Height == (home && !compact ? 24 : 30) &&
                Math.Abs(arrow.CornerRadius.TopLeft - radius) < .01 && arrow.CornerRadius.TopLeft < arrow.Bounds.Height / 2,
                "sidebar arrow follows the radius but stays rectangular");
            require(arrow.GetVisualDescendants().OfType<ContentPresenter>()
                .Single(c => c.Name == "PART_ContentPresenter").CornerRadius == arrow.CornerRadius,
                "rendered arrow surface follows its control");
        }

        WriteableBitmap CaptureTitleBackground()
        {
            // Compare the paint beneath the snow. Even with motion disabled,
            // antialiasing its white dots can change individual colour channels.
            // Keep the overlay in layout and restore it for the normal captures.
            var snow = Visible<TitleSnow>().SingleOrDefault();
            require((snow != null) == (blue == 42),State + ": snow belongs only to the star blue title");
            double opacity = snow?.Opacity ?? 0;
            try
            {
                if (snow != null) { snow.Opacity = 0; Pump(); }
                return window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No title frame");
            }
            finally { if (snow != null) snow.Opacity = opacity; }
        }

        void CheckTitle(bool glass,bool rounded)
        {
            // Compare a full-height slice, outside the wordmark, navigation
            // highlight and frame corners. A leaking top rim changes row 0.
            var frame = Named<Border>("LauncherFrame");
            var start = frame.TranslatePoint(new Point(172,0),window)!.Value;
            double scale = window.RenderScaling;
            int x = (int)Math.Round(start.X*scale), y = (int)Math.Round(start.Y*scale);
            using var image = CaptureTitleBackground();
            using var pixels = image.Lock();
            int row = 80*4;
            var sample = new byte[row*(int)(48*scale)];
            for (int i = 0; i < sample.Length/row; i++)
                Marshal.Copy(pixels.Address + (i+y)*pixels.RowBytes+x*4,sample,i*row,row);
            if (!glass && !rounded) plainTitle = sample;
            // The normal 10 DIP shadow gutter changes the gradient width.
            int drift = sample.Zip(plainTitle!, (a,b) => Math.Abs(a-b)).Max();
            require(drift <= 2,$"{State}: opaque title keeps its palette through row zero (maximum channel drift {drift})");
            require(Visible<MainWindow.GlassMenuIndicator>().Any(i => i.Name == "GlassTopCapsule" && i.Marker.Width > 0) == glass,
                "the selected navigation button has its reflection only in glass mode");
        }

        static bool LightEdge(Button action) => action.Presenter is ContentPresenter
            { BorderBrush: ISolidColorBrush { Color: { R:255,G:255,B:255 } } };

        void CheckLayout(bool glass,bool rounded,bool two)
        {
            require(window.GlassFinish == glass && window.RoundedLayout == rounded && settings.TwoColumnHome == two,
                $"all three independent switches match the requested combination " +
                $"(got glass={window.GlassFinish}, rounded={window.RoundedLayout}, two={settings.TwoColumnHome}; " +
                $"want glass={glass}, rounded={rounded}, two={two})");
            Preserved(); Home();
            var shape = Geometry();
            require(shape.Columns == (two ? 2 : 1) && shape.Cards.Length == originalCards.Length,
                "only the home column preference controls the wide layout");
            var first = shape.Cards[0];
            var second = shape.Cards[1];
            require(two ? second.Left >= first.Right && second.Top == first.Top : second.Top >= first.Bottom && second.Left == first.Left,
                "the first two custom cards actually render in the requested arrangement");
            require(Visible<Border>().Any(b => b.Name == "FloatingSidebarFrame") == rounded,
                "floating sidebar follows only rounded layout");
            require(glass == window.HasDesktopGlass,"glass finish alone controls native desktop glass");
            require(window.TransparencyLevelHint.First() == (glass ? WindowTransparencyLevel.AcrylicBlur : WindowTransparencyLevel.Transparent),
                "window requests the selected native finish");
            var gutter = OperatingSystem.IsMacOS() || (OperatingSystem.IsWindows() && glass) ? 0 : 10;
            require(Named<Border>("LauncherFrame").Margin == new Thickness(gutter),
                "the custom shadow gutter disappears only for native Windows desktop glass");
            if (rounded && two) Compare(shape,reference,"rounded and combined layouts retain preview 6 geometry");
        }

        void Check(bool glass,bool rounded,bool two)
        {
            CheckLayout(glass,rounded,two);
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
            require(Geometry().Columns == 1,"831 DIP expanded home always falls back to one column");
            if (rounded && two) Compare(Geometry(),defaultReference,"default-size expanded layout matches preview 6");
            window.Width=1000; window.Height=700; Pump();
            var player = Named<ComboBox>("ComboName");
            var typed = player.Text;
            CheckArrow(false, rounded ? 8 : 6);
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
            require(Geometry().Columns == (two ? 2 : 1),"default 831 DIP compact window shows the selected column count");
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
                Named<ToggleSwitch>("RoundedLayoutSwitch").IsChecked == rounded &&
                Named<ToggleSwitch>("TwoColumnHomeSwitch").IsChecked == two,"settings show all three independent values");
            Capture("settings");
            CheckDialog();
            Close();
            Open(LocalState.Load(directory.FullName));
            CheckLayout(glass,rounded,two);
        }

        void CheckDialog()
        {
            var panel = Named<ToggleSwitch>("RoundedLayoutSwitch").GetVisualAncestors().OfType<MyCard>().First();
            var face = panel.Children.OfType<Border>().Single(b => b.Child == panel.Child);
            var prompt = window.PromptAsync("是否要初始化本页的所有设置？该操作不可撤销。","JimmCL","确定",[]);
            Pump();
            var dialog = Named<Border>("PanBorder");
            void CheckRadius(double expected)
            {
                var radius = new CornerRadius(expected);
                require(dialog.CornerRadius == radius && dialog.Child is Border { ClipToBounds: true } clip &&
                    clip.CornerRadius == radius && clip.Bounds.Size == dialog.Bounds.Size &&
                    !dialog.ClipToBounds && dialog.BoxShadow.Count == 1,
                    $"dialog clips its contents at {expected} DIP and keeps the outer shadow");
                if (window.RoundedLayout || window.GlassFinish)
                    require(face.CornerRadius == radius,"dialog matches the current settings card");
            }
            CheckRadius(window.RoundedLayout ? window.LayoutRadius : window.GlassFinish ? 5 : 7);
            Capture("dialog");
            if (window.RoundedLayout)
            {
                var slider = Named<Slider>("LayoutRadius");
                double original = slider.Value;
                foreach (double value in new[] { 0d,32d,original })
                {
                    slider.Value = value;
                    Pump();
                    CheckRadius(value);
                }
            }
            else if (window.GlassFinish)
            {
                var material = (MaterialOptions)window.Resources["JimmCommunityMaterial"]!;
                window.Resources["JimmCommunityMaterial"] = material with { CornerRadius = 9 };
                Pump();
                CheckRadius(9);
                window.Resources["JimmCommunityMaterial"] = material;
                Pump();
                CheckRadius(5);
            }
            window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            Wait(() => prompt.IsCompletedSuccessfully && !prompt.Result && !dialog.IsAttachedToVisualTree(),
                "Escape closes the rounded dialog and restores the settings page");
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
            var slider = Named<Slider>("LayoutRadius");
            slider.Value = radius;
            Pump();
            require(window.LayoutRadius == radius && Named<Border>("LauncherFrame").CornerRadius == new CornerRadius(radius),
                "radius slider immediately updates the window without applying or navigating: " + radius);
            Home();
            CheckArrow(false, 8 * Math.Min(1, radius / 18d));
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
            CheckArrow(false, 10 * Math.Min(1, radius / 18d),home:false);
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
            var frame = Named<Border>("LauncherFrame");
            Rect Bounds(Control c) => new(c.TranslatePoint(default,frame)!.Value,c.Bounds.Size);
            return new(cards.ColumnCount,frame.Bounds.Size,Bounds(pane),cards.Children.Select(Bounds).ToArray(),
                frame.CornerRadius,Named<Button>("BtnAddHomeCard").CornerRadius);
        }

        void Compare(GeometrySnapshot actual,GeometrySnapshot expected,string label)
        {
            // Native Windows glass recovers the shadow gutter on each side. Only
            // the flexible card widths and stretched sidebar height may grow.
            double extraWidth = (actual.FrameSize.Width - expected.FrameSize.Width) / expected.Columns;
            double extraHeight = actual.FrameSize.Height - expected.FrameSize.Height;
            bool Near(Rect a,Rect b) => Math.Abs(a.X-b.X)<.1 && Math.Abs(a.Y-b.Y)<.1 &&
                Math.Abs(a.Width-b.Width)<.1 && Math.Abs(a.Height-b.Height)<.1;
            var pane = expected.Sidebar;
            require(Near(actual.Sidebar,new Rect(pane.X,pane.Y,pane.Width,pane.Height+extraHeight)),label + ": sidebar bounds");
            require(actual.Columns == expected.Columns && actual.Cards.Length == expected.Cards.Length,label + ": card grid");
            for (int i = 0; i < expected.Cards.Length; i++)
            {
                var c = expected.Cards[i];
                var target = new Rect(c.X + i % expected.Columns * extraWidth,c.Y,c.Width + extraWidth,c.Height);
                require(Near(actual.Cards[i],target),$"{label}: card {i} rendered at {actual.Cards[i]}, expected {target}");
            }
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

    sealed record GeometrySnapshot(int Columns,Size FrameSize,Rect Sidebar,Rect[] Cards,CornerRadius FrameRadius,CornerRadius AddRadius);
    sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}
