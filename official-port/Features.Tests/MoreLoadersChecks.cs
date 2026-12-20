using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

static class MoreLoadersChecks
{
    public static void Run(Assembly asm, Action<bool, string> check)
    {
        var core = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "PCLCS");
        var loaders = core.GetType("PCLCS.ModLoaders");
        var resource = core.GetType("PCLCS.Resource");
        object Loader(string name) => Enum.Parse(loaders, name);
        int Bits(string name) => Convert.ToInt32(Loader(name));

        check(Bits("Quilt") == 8 && Bits("Cleanroom") == 32 && Bits("LegacyFabric") == 64, "new loader flags keep the existing bit layout");
        var all = Loader("All");
        check((Bits("All") & Bits("Quilt")) == Bits("Quilt") && (Bits("All") & Bits("Cleanroom")) == Bits("Cleanroom") && (Bits("All") & Bits("LegacyFabric")) == Bits("LegacyFabric"), "All includes the new mod loaders");

        var fromCf = resource.GetMethod("FromCurseForgeModLoaderType", BindingFlags.Public | BindingFlags.Static);
        var toCf = resource.GetMethod("ToCurseForgeModLoaderType", BindingFlags.Public | BindingFlags.Static);
        check(Equals(fromCf.Invoke(null, new object[] { 5 }), Loader("Quilt")), "CurseForge modLoaderType 5 maps to Quilt");
        check((int)toCf.Invoke(null, new object[] { Loader("Quilt") }) == 5, "Quilt maps back to CurseForge modLoaderType 5");
        check((int)toCf.Invoke(null, new object[] { Loader("Fabric") }) == 4, "Fabric mapping is unchanged");

        var mcVersion = core.GetType("PCLCS.McVersion");
        var ctor = mcVersion.GetConstructors().Single(c => c.GetParameters().Length == 3);
        var versionsProp = mcVersion.GetProperty("ModLoaderVersions");
        object Version(string instanceName, string json) => ctor.Invoke(new object[] { instanceName, JObject.Parse(json), null });
        IDictionary Versions(object v) => (IDictionary)versionsProp.GetValue(v);
        string Get(IDictionary d, string key) { var k = Loader(key); return d.Contains(k) ? d[k]?.ToString() : null; }

        var quilt = Version("quilt-loader-0.20.0-beta.9-1.20.1",
            "{\"id\":\"quilt-loader-0.20.0-beta.9-1.20.1\",\"inheritsFrom\":\"1.20.1\",\"releaseTime\":\"2023-06-12T00:00:00+00:00\",\"type\":\"release\"," +
            "\"libraries\":[{\"name\":\"org.quiltmc:quilt-loader:0.20.0-beta.9\"}]}");
        var quiltVersions = Versions(quilt);
        check(Get(quiltVersions, "Quilt") == "0.20.0-beta.9", "Quilt version is detected from the quilt-loader library");
        check(Get(quiltVersions, "Fabric") == null, "Quilt is no longer misreported as Fabric");

        var fabric = Version("My Fabric World",
            "{\"id\":\"fabric-loader-0.16.10-1.21\",\"inheritsFrom\":\"1.21\",\"releaseTime\":\"2024-06-13T00:00:00+00:00\",\"type\":\"release\"," +
            "\"libraries\":[{\"name\":\"net.fabricmc:fabric-loader:0.16.10\"}]}");
        check(Get(Versions(fabric), "Fabric") == "0.16.10" && Get(Versions(fabric), "LegacyFabric") == null, "regular Fabric detection is unchanged");

        var legacy = Version("My Legacy Fabric World",
            "{\"id\":\"My Legacy Fabric World\",\"inheritsFrom\":\"1.8.9\",\"releaseTime\":\"2014-12-02T00:00:00+00:00\",\"type\":\"release\"," +
            "\"libraries\":[{\"name\":\"net.legacyfabric:intermediary:1.8.9\"},{\"name\":\"net.fabricmc:fabric-loader:0.16.14\"}]}");
        var legacyVersions = Versions(legacy);
        check(Get(legacyVersions, "LegacyFabric") == "0.16.14" && Get(legacyVersions, "Fabric") == null, "Legacy Fabric instance is separated from Fabric by its intermediary library");

