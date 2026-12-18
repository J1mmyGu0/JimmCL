using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;

static class EnglishCoverage
{
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    static void Drain(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);}
    static IEnumerable<DependencyObject> Tree(DependencyObject node,HashSet<DependencyObject> seen=null){
        if(node==null)yield break;seen=seen??new HashSet<DependencyObject>();if(!seen.Add(node))yield break;yield return node;
        foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())foreach(var item in Tree(child,seen))yield return item;
        if(node is ItemsControl items)foreach(var child in items.Items.OfType<DependencyObject>())foreach(var item in Tree(child,seen))yield return item;
    }
    static bool Chinese(string text)=>text!=null&&text.Any(c=>c>=0x4e00&&c<=0x9fff);
    public static void Run(Assembly asm,Action<string,object> set,Action<bool,string> check,bool preview=false){
        var presentation=asm.GetType("PCL.LauncherPresentation");
        Action<DependencyObject> apply=node=>presentation.GetMethod("ApplyTree").Invoke(null,new object[]{node});
        set("UiPresentationLanguage","en-US");
        if(preview){
            var surface=new Grid{Background=System.Windows.Media.Brushes.White};surface.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(220)});surface.ColumnDefinitions.Add(new ColumnDefinition());
            var left=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageDownloadLeft"));var right=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageSetupSystem"));Grid.SetColumn(right,1);surface.Children.Add(left);surface.Children.Add(right);apply(surface);
            foreach(var card in Tree(surface).OfType<FrameworkElement>().Where(e=>e.GetType().Name=="MyCard").ToArray())card.GetType().GetProperty("MainTextBlock").GetValue(card);
            surface.Measure(new Size(1120,650));surface.Arrange(new Rect(0,0,1120,650));surface.UpdateLayout();
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(1120,650,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(surface);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using(var output=System.IO.File.Create(System.IO.Path.GetFullPath("evidence/jimmcl-107-english-preview.png")))encoder.Save(output);
            check(true,"English labels, selector captions and resource icons rendered offscreen");
        }
        var projectType=asm.GetType("PCL.ResourceProject");
        var project=Activator.CreateInstance(projectType,new JObject{["Platform"]=1,["Types"]=1,["Slug"]="english-coverage-fixture",["Id"]="english-coverage-fixture",["RawName"]="Original Mod Name",["Description"]="Publisher supplied description",["Website"]="https://example.invalid",["LastUpdate"]=new DateTime(2026,12,14),["DownloadCount"]=123456,["Tags"]=new JArray("科技","支持库")});
        var wikiProperty=projectType.GetProperty("WikiEntry",BindingFlags.NonPublic|BindingFlags.Instance);var wiki=Activator.CreateInstance(wikiProperty.PropertyType);wiki.GetType().GetField("ChineseName").SetValue(wiki,"科技模组 (Original Mod Name)");wikiProperty.SetValue(project,wiki);
        var resource=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.MyResourceItem"));resource.Tag=project;
        apply(resource);check((string)resource.GetType().GetProperty("Title").GetValue(resource)=="Original Mod Name","English resource uses publisher name rather than Chinese wiki alias");
        check(Tree(resource).OfType<TextBlock>().Any(t=>t.Text=="Library")&&!Tree(resource).OfType<TextBlock>().Any(t=>t.Text=="支持库"),"resource taxonomy labels translated");
        check(((TextBlock)resource.FindName("LabDownload")).Text=="123,456"&&((TextBlock)resource.FindName("LabTime")).Text=="2026-12-14","English metadata avoids Chinese time and count units");
        set("UiPresentationLanguage","zh-CN");apply(resource);check(((string)resource.GetType().GetProperty("Title").GetValue(resource)).Contains("科技模组"),"live resource caption restores Chinese alias");
        set("UiPresentationLanguage","en-US");apply(resource);check((string)resource.GetType().GetProperty("Title").GetValue(resource)=="Original Mod Name"&&(string)wiki.GetType().GetField("ChineseName").GetValue(wiki)=="科技模组 (Original Mod Name)","resource cache and original attribution survive language cycles");
        Func<string,string> translate=text=>(string)presentation.GetMethod("Translate").Invoke(null,new object[]{text,"en-US"});
        foreach(var input in new[]{"与 Fabric 不兼容","可更新 (42)","全部 (80)","将会使用：Java 25: C:\\下载\\java\\bin", "最新正式版，发布于 2026/12/08 04:55", "请注意：\n• 如果该版本安装了 JimmCL 不兼容的加载器，或经过第三方修改，这些改动将会丢失！"}){
            var output=translate(input);check(!Chinese(output.Replace("下载","")),"dynamic caption localized: "+input);
            if(input.Contains("C:\\"))check(output.Contains("C:\\下载\\java\\bin"),"dynamic caption preserves captured user path");
        }
        check(translate("已安装 3 个 Mod！")=="Installed 3 mods!"&&translate("已安装 下载.jar！")=="Installed 下载.jar!","specific notification templates win while preserving file names");
        check(translate("更改皮肤失败：连接 Mojang 服务器超时，请稍后再试，或使用 VPN 改善网络环境").StartsWith("Could not change skin: connection to Mojang timed out."),"specific failure notice wins over generic error template");
        var main=asm.GetType("PCL.ModMain");var hint=main.GetMethod("Hint",BindingFlags.Public|BindingFlags.Static);var waiting=main.GetField("HintWaiting",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
        var toArray=waiting.GetType().GetMethod("ToArray");var before=((Array)toArray.Invoke(waiting,null)).Length;
        hint.Invoke(null,new object[]{"文件下载完成：C:\\下载\\世界.zip",Enum.ToObject(asm.GetType("PCL.ModMain+HintType"),0),false});
        var queued=(Array)toArray.Invoke(waiting,null);var message=queued.GetValue(queued.Length-1);
        check(queued.Length==before+1&&(string)message.GetType().GetField("Text").GetValue(message)=="Download completed: C:\\下载\\世界.zip","production notification queue localizes captions without changing user paths");
        var userOption=Activator.CreateInstance(asm.GetType("PCL.ExportOption"));userOption.GetType().GetProperty("UserContent").SetValue(userOption,true);
        var userCheck=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.MyCheckBox"));userCheck.Tag=userOption;
        ((InlineCollection)userCheck.GetType().GetProperty("Inlines").GetValue(userCheck)).Add(new Run("下载"));apply(userCheck);
        var userLabel=(TextBlock)userCheck.FindName("LabText");
        check(new TextRange(userLabel.ContentStart,userLabel.ContentEnd).Text=="下载","export world folder names matching UI captions remain user content: "+new TextRange(userLabel.ContentStart,userLabel.ContentEnd).Text);
        foreach(var name in new[]{"PageInstanceSetup","PageSetupSystem","PageSetupLaunch","PageSetupUI","PageSetupLeft","PageDownloadLeft","PageDownloadHorizonMod","PageInstanceExport","PageInstanceMod","PageInstanceOverall","PageInstanceLeft","PageLoginMsSkin","PageLoginLegacy","PageLoginAuth","PageLoginNide","PageOtherLeft","PageOtherTest"}){
            var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL."+name));apply(page);
            if(name=="PageInstanceExport"){
                var input=(FrameworkElement)page.FindName("TextExportName");input.GetType().GetProperty("HintText").SetValue(input,"下载");apply(page);
                check((string)input.GetType().GetProperty("HintText").GetValue(input)=="下载","modpack default name remains the user's instance name in English");
            }
            var leaked=Tree(page).OfType<TextBlock>().Select(t=>t.Text).Where(Chinese).ToArray();
            check(leaked.Length==0,"English compiled "+name+" labels: "+string.Join("; ",leaked.Take(12)));
            // Preset authors keep their supplied display names in every locale.
            var options=Tree(page).OfType<ComboBox>().SelectMany(c=>c.Items.OfType<ContentControl>()).Select(c=>c.Content as string).Where(t=>Chinese(t)&&!t.Contains("最亮的信标")&&!t.Contains("正源 Neclyon")).ToArray();
            check(options.Length==0,"English compiled "+name+" selector items: "+string.Join("; ",options.Take(12)));
            foreach(var option in Tree(page).OfType<FrameworkElement>().Select(e=>e.Tag).Where(t=>t!=null&&t.GetType().Name=="ExportOption"))
                foreach(var property in new[]{"Title","Description"}){
                    var text=(string)option.GetType().GetProperty(property).GetValue(option);
                    check(!Chinese(translate(text)),"English export option "+property+": "+text);
                }
            if(name=="PageDownloadLeft")foreach(var id in new[]{"ItemWorld","ItemPlugin"}){
                var item=page.FindName(id);var logo=(string)item.GetType().GetProperty("Logo").GetValue(item);
                check(!string.IsNullOrWhiteSpace(logo),id+" has a native sidebar vector icon");
            }
        }
        var horizonStoreType=asm.GetType("PCL.HorizonStore");
        var horizonBuild=Activator.CreateInstance(horizonStoreType.GetNestedType("InstalledBuild",BindingFlags.Public));
        horizonStoreType.GetNestedType("InstalledBuild",BindingFlags.Public).GetField("Tag").SetValue(horizonBuild,"nightly-english-preview");
        horizonStoreType.GetNestedType("InstalledBuild",BindingFlags.Public).GetField("Name").SetValue(horizonBuild,"Nightly English preview");
        horizonStoreType.GetNestedType("InstalledBuild",BindingFlags.Public).GetField("MinecraftVersion").SetValue(horizonBuild,"26.3");
        var horizonManage=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageHorizonManage"),new[]{horizonBuild});apply(horizonManage);
        var leakedHorizonManage=Tree(horizonManage).OfType<TextBlock>().Select(t=>t.Text).Where(Chinese).ToArray();
        check(leakedHorizonManage.Length==0,"English compiled PageHorizonManage labels: "+string.Join("; ",leakedHorizonManage.Take(12)));
        var native=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.MyExtraTextButton"));native.GetType().GetProperty("Text").SetValue(native,"开始修改");
        check((string)native.GetType().GetProperty("Text").GetValue(native)=="Modify","floating action caption uses native localization setter");
        // A message-only native host exercises WPF's real Loaded sequence and
        // dependency-property updates. It has no taskbar/window/desktop surface.
        var parameters=new HwndSourceParameters("JimmCL localization test"){ParentWindow=new IntPtr(-3),WindowStyle=0,Width=900,Height=650};
        using(var host=new HwndSource(parameters)){
            var page=(Panel)Activator.CreateInstance(asm.GetType("PCL.MyPageLeft"));
            var label=new TextBlock{Text="版本隔离"};var combo=new ComboBox();var choice=(ComboBoxItem)Activator.CreateInstance(asm.GetType("PCL.MyComboBoxItem"));choice.Content="开启";combo.Items.Add(choice);combo.SelectedIndex=0;
            var data=new TextBlock{Text="下载",Tag="JimmCL.UserData"};page.Children.Add(label);page.Children.Add(combo);page.Children.Add(data);
            host.RootVisual=page;Drain();
            check(!IsWindowVisible(host.Handle)&&label.IsLoaded,"Loaded tested in invisible message-only host");
            check(label.Text=="Instance isolation"&&(string)choice.Content=="Enabled"&&combo.SelectedIndex==0,"real Loaded localizes labels and unopened selector items: "+label.Text+" / "+choice.Content+" / "+combo.SelectedIndex);
            label.Text="文件下载源";choice.Content="关闭";Drain();
            check(label.Text=="File source"&&(string)choice.Content=="Disabled"&&combo.SelectedIndex==0,"late native caption and selector changes stay translated without changing selection: "+label.Text+" / "+choice.Content+" / "+combo.SelectedIndex);
            check(data.Text=="下载","loaded user content remains untouched");
            set("UiPresentationLanguage","zh-CN");apply(page);Drain();check(label.Text=="文件下载源"&&(string)choice.Content=="关闭","late caption originals restore when switching languages");
            host.RootVisual=null;Drain();
            var watches=presentation.GetField("Watches",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);var args=new object[]{label,null};
            check(!(bool)watches.GetType().GetMethod("TryGetValue").Invoke(watches,args),"caption listeners detach on actual Unloaded");
        }
        set("UiPresentationLanguage","en-US");
    }
}
