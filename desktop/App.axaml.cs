using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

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
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
