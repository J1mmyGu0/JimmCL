using System.Collections;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

string folder = Path.GetFullPath(args[0]);
string originalFolder = Path.GetFullPath(args[1]);
int passed = 0;
void Check(bool condition, string text) { if (!condition) throw new Exception(text); Console.WriteLine("PASS " + text); passed++; }
string Hash(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));
foreach (var p in Directory.GetFiles(originalFolder, "*", SearchOption.AllDirectories))
{
    string rel = Path.GetRelativePath(originalFolder, p);
    if (rel.StartsWith("test-fixtures") || rel.StartsWith("ui-test-isolation")) continue;
    if (rel is "Plain Craft Launcher 2.dll" or "PCL.Core.dll" or "Plain Craft Launcher 2.deps.json") continue;
    Check(Hash(p) == Hash(Path.Combine(folder, rel)), "unchanged bundle member: " + rel);
}
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    string path = Path.Combine(folder, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(folder, "Plain Craft Launcher 2.dll"));
using (var metadata = assembly.GetManifestResourceStream("PCL.metadata.json")!)
{
    var json = System.Text.Json.Nodes.JsonNode.Parse(metadata)!;
    Check((string?)json["version"]?["suffix"] == "modfix.2", "embedded repair version matches release");
}
var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
var resolverType = assembly.GetType("PCL.ModJarInJar", true)!;
var resolve = resolverType.GetMethod("ResolveCached", flags)!;
var work = Path.Combine(folder, "test-fixtures", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
var jarPath = Path.Combine(work, "nested.jar");
using (var zip = ZipFile.Open(jarPath, ZipArchiveMode.Create))
{
    using (var w = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open()))
        w.Write("{\"schemaVersion\":1,\"id\":\"fixture\",\"name\":\"Fixture Mod\",\"version\":\"1.0\",\"jars\":[{\"file\":\"bad.jar\"}]}");
    using (var w = new StreamWriter(zip.CreateEntry("bad.jar").Open())) w.Write("invalid nested archive");
}
using (var zip = ZipFile.OpenRead(jarPath))
{
    var timer = Stopwatch.StartNew();
    for (int i = 0; i < 1000; i++)
    {
        object?[] a = [jarPath, zip, false, false, null, null, null, null];
        var result = (IList)resolve.Invoke(null, a)!;
        CheckOnce(result.Count == 0 && (bool)a[2]!, i);
    }
    Console.WriteLine($"1000 nested-analysis bypass calls: {timer.Elapsed.TotalMilliseconds:F2} ms");
}
void CheckOnce(bool result, int iteration) { if (!result) throw new Exception("Unexpected pending analysis"); if (iteration == 0) Check(true, "malformed embedded jar cannot block top-level operations"); }
var localType = assembly.GetType("PCL.ModLocalComp+LocalCompFile", true)!;
var paths = Assembly.Load("PCL.Core").GetType("PCL.Core.App.Paths", true)!;
foreach (var prop in new[] { "Data", "SharedData", "SharedLocalData", "OldSharedData", "Temp" }) paths.GetProperty(prop)!.SetValue(null, work);
File.WriteAllText(Path.Combine(work, "config.v1.json"), "{}");
File.WriteAllText(Path.Combine(work, "config.v1.yml"), "{}");
var config = Assembly.Load("PCL.Core").GetType("PCL.Core.App.Configuration.ConfigService", true)!;
config.GetMethod("_InitializeConfigItems", flags)!.Invoke(null, null);
config.GetField("_isConfigItemsInitialized", flags)!.SetValue(null, true);
config.GetMethod("_InitializeProviders", flags)!.Invoke(null, null);
config.GetField("_isProvidersInitialized", flags)!.SetValue(null, true);
var local = Activator.CreateInstance(localType, jarPath)!;
localType.GetMethod("Load", flags)!.Invoke(local, [false]);
Check((string)localType.GetProperty("Name", flags)!.GetValue(local)! == "Fixture Mod", "ordinary mod metadata still loads with invalid nested archive");
Check(!(bool)localType.GetProperty("JijPending", flags)!.GetValue(local)!, "pending flag never blocks normal operations");
// Real Windows filesystem semantics: no rename/delete is attempted on user files.
var renamed = jarPath + ".disabled";
File.Move(jarPath, renamed); Check(File.Exists(renamed), "disable fixture by rename");
File.Move(renamed, jarPath); Check(File.Exists(jarPath), "enable fixture by rename");
using (var locked = new FileStream(jarPath, FileMode.Open, FileAccess.Read, FileShare.Read))
{
    try { File.Move(jarPath, renamed); throw new Exception("Real lock was ignored"); }
    catch (IOException ex) { Check((ex.HResult & 0xffff) == 32, "real sharing violation remains enforced by Windows"); }
}
File.Delete(jarPath); Check(!File.Exists(jarPath), "delete fixture after releasing real lock");
using var before = ModuleDefinition.ReadModule(Path.Combine(originalFolder, "Plain Craft Launcher 2.dll"));
using var after = ModuleDefinition.ReadModule(Path.Combine(folder, "Plain Craft Launcher 2.dll"));
string Body(MethodDefinition m) => string.Join("\n", m.Body.Instructions.Select(i => i.OpCode + " " + i.Operand));
var page = after.GetType("PCL.PageInstanceCompResource");
foreach (var name in new[] { "EDModsCore", "DeleteModsCore", "BtnSelectUpdate_Click" })
{
    var a = page.Methods.Single(m => m.Name == name);
    var b = before.GetType(page.FullName).Methods.Single(m => m.Name == name);
    Check(Body(a) == Body(b), name + " retains original filesystem/update behavior");
}
Check(page.Methods.Single(m => m.Name == "_ConfirmCascadeReady").Body.Instructions.Count == 2,
    "no synchronous nested scan or false occupied hint before operations");
