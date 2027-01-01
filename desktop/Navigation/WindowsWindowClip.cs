using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace JimmCL.Desktop;

// A visual Clip cannot constrain the DWM acrylic drawn behind an HWND. Keep
// the native drawing region aligned with the client frame, and restore its
// previous region when leaving desktop glass. No window styles are changed.
internal sealed class WindowsWindowClip : IDisposable
{
    nint target, previous;
    (PixelRect Bounds,int Diameter)? applied;
    bool updating;

    internal bool Update(Window window,double radius)
    {
        if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle)
            return false;
        return Update(handle.Handle,radius,window.RenderScaling);
    }

    internal bool Update(nint handle,double radius,double scale)
    {
        if (!OperatingSystem.IsWindows() || handle == 0 || updating) return false;
        if (!GetClientRect(handle,out var client) || !GetWindowRect(handle,out var outer)) return false;
        var origin = new NativePoint();
        if (!ClientToScreen(handle,ref origin)) return false;
        var bounds = new PixelRect(origin.X - outer.Left,origin.Y - outer.Top,
            Math.Max(0,client.Right - client.Left),Math.Max(0,client.Bottom - client.Top));
        if (bounds.Width == 0 || bounds.Height == 0) return false;
        int pixels = (int)Math.Round(2 * Math.Clamp(double.IsFinite(radius) ? radius : 0,0,32) *
            (double.IsFinite(scale) && scale > 0 ? Math.Min(scale,16) : 1));
        pixels = Math.Min(pixels,Math.Min(bounds.Width,bounds.Height));
        if (target == handle && applied == (bounds,pixels)) return true;
        updating = true;
        try
        {
            if (target != handle)
            {
                ResetCore();
                target = handle;
                previous = CreateRectRgn(0,0,0,0);
                if (previous == 0) { target = 0; return false; }
                if (GetWindowRgn(handle,previous) == 0) { DeleteObject(previous); previous = 0; }
            }
            // RoundRectRgn excludes its final row/column; include the last
            // client pixel just as the rectangular zero-radius region does.
            nint region = pixels == 0
                ? CreateRectRgn(bounds.X,bounds.Y,bounds.Right,bounds.Bottom)
                : CreateRoundRectRgn(bounds.X,bounds.Y,bounds.Right + 1,bounds.Bottom + 1,pixels,pixels);
            if (region == 0) return false;
            if (SetWindowRgn(handle,region,true) == 0) { DeleteObject(region); return false; }
            // SetWindowRgn owns the successful region; never delete that handle.
            applied = (bounds,pixels);
            return true;
        }
        finally { updating = false; }
    }

    internal void Reset()
    {
        if (!OperatingSystem.IsWindows() || updating) return;
        updating = true;
        try { ResetCore(); }
        finally { updating = false; }
    }
    void ResetCore()
    {
        if (target != 0 && IsWindow(target) && SetWindowRgn(target,previous,true) != 0) previous = 0;
        if (previous != 0) DeleteObject(previous);
        target = previous = 0;
        applied = null;
    }
    public void Dispose() => Reset();

    [StructLayout(LayoutKind.Sequential)] struct NativePoint { internal int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { internal int Left,Top,Right,Bottom; }
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetClientRect(nint window,out NativeRect rect);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowRect(nint window,out NativeRect rect);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ClientToScreen(nint window,ref NativePoint point);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsWindow(nint window);
    [DllImport("user32.dll",ExactSpelling = true)] static extern int GetWindowRgn(nint window,nint region);
    [DllImport("user32.dll",ExactSpelling = true)] static extern int SetWindowRgn(nint window,nint region,[MarshalAs(UnmanagedType.Bool)] bool redraw);
    [DllImport("gdi32.dll",ExactSpelling = true)] static extern nint CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll",ExactSpelling = true)] static extern nint CreateRoundRectRgn(int left,int top,int right,int bottom,int ellipseWidth,int ellipseHeight);
    [DllImport("gdi32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DeleteObject(nint value);
}
