using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;

class Program
{
    static int Main(string[] args)
    {
        try {
            using(var hash=System.Security.Cryptography.SHA256.Create())if(BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(args[0]))).Replace("-","")!="DC4590213F4F63D9A02B7DE64B1919B66C04BF4A402398FB5E005F3897C1CC5C")throw new Exception("Unexpected official service input");
            AppDomain.CurrentDomain.AssemblyResolve+=(_,e)=>{
                var name=new AssemblyName(e.Name).Name+".dll";
                foreach(var dir in new[]{"upstream/PCLCS/bin","upstream/Plain Craft Launcher 2/Resources"}){var p=Path.GetFullPath(Path.Combine(dir,name));if(File.Exists(p))return Assembly.LoadFrom(p);}return null;
            };
            var official=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            var secret=official.GetType("PCL.ModSecret",true);
            var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
            if(args.Length==1){
                foreach(var f in secret.GetFields(flags).Where(f=>f.Name.IndexOf("OAuth",StringComparison.OrdinalIgnoreCase)>=0||f.Name.IndexOf("Curse",StringComparison.OrdinalIgnoreCase)>=0))Console.WriteLine("field "+f.Name+" "+f.FieldType.FullName);
                foreach(var p in secret.GetProperties(flags).Where(p=>p.Name.IndexOf("OAuth",StringComparison.OrdinalIgnoreCase)>=0||p.Name.IndexOf("Curse",StringComparison.OrdinalIgnoreCase)>=0))Console.WriteLine("property "+p.Name+" "+p.PropertyType.FullName);
                using(var mod=ModuleDefinition.ReadModule(args[0]))foreach(var i in mod.GetType("PCL.ModSecret").Methods.Single(m=>m.Name=="SecretHeadersSign").Body.Instructions)Console.WriteLine(i.OpCode+" "+(i.Operand is string s?"string length "+s.Length:i.Operand));
                return 0;
            }
            string Read(string name){
                var f=secret.GetField(name,flags);var p=secret.GetProperty(name,flags);var value=(f!=null?f.GetValue(null):p?.GetValue(null,null)) as string;
                if(name=="CurseForgeAPIKey"&&string.IsNullOrWhiteSpace(value))using(var originalModule=ModuleDefinition.ReadModule(args[0])){
                    var literals=originalModule.GetType("PCL.ModSecret").Methods.Where(m=>m.Name=="SecretHeadersSign").SelectMany(m=>m.Body.Instructions).Where(i=>i.OpCode==OpCodes.Ldstr).Select(i=>(string)i.Operand).ToArray();
                    foreach(var literal in literals){try{var decoded=System.Text.Encoding.Default.GetString(Convert.FromBase64String(literal));if(decoded.StartsWith("$2a$")||decoded.StartsWith("$2b$"))value=decoded;}catch(FormatException){}}
                }
                if(string.IsNullOrWhiteSpace(value))throw new Exception("Missing official service field "+name);return value;
            }
            var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(Path.GetFullPath("upstream/PCLCS/bin"));resolver.AddSearchDirectory(Path.GetFullPath("upstream/Plain Craft Launcher 2/Resources"));
            using(var module=ModuleDefinition.ReadModule(args[1],new ReaderParameters{AssemblyResolver=resolver})){
                var target=module.GetType("PCL.ModSecret");
                var cctor=target.Methods.Single(m=>m.IsConstructor&&m.IsStatic);
                var il=cctor.Body.GetILProcessor();
                foreach(var ret in cctor.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray()){
                    foreach(var name in new[]{"CurseForgeAPIKey"}){
                        var first=Instruction.Create(OpCodes.Ldstr,Read(name));
                        foreach(var branch in cctor.Body.Instructions.Where(i=>ReferenceEquals(i.Operand,ret)))branch.Operand=first;
                        il.InsertBefore(ret,first);il.InsertBefore(ret,Instruction.Create(OpCodes.Stsfld,target.Fields.Single(f=>f.Name==name)));
                    }
                }
                module.Write(args[2]);
            }
            Console.WriteLine("Retained CurseForge configuration only; Microsoft OAuth uses the independently registered JimmCL application.");return 0;
        } catch(Exception ex){Console.Error.WriteLine(ex.GetType().Name+": "+ex.Message);return 1;}
    }
}
