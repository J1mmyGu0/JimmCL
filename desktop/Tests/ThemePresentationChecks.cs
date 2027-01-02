using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class ThemePresentationChecks
{
    internal static void Run(Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-studio-");
        var data = root.FullName;
        var settings = new DesktopSettings
        {
            Language = "zh-CN", UpdateMode = 2, Root = Path.Combine(data, "game"),
            Animations = false, ShowStartupLogo = false, Theme = 0, OfflineName = "Player",
            HomeCards = [new("custom", "Original", "<TextBlock Text=\"Test\"/>")],
            Background = Path.Combine(data,"existing-background.png")
        };
        Directory.CreateDirectory(settings.Root);
        var originalBackground = settings.Background;
        using (var pixels = new SkiaSharp.SKBitmap(8,8))
        {
            pixels.Erase(SkiaSharp.SKColors.Fuchsia);
            using var file = File.Create(originalBackground);
            pixels.Encode(file,SkiaSharp.SKEncodedImageFormat.Png,100);
        }
        File.WriteAllBytes(Path.Combine(data,MainWindow.LauncherConsentFileName),[1]);
        var w = new MainWindow(data,settings);
        IEnumerable<T> Visible<T>() where T:Control => w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        T Named<T>(string name) where T:Control => Visible<T>().First(c => c.Name == name);
        bool Found(string name) => Visible<Control>().Any(c => c.Name == name);
        bool Has(string text) => Visible<TextBlock>().Any(t => t.Text == text);
        void Wait(Func<bool> condition, string label)
        {
            var clock = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(5);
            } while (!condition() && clock.ElapsedMilliseconds < 4500);
            require(condition(),label);
        }
        void Settle() { var timer = Stopwatch.StartNew(); Wait(() => timer.ElapsedMilliseconds > 70,"layout settled"); }
        void Click(string label)
        {
            var button = Visible<Button>().FirstOrDefault(b => b.Content as string == label) ?? throw new InvalidOperationException("Missing action " + label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Settle();
        }
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } folder) return;
            Directory.CreateDirectory(folder);
            using var frame = w.CaptureRenderedFrame() ?? throw new InvalidOperationException("No studio frame.");
            using var output = File.Create(Path.Combine(folder,"studio-" + name + ".png"));
            frame.Save(output,new PngBitmapEncoderOptions());
        }
        try
        {
            w.Show(); Settle();
            w.OpenPage("appearance"); Wait(() => Found("OfficialGlassPreset"),"appearance exposes preset");
            Settle(); Capture("appearance");
            Named<ToggleSwitch>("GlassFinishSwitch").IsChecked = true;
            Wait(() => Found("GlassFinishSwitch") && Found("LiquidWindowBackground"),"one tap activates the glass background");
            require(settings.CommunityTheme?.Layout.Backdrop == "desktop" && settings.Background == originalBackground &&
                Named<LiquidBackdrop>("LiquidWindowBackground").IsDesktopGlass &&
                !new CommunityThemeStore(data).CapturePackage(settings).Assets.Any(),
                "native desktop glass neither displays nor exports the user's wallpaper");
            require(settings.Theme == 0 && settings.HomeCards.Single().Kind == "custom" && settings.CommunityTheme?.Layout.SidebarSide == "left",
                "one tap retains original blue and local cards without moving the sidebar");
            Settle(); Capture("appearance-applied");
            require(Has("Beta") && Named<RadioButton>("RadioLauncherTheme0").Content as string == "原版蓝" &&
                Named<RadioButton>("RadioLauncherTheme42").Content as string == "星空蓝","both blue labels and the Beta badge remain");
            Named<ToggleSwitch>("GlassFinishSwitch").IsChecked = false;
            Wait(() => Found("GlassFinishSwitch") && !Found("LiquidWindowBackground"),"disable glass");
            require(settings.Background == originalBackground && File.Exists(originalBackground),"restore retains the previous wallpaper");
            require(Visible<Button>().Any(b => b.Content is "选择背景") &&
                Visible<Button>().Any(b => b.Content is "清空背景图片"),"regular wallpaper actions are preserved");
            // The optional glass picture directory must not override an explicit normal wallpaper.
            var previewFolder = Directory.CreateDirectory(MainWindow.PicturesFolder(data,null));
            var previewFile = Path.Combine(previewFolder.FullName,"optional.png");
            using (var previewPixels = new SkiaSharp.SKBitmap(16,16))
            {
                previewPixels.Erase(SkiaSharp.SKColors.Blue);
                using var file = File.Create(previewFile);
                previewPixels.Encode(file,SkiaSharp.SKEncodedImageFormat.Png,100);
            }
            w.RefreshBackgroundFiles(); Settle();
            require(Named<Border>("LauncherFrame").Background is Avalonia.Media.ImageBrush { Source: Bitmap normal } &&
                normal.PixelSize.Width == 8,"the explicit background wins when glass is off");
            File.Delete(previewFile);
            settings.Background = "";
            Capture("preset");
            Named<ToggleSwitch>("RoundedLayoutSwitch").IsChecked = true;
            Wait(() => Found("FloatingSidebarFrame"),"floating sidebar is independent of glass");
            Named<Slider>("LayoutRadius").Value = 25;
            Settle();
            require(Named<Border>("LauncherFrame").CornerRadius == new CornerRadius(25) &&
                !settings.TwoColumnHome && settings.CommunityTheme == null,"live rounding is independent of glass and columns");
            Named<ToggleSwitch>("RoundedLayoutSwitch").IsChecked = false; Settle();
            Click("调整效果");
            Wait(() => Found("GlassQuickSettings") && !Found("ThemeEditorTabs"),"simple editor opens first");
            require(Found("LiquidWindowBackground") && !Found("GlassBlur") && settings.CommunityTheme == null &&
                w.TransparencyLevelHint.First() == WindowTransparencyLevel.AcrylicBlur,"live glass preview requests native blur without committing it");
            w.Back(); Wait(() => Found("OfficialGlassPreset") && !Found("LiquidWindowBackground"),"cancel preview");
            require(w.TransparencyLevelHint.First() == WindowTransparencyLevel.Transparent && settings.CommunityTheme == null,
                "leaving a preview restores the original native window");
            Click("调整效果");
            Capture("quick");
            var refraction = Named<Slider>("GlassRefraction");
            require(!Found("GlassLight"),"the quick menu cannot add a decorative background");
            refraction.Value = 32; Settle();
            require(!Found("GlassSpeed"),"the glass editor has no motion control");
            Named<Slider>("GlassCards").Value = 22; Settle();
            Click("撤销");
            require(Named<Slider>("GlassRefraction").Value == 32 && Named<Slider>("GlassCards").Value != 22 &&
                settings.CommunityTheme == null,"undo restores card opacity without losing the previous adjustment or applying it");
            Named<Slider>("GlassTransparency").Value = 67;
            Named<Slider>("GlassCards").Value = 47;
            Click("保存并应用");
            Wait(() => Found("GlassFinishSwitch") && !Found("GlassQuickSettings"),"quick save returns to personalization");
            var committed = LocalState.Load(data);
            require(committed.CommunityTheme?.WindowMaterial is { Refraction: .32, Opacity: .33 } &&
                committed.CommunityTheme.Material.Opacity == .53 && committed.CommunityTheme.Layout.Backdrop == "desktop" &&
                committed.Theme == 0 && committed.HomeCards.Single().Kind == "custom",
                "quick sliders persist without replacing cards, blue preference or wallpaper-free glass");
            Click("调整效果");
            require(Named<Slider>("GlassRefraction").Value == 32 && Math.Abs(Named<Slider>("GlassCards").Value-47)<.01,
                "reopening adjustments displays the saved values");
            w.Back(); Wait(() => Found("GlassFinishSwitch"),"return from saved settings preview");
            var export = new CommunityThemeStore(data);
            if (Environment.GetEnvironmentVariable("JIMMCL_TEST_GLASS_PRESET") is { Length: > 0 } presetPath)
            {
                var supplied = MainWindow.GlassPreset(export.ReadPackage(presetPath).Theme).Theme;
                var official = MainWindow.GlassThemeExample();
                require(supplied.WindowMaterial == official.WindowMaterial && supplied.Material == official.Material,
                    "distributed glass preset matches the in-app defaults");
            }
            var package = MainWindow.GlassPreset(export.Capture(settings));
            var sample = Path.Combine(data,"preset.json");
            export.Export(sample,package);
            var imported = MainWindow.GlassPreset(export.ReadPackage(sample).Theme);
            require(imported.Theme.WindowMaterial!.Refraction == .32 && imported.Theme.Material.Opacity == .53 &&
                imported.Theme.Cards.Count == 0 && imported.Theme.Home == null && imported.Assets.Count == 0 &&
                !File.ReadAllText(sample).Contains("Original"),"only materials round-trip through preset files");
            Named<ToggleSwitch>("TwoColumnHomeSwitch").IsChecked = true;
            settings.HomeCards.Add(new("shortcuts"));
            w.ShowHome(); Wait(() => Found("PanLaunchLeft") && Found("HomeCard_shortcuts"), "actual launch controls and configured cards remain usable");
            var launch = Named<Border>("PanLaunchLeft");
            var board = Named<Panel>("HomeCards");
            require(launch.TranslatePoint(default,w)!.Value.X < board.TranslatePoint(default,w)!.Value.X && Visible<MaterialSurface>().Any(),
                "actual page keeps launch on the left with glass cards");
            var versions = launch.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "版本选择");
            var play = launch.GetVisualDescendants().OfType<Button>().Single(x => x.Height == 54);
            require(versions.TranslatePoint(default,w)!.Value.Y > play.TranslatePoint(default,w)!.Value.Y && play.IsEnabled &&
                play.TranslatePoint(new Point(0,54),w)!.Value.Y <= w.ClientSize.Height, "official layout keeps familiar action order");
            require(Found("CommunityWindowMaterial"), "window glass is installed independently of the card finish");
            Capture("home");
            w.Width = 1130; w.Height = 695; Settle();
            require(board.Children[0].Bounds.X < board.Children[1].Bounds.X && board.Children[0].Bounds.Y == board.Children[1].Bounds.Y,
                "wide layout fits two cards in the first row");
            Capture("wide");
            var pictures = Directory.CreateDirectory(MainWindow.PicturesFolder(data,null)).FullName;
            string PathInPictures(string name) => Path.Combine(pictures,name);
            var picture = PathInPictures("背景.png");
            var sourceImage = Environment.GetEnvironmentVariable("JIMMCL_TEST_WALLPAPER") ?? originalBackground;
            File.Copy(sourceImage,picture);
            File.WriteAllText(PathInPictures("broken.png"),"incomplete");
            File.SetLastWriteTimeUtc(PathInPictures("broken.png"),DateTime.UtcNow.AddMinutes(1));
            w.RefreshBackgroundFiles(); Settle();
            require(!Named<LiquidBackdrop>("LiquidWindowBackground").IsDesktopGlass && Visible<GlassLens>().Any() &&
                w.TransparencyLevelHint.First() == WindowTransparencyLevel.Transparent,
                "a usable file behind a broken image enables the window and card lenses");
            require(settings.Background != picture && !export.CapturePackage(settings).Assets.Any(),
                "the portable picture is neither saved in the profile nor included in the layout");
            Capture("with-wallpaper");
            var secondFile = PathInPictures("new.png");
            File.Copy(originalBackground,secondFile);
            File.SetLastWriteTimeUtc(secondFile,DateTime.UtcNow.AddSeconds(3));
            w.RefreshBackgroundFiles(); Settle();
            require(Visible<GlassLens>().Any(),"a new picture refreshes the lens without rebuilding the page");
            File.Delete(secondFile);
            File.Delete(picture);
            w.RefreshBackgroundFiles(); Settle();
            require(Named<LiquidBackdrop>("LiquidWindowBackground").IsDesktopGlass && !Visible<GlassLens>().Any() &&
                w.TransparencyLevelHint.First() == WindowTransparencyLevel.AcrylicBlur,
                "removing the last usable file restores system blur and never uses a bundled image");
            Capture("desktop-restored");
            w.OpenPage("appearance"); Wait(() => Found("RadioLauncherTheme0"), "custom theme retains the palette settings");
            var originalBlue = Named<RadioButton>("RadioLauncherTheme0");
            originalBlue.IsChecked = true;
            originalBlue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
            require(settings.Theme == 0 && settings.CommunityTheme?.BaseTheme == 0 && Found("CommunityWindowMaterial"),
                "switching to original blue recolors the theme without removing glass");
            var starBlue = Named<RadioButton>("RadioLauncherTheme42");
            starBlue.IsChecked = true;
            starBlue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
            require(settings.Theme == 42 && settings.CommunityTheme?.BaseTheme == 42, "restore star blue");
            w.OpenPage("language"); Wait(() => Has("界面语言"), "native language controls remain");
            var persisted = LocalState.Load(data);
            require(persisted.CommunityTheme?.WindowMaterial?.Kind == "glass" && persisted.TwoColumnHome &&
                persisted.LayoutRadius == 25,"saved glass retains independent layout preferences");
            w.Close(); Dispatcher.UIThread.RunJobs();
            w = new MainWindow(data,persisted);
            w.SetRenderScaling(1.5); w.Show(); Settle();
            require(Found("HomeCard_shortcuts") && Visible<MaterialSurface>().Any(), "restart restores glass appearance at 150%");
            Capture("restart");
            w.OpenPage("appearance"); Settle();
            Named<ToggleSwitch>("GlassFinishSwitch").IsChecked = false; Settle();
            require(persisted.Theme == 42 && !Visible<MaterialSurface>().Any() && persisted.TwoColumnHome,
                "disabling glass preserves the chosen palette and two columns");
        }
        finally { w.Close(); Dispatcher.UIThread.RunJobs(); root.Delete(true); }
    }
}
