using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class WindowGlassChecks
{
    internal static void Run(Action<bool,string> require)
    {
        var material = new WindowMaterialOptions { Kind = "glass", DesktopBlur = true, BackdropOpacity = .28,
            Opacity = .28, Blur = 12, CornerRadius = 19, BorderWidth = 1, Shadow = 8, Tint = .15 };
        foreach (var actual in new[] { WindowTransparencyLevel.AcrylicBlur,WindowTransparencyLevel.Blur })
        {
            require(MainWindow.WindowBackdropOpacity(material,actual) == .28,"native blur exposes the requested desktop backdrop opacity");
            require(MainWindow.WindowBackdropOpacity(material with { DesktopBlur = false },actual) == 1,
                "desktop transparency is opt-in even with native blur available");
            require(MainWindow.WindowBackdropOpacity(material with { Kind = "solid" },actual) == 1,
                "solid window material retains an opaque backdrop");
        }
        foreach (var actual in new[] { WindowTransparencyLevel.None,WindowTransparencyLevel.Transparent })
            require(MainWindow.WindowBackdropOpacity(material,actual) == 1,
                "unsupported desktop blur falls back to a readable opaque launcher backdrop");
        require(MainWindow.WindowBackdropOpacity(null,WindowTransparencyLevel.AcrylicBlur) == 1,
            "built-in appearance does not expose desktop pixels");
        WindowChromeChecks.CheckGlassGrips(require);
        WindowsWindowClipChecks.Run(require);
        foreach (double scale in new[] { 1d,1.5d }) CheckWindow(material,scale,require);
    }

    static void CheckWindow(WindowMaterialOptions material,double scale,Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-window-glass-");
        var settings = new DesktopSettings
        {
            Root = Path.Combine(root.FullName,"game"), Language = "en-US", Theme = 0,
            Animations = false, ShowStartupLogo = false, UpdateMode = 2,
            HomeCards = [new("custom","Original card","<TextBlock Text=\"Original appearance\"/>")]
        };
        Directory.CreateDirectory(settings.Root);
        File.WriteAllBytes(Path.Combine(root.FullName,MainWindow.LauncherConsentFileName),[1]);
        var store = new CommunityThemeStore(root.FullName);
        var theme = store.Save(new(new CommunityTheme
        {
            Name = "Window glass fixture", BaseTheme = 42, WindowMaterial = material,
            Cards = [new("custom","Glass card","<TextBlock Text=\"Glass appearance\"/>")]
        },[]));
        store.Apply(settings,theme);
        var window = new MainWindow(root.FullName,settings);
        window.SetRenderScaling(scale);
        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(item => item.Name == name);
        bool Has(string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == text);
        void Wait(Func<bool> ready,string reason)
        {
            var clock = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(5);
            } while (!ready() && clock.ElapsedMilliseconds < 5000);
            require(ready(),reason);
        }
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } folder) return;
            Directory.CreateDirectory(folder);
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No window glass frame.");
            using var output = File.Create(Path.Combine(folder,$"window-glass-{name}-{scale*100}.png"));
            frame.Save(output,new PngBitmapEncoderOptions());
        }
        try
        {
            window.Show();
            Wait(() => Has("Glass appearance"),"saved window material restores with the startup page");
            var surface = Named<MaterialSurface>("CommunityWindowMaterial");
            var frame = Named<Border>("LauncherFrame");
            var shell = Named<Border>("CommunityShell");
            require(window.TransparencyLevelHint.Take(3).SequenceEqual(new[]
                { WindowTransparencyLevel.AcrylicBlur,WindowTransparencyLevel.Blur,WindowTransparencyLevel.Transparent }),
                "window requests native acrylic, then blur, then transparent fallback");
            var visuals = window.GetVisualDescendants().ToList();
            require(visuals.IndexOf(surface) < visuals.IndexOf(shell) && !surface.IsHitTestVisible && shell.Opacity == 1,
                "whole-window material sits behind opaque interactive shell content");
            require(surface.Bounds.Width >= frame.Bounds.Width - 2 && surface.Bounds.Height >= frame.Bounds.Height - 2,
                "whole-window material covers the launcher frame instead of only content cards");
            require(frame.CornerRadius == new CornerRadius(19),"window uses the creator's corner radius");
            if (OperatingSystem.IsWindows())
                require(frame.Margin == default && frame.Bounds.Size == window.ClientSize,
                    "Windows desktop glass has no extra transparent gutter for acrylic to paint");
            Capture("home");
            window.OpenPage("language");
            Wait(() => Has("Interface language") && window.GetVisualDescendants().OfType<ComboBox>()
                .Any(item => item.Name == "PresentationLanguage" && item.IsEffectivelyVisible),"native page remains usable with whole-window glass");
            require(ReferenceEquals(surface,Named<MaterialSurface>("CommunityWindowMaterial")) && surface.Bounds.Width > 0,
                "page navigation retains the same whole-window material surface");
            Capture("page");
            window.WindowState = WindowState.Maximized;
            Wait(() => frame.CornerRadius == default,"maximized glass frame has square desktop edges");
            window.WindowState = WindowState.Normal;
            Wait(() => frame.CornerRadius == new CornerRadius(19),"restored window recovers its chosen rounded corners");
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F12,
                KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
            Wait(() => settings.CommunityTheme == null &&
                !window.GetVisualDescendants().OfType<MaterialSurface>().Any(item => item.Name == "CommunityWindowMaterial"),
                "recovery shortcut removes whole-window glass");
            require(frame.CornerRadius == new CornerRadius(OperatingSystem.IsMacOS() ? 0 : 6) && settings.Theme == 0 &&
                window.TransparencyLevelHint.SequenceEqual(new[] { WindowTransparencyLevel.Transparent }),
                "recovery restores built-in corner radius, palette and transparency hints");
            require(frame.Margin == (OperatingSystem.IsMacOS() ? default : new Thickness(10)),
                "recovery restores the default non-glass outer gutter");
            window.ShowHome();
            Wait(() => Has("Original appearance"),"recovery retains the original native home card");
            Capture("recovered");
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(); root.Delete(true); }
    }
}
