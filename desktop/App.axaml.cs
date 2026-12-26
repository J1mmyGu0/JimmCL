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
        if (!first)
        {
            Console.Error.WriteLine("JimmCL is already running.");
            return 0;
        }
        StartupTrace.Begin();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            StartupTrace.Failure(e.ExceptionObject as Exception);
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
        StartupTrace.Step("platform");
        int status = app.StartWithClassicDesktopLifetime(args);
        StartupTrace.Step("exit " + status);
        return status;
    }
}
public partial class App : Application
{
    static App() => ButtonMotion.Install();
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        StartupTrace.Step("desktop");
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            StartDesktop(desktop,LocalState.DataFolder());
        base.OnFrameworkInitializationCompleted();
    }

    internal static void StartDesktop(IClassicDesktopStyleApplicationLifetime desktop,string data)
    {
        StartupTrace.Step("settings");
        var settings = LocalState.Load(data);
        StartupTrace.Step("splash");
        var splash = StartupLogo.TryCreate(settings);
        MainWindow CreateMain()
        {
            StartupTrace.Step("main-window");
            var main = new MainWindow(data,settings);
            main.Opened += (_,_) =>
            {
                StartupTrace.Step("opened");
                main.RequestAnimationFrame(_ => StartupTrace.Step("first-frame"));
            };
            return main;
        }
        if (splash == null) desktop.MainWindow = CreateMain();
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
                    var main = CreateMain();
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
