using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class PaletteAppearanceChecks
{
    internal static void Run(Action<bool,string> require)
    {
        foreach (double scale in new[] { 1d,1.5d })
            foreach (string mode in new[] { "plain","rounded4","rounded18","rounded","glass-only","glass","imported" }) Check(mode,scale,require);
    }

    static void Check(string mode,double scale,Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-palette-appearance-");
        var settings = new DesktopSettings { Root = Path.Combine(root.FullName,"game"), Language = "en-US",
            Animations = false,ShowStartupLogo = false,UpdateMode = 2,HomeCards = [] };
        Directory.CreateDirectory(settings.Root);
        File.WriteAllBytes(Path.Combine(root.FullName,MainWindow.LauncherConsentFileName),[1]);
        bool glass = mode is "glass" or "glass-only";
        bool rounded = mode is not ("plain" or "imported" or "glass-only");
        int radius = mode == "rounded4" ? 4 : mode == "rounded18" ? 18 : 24;
        settings.RoundedLayout = rounded;
        settings.LayoutRadius = radius;
        if (glass)
        {
            var theme = MainWindow.BuiltInAppearance(true,rounded,radius);
            theme.Home = null;
            theme.Cards.Clear();
            theme.Layout.HomeColumns = 1;
            settings.CommunityTheme = theme;
        }
        if (mode == "imported")
        {
            var theme = new CommunityTheme { Name = "Independent imported layout", Material = new() { CornerRadius = 9 } };
            var store = new CommunityThemeStore(root.FullName);
            store.Apply(settings,store.Save(new(theme,[])));
        }
        var window = new MainWindow(root.FullName,settings);
        window.SetRenderScaling(scale);
        Window? palette = null;
        void Pump()
        {
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); palette?.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        void Wait(Func<bool> ready,string message)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.ElapsedMilliseconds < 5000) { Pump(); Thread.Sleep(5); }
            require(ready(),mode + ": " + message);
        }
        T Named<T>(Control owner,string name) where T : Control => owner.GetVisualDescendants().OfType<T>()
            .Single(control => control.Name == name);
        void Capture(Window target,string phase)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } folder) return;
            Directory.CreateDirectory(folder);
            using var image = target.CaptureRenderedFrame() ?? throw new InvalidOperationException("No palette frame.");
            using var output = File.Create(Path.Combine(folder,$"palette-{mode}-{phase}-{scale*100}.png"));
            image.Save(output,new PngBitmapEncoderOptions());
        }
        static bool Transparent(IBrush? brush) => brush is ISolidColorBrush { Color.A: 0 };
        try
        {
            window.Show();
            Wait(() => window.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "BtnAddHomeCard"),"home add action available");
            Pump();
            require(window.GlassFinish == glass && window.RoundedLayout == rounded && !settings.TwoColumnHome,
                "palette fixture starts with independent finish, geometry and column settings");
            var add = Named<Button>(window,"BtnAddHomeCard");
            var card = Named<MyCard>(window,"HomeAddCard");
            double expectedCardRadius = rounded ? radius : mode == "imported" ? 9 : 5;
            require(add.CornerRadius == new CornerRadius(expectedCardRadius) && card.GetVisualDescendants().OfType<Border>()
                .Any(border => border.CornerRadius == new CornerRadius(expectedCardRadius)),"add action follows rounded card/preset geometry");
            var hide = Named<Button>(window,"BtnHideAddHomeCard");
            double expectedHideRadius = rounded ? Math.Min(12,radius*2d/3) : 4;
            require(hide.Width == 24 && hide.Height == 24 && hide.CornerRadius == new CornerRadius(expectedHideRadius),
                "home X keeps a square 24-DIP target and follows the selected radius");
            require(rounded ? hide.Clip is RectangleGeometry clip && clip.RadiusX == expectedHideRadius && clip.RadiusY == expectedHideRadius
                : hide.Clip == null,"home X hit and hover silhouette follows rounded mode without forcing imported layouts");
            var hidePoint = hide.TranslatePoint(new Point(12,12),window)!.Value;
            window.MouseMove(hidePoint); Pump();
            require(hide.IsPointerOver && hide.GetVisualDescendants().OfType<ContentPresenter>().Any(p =>
                p.Name == "PART_ContentPresenter" && p.CornerRadius == hide.CornerRadius),"home X hover uses its own rounded shape");
            if (rounded)
            {
                var corner = hide.TranslatePoint(new Point(.2,.2),window)!.Value;
                var hit = window.InputHitTest(corner) as Visual;
                require(!ReferenceEquals(hit,hide) && hit?.GetVisualAncestors().Contains(hide) != true,
                    "home X does not capture the clipped corner outside its round hit silhouette");
            }
            Capture(window,"close-hover");
            var point = add.TranslatePoint(new Point(add.Bounds.Width / 2,add.Bounds.Height / 2),window)!.Value;
            window.MouseMove(point); Pump();
            require(Transparent(add.Background),"hover does not cover the card with an opaque tile");
            Capture(window,"hover");
            window.MouseDown(point,MouseButton.Left); Pump();
            require(Transparent(add.Background) && add.GetVisualDescendants().OfType<ContentPresenter>()
                .Any(presenter => presenter.Name == "PART_ContentPresenter" && Transparent(presenter.Background)),
                "pressed template remains transparent instead of painting a white rectangle");
            Capture(window,"pressed");
            window.MouseUp(point,MouseButton.Left);
            Wait(() => window.OwnedWindows.Any(child => child.Name == "HomeCardWindow" && child.IsVisible),"click opens the detached palette");
            palette = window.OwnedWindows.Single(child => child.Name == "HomeCardWindow");
            palette.SetRenderScaling(scale); Pump();
            var frame = Named<Border>(palette,"HomePaletteFrame");
            var content = Named<Grid>(palette,"HomePaletteContent");
            require(Transparent(content.Background),"palette content does not mask the companion window material");
            var gutter = OperatingSystem.IsMacOS() || (OperatingSystem.IsWindows() && glass) ? 0 : 10;
            require(frame.Margin == new Thickness(gutter) && frame.Margin == Named<Border>(window,"LauncherFrame").Margin,
                "launcher and detached palette agree on the native desktop glass gutter");
            require(frame.CornerRadius == new CornerRadius(!rounded ? OperatingSystem.IsMacOS() && !glass ? 0 : 6 : radius),
                "detached palette follows plain or independent rounded window preset");
            require(palette.TransparencyLevelHint.First() == (glass ? WindowTransparencyLevel.AcrylicBlur : WindowTransparencyLevel.Transparent),
                "detached palette requests the matching native transparency mode");
            require(!palette.GetVisualDescendants().Any(visual => visual.BackdropEffect is BlurEffect),
                "palette adds no per-card or per-control backdrop blur");
            var close = Named<Button>(palette,"HomePaletteClose");
            if (rounded)
            {
                require(close.Width == 28 && close.Height == 28 && Math.Abs(close.CornerRadius.TopLeft-Math.Min(14,radius*7d/9)) < .0001 &&
                    close.Clip is RectangleGeometry,$"{mode}: palette close button uses the same proportional circular rule ({close.Width}, {close.Height}, {close.CornerRadius}, {close.Clip?.GetType().Name})");
                require(Named<Button>(palette,"CardChoice_news").CornerRadius == new CornerRadius(Math.Min(28,radius)),
                    "palette choice hover surfaces follow the selected layout radius");
            }
            if (glass)
            {
                require(palette.Resources.TryGetValue("JimmDesktopFrost",out var frost) && frost is true &&
                    palette.GetVisualDescendants().OfType<MaterialSurface>().Any(),"glass palette inherits material and native frost scope");
                var choice = Named<Button>(palette,"CardChoice_news");
                palette.MouseMove(choice.TranslatePoint(new Point(20,20),palette)!.Value); Pump();
                require(Transparent(choice.Background),"palette choice hover retains the inherited glass surface");
                require(!card.GetVisualDescendants().Any(visual => visual.BackdropEffect is BlurEffect),
                    "native desktop glass add tile does not run another blur");
            }
            Capture(palette,"open"); Capture(window,"opened");
            palette.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent,Key = Key.Escape });
            Wait(() => !palette.IsVisible && !window.OwnedWindows.Contains(palette),"Escape closes and releases the owned palette");
            var previous = palette; palette = null;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => window.OwnedWindows.Any(child => child.Name == "HomeCardWindow"),"palette reopens after close");
            palette = window.OwnedWindows.Single(child => child.Name == "HomeCardWindow"); Pump();
            require(!ReferenceEquals(previous,palette) && Named<Border>(palette,"HomePaletteFrame").CornerRadius == frame.CornerRadius,
                "reopened palette recreates the same appearance without stale window state");
            var closeButton = Named<Button>(palette,"HomePaletteClose");
            var closePoint = closeButton.TranslatePoint(new Point(closeButton.Bounds.Width/2,closeButton.Bounds.Height/2),palette)!.Value;
            palette.MouseMove(closePoint); palette.MouseDown(closePoint,MouseButton.Left); palette.MouseUp(closePoint,MouseButton.Left);
            Wait(() => !palette.IsVisible,"palette close works through its real pointer hit target");
            palette = null; Pump();
            require(window.IsVisible && !window.OwnedWindows.Any(child => child.Name == "HomeCardWindow"),
                "closing the palette leaves the launcher open");
            window.MouseMove(hidePoint); window.MouseDown(hidePoint,MouseButton.Left); window.MouseUp(hidePoint,MouseButton.Left); Pump();
            require(!window.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "BtnAddHomeCard") &&
                !window.OwnedWindows.Any(child => child.Name == "HomeCardWindow"),
                "home X removes only the add tile through its actual pointer target");
        }
        finally { palette?.Close(); window.Close(); Dispatcher.UIThread.RunJobs(); root.Delete(true); }
    }
}