foreach (var c in page.Methods.Where(m => m.IsConstructor && !m.IsStatic))
    Check(c.Body.Instructions.TakeLast(5).Any(i => i.OpCode == OpCodes.Ldc_I4_2), "disabled relation button hidden in constructor " + c.Parameters.Count);
IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types) => types.SelectMany(t => new[] { t }.Concat(AllTypes(t.NestedTypes)));
var allowedChanges = new HashSet<string>(StringComparer.Ordinal)
{
    "PCL.ModJarInJar::ResolveCached", "PCL.PageInstanceCompResource::_ConfirmCascadeReady",
    "PCL.PageInstanceCompResource::_JijFindAffected", "PCL.ModLocalComp/LocalCompFile::get_JijPending",
    "PCL.PageInstanceCompResource::.ctor"
    ,"PCL.PageInstanceCompResource::RefreshUI", "PCL.PageInstanceCompResource::DoSort", "PCL.MyLocalCompItem::Refresh", "PCL.MyLocalCompItem::RepairRefreshNow", "PCL.PageSetupUI::get_ThemeColors", "PCL.PageSetupUI::.ctor"
    ,"PCL.PageSetupLeft::.ctor", "PCL.PageSetupUpdate::Init", "PCL.UpdateManager::ScheduleBasedOnConfig", "PCL.UpdateManager::UpdateRestart"
    ,"PCL.PageSetupAbout::.ctor"
};
var oldMethods = AllTypes(before.Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
int unchangedMethods = 0;
foreach (var method in AllTypes(after.Types).SelectMany(t => t.Methods))
{
    if (allowedChanges.Contains(method.DeclaringType.FullName + "::" + method.Name)) continue;
    var originalMethod = oldMethods[method.FullName];
    if (method.HasBody && Body(method) != Body(originalMethod)) throw new Exception("Unexpected changed method: " + method.FullName);
    unchangedMethods++;
}
Check(true, $"all {unchangedMethods} other methods unchanged");
Console.WriteLine($"{passed} checks passed; no launcher UI or user data touched.");
Environment.Exit(0);