        var cleanroom = Version("My Cleanroom World",
            "{\"id\":\"Cleanroom-0.7.21-alpha\",\"releaseTime\":\"2017-09-18T00:00:00+00:00\",\"type\":\"release\"," +
            "\"libraries\":[{\"name\":\"com.cleanroommc:cleanroom:0.7.21-alpha:universal\"},{\"name\":\"net.minecraftforge:forge:1.12.2-14.23.5.2860\"}]}");
        var cleanroomVersions = Versions(cleanroom);
        check(Get(cleanroomVersions, "Cleanroom") == "0.7.21-alpha" && Get(cleanroomVersions, "Forge") == null, "Cleanroom instance is detected separately from Forge");

        var resourcePage = asm.GetType("PCL.PageResource");
        var page = Activator.CreateInstance(resourcePage);
        var comboField = resourcePage.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).FirstOrDefault(f => f.Name.Contains("ComboSearchLoader"));
        check(comboField != null, "resource page exposes its loader filter combo");
        var combo = (System.Windows.Controls.ComboBox)comboField.GetValue(page);
        var items = combo.Items.Cast<object>().ToList();
        Func<object, string, string, bool> HasItem = (item, name, tag) => item.GetType().GetProperty("Content")?.GetValue(item)?.ToString() == name && item.GetType().GetProperty("Tag")?.GetValue(item)?.ToString() == tag;
        check(items.Any(i => HasItem(i, "Quilt", "8")), "mod search loader filter offers Quilt with the Quilt flag value");
        check(items.Any(i => HasItem(i, "Legacy Fabric", "64")), "mod search loader filter offers Legacy Fabric with its flag value");
        check(items.Any(i => HasItem(i, "Cleanroom", "32")), "mod search loader filter offers Cleanroom with its flag value");
        check(items.Any(i => i.GetType().GetProperty("Content")?.GetValue(i)?.ToString() == "Fabric") && items.Any(i => i.GetType().GetProperty("Content")?.GetValue(i)?.ToString() == "Forge"), "existing loader filter options remain");

        var categoryNames = resource.GetMethod("GetModLoaderCategoryNames", BindingFlags.Public | BindingFlags.Static);
        var cfSearchType = resource.GetMethod("ToCurseForgeSearchModLoaderType", BindingFlags.Public | BindingFlags.Static);
        object Combined(params string[] names) => Enum.ToObject(loaders, names.Aggregate(0, (acc, n) => acc | Bits(n)));
        string CategoriesOf(params string[] names) => string.Join(",", ((IEnumerable)categoryNames.Invoke(null, new[] { Combined(names) })).Cast<string>());
        int CfOf(params string[] names) => (int)cfSearchType.Invoke(null, new[] { Combined(names) });

        check(CategoriesOf("Quilt") == "quilt", "Quilt maps to the Modrinth quilt category only");
        check(CategoriesOf("LegacyFabric") == "legacy-fabric", "Legacy Fabric maps to the Modrinth legacy-fabric category");
        check(CategoriesOf("Cleanroom") == "cleanroom", "Cleanroom uses its own lower-case category name");
        check(CategoriesOf("Forge") == "forge" && CategoriesOf("Fabric") == "fabric" && CategoriesOf("NeoForge") == "neoforge" && CategoriesOf("LiteLoader") == "liteloader", "existing loader category names are unchanged");
        check(CfOf("Quilt") == 5, "CurseForge Quilt filter maps to modLoaderType 5");
        check(CfOf("LegacyFabric") == 0 && CfOf("Cleanroom") == 0, "CurseForge has no type for Legacy Fabric or Cleanroom, so those sources are skipped");
        check(CfOf("Forge") == 1 && CfOf("Fabric") == 4 && CfOf("NeoForge") == 6 && CfOf("LiteLoader") == 3, "CurseForge existing loader mapping is unchanged");

        var exclusive = resource.GetMethod("IsExclusiveLoaderFilter", BindingFlags.Public | BindingFlags.Static);
        var matchesExclusive = resource.GetMethod("MatchesExclusiveLoaderFilter", BindingFlags.Public | BindingFlags.Static);
        var getCategoryName = resource.GetMethod("GetModLoaderCategoryName", BindingFlags.Public | BindingFlags.Static);
        bool ExclusiveOf(params string[] names) => (bool)exclusive.Invoke(null, new[] { Combined(names) });
        bool MatchesExclusive(string project, string filter) => (bool)matchesExclusive.Invoke(null, new[] { Combined(project.Split('+')), Combined(filter.Split('+')) });
        string NameOf(string loader) => (string)getCategoryName.Invoke(null, new[] { Loader(loader) });
        check(ExclusiveOf("Quilt") && ExclusiveOf("LegacyFabric") && ExclusiveOf("Cleanroom"), "new loaders use exclusive loader filtering");
        check(!ExclusiveOf("Forge") && !ExclusiveOf("Fabric") && !ExclusiveOf("NeoForge") && !ExclusiveOf("LiteLoader"), "existing loader filters keep their existing semantics");
        check(MatchesExclusive("Quilt", "Quilt"), "a Quilt-only project passes the exclusive Quilt filter");
        check(!MatchesExclusive("Fabric+Quilt", "Quilt") && !MatchesExclusive("Forge+NeoForge+Quilt", "Quilt") && !MatchesExclusive("Fabric", "Quilt") && !MatchesExclusive("None", "Quilt"), "projects that also belong to other loaders are excluded from the Quilt filter");
        check(MatchesExclusive("LegacyFabric", "LegacyFabric") && !MatchesExclusive("Fabric+LegacyFabric", "LegacyFabric") && MatchesExclusive("Cleanroom", "Cleanroom") && !MatchesExclusive("Forge+Cleanroom", "Cleanroom"), "Legacy Fabric and Cleanroom use the same exclusive matching");
        check(NameOf("LegacyFabric") == "legacy-fabric" && NameOf("Quilt") == "quilt" && NameOf("NeoForge") == "neoforge" && NameOf("Cleanroom") == "cleanroom", "single loader category names match Modrinth's legacy-fabric naming");

        var searcher = asm.GetType("PCL.ResourceSearcher");
        var requestType = asm.GetType("PCL.ResourceSearcher+SearchRequest");
        var resultType = asm.GetType("PCL.ResourceSearcher+SearchResult");
        var resourceTypes = core.GetType("PCLCS.ResourceTypes");
        var getModrinthAddress = requestType.GetMethod("GetModrinthAddress");
        var getCurseForgeAddress = requestType.GetMethod("GetCurseForgeAddress");
        object MakeRequest(string typeName, string loaderName, string gameVersion)
        {
            var request = Activator.CreateInstance(requestType, new[] { Enum.Parse(resourceTypes, typeName), Activator.CreateInstance(resultType), (object)40 });
            requestType.GetField("ModLoaders").SetValue(request, loaderName == null ? Loader("None") : Loader(loaderName));
            requestType.GetField("GameVersion").SetValue(request, gameVersion);
            requestType.GetField("Tag").SetValue(request, "");
            return request;
        }
        var modQuilt = MakeRequest("Mod", "Quilt", "1.20.1");
        var modrinthUrl = (string)getModrinthAddress.Invoke(modQuilt, new object[] { "", false });
        check(modrinthUrl.Contains("categories:quilt") && !modrinthUrl.Contains("categories:fabric") && modrinthUrl.Contains("project_type:mod") && modrinthUrl.Contains("limit=100"), "Modrinth Quilt filter asks for Quilt mods only with a larger page size");
        var curseUrl = (string)getCurseForgeAddress.Invoke(modQuilt, new object[] { "", false });
        check(curseUrl.Contains("classId=6") && curseUrl.Contains("modLoaderType=5"), "CurseForge Quilt filter uses modLoaderType 5");
        var modLegacyFabric = MakeRequest("Mod", "LegacyFabric", "1.8.9");
        var legacyFabricUrl = (string)getModrinthAddress.Invoke(modLegacyFabric, new object[] { "", false });
        check(legacyFabricUrl.Contains("categories:legacy-fabric") && legacyFabricUrl.Contains("versions:'1.8.9'"), "Modrinth Legacy Fabric filter asks for legacy-fabric mods only");
        var legacyFabricCurseUrl = (string)getCurseForgeAddress.Invoke(modLegacyFabric, new object[] { "", false });
        check(!legacyFabricCurseUrl.Contains("modLoaderType"), "CurseForge URL for Legacy Fabric carries no loader type because that source is skipped");
        var packCleanroom = MakeRequest("ModPack", "Cleanroom", "1.12.2");
        var packUrl = (string)getModrinthAddress.Invoke(packCleanroom, new object[] { "", false });
        var packCurseUrl = (string)getCurseForgeAddress.Invoke(packCleanroom, new object[] { "", false });
        check(packUrl.Contains("project_type:modpack") && packUrl.Contains("categories:cleanroom") && packUrl.Contains("versions:'1.12.2'"), "Modpack search applies the selected loader filter (Cleanroom)");
        check(packCurseUrl.Contains("classId=4471") && !packCurseUrl.Contains("modLoaderType"), "CurseForge modpack URL for Cleanroom carries no loader type because that source is skipped");

        // 来源下拉：Mod / 整合包页加入加载器作为来源选项
        var pageFields = resourcePage.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
        var pageTypeProp = resourcePage.GetProperty("PageType");
        string ContentOf(object item) => item.GetType().GetProperty("Content")?.GetValue(item)?.ToString();
        string TagOf(object item) => item.GetType().GetProperty("Tag")?.GetValue(item)?.ToString();
        var modPage = Activator.CreateInstance(resourcePage);
        pageTypeProp.SetValue(modPage, Enum.Parse(resourceTypes, "Mod"));
        var modSourceCombo = (System.Windows.Controls.ComboBox)pageFields.First(f => f.Name.Contains("ComboSearchSource")).GetValue(modPage);
        var modSourceItems = modSourceCombo.Items.Cast<object>().ToList();
        check(modSourceItems.Any(i => ContentOf(i) == "Quilt" && TagOf(i) == "8"), "mod source dropdown lists Quilt");
        check(modSourceItems.Any(i => ContentOf(i) == "Legacy Fabric" && TagOf(i) == "64"), "mod source dropdown lists Legacy Fabric");
        check(modSourceItems.Any(i => ContentOf(i) == "Cleanroom" && TagOf(i) == "32"), "mod source dropdown lists Cleanroom");
        check(modSourceItems.Any(i => (ContentOf(i) == "全部" || ContentOf(i) == "All") && TagOf(i) == "3") && modSourceItems.Any(i => ContentOf(i) == "CurseForge" && TagOf(i) == "1") && modSourceItems.Any(i => ContentOf(i) == "Modrinth" && TagOf(i) == "2") && modSourceItems.Any(i => ContentOf(i) == "构筑者" && TagOf(i) == "4"), "existing mod source options remain");

        var packPage = Activator.CreateInstance(resourcePage);
        pageTypeProp.SetValue(packPage, Enum.Parse(resourceTypes, "ModPack"));
        var packSourceCombo = (System.Windows.Controls.ComboBox)pageFields.First(f => f.Name.Contains("ComboSearchSource")).GetValue(packPage);
        var packSourceItems = packSourceCombo.Items.Cast<object>().ToList();
        check(packSourceItems.Any(i => ContentOf(i) == "Quilt" && TagOf(i) == "8") && packSourceItems.Any(i => ContentOf(i) == "Legacy Fabric") && packSourceItems.Any(i => ContentOf(i) == "Cleanroom"), "modpack source dropdown lists the new loader sources");
        check(!packSourceItems.Any(i => ContentOf(i) == "构筑者"), "builder remains exclusive to mod search");

        var getSourceLoader = resourcePage.GetMethod("GetSourceLoader", BindingFlags.Public | BindingFlags.Static);
        int SourceLoaderOf(int tag) => Convert.ToInt32(getSourceLoader.Invoke(null, new object[] { tag }));
        check(SourceLoaderOf(8) == Bits("Quilt") && SourceLoaderOf(64) == Bits("LegacyFabric") && SourceLoaderOf(32) == Bits("Cleanroom") && SourceLoaderOf(1) == 0 && SourceLoaderOf(3) == 0, "loader source tags map to their loaders and normal source tags stay unaffected");

        // 选择来源 = Quilt 后 LoaderInput 生成的请求
        var tagCombo = (System.Windows.Controls.ComboBox)pageFields.First(f => f.Name.Contains("ComboSearchTag")).GetValue(modPage);
        var loaderCombo = (System.Windows.Controls.ComboBox)pageFields.First(f => f.Name.Contains("ComboSearchLoader")).GetValue(modPage);
        var comboItemType = asm.GetType("PCL.MyComboBoxItem");
        var anyTagItem = Activator.CreateInstance(comboItemType);
        comboItemType.GetProperty("Tag").SetValue(anyTagItem, "");
        tagCombo.Items.Add(anyTagItem);
        tagCombo.SelectedItem = anyTagItem;
        loaderCombo.SelectedIndex = 0;
        modSourceCombo.SelectedItem = modSourceItems.First(i => ContentOf(i) == "Quilt");
        var loaderInput = resourcePage.GetMethod("LoaderInput", BindingFlags.NonPublic | BindingFlags.Instance);
        var inputQuilt = loaderInput.Invoke(modPage, null);
        int SourcesOf(object request) => Convert.ToInt32(requestType.GetField("Sources").GetValue(request));
        int LoadersOf(object request) => Convert.ToInt32(requestType.GetField("ModLoaders").GetValue(request));
        check(LoadersOf(inputQuilt) == Bits("Quilt") && (SourcesOf(inputQuilt) & 1) != 0 && (SourcesOf(inputQuilt) & 2) != 0 && (SourcesOf(inputQuilt) & 4) != 0, "Quilt source selection searches every mod source with the Quilt loader filter");

        modSourceCombo.SelectedIndex = 0;
        loaderCombo.SelectedItem = loaderCombo.Items.Cast<object>().First(i => ContentOf(i) == "Quilt");
        var inputLoaderOnly = loaderInput.Invoke(modPage, null);
        check(LoadersOf(inputLoaderOnly) == Bits("Quilt") && (SourcesOf(inputLoaderOnly) & 3) == 3, "loader dropdown selection still filters with all regular sources");

        packSourceCombo.SelectedItem = packSourceItems.First(i => ContentOf(i) == "Cleanroom");
        var packPageTagCombo = (System.Windows.Controls.ComboBox)pageFields.First(f => f.Name.Contains("ComboSearchTag")).GetValue(packPage);
        var packTagItem = Activator.CreateInstance(comboItemType);
        comboItemType.GetProperty("Tag").SetValue(packTagItem, "");
        packPageTagCombo.Items.Add(packTagItem);
        packPageTagCombo.SelectedItem = packTagItem;
        ((System.Windows.Controls.ComboBox)pageFields.First(f => f.Name.Contains("ComboSearchLoader")).GetValue(packPage)).SelectedIndex = 0;
        var inputPackCleanroom = loaderInput.Invoke(packPage, null);
        check(LoadersOf(inputPackCleanroom) == Bits("Cleanroom") && SourcesOf(inputPackCleanroom) == 3, "Cleanroom source selection searches both modpack sources with the Cleanroom loader filter");
    }
}
