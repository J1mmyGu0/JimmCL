namespace JimmCL.Desktop.ResourcesUi;

/// <summary>Canonical names shared by the resource UI, catalog APIs and instance profile detection.</summary>
internal static class LoaderOptions
{
    internal sealed record Filter(string Key, string Label, string Category, int? CurseForgeId);

    internal static readonly Filter[] New =
    [
        new("Quilt", "Quilt", "quilt", 5),
        new("LegacyFabric", "Legacy Fabric", "legacy-fabric", null),
        new("Cleanroom", "Cleanroom", "cleanroom", null)
    ];

    // All loader values that may appear in a search result. "rift" has no filter option,
    // but still counts as a loader for exclusive validation.
    internal static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "fabric", "forge", "neoforge", "quilt", "legacy-fabric", "cleanroom", "liteloader", "rift"
    };

    internal static string Canonical(string value) => NormalizeCategory(value) switch
    {
        "neoforge" => "NeoForge", "liteloader" => "LiteLoader", "legacy-fabric" => "LegacyFabric",
        "quilt" => "Quilt", "cleanroom" => "Cleanroom", "fabric" => "Fabric", "forge" => "Forge", "rift" => "Rift",
        _ => value
    };

    internal static string NormalizeCategory(string value)
    {
        string normalized = value.Trim().ToLowerInvariant().Replace("_", "-").Replace(" ", "-");
        return normalized switch
        {
            "legacyfabric" or "legacy-fabric" => "legacy-fabric",
            "neoforge" or "neo-forge" => "neoforge",
            "liteloader" or "lite-loader" => "liteloader",
            _ => normalized
        };
    }

    internal static string Category(string loader) => NormalizeCategory(loader);

    internal static int? CurseForgeId(string loader) => NormalizeCategory(loader) switch
    {
        "forge" => 1, "liteloader" => 3, "fabric" => 4, "quilt" => 5, "neoforge" => 6, _ => null
    };

    internal static string? FromCurseForgeId(int id) => id switch
    {
        1 => "forge", 3 => "liteloader", 4 => "fabric", 5 => "quilt", 6 => "neoforge", _ => null
    };

    internal static string[] LoaderTags(IEnumerable<string> tags) =>
        tags.Select(NormalizeCategory).Where(Known.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static bool MatchesExclusive(string[] loaders, string filter)
    {
        string wanted = Category(filter);
        if (wanted.Length == 0) return true;
        var unique = loaders.Select(NormalizeCategory).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return unique.Length == 1 && unique[0].Equals(wanted, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Resource pages automatically pre-filter existing instances with their compatible loader.</summary>
    internal static string? AutoFilter(string profileLoader) => NormalizeCategory(profileLoader) switch
    {
        "fabric" or "legacy-fabric" => "Fabric",
        "forge" or "cleanroom" => "Forge",
        "quilt" => "Quilt",
        "neoforge" => "NeoForge",
        "liteloader" => "LiteLoader",
        _ => null
    };
}
