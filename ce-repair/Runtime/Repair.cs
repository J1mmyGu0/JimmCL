using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCL;
using PCL.Core.UI.Theme;
using PCL.Core.App;

namespace CeRepair;

public static class Repair
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static object? Get(object o, string name) => o.GetType().GetField(name, Flags)?.GetValue(o) ?? o.GetType().GetProperty(name, Flags)?.GetValue(o);
    static object? Call(object o, string name, params object?[] args) => o.GetType().GetMethod(name, Flags)!.Invoke(o,args);
    public static readonly string[] Colors = ["天空蓝", "龙猫蓝", "蓝屏蓝", "HMCL 蓝", "甜柠青", "小草绿", "菠萝黄", "橡木棕", "玄素黑", "滑稽彩", "铁杆粉", "神秘紫", "欧皇彩", "秋仪金", "活跃橙", "跳票红", "极客蓝", "自定义", "星空蓝"];
    public static string[] GetColors() => Colors;
    public static (int,double,double) ThemeArgs()
    {
        int n = (int)ThemeService.CurrentTheme;
        return n switch {
            0=>(235,.36,.2),1=>(255,0,-.2),2=>(268,-.05,-.1),3=>(275,-.03,-.35),
            4=>(180,0,-.15),5=>(140,0,-.25),6=>(95,.05,-.15),7=>(65,-.12,-.4),
            8=>(255,-.3,-.9),9=>(225,.05,.15),10=>(350,.12,.1),11=>(305,0,-.1),
            12=>(310,.1,.1),13=>(80,.06,.1),14=>(50,.05,.2),15=>(25,-.05,.1),
            16=>(270,-.08,0),17=>(PCL.Core.App.Configuration.ConfigService.GetConfigItem<int>("UiLauncherHue").GetValue(),0,0),
            18=>(265,-.18,-.1),_=>(235,.36,.2)
        };
    }
    public static void Setup(PageSetupUI page)
    {
        page.Loaded += (_,_) => ApplySetup(page);
        ApplySetup(page);
    }
    public static void ApplySetup(PageSetupUI page)
    {
        if(Get(page,"PanLauncherHide") is UIElement hint) hint.Visibility=Visibility.Collapsed;
        var marker=System.IO.Path.Combine(Paths.Data,"ce-theme-imported.txt");
        var legacy=System.IO.Path.Combine(Paths.Data,"Setup.ini");
        if(!System.IO.File.Exists(marker)&&System.IO.File.Exists(legacy)){
            var line=System.IO.File.ReadLines(legacy).FirstOrDefault(x=>x.StartsWith("UiLauncherTheme:"));
            if(int.TryParse(line?.Split(':').LastOrDefault(),out int old)){
                int mapped=old switch {0=>1,1=>4,2=>5,3=>6,4=>7,5=>8,6=>10,7=>11,8=>13,9=>14,10=>15,11=>16,12=>9,13=>12,14=>17,42=>18,_=>1};
                Config.Preference.Theme.LightColor=(ColorTheme)mapped;Config.Preference.Theme.DarkColor=(ColorTheme)mapped;
                System.IO.File.WriteAllText(marker,"Imported legacy theme "+old);
            }
        }
        if(Get(page,"CardLauncher") is Panel card && card.Children.OfType<Grid>().FirstOrDefault()?.Children.OfType<StackPanel>().FirstOrDefault() is StackPanel body && !body.Children.OfType<FrameworkElement>().Any(x=>x.Name=="CeRepairHue")){
            var box=new StackPanel{Name="CeRepairHue",Margin=new Thickness(0,8,0,8)};
            box.Children.Add(new TextBlock{Text="自定义配色色相（在浅色或深色配色中选择‘自定义’后生效）"});
            var hue=new Slider{Minimum=0,Maximum=360,Value=Config.Preference.Theme.WindowHue,TickFrequency=1,IsSnapToTickEnabled=true};
            hue.ValueChanged+=(_,_)=>{Config.Preference.Theme.WindowHue=(int)hue.Value;if((int)ThemeService.CurrentTheme==17){ThemeService.ApplyColorResources();if(ModMain.frmMain is not null)ThemeManager.ThemeRefresh();}};
            box.Children.Add(hue);body.Children.Add(box);
        }
    }
    public static void CleanNavigation(PageSetupLeft page)
    {
        void Clean(){if(Get(page,"ItemFeedback") is UIElement item)item.Visibility=Visibility.Collapsed;}
        Clean();page.Loaded+=(_,_)=>Clean();
    }
    public static void CleanAbout(PageSetupAbout page)
    {
        void Visit(DependencyObject node){
            if(node is MyButton button && (button.Text.Contains("赞助")||button.Text.Contains("投票")))button.Visibility=Visibility.Collapsed;
            foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().ToArray())Visit(child);
        }
        Visit(page);page.Loaded+=(_,_)=>Visit(page);
    }
    public static void OwnUpdates(PageSetupUpdate page)
    {
        if(Get(page,"PanMain") is not StackPanel body)return;body.Children.Clear();
        var card=new StackPanel{Margin=new Thickness(20)};
        card.Children.Add(new TextBlock{Text="PCL CE 2.15.1-modfix.2 · 主题与 Mod 管理修复",FontSize=18,Margin=new Thickness(0,0,0,16)});
        var status=new TextBlock{Text="更新来源：你自己的 GitHub 仓库",TextWrapping=TextWrapping.Wrap};
        var check=new Button{Content="检查修复版更新",Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,12,0,0)};
        check.Click+=async(_,_)=>{
            check.IsEnabled=false;status.Text="正在检查 GitHub…";
            try{
                using var client=new System.Net.Http.HttpClient();client.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-CE-ModRepair/2");client.Timeout=TimeSpan.FromSeconds(20);
                var json=System.Text.Json.Nodes.JsonNode.Parse(await client.GetStringAsync("https://api.github.com/repositories/1495679693/releases?per_page=30"))!.AsArray();
                var versions=json.Where(x=>x?["draft"]?.GetValue<bool>()==false).Select(x=>new{x,match=System.Text.RegularExpressions.Regex.Match((string?)x?["tag_name"]??"",@"^v2\.15\.1-ce-modfix\.(\d+)$")}).Where(v=>v.match.Success).OrderByDescending(v=>int.Parse(v.match.Groups[1].Value)).ToList();
                if(versions.Count==0||int.Parse(versions[0].match.Groups[1].Value)<=2)status.Text="当前已是最新修复版喵";
                else {status.Text="发现新修复版："+(string?)versions[0].x?["tag_name"];var link=(string?)versions[0].x?["html_url"];if(Uri.TryCreate(link,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.Host=="github.com"){var open=new Button{Content="打开新版下载页",Margin=new Thickness(0,12,0,0)};open.Click+=(_,_)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});card.Children.Add(open);}}
            }catch(Exception ex){status.Text="检查失败："+ex.Message;}finally{check.IsEnabled=true;}
        };
        card.Children.Add(status);card.Children.Add(check);body.Children.Add(card);
    }
    sealed class ItemState { public bool Dirty=true; public bool Queued; }
    static readonly ConditionalWeakTable<MyLocalCompItem,ItemState> Items=new();
    // Coalesce metadata notifications; off-page rows do no text/image work.
    public static void RefreshItem(MyLocalCompItem item)
    {
        var state=Items.GetOrCreateValue(item); state.Dirty=true;
        EnsureItem(item);
    }
    static void EnsureItem(MyLocalCompItem item)
    {
        var state=Items.GetOrCreateValue(item);
        if (item.Parent is null || state.Queued) return;
        state.Queued=true;
        item.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=> {
            state.Queued=false;
            if(item.Parent is null || !state.Dirty)return;
            state.Dirty=false; Call(item,"RepairRefreshNow");
        }));
    }
    sealed class PageState { public int Index; public string Signature=""; public bool Queued; }
    static readonly ConditionalWeakTable<PageInstanceCompResource,PageState> Pages=new();
    public const int PageSize=30;
    public static void RefreshPage(PageInstanceCompResource page)
    {
        var state=Pages.GetOrCreateValue(page);
        if(state.Queued)return;state.Queued=true;
        page.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=> {state.Queued=false;RenderPage(page);}));
    }
    public static void RenderPage(PageInstanceCompResource page)
    {
        if (Get(page,"PanList") is not StackPanel panel)return;
        var source=page.IsSearching ? (IEnumerable<ModLocalComp.LocalCompFile>)Get(page,"searchResult")! : page.modItems.Values.Select(i=>i.Entry);
        var visible=source.Where(m=>(bool)Call(page,"CanPassFilter",m)!).ToList();
        var compare=(Func<ModLocalComp.LocalCompFile,ModLocalComp.LocalCompFile,int>)Call(page,"GetSortMethod",Get(page,"currentSortMethod"))!;
        visible.Sort((a,b)=>compare(a,b));
        string sig=string.Join("|",visible.Select(m=>m.RawPath));
        if(sig!=stateSignature(page)) {Pages.GetOrCreateValue(page).Index=0;Pages.GetOrCreateValue(page).Signature=sig;}
        var state=Pages.GetOrCreateValue(page);
        int pages=Math.Max(1,(visible.Count+PageSize-1)/PageSize);state.Index=Math.Clamp(state.Index,0,pages-1);
        // A page switch clears selection so no hidden item is accidentally operated on.
        ModAnimation.AniControlEnabled++;
        try {
            panel.Children.Clear();panel.Visibility=visible.Count==0?Visibility.Collapsed:Visibility.Visible;
            var main=(StackPanel)Get(page,"PanMain")!;
            foreach(var old in main.Children.OfType<FrameworkElement>().Where(x=>x.Tag as string=="CeRepair.Navigation").ToArray())main.Children.Remove(old);
            void Navigation(bool top){
                if(pages<=1)return;
                var nav=new StackPanel{Tag="CeRepair.Navigation",Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,8)};
                var prev=new Button{Content="上一页",Padding=new Thickness(12,5,12,5),IsEnabled=state.Index>0};
                var next=new Button{Content="下一页",Padding=new Thickness(12,5,12,5),IsEnabled=state.Index<pages-1};
                void Move(int delta){page.selectedMods.Clear();state.Index+=delta;RenderPage(page);if(Get(page,"PanBack") is ScrollViewer scroll)scroll.ScrollToHome();}
                prev.Click+=(_,_)=>Move(-1);next.Click+=(_,_)=>Move(1);
                nav.Children.Add(prev);nav.Children.Add(new TextBlock{Text=$"  第 {state.Index+1}/{pages} 页 · 共 {visible.Count} 项 · 全选作用于当前页  ",VerticalAlignment=VerticalAlignment.Center});nav.Children.Add(next);
                int index=main.Children.IndexOf((UIElement)Get(page,"PanListBack")!);main.Children.Insert(top?index:index+1,nav);
            }
            Navigation(true);
            var keys=visible.Select(m=>m.RawPath).ToHashSet();page.selectedMods.IntersectWith(keys);
            foreach(var mod in visible.Skip(state.Index*PageSize).Take(PageSize)){
                if(!page.modItems.TryGetValue(mod.RawPath,out var item))continue;
                if(item.Parent is Panel parent)parent.Children.Remove(item);
                panel.Children.Add(item);item.Checked=page.selectedMods.Contains(mod.RawPath);EnsureItem(item);
            }
            Navigation(false);
        } finally {ModAnimation.AniControlEnabled--;}
        page.RefreshBars();
    }
    static string stateSignature(PageInstanceCompResource page)=>Pages.GetOrCreateValue(page).Signature;
}
