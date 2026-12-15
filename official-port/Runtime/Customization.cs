using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using PCL;

namespace ThemePort
{
    public static class Customization
    {
        public const string CurrentTag="v1.0.8";
        public const string LatestApi="https://api.github.com/repositories/1495679693/releases/latest";
        public static void CleanUi(FrameworkElement page)
        {
            foreach(var child in LogicalTreeHelper.GetChildren(page).OfType<FrameworkElement>().ToArray())CleanUi(child);
            string title=page.GetType().GetProperty("Title")?.GetValue(page,null) as string;
            string text=page.GetType().GetProperty("Text")?.GetValue(page,null) as string;
            if(page.Name=="ItemFeedback" || page.Name=="ItemVote" || title=="赞助者" || title=="Sponsors" || title=="反馈" || title=="Feedback" || title=="新功能投票" || title=="Feature voting" || text=="反馈" || text=="Feedback" || text=="新功能投票" || text=="Feature voting" || (text!=null && (text.StartsWith("赞助 PCL") || text.StartsWith("Sponsor PCL"))))
            {
                if(page.Parent is Panel parent)parent.Children.Remove(page);
                page.Visibility=Visibility.Collapsed;
                page.IsEnabled=false;
            }
        }
        public static void ConfigureUpdates(){Settings.Set("SystemSystemUpdate",3);}
        public static string NewReleaseUrl(string json)
        {
            var release=JObject.Parse(json);
            string tag=(string)release["tag_name"],url=(string)release["html_url"];
            if(string.IsNullOrWhiteSpace(tag)||string.IsNullOrWhiteSpace(url)|| (bool?)release["draft"]==true || (bool?)release["prerelease"]==true)return null;
            if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.Host!="github.com")throw new InvalidOperationException("更新地址不是 GitHub。");
            var next=System.Text.RegularExpressions.Regex.Match(tag,@"^v(\d+\.\d+\.\d+)$");
            if(!next.Success)return null;
            var current=new Version(CurrentTag.Substring(1));
            if(new Version(next.Groups[1].Value)<=current)return null;
            return url;
        }
        public static async void CheckUpdate()
        {
            try{
                string json;
                using(var client=new HttpClient()){
                    client.Timeout=TimeSpan.FromSeconds(25);
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("JimmCL-Updater/1.0.8");
                    json=await client.GetStringAsync(LatestApi);
                }
                string url=NewReleaseUrl(json);
                if(url==null){ModMain.MyMsgBox("当前已是本仓库的最新发布版本。", "检查更新");return;}
                if(ModMain.MyMsgBox("发现本仓库的新版本，是否打开 GitHub Release 下载？", "检查更新", "下载", "取消")==1)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});
            }catch(Exception ex){ModMain.MyMsgBox("检查 GitHub 更新失败："+ex.Message,"检查更新");}
        }
    }
}



