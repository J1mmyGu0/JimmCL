using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;

bool embedBuilderKey=args.Length==6&&args[4]=="--source"&&args[5]=="--embed-builder-key";
bool sourceBuild=(args.Length==5&&args[4]=="--source")||embedBuilderKey;
if(args.Length!=4&&!sourceBuild)throw new ArgumentException("usage: Patcher base.exe ThemePort.Runtime.dll ThemePort.Bootstrap.dll output.exe [--source [--embed-builder-key]]");
var expected="DC4590213F4F63D9A02B7DE64B1919B66C04BF4A402398FB5E005F3897C1CC5C";
if(!sourceBuild&&Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[0])))!=expected)throw new Exception("Unexpected official input; refusing to patch");
var resolver=new DefaultAssemblyResolver();
foreach(var dir in new[]{Path.Combine(Environment.CurrentDirectory,"upstream/PCLCS/bin"),Path.Combine(Environment.CurrentDirectory,"upstream/Plain Craft Launcher 2/Resources"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".nuget/packages/microsoft.netframework.referenceassemblies.net48/1.0.6/build/.NETFramework/v4.8")})
    resolver.AddSearchDirectory(dir);
using var assembly=AssemblyDefinition.ReadAssembly(args[0],new ReaderParameters{AssemblyResolver=resolver});
using var helper=AssemblyDefinition.ReadAssembly(args[1],new ReaderParameters{AssemblyResolver=resolver});
using var bootstrap=AssemblyDefinition.ReadAssembly(args[2],new ReaderParameters{AssemblyResolver=resolver});
// Use a distinct assembly identity so an old sidecar DLL cannot shadow the
// module embedded in this EXE when users replace an earlier two-file build.
helper.Name.Name="PCL.ThemePort.Embedded.Runtime";
helper.MainModule.Name="PCL.ThemePort.Embedded.Runtime.dll";
var module=assembly.MainModule;
// Inject the dependency-free resolver into the EXE, then run it in the module
// initializer so it is registered before the CLR binds any theme hook.
var sourceLoader=bootstrap.MainModule.Types.Single(t=>t.FullName=="ThemePort.EmbeddedThemeLoader");
if(sourceLoader.HasNestedTypes)throw new Exception("The embedded resolver must not depend on compiler-generated helper types.");
var loader=new TypeDefinition(sourceLoader.Namespace,sourceLoader.Name,sourceLoader.Attributes,module.ImportReference(sourceLoader.BaseType));
module.Types.Add(loader);
var fieldMap=new Dictionary<FieldDefinition,FieldDefinition>();
var methodMap=new Dictionary<MethodDefinition,MethodDefinition>();
foreach(var field in sourceLoader.Fields){var copy=new FieldDefinition(field.Name,field.Attributes,module.ImportReference(field.FieldType));loader.Fields.Add(copy);fieldMap[field]=copy;}
foreach(var method in sourceLoader.Methods){
    var copy=new MethodDefinition(method.Name,method.Attributes,module.ImportReference(method.ReturnType)){ImplAttributes=method.ImplAttributes};
    foreach(var parameter in method.Parameters)copy.Parameters.Add(new ParameterDefinition(parameter.Name,parameter.Attributes,module.ImportReference(parameter.ParameterType)));
    loader.Methods.Add(copy);methodMap[method]=copy;
}
foreach(var method in sourceLoader.Methods.Where(m=>m.HasBody)){
    var copy=methodMap[method];copy.Body=new MethodBody(copy){InitLocals=method.Body.InitLocals,MaxStackSize=method.Body.MaxStackSize};
    var variables=new Dictionary<VariableDefinition,VariableDefinition>();
    foreach(var variable in method.Body.Variables){var local=new VariableDefinition(module.ImportReference(variable.VariableType));copy.Body.Variables.Add(local);variables[variable]=local;}
    var instructions=method.Body.Instructions.ToDictionary(i=>i,i=>Instruction.Create(OpCodes.Nop));
    foreach(var instruction in method.Body.Instructions){
        var result=instructions[instruction];result.OpCode=instruction.OpCode;
        result.Operand=instruction.Operand switch{
            Instruction target=>instructions[target],
            Instruction[] targets=>targets.Select(t=>instructions[t]).ToArray(),
            VariableDefinition variable=>variables[variable],
            ParameterDefinition parameter=>copy.Parameters[parameter.Index],
            MethodReference called when called.DeclaringType.FullName==sourceLoader.FullName=>methodMap[sourceLoader.Methods.Single(m=>m.FullName==called.FullName)],
            MethodReference called=>module.ImportReference(called),
            FieldReference field when field.DeclaringType.FullName==sourceLoader.FullName=>fieldMap[sourceLoader.Fields.Single(f=>f.FullName==field.FullName)],
            FieldReference field=>module.ImportReference(field),
            TypeReference type when type.FullName==sourceLoader.FullName=>loader,
            TypeReference type=>module.ImportReference(type),
            var operand=>operand
        };
        copy.Body.Instructions.Add(result);
    }
    foreach(var handler in method.Body.ExceptionHandlers)copy.Body.ExceptionHandlers.Add(new ExceptionHandler(handler.HandlerType){
        TryStart=instructions[handler.TryStart],TryEnd=handler.TryEnd==null?null:instructions[handler.TryEnd],
        HandlerStart=instructions[handler.HandlerStart],HandlerEnd=handler.HandlerEnd==null?null:instructions[handler.HandlerEnd],
        FilterStart=handler.FilterStart==null?null:instructions[handler.FilterStart],CatchType=handler.CatchType==null?null:module.ImportReference(handler.CatchType)
    });
}
var moduleType=module.Types.Single(t=>t.Name=="<Module>");
var initializer=moduleType.Methods.SingleOrDefault(m=>m.Name==".cctor");
if(initializer==null){initializer=new MethodDefinition(".cctor",MethodAttributes.Private|MethodAttributes.Static|MethodAttributes.SpecialName|MethodAttributes.RTSpecialName,module.TypeSystem.Void);moduleType.Methods.Add(initializer);initializer.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));}
initializer.Body.GetILProcessor().InsertBefore(initializer.Body.Instructions[0],Instruction.Create(OpCodes.Call,methodMap[sourceLoader.Methods.Single(m=>m.Name=="Register")]));
using(var embedded=new MemoryStream()){
    helper.Write(embedded);
    module.Resources.Add(new EmbeddedResource("PCL.ThemePort.Runtime.dll",ManifestResourceAttributes.Private,embedded.ToArray()));
}
var hooks=helper.MainModule.Types.Single(t=>t.FullName=="ThemePort.Themes");
MethodReference Hook(string name)=>module.ImportReference(hooks.Methods.Single(m=>m.Name==name));
var custom=helper.MainModule.Types.Single(t=>t.FullName=="ThemePort.Customization");
MethodReference CustomHook(string name)=>module.ImportReference(custom.Methods.Single(m=>m.Name==name));
void OnReturn(MethodDefinition method,MethodReference hook,bool instance){
    var processor=method.Body.GetILProcessor();
    foreach(var ret in method.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray()){
        ret.OpCode=instance?OpCodes.Ldarg_0:OpCodes.Nop;ret.Operand=null;
        var call=processor.Create(OpCodes.Call,hook);processor.InsertAfter(ret,call);processor.InsertAfter(call,processor.Create(OpCodes.Ret));
    }
}
TypeDefinition Type(string name)=>module.Types.Single(t=>t.FullName=="PCL."+name);
void Redirect(string type,string method,string hook,bool argument)
{
    var m=Type(type).Methods.Single(m=>m.Name==method);
    m.Body=new MethodBody(m);
    var il=m.Body.GetILProcessor();
    if(argument)il.Append(il.Create(OpCodes.Ldarg_0));
    il.Append(il.Create(OpCodes.Call,Hook(hook)));il.Append(il.Create(OpCodes.Ret));
}
Redirect("ModSecret","ThemeRefresh","Refresh",true);
Redirect("ModSecret","ThemeRefreshMain","RefreshMain",false);
Redirect("ModSecret","ThemeCheckOne","IsValid",true);
Redirect("ModSecret","ThemeCheckAll","CheckAll",true);
foreach(var pageName in new[]{"PageOtherLeft","PageOtherAbout","PageSetupUI"}){
    foreach(var ctor in Type(pageName).Methods.Where(m=>m.Name==".ctor"&&m.HasBody))OnReturn(ctor,CustomHook("CleanUi"),true);
}
foreach(var method in Type("PageOtherLeft").Methods.Where(m=>m.Name=="TryFeedback"||m.Name=="TryVote")){
    method.Body=new MethodBody(method);method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
}
var updateCheck=Type("ModSecret").Methods.Single(m=>m.Name=="UpdateCheckByButton");
updateCheck.Body=new MethodBody(updateCheck);updateCheck.Body.Instructions.Add(Instruction.Create(OpCodes.Call,CustomHook("CheckUpdate")));updateCheck.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
foreach(var method in Type("ModSecret").Methods.Where(m=>m.Name=="UpdateRestart")){
    method.Body=new MethodBody(method);method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
}
foreach(var ctor in Type("FormMain").Methods.Where(m=>m.Name==".ctor"&&m.HasBody))OnReturn(ctor,CustomHook("ConfigureUpdates"),false);
var loaded=Type("PageSetupUI").Methods.Single(m=>m.Name=="PageSetupUI_Loaded");
var ilp=loaded.Body.GetILProcessor();
// Rewrite each ret itself so branches to that ret also execute the hook.
foreach(var ret in loaded.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray())
{
    ret.OpCode=OpCodes.Ldarg_0;ret.Operand=null;
    var call=ilp.Create(OpCodes.Call,Hook("ApplyUi"));ilp.InsertAfter(ret,call);ilp.InsertAfter(call,ilp.Create(OpCodes.Ret));
}
int patchedDownload=0;
bool IsDownloadType(TypeDefinition type){while(type.DeclaringType!=null)type=type.DeclaringType;return new[]{"PageDownloadInstall","PageDownloadModify","PageDownloadCompDetail","ModModpack"}.Contains(type.Name);}
foreach(var type in AllTypes(module.Types).Where(IsDownloadType))
foreach(var method in type.Methods.Where(m=>m.HasBody))
foreach(var instruction in method.Body.Instructions)
    if((instruction.OpCode==OpCodes.Ldsfld && instruction.Operand is FieldReference field && field.Name=="HasDeveloperKey") ||
       (instruction.OpCode==OpCodes.Call && instruction.Operand is MethodReference called && called.Name=="get_HasDeveloperKey" && called.DeclaringType.FullName=="PCL.ModSecret"))
    {instruction.OpCode=OpCodes.Ldc_I4_1;instruction.Operand=null;patchedDownload++;Console.WriteLine("Restored download branch: "+type.Name+"."+method.Name);}
