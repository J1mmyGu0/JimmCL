using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using JimmCL.Desktop.Platform;

namespace JimmCL.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(argument => argument.Equals("--unregister-protocol", StringComparison.OrdinalIgnoreCase)))
            return JimmProtocolRegistration.Unregister() ? 0 : 1;
        using var instance = new Mutex(true, "JimmCL.Desktop." + Environment.UserName, out bool first);
        if (!first)
        {
            if (JimmProtocolRuntime.TryForward(args)) return 0;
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
        JimmProtocolRuntime.StartHosting(args);
        try
        {
            int status = app.StartWithClassicDesktopLifetime(args);
            StartupTrace.Step("exit " + status);
            return status;
        }
        finally { JimmProtocolRuntime.StopHosting(); }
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
            StartDesktop(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    internal static void StartDesktop(IClassicDesktopStyleApplicationLifetime desktop,string? data = null)
    {
        StartupTrace.Step("data-folder");
        try
        {
            data = data == null ? LocalState.DataFolder() : Directory.CreateDirectory(data).FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Do not switch to a temporary profile or overwrite a conflicting file.
            StartupTrace.Failure(ex);
            var message = new DesktopSettings().LauncherLanguage switch
            {
                "zh-CN" => "无法打开 JimmCL/Desktop 数据文件夹。请检查是否有同名文件、是否有写入权限以及磁盘空间是否充足，然后重新打开 JimmCL。",
                "zh-TW" => "無法開啟 JimmCL/Desktop 資料夾。請檢查是否有同名檔案、寫入權限和可用磁碟空間，然後重新開啟 JimmCL。",
                _ => "JimmCL could not open the JimmCL/Desktop data folder. Check for a file with the same name, write access and free disk space, then reopen JimmCL."
            };
            desktop.MainWindow = new Window
            {
                Title = "JimmCL", Width = 440, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, CanResize = false,
                Content = new TextBlock
                {
                    Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(24)
                }
            };
            return;
        }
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
