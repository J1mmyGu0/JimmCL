using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Platform;

namespace JimmCL.Desktop;

internal static class Program
{
    internal static string? StartupDataOverride;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0].Equals("--unregister-protocol", StringComparison.OrdinalIgnoreCase))
            return JimmProtocolRegistration.Unregister() ? 0 : 1;
        string? isolatedData = ConfigStorage.ExplicitIsolationDirectory();
        var forwardedArgs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                isolatedData = args[++i];
                continue;
            }
            if (args[i].StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
            {
                isolatedData = args[i]["--data-dir=".Length..];
                continue;
            }
            forwardedArgs.Add(args[i]);
        }
        if (!string.IsNullOrWhiteSpace(isolatedData))
        {
            try { StartupDataOverride = Path.GetFullPath(isolatedData); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                Console.Error.WriteLine("Invalid --data-dir path: " + ex.Message);
                return 2;
            }
        }
        string[] forwarded = forwardedArgs.ToArray();
        using var instance = new Mutex(true, "JimmCL.Desktop." + Environment.UserName, out bool first);
        if (!first)
        {
            if (JimmProtocolRuntime.TryForward(args)) return 0;
            Console.Error.WriteLine("JimmCL is already running.");
            return 0;
        }
        StartupTrace.Begin();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            StartupTrace.Failure(e.ExceptionObject as Exception);
            StartupTrace.Finish();
        };
#if JIMMCL_WIN32
        // Same initialization order as Avalonia.Desktop's Windows branch.
        var app = AppBuilder.Configure<App>().UseHarfBuzz().UseWin32().UseSkia();
#else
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
#endif
        StartupTrace.Step("platform");
        JimmProtocolRuntime.StartHosting(forwarded);
        try
        {
            int status = app.StartWithClassicDesktopLifetime(forwarded);
            StartupTrace.Step("exit " + status);
            return status;
        }
        catch (Exception ex)
        {
            StartupTrace.Failure(ex);
            throw;
        }
        finally
        {
            StartupTrace.Finish();
            JimmProtocolRuntime.StopHosting();
        }
    }
}
public partial class App : Application
{
    // Avalonia.Native takes the macOS application menu title from Application.Name.
    public App() => Name = "Jimm Craft Launcher";

    static App()
    {
        ButtonMotion.Install();
        ResourcesUi.NumericText.Install();
        Window.PointerPressedEvent.AddClassHandler<Window>(ReleaseTextFocus,RoutingStrategies.Bubble,true);
    }

    static void ReleaseTextFocus(Window window,PointerPressedEventArgs e)
    {
        // Let Avalonia transfer focus to buttons and other editors first. A press
        // on a non-focusable surface otherwise leaves the previous editor active.
        if (window.FocusManager?.GetFocusedElement() is not TextBox field ||
            e.Source is not Visual target || TopLevel.GetTopLevel(field) != window ||
            e.GetCurrentPoint(window).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        if (target.GetSelfAndVisualAncestors().Any(v => v is TextBox or ScrollBar or MenuBase or OverlayPopupHost)) return;
        window.FocusManager.Focus(null,NavigationMethod.Pointer,e.KeyModifiers);
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (PlatformSettings is { } settings)
        {
            SetGlassButtonContrast(settings.GetColorValues().ContrastPreference);
            settings.ColorValuesChanged += (_,values) => SetGlassButtonContrast(values.ContrastPreference);
        }
        else SetGlassButtonContrast(default);
        StartupTrace.Step("desktop");
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            StartDesktop(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    void SetGlassButtonContrast(ColorContrastPreference contrast)
    {
        bool high = contrast == ColorContrastPreference.High;
        Resources["JimmGlassButtonFace"] = high ? Brushes.White : Resources["GlassButtonRest"];
        Resources["JimmGlassButtonHover"] = high ? Brushes.White : Resources["GlassButtonHover"];
        Resources["JimmGlassButtonDown"] = high ? Brushes.LightBlue : Resources["GlassButtonDown"];
        Resources["JimmGlassButtonLight"] = high ? 0d : 1d;
        Resources["JimmGlassButtonEdge"] = high ? Brushes.Black : Brush.Parse("#44FFFFFF");
        Resources["JimmGlassButtonHoverEdge"] = high ? Brushes.Black : Brush.Parse("#88FFFFFF");
    }

    internal static void StartDesktop(IClassicDesktopStyleApplicationLifetime desktop,string? data = null)
    {
        StartupTrace.Step("data-folder");
        data ??= Program.StartupDataOverride;
        bool storageModeLocked = data is not null;
        ConfigStorageMode storageMode = ConfigStorageMode.User;
        try
        {
            if (data == null)
            {
                storageMode = ConfigStorage.ReadBootstrap();
                data = ConfigStorage.Layout(storageMode).DataDirectory;
            }
            data = Directory.CreateDirectory(data).FullName;
            LocalState.ActiveDataDirectory = data;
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
        var settings = LocalState.Load(data, storageMode);
        StartupTrace.Configure(data,settings.SaveStartupLog);
        StartupTrace.Step("splash");
        var splash = StartupLogo.TryCreate(settings);
        MainWindow CreateMain()
        {
            StartupTrace.Step("main-window");
            var main = new MainWindow(data, settings, storageMode: storageMode, storageModeLocked: storageModeLocked);
            main.PrepareFirstPage();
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
                    main.OpeningLogo = splash;
                    main.Closed += (_,_) => splash.Dismiss();
                    main.Show();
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