if(patchedDownload<1&&!sourceBuild)throw new Exception("Download initializer did not match expected version");

int renamed=0,safeGuidance=0;
IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types){foreach(var type in types){yield return type;foreach(var nested in AllTypes(type.NestedTypes))yield return nested;}}
foreach(var type in AllTypes(module.Types))foreach(var method in type.Methods.Where(m=>m.HasBody))foreach(var instruction in method.Body.Instructions)
{
    if(instruction.OpCode!=OpCodes.Ldstr || instruction.Operand is not string value)continue;
    var updated=value.Replace("PCL_SingletonMutex","PCLThemePortV2_SingletonMutex")
        .Replace("Plain Craft Launcher　","Jimm Craft Launcher (JimmCL) 1.0.15 (PCL 2.99.1.1)");
    if(!sourceBuild)updated=updated.Replace("HKEY_CURRENT_USER\\Software\\PCL","HKEY_CURRENT_USER\\Software\\PCLThemePortV2");
    if(!sourceBuild && value=="PCL" && instruction.Previous?.Operand is string format && format.StartsWith("HKEY_CURRENT_USER\\Software\\",StringComparison.OrdinalIgnoreCase))updated="PCLThemePortV2";
    if(updated.Contains("至少改为 18 岁以上") || updated.Contains("你需要先修改出生日期")){
        updated="此账号需要完成 Xbox 家庭组授权或年龄验证。请使用真实账号信息，并由家长或监护人按微软官方流程协助处理。";safeGuidance++;
    }
    if(updated!=value){instruction.Operand=updated;renamed++;}
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[3]))!);
if(sourceBuild)module.Resources.Add(new EmbeddedResource("PCL.SourceBase.json",ManifestResourceAttributes.Private,System.Text.Encoding.UTF8.GetBytes("{\"base\":\"Meloong-Git/PCL\",\"commit\":\"827f9a387edb6b54df53ed1edc0c1e07504c7b93\",\"compiledFromSource\":true,\"ceRuntime\":false}")));
if(embedBuilderKey)
{
    var key=Environment.GetEnvironmentVariable("JIMMCL_BUILDER_MOD_BUILD_KEY")?.Trim();
    if(string.IsNullOrWhiteSpace(key))
        throw new InvalidOperationException("The local Builder catalog key is unavailable.");
    module.Resources.Add(new EmbeddedResource("JimmCL.BuilderCatalogKey",
        ManifestResourceAttributes.Private,System.Text.Encoding.UTF8.GetBytes(key)));
}
assembly.Write(args[3]);
Console.WriteLine($"Patched 4 theme methods, theme UI and {patchedDownload} download gate; updated {renamed} labels/settings literals.");
Console.WriteLine("Embedded theme module and early assembly resolver; output EXE needs no adjacent theme DLL.");
Console.WriteLine(sourceBuild?"Original PCL source compiled; original service configuration retained without adding it to source.":"OAuth, CurseForge, purchase and server authentication implementations retained in the original application.");


