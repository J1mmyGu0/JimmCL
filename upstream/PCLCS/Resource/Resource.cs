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
    /// 将用户选择的 Mod 加载器筛选扩展为实际可运行其 Mod 的加载器集合。
    /// Quilt 可以加载 Fabric 的 Mod，Legacy Fabric 的 Mod 本身就是 Fabric Mod，Cleanroom 运行的是 Forge 的 Mod。
    /// </summary>
    public static ModLoaders ExpandModLoaderFilter(ModLoaders loaders) {
        ModLoaders result = loaders;
        if (loaders.HasFlag(ModLoaders.Quilt) || loaders.HasFlag(ModLoaders.LegacyFabric)) result |= ModLoaders.Fabric;
        if (loaders.HasFlag(ModLoaders.Cleanroom)) result |= ModLoaders.Forge;
        return result;
    }

    /// <summary>
    /// 获取检索 Modrinth / 构筑者等来源时用于类别（categories）筛选的加载器名称。
    /// Modrinth 的类别只有 fabric、forge、quilt、neoforge、liteloader 等：
    /// Legacy Fabric 的 Mod 归在 fabric 类别，Cleanroom 的 Mod 归在 forge 类别。
    /// </summary>
    public static List<string> GetModLoaderCategoryNames(ModLoaders loaders) {
        loaders = ExpandModLoaderFilter(loaders);
        var names = new List<string>();
        foreach (ModLoaders flag in Enum.GetValues(typeof(ModLoaders))) {
            int number = Convert.ToInt32(flag);
            if (number == 0 || (number & (number - 1)) != 0) continue; // 跳过 None、All 以及组合值
            if (!loaders.HasFlag(flag)) continue;
            string name = flag switch {
                ModLoaders.LegacyFabric => "fabric",
                ModLoaders.Cleanroom => "forge",
                _ => flag.ToString().ToLowerInvariant(),
            };
            if (!names.Contains(name)) names.Add(name);
        }
        return names;
    }

    /// <summary>
    /// 将 Mod 加载器筛选项映射为 CurseForge 搜索使用的单一 ModLoaderType。
    /// CurseForge 一次搜索只能指定一种加载器，因此取兼容的基础加载器（Quilt / Legacy Fabric → Fabric，Cleanroom → Forge）。
    /// </summary>
    public static int ToCurseForgeSearchModLoaderType(ModLoaders loaders) {
        loaders = ExpandModLoaderFilter(loaders);
        if (loaders.HasFlag(ModLoaders.Forge)) return 1;
        if (loaders.HasFlag(ModLoaders.Fabric)) return 4;
        if (loaders.HasFlag(ModLoaders.NeoForge)) return 6;
        if (loaders.HasFlag(ModLoaders.Quilt)) return 5;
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
