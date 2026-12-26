using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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

        var matchesExclusive = resource.GetMethod("MatchesExclusiveLoaderFilter", BindingFlags.Public | BindingFlags.Static);
        var getCategoryName = resource.GetMethod("GetModLoaderCategoryName", BindingFlags.Public | BindingFlags.Static);
        bool MatchesExclusive(string project, string filter) => (bool)matchesExclusive.Invoke(null, new[] { Combined(project.Split('+')), Combined(filter.Split('+')) });
        string NameOf(string loader) => (string)getCategoryName.Invoke(null, new[] { Loader(loader) });
        check(MatchesExclusive("Quilt", "Quilt"), "a Quilt-only project passes the exclusive strict filter");
        check(!MatchesExclusive("Fabric+Quilt", "Quilt") && !MatchesExclusive("Forge+NeoForge+Quilt", "Quilt") && !MatchesExclusive("Fabric", "Quilt") && !MatchesExclusive("None", "Quilt"), "projects that also belong to other loaders are excluded by strict validation");
        check(MatchesExclusive("LegacyFabric", "LegacyFabric") && !MatchesExclusive("Fabric+LegacyFabric", "LegacyFabric") && MatchesExclusive("Cleanroom", "Cleanroom") && !MatchesExclusive("Forge+Cleanroom", "Cleanroom"), "Legacy Fabric and Cleanroom use the same exclusive matching");
        check(MatchesExclusive("Forge", "Forge") && !MatchesExclusive("Fabric+Forge", "Forge"), "strict validation also applies to existing loader filters when requested");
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
        check(modrinthUrl.Contains("categories:quilt") && !modrinthUrl.Contains("categories:fabric") && modrinthUrl.Contains("project_type:mod") && modrinthUrl.Contains("limit=40"), "Modrinth Quilt filter asks for Quilt mods at the normal page size when strict validation is off");
        requestType.GetField("StrictLoader").SetValue(modQuilt, true);
        var strictQuiltUrl = (string)getModrinthAddress.Invoke(modQuilt, new object[] { "", false });
        check(strictQuiltUrl.Contains("limit=100"), "strict loader validation enlarges the Modrinth page size to reduce paging");
        requestType.GetField("StrictLoader").SetValue(modQuilt, false);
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
        var strictBox = pageFields.First(f => f.Name.Contains("CheckStrictLoader")).GetValue(modPage);
        string StrictText() => strictBox.GetType().GetProperty("Text")?.GetValue(strictBox)?.ToString();
        string StrictTip() => strictBox.GetType().GetProperty("ToolTip")?.GetValue(strictBox)?.ToString();
        bool StrictChecked() => (bool)(strictBox.GetType().GetProperty("Checked")?.GetValue(strictBox) ?? false);
        check(StrictText() == "使用严格校验" && StrictTip() == "使用严格校验，不会展示其他来源的兼容mod" && !StrictChecked(), "strict validation checkbox sits under the source filter with the mod tooltip and is off by default");
        var modSourceCombo = (System.Windows.Controls.ComboBox)pageFields.First(f => f.Name.Contains("ComboSearchSource")).GetValue(modPage);
        var modSourceItems = modSourceCombo.Items.Cast<object>().ToList();
        check(modSourceItems.Any(i => ContentOf(i) == "Quilt" && TagOf(i) == "8"), "mod source dropdown lists Quilt");
        check(modSourceItems.Any(i => ContentOf(i) == "Legacy Fabric" && TagOf(i) == "64"), "mod source dropdown lists Legacy Fabric");
        check(modSourceItems.Any(i => ContentOf(i) == "Cleanroom" && TagOf(i) == "32"), "mod source dropdown lists Cleanroom");
        check(modSourceItems.Any(i => (ContentOf(i) == "全部" || ContentOf(i) == "All") && TagOf(i) == "3") && modSourceItems.Any(i => ContentOf(i) == "CurseForge" && TagOf(i) == "1") && modSourceItems.Any(i => ContentOf(i) == "Modrinth" && TagOf(i) == "2") && modSourceItems.Any(i => ContentOf(i) == "构筑者" && TagOf(i) == "4"), "existing mod source options remain");

        var packPage = Activator.CreateInstance(resourcePage);
        pageTypeProp.SetValue(packPage, Enum.Parse(resourceTypes, "ModPack"));
        resourcePage.GetProperty("TypeName").SetValue(packPage, "整合包");
        var packStrictBox = pageFields.First(f => f.Name.Contains("CheckStrictLoader")).GetValue(packPage);
        var packStrictTip = packStrictBox.GetType().GetProperty("ToolTip")?.GetValue(packStrictBox)?.ToString();
        check(packStrictTip == "使用严格校验，不会展示其他来源的兼容整合包", "strict validation tooltip names the current resource type (modpack)");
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
        check(!(bool)requestType.GetField("StrictLoader").GetValue(inputQuilt), "strict validation stays off until the checkbox is ticked");
        strictBox.GetType().GetProperty("Checked").SetValue(strictBox, true);
        var inputQuiltStrict = loaderInput.Invoke(modPage, null);
        check((bool)requestType.GetField("StrictLoader").GetValue(inputQuiltStrict), "ticking strict validation passes the flag with the search request");
        strictBox.GetType().GetProperty("Checked").SetValue(strictBox, false);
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

        // Cleanroom 启动兼容：按 os.arch 正确挑选 x64 原生库，并且不与旧版 ICU 冲突
        var minecraftModule = asm.GetType("PCL.ModMinecraft");
        var ruleCheck = minecraftModule.GetMethod("McJsonRuleCheck", BindingFlags.Public | BindingFlags.Static);
        bool RuleOk(string arch) => (bool)ruleCheck.Invoke(null, new object[] { JArray.Parse("[{\"action\":\"allow\",\"os\":{\"name\":\"windows\",\"arch\":\"" + arch + "\"}}]") });
        check(RuleOk("x64") && !RuleOk("arm64") && !RuleOk("x86"), "os.arch library rules accept x64 natives and reject arm64/x86 ones");
        JObject IcuLib(string name, string rel) => JObject.Parse("{\"name\":\"" + name + "\",\"downloads\":{\"artifact\":{\"path\":\"" + rel + "\",\"url\":\"https://example.invalid/a.jar\",\"size\":1,\"sha1\":\"x\"}}}");
        var icuJson = new JObject { ["libraries"] = new JArray(IcuLib("com.ibm.icu:icu4j-core-mojang:51.2", "a.jar"), IcuLib("com.ibm.icu:icu4j:78.3", "b.jar")) };
        var listWithJson = minecraftModule.GetMethod("McLibListGetWithJson", BindingFlags.Public | BindingFlags.Static);
        var icuResults = ((IEnumerable)listWithJson.Invoke(null, new object[] { icuJson, false, "C:\\e2e\\" })).Cast<object>()
            .Select(e => (string)e.GetType().GetField("OriginalName", BindingFlags.Public | BindingFlags.Instance).GetValue(e)).ToList();
        check(icuResults.Contains("com.ibm.icu:icu4j:78.3") && !icuResults.Any(n => n.StartsWith("com.ibm.icu:icu4j-core-mojang:")), "newer icu4j replaces Mojang's conflicting icu4j-core-mojang entry");

        // Cleanroom 安装完成后补全：splash 配置、实例 Java 25 范围、幂等性与非 Cleanroom 守卫
        var tempRoot = Path.Combine(Path.GetTempPath(), "jimmcl-cleanroom-checks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var versionsDir = Path.Combine(tempRoot, "versions");
            Directory.CreateDirectory(Path.Combine(versionsDir, "1.12.2"));
            File.WriteAllText(Path.Combine(versionsDir, "1.12.2", "1.12.2.json"),
                "{\"id\":\"1.12.2\",\"type\":\"release\",\"mainClass\":\"net.minecraft.client.main.Main\",\"libraries\":[]}");
            var cleanDir = Path.Combine(versionsDir, "CleanroomCheck");
            Directory.CreateDirectory(cleanDir);
            File.WriteAllText(Path.Combine(cleanDir, "CleanroomCheck.json"),
                "{\"id\":\"CleanroomCheck\",\"inheritsFrom\":\"1.12.2\",\"releaseTime\":\"2017-09-18T00:00:00+00:00\",\"type\":\"release\"," +
                "\"mainClass\":\"top.outlands.foundation.boot.Foundation\",\"javaVersion\":{\"component\":\"java-runtime-epsilon\",\"majorVersion\":25}," +
                "\"libraries\":[{\"name\":\"com.cleanroommc:cleanroom:0.7.21-alpha:universal\"}]}");
            var vanillaDir = Path.Combine(versionsDir, "VanillaCheck");
            Directory.CreateDirectory(vanillaDir);
            File.WriteAllText(Path.Combine(vanillaDir, "VanillaCheck.json"),
                "{\"id\":\"VanillaCheck\",\"inheritsFrom\":\"1.12.2\",\"releaseTime\":\"2017-09-18T00:00:00+00:00\",\"type\":\"release\",\"mainClass\":\"net.minecraft.client.main.Main\",\"libraries\":[]}");

            var mcInstanceType = asm.GetTypes().First(t => t.Name == "McInstance");
            object MakeInstance(string dir)
            {
                var i = Activator.CreateInstance(mcInstanceType, new[] { (object)dir });
                mcInstanceType.GetMethod("Load", BindingFlags.Public | BindingFlags.Instance).Invoke(i, null);
                return i;
            }
            var cleanInstance = MakeInstance(cleanDir);
            var vanillaInstance = MakeInstance(vanillaDir);
            var launchModule = asm.GetType("PCL.ModLaunch");
            var disableSplash = launchModule.GetMethod("CleanroomDisableSplash", BindingFlags.Public | BindingFlags.Static);
            var applyJava = launchModule.GetMethod("CleanroomApplyInstanceJava", BindingFlags.Public | BindingFlags.Static);

            // 把版本隔离固定为使用版本文件夹本身，避免按全局设置把测试文件写进真实游戏目录
            var settingsType = asm.GetType("PCL.Settings");
            var setSetting = settingsType.GetMethod("Set", BindingFlags.Public | BindingFlags.Static);
            var hasSaved = settingsType.GetMethod("HasSaved", BindingFlags.Public | BindingFlags.Static);
            var getGeneric = settingsType.GetMethods(BindingFlags.Public | BindingFlags.Static).First(m => m.Name == "Get" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2);
            T GetSetting<T>(string key, object instance) => (T)getGeneric.MakeGenericMethod(typeof(T)).Invoke(null, new object[] { key, instance });
            setSetting.Invoke(null, new object[] { "VersionArgumentIndieV2", true, cleanInstance });
            setSetting.Invoke(null, new object[] { "VersionArgumentIndieV2", true, vanillaInstance });

            var splash = Path.Combine(cleanDir, "config", "splash.properties");
            disableSplash.Invoke(null, new object[] { cleanInstance });
            check(File.Exists(splash) && File.ReadAllText(splash).Trim() == "enabled=false", "Cleanroom install completion writes splash.properties with enabled=false when missing");
            File.WriteAllText(splash, "enabled=true\r\nbar=0xCB3D35\r\nrotate=false\r\n");
            disableSplash.Invoke(null, new object[] { cleanInstance });
            var splashAfter = File.ReadAllText(splash);
            check(splashAfter.Contains("enabled=false") && !splashAfter.Contains("enabled=true") && splashAfter.Contains("bar=0xCB3D35") && splashAfter.Contains("rotate=false"), "Cleanroom install completion disables an existing splash screen and keeps other settings");
            var beforeAgain = File.ReadAllText(splash);
            disableSplash.Invoke(null, new object[] { cleanInstance });
            check(File.ReadAllText(splash) == beforeAgain, "disabling the Cleanroom splash screen a second time is idempotent");
            File.WriteAllText(splash, "bar=0xCB3D35\r\n");
            disableSplash.Invoke(null, new object[] { cleanInstance });
            check(File.ReadAllText(splash).Contains("enabled=false") && File.ReadAllText(splash).Contains("bar=0xCB3D35"), "splash.properties without an enabled key gets one appended");

            check(!(bool)hasSaved.Invoke(null, new object[] { "VersionArgumentJavaV2", cleanInstance }), "fresh Cleanroom instance starts without a saved Java selection");
            applyJava.Invoke(null, new object[] { cleanInstance });
            var javaMode = GetSetting<int>("VersionArgumentJavaV2", cleanInstance);
            var rangeText = GetSetting<string>("VersionArgumentJavaRange", cleanInstance);
            check(javaMode == 1, "Cleanroom install completion switches the instance to automatic Java range selection");
            var coreAssembly = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "MeloongCore");
            var rangeType = coreAssembly.GetType("MeloongCore.ValueRange`1").MakeGenericType(typeof(System.Version));
            var fromString = rangeType.GetMethod("FromString", BindingFlags.Public | BindingFlags.Static);
            Func<string, System.Version> parseVersion = s => new System.Version(s);
            var range = fromString.Invoke(null, new object[] { rangeText, parseVersion });
            var contains = rangeType.GetMethod("Contains", BindingFlags.Public | BindingFlags.Instance);
            check((bool)contains.Invoke(range, new object[] { new System.Version(25, 0) }) && !(bool)contains.Invoke(range, new object[] { new System.Version(24, 0) }), "the recorded Cleanroom Java range accepts Java 25 and rejects Java 24 (range: " + rangeText + ")");

            setSetting.Invoke(null, new object[] { "VersionArgumentJavaRange", "[21.0, )", cleanInstance });
            applyJava.Invoke(null, new object[] { cleanInstance });
            check(GetSetting<string>("VersionArgumentJavaRange", cleanInstance) == "[21.0, )", "existing instance Java settings are not overwritten by Cleanroom install completion");
            setSetting.Invoke(null, new object[] { "VersionArgumentJavaV2", 0, cleanInstance });
            applyJava.Invoke(null, new object[] { cleanInstance });
            check(GetSetting<int>("VersionArgumentJavaV2", cleanInstance) == 1 && GetSetting<string>("VersionArgumentJavaRange", cleanInstance) == "[25.0, )", "an instance migrated to automatic (0) mode during install gets the explicit Cleanroom Java 25+ range");

            disableSplash.Invoke(null, new object[] { vanillaInstance });
            applyJava.Invoke(null, new object[] { vanillaInstance });
            check(!File.Exists(Path.Combine(vanillaDir, "config", "splash.properties")) && !(bool)hasSaved.Invoke(null, new object[] { "VersionArgumentJavaV2", vanillaInstance }), "Cleanroom install completion leaves non-Cleanroom instances untouched");

            var shouldComplete = launchModule.GetMethod("CleanroomShouldCompleteInstall", BindingFlags.Public | BindingFlags.Static);
            var promptTextMethod = launchModule.GetMethod("CleanroomInstallPromptText", BindingFlags.Public | BindingFlags.Static);
            check(shouldComplete.GetParameters()[0].ParameterType == typeof(Func<int>), "the Cleanroom install prompt reuses MyMsgBox and accepts an injectable answer");
            check((bool)shouldComplete.Invoke(null, new object[] { (Func<int>)(() => 1) }), "clicking the first MyMsgBox button chooses to complete the Cleanroom first-launch preparation");
            check(!(bool)shouldComplete.Invoke(null, new object[] { (Func<int>)(() => 2) }) && !(bool)shouldComplete.Invoke(null, new object[] { (Func<int>)(() => 0) }), "declining or closing the MyMsgBox skips the Cleanroom install-time completion");
            var promptText = (string)promptTextMethod.Invoke(null, null);
            check(promptText.Contains("是否现在补全") && promptText.Contains("也会自动补全") && promptText.Contains("拖慢启动速度"), "the install-complete prompt reminds that skipping it defers automatic completion to launch and slows startup");

            // 加载器互斥：选择顺序不应影响结果；清除已选加载器后恢复正常的可用性检查
            var installPageType = asm.GetTypes().First(t => t.Name == "PageDownloadInstall");
            var installPage = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(installPageType);
            const BindingFlags pageInstance = BindingFlags.Public | BindingFlags.Instance;
            installPageType.GetField("VanillaName", pageInstance).SetValue(installPage, "1.12.2");
            var fabricError = installPageType.GetMethod("LoadFabricGetError", pageInstance);
            var forgeError = installPageType.GetMethod("LoadForgeGetError", pageInstance);
            var neoForgeError = installPageType.GetMethod("LoadNeoForgeGetError", pageInstance);
            var quiltError = installPageType.GetMethod("LoadQuiltGetError", pageInstance);
            var legacyFabricError = installPageType.GetMethod("LoadLegacyFabricGetError", pageInstance);
            var cleanroomError = installPageType.GetMethod("LoadCleanroomGetError", pageInstance);
            var quiltField = installPageType.GetField("SelectedQuilt", pageInstance);
            var legacyField = installPageType.GetField("SelectedLegacyFabric", pageInstance);
            var cleanroomField = installPageType.GetField("SelectedCleanroom", pageInstance);
            var fabricField = installPageType.GetField("SelectedFabric", pageInstance);
            var forgeField = installPageType.GetField("SelectedForge", pageInstance);
            var neoForgeField = installPageType.GetField("SelectedNeoForge", pageInstance);
            var cleanroomEntryType = asm.GetTypes().First(t => t.Name == "DlCleanroomListEntry");
            var forgeEntryType = asm.GetTypes().First(t => t.Name == "DlForgeVersionEntry");
            var neoForgeEntryType = asm.GetTypes().First(t => t.Name == "DlNeoForgeListEntry");
            object Uninitialized(Type type) => System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
            string GetError(MethodInfo method) => (string)method.Invoke(installPage, null);
            void ClearLoaders() { foreach (var field in new[] { quiltField, legacyField, cleanroomField, fabricField, forgeField, neoForgeField }) field.SetValue(installPage, null); }

            // 新加载器先被选中：Fabric / Forge / NeoForge 三个入口都必须拒绝
            var newLoaders = new[] {
                new { Name = "Quilt", Field = quiltField, Value = (object)"0.24.0" },
                new { Name = "Legacy Fabric", Field = legacyField, Value = (object)"0.20.1" },
                new { Name = "Cleanroom", Field = cleanroomField, Value = Uninitialized(cleanroomEntryType) }
            };
            foreach (var loader in newLoaders) {
                ClearLoaders();
                loader.Field.SetValue(installPage, loader.Value);
                check(GetError(fabricError) == "与 " + loader.Name + " 不兼容" &&
                      GetError(forgeError) == "与 " + loader.Name + " 不兼容" &&
                      GetError(neoForgeError) == "与 " + loader.Name + " 不兼容",
                      "Fabric, Forge and NeoForge all reject " + loader.Name + " regardless of selection order");
            }

            // Forge / NeoForge / Fabric 已被选中：三个新加载器入口都必须拒绝
            var oldLoaders = new[] {
                new { Name = "Forge", Field = forgeField, Value = Uninitialized(forgeEntryType) },
                new { Name = "NeoForge", Field = neoForgeField, Value = Uninitialized(neoForgeEntryType) },
                new { Name = "Fabric", Field = fabricField, Value = (object)"0.16.0" }
            };
            foreach (var loader in oldLoaders) {
                ClearLoaders();
                loader.Field.SetValue(installPage, loader.Value);
                check(GetError(quiltError) == "与 " + loader.Name + " 不兼容" &&
                      GetError(legacyFabricError) == "与 " + loader.Name + " 不兼容" &&
                      GetError(cleanroomError) == "与 " + loader.Name + " 不兼容",
                      "Quilt, Legacy Fabric and Cleanroom all reject " + loader.Name + " regardless of selection order");
            }

            ClearLoaders();
            forgeField.SetValue(installPage, Uninitialized(forgeEntryType));
            check(GetError(fabricError) == "与 Forge 不兼容", "Fabric rejects Forge regardless of selection order");
            ClearLoaders();
            neoForgeField.SetValue(installPage, Uninitialized(neoForgeEntryType));
            check(GetError(fabricError) == "与 NeoForge 不兼容", "Fabric rejects NeoForge regardless of selection order");

            // 清除冲突加载器后不再被互斥规则挡住，可以改选其它加载器
            ClearLoaders();
            quiltField.SetValue(installPage, "0.24.0");
            check(GetError(forgeError) == "与 Quilt 不兼容" && GetError(fabricError) == "与 Quilt 不兼容",
                "Quilt blocks Forge and Fabric while selected");
            ClearLoaders();
            check(GetError(fabricError) == "获取中……" && GetError(forgeError) == "获取中……" && GetError(neoForgeError) == "获取中……",
                "clearing the selected loader removes the mutual-exclusion block and resumes normal availability checks");
            fabricField.SetValue(installPage, "0.16.0");
            check(GetError(quiltError) == "与 Fabric 不兼容" && GetError(forgeError) == "与 Fabric 不兼容",
                "after clearing Quilt a different loader can be selected and the reverse exclusion applies again");

            // Cleanroom 启动 classpath 顺序：LWJGL3 → lwjgly 兼容层 → 旧 LWJGL2（否则 lwjgl64.dll 的 JNI 同名符号会错绑 LWJGL3 原生方法）
            var libEntryType = asm.GetTypes().First(t => t.Name == "McLibEntry");
            object Lib(string name, bool natives = false)
            {
                var e = Activator.CreateInstance(libEntryType);
                libEntryType.GetField("OriginalName").SetValue(e, name);
                libEntryType.GetField("LocalPath").SetValue(e, "C:\\libs\\" + name.Replace(':', '_') + (natives ? "-natives.jar" : ".jar"));
                libEntryType.GetField("IsNatives").SetValue(e, natives);
                return e;
            }
            object Ordered(params object[] entries)
            {
                var array = Array.CreateInstance(libEntryType, entries.Length);
                for (var i = 0; i < entries.Length; i++) array.SetValue(entries[i], i);
                var method = launchModule.GetMethod("McLaunchClasspathOrder", BindingFlags.NonPublic | BindingFlags.Static);
                return ((IEnumerable)method.Invoke(null, new object[] { array })).Cast<string>().ToList();
            }
            List<string> OrderedList(params object[] entries) => (List<string>)Ordered(entries);
            string LibPath(object e) => (string)libEntryType.GetField("LocalPath").GetValue(e);
            var oldLib = Lib("org.lwjgl.lwjgl:lwjgl:2.9.4-nightly-20150209");
            var oldUtil = Lib("org.lwjgl.lwjgl:lwjgl_util:2.9.4-nightly-20150209");
            var oldNatives = Lib("org.lwjgl.lwjgl:lwjgl-platform:2.9.4-nightly-20150209", true);
            var lwjgl3OpenGl = Lib("org.lwjgl:lwjgl-opengl:3.4.3");
            var lwjgl3Core = Lib("org.lwjgl:lwjgl:3.4.3");
            var lwjgl3Natives = Lib("org.lwjgl:lwjgl:3.4.3:natives-windows", true);
            var lwjgly = Lib("com.cleanroommc:lwjgly:2.8.0");
            var cleanroomCore = Lib("com.cleanroommc:cleanroom:0.7.21-alpha:universal");
            var cleanroomOrder = OrderedList(oldLib, oldUtil, oldNatives, cleanroomCore, lwjgly, lwjgl3OpenGl, lwjgl3Core, lwjgl3Natives);
            int IndexOf(string path) => cleanroomOrder.IndexOf(path);
            check(IndexOf(LibPath(lwjgl3OpenGl)) < IndexOf(LibPath(lwjgly)) && IndexOf(LibPath(lwjgl3Core)) < IndexOf(LibPath(lwjgly)) && IndexOf(LibPath(lwjgl3Natives)) < IndexOf(LibPath(lwjgly)),
                "Cleanroom classpath puts every LWJGL3 jar before the lwjgly compatibility class");
            check(IndexOf(LibPath(lwjgly)) < IndexOf(LibPath(oldLib)) && IndexOf(LibPath(lwjgly)) < IndexOf(LibPath(oldUtil)) && !cleanroomOrder.Contains(LibPath(oldNatives)),
                "Cleanroom classpath puts lwjgly before legacy LWJGL2 jars and keeps LWJGL2 natives out of the classpath");
            var plainA = Lib("a:b:1"); var plainOld = Lib("org.lwjgl.lwjgl:lwjgl:2.9.4-nightly-20150209"); var plainB = Lib("c:d:1");
            var plainOrder = OrderedList(plainA, plainOld, plainB);
            check(plainOrder.SequenceEqual(new[] { LibPath(plainA), LibPath(plainOld), LibPath(plainB) }), "non-LWJGL3 classpath order is unchanged");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
