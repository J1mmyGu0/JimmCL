namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    private IEnumerable<string> ProjectTags(Project project)
    {
        var choices = Categories(project.Kind);
        foreach (var (name, pair) in choices)
        {
            string key = CatalogSearch.Tag(project.Source, pair);
            if (key.Length > 0 && project.Tags.Contains(key, StringComparer.OrdinalIgnoreCase)) yield return name;
        }
        if (project.ShowSource) yield return project.Source.ToString();
    }

    // PageDownload*/Resource/*.xaml uses CurseForge category ID / Modrinth facet.
    private (string Name, string Tag)[] Categories(Kind kind) => kind switch
    {
        Kind.Mod =>
        [
            (T("世界元素", "World generation", "世界元素"), "406/worldgen"),
            (T("生物群系", "Biomes", "生物群系"), "407/"),
            (T("维度", "Dimensions", "維度"), "410/"),
            (T("矿物与资源", "Ores and resources", "礦物與資源"), "408/"),
            (T("天然结构", "Structures", "天然結構"), "409/"),
            (T("科技", "Technology", "科技"), "412/technology"),
            (T("管道与物流", "Pipes and logistics", "管道與物流"), "415/"),
            (T("自动化", "Automation", "自動化"), "4843/"),
            (T("能源", "Energy", "能源"), "417/"),
            (T("红石", "Redstone", "紅石"), "4558/"),
            (T("食物与烹饪", "Food and cooking", "食物與烹飪"), "436/food"),
            (T("农业", "Farming", "農業"), "416/"),
            (T("游戏机制", "Game mechanics", "遊戲機制"), "/game-mechanics"),
            (T("运输", "Transportation", "運輸"), "414/transportation"),
            (T("仓储", "Storage", "倉儲"), "420/storage"),
            (T("魔法", "Magic", "魔法"), "419/magic"),
            (T("冒险", "Adventure", "冒險"), "422/adventure"),
            (T("装饰", "Decoration", "裝飾"), "424/decoration"),
            (T("生物", "Mobs", "生物"), "411/mobs"),
            (T("实用", "Utility", "實用"), "5191/utility"),
            (T("装备与工具", "Equipment and tools", "裝備與工具"), "434/equipment"),
            (T("创造模式", "Creative mode", "創造模式"), "9026/"),
            (T("性能优化", "Optimization", "效能最佳化"), "6814/optimization"),
            (T("信息显示", "Information", "資訊顯示"), "423/"),
            (T("服务器", "Social and servers", "伺服器"), "435/social"),
            (T("支持库", "Libraries", "支援庫"), "421/library"),
        ],
        Kind.Modpack =>
        [
            (T("多人", "Multiplayer", "多人"), "4484/"),
            (T("性能优化", "Optimization", "效能最佳化"), "/optimization"),
            (T("硬核", "Challenging", "硬核"), "4479/challenging"),
            (T("战斗", "Combat", "戰鬥"), "4483/combat"),
            (T("任务", "Quests", "任務"), "4478/quests"),
            (T("科技", "Technology", "科技"), "4472/technology"),
            (T("魔法", "Magic", "魔法"), "4473/magic"),
            (T("冒险", "Adventure", "冒險"), "4475/adventure"),
            (T("水槽包", "Kitchen sink", "水槽包"), "/kitchen-sink"),
            (T("探索", "Exploration", "探索"), "4476/"),
            (T("小游戏", "Minigames", "小遊戲"), "4477/"),
            (T("科幻", "Science fiction", "科幻"), "4474/"),
            (T("空岛", "Skyblock", "空島"), "4736/"),
            (T("原版改良", "Vanilla plus", "原版改良"), "5128/"),
            (T("FTB", "FTB", "FTB"), "4487/"),
            (T("基于地图", "Map based", "基於地圖"), "4480/"),
            (T("轻量整合", "Lightweight", "輕量整合"), "4481/lightweight"),
            (T("大型整合", "Large packs", "大型整合"), "4482/"),
        ],
        Kind.Resourcepack =>
        [
            (T("原版风", "Vanilla-like", "原版風"), "403/vanilla-like"),
            (T("写实风", "Realistic", "寫實風"), "400/realistic"),
            (T("现代风", "Modern", "現代風"), "401/"),
            (T("中世纪", "Medieval", "中世紀"), "402/"),
            (T("蒸汽朋克", "Steampunk", "蒸汽龐克"), "399/"),
            (T("主题化", "Themed", "主題化"), "/themed"),
            (T("简洁", "Simplistic", "簡潔"), "/simplistic"),
            (T("装饰", "Decoration", "裝飾"), "/decoration"),
            (T("战斗", "Combat", "戰鬥"), "/combat"),
            (T("实用", "Utility", "實用"), "/utility"),
            (T("改良", "Tweaks", "改良"), "/tweaks"),
            (T("鬼畜", "Cursed", "鬼畜"), "/cursed"),
            (T("含实体", "Entities", "含實體"), "/entities"),
            (T("含声音", "Audio", "含聲音"), "/audio"),
            (T("含字体", "Fonts", "含字型"), "5244/fonts"),
            (T("含模型", "Models", "含模型"), "/models"),
            (T("含语言", "Languages", "含語言"), "/locale"),
            (T("含 UI", "UI", "含 UI"), "/gui"),
            (T("核心着色器", "Core shaders", "核心著色器"), "/core-shaders"),
            (T("动态效果", "Animated", "動態效果"), "404/"),
            (T("兼容 Mod", "Modded", "相容 Mod"), "4465/modded"),
            (T("8x 或更低", "8x or lower", "8x 或更低"), "/8x-"),
            (T("16x", "16x", "16x"), "393/16x"),
            (T("32x", "32x", "32x"), "394/32x"),
            (T("48x", "48x", "48x"), "/48x"),
            (T("64x", "64x", "64x"), "395/64x"),
            (T("128x", "128x", "128x"), "396/128x"),
            (T("256x", "256x", "256x"), "397/256x"),
            (T("512x 或更高", "512x or higher", "512x 或更高"), "398/512x+"),
        ],
        Kind.Datapack =>
        [
            (T("世界元素", "World generation", "世界元素"), "/worldgen"),
            (T("科技", "Technology", "科技"), "6951/technology"),
            (T("游戏机制", "Game mechanics", "遊戲機制"), "/game-mechanics"),
            (T("运输", "Transportation", "運輸"), "/transportation"),
            (T("仓储", "Storage", "倉儲"), "/storage"),
            (T("魔法", "Magic", "魔法"), "6952/magic"),
            (T("冒险", "Adventure", "冒險"), "6948/adventure"),
            (T("幻想", "Fantasy", "幻想"), "6949/"),
            (T("装饰", "Decoration", "裝飾"), "/decoration"),
            (T("生物", "Mobs", "生物"), "/mobs"),
            (T("实用", "Utility", "實用"), "6953/utility"),
            (T("装备与工具", "Equipment and tools", "裝備與工具"), "/equipment"),
            (T("性能优化", "Optimization", "效能最佳化"), "/optimization"),
            (T("服务器", "Social and servers", "伺服器"), "/social"),
            (T("支持库", "Libraries", "支援庫"), "6950/library"),
            (T("Mod 相关", "Mod related", "Mod 相關"), "6946/"),
        ],
        Kind.Shader =>
        [
            (T("原版风", "Vanilla-like", "原版風"), "6555/vanilla-like"),
            (T("幻想风", "Fantasy", "幻想風"), "6554/fantasy"),
            (T("写实风", "Realistic", "寫實風"), "6553/realistic"),
            (T("半写实风", "Semi-realistic", "半寫實風"), "/semi-realistic"),
            (T("卡通风", "Cartoon", "卡通風"), "/cartoon"),
            (T("彩色光照", "Colored lighting", "彩色光照"), "/colored-lighting"),
            (T("路径追踪", "Path tracing", "路徑追蹤"), "/path-tracing"),
            (T("PBR", "PBR", "PBR"), "/pbr"),
            (T("反射", "Reflections", "反射"), "/reflections"),
            (T("极低", "Very low", "極低"), "/potato"),
            (T("低", "Low", "低"), "/low"),
            (T("中", "Medium", "中"), "/medium"),
            (T("高", "High", "高"), "/high"),
            (T("原版可用", "Vanilla", "原版可用"), "/vanilla"),
            (T("Iris", "Iris", "Iris"), "/iris"),
            (T("OptiFine", "OptiFine", "OptiFine"), "/optifine"),
        ],
        Kind.World =>
        [
            (T("冒险", "Adventure", "冒險"), "248/"),
            (T("建筑", "Creation", "建築"), "249/"),
            (T("小游戏", "Minigames", "小遊戲"), "250/"),
            (T("跑酷", "Parkour", "跑酷"), "251/"),
            (T("解谜", "Puzzles", "解謎"), "252/"),
            (T("生存", "Survival", "生存"), "253/"),
            (T("需要 Mod", "Requires mods", "需要 Mod"), "4464/"),
        ],
        _ => []
    };
}
