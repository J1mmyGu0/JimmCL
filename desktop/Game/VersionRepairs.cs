using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Game;

internal sealed record VersionRepairContext(string Root, string Id, string VersionDirectory,
    string MetadataPath, GameEngine.InstalledVersion Version);

internal enum VersionRepairStatus
{
    Repaired,
    NotApplicable,
    SourceUnavailable,
    SourceInvalid,
    FileChanged,
    Failed
}

internal sealed record VersionRepairResult(VersionRepairStatus Status, string? BackupPath = null);

/// <summary>
/// A locally recognizable, repairable problem that prevents a version being
/// selected on the version list. CanRepair must stay local (no network or
/// writes); RepairAsync must re-read current state after the user confirms.
/// </summary>
internal interface IVersionRepair
{
    string Key { get; }
    bool CanRepair(VersionRepairContext context);
    Task<VersionRepairResult> RepairAsync(VersionRepairContext context,
        IProgress<string>? progress, CancellationToken ct);
}

internal sealed record VersionRepairDownload(Uri Url, string Sha1);

internal sealed class VersionRepairRegistry
{
    internal static readonly VersionRepairRegistry Default = new(new VersionManifestRepairer());
    private readonly IVersionRepair[] repairers;

    internal VersionRepairRegistry(params IVersionRepair[] repairers)
    {
        this.repairers = repairers;
        if (repairers.Any(repairer => string.IsNullOrWhiteSpace(repairer.Key)) ||
            repairers.Select(repairer => repairer.Key).Distinct(StringComparer.Ordinal).Count() != repairers.Length)
            throw new ArgumentException("Version repair keys must be non-empty and unique.", nameof(repairers));
    }

    internal static VersionRepairContext Context(string root, GameEngine.InstalledVersion version)
    {
        string fullRoot = Path.GetFullPath(root);
        string directory = Path.Combine(fullRoot, "versions", version.Id);
        return new(fullRoot, version.Id, directory, Path.Combine(directory, version.Id + ".json"), version);
    }

    /// <summary>Local-only discovery for rows currently marked invalid.</summary>
    internal string? Identify(string root, GameEngine.InstalledVersion version)
    {
        if (!version.Invalid) return null;
        var context = Context(root, version);
        foreach (var repairer in repairers)
        {
            try
            {
                if (repairer.CanRepair(context)) return repairer.Key;
            }
            catch (Exception)
            {
                // A repairer may inspect arbitrary damaged metadata. Failure
                // to identify a repair must not break the version list.
            }
        }
        return null;
    }

    internal IVersionRepair? Resolve(string? key) => key is null
        ? null
        : repairers.FirstOrDefault(repairer => string.Equals(repairer.Key, key, StringComparison.Ordinal));

    internal async Task<VersionRepairResult> RunAsync(string? key, VersionRepairContext context,
        IProgress<string>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var repairer = Resolve(key);
        if (repairer is null) return new(VersionRepairStatus.NotApplicable);
        return await repairer.RepairAsync(context, progress, ct).ConfigureAwait(false);
    }
}
