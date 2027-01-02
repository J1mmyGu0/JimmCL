using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Gallery;
using JimmCL.Desktop.Themes;

internal static class ProfileGlassChecks
{
    sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> require)
    {
        Check(42,1.5,require);
        Check(0,1,require);
    }

    static void Check(int palette,double scale,Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-profile-glass-");
        var glass = MainWindow.BuiltInAppearance(true,true,18);
        glass.BaseTheme = palette;
        var settings = new DesktopSettings
        {
            Language = "zh-CN", Root = Path.Combine(dir.FullName,"game"), OfflineName = "Player",
            Animations = false, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
            Theme = palette, RoundedLayout = true, LayoutRadius = 18, TwoColumnHome = true,
            CommunityTheme = glass, WindowShape = glass.WindowShape!, HomeCards = [new("playtime"),new("launches")]
        };
        Directory.CreateDirectory(settings.Root);
        if (palette == 42)
        {
            settings.Microsoft = true;
            settings.PreferMicrosoft = true;
            settings.ProfileIssuer = Accounts.Client;
            settings.ProfileName = "Alex";
            settings.ProfileUuid = "0123456789abcdef0123456789abcdef";
            string key = new('1',32);
            settings.ProfileSkin = "https://textures.minecraft.net/texture/" + key;
            var cache = Directory.CreateDirectory(Path.Combine(dir.FullName,"avatars"));
            File.Copy(Path.Combine(AppContext.BaseDirectory,"Images","Skins","Alex.png"),Path.Combine(cache.FullName,key+".png"));
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        int[] minutes = [34,74,28,102,0,0,0];
        File.WriteAllBytes(Path.Combine(dir.FullName,"play-statistics.json"),JsonSerializer.SerializeToUtf8Bytes(new
        {
            Monday = today.AddDays(-(((int)today.DayOfWeek+6)%7)), LauncherStarts = 87, GameStarts = 56,
            Ticks = minutes.Select(m => TimeSpan.FromMinutes(m).Ticks).ToArray(),
            TotalTicks = TimeSpan.FromMinutes(8042).Ticks, Year = today.Year, YearTicks = TimeSpan.FromMinutes(2238).Ticks
        }));
        File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
        var window = new MainWindow(dir.FullName,settings,new OfflineHandler())
        {
            Width = palette == 42 ? 831 : 810, Height = palette == 42 ? 555 : 470
        };
        void Pump(int ms = 75)
        {
            var time = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(4);
            } while (time.ElapsedMilliseconds < ms);
        }
        T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>()
            .Single(c => c.Name == name && c.IsEffectivelyVisible);
        Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),window)!.Value;
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } output) return;
            Directory.CreateDirectory(output);
            using var image = window.CaptureRenderedFrame()!;
            using var file = File.Create(Path.Combine(output,"profile-glass-" + name + ".png"));
            image.Save(file,new PngBitmapEncoderOptions());
        }
        try
        {
            window.SetRenderScaling(scale); window.Show(); Pump(180);
            var tab = Find<Button>("NavigationTab_profile");
            var more = Find<Button>("NavigationTab_help");
            require(Center(Find<Button>("NavigationTab_rooms")).X < Center(tab).X && Center(tab).X < Center(more).X &&
                Center(more).X < Center(Find<Button>("NavigationTab_settings")).X,"glass order is Social, Me, More, Settings");
            window.MouseMove(Center(tab)); Pump();
            var point = Center(tab);
            window.MouseDown(point,MouseButton.Left); window.MouseUp(point,MouseButton.Left); Pump(150);
            var page = Find<ScrollViewer>("MyProfilePage");
            var face = Find<Image>("MyProfileFace");
            var identity = Find<MaterialSurface>("ProfileIdentityGlass");
            var cards = page.GetVisualDescendants().OfType<MyCard>().ToArray();
            var layers = page.GetVisualDescendants().OfType<MaterialSurface>().ToArray();
            require(tab.Classes.Contains("current") && window.GlassFinish && window.HasDesktopGlass &&
                settings.Theme == palette,"Me retains the selected glass palette");
            require(cards.Length == 4 && cards.All(c => c.Children.OfType<MaterialSurface>().Count() == 1 &&
                Center(c).Y+c.Bounds.Height/2 < window.Bounds.Height),"four glass statistic cards fit without duplicate materials");
            require(face.Source is Bitmap && Math.Abs(Center(face).X - Center(identity).X) < 1.5 &&
                Math.Abs(Center(face).X - Center(page).X) < 1.5 && Find<TextBlock>("ProfilePlayerName").Text ==
                (palette == 42 ? "Alex" : "Player"),"glass preserves the centred local portrait and player name");
            require(layers.Length == 6 && layers.All(x => !x.IsHitTestVisible && x.Children.OfType<GlassRim>().Count() == 1) &&
                !page.GetVisualDescendants().Any(v => v.BackdropEffect is BlurEffect),"desktop glass uses one static rim per surface and no individual blurs");
            require(Find<TextBlock>("ProfileWeeklyPlaytimeTotal").Text == "3 小时 58 分钟" &&
                Find<TextBlock>("ProfileJimmCLStarts").Text == "88" && Find<TextBlock>("ProfileMinecraftStarts").Text == "56" &&
                Find<TextBlock>("ProfileTotalPlaytime").Text == "134 小时 2 分钟" &&
                Find<TextBlock>("ProfileYearPlaytime").Text == "37 小时 18 分钟","glass retains local statistics");
            Capture(palette.ToString());
            var entry = Find<Button>("GlobalGalleryEntry");
            var pane = Find<MaterialSurface>("ProfileGalleryGlass");
            var fill = pane.Children.OfType<Border>().Single();
            var originalOffset = page.Offset;
            entry.BringIntoView(); Pump();
            require(!entry.IsPointerOver && pane.Bounds == entry.Bounds && pane.Parent == entry.Parent &&
                pane.Bounds.Height > 0 && entry.Content is Border { Padding.Top: 11, Padding.Bottom: 11 } &&
                fill.CornerRadius == new CornerRadius(glass.Material.CornerRadius) && entry.CornerRadius == fill.CornerRadius &&
                fill.Background is LinearGradientBrush gradient && gradient.GradientStops.All(stop => stop.Color.A > 0),
                "the gallery entry has a full-size glass card at rest without adding vertical padding");
            Capture("gallery-" + palette + "-rest");
            var bounds = entry.Bounds;
            window.MouseMove(Center(entry)); Pump();
            var hover = entry.Presenter?.Background as ISolidColorBrush;
            require(entry.IsPointerOver && hover is { Color.A: > 0 and < 255 } && entry.Bounds == bounds,
                "hover highlights the entry without hiding the glass");
            Capture("gallery-" + palette + "-hover");
            window.MouseDown(Center(entry),MouseButton.Left); Pump();
            require(entry.IsPressed && entry.Presenter?.Background is ISolidColorBrush { Color.A: > 0 and < 255 } pressed &&
                pressed.Color != hover!.Color && entry.CornerRadius == fill.CornerRadius && entry.Bounds == bounds,
                "the gallery press uses a distinct tint and preserves the card shape");
            Capture("gallery-" + palette + "-pressed");
            var away = new Point(12,70);
            window.MouseMove(away); window.MouseUp(away,MouseButton.Left); Pump();
            require(!entry.IsPressed && !entry.IsPointerOver && pane.IsEffectivelyVisible &&
                entry.Presenter?.Background is ISolidColorBrush { Color.A: 0 },"leaving removes only the interaction tint");
            page.Offset = originalOffset; Pump();
            if (palette == 42)
            {
                // Exercise an optional picture only inside this isolated profile.
                var folder = Directory.CreateDirectory(Path.Combine(dir.FullName,"Pictures"));
                string picture = Path.Combine(folder.FullName,"fixture.png");
                using (var image = new RenderTargetBitmap(new PixelSize(1200,720)))
                {
                    using (var dc = image.CreateDrawingContext())
                        dc.FillRectangle(IceBackdrop.Create(palette),new Rect(0,0,1200,720));
                    using var file = File.Create(picture);
                    image.Save(file,new PngBitmapEncoderOptions());
                }
                window.RefreshBackgroundFiles(); Pump();
                var scene = identity.GetValue(GlassLens.SceneProperty);
                require(scene != null && layers.All(x => ReferenceEquals(x.GetValue(GlassLens.SceneProperty),scene) &&
                    x.Children.OfType<GlassLens>().Count() == 1 && !x.Children.OfType<GlassRim>().Any()),
                    "profile and statistics share a single picture scene without superimposed desktop rims");
                Capture("picture");
                File.Delete(picture);
                window.RefreshBackgroundFiles(); Pump();
                require(window.HasDesktopGlass && layers.All(x => !x.Children.OfType<GlassLens>().Any() &&
                    x.Children.OfType<GlassRim>().Count() == 1),"removing the picture restores static glass in place");
                CheckGlassGallery(window,settings,entry,require,Capture);
                window.OpenPage("appearance"); Pump(180);
                var toggle = Find<CheckBox>("Hide-global-gallery");
                toggle.GetVisualAncestors().OfType<MyCard>().First().BringIntoView(); Pump(160);
                require(Center(toggle).Y > 48 && Center(toggle).Y < window.Bounds.Height &&
                    toggle.Content as string == "全局图库","liquid layout includes a separate gallery toggle");
                Capture("feature-hiding");
            }
            window.OpenPage("about"); Pump();
            require(!identity.IsAttachedToVisualTree() && face.Source == null,"leaving Me releases portrait and pane");
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(); dir.Delete(true); }
    }

    static void CheckGlassGallery(MainWindow window,DesktopSettings settings,Button entry,
        Action<bool,string> require,Action<string> capture)
    {
        // Use local UI renders as sample screenshots. This test never reads the user's game folders.
        foreach (string version in new[] { "26.2", "26.3" })
        {
            string folder = Directory.CreateDirectory(Path.Combine(settings.Root,"versions",version,"screenshots")).FullName;
            using var bitmap = window.CaptureRenderedFrame()!;
            using (var target = File.Create(Path.Combine(folder,version+".png")))
                bitmap.Save(target,new PngBitmapEncoderOptions());
        }
        var output = Environment.GetEnvironmentVariable("JIMMCL_GALLERY_FRAMES");
        var frames = new List<(long Time, Bitmap Image)>();
        var clock = Stopwatch.StartNew();
        long due = 0;
        void Render(int milliseconds)
        {
            long until = clock.ElapsedMilliseconds + milliseconds;
            do
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (output != null && clock.ElapsedMilliseconds >= due && window.GetLastRenderedFrame() is { } image)
                {
                    frames.Add((clock.ElapsedMilliseconds,image));
                    due = clock.ElapsedMilliseconds + 38;
                }
                Thread.Sleep(4);
            } while (clock.ElapsedMilliseconds < until);
        }
        IEnumerable<T> Visible<T>() where T : Control => window.GetVisualDescendants()
            .OfType<T>().Where(c => c.IsEffectivelyVisible);
        void Click(Button button)
        {
            var p = button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;
            window.MouseMove(p); Render(70);
            window.MouseDown(p,MouseButton.Left); Render(45);
            window.MouseUp(p,MouseButton.Left); Render(20);
        }
        int samples = 0;
        using var observe = Visual.OpacityProperty.Changed.AddClassHandler<StackPanel>((panel,_) =>
        {
            if (panel.Name == "GalleryResults" && panel.Opacity is > 0 and < 1 &&
                panel.RenderTransform is TranslateTransform { X: > 0 } && TopLevel.GetTopLevel(panel) == window)
                samples++;
        });
        var prior = MainWindow.GlassReducedMotionFixture;
        try
        {
            MainWindow.GlassReducedMotionFixture = () => false;
            settings.Animations = true;
            entry.BringIntoView();
            Render(240);
            Click(entry);
            Render(670);
            var panel = Visible<StackPanel>().Single(p => p.Name == "GalleryResults");
            require(samples >= 2 && panel.Opacity == 1,"liquid gallery enters over multiple frames");
            window.MouseMove(new Point(10,90)); Render(150);
            capture("gallery-open");
            var lens = Visible<MainWindow.GlassMenuIndicator>().Single(c => c.Name == "GlassGalleryCapsule");
            Button Source(string? version) => Visible<Button>().Single(b => b.Classes.Contains("galleryFolder") &&
                (string?)b.Tag == (version == null ? null : ScreenshotIndex.VersionSourceId(version)));
            double CenterY(Button row) => row.TranslatePoint(new Point(0,row.Bounds.Height/2),lens)!.Value.Y;
            void SwitchFolder(string? version)
            {
                var row = Source(version);
                var start = lens.Marker.Center.Y;
                var end = CenterY(row);
                Click(row);
                long deadline = clock.ElapsedMilliseconds + 2000;
                var intermediate = new HashSet<double>();
                do
                {
                    double t = (lens.Marker.Center.Y-start)/(end-start);
                    if (t is > .001 and < .999) intermediate.Add(t);
                    Render(16);
                } while ((Math.Abs(lens.Marker.Center.Y-end) > .01 || Math.Abs(lens.Marker.Height-(row.Bounds.Height-4)) > .1 ||
                    panel.Opacity != 1) && clock.ElapsedMilliseconds < deadline);
                require(row.GetVisualParent() is Border { BorderBrush: null, Background: null } &&
                    row.Classes.Contains("current"),"gallery uses the shared highlight without a rectangular frame");
                require(intermediate.Count >= 2 && Math.Abs(lens.Marker.Center.Y-CenterY(row)) < .1 &&
                    lens.Marker.Width < row.Bounds.Width && !lens.IsHitTestVisible, "gallery highlight slides to the selected folder");
                window.MouseMove(new Point(10,90)); Render(205);
            }
            SwitchFolder("26.2");
            require(ToolTip.GetTip(Source("26.2")) as string == Path.Combine(settings.Root,"versions","26.2","screenshots"),
                "expanded gallery keeps the path tooltip");
            capture("gallery-selected");
            SwitchFolder("26.3");
            SwitchFolder(null);
            Click(Visible<Button>().Single(b => b.Name == "BtnToggleSidebar"));
            Render(450);
            var folders = Visible<StackPanel>().Single(s => s.Name == "GalleryFolders");
            require(!folders.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible),
                "glass compact folder list contains only icons");
            window.MouseMove(new Point(10,90)); Render(100);
            capture("gallery-compact");
            foreach (string version in new[] { "26.2", "26.3" })
            {
                samples = 0;
                SwitchFolder(version);
                var tiles = Visible<Button>().Where(b => b.Classes.Contains("galleryTile")).ToList();
                require(tiles.Count == 1 && tiles[0].Tag is ScreenshotItem item && item.FileName == version+".png",
                    $"glass compact switch selects {version}");
                require(samples >= 2 && panel.Opacity == 1,
                    $"glass compact switch animates {version} ({samples} intermediate frames, opacity {panel.Opacity})");
            }
            window.MouseMove(new Point(10,90)); Render(140);
            capture("gallery-version");
            MainWindow.GlassReducedMotionFixture = () => true;
            samples = 0;
            Click(Source(null));
            require(Math.Abs(lens.Marker.Center.Y-CenterY(Source(null))) < .1, "reduced motion aligns the gallery highlight immediately");
            Render(110);
            require(samples == 0 && panel.Opacity == 1 && Visible<Button>().Count(b => b.Classes.Contains("galleryTile")) == 2,
                "glass gallery honors reduced motion");
            Click(Visible<Button>().First(b => b.Classes.Contains("galleryTile")));
            Render(220);
            Button Action(string name) => Visible<Button>().Single(b => b.Name == "GalleryViewer" + name);
            var next = Action("Next");
            window.MouseMove(new Point(300,150)); Render(140);
            var idle = next.Background;
            capture("gallery-viewer");
            window.MouseMove(next.TranslatePoint(new Point(next.Bounds.Width/2,next.Bounds.Height/2),window)!.Value);
            Render(160);
            require(window.GlassFinish && next.IsPointerOver && !Equals(idle,next.Background) &&
                Action("Close").Content is Avalonia.Controls.Shapes.Path, "glass viewer hover and vector close");
            capture("gallery-viewer-hover");
            Click(next);
            Render(150);
            require(Visible<TextBlock>().Any(t => t.Name == "GalleryViewerCounter" && t.Text == "2 / 2"),
                "glass viewer navigates with the new arrow");
            Click(Action("Close"));
            require(!Visible<Grid>().Any(g => g.Name == "GalleryViewer"), "glass viewer closes to gallery");
        }
        finally
        {
            settings.Animations = false;
            MainWindow.GlassReducedMotionFixture = prior;
            if (output != null) Directory.CreateDirectory(output);
            foreach (var frame in frames)
            {
                using var image = frame.Image;
                using var target = File.Create(Path.Combine(output!,frame.Time.ToString("D6")+".png"));
                image.Save(target,new PngBitmapEncoderOptions());
            }
        }
    }
}
