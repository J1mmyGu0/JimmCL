using System.Diagnostics;

namespace JimmCL.Desktop.Clients;

internal sealed record HorizonRelease(
    string Tag,
    string Title,
    string MinecraftVersion,
    string FileName,
    string DownloadUrl,
    string Sha256,
    long Size,
    bool IsLegacy,
    bool Archived,
    string ChecksumsHash,
    bool SupportsCurrentPlatform)
{
    public bool CanInstall => SupportsCurrentPlatform &&
        (!Archived || (Size > 0 && !string.IsNullOrEmpty(Sha256)));
}

internal sealed class HorizonModFile
{
    public string Name { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }
}

internal sealed class HorizonModVersion
{
    public string Version { get; set; } = "";
    public string Published { get; set; } = "";
    public string Changelog { get; set; } = "";
    public string Api { get; set; } = "";
    public string Game { get; set; } = "";
    public string Side { get; set; } = "";
    public bool IsNative { get; set; }
    public List<string> Capabilities { get; } = new();
    public HorizonModFile File { get; set; } = new();
}

internal sealed class HorizonModProject
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Authors { get; } = new();
    public List<string> Owners { get; } = new();
    public string License { get; set; } = "";
    public string Source { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public List<string> Categories { get; } = new();
    public List<string> Tags { get; } = new();
    public List<HorizonModVersion> Versions { get; } = new();
    public long Downloads { get; set; }
    public int Stars { get; set; }

    public bool IsNative => string.Equals(Kind, "native-mod", StringComparison.OrdinalIgnoreCase);
    public HorizonModVersion? LatestVersion => Versions.Count == 0 ? null : Versions[0];
}

internal sealed class HorizonBuild
{
    public string Tag { get; set; } = "";
    public string BuildTag { get; set; } = "";
    public string Name { get; set; } = "";
    public string MinecraftVersion { get; set; } = "";
    public DateTime InstalledAtUtc { get; set; }
    public string VersionDir { get; set; } = "";
    public string GameDir { get; set; } = "";
}

internal sealed class HorizonInstalledMod
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string File { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public DateTime InstalledAtUtc { get; set; }
}

internal sealed class HorizonLaunchSession
{
    public string Name { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string UserType { get; set; } = "msa";
    public string Xuid { get; set; } = "";
}

internal sealed class HorizonLaunchPlan
{
    public string Executable { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string ResourcesDirectory { get; set; } = "";
    public Process? StartedProcess { get; set; }
}
