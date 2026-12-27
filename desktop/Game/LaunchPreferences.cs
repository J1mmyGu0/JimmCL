using System.Diagnostics;
using System.Runtime.InteropServices;

namespace JimmCL.Desktop.Game;

internal static class LaunchMemory
{
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
    }

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    internal static (double Total, double Available) Read()
    {
        const double gb = 1073741824d;
        if (OperatingSystem.IsWindows())
        {
            var status = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (GlobalMemoryStatusEx(ref status)) return (status.Total / gb, status.Available / gb);
        }
        if (OperatingSystem.IsLinux())
        {
            try
            {
                long total = 0;
                foreach (string line in File.ReadLines("/proc/meminfo"))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2 || !long.TryParse(parts[1], out long kb)) continue;
                    if (parts[0] == "MemTotal:") total = kb;
                    if (parts[0] == "MemAvailable:" && total > 0) return (total / 1048576d, kb / 1048576d);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var gc = GC.GetGCMemoryInfo();
        return (gc.TotalAvailableMemoryBytes / gb, Math.Max(0, gc.TotalAvailableMemoryBytes - gc.MemoryLoadBytes) / gb);
    }

    internal static int ModCount(string path)
    {
        try
        {
            return Directory.EnumerateFiles(Path.Combine(path,"mods"))
                .Count(p => Path.GetExtension(p).ToLowerInvariant() is ".jar" or ".zip" or ".litemod");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    // PageSetupLaunch.GetRam. Round physical availability before applying the four tiers.
    internal static int AutomaticMb(double available, string loader, int mods)
    {
        available = Math.Round(available * 10) / 10;
        var (min, first, second, third) = loader switch
        {
            "" => (0.5, 1.5, 2.5, 4d),
            "OptiFine" => (0.5, 1.5, 3d, 5d),
            _ => (0.5 + mods / 150d, 1.5 + mods / 90d, 2.7 + mods / 50d, 4.5 + mods / 25d)
        };
        double give = Math.Min(available, first);
        available -= first;
        void Allocate(double delta, double fraction)
        {
            if (available < 0.1) return;
            give += Math.Min(available * fraction, delta);
            available -= delta / fraction;
        }
        Allocate(second - first, .7);
        Allocate(third - second, .4);
        Allocate(third, .15);
        return (int)Math.Round(Math.Round(Math.Max(min, give), 1) * 1024);
    }
}

public sealed partial class GameEngine
{
    internal static ProcessPriorityClass Priority(int index) => index switch
    {
        0 => ProcessPriorityClass.AboveNormal,
        2 => ProcessPriorityClass.BelowNormal,
        _ => ProcessPriorityClass.Normal
    };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetWindowTextW(IntPtr window, string title);

    internal static string LaunchText(string text, string id, string minecraft, string player, DateTime now) =>
        text.Replace("{name}", id).Replace("{version}", minecraft).Replace("{user}", player)
            .Replace("{time}", now.ToString("HH':'mm':'ss")).Replace("{date}", now.ToString("yyyy'/'M'/'d"));

    static async Task WatchTitle(Process process, string title, string id, string minecraft, string player)
    {
        if (!OperatingSystem.IsWindows() || title.Length == 0) return;
        try
        {
            while (!process.HasExited)
            {
                process.Refresh();
                var value = LaunchText(title,id,minecraft,player,DateTime.Now);
                if (process.MainWindowHandle is var handle && handle != IntPtr.Zero && process.MainWindowTitle != value)
                    SetWindowTextW(handle,value);
                await Task.Delay(1000).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
