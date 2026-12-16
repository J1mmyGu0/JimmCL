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
        // UI action checks pump the dispatcher; never let that start the real
        // launcher, acquire its singleton or open windows in this test host.
        app.Startup-=(StartupEventHandler)Delegate.CreateDelegate(typeof(StartupEventHandler),app,app.GetType().GetMethod("Application_Startup",F));
        app.DispatcherUnhandledException-=(System.Windows.Threading.DispatcherUnhandledExceptionEventHandler)Delegate.CreateDelegate(typeof(System.Windows.Threading.DispatcherUnhandledExceptionEventHandler),app,app.GetType().GetMethod("Application_DispatcherUnhandledException",F));
        // Match production core identity without running startup or showing a window.
        var coreIdentity=asm.GetReferencedAssemblies().Single(n=>n.Name=="MeloongCore");
        Assembly.Load(coreIdentity).GetType("MeloongCore.Main").GetMethod("Init").Invoke(null,new object[]{"JimmCL"});

        var product=asm.GetType("PCL.JimmBranding");
        Check((string)product.GetField("ProductName").GetRawConstantValue()=="Jimm Craft Launcher"&&(string)product.GetField("ProductVersion").GetRawConstantValue()=="1.0.10","JimmCL product identity and version embedded");
        Check((string)product.GetField("VersionLabel").GetRawConstantValue()=="1.0.10 (PCL 2.99.1.1)","product version displays upstream version separately");
        var fileInfo=System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.GetFullPath(args[0]));
        Check(fileInfo.ProductName=="Jimm Craft Launcher"&&fileInfo.FileVersion=="1.0.10.0"&&fileInfo.ProductVersion=="1.0.10","Windows EXE metadata follows JimmCL 1.0.10");
        var about=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageOtherAbout"));
        about.GetType().GetMethod("PageOtherAbout_Loaded",F).Invoke(about,new object[]{about,new RoutedEventArgs()});
        var author=about.FindName("ItemAboutJimmAuthor");
        Check((string)author.GetType().GetProperty("Title").GetValue(author)=="叶满径"&&(string)author.GetType().GetProperty("Info").GetValue(author)=="Jimm Craft Launcher的开发者","about page identifies requested developer and biography");
        var ownAvatar=(Image)about.FindName("ImageAboutJimmAuthor");
        Check(((System.Windows.Media.Imaging.BitmapSource)ownAvatar.Source).PixelWidth==1080,"supplied developer avatar loads from embedded resources");
        var appRow=about.FindName("ItemAboutPcl");
        Check(((string)appRow.GetType().GetProperty("Info").GetValue(appRow)).Contains("1.0.10 (PCL 2.99.1.1)"),"live about page resolves correct product and base versions");
        Check(Descendants(about).Any(e=>e.GetType().Name=="MyListItem"&&(string)e.GetType().GetProperty("Title").GetValue(e)=="龙腾猫跃"),"original author attribution remains visible");
        using(var icon=Application.GetResourceStream(new Uri("pack://application:,,,/Plain Craft Launcher 2;component/Images/Branding/JimmCL.ico")).Stream){var header=new byte[6];icon.Read(header,0,6);Check(header[2]==1&&header[4]==7,"new J icon embeds seven Windows icon resolutions");}
        if(args.Contains("--preview")){
          var surface=new Border{Background=Brushes.White,Child=about};surface.Measure(new Size(1000,650));surface.Arrange(new Rect(0,0,1000,650));surface.UpdateLayout();
          var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(1000,650,96,96,PixelFormats.Pbgra32);bitmap.Render(surface);
          var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using(var output=File.Create(Path.GetFullPath("evidence/jimmcl-about-preview.png")))encoder.Save(output);
          Check(true,"about layout rendered offscreen without opening launcher");
        }
        settings=asm.GetType("PCL.Settings");set=settings.GetMethod("Set",F);get=settings.GetMethods(F).Single(m=>m.Name=="Get"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==2).MakeGenericMethod(typeof(string));
        foreach(var key in new[]{"UiPresentationLanguage","UiPresentationRegion","UiGlobalFont","UiMotdFont","CacheDownloadFolder","UiLogoType","UiLogoLeft","UiLogoText","SystemLastVersionReg","LaunchArgumentIndieV2","SystemJimmTermsVersion","SystemEulaVersion"})saved[key]=get.Invoke(null,new object[]{key,null});
        Action<string,object> Set=(key,value)=>set.Invoke(null,new object[]{key,value,null});
        var presentation=asm.GetType("PCL.LauncherPresentation");
        Check((string)presentation.GetMethod("Translate").Invoke(null,new object[]{"启动","en-US"})=="Launch","English launch caption");
        var traditional=(string)presentation.GetMethod("Translate").Invoke(null,new object[]{"下载","zh-TW"});Console.WriteLine("Traditional mapping code points: "+string.Join(",",traditional.Select(c=>((int)c).ToString("X4"))));
        Check(traditional=="下載","traditional Chinese conversion");
        var panel=new StackPanel();presentation.GetMethod("InstallSettings").Invoke(null,new object[]{panel});
        Check(panel.Children.Count==2,"language and font cards installed");
        presentation.GetMethod("InstallSettings").Invoke(null,new object[]{panel});Check(panel.Children.Count==2,"settings cards not duplicated");
        var root=new Window {Content=panel};
        presentation.GetMethod("Initialize").Invoke(null,new object[]{root});
        if(args.Contains("--export-lifecycle")){Set("UiPresentationLanguage","en-US");presentation.GetMethod("ApplyAll").Invoke(null,null);var sourceIndex=Array.IndexOf(args,"--source-layout");ExportLifecycle.Run(asm,Check,sourceIndex<0?null:args[sourceIndex+1]);exitStatus=0;return 0;}
        var language=Descendants(panel).OfType<ComboBox>().Single(c=>c.Name=="PresentationLanguage");
        var region=Descendants(panel).OfType<ComboBox>().Single(c=>c.Name=="PresentationRegion");
        Check(language.GetType().Name=="MyComboBox"&&region.GetType().Name=="MyComboBox"&&language.Items.Cast<object>().All(i=>i.GetType().Name=="MyComboBoxItem"),"new selectors use native PCL controls and stable item objects");
        for(int cycle=0;cycle<3;cycle++){
          foreach(int index in new[]{3,2,1,0,3}){
            language.SelectedIndex=index;
            Check(language.SelectedIndex==index&&region.SelectedIndex>=0,"actual language SelectionChanged preserves selections");
          }
        }
        region.SelectedIndex=-1;language.SelectedIndex=-1;
        region.SelectedIndex=3;language.SelectedIndex=3;
        Check((string)get.Invoke(null,new object[]{"UiPresentationLanguage",null})=="en-US","transient missing selection safely ignored");
        var setup=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageSetupUI"));
        var setupPanel=(StackPanel)setup.FindName("PanMain");presentation.GetMethod("InstallSettings").Invoke(null,new object[]{setupPanel});
        presentation.GetMethod("ApplyTree").Invoke(null,new object[]{setup});
        Check(Descendants(setup).OfType<ComboBox>().Single(c=>c.Name=="PresentationLanguage").SelectedIndex==3,"personalization page reopens with saved English");
        var setupAgain=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageSetupUI"));presentation.GetMethod("InstallSettings").Invoke(null,new object[]{setupAgain.FindName("PanMain")});
        Check(Descendants(setupAgain).OfType<ComboBox>().Single(c=>c.Name=="PresentationRegion").SelectedIndex==3,"personalization rebuild restores region without exceptions");
        Check(Descendants(panel).Where(x=>x is Button||x is TextBox||x is ComboBox).All(x=>x.GetType().Name.StartsWith("My")),"new settings have no stock Windows buttons or selectors");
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
        var independent=asm.GetType("PCL.IndependentLink");
        for(int i=0;i<100;i++){
          var room=independent.GetMethod("CreateRoom").Invoke(null,null);string code=(string)room.GetType().GetField("Code").GetValue(room);
          var parsed=independent.GetMethod("ParseRoom").Invoke(null,new object[]{code});
          if(parsed==null||code.Length!=21||!((string)parsed.GetType().GetField("NetworkName").GetValue(parsed)).StartsWith("scaffolding-mc-"))throw new Exception("U/ invite round trip");
        }Check(true,"100 modern U/ invites preserve Scaffolding credentials and checksum");
        Check(independent.GetMethod("ParseRoom").Invoke(null,new object[]{"U/0000-0000-0000-0001"})==null,"modern invite bad checksum rejected");
        var originalRoom=independent.GetMethod("ParseRoom").Invoke(null,new object[]{"P63DD-ABCDE-FGH1J-02001"});
        Check(originalRoom!=null&&(int)originalRoom.GetType().GetField("Port").GetValue(originalRoom)==25565,"original PCL invite credentials and game port retained without official discovery");
        Check(!configuration.ToString().Contains("DiscoverPeer")&&!configuration.ToString().Contains("meloong"),"official PCL discovery and mandatory peer settings removed");
        foreach(var bad in new[]{"tcp://host:123; --arg", "http://host:3", "tcp://host:123/path", "tcp://user:pass@host:123"}){
          bool rejected=false;try{independent.GetMethod("ParseNodes").Invoke(null,new object[]{bad});}catch(TargetInvocationException ex){rejected=ex.InnerException is ArgumentException;}Check(rejected,"invalid or injectable node address rejected");
        }
        var linkPage=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageLinkMain"));
        Check(linkPage.FindName("TextNodes")!=null&&linkPage.FindName("BtnCreate").GetType().Name=="MyButton"&&linkPage.FindName("TextInvite").GetType().Name=="MyTextBox","independent multiplayer page uses native PCL controls");
        language.ApplyTemplate();
        Check(language.Template!=null,"native PCL selector template is available without Windows chrome");
        if(args.Contains("--install")){
          var install=(System.Threading.Tasks.Task<string>)independent.GetMethod("EnsureEngineAsync").Invoke(null,new object[]{System.Threading.CancellationToken.None});
          var engineDirectory=install.GetAwaiter().GetResult();
          Check(File.Exists(Path.Combine(engineDirectory,"verified.json"))&&File.Exists(Path.Combine(engineDirectory,"easytier-cli.exe")),"production engine installer downloads pinned ZIP and verifies cache");
          var repeat=(System.Threading.Tasks.Task<string>)independent.GetMethod("EnsureEngineAsync").Invoke(null,new object[]{System.Threading.CancellationToken.None});
          Check(repeat.GetAwaiter().GetResult()==engineDirectory,"verified engine cache reopens without downloading again");
        }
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
        if(engineIndex>=0&&args.Contains("--public"))Transport.RunPublic(asm,args[engineIndex+1],Check);
        EnglishCoverage.Run(asm,Set,Check,args.Contains("--preview"));
        MicrosoftClientChecks.Run(asm,Check);
        HelpChecks.Run(asm,Set,Check,args.Contains("--preview"));
        UpdateChecks.Run(asm,Check);
        ModifyMetadataChecks.Run(asm,Check);
        ExportLifecycle.Run(asm,Check);
        PresentationRegression.Run(asm,Set,Check,args.Contains("--preview"));
        TitleBarLayout.Run(asm,Set,Check,args.Contains("--preview"));
        DistributionChecks.Run(asm,args[0],Set,Check,args.Contains("--preview"));
        Toolbox.Run(asm,Check,args.Contains("--preview"));
        Console.WriteLine("FEATURE CHECKS: "+checks);exitStatus=0;return 0;
      }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
      finally{
        if(set!=null)foreach(var pair in saved)try{set.Invoke(null,new object[]{pair.Key,pair.Value,null});}catch{}
        // Dispatcher-backed action tests need an orderly WPF shutdown. An abrupt
        // Environment.Exit can fail in native COM/RPC teardown after UI callbacks.
        Application.Current?.Shutdown(exitStatus);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
        var terminator=new System.Threading.Thread(()=>Environment.Exit(exitStatus));
        terminator.SetApartmentState(System.Threading.ApartmentState.MTA);
        terminator.Start();
      }
    }
    static void WriteVar(Stream stream,int value){do{int b=value&127;value>>=7;stream.WriteByte((byte)(b|(value>0?128:0)));}while(value>0);}
    static int ReadVar(Stream stream){int result=0;for(int i=0;i<5;i++){int b=stream.ReadByte();if(b<0)throw new EndOfStreamException();result|=(b&127)<<(i*7);if((b&128)==0)return result;}throw new InvalidDataException();}
    static IEnumerable<DependencyObject> Descendants(DependencyObject node){yield return node;foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())foreach(var value in Descendants(child))yield return value;}
}


