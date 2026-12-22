using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;

static class HelpChecks
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static bool Chinese(string s)=>s.Any(c=>c>=0x4e00&&c<=0x9fff);
    public static void Run(Assembly asm,Action<string,object> set,Action<bool,string> check,bool preview){
        var presentation=asm.GetType("PCL.LauncherPresentation");var helper=asm.GetType("PCL.HelpLocalization");
        Func<string,string,string> translate=(s,lang)=>(string)presentation.GetMethod("Translate").Invoke(null,new object[]{s,lang});
        Func<string,string,string> url=(s,lang)=>(string)helper.GetMethod("ResolveUrl").Invoke(null,new object[]{s,lang});
        Func<string,string,bool,string> prepare=(s,lang,builtin)=>(string)helper.GetMethod("PrepareXaml").Invoke(null,new object[]{s,lang,builtin});
        var zip=(byte[])asm.GetType("PCL.My.Resources.Resources").GetProperty("Help",F).GetValue(null);
        set("UiPresentationLanguage","en-US");
        using(var archive=new ZipArchive(new MemoryStream(zip))){
            foreach(var entry in archive.Entries){
                string raw;using(var reader=new StreamReader(entry.Open()))raw=reader.ReadToEnd();
                if(entry.FullName.EndsWith(".json")){
                    var data=JObject.Parse(raw);string title=translate((string)data["Title"],"en-US"),desc=translate((string)data["Description"]??"","en-US");
                    check(!Chinese(title)&&!Chinese(desc),"help metadata translated: "+entry.FullName);
                }else if(entry.FullName.EndsWith(".xaml")){
                    string localized=prepare(raw,"en-US",true);
                    var xml=XElement.Parse("<Root xmlns:local='urn:pcl' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:sys='urn:sys' xmlns:core='urn:core' xmlns:corewpf='urn:corewpf'>"+localized+"</Root>");
                    var captions=xml.Descendants().SelectMany(e=>e.Attributes().Where(a=>new[]{"Title","Text","Info","ToolTip","HintText","Content"}.Contains(a.Name.LocalName)).Select(a=>a.Value)).Where(Chinese).ToArray();
                    check(captions.All(s=>s.StartsWith("Authors:")||s.Contains("EventType")||s.Contains("帮助\\自定义帮助.xaml")||s.StartsWith("{}{")),"help prose and headings translated: "+entry.FullName+" "+string.Join(" | ",captions.Where(s=>!s.StartsWith("Authors:")).Take(2)));
                    check(prepare(raw,"zh-CN",false)==raw,"custom help source untouched: "+entry.FullName);
                    // Invoke the production page parser; no events are executed.
                    var help=Activator.CreateInstance(asm.GetType("PCL.ModMain+HelpEntry"),titleFor(entry.FullName),localized);
                    var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageOtherHelpDetail"));
                    check((bool)page.GetType().GetMethod("Init").Invoke(page,new[]{help}),"translated help XAML loads: "+entry.FullName);
                }
            }
        }
        check(url("https://zh.minecraft.wiki/w/%E6%95%99%E7%A8%8B","en-US")=="https://minecraft.wiki/w/Tutorials","Minecraft tutorial chooses English wiki");
        check(url("https://zh.minecraft.wiki/w/%E6%95%99%E7%A8%8B","zh-CN").StartsWith("https://zh.minecraft.wiki/"),"Chinese tutorial keeps Chinese wiki");
        check(url("https://docs.github.com/zh/desktop/overview/getting-started-with-github-desktop#part-1-installing-and-authenticating","en-US").Contains("/en/desktop/"),"external GitHub tutorial chooses English edition");
        check(url("https://example.invalid/user-page","en-US")=="https://example.invalid/user-page","unlisted user URLs are not rewritten");
        foreach(string site in new[]{"https://www.mcmod.cn/","https://mineplugin.org/","https://github.com/Meloong-Git/PCL/wiki/自定义事件"}){
            string page=(string)helper.GetMethod("ReferenceContent").Invoke(null,new object[]{site,"en-US"});
            check(page!=null&&page.Contains("original source (Chinese)"),"Chinese-only source has explicit English guidance: "+site);
            check(helper.GetMethod("ReferenceContent").Invoke(null,new object[]{site,"zh-CN"})==null,"Chinese source route preserved: "+site);
        }
        using(var stream=asm.GetManifestResourceStream("JimmCL.Help.Pages.en.json"))using(var reader=new StreamReader(stream))foreach(var reference in JObject.Parse(reader.ReadToEnd()).Properties()){
            var entry=Activator.CreateInstance(asm.GetType("PCL.ModMain+HelpEntry"),(string)reference.Value["title"],(string)reference.Value["xaml"]);
            var page=Activator.CreateInstance(asm.GetType("PCL.PageOtherHelpDetail"));
            check((bool)page.GetType().GetMethod("Init").Invoke(page,new[]{entry}),"local English reference page loads: "+reference.Name);
        }
        string original="https://www.mcmod.cn/#jimmcl-original";check(url(original,"en-US")=="https://www.mcmod.cn/","explicit original-source action bypasses alternate page");
        var entryType=asm.GetType("PCL.ModMain+HelpEntry");var synthetic=Activator.CreateInstance(entryType,"安装存档","<TextBlock Text='测试'/>");
        check((string)entryType.GetProperty("SearchTitle").GetValue(synthetic)=="Install worlds","English help search uses translated titles");
        var setup=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageSetupUI"));
        var runtime=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="PCL.ThemePort.Embedded.Runtime");var themes=runtime.GetType("ThemePort.Themes");themes.GetMethod("ApplyUi").Invoke(null,new object[]{setup});presentation.GetMethod("ApplyTree").Invoke(null,new object[]{setup});
        var grid=(Grid)setup.FindName("PanLauncherTheme");
        check(grid.Children.OfType<FrameworkElement>().Where(c=>c.GetType().Name=="MyRadioBox"&&c.Visibility==Visibility.Visible&&c.IsEnabled).Select(c=>c.Name).OrderBy(x=>x).SequenceEqual(new[]{"RadioLauncherTheme0","RadioLauncherTheme42"}),"only Original blue and Christmas Eve are selectable");
        check(setup.FindName("BtnOfficialSnapshot")!=null,"official snapshot entry uses native PCL control");
        if(preview){
            var card=(FrameworkElement)setup.FindName("CardLauncher");card.Measure(new Size(850,500));card.Arrange(new Rect(0,0,850,500));card.UpdateLayout();
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(850,500,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(card);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using(var output=File.Create("evidence/jimmcl-109-themes-preview.png"))encoder.Save(output);
        }
    }
    static string titleFor(string path)=>"Tutorial: "+Path.GetFileNameWithoutExtension(path);
}
