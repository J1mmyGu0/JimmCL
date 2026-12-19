using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

static class PresentationRegression
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    public static void Run(Assembly asm,Action<string,object> set,Action<bool,string> check,bool preview)
    {
        var presentation=asm.GetType("PCL.LauncherPresentation");
        Action<DependencyObject> apply=node=>presentation.GetMethod("ApplyTree").Invoke(null,new object[]{node});
        var fixture=Path.GetFullPath("evidence/presentation-102/"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(fixture);
        set("UiPresentationLanguage","en-US");set("UiGlobalFont","");
        var combo=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.MyComboBox"));
        combo.GetType().GetProperty("HintText").SetValue(combo,"游戏用户名");apply(combo);
        check((string)combo.GetType().GetProperty("HintText").GetValue(combo)=="Player name","offline username placeholder is localized");
        var translate = presentation.GetMethod("Translate");
        string English(string value) => (string)translate.Invoke(null, new object[] { value, "en-US" });
        var folder = Path.Combine(fixture, "游戏目录");
        var warning = "该文件夹中的游戏存档、游戏版本，以及 MC 之外的其他文件，都会永久丢失，不可恢复！";
        var firstPrompt = English($"你确定要删除这个文件夹吗？\r\n目标文件夹：{folder}\r\n\r\n{warning}");
        check(firstPrompt.StartsWith("Are you sure you want to delete this folder?") &&
            firstPrompt.Contains("Target folder: " + folder) && firstPrompt.Contains("will be permanently lost"),
            "folder deletion warning is translated and retains the exact folder path");
        check(English("你确定要清空这个文件夹吗？") == "Are you sure you want to empty this folder?",
            "folder emptying warning uses the correct action");
        var secondPrompt = English($"{warning}\r\n目标文件夹：{folder}\r\n\r\n如果确实要删除，请在下面输入【Potato】这个单词以继续。");
        check(secondPrompt.Contains("Target folder: " + folder) && secondPrompt.Contains("To continue, type Potato below.") &&
            English("删除确认") == "Confirm deletion" && English("永久删除文件夹") == "Permanently delete folder" &&
            English("请输入 “Potato”") == "Enter “Potato”", "typed deletion confirmation and validation are translated");
        var fool=(string)asm.GetType("PCL.ModMinecraft").GetMethod("GetMcFoolName").Invoke(null,new object[]{"26w14a"});
        check(fool.Contains("Who needs an inventory"),"April Fools descriptions use the selected language");

        var instance=Activator.CreateInstance(asm.GetType("PCL.ModMinecraft+McInstance"),Path.Combine(fixture,"下载"));
        instance.GetType().GetField("Info").SetValue(instance,"正式版 26.3, Fabric 0.20.1");
        instance.GetType().GetField("Logo").SetValue(instance,"pack://application:,,,/images/Blocks/Grass.png");
        var lazy=instance.GetType().GetMethod("ToListItem").Invoke(instance,new object[]{null});
        var item=(FrameworkElement)lazy.GetType().GetMethod("Init").Invoke(lazy,null);
        var title=(TextBlock)item.FindName("LabTitle");
        item.Measure(new Size(450,60));item.Arrange(new Rect(0,0,450,60));item.UpdateLayout();
        check((string)item.GetType().GetProperty("Title").GetValue(item)=="下载"&&new TextRange(title.ContentStart,title.ContentEnd).Text=="下载","real instance factory preserves user name in English");
        var suffix=new Run(" | custom suffix"){FontSize=12,Foreground=Brushes.Gray};title.Inlines.Add(suffix);
        foreach(var language in new[]{"zh-CN","en-US","zh-TW","en-US"}){
            set("UiPresentationLanguage",language);set("UiGlobalFont","Consolas");apply(item);
            item.Language=System.Windows.Markup.XmlLanguage.GetLanguage(language);item.Measure(new Size(450,60));item.Arrange(new Rect(0,0,450,60));item.UpdateLayout();
            title.GetBindingExpression(TextBlock.TextProperty)?.UpdateTarget();
            check(new TextRange(title.ContentStart,title.ContentEnd).Text.StartsWith("下载")&&title.Inlines.Contains(suffix)&&suffix.FontSize==12,"language and layout refresh retain instance name and styled suffix: "+language);
        }
        set("UiGlobalFont","");apply(item);check(new TextRange(title.ContentStart,title.ContentEnd).Text.StartsWith("下载"),"default font restoration retains instance name");
        check(((string)item.GetType().GetProperty("Info").GetValue(item)).StartsWith("Release 26.3"),"generated instance metadata is translated without translating names");
        var button=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.MyButton"));button.GetType().GetProperty("Text").SetValue(button,"正在加载");
        check((string)button.GetType().GetProperty("Text").GetValue(button)=="Loading","asynchronous native button captions localize immediately");
        button.GetType().GetProperty("Text").SetValue(button,"下载");check((string)button.GetType().GetProperty("Text").GetValue(button)=="Download","changed native caption remains localized");
        set("UiPresentationLanguage","zh-CN");apply(button);check((string)button.GetType().GetProperty("Text").GetValue(button)=="下载","native caption source restored after live updates");set("UiPresentationLanguage","en-US");
        var launch=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageLaunchLeft"));
        var manage=(FrameworkElement)launch.FindName("BtnMore");manage.Visibility=Visibility.Visible;apply(launch);
        foreach(double width in new[]{300d,280d}){
            launch.Width=width;launch.Measure(new Size(width,550));launch.Arrange(new Rect(0,0,width,550));launch.UpdateLayout();
            foreach(var name in new[]{"BtnVersion","BtnMore"}){
                var control=(FrameworkElement)launch.FindName(name);var caption=(TextBlock)control.FindName("LabText");
                check(control.ActualWidth>=100&&caption.ActualWidth<=control.ActualWidth&&caption.ActualHeight<=control.ActualHeight,"English launch caption fits "+name+" at "+width);
            }
        }
        foreach(var name in new[]{"RadioLoginType5","RadioLoginType0"}){
            var radio=(FrameworkElement)launch.FindName(name);check(!((string)radio.GetType().GetProperty("Text").GetValue(radio)).Any(c=>c>=0x4e00&&c<=0x9fff),"login mode caption translated: "+name);
        }
        var cave=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageOtherTest"));check(cave.FindName("BtnCave")==null&&cave.GetType().GetMethod("CopyCave",F)==null,"unnecessary echo copy button and failing handler removed");
        var setup=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageSetupUI"));
        AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="PCL.ThemePort.Embedded.Runtime").GetType("ThemePort.Themes").GetMethod("ApplyUi").Invoke(null,new object[]{setup});apply(setup);
        var theme=(Grid)setup.FindName("PanLauncherTheme");
        check(theme.ColumnDefinitions.Count==3&&theme.RowDefinitions.Count==1,"English themes show two readable blue options");
        setup.Measure(new Size(600,650));setup.Arrange(new Rect(0,0,600,650));setup.UpdateLayout();
        foreach(var radio in theme.Children.OfType<FrameworkElement>().Where(r=>r.GetType().Name=="MyRadioBox"&&r.Visibility==Visibility.Visible)){
            var label=(TextBlock)radio.FindName("LabText");check(label.ActualWidth<=radio.ActualWidth-24&&label.ActualHeight<=38,"English theme text fits: "+radio.Name);
        }
        set("UiPresentationLanguage","zh-CN");apply(setup);check(theme.ColumnDefinitions.Count==3&&theme.RowDefinitions.Count==1,"Chinese theme layout retains two blue options after language switch");set("UiPresentationLanguage","en-US");
        using(var stream=asm.GetManifestResourceStream("PCL.Localization.en.json"))using(var reader=new StreamReader(stream)){
            var catalog=JObject.Parse(reader.ReadToEnd());check(catalog.Properties().Count()>=880,"expanded English catalog embedded");
            foreach(var key in new[]{"更多","正版","离线","文件夹列表","添加或导入","当前文件夹","背景图片"})check((string)presentation.GetMethod("Translate").Invoke(null,new object[]{key,"en-US"})!=key,"English core caption: "+key);
        }
        var data=asm.GetType("PCL.LauncherData");check((string)data.GetField("DataName").GetRawConstantValue()=="JimmCL"&&(string)data.GetField("SingletonName").GetRawConstantValue()=="JimmCL_SingletonMutex","separate launcher directory and singleton identity");
        check((string)asm.GetType("PCL.ModSecret").GetField("RegFolder",F).GetRawConstantValue()=="JimmCL","authentication registry uses independent JimmCL key");
        var source=Path.Combine(fixture,"PCL");var target=Path.Combine(fixture,"JimmCL");Directory.CreateDirectory(Path.Combine(source,"Pictures"));Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(source,"Setup.ini"),"UiLauncherTheme:42\nUiPresentationLanguage:en-US\nCacheMsV2OAuthRefresh:synthetic-token\nLoginAccounts:private\nLaunchFolders:private\nLaunchAdvanceRun:do-not-run\n");
        File.WriteAllText(Path.Combine(target,"Setup.ini"),"UiLauncherTheme:6\n");
        File.WriteAllText(Path.Combine(source,"Pictures","test.png"),"synthetic-image");File.WriteAllText(Path.Combine(source,"Pictures","test.exe"),"not-a-program");File.WriteAllText(Path.Combine(source,"accounts.json"),"synthetic-private-data");
        var original=File.ReadAllText(Path.Combine(source,"Setup.ini"));
        var importCore=data.GetMethod("ImportCore",F);
        var isolatedPcl="HKEY_CURRENT_USER\\Software\\JimmCLImportTest-Source-"+Guid.NewGuid().ToString("N");
        var isolatedOwn="HKEY_CURRENT_USER\\Software\\JimmCLImportTest-Target-"+Guid.NewGuid().ToString("N");
        importCore.Invoke(null,new object[]{source,target,true,new[]{isolatedPcl},isolatedOwn,true});check(!File.Exists(Path.Combine(target,"Pictures","test.png"))&&File.ReadAllText(Path.Combine(target,"Setup.ini"))=="UiLauncherTheme:6\n","migration preview performs no writes");
        importCore.Invoke(null,new object[]{source,target,false,new[]{isolatedPcl},isolatedOwn,true});
        var settings=File.ReadAllText(Path.Combine(target,"Setup.ini"));check(settings.Contains("UiLauncherTheme:6")&&settings.Contains("UiPresentationLanguage:en-US")&&!settings.Contains("synthetic-token")&&!settings.Contains("private")&&!settings.Contains("do-not-run"),"migration preserves preferences and excludes accounts, paths and commands");
        check(File.Exists(Path.Combine(target,"Pictures","test.png"))&&!File.Exists(Path.Combine(target,"Pictures","test.exe"))&&!File.Exists(Path.Combine(target,"accounts.json"))&&File.ReadAllText(Path.Combine(source,"Setup.ini"))==original,"migration copies permitted media and leaves original data unchanged");
        var oldInstance=Path.Combine(fixture,"legacy-instance");Directory.CreateDirectory(Path.Combine(oldInstance,"PCL"));
        File.WriteAllText(Path.Combine(oldInstance,"PCL","Setup.ini"),"IsStar:True\nCustomInfo:My description\nVersionRamCustom:4\nVersionServerAuthServer:private\nVersionAdvanceRun:do-not-run\n");
        File.WriteAllText(Path.Combine(oldInstance,"PCL","config.json"),"{\"MinecraftInstallManifest\":{},\"LoginAccounts\":\"synthetic-private-data\"}");
        data.GetMethod("ImportInstanceMetadata").Invoke(null,new object[]{oldInstance});
        var instanceIni=File.ReadAllText(Path.Combine(oldInstance,"JimmCL","Setup.ini"));var instanceJson=File.ReadAllText(Path.Combine(oldInstance,"JimmCL","config.json"));
        check(instanceIni.Contains("IsStar:True")&&instanceIni.Contains("VersionRamCustom:4")&&!instanceIni.Contains("private")&&!instanceIni.Contains("do-not-run")&&!instanceJson.Contains("LoginAccounts"),"legacy instance settings become a separate credential-free copy");
        File.AppendAllText(Path.Combine(oldInstance,"PCL","Setup.ini"),"CustomInfo:changed by PCL\n");data.GetMethod("ImportInstanceMetadata").Invoke(null,new object[]{oldInstance});
        check(File.ReadAllText(Path.Combine(oldInstance,"JimmCL","Setup.ini"))==instanceIni,"later PCL edits do not overwrite JimmCL instance settings");
        bool overlap=false;try{importCore.Invoke(null,new object[]{source,Path.Combine(source,"nested"),false,new[]{isolatedPcl},isolatedOwn,true});}catch(TargetInvocationException ex){overlap=ex.InnerException is IOException;}check(overlap,"migration rejects overlapping source and destination");
        // PCL stores the selected folder in PCL\Setup.ini (LaunchFolderSelect) and
        // custom folders in HKCU\Software\PCL (LaunchFolders). Isolated registry keys
        // keep the real PCL and JimmCL settings untouched.
        var gameRoot=Path.Combine(fixture,"game-folders");Directory.CreateDirectory(gameRoot);
        var pclBase=Path.Combine(gameRoot,"pcl");var folderSource=Path.Combine(pclBase,"PCL");Directory.CreateDirectory(folderSource);
        var folderTarget=Path.Combine(fixture,"game-folders-target");Directory.CreateDirectory(folderTarget);
        var pclSelected=Path.Combine(pclBase,".minecraft");Directory.CreateDirectory(Path.Combine(pclSelected,"versions"));
        var folderA=Path.Combine(gameRoot,"Custom A");Directory.CreateDirectory(folderA);
        var folderB=Path.Combine(gameRoot,"CustomB");Directory.CreateDirectory(folderB);
        var folderExisting=Path.Combine(gameRoot,"Existing");Directory.CreateDirectory(folderExisting);
        var folderMissing=Path.Combine(gameRoot,"Unavailable");
        var pclReg="HKEY_CURRENT_USER\\Software\\JimmCLImportTest-PCL-"+Guid.NewGuid().ToString("N");
        var ownReg="HKEY_CURRENT_USER\\Software\\JimmCLImportTest-Own-"+Guid.NewGuid().ToString("N");
        var pclReg2="HKEY_CURRENT_USER\\Software\\JimmCLImportTest-PCL2-"+Guid.NewGuid().ToString("N");
        var ownReg2="HKEY_CURRENT_USER\\Software\\JimmCLImportTest-Own2-"+Guid.NewGuid().ToString("N");
        var pclReg3="HKEY_CURRENT_USER\\Software\\JimmCLImportTest-PCL3-"+Guid.NewGuid().ToString("N");
        var ownReg3="HKEY_CURRENT_USER\\Software\\JimmCLImportTest-Own3-"+Guid.NewGuid().ToString("N");
        var sharedBase=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"import-shared-"+Guid.NewGuid().ToString("N"));
        int Field(object report,string name)=>(int)report.GetType().GetField(name).GetValue(report);
        string ReadFolders(string path){using(var key=Registry.CurrentUser.OpenSubKey(path.Substring("HKEY_CURRENT_USER\\".Length)))return (string)key?.GetValue("LaunchFolders");}
        void WriteFolders(string path,string value){using(var key=Registry.CurrentUser.CreateSubKey(path.Substring("HKEY_CURRENT_USER\\".Length)))key.SetValue("LaunchFolders",value);}
        try{
            WriteFolders(pclReg,"A>"+folderA+"\\|Same>"+folderExisting+"\\|Gone>"+folderMissing+"\\|bad-entry|B>"+folderB+"\\|B2>"+folderB+"\\");
            WriteFolders(ownReg,"Keep>"+folderExisting+"\\");
            var folderTargetIni=Path.Combine(folderTarget,"Setup.ini");
            File.WriteAllText(Path.Combine(folderSource,"Setup.ini"),"LaunchFolderSelect:$.minecraft\\\r\nUiLauncherTheme:42\r\n");
            File.WriteAllText(folderTargetIni,"UiLauncherTheme:6\r\nLaunchFolderSelect:$JimmCL\\Minecraft\\\r\n");
            var originalFolders=ReadFolders(ownReg);
            var originalTargetIni=File.ReadAllText(folderTargetIni);
            var folderPreview=importCore.Invoke(null,new object[]{folderSource,folderTarget,true,new[]{pclReg},ownReg,true});
            check(Field(folderPreview,"FoldersImported")==3&&Field(folderPreview,"FoldersPreserved")==2&&Field(folderPreview,"FoldersRejected")==2,"folder migration preview counts imported, existing and unavailable PCL folders");
            check(ReadFolders(ownReg)==originalFolders&&File.ReadAllText(folderTargetIni)==originalTargetIni,"folder migration preview performs no writes");
            var folderImport=importCore.Invoke(null,new object[]{folderSource,folderTarget,false,new[]{pclReg},ownReg,true});
            check(Field(folderImport,"FoldersImported")==3&&Field(folderImport,"FoldersPreserved")==2&&Field(folderImport,"FoldersRejected")==2,"folder migration reports imported, existing and unavailable PCL folders");
            var ownFolders=ReadFolders(ownReg);
            check(ownFolders.StartsWith("Keep>"+folderExisting+"\\|")&&ownFolders.Contains("|A>"+folderA+"\\")&&ownFolders.Contains("|B>"+folderB+"\\")&&!ownFolders.Contains("Gone>")&&!ownFolders.Contains("bad-entry")&&ownFolders.Split('|').Count(e=>e.StartsWith("B2>"))==0,"folder migration keeps existing folders and appends available PCL folders without duplicates");
            check(ownFolders.Split('|').Contains("pcl>"+pclSelected+"\\"),"selected PCL folder is added to the migrated folder list");
            var migratedIni=File.ReadAllText(folderTargetIni);
            check(migratedIni.Contains("UiLauncherTheme:6")&&migratedIni.Contains("LaunchFolderSelect:"+pclSelected+"\\")&&!migratedIni.Contains("$JimmCL"),"folder migration keeps target settings and stores the selected PCL folder");
            check(ReadFolders(pclReg)=="A>"+folderA+"\\|Same>"+folderExisting+"\\|Gone>"+folderMissing+"\\|bad-entry|B>"+folderB+"\\|B2>"+folderB+"\\","folder migration leaves the source PCL registry unchanged");
            var invalidTarget=Path.Combine(fixture,"game-folders-invalid");Directory.CreateDirectory(invalidTarget);
            var invalidIni=Path.Combine(invalidTarget,"Setup.ini");
            File.WriteAllText(invalidIni,"UiLauncherTheme:6\r\nLaunchFolderSelect:$JimmCL\\Minecraft\\\r\n");
            File.WriteAllText(Path.Combine(folderSource,"Setup.ini"),"LaunchFolderSelect:"+folderMissing+"\\\r\n");
            var invalidImport=importCore.Invoke(null,new object[]{folderSource,invalidTarget,false,new[]{pclReg2},ownReg2,true});
            check(Field(invalidImport,"FoldersImported")==0&&Field(invalidImport,"FoldersRejected")==1&&File.ReadAllText(invalidIni)=="UiLauncherTheme:6\r\nLaunchFolderSelect:$JimmCL\\Minecraft\\\r\n"&&ReadFolders(ownReg2)==null,"unavailable PCL selection is skipped without replacing the target selection");
            // The selected folder lives under the launcher program folder: the
            // stored selection must stay relative ("$") instead of an absolute path.
            var sharedPcl=Path.Combine(sharedBase,"PCL");Directory.CreateDirectory(sharedPcl);
            var sharedSelection=Path.Combine(sharedBase,".minecraft");Directory.CreateDirectory(Path.Combine(sharedSelection,"versions"));
            var sharedTarget=Path.Combine(fixture,"game-folders-shared");Directory.CreateDirectory(sharedTarget);
            File.WriteAllText(Path.Combine(sharedPcl,"Setup.ini"),"LaunchFolderSelect:$.minecraft\\\r\n");
            var sharedImport=importCore.Invoke(null,new object[]{sharedPcl,sharedTarget,false,new[]{pclReg3},ownReg3,true});
            var sharedIni=File.ReadAllText(Path.Combine(sharedTarget,"Setup.ini"));
            check(sharedIni.Contains("LaunchFolderSelect:$"+Path.GetFileName(sharedBase)+"\\.minecraft\\")&&(ReadFolders(ownReg3)??"").Contains(">"+sharedSelection+"\\"),"shared base keeps the migrated selection relative and lists the selected folder");
        }finally{
            foreach(var registryRoot in new[]{pclReg,ownReg,pclReg2,ownReg2,pclReg3,ownReg3})try{Registry.CurrentUser.DeleteSubKeyTree(registryRoot.Substring("HKEY_CURRENT_USER\\".Length),false);}catch{}
            try{if(Directory.Exists(sharedBase))Directory.Delete(sharedBase,true);}catch{}
        }
        var migration=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageDataMigration"));apply(migration);check(migration.GetType().BaseType.Name=="MyPageRight","migration page uses native PCL page framework");
        var left=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageOtherLeft"));check(left.FindName("ItemMigration")!=null,"More contains data migration entry");
        var entry=(FrameworkElement)left.FindName("ItemMigration");
        var routeType=asm.GetType("PCL.FormMain+PageSubType");
        var route=Enum.ToObject(routeType,Convert.ToInt32(entry.Tag));
        var pageGet=left.GetType().GetMethod("PageGet");
        var routed=pageGet.Invoke(left,new[]{route});
        check(routed.GetType().Name=="PageDataMigration","actual sidebar tag resolves through More PageGet router");
        var sourceBox=Nodes((DependencyObject)routed).OfType<TextBox>().Single();
        sourceBox.Text=source;
        check(ReferenceEquals(routed,pageGet.Invoke(left,new[]{route})),"migration route retains page state when revisited");
        check(Nodes((DependencyObject)pageGet.Invoke(left,new[]{route})).OfType<TextBox>().Single().Text==source,"migration route retains selected source folder");
        left.GetType().GetField("PageID").SetValue(left,route);
        check(ReferenceEquals(routed,pageGet.Invoke(left,new[]{Enum.ToObject(routeType,-1)})),"default More route reopens selected migration page");
        foreach(var culture in new[]{"zh-CN","en-US"}){
            set("UiPresentationLanguage",culture);apply(left);
            check(ReferenceEquals(routed,pageGet.Invoke(left,new[]{Enum.ToObject(routeType,Convert.ToInt32(entry.Tag))})),"localized sidebar keeps migration route: "+culture);
        }
        foreach(var pair in new[]{Tuple.Create(0,"PageOtherHelp"),Tuple.Create(1,"PageOtherAbout"),Tuple.Create(2,"PageOtherTest")})
            check(pageGet.Invoke(left,new[]{Enum.ToObject(routeType,pair.Item1)}).GetType().Name==pair.Item2,"existing More route still resolves: "+pair.Item2);
        var uiTarget=(string)data.GetProperty("DataDirectory").GetValue(null);
        if(!uiTarget.StartsWith(AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase))throw new Exception("UI import test must stay in test-host directory");
        var mediaName="route-"+Guid.NewGuid().ToString("N")+".png";
        File.WriteAllText(Path.Combine(source,"Pictures",mediaName),"synthetic-routing-image");
        var previewButton=Nodes((DependencyObject)routed).OfType<FrameworkElement>().Single(e=>e.GetType().Name=="MyButton"&&(string)e.GetType().GetProperty("Text").GetValue(e)=="Preview import");
        var importButton=Nodes((DependencyObject)routed).OfType<FrameworkElement>().Single(e=>e.GetType().Name=="MyButton"&&(string)e.GetType().GetProperty("Text").GetValue(e)=="Import");
        var status=((StackPanel)sourceBox.Parent).Children.OfType<TextBlock>().Last();
        // The production import also migrates PCL's registry folder list. Those
        // bindings are live here, so snapshot and restore the JimmCL value; the
        // PCL side is only read.
        using(var folderRegistry=Registry.CurrentUser.CreateSubKey("Software\\JimmCL")){
            var savedFolders=folderRegistry.GetValue("LaunchFolders");
            try{
                ClickAndWait(previewButton,importButton);
                check(status.Text.StartsWith("Preview:")&&!File.Exists(Path.Combine(uiTarget,"Pictures",mediaName)),"routed preview button completes without copying files");
                ClickAndWait(importButton,importButton);
                check(status.Text.StartsWith("Imported:")&&File.ReadAllText(Path.Combine(uiTarget,"Pictures",mediaName))=="synthetic-routing-image","routed import button copies permitted data in isolated host");
            }finally{
                if(savedFolders==null)folderRegistry.DeleteValue("LaunchFolders",false);else folderRegistry.SetValue("LaunchFolders",savedFolders);
            }
        }
        if(preview){
            var surface=new StackPanel{Background=Brushes.White,Width=900};
            var logo=new System.Windows.Shapes.Path{Data=Geometry.Parse("M3 5 H18 V21 C18 31 3 31 3 22 M29 12 V28 M29 3 V3.2 M40 28 V12 M40 17 C40 10 51 9 51 17 V28 M51 17 C51 10 62 10 62 17 V28 M73 28 V12 M73 17 C73 10 84 10 84 17 V28 M84 17 C84 10 95 10 95 17 V28 M123 7 C118 0 106 2 104 13 C102 25 114 32 123 25 M134 3 V28 H149"),Stroke=Brushes.White,StrokeThickness=2.7,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Stretch=Stretch.Uniform,Width=78,Height=20,Margin=new Thickness(20)};
            surface.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb(45,65,145)),Child=logo});
            surface.Children.Add(item);surface.Children.Add(launch);surface.Children.Add(migration);
            surface.Measure(new Size(900,1050));surface.Arrange(new Rect(0,0,900,1050));surface.UpdateLayout();
            var bmp=new RenderTargetBitmap(900,1050,96,96,PixelFormats.Pbgra32);bmp.Render(surface);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var output=File.Create("evidence/jimmcl-102-regression-preview.png"))encoder.Save(output);
            check(true,"fixed instance title, English controls and vector wordmark rendered offscreen");
        }
        set("UiPresentationLanguage","zh-CN");set("UiGlobalFont","");
    }
    static System.Collections.Generic.IEnumerable<DependencyObject> Nodes(DependencyObject root){yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var node in Nodes(child))yield return node;}
    static void ClickAndWait(FrameworkElement button,FrameworkElement busy){
        var previous=System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try{
            ((Delegate)button.GetType().GetField("ClickEvent",F).GetValue(button)).DynamicInvoke(button,null);
            var frame=new System.Windows.Threading.DispatcherFrame();var watch=System.Diagnostics.Stopwatch.StartNew();
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(10)};
            timer.Tick+=(sender,args)=>{if(busy.IsEnabled||watch.Elapsed>TimeSpan.FromSeconds(10))frame.Continue=false;};
            timer.Start();try{System.Windows.Threading.Dispatcher.PushFrame(frame);}finally{timer.Stop();}
            if(!busy.IsEnabled)throw new Exception("Migration button timed out");
        }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
    }
}
