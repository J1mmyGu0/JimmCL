using System.Runtime.InteropServices;

namespace JimmCL.Desktop.Platform;

public static class NativeRules
{
    public static IMinecraftPlatformRules Current { get; } = OperatingSystem.IsMacOS()
        ? new MacOsMinecraftPlatformRules() : OperatingSystem.IsLinux()
        ? new LinuxMinecraftPlatformRules() : new WindowsMinecraftPlatformRules();
    public static IReadOnlyList<string> Classifiers(Architecture architecture) =>
        Current.GetNativeClassifierNames(architecture);
}
