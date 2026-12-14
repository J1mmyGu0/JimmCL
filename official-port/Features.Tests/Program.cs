using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Net.Http;
using Newtonsoft.Json.Linq;

class Program
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static int checks;
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
    [STAThread]static int Main(string[] args){
      int exitStatus=1;var saved=new Dictionary<string,object>();Type settings=null;MethodInfo set=null;MethodInfo get=null;
      try{
        var asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        Check(asm.GetManifestResourceNames().Contains("PCL.SourceBase.json"),"compiled original-source provenance embedded");
        Check(!asm.GetReferencedAssemblies().Any(n=>n.Name.StartsWith("PCL.Core")||n.Name.Contains("CeRepair")),"no CE runtime or core referenced");
        var app=(Application)Activator.CreateInstance(asm.GetType("PCL.Application"),true);app.GetType().GetMethod("InitializeComponent").Invoke(app,null);
        settings=asm.GetType("PCL.Settings");set=settings.GetMethod("Set",F);get=settings.GetMethods(F).Single(m=>m.Name=="Get"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==2).MakeGenericMethod(typeof(string));
        foreach(var key in new[]{"UiPresentationLanguage","UiPresentationRegion","UiGlobalFont","UiMotdFont"})saved[key]=get.Invoke(null,new object[]{key,null});
        Action<string,object> Set=(key,value)=>set.Invoke(null,new object[]{key,value,null});
        var presentation=asm.GetType("PCL.LauncherPresentation");
        Check((string)presentation.GetMethod("Translate").Invoke(null,new object[]{"启动","en-US"})=="Launch","English launch caption");
        var traditional=(string)presentation.GetMethod("Translate").Invoke(null,new object[]{"下载","zh-TW"});Console.WriteLine("Traditional mapping code points: "+string.Join(",",traditional.Select(c=>((int)c).ToString("X4"))));
        Check(traditional=="下載","traditional Chinese conversion");
        var panel=new StackPanel();presentation.GetMethod("InstallSettings").Invoke(null,new object[]{panel});
        Check(panel.Children.Count==2,"language and font cards installed");
        presentation.GetMethod("InstallSettings").Invoke(null,new object[]{panel});Check(panel.Children.Count==2,"settings cards not duplicated");
        var label=new TextBlock{Text="下载"};Set("UiPresentationLanguage","en-US");Set("UiGlobalFont","Consolas");presentation.GetMethod("ApplyTree").Invoke(null,new object[]{label});
        Check(label.Text=="Download"&&label.FontFamily.Source=="Consolas","live English and global font apply");
        var input=new TextBox{Text="下载"};presentation.GetMethod("ApplyTree").Invoke(null,new object[]{input});Check(input.Text=="下载","language switching does not translate user input");
        var bound=new TextBlock();bound.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Caption"){Source=new {Caption="下载"}});presentation.GetMethod("ApplyTree").Invoke(null,new object[]{bound});Check(System.Windows.Data.BindingOperations.IsDataBound(bound,TextBlock.TextProperty),"language switching preserves WPF bindings");
        Set("UiPresentationLanguage","zh-CN");Set("UiGlobalFont","");presentation.GetMethod("ApplyTree").Invoke(null,new object[]{label});Check(label.Text=="下载"&&label.FontFamily.Source!="Consolas","language and default font restore");
        var motd=new TextBlock{Text="Example server",Tag="PCL.MOTD"};Set("UiGlobalFont","Arial");Set("UiMotdFont","Consolas");presentation.GetMethod("ApplyTree").Invoke(null,new object[]{motd});Check(motd.FontFamily.Source=="Consolas","MOTD font independent from global font");
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);listener.Start();int statusPort=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var serve=System.Threading.Tasks.Task.Run(()=>{using(var peer=listener.AcceptTcpClient())using(var stream=peer.GetStream()){
            int length=ReadVar(stream);for(int i=0;i<length;i++)if(stream.ReadByte()<0)throw new EndOfStreamException();
            Check(stream.ReadByte()==1&&stream.ReadByte()==0,"MOTD query uses Minecraft status request");
            var json=System.Text.Encoding.UTF8.GetBytes("{\"description\":{\"text\":\"Minecraft \",\"extra\":[{\"text\":\"hello\"}]}}");
            using(var packet=new MemoryStream()){WriteVar(packet,0);WriteVar(packet,json.Length);packet.Write(json,0,json.Length);WriteVar(stream,(int)packet.Length);packet.Position=0;packet.CopyTo(stream);}
        }});
        try{Check((string)presentation.GetMethod("QueryMotd").Invoke(null,new object[]{"127.0.0.1:"+statusPort})=="Minecraft hello","actual MOTD consumer reads server text components");serve.GetAwaiter().GetResult();}finally{listener.Stop();}
        var link=asm.GetType("PCL.LinkCompatibility");
        var configuration=(JObject)link.GetMethod("BuildConfiguration").Invoke(null,null);
        Check(((string)configuration["Downloads"][0]).StartsWith("https://github.com/EasyTier/EasyTier/")&&((string)configuration["ZipSha256"]).Length==64,"independent public EasyTier download has pinned checksum");
        for(int i=0;i<100;i++){
            var room=link.GetMethod("CreateLegacyCE").Invoke(null,new object[]{25565+i});var code=(string)room.GetType().GetField("Code").GetValue(room);
            var parsed=link.GetMethod("ParseLegacyCE").Invoke(null,new object[]{code});
            if(parsed==null||(int)parsed.GetType().GetField("Port").GetValue(parsed)!=25565+i)throw new Exception("Invite round trip failed");
        }Check(true,"100 legacy CE invite round trips preserve ports");
        foreach(var bad in new[]{"", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "../../file", "I000000000", "P1234-HELLO-WORLD-02000"})Check(link.GetMethod("ParseLegacyCE").Invoke(null,new object[]{bad})==null,"invalid/non-CE code rejected");
        var validate=asm.GetType("PCL.PageLinkMain").GetMethod("ValidateCodeFormat",F);
        Check(validate.Invoke(null,new object[]{"P63DD-ABCDE-FGHIJ-02001"})==null,"original PCL invitation format retained");
        var core=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="PCLCS");var types=core.GetType("PCLCS.ResourceTypes");
        var search=asm.GetType("PCL.ResourceSearcher+SearchRequest");var storageType=asm.GetType("PCL.ResourceSearcher+SearchResult");
        foreach(var name in new[]{"Map","Plugin"}){
            var request=Activator.CreateInstance(search,new object[]{Enum.Parse(types,name),Activator.CreateInstance(storageType),40});
            string address=(string)search.GetMethod("GetCurseForgeAddress").Invoke(request,new object[]{"",false});
            Check(address.Contains(name=="Map"?"classId=17":"classId=5"),name+" CurseForge category");
            if(name=="Plugin")Check(((string)search.GetMethod("GetModrinthAddress").Invoke(request,new object[]{"",false})).Contains("categories:paper"),"plugin source uses server-loader filters");
        }
        Check(asm.GetType("PCL.PageDownloadWorld")!=null&&asm.GetType("PCL.PageDownloadPlugin")!=null,"new resource pages compiled into original application");
        foreach(var name in new[]{"PageDownloadWorld","PageDownloadPlugin"}){
            var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL."+name));var content=(FrameworkElement)page.FindName("Content");
            Check(content!=null&&Convert.ToInt32(content.GetType().GetProperty("PageType").GetValue(content,null))==(name=="PageDownloadWorld"?64:32),name+" live WPF page initializes correct resource type");
        }
        Check(asm.GetType("PCL.ModJarInJar")==null,"CE nested-mod manager not present");
        if(args.Contains("--network"))using(var client=new HttpClient()){
            client.Timeout=TimeSpan.FromSeconds(30);client.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-Source-Port/4");
            var signer=asm.GetType("PCL.ModSecret").GetMethod("SecretHeadersSign",F);
            Func<string,JObject> Fetch=url=>{var req=new HttpRequestMessage(HttpMethod.Get,url);if(url.Contains("curseforge")){object[] signed={url,req,false};signer.Invoke(null,signed);req=(HttpRequestMessage)signed[1];}using(var response=client.SendAsync(req).GetAwaiter().GetResult()){response.EnsureSuccessStatusCode();return JObject.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());}};
            foreach(var name in new[]{"Map","Plugin"}){
                var request=Activator.CreateInstance(search,new object[]{Enum.Parse(types,name),Activator.CreateInstance(storageType),40});
                var address=(string)search.GetMethod("GetCurseForgeAddress").Invoke(request,new object[]{"",false});
                var data=(JArray)Fetch(address)["data"];Check(data.Count>0,name+" authenticated search returns results");
                var parsed=Activator.CreateInstance(asm.GetType("PCL.ResourceProject"),data[0]);
                var parsedTypes=Convert.ToInt32(parsed.GetType().GetField("Types").GetValue(parsed));
                Check((parsedTypes&Convert.ToInt32(Enum.Parse(types,name)))!=0,name+" projects retain resource classification");
                var files=(JArray)Fetch("https://api.curseforge.com/v1/mods/"+data[0]["id"]+"/files?pageSize=10")["data"];
                Check(files.Count>0,name+" file versions available");
                var file=asm.GetType("PCL.ResourceVersion").GetMethod("FromPlatformJson").Invoke(null,new object[]{files[0],Enum.Parse(types,name)});
                Check(Convert.ToInt32(file.GetType().GetField("ResourceType").GetValue(file))==Convert.ToInt32(Enum.Parse(types,name)),name+" download version type preserved");
            }
            var pluginRequest=Activator.CreateInstance(search,new object[]{Enum.Parse(types,"Plugin"),Activator.CreateInstance(storageType),40});
            var mr=Fetch((string)search.GetMethod("GetModrinthAddress").Invoke(pluginRequest,new object[]{"",false}));
            Check(((JArray)mr["hits"]).Count>0,"Modrinth plugin search returns results");
            var mrProject=Activator.CreateInstance(asm.GetType("PCL.ResourceProject"),mr["hits"][0]);
            Check((Convert.ToInt32(mrProject.GetType().GetField("Types").GetValue(mrProject))&32)!=0,"Modrinth plugin projects survive source filtering");
        }
        int engineIndex=Array.IndexOf(args,"--engine");if(engineIndex>=0)Transport.Run(asm,args[engineIndex+1],Check);
        Console.WriteLine("FEATURE CHECKS: "+checks);exitStatus=0;return 0;
      }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
      finally{if(set!=null)foreach(var pair in saved)try{set.Invoke(null,new object[]{pair.Key,pair.Value,null});}catch{}Environment.Exit(exitStatus);}
    }
    static void WriteVar(Stream stream,int value){do{int b=value&127;value>>=7;stream.WriteByte((byte)(b|(value>0?128:0)));}while(value>0);}
    static int ReadVar(Stream stream){int result=0;for(int i=0;i<5;i++){int b=stream.ReadByte();if(b<0)throw new EndOfStreamException();result|=(b&127)<<(i*7);if((b&128)==0)return result;}throw new InvalidDataException();}
}
