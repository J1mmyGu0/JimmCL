using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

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
            StartDesktop(desktop,LocalState.DataFolder());
        base.OnFrameworkInitializationCompleted();
    }

    internal static void StartDesktop(IClassicDesktopStyleApplicationLifetime desktop,string data)
    {
        var settings = LocalState.Load(data);
        var splash = StartupLogo.TryCreate(settings);
        if (splash == null) desktop.MainWindow = new MainWindow(data,settings);
        else
        {
            // Give the transparent window its first render before building the
            // launcher. No artificial minimum display time or second settings read.
            splash.Show();
            Dispatcher.UIThread.Post(() =>
            {
                if (!splash.IsVisible) return;
                try
                {
                    var main = new MainWindow(data,settings);
                    desktop.MainWindow = main;
                    main.Closed += (_,_) => splash.Dismiss();
                    main.Show();
                    if (main.IsVisible) splash.FadeOut(settings.Animations);
                }
                catch
                {
                    splash.Dismiss();
                    throw;
                }
            }, DispatcherPriority.Loaded);
        }
    }
}
