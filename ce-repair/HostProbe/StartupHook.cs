using System.Reflection;

public class StartupHook
{
    public static void Initialize()
    {
        string result = Environment.GetEnvironmentVariable("PCL_CE_PROBE");
        if (string.IsNullOrEmpty(result)) throw new InvalidOperationException("Test output path required");
        var app = Assembly.Load("Plain Craft Launcher 2");
        var type = app.GetType("PCL.ModJarInJar", true);
        var resolve = type.GetMethod("ResolveCached", BindingFlags.NonPublic | BindingFlags.Static);
        object[] args = ["nonexistent-probe.jar", null, false, false, null, null, null, null];
        var list = (System.Collections.IList)resolve.Invoke(null, args);
        var helper=Assembly.Load("PCL.CeRepair.Runtime");
        var names=(string[])helper.GetType("CeRepair.Repair").GetMethod("GetColors").Invoke(null,null);
        bool ok = (bool)args[2] && list.Count == 0 && app.Location == "" && helper.Location=="" && names.Contains("星空蓝");
        File.WriteAllText(result, System.Text.Json.JsonSerializer.Serialize(new { ok, app.FullName, loadedFromBundle = app.Location == "", pending = !(bool)args[2] }));
        Environment.Exit(ok ? 0 : 1);
    }
}
