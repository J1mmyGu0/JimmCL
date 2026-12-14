using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Retain the complete upstream single-file host and its other bundle members.
// Rebuild only the application assembly and append a replacement bundle header.
var mode = args[0];
var input = Path.GetFullPath(args[1]);
var bytes = File.ReadAllBytes(input);
var signature = Convert.FromHexString("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae");
int sig = bytes.AsSpan().IndexOf(signature);
if (sig < 8) throw new InvalidDataException("Not a supported .NET single-file host");
long header = BitConverter.ToInt64(bytes, sig - 8);
using var source = new MemoryStream(bytes);
using var reader = new BinaryReader(source);
source.Position = header;
uint major = reader.ReadUInt32(), minor = reader.ReadUInt32();
int count = reader.ReadInt32();
string bundleId = reader.ReadString();
if (major != 6 || minor != 0 || count <= 0 || count > 4096) throw new InvalidDataException("Unsupported bundle format");
byte[] locations = reader.ReadBytes(40); // deps/runtimeconfig locations and flags
var entries = new List<Entry>();
for (int i = 0; i < count; i++)
    entries.Add(new Entry(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64(), reader.ReadByte(), reader.ReadString()));
byte[] Read(Entry e)
{
    if (e.Offset < 0 || e.Size < 0 || e.Offset + (e.Compressed == 0 ? e.Size : e.Compressed) > bytes.LongLength)
        throw new InvalidDataException("Invalid bundle bounds");
    using var raw = new MemoryStream(bytes, checked((int)e.Offset), checked((int)(e.Compressed == 0 ? e.Size : e.Compressed)));
    if (e.Compressed == 0) return raw.ToArray();
    using var zip = new DeflateStream(raw, CompressionMode.Decompress);
    using var dst = new MemoryStream(); zip.CopyTo(dst);
    if (dst.Length != e.Size) throw new InvalidDataException("Wrong expanded size");
    return dst.ToArray();
}
if (mode == "extract")
{
    var folder = Path.GetFullPath(args[2]);
    Directory.CreateDirectory(folder);
    foreach (var e in entries)
    {
        var path = Path.GetFullPath(Path.Combine(folder, e.Path));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unsafe bundle path");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Read(e));
        Console.WriteLine($"{e.Path}: {e.Size}");
    }
    return;
}
var app = entries.Single(e => e.Path == "Plain Craft Launcher 2.dll");
using var original = new MemoryStream(Read(app));
var dependencyDirectory=Path.Combine(Path.GetTempPath(),"PclCeRepairBuild",Convert.ToHexString(SHA256.HashData(bytes)));
Directory.CreateDirectory(dependencyDirectory);
foreach(var e in entries.Where(e=>e.Path.EndsWith(".dll")&&!e.Path.Contains('/')))
    File.WriteAllBytes(Path.Combine(dependencyDirectory,e.Path),Read(e));
using var assemblyResolver=new DefaultAssemblyResolver();
assemblyResolver.AddSearchDirectory(dependencyDirectory);
assemblyResolver.AddSearchDirectory(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
using var module = ModuleDefinition.ReadModule(original,new ReaderParameters{AssemblyResolver=assemblyResolver});
TypeDefinition Type(string name) => module.GetType("PCL." + name) ?? throw new InvalidDataException(name);
MethodDefinition Method(string type, string name) => Type(type).Methods.Single(m => m.Name == name);
if (mode == "inspect")
{
    foreach (var target in new[] { ("ModJarInJar", "ResolveCached"), ("PageInstanceCompResource", "_ConfirmCascadeReady"), ("PageInstanceCompResource", "_JijFindAffected") })
    {
        var m = Method(target.Item1, target.Item2);
        Console.WriteLine(m.FullName);
        foreach (var ins in m.Body.Instructions) Console.WriteLine(ins);
    }
    return;
}
const string Expected = "168BD8369D5ED4E5478942677562913330EF1D30A5193870AF910BD18198050C";
if (mode != "patch" || Convert.ToHexString(SHA256.HashData(bytes)) != Expected)
    throw new InvalidDataException("Only the verified original CE 2.15.1 x64 executable is supported");
var resolver = Method("ModJarInJar", "ResolveCached");
var listCtor = resolver.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
    .FirstOrDefault(m => m.Name == ".ctor" && m.DeclaringType.FullName.StartsWith("System.Collections.Generic.List`1"));
// The list constructor is also present in the cascade method, with the exact generic type.
listCtor ??= Method("PageInstanceCompResource", "_JijFindAffected").Body.Instructions
    .Select(i => i.Operand).OfType<MethodReference>().First(m => m.Name == ".ctor" && m.DeclaringType.FullName == resolver.ReturnType.FullName);
void Replace(MethodDefinition m, params Instruction[] code)
{
    m.Body = new MethodBody(m);
    foreach (var i in code) m.Body.Instructions.Add(i);
}
// No embedded tree, no pending state, no expensive retry on the UI thread.
Replace(resolver, Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Ldc_I4_1),
    Instruction.Create(OpCodes.Stind_I1), Instruction.Create(OpCodes.Newobj, listCtor), Instruction.Create(OpCodes.Ret));
