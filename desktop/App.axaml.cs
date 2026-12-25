using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace JimmCL.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var instance = new Mutex(true, "JimmCL.Desktop." + Environment.UserName, out bool first);
        if (!first) return 0;
        // As in PCL-CE platform startup, keep X11's retained framebuffer for
        // animated regions; use JimmCL's own .desktop identifier and Dock menu.
        var app = AppBuilder.Configure<App>().UsePlatformDetect();
        if (OperatingSystem.IsLinux())
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RESOURCE_NAME")))
                Environment.SetEnvironmentVariable("RESOURCE_NAME","JimmCL");
            app.With(new X11PlatformOptions { UseRetainedFramebuffer = true });
        }
        if (OperatingSystem.IsMacOS())
            app.With(new MacOSPlatformOptions { ShowInDock = true });
        return app.StartWithClassicDesktopLifetime(args);
    }
}
public partial class App : Application
{
    static App() => ButtonMotion.Install();
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var splash = CreateSplash();
            splash.Show();
            var main = new MainWindow();
            desktop.MainWindow = main;
            main.Opened += async (_, _) =>
            {
                await Task.Delay(5000);
                for (double opacity = 1; opacity > 0; opacity -= 0.08)
                {
                    splash.Opacity = Math.Max(0, opacity);
                    await Task.Delay(16);
                }
                splash.Close();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    internal static Bitmap LoadLogoBitmap()
    {
        using var stream = AssetLoader.Open(new Uri("avares://JimmCL/Images/jimmcl-logo.png"));
        return new Bitmap(stream);
    }

    private static Window CreateSplash()
    {
        var bitmap = LoadLogoBitmap();
        return new Window
        {
            Width = 200,
            Height = 200,
            CanResize = false,
            ShowInTaskbar = false,
            Topmost = true,
            WindowDecorations = WindowDecorations.None,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Background = Brushes.Transparent,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new Image
            {
                Source = bitmap,
                Width = 160,
                Height = 160,
                Stretch = Stretch.Uniform
            }
        };
    }
}
