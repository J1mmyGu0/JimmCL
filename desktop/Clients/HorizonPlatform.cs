using System.Runtime.InteropServices;

namespace JimmCL.Desktop.Clients;

// Horizon artifacts are accepted only when the catalog actually publishes a
// package for the running OS and architecture. Never reuse Windows binaries on
// another platform or synthesize launcher shims.
internal sealed class HorizonPlatform
{
    public static HorizonPlatform Current { get; } = new();

    public string OsKey { get; }
    public string ArchKey { get; }
    public string DisplayKey => OsKey + "-" + ArchKey;
    public IReadOnlyList<string> ArchiveNames { get; }
    public string ClientBinary { get; }
    public string PrepareBinary { get; }
    public IReadOnlyList<string> MojangRuntimeKeys { get; }

    private HorizonPlatform()
    {
        bool windows = OperatingSystem.IsWindows();
        bool mac = OperatingSystem.IsMacOS();
        OsKey = windows ? "windows" : mac ? "macos" : OperatingSystem.IsLinux() ? "linux" : "unknown";
        ArchKey = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()
        };
        ClientBinary = windows ? "horizon-client.exe" : "horizon-client";
        PrepareBinary = windows ? "horizon-prepare.exe" : "horizon-prepare";
        ArchiveNames = (OsKey, ArchKey) switch
        {
            ("windows", "x64") => new[] { "horizon-windows-x64.zip" },
            ("windows", "arm64") => new[] { "horizon-windows-arm64.zip" },
            ("windows", "x86") => new[] { "horizon-windows-x86.zip" },
            ("linux", "x64") => new[] { "horizon-linux-x64.zip", "horizon-linux-amd64.zip" },
            ("linux", "arm64") => new[] { "horizon-linux-arm64.zip", "horizon-linux-aarch64.zip" },
            ("macos", "x64") => new[]
            {
                "horizon-macos-x64.zip", "horizon-mac-x64.zip", "horizon-osx-x64.zip", "horizon-darwin-x64.zip"
            },
            ("macos", "arm64") => new[]
            {
                "horizon-macos-arm64.zip", "horizon-macos-aarch64.zip", "horizon-mac-arm64.zip",
                "horizon-osx-arm64.zip"
            },
            _ => new[] { $"horizon-{OsKey}-{ArchKey}.zip" }
        };
        MojangRuntimeKeys = (OsKey, ArchKey) switch
        {
            ("windows", "x64") => new[] { "windows-x64" },
            ("windows", "arm64") => new[] { "windows-arm64" },
            ("windows", "x86") => new[] { "windows-x86" },
            ("linux", "x64") => new[] { "linux" },
            ("linux", "x86") => new[] { "linux-i386" },
            ("linux", "arm64") => new[] { "linux-arm64" },
            ("macos", "x64") => new[] { "mac-os" },
            ("macos", "arm64") => new[] { "mac-os-arm64" },
            _ => Array.Empty<string>()
        };
    }

    public bool MatchesArchiveName(string name) =>
        ArchiveNames.Any(candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase));

    public bool IsKnownArchiveName(string name) =>
        name.StartsWith("horizon-", StringComparison.OrdinalIgnoreCase) &&
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
        name.IndexOfAny(['/', '\\']) < 0;
}
