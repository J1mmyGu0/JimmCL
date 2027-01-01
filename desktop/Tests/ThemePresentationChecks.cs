using System.Diagnostics;
using System.Text;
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
        File.WriteAllBytes(Path.Combine(data,"launcher-consent.v1"),[1]);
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
            Wait(() => Found("RestoreAppearance") && Found("LiquidWindowBackground"),"one tap activates the glass background");
            require(settings.CommunityTheme?.Layout.Backdrop == "desktop" && settings.Background == originalBackground &&
                Named<LiquidBackdrop>("LiquidWindowBackground").IsDesktopGlass &&
                !new CommunityThemeStore(data).CapturePackage(settings).Assets.Any(),
                "native desktop glass neither displays nor exports the user's wallpaper");
            require(settings.Theme == 0 && settings.HomeCards.Single().Kind == "custom" && settings.CommunityTheme?.Layout.SidebarSide == "left",
                "one tap retains original blue and local cards without moving the sidebar");
            Settle(); Capture("appearance-applied");
            Click("还原外观"); Wait(() => Found("GlassFinishSwitch") && !Found("LiquidWindowBackground"),"one tap restores appearance");
            require(settings.Background == originalBackground && File.Exists(originalBackground),"restore retains the previous wallpaper");
            require(!Visible<Button>().Any(b => b.Content is "清空背景图片" or "选择背景"),
                "personalization cannot select or delete a background");
            settings.Background = ""; // The rest of this fixture represents a fresh profile.
            Capture("preset");
            require(Found("RoundedPreset") && Found("LayoutConfiguration") && Found("ImportLayout") && Found("EditLayout"),
                "glass, solid rounding and layout files each have direct controls");
            Named<ToggleSwitch>("RoundedLayoutSwitch").IsChecked = true;
            Wait(() => Found("RoundedLayoutSwitch") && Found("FloatingSidebarFrame"),"floating sidebar is independent of glass");
            require(Named<Border>("LauncherFrame").CornerRadius == new CornerRadius(18) &&
                w.TransparencyLevelHint.First() == WindowTransparencyLevel.Transparent &&
                !Found("CommunityWindowMaterial") && LocalState.Load(data).WindowShape is { CornerRadius:18,FloatingSidebar:true },
                "solid curved window and detached sidebar persist without requesting acrylic");
            Click("调整圆角"); Capture("rounded");
            Named<Slider>("WindowRadius").Value = 25;
            Click("应用圆角");
            require(Found("FloatingSidebarFrame") && Named<Border>("LauncherFrame").CornerRadius == new CornerRadius(25),
                "changing the radius preserves the floating layout");
            Click("编辑配置");
            Wait(() => Found("ThemeConfiguration"),"direct layout editing opens JSON");
            var shape = CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes(Named<TextBox>("ThemeConfiguration").Text!));
            require(shape.WindowShape is { CornerRadius:25,FloatingSidebar:true } && shape.WindowMaterial == null,
                "layout file includes solid window shape without forcing a glass material");
            w.Back(); Wait(() => Found("RoundedLayoutSwitch"),"return to solid preset");
            Named<ToggleSwitch>("RoundedLayoutSwitch").IsChecked = false; Settle();
            var roundPreset = new ThemePackage(MainWindow.BuiltInAppearance(false,true),[]);
            var roundStore = new CommunityThemeStore(data);
            string roundFolder = Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") ?? data;
            var roundFile = Path.Combine(roundFolder,"JimmCL Rounded.jimmtheme");
            roundStore.Export(roundFile,roundPreset);
            roundStore.Export(Path.Combine(roundFolder,"JimmCL Rounded.json"),roundPreset);
            var reading = w.ImportLayoutConfiguration(roundFile);
            Wait(() => reading.IsCompleted,"open a portable solid preset");
            reading.GetAwaiter().GetResult(); Settle();
            require(Named<TabControl>("ThemeEditorTabs").SelectedIndex == 2 && settings.CommunityTheme == null &&
                settings.WindowShape == new WindowShapeOptions(),"direct import previews without installing");
            Click("保存并应用"); Wait(() => Found("RestoreAppearance") && Found("FloatingSidebarFrame"),"apply solid layout file");
            w.ShowHome(); Settle(); Capture("round-home");
            require(Found("HomeCard_shortcuts") && !Found("CommunityWindowMaterial") && w.RoundedLayout && settings.CommunityTheme?.Home != null,
                "imported rounded preset contains a floating launcher with no glass");
            w.OpenPage("appearance"); Settle(); Click("还原外观");
            require(settings.Theme == 0 && settings.HomeCards.Single().Kind == "custom" && settings.WindowShape == new WindowShapeOptions(),
                "restoring a solid preset recovers local cards and shape");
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
            Wait(() => Found("RestoreAppearance") && !Found("GlassQuickSettings"),"quick save returns to personalization");
            var committed = LocalState.Load(data);
            require(committed.CommunityTheme?.WindowMaterial is { Refraction: .32, Opacity: .33 } &&
                committed.CommunityTheme.Material.Opacity == .53 && committed.CommunityTheme.Layout.Backdrop == "desktop" &&
                committed.Theme == 0 && committed.HomeCards.Single().Kind == "custom",
                "quick sliders persist without replacing cards, blue preference or wallpaper-free glass");
            Click("调整效果");
            require(Named<Slider>("GlassRefraction").Value == 32 && Math.Abs(Named<Slider>("GlassCards").Value-47)<.01,
                "reopening adjustments displays the saved values");
            w.Back(); Wait(() => Found("RestoreAppearance"),"return from saved settings preview");
            Click("还原外观"); Wait(() => Found("GlassFinishSwitch") && !Found("LiquidWindowBackground"),"restore after quick save");
            Click("调整效果");
            Click("高级编辑");
            Wait(() => Found("ThemeEditorTabs"), "editor opens from settings");
            require(!Visible<Button>().Any(b => b.Content is "背景图片" or "清除背景与图标") &&
                Visible<Button>().Any(b => b.Content is "选择标题图标"),"editor separates title icons from external backgrounds");
            Capture("editor");
            Click("官方预设");
            Named<TabControl>("ThemeEditorTabs").SelectedIndex = 3; Settle();
            require(Named<CheckBox>("EnableWindowMaterial").IsChecked == true && Named<CheckBox>("EnableDesktopBlur").IsChecked == true,
                "glass example exposes separate native window material controls");
            Capture("window-material");
            var windowCheck = Named<CheckBox>("EnableWindowMaterial");
            windowCheck.IsChecked = false;
            windowCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
            require(!Named<CheckBox>("EnableDesktopBlur").IsEnabled, "turning off the window layer releases its native blur control");
            Named<TabControl>("ThemeEditorTabs").SelectedIndex = 1; Settle();
            var cardsOnly = CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes(Named<TextBox>("ThemeConfiguration").Text!));
            require(cardsOnly.WindowMaterial == null && cardsOnly.Material.Kind == "glass", "card glass survives disabling window glass");
            Click("撤销");
            Named<TabControl>("ThemeEditorTabs").SelectedIndex = 1; Settle();
            var code = Named<TextBox>("ThemeConfiguration");
            var edited = CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes(code.Text!));
            require(edited.Material.Kind == "glass" && edited.WindowMaterial is { DesktopBlur: true } && settings.CommunityTheme == null,
                "undo recovers the separate window finish and keeps the example as an unapplied draft");
            var validate = Named<Button>("ThemeValidateConfiguration");
            require(validate.TranslatePoint(new Point(0,validate.Bounds.Height),w)!.Value.Y < w.ClientSize.Height - 48,
                "validation button fits at default window size");
            var export = new CommunityThemeStore(data);
            string folder = Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") ?? data;
            var zip = Path.Combine(folder,"JimmCL Glass.jimmtheme");
            export.Export(zip, new ThemePackage(edited,[]));
            export.Export(Path.Combine(folder,"JimmCL Glass.json"), new ThemePackage(edited,[]));
            var other = new CommunityThemeStore(Path.Combine(data,"recipient"));
            var shared = other.ReadPackage(zip);
            require(shared.Theme.Author == "JimmCL" && shared.Theme.Layout.Backdrop == "desktop" && shared.Theme.BackgroundAsset == "" && shared.Theme.BaseTheme == 42 &&
                shared.Theme.WindowMaterial is { Kind: "glass", DesktopBlur: true },
                "second profile can preview portable theme with credits and blue backdrop");
            edited.Pages["language"] = new() { Kind = "grid", Rows = "Auto,*", Children = [
                new() { Kind = "text", Text = "Page template", Margin = "16,4", FontSize = 23 },
                new() { Kind = "slot", Slot = "content", Row = 1 }] };
            code.Text = "{\n  ]";
            Named<Button>("ThemeValidateConfiguration").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
            require(settings.CommunityTheme == null && Named<TextBlock>("ThemeEditorStatus").Text?.Contains("line 2") == true,
                "invalid JSON cannot apply or mutate current appearance");
            code.Text = Encoding.UTF8.GetString(CommunityThemeStore.SerializeManifest(edited));
            Named<Button>("ThemeValidateConfiguration").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
            require(Named<TabControl>("ThemeEditorTabs").SelectedIndex == 2, "validating the draft selects its preview");
            require(Found("ThemeLivePreview") && Visible<MaterialSurface>().Any(), "configuration preview renders material");
            Capture("preview");
            Named<ComboBox>("ThemePreviewPage").SelectedIndex = 1; Settle();
            require(Has("Page template"), "page preview renders local page layout without activating the page");
            Named<TabControl>("ThemeEditorTabs").SelectedIndex = 1; Settle(); Capture("configuration");
            Click("保存并应用"); Wait(() => settings.CommunityTheme != null && !Found("ThemeEditorTabs"), "save and apply returns to real settings");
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
            w.OpenPage("language"); Wait(() => Has("Page template") && Has("界面语言"), "page-specific template hosts native language controls");
            var persisted = LocalState.Load(data);
            require(persisted.CommunityTheme?.Pages.ContainsKey("language") == true, "config persists with page templates");
            w.Close(); Dispatcher.UIThread.RunJobs();
            w = new MainWindow(data,persisted);
            w.SetRenderScaling(1.5); w.Show(); Settle();
            require(Found("HomeCard_shortcuts") && Visible<MaterialSurface>().Any(), "restart restores glass appearance at 150%");
            Capture("restart");
            w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F12,
                KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
            Wait(() => persisted.CommunityTheme == null && Found("HomeCard_custom"), "recovery hotkey restores original local cards");
            require(persisted.Theme == 0 && !Visible<MaterialSurface>().Any(), "recovery restores original palette without glass");
            if (Environment.GetEnvironmentVariable("JIMMCL_TEST_LAYOUTS") is { Length: > 0 } samples)
            {
                foreach (string path in Directory.GetFiles(samples,"*.json"))
                {
                    w.Close(); Dispatcher.UIThread.RunJobs();
                    var package = export.ReadPackage(path);
                    var sample = new DesktopSettings { Language = "zh-CN", UpdateMode = 2, Root = settings.Root,
                        Animations = false, ShowStartupLogo = false, OfflineName = "Player" };
                    export.Apply(sample,export.Save(package));
                    w = new MainWindow(data,sample);
                    w.Show(); Settle();
                    require(Found("PanLaunchLeft") && Found("HomeCard_shortcuts"), "packaged sample shows native launch and shortcut controls");
                    var action = Named<Border>("PanLaunchLeft").GetVisualDescendants().OfType<Button>().Single(x => x.Height == 54);
                    var position = action.TranslatePoint(new Point(action.Bounds.Width,54),w)!.Value;
                    require(position.Y <= w.ClientSize.Height && position.X <= w.ClientSize.Width &&
                        Named<Panel>("HomeCards").Bounds.Width >= 280, "sample controls fit default window");
                    string id = Path.GetFileNameWithoutExtension(path);
                    Capture(id);
                    w.OpenPage("settings"); Settle();
                    require(Visible<ScrollViewer>().Any() && (!package.Theme.Pages.ContainsKey("settings") || Has("Your launch setup")),
                        "sample navigates to native launch settings");
                    Capture(id+"-settings");
                }
            }
        }
        finally { w.Close(); Dispatcher.UIThread.RunJobs(); root.Delete(true); }
    }
}
