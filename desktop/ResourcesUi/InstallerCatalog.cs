// Adapted from PCL-CE's Download/Loaders view models and installer specifications.
// Apache-2.0, see ThirdParty/Community/NOTICE.md.
namespace JimmCL.Desktop.ResourcesUi;

internal sealed record InstallerGroup(string Title, InstallerItem[] Items, string? LazyKey = null, bool Expanded = false);
internal sealed record InstallerItem(string Title, string Info, string FileName, string[] Urls,
    string? Changelog = null, string? Hash = null, long Size = 0, string? Icon = null);

internal sealed partial class InstallerCatalog(DesktopContext context)
{
    internal static readonly string[] Pages = ["optifine","forge","neoforge","cleanroom","fabric","legacyfabric","labymod","liteloader"];
}
