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
        File.WriteAllBytes(Path.Combine(dir.FullName,"launcher-consent.v1"),[1]);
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
            require(Center(Find<Button>("NavigationTab_help")).X < Center(tab).X &&
                Center(tab).X < Center(Find<Button>("NavigationTab_settings")).X,"glass keeps Me between More and Settings");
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
            require(layers.Length == 5 && layers.All(x => !x.IsHitTestVisible && x.Children.OfType<GlassRim>().Count() == 1) &&
                !page.GetVisualDescendants().Any(v => v.BackdropEffect is BlurEffect),"desktop glass uses one static rim per surface and no individual blurs");
            require(Find<TextBlock>("ProfileWeeklyPlaytimeTotal").Text == "3 小时 58 分钟" &&
                Find<TextBlock>("ProfileJimmCLStarts").Text == "88" && Find<TextBlock>("ProfileMinecraftStarts").Text == "56" &&
                Find<TextBlock>("ProfileTotalPlaytime").Text == "134 小时 2 分钟" &&
                Find<TextBlock>("ProfileYearPlaytime").Text == "37 小时 18 分钟","glass retains local statistics");
            Capture(palette.ToString());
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
            }
            window.OpenPage("about"); Pump();
            require(!identity.IsAttachedToVisualTree() && face.Source == null,"leaving Me releases portrait and pane");
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(); dir.Delete(true); }
    }
}