Replace(Method("PageInstanceCompResource", "_ConfirmCascadeReady"), Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Ret));
Replace(Method("PageInstanceCompResource", "_JijFindAffected"), Instruction.Create(OpCodes.Newobj, listCtor), Instruction.Create(OpCodes.Ret));
// Existing archives/caches can contain pending bits. No synchronous parse guard should block a real file operation.
var file = Type("ModLocalComp").NestedTypes.Single(t => t.Name == "LocalCompFile");
Replace(file.Methods.Single(m => m.Name == "get_JijPending"), Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Ret));
var runtimePath = Path.GetFullPath(args[3]);
using var runtime = ModuleDefinition.ReadModule(runtimePath);
var helper = runtime.GetType("CeRepair.Repair");
MethodReference Helper(string name, ModuleDefinition? target=null) => (target ?? module).ImportReference(helper.Methods.Single(m=>m.Name==name));
Replace(Method("PageInstanceCompResource", "RefreshUI"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call,Helper("RefreshPage")),Instruction.Create(OpCodes.Ret));
Replace(Method("PageInstanceCompResource", "DoSort"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call,Helper("RefreshPage")),Instruction.Create(OpCodes.Ret));
var itemRefresh=Method("MyLocalCompItem","Refresh");
var preserved = new MethodDefinition("RepairRefreshNow", itemRefresh.Attributes, itemRefresh.ReturnType) { Body=itemRefresh.Body };
Type("MyLocalCompItem").Methods.Add(preserved);
Replace(itemRefresh,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,Helper("RefreshItem")),Instruction.Create(OpCodes.Ret));
Replace(Method("PageSetupUI","get_ThemeColors"),Instruction.Create(OpCodes.Call,Helper("GetColors")),Instruction.Create(OpCodes.Ret));
void HookConstructor(string type,string method){
    foreach(var c in Type(type).Methods.Where(m=>m.IsConstructor&&!m.IsStatic)) {
      var proc=c.Body.GetILProcessor();
      foreach(var ret in c.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray()){
        var first=Instruction.Create(OpCodes.Ldarg_0);
        foreach(var branch in c.Body.Instructions.Where(i=>ReferenceEquals(i.Operand,ret)))branch.Operand=first;
        proc.InsertBefore(ret,first);proc.InsertBefore(ret,Instruction.Create(OpCodes.Call,Helper(method)));
      }
    }
}
HookConstructor("PageSetupUI","Setup");
HookConstructor("PageSetupLeft","CleanNavigation");
HookConstructor("PageSetupAbout","CleanAbout");
Replace(Method("PageSetupUpdate","Init"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,Helper("OwnUpdates")),Instruction.Create(OpCodes.Ret));
Replace(Method("UpdateManager","ScheduleBasedOnConfig"),Instruction.Create(OpCodes.Ret));
Replace(Method("UpdateManager","UpdateRestart"),Instruction.Create(OpCodes.Ret));
var coreEntry=entries.Single(e=>e.Path=="PCL.Core.dll");
using var coreInput=new MemoryStream(Read(coreEntry));
using var core=ModuleDefinition.ReadModule(coreInput,new ReaderParameters{AssemblyResolver=assemblyResolver});
Replace(core.GetType("PCL.Core.UI.Theme.ThemeService").Methods.Single(m=>m.Name=="GetCurrentThemeArgs"),Instruction.Create(OpCodes.Call,Helper("ThemeArgs",core)),Instruction.Create(OpCodes.Ret));
using var coreOutput=new MemoryStream();core.Write(coreOutput);
// Make the disabled analysis unavailable rather than showing an incomplete, misleading graph.
var ctor = Type("PageInstanceCompResource").Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 1);
var button = Type("PageInstanceCompResource").Fields.Single(f => f.Name == "BtnManageJarInJar");
var setVisibility = ctor.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().First(m => m.Name == "set_Visibility");
foreach (var constructor in Type("PageInstanceCompResource").Methods.Where(m => m.IsConstructor && !m.IsStatic))
{
  var il = constructor.Body.GetILProcessor();
  foreach (var ret in constructor.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
  {
    var first = Instruction.Create(OpCodes.Ldarg_0);
    foreach (var branch in constructor.Body.Instructions.Where(i => ReferenceEquals(i.Operand, ret))) branch.Operand = first;
    il.InsertBefore(ret, first);
    il.InsertBefore(ret, Instruction.Create(OpCodes.Ldfld, button));
    il.InsertBefore(ret, Instruction.Create(OpCodes.Ldc_I4_2)); // Visibility.Collapsed
    il.InsertBefore(ret, Instruction.Create(OpCodes.Callvirt, setVisibility));
  }
}
var metadata = module.Resources.OfType<EmbeddedResource>().Single(r => r.Name == "PCL.metadata.json");
var json = JsonNode.Parse(metadata.GetResourceData())!;
json["version"]!["suffix"] = "modfix.2";
module.Resources[module.Resources.IndexOf(metadata)] = new EmbeddedResource(metadata.Name, metadata.Attributes,
    System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()));
