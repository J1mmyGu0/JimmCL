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
            int[,] palettes={{0,210},{1,180},{2,130},{3,75},{4,35},{5,225},{6,345},{7,285},{8,50},{9,25},{10,5},{11,230},{13,290},{42,225}};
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
            Check(((FrameworkElement)page.FindName("RadioLauncherTheme14")).IsEnabled,"standalone custom theme available");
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
            string releaseUrl="https://github.com/J1mmyGu0/PCL2-ThemeCracked/releases/tag/v2.99.1.1-theme.3";
            Check((string)evaluate.Invoke(null,new object[]{"{\"tag_name\":\"v2.99.1.1-theme.3\",\"html_url\":\""+releaseUrl+"\"}"})==releaseUrl,"new repository release detected");
            Check(evaluate.Invoke(null,new object[]{"{\"tag_name\":\"v2.99.1.1-theme.1\",\"html_url\":\""+releaseUrl+"\"}"})==null,"older release is not offered as update");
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
