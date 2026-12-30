using System.Runtime.InteropServices;

namespace JimmCL.Desktop.Social;

internal readonly record struct RadminPlatform(OSPlatform OS,Architecture Cpu,string? SystemName = null)
{
    // The adapter driver must match the OS even if the launcher runs under emulation.
    private static readonly RadminPlatform Native = new(
        OperatingSystem.IsWindows() ? OSPlatform.Windows :
        OperatingSystem.IsMacOS() ? OSPlatform.OSX :
        OperatingSystem.IsLinux() ? OSPlatform.Linux :
        OperatingSystem.IsFreeBSD() ? OSPlatform.FreeBSD : OSPlatform.Create(Environment.OSVersion.Platform.ToString()),
        RuntimeInformation.OSArchitecture,PlatformName());

    private static string? PlatformName()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)) return "Windows 11";
        if (OperatingSystem.IsWindowsVersionAtLeast(10)) return "Windows 10";
        if (OperatingSystem.IsMacOS()) return $"macOS {Environment.OSVersion.Version.ToString(2)}";
        if (OperatingSystem.IsLinux()) return $"Linux {Environment.OSVersion.Version.ToString(2)}";
        return null;
    }
#if SOCIAL_HEADLESS_TESTS
    internal static RadminPlatform? TestPlatform { get; set; }
    internal static RadminPlatform Current => TestPlatform ?? Native;
#else
    internal static RadminPlatform Current => Native;
#endif

    // https://www.radmin-lan.cn/help/ lists one Windows client for these architectures.
    internal bool Supported => OS == OSPlatform.Windows && Cpu is Architecture.X86 or Architecture.X64 or Architecture.Arm64;

    internal string Label
    {
        get
        {
            string system = OS == OSPlatform.Windows ? "Windows" : OS == OSPlatform.OSX ? "macOS" :
                OS == OSPlatform.Linux ? "Linux" : OS == OSPlatform.FreeBSD ? "FreeBSD" : OS.ToString();
            string arch = Cpu switch
            {
                Architecture.X86 => "x86", Architecture.X64 => "x64",
                Architecture.Arm64 => "ARM64", Architecture.Arm => "ARM",
                _ => Cpu.ToString()
            };
            return $"{SystemName ?? system} {arch}";
        }
    }

    internal string Unavailable(DesktopContext ctx) => ctx.T(
        $"小蓝盾（Radmin LAN）不支持当前系统 {Label}，仅适用于 Windows（x86、x64 或 ARM64）。",
        $"Radmin LAN is unavailable on {Label}. It requires Windows (x86, x64 or ARM64).",
        $"小藍盾（Radmin LAN）不支援目前的系統 {Label}，僅適用於 Windows（x86、x64 或 ARM64）。");
}
