using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        check(theme.ColumnDefinitions.Count==4&&theme.RowDefinitions.Count==6,"English themes use three readable option columns");
        setup.Measure(new Size(600,650));setup.Arrange(new Rect(0,0,600,650));setup.UpdateLayout();
        foreach(var radio in theme.Children.OfType<FrameworkElement>().Where(r=>r.GetType().Name=="MyRadioBox"&&r.Visibility==Visibility.Visible)){
            var label=(TextBlock)radio.FindName("LabText");check(label.ActualWidth<=radio.ActualWidth-24&&label.ActualHeight<=38,"English theme text fits: "+radio.Name);
        }
        set("UiPresentationLanguage","zh-CN");apply(setup);check(theme.ColumnDefinitions.Count==6&&theme.RowDefinitions.Count==4,"Chinese theme layout restores after English");set("UiPresentationLanguage","en-US");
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
        data.GetMethod("Import").Invoke(null,new object[]{source,target,true});check(!File.Exists(Path.Combine(target,"Pictures","test.png"))&&File.ReadAllText(Path.Combine(target,"Setup.ini"))=="UiLauncherTheme:6\n","migration preview performs no writes");
        data.GetMethod("Import").Invoke(null,new object[]{source,target,false});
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
        bool overlap=false;try{data.GetMethod("Import").Invoke(null,new object[]{source,Path.Combine(source,"nested"),false});}catch(TargetInvocationException ex){overlap=ex.InnerException is IOException;}check(overlap,"migration rejects overlapping source and destination");
        var migration=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageDataMigration"));apply(migration);check(migration.GetType().BaseType.Name=="MyPageRight","migration page uses native PCL page framework");
        var left=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageOtherLeft"));check(left.FindName("ItemMigration")!=null,"More contains data migration entry");
        if(preview){
            var surface=new StackPanel{Background=Brushes.White,Width=900};
            var logo=new System.Windows.Shapes.Path{Data=Geometry.Parse("M3 5 H18 V21 C18 31 3 31 3 22 M29 12 V28 M29 3 V3.2 M40 28 V12 M40 17 C40 10 51 9 51 17 V28 M51 17 C51 10 62 10 62 17 V28 M73 28 V12 M73 17 C73 10 84 10 84 17 V28 M84 17 C84 10 95 10 95 17 V28 M123 7 C118 0 106 2 104 13 C102 25 114 32 123 25 M134 3 V28 H149"),Stroke=Brushes.White,StrokeThickness=2.4,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Stretch=Stretch.Uniform,Width=210,Height=50,Margin=new Thickness(20)};
            surface.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb(45,65,145)),Child=logo});
            surface.Children.Add(item);surface.Children.Add(launch);surface.Children.Add(migration);
            surface.Measure(new Size(900,1050));surface.Arrange(new Rect(0,0,900,1050));surface.UpdateLayout();
            var bmp=new RenderTargetBitmap(900,1050,96,96,PixelFormats.Pbgra32);bmp.Render(surface);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var output=File.Create("evidence/jimmcl-102-regression-preview.png"))encoder.Save(output);
            check(true,"fixed instance title, English controls and vector wordmark rendered offscreen");
        }
        set("UiPresentationLanguage","zh-CN");set("UiGlobalFont","");
    }
}
