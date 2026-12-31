using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace JimmCL.Desktop;

// Application.xaml.vb shows the original PNG at its native pixel size, always
// on top, until FormMain starts its 400 ms fade. Never take focus from the app.
internal sealed class StartupLogo : Window
{
    internal static StartupLogo? TryCreate(DesktopSettings settings)
    {
        if (!settings.ShowStartupLogo) return null;
        string file = Path.Combine(AppContext.BaseDirectory,"Images","Branding","JimmCL.png");
        if (!File.Exists(file)) return null;
        Bitmap logo;
        try { logo = new Bitmap(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { return null; }
        return new StartupLogo(logo);
    }

    StartupLogo(Bitmap logo)
    {
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = CanResize = IsHitTestVisible = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var screen = Screens.Primary;
        var size = logo.PixelSize;
        Width = size.Width / (screen?.Scaling ?? RenderScaling);
        Height = size.Height / (screen?.Scaling ?? RenderScaling);
        if (screen != null && OperatingSystem.IsWindows())
        {
            // Match SplashScreen's screen centre, including the taskbar area.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = screen.Bounds.CenterRect(new PixelRect(size)).Position;
        }
        Content = new Image { Source = logo, Stretch = Stretch.Fill };
        Closed += (_,_) => { Content = null; logo.Dispose(); };
    }

    internal void Dismiss()
    {
        if (IsVisible) Close();
    }

    internal void FadeOut(bool animate)
    {
        if (!animate) { Dismiss(); return; }
        long? start = null;
        RequestAnimationFrame(Frame);
        void Frame(TimeSpan _)
        {
            if (!IsVisible) return;
            start ??= Stopwatch.GetTimestamp();
            double t = Stopwatch.GetElapsedTime(start.Value).TotalMilliseconds / 400;
            if (t >= 1) { Dismiss(); return; }
            ((Image)Content!).Opacity = 1 - t;
            RequestAnimationFrame(Frame);
        }
    }
}
