namespace JimmCL.Desktop;

// Integer IDs are from the former homepage preset selector. Keep each source
// independent of the built-in Mojang feed and the launcher's own release notes.
// Settings store the stable card key, never the downloaded markup or a URL.
internal sealed record CommunityCard(int Id,string Kind,string Zh,string En,string Tw,string Icon,string Url)
{
    internal static readonly CommunityCard[] All =
    [
        new(2,"mc-news","Minecraft 社区新闻","Community news","Minecraft 社群新聞","ItemLanguage",
            "https://news.bugjump.net/apis/versions/latest"),
        new(4,"daily-pack","每日整合包推荐","Daily modpack","每日整合包推薦","ItemPack",
            "https://pclsub.sodamc.com/"),
        new(5,"skin-picks","Minecraft 皮肤推荐","Minecraft skin picks","Minecraft 皮膚推薦","ItemSkin",
            "https://forgepixel.com/pcl_sub_file"),
        new(8,"community-log","社区更新日志","Community changelog","社群更新日誌","BtnExtraDownload",
            "https://updatehomepage.pages.dev/UpdateHomepage.xaml"),
        new(9,"pcl-features","PCL 新功能说明书","PCL feature guide","PCL 新功能說明書","ItemHelp",
            "https://raw.gitcode.com/WForst-Breeze/WhatsNewPCL/raw/main/Custom.xaml"),
        new(11,"magazine","杂志主页","Magazine","雜誌首頁","ItemDataPack",
            "https://raw.githubusercontent.com/Neclyon/Magazine-Homepage-PCL/output/Custom.xaml"),
        new(13,"pcl-digest","Minecraft 更新摘要","Minecraft update digest","Minecraft 更新摘要","ItemResourcePack",
            "https://raw.gitcode.com/ENC_Euphony/PCL-AI-Summary-HomePage/raw/master/Custom.xaml"),
        new(14,"headlines","今日新闻热点","Today's headlines","今日新聞熱點","ItemWorld",
            "https://raw.githubusercontent.com/EYicheng/PCL2-TodayHomepage/main/index.xaml"),
        new(15,"mc-facts","Minecraft 芝士站","Minecraft trivia","Minecraft 芝士站","ItemHelp",
            "https://mkss-services.awaeric.xyz/categories"),
        new(20,"mod-picks","模组推荐","Mod picks","模組推薦","ItemMod",
            "https://pcl.xn--9iq209asnop94b.top/download/ModPage.xaml")
    ];

    internal static CommunityCard? Find(string kind) => Array.Find(All,c => c.Kind == kind);
    internal static string? FormerKind(int id) => id switch
    {
        0 => "tips",
        3 => "simple-home",
        _ => Array.Find(All,c => c.Id == id)?.Kind
    };
}
