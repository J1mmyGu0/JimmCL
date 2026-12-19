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
        Func<object, string, bool> HasItem = (item, tag) => item.GetType().GetProperty("Content")?.GetValue(item)?.ToString() == "Quilt" && item.GetType().GetProperty("Tag")?.GetValue(item)?.ToString() == tag;
        check(items.Any(i => HasItem(i, "8")), "mod search loader filter offers Quilt with the Quilt flag value");
        check(items.Any(i => i.GetType().GetProperty("Content")?.GetValue(i)?.ToString() == "Fabric") && items.Any(i => i.GetType().GetProperty("Content")?.GetValue(i)?.ToString() == "Forge"), "existing loader filter options remain");
    }
}
