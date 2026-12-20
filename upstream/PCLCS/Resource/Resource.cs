namespace PCLCS;
public static class Resource {

    /// <summary>
    /// 将 CurseForge 的 ModLoaderType 映射为 <see cref="ModLoaders"/> 枚举。
    /// </summary>
    public static ModLoaders FromCurseForgeModLoaderType(int modLoaderType) => modLoaderType switch {
        // https://docs.curseforge.com/rest-api/#tocS_ModLoaderType
        1 => ModLoaders.Forge,
        3 => ModLoaders.LiteLoader,
        4 => ModLoaders.Fabric,
        5 => ModLoaders.Quilt,
        6 => ModLoaders.NeoForge,
        _ => ModLoaders.None,
    };

    /// <summary>
    /// 获取检索 Modrinth / 构筑者等来源时用于类别（categories）筛选的加载器名称。
    /// Modrinth 的 Legacy Fabric 类别名为带连字符的 legacy-fabric；Cleanroom 没有对应类别名，直接使用其小写名称。
    /// </summary>
    public static List<string> GetModLoaderCategoryNames(ModLoaders loaders) {
        var names = new List<string>();
        foreach (ModLoaders flag in Enum.GetValues(typeof(ModLoaders))) {
            int number = Convert.ToInt32(flag);
            if (number == 0 || (number & (number - 1)) != 0) continue; // 跳过 None、All 以及组合值
            if (!loaders.HasFlag(flag)) continue;
            string name = GetModLoaderCategoryName(flag);
            if (!names.Contains(name)) names.Add(name);
        }
        return names;
    }

    /// <summary>
    /// 获取单个 Mod 加载器在 Modrinth 侧使用的类别名称（Legacy Fabric 为带连字符的 legacy-fabric）。
    /// </summary>
    public static string GetModLoaderCategoryName(ModLoaders loader) => loader switch {
        ModLoaders.LegacyFabric => "legacy-fabric",
        _ => loader.ToString().ToLowerInvariant(),
    };

    /// <summary>
    /// 该加载器筛选是否要求只显示“仅属于该加载器”的 Mod（Quilt、Legacy Fabric、Cleanroom 的新增筛选项）。
    /// </summary>
    public static bool IsExclusiveLoaderFilter(ModLoaders loaders) =>
        loaders == ModLoaders.Quilt || loaders == ModLoaders.LegacyFabric || loaders == ModLoaders.Cleanroom;

    /// <summary>
    /// 判断项目的加载器标记是否只包含所选的加载器（不包含其他加载器）。
    /// </summary>
    public static bool MatchesExclusiveLoaderFilter(ModLoaders projectLoaders, ModLoaders filter) =>
        filter != ModLoaders.None && projectLoaders == filter;

    /// <summary>
    /// 将 Mod 加载器筛选项映射为 CurseForge 搜索使用的 ModLoaderType；CurseForge 不支持该加载器时返回 0。
    /// </summary>
    public static int ToCurseForgeSearchModLoaderType(ModLoaders loaders) {
        if (loaders == ModLoaders.None) return 0;
        if (loaders.HasFlag(ModLoaders.Quilt)) return 5;
        if (loaders.HasFlag(ModLoaders.Forge)) return 1;
        if (loaders.HasFlag(ModLoaders.NeoForge)) return 6;
        if (loaders.HasFlag(ModLoaders.Fabric)) return 4;
        if (loaders.HasFlag(ModLoaders.LiteLoader)) return 3;
        return 0;
    }

    /// <summary>
    /// 将 <see cref="ModLoaders"/> 映射为 CurseForge 的单一 ModLoaderType。
    /// </summary>
    public static int ToCurseForgeModLoaderType(ModLoaders loaders) {
        if (loaders == ModLoaders.None) return 0;
        if (!loaders.Flags().IsSingle()) throw new ArgumentException($"传入的枚举值 {loaders} 并非单个 Mod Loader", nameof(loaders));
        return loaders switch {
            ModLoaders.Forge => 1,
            ModLoaders.LiteLoader => 3,
            ModLoaders.Fabric => 4,
            ModLoaders.Quilt => 5,
            ModLoaders.NeoForge => 6,
            _ => 0,
        };
    }

}