using var patched = new MemoryStream(); module.Write(patched);
var output = Path.GetFullPath(args[2]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
using var targetStream = File.Create(output);
targetStream.Write(bytes);
var replacement=new Dictionary<string,byte[]> { [app.Path]=patched.ToArray(),[coreEntry.Path]=coreOutput.ToArray(),["PCL.CeRepair.Runtime.dll"]=File.ReadAllBytes(runtimePath) };
var depsEntry=entries.Single(e=>e.Path.EndsWith(".deps.json"));
var deps=JsonNode.Parse(Read(depsEntry))!;
foreach(var target in deps["targets"]!.AsObject()){
    var targetObj=target.Value!.AsObject();
    if(targetObj.Count==0)continue;
    targetObj["PCL.CeRepair.Runtime/1.0.0"]=new JsonObject{["runtime"]=new JsonObject{["PCL.CeRepair.Runtime.dll"]=new JsonObject()}};
    var main=targetObj.First(p=>p.Value?["runtime"]?[app.Path] is not null);
    main.Value!["dependencies"]!["PCL.CeRepair.Runtime"]="1.0.0";
}
deps["libraries"]!["PCL.CeRepair.Runtime/1.0.0"]=new JsonObject{["type"]="project",["serviceable"]=false,["sha512"]=""};
replacement[depsEntry.Path]=System.Text.Encoding.UTF8.GetBytes(deps.ToJsonString());
var rewritten=new List<Entry>();
foreach(var e in entries){
    if(!replacement.TryGetValue(e.Path,out var data)){rewritten.Add(e);continue;}
    rewritten.Add(new Entry(targetStream.Position,data.Length,0,e.Kind,e.Path));targetStream.Write(data);
}
var runtimeBytes=replacement["PCL.CeRepair.Runtime.dll"];
rewritten.Add(new Entry(targetStream.Position,runtimeBytes.Length,0,1,"PCL.CeRepair.Runtime.dll"));targetStream.Write(runtimeBytes);
var updatedDeps=rewritten.Single(e=>e.Path==depsEntry.Path);
BitConverter.GetBytes(updatedDeps.Offset).CopyTo(locations,0);BitConverter.GetBytes(updatedDeps.Size).CopyTo(locations,8);
long newHeaderOffset = targetStream.Position;
using var writer = new BinaryWriter(targetStream);
writer.Write(major); writer.Write(minor); writer.Write(rewritten.Count); writer.Write(bundleId); writer.Write(locations);
foreach (var e in rewritten)
{
    writer.Write(e.Offset);
    writer.Write(e.Size);
    writer.Write(e.Compressed);
    writer.Write(e.Kind); writer.Write(e.Path);
}
targetStream.Position = sig - 8; writer.Write(newHeaderOffset);
Console.WriteLine($"Patched app/core/deps; embedded runtime; {count - 3} other bundle members unchanged; output {output}");
record Entry(long Offset, long Size, long Compressed, byte Kind, string Path);
