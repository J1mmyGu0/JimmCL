using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;

if(args.Length!=3)throw new ArgumentException("usage: Patcher official.exe ThemePort.Runtime.dll output.exe");
var expected="DC4590213F4F63D9A02B7DE64B1919B66C04BF4A402398FB5E005F3897C1CC5C";
if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[0])))!=expected)throw new Exception("Unexpected official input; refusing to patch");
var resolver=new DefaultAssemblyResolver();
foreach(var dir in new[]{Path.Combine(Environment.CurrentDirectory,"upstream/PCLCS/bin"),Path.Combine(Environment.CurrentDirectory,"upstream/Plain Craft Launcher 2/Resources"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".nuget/packages/microsoft.netframework.referenceassemblies.net48/1.0.3/build/.NETFramework/v4.8")})
    resolver.AddSearchDirectory(dir);
using var assembly=AssemblyDefinition.ReadAssembly(args[0],new ReaderParameters{AssemblyResolver=resolver});
using var helper=AssemblyDefinition.ReadAssembly(args[1],new ReaderParameters{AssemblyResolver=resolver});
var module=assembly.MainModule;
var hooks=helper.MainModule.Types.Single(t=>t.FullName=="ThemePort.Themes");
MethodReference Hook(string name)=>module.ImportReference(hooks.Methods.Single(m=>m.Name==name));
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
if(patchedDownload<1)throw new Exception("Download initializer did not match expected version");

int renamed=0,safeGuidance=0;
IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types){foreach(var type in types){yield return type;foreach(var nested in AllTypes(type.NestedTypes))yield return nested;}}
foreach(var type in AllTypes(module.Types))foreach(var method in type.Methods.Where(m=>m.HasBody))foreach(var instruction in method.Body.Instructions)
{
    if(instruction.OpCode!=OpCodes.Ldstr || instruction.Operand is not string value)continue;
    var updated=value.Replace("PCL_SingletonMutex","PCLThemePortV2_SingletonMutex")
        .Replace("HKEY_CURRENT_USER\\Software\\PCL","HKEY_CURRENT_USER\\Software\\PCLThemePortV2")
        .Replace("Plain Craft Launcher　","Plain Craft Launcher (PCL) 主题移植版 v2　");
    if(value=="PCL" && instruction.Previous?.Operand is string format && format.StartsWith("HKEY_CURRENT_USER\\Software\\",StringComparison.OrdinalIgnoreCase))updated="PCLThemePortV2";
    if(updated.Contains("至少改为 18 岁以上") || updated.Contains("你需要先修改出生日期")){
        updated="此账号需要完成 Xbox 家庭组授权或年龄验证。请使用真实账号信息，并由家长或监护人按微软官方流程协助处理。";safeGuidance++;
    }
    if(updated!=value){instruction.Operand=updated;renamed++;}
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
assembly.Write(args[2]);
Console.WriteLine($"Patched 4 theme methods, theme UI and {patchedDownload} download gate; updated {renamed} labels/settings literals.");
Console.WriteLine("OAuth, CurseForge, purchase and server authentication implementations retained in the original application.");
