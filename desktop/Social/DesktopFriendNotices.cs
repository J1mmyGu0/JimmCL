using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // This is an unowned native window. Hiding JimmCL to play Minecraft must
    // not minimize the notification with it, or take the focus away from Java.
    internal Window? DesktopNotices { get; private set; }
    readonly StackPanel desktopCards = new()
    {
        Margin = new Thickness(12), Spacing = 8,
        VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false
    };
    sealed class DesktopCard(Border stripe) : Grid
    {
        internal Border Stripe => stripe;
    }
    Guid? desktopNetwork;
    const int DesktopCardHeight = 64;

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll",ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll",ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool GetWindowRect(nint hwnd,out NativeRect bounds);

    Screen? NoticeScreen()
    {
        if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.HandleDescriptor == "HWND" &&
            GetWindowRect(GetForegroundWindow(),out var rect) &&
            rect.Right > rect.Left && rect.Bottom > rect.Top &&
            Screens.ScreenFromBounds(new PixelRect(rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top)) is { } active)
            return active;
        return Screens.ScreenFromWindow(FriendsWindow ?? this) ?? Screens.Primary;
    }

    internal static PixelPoint NoticePosition(PixelRect work, double scale, Size size) =>
        new(Math.Max(work.X,work.Right-(int)Math.Ceiling(size.Width*scale)),
            Math.Max(work.Y,work.Bottom-(int)Math.Ceiling(size.Height*scale)));

    void PlaceDesktopNotices(object? sender = null,EventArgs? args = null)
    {
        if (DesktopNotices is not { } window) return;
        int count = desktopCards.Children.Count;
        if (count == 0) { DismissDesktopFriendNotices(); return; }
        var screen = NoticeScreen();
        double scale = screen?.Scaling ?? RenderScaling;
        var work = screen?.WorkingArea ?? new PixelRect(Position,PixelSize.FromSize(ClientSize,scale));
        window.Width = Math.Min(332,work.Width / scale);
        window.Height = Math.Min(24 + count * DesktopCardHeight + (count-1) * 8,work.Height / scale);
        var position = NoticePosition(work,scale,new Size(window.Width,window.Height));
        if (window.Position != position) window.Position = position;
    }

    void OpenDesktopNotices()
    {
        if (DesktopNotices != null) { PlaceDesktopNotices(); return; }
        var window = new Window
        {
            Name = "DesktopFriendNotices", Title = T("好友通知","Friend notification","好友通知"), FontFamily = FontFamily,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false,
            CanResize = false, Focusable = false, IsHitTestVisible = false,
            WindowDecorations = WindowDecorations.None, WindowStartupLocation = WindowStartupLocation.Manual,
            Background = Brushes.Transparent, TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Content = desktopCards
        };
        if (OperatingSystem.IsWindows())
        {
            const uint noActivate = 0x08000000, toolWindow = 0x80, transparent = 0x20;
            Win32Properties.AddWindowStylesCallback(window,(style,extended) =>
                (style,extended | noActivate | toolWindow | transparent));
        }
        window.Closed += (_,_) =>
        {
            Screens.Changed -= PlaceDesktopNotices;
            window.ScalingChanged -= PlaceDesktopNotices;
            window.Content = null;
            desktopCards.Children.Clear();
            DesktopNotices = null;
            desktopNetwork = null;
        };
        DesktopNotices = window;
        desktopNetwork = Friends.ActiveNetwork?.Id;
        Screens.Changed += PlaceDesktopNotices;
        window.ScalingChanged += PlaceDesktopNotices;
        PlaceDesktopNotices();
        window.Show();
        // Windows can adjust the initial bounds when crossing DPI domains.
        PlaceDesktopNotices();
    }

    void DismissDesktopFriendNotices()
    {
        desktopCards.Children.Clear();
        DesktopNotices?.Close();
    }

    void UpdateDesktopNoticeTheme()
    {
        if (DesktopNotices is not { } window) return;
        window.FontFamily = FontFamily;
        foreach (var card in desktopCards.Children.OfType<DesktopCard>())
            card.Stripe.Background = header.Background;
    }
}
