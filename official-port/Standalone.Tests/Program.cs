using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;

class Program
{
    static int checks;
    static void Check(bool value,string name){if(!value)throw new Exception(name);checks++;Console.WriteLine("PASS: "+name);}
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Check(args.Length>=1,"standalone EXE path supplied");
            string exe=Path.GetFullPath(args[0]);
            bool stale=args.Length==2 && args[1]=="--stale-sidecar";
            Check(stale || !Directory.EnumerateFiles(Path.GetDirectoryName(exe),"*.dll").Any(),stale?"old sidecar scenario selected":"target directory contains no DLLs");
            Check(!Directory.EnumerateFiles(AppDomain.CurrentDomain.BaseDirectory,"ThemePort*.dll").Any(),"test host has no theme DLLs");
            var assembly=Assembly.LoadFrom(exe);
            Check(assembly.GetManifestResourceNames().Contains("PCL.ThemePort.Runtime.dll"),"theme module embedded in EXE");
            var appType=assembly.GetType("PCL.Application",true);
            var app=(Application)Activator.CreateInstance(appType,true);
            appType.GetMethod("InitializeComponent").Invoke(app,null);
            var secret=assembly.GetType("PCL.ModSecret",true);
            var flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
            var refresh=secret.GetMethod("ThemeRefresh",flags);
            var settings=assembly.GetType("PCL.Settings",true);
            var getSetting=settings.GetMethods(flags).Single(m=>m.Name=="Get"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==2).MakeGenericMethod(typeof(int));
            if(args.Length==2 && args[1]=="--migration-settings")
            {
                var data=assembly.GetType("PCL.LauncherData",true);
                var target=(string)data.GetProperty("DataDirectory").GetValue(null);
                Directory.CreateDirectory(target);
                var ini=Path.Combine(target,"Setup.ini");
                var source=Path.Combine(Path.GetDirectoryName(target),"PCL-migration-fixture");
                Directory.CreateDirectory(source);
                File.WriteAllText(ini,"UiLauncherTheme:0\nUiGlobalFont:Consolas\n");
                File.WriteAllText(Path.Combine(source,"Setup.ini"),"UiLauncherTheme:42\nUiLogoText:Migrated\n");
                var rawGet=settings.GetMethods(flags).Single(m=>m.Name=="Get"&&!m.IsGenericMethod);
                object Value(string key)=>rawGet.Invoke(null,new object[]{key,null});
                var oldLogo=(string)Value("UiLogoText");
                var importer=data.GetMethod("Import");
                importer.Invoke(null,new object[]{source,target,true});
                Check((string)Value("UiLogoText")==oldLogo&&!File.ReadAllText(ini).Contains("Migrated"),"preview leaves live settings and files unchanged");
                var report=importer.Invoke(null,new object[]{source,target,false});
                Check((string)Value("UiLogoText")==oldLogo,"running launcher retains original cached value before refresh");
                var keys=report.GetType().GetField("PreferenceKeys",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(report);
                Check((bool)settings.GetMethod("ReloadImportedPreferences",flags).Invoke(null,new[]{keys}),"import refresh completes");
                Check((string)Value("UiLogoText")=="Migrated"&&(int)Value("UiLauncherTheme")==0&&(string)Value("UiGlobalFont")=="Consolas","new preference applies without restarting and existing appearance is preserved");
                Console.WriteLine("MIGRATION SETTINGS PASS: "+checks);
                app.Shutdown();Environment.Exit(0);return 0;
            }
            if(args.Length==2 && args[1]=="--fresh-default"){
                Check(!(bool)settings.GetMethod("HasSaved",flags).Invoke(null,new object[]{"UiLauncherTheme",null}),"fresh isolated host has no saved theme choice");
                Check((int)getSetting.Invoke(null,new object[]{"UiLauncherTheme",null})==42,"first run chooses Christmas Eve theme 42");
                Check((string)settings.GetMethod("GetDefault",flags).Invoke(null,new object[]{"UiPresentationLanguage"})=="system","fresh installation defaults to system display language");
                var resolved=(string)assembly.GetType("PCL.LauncherPresentation").GetMethod("CurrentLanguage").Invoke(null,null);
                Check(new[]{"zh-CN","zh-TW","en-US"}.Contains(resolved),"fresh system language resolves to a supported locale");
                refresh.Invoke(null,new object[]{42});
                Check((int)secret.GetField("ColorHue",flags).GetValue(null)==225,"fresh Christmas Eve default uses its original palette");
                Console.WriteLine("TOTAL FRESH DEFAULT PASS: "+checks);app.Shutdown();Environment.Exit(0);return 0;
            }
            if(args.Length==2 && args[1]=="--star-persisted"){
                Check((int)getSetting.Invoke(null,new object[]{"UiLauncherTheme",null})==42,"star theme survives a new process");
                refresh.Invoke(null,new object[]{42});
                Check((int)secret.GetField("ColorHue",flags).GetValue(null)==225,"saved star theme applies original palette");
                Console.WriteLine("TOTAL PERSISTENCE PASS: "+checks);app.Shutdown();Environment.Exit(0);return 0;
            }
            int[,] palettes={{0,210},{1,225},{2,225},{3,225},{4,225},{5,225},{6,225},{7,225},{8,225},{9,225},{10,225},{11,225},{13,225},{42,225}};
            for(int i=0;i<palettes.GetLength(0);i++){
                refresh.Invoke(null,new object[]{palettes[i,0]});
                Check((int)secret.GetField("ColorHue",flags).GetValue(null)==palettes[i,1],"standalone palette "+palettes[i,0]);
            }
            var runtime=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="PCL.ThemePort.Embedded.Runtime");
            Check(runtime.Location=="","theme assembly loaded from memory");
            Check(stale || !Directory.EnumerateFiles(Path.GetDirectoryName(exe),"*.dll").Any(),stale?"old sidecar did not shadow embedded module":"theme DLL was not extracted beside EXE");
            var page=(FrameworkElement)Activator.CreateInstance(assembly.GetType("PCL.PageSetupUI",true));
            runtime.GetType("ThemePort.Themes").GetMethod("ApplyUi").Invoke(null,new object[]{page});
            Check(((UIElement)page.FindName("PanLauncherHide")).Visibility==Visibility.Collapsed,"standalone theme settings available");
            Check(!((FrameworkElement)page.FindName("RadioLauncherTheme14")).IsEnabled&&((UIElement)page.FindName("RadioLauncherTheme14")).Visibility==Visibility.Collapsed,"unsupported custom theme is disabled and hidden");
            Check(app.Resources["ColorBrush3"] is SolidColorBrush,"WPF theme resources updated");
            Check(app.Windows.Count==0,"validation did not open a launcher window");
            var other=(FrameworkElement)Activator.CreateInstance(assembly.GetType("PCL.PageOtherLeft",true));
            Check(((FrameworkElement)other.FindName("ItemVote")).Visibility==Visibility.Collapsed,"voting entry removed");
            Check(((FrameworkElement)other.FindName("ItemFeedback")).Visibility==Visibility.Collapsed,"feedback entry removed");
            var about=(FrameworkElement)Activator.CreateInstance(assembly.GetType("PCL.PageOtherAbout",true));
            Check(!ContainsSponsor(about),"sponsor card removed from live logical tree");
            Check(about.FindName("BtnAboutUpdate")!=null,"update button retained");
            var customization=runtime.GetType("ThemePort.Customization");
            Check((string)customization.GetField("LatestApi").GetRawConstantValue()=="https://api.github.com/repositories/1495679693/releases/latest","update checks target owned repository ID");
            var evaluate=customization.GetMethod("NewReleaseUrl");
            string currentTag=(string)customization.GetField("CurrentTag").GetRawConstantValue();
            Check(currentTag=="v1.3.007b","compliance fork embeds version tag v1.3.007b");
            var compare=customization.GetMethod("IsNewerVersion",BindingFlags.NonPublic|BindingFlags.Static);
            bool Newer(string next,string installed)=>(bool)compare.Invoke(null,new object[]{next,installed});
            string[] order={"1.2.10","1.3.0","1.3.001","1.3.002","1.3.003","1.3.004","1.3.005","1.3.006","1.3.007","1.3.009","1.3.010","1.3.1","1.3.2","1.3.10","1.4.0","2.0.0"};
            for(int i=0;i<order.Length;i++)
                for(int j=0;j<order.Length;j++)
                    Check(Newer(order[i],order[j])==(i>j),$"version order {order[i]} vs {order[j]}");
            Check(!Newer("1.3.1-beta","1.3.001") && !Newer("1.3.1","") &&
                  !Newer("1.3.2147483648","1.3.001") && !Newer("1.3.007b","1.3.006") &&
                  !Newer("1.3.007b","1.3.007") && !Newer("1.3.007b","1.3.007b") &&
                  !Newer("1.3.007","1.3.007b") && !Newer("1.3.006","1.3.007b"),
                  "invalid, overflowing, parent and letter-suffixed fork tags are never offered as updates");
            Check(Newer("1.3.008","1.3.007b") && Newer("1.3.1","1.3.007b") &&
                  !Newer("1.3.008","1.3.009"),"installed fork version remains comparable to later numeric stable releases");
            string installedText=currentTag.Substring(1);
            if(char.IsLetter(installedText[installedText.Length-1]))installedText=installedText.Substring(0,installedText.Length-1);
            var currentVersion=new Version(installedText);
            string nextTag=$"v{currentVersion.Major}.{currentVersion.Minor}.{currentVersion.Build+1:D3}";
            string releaseUrl="https://github.com/J1mmyGu0/JimmCL/releases/tag/"+nextTag;
            Check((string)evaluate.Invoke(null,new object[]{"{\"tag_name\":\""+nextTag+"\",\"html_url\":\""+releaseUrl+"\"}"})==releaseUrl,"later numeric stable repository release is detected from the fork");
            Check(evaluate.Invoke(null,new object[]{"{\"tag_name\":\"v2.99.1.1-theme.1\",\"html_url\":\""+releaseUrl+"\"}"})==null,"older release is not offered as update");
            Check(evaluate.Invoke(null,new object[]{"{\"tag_name\":\""+currentTag+"\",\"html_url\":\""+releaseUrl+"\"}"})==null,"current JimmCL version is not an update");
            Check(evaluate.Invoke(null,new object[]{"{\"tag_name\":\"v1.3.007\",\"html_url\":\""+releaseUrl+"\"}"})==null,"fork never offers its numeric parent as an update");
            Check(evaluate.Invoke(null,new object[]{"{\"tag_name\":\"v1.3.007b\",\"html_url\":\""+releaseUrl+"\"}"})==null,"letter-suffixed fork tag is never offered as an update by any launcher rule");
            Check(evaluate.Invoke(null,new object[]{"{\"tag_name\":\"v0.9.9\",\"html_url\":\""+releaseUrl+"\"}"})==null,"older JimmCL SemVer is not an update");
            Check(evaluate.Invoke(null,new object[]{"{\"tag_name\":\""+currentTag+"\",\"prerelease\":true,\"html_url\":\""+releaseUrl+"\"}"})==null,"preview JimmCL release is not a stable update");
            var star=page.FindName("RadioLauncherTheme42") as FrameworkElement;
            Check(star!=null && (string)star.GetType().GetProperty("Text").GetValue(star,null)=="圣诞夜","Christmas Eve is listed");
            var grid=(System.Windows.Controls.Grid)page.FindName("PanLauncherTheme");
            Check(grid.Height>=30&&grid.RowDefinitions.Count==1&&System.Windows.Controls.Grid.GetColumn(star)==2,"two blue themes fit one readable row");
            runtime.GetType("ThemePort.Themes").GetMethod("ApplyUi").Invoke(null,new object[]{page});
            Check(grid.Children.OfType<FrameworkElement>().Count(c=>c.Name=="RadioLauncherTheme42")==1,"theme list refresh does not duplicate Christmas Eve");
            star.GetType().GetMethod("SetChecked").Invoke(star,new object[]{true,true});
            Check((int)getSetting.Invoke(null,new object[]{"UiLauncherTheme",null})==42,"selecting Christmas Eve saves theme ID 42");
            Check((int)secret.GetField("ThemeNow",flags).GetValue(null)==42,"Christmas Eve selection refreshes theme");
            Console.WriteLine("TOTAL STANDALONE PASS: "+checks);
            app.Shutdown();Environment.Exit(0);return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex.ToString());Environment.Exit(1);return 1;}
    }
    static bool ContainsSponsor(FrameworkElement node)
    {
        if((node.GetType().GetProperty("Title")?.GetValue(node,null) as string)=="赞助者")return true;
        return LogicalTreeHelper.GetChildren(node).OfType<FrameworkElement>().Any(ContainsSponsor);
    }
}



