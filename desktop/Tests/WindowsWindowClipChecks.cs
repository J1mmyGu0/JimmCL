using System.Runtime.InteropServices;
using JimmCL.Desktop;

internal static class WindowsWindowClipChecks
{
    internal static void Run(Action<bool,string> require)
    {
        if (!OperatingSystem.IsWindows()) return;
        // A hidden native STATIC popup is enough to inspect actual HRGN state.
        // WS_VISIBLE is never set and ShowWindow is never called.
        nint window = CreateWindowExW(0,"STATIC","JimmCL isolated clipping fixture",0x80000000,
            0,0,360,240,0,0,0,0);
        require(window != 0,"create a never-visible native clipping fixture");
        nint region = CreateRectRgn(0,0,0,0);
        using var clip = new WindowsWindowClip();
        try
        {
            require(!IsWindowVisible(window),"native clip fixture never becomes visible");
            require(GetWindowRgn(window,region) == 0,"plain native window starts without an explicit region");
            require(clip.Update(window,32,1.5),"apply rounded native drawing region at 150 percent");
            require(GetWindowRgn(window,region) != 0,"Windows stores the rounded drawing region");
            GetRgnBox(region,out var box);
            require(box.Left == 0 && box.Top == 0 && box.Right == 360 && box.Bottom == 240,
                "rounded region exactly covers the client extent without extra acrylic bounds");
            require(!PtInRegion(region,0,0) && !PtInRegion(region,4,4) && PtInRegion(region,180,0) &&
                PtInRegion(region,359,120) && PtInRegion(region,180,239),
                "native region excludes rounded corner leaks and retains the last client pixels");
            // DIPs used by the 32-DIP corner resize grips remain inside HRGN.
            require(PtInRegion(region,18,18) && PtInRegion(region,341,18) &&
                PtInRegion(region,18,221) && PtInRegion(region,341,221),
                "native rounded region preserves the diagonal resize-grip hit area");
            require(clip.Update(window,32,1.5),"unchanged clip can be refreshed safely");
            require(clip.Update(window,32,1),"monitor scaling updates native corner pixels");
            GetWindowRgn(window,region);
            require(PtInRegion(region,12,12),"100 percent corner uses DIP-scaled geometry");
            require(SetWindowPos(window,0,0,0,420,280,0x0016),"resize native fixture without showing or activating it");
            require(clip.Update(window,19,1.5),"native region follows a resized glass window");
            GetWindowRgn(window,region); GetRgnBox(region,out box);
            require(box.Right == 420 && box.Bottom == 280,"native region uses the new client dimensions");
            require(clip.Update(window,0,1.5),"maximized zero-radius region updates");
            GetWindowRgn(window,region);
            require(PtInRegion(region,0,0) && PtInRegion(region,419,279),"square frame includes all client corners");
            clip.Reset();
            require(GetWindowRgn(window,region) == 0,"removing glass restores the original unrestricted region");

            nint custom = CreateRectRgn(7,9,330,220);
            if (SetWindowRgn(window,custom,false) == 0) { DeleteObject(custom); require(false,"install original-region fixture"); }
            require(clip.Update(window,19,1.5),"glass temporarily replaces an existing native region");
            clip.Reset();
            GetWindowRgn(window,region); GetRgnBox(region,out box);
            require(box.Left == 7 && box.Top == 9 && box.Right == 330 && box.Bottom == 220,
                "leaving glass restores a pre-existing native region exactly");
            require(!IsWindowVisible(window),"all native clipping and resize checks remain hidden");
        }
        finally { clip.Dispose(); DeleteObject(region); DestroyWindow(window); }

        // Even if a backend supplies nonclient insets, HRGN coordinates must
        // stay relative to the outer HWND rather than the client origin.
        window = CreateWindowExW(0,"STATIC","JimmCL hidden inset fixture",0x00CF0000,
            0,0,360,240,0,0,0,0);
        require(window != 0,"create a never-visible native inset fixture");
        region = CreateRectRgn(0,0,0,0);
        try
        {
            require(clip.Update(window,19,1.5),"clip also accepts nonclient-offset windows");
            GetWindowRgn(window,region); GetRgnBox(region,out var box);
            GetClientRect(window,out var client);
            GetWindowRect(window,out var outer);
            var origin = new NativePoint(); ClientToScreen(window,ref origin);
            require(box.Left == origin.X - outer.Left && box.Top == origin.Y - outer.Top &&
                box.Right - box.Left == client.Right && box.Bottom - box.Top == client.Bottom,
                "native clip accounts for the client-to-window offset");
            require(!IsWindowVisible(window),"native inset fixture remains hidden");
        }
        finally { clip.Reset(); DeleteObject(region); DestroyWindow(window); }
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { internal int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct NativePoint { internal int X,Y; }
    [DllImport("user32.dll",CharSet = CharSet.Unicode,ExactSpelling = true)]
    static extern nint CreateWindowExW(uint extended,string className,string title,uint style,int x,int y,int width,int height,
        nint parent,nint menu,nint instance,nint parameter);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetClientRect(nint window,out Rect rect);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetWindowRect(nint window,out Rect rect);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool ClientToScreen(nint window,ref NativePoint point);
    [DllImport("user32.dll",ExactSpelling = true)] static extern int GetWindowRgn(nint window,nint region);
    [DllImport("user32.dll",ExactSpelling = true)] static extern int SetWindowRgn(nint window,nint region,[MarshalAs(UnmanagedType.Bool)] bool redraw);
    [DllImport("user32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("gdi32.dll",ExactSpelling = true)] static extern nint CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll",ExactSpelling = true)] static extern int GetRgnBox(nint region,out Rect rect);
    [DllImport("gdi32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool PtInRegion(nint region,int x,int y);
    [DllImport("gdi32.dll",ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool DeleteObject(nint value);
}
