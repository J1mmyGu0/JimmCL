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
        public const string CurrentTag="v2.99.1.1-theme.5";
        public const string LatestApi="https://api.github.com/repositories/1495679693/releases/latest";
        public static void CleanUi(FrameworkElement page)
        {
            foreach(var child in LogicalTreeHelper.GetChildren(page).OfType<FrameworkElement>().ToArray())CleanUi(child);
            string title=page.GetType().GetProperty("Title")?.GetValue(page,null) as string;
            string text=page.GetType().GetProperty("Text")?.GetValue(page,null) as string;
            if(title=="赞助者" || title=="反馈" || title=="新功能投票" || text=="反馈" || text=="新功能投票" || (text!=null && text.StartsWith("赞助 PCL")))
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
            var next=System.Text.RegularExpressions.Regex.Match(tag,@"^v(\d+\.\d+\.\d+\.\d+)-theme\.(\d+)$");
            if(!next.Success)return null;
            var current=System.Text.RegularExpressions.Regex.Match(CurrentTag,@"^v(\d+\.\d+\.\d+\.\d+)-theme\.(\d+)$");
            int comparison=new Version(next.Groups[1].Value).CompareTo(new Version(current.Groups[1].Value));
            if(comparison<0 || (comparison==0 && int.Parse(next.Groups[2].Value)<=int.Parse(current.Groups[2].Value)))return null;
            return url;
        }
        public static async void CheckUpdate()
        {
            try{
                string json;
                using(var client=new HttpClient()){
                    client.Timeout=TimeSpan.FromSeconds(25);
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("PCL2-Theme-Updater/2");
                    json=await client.GetStringAsync(LatestApi);
                }
                string url=NewReleaseUrl(json);
                if(url==null){MessageBox.Show("当前已是本仓库的最新发布版本。", "检查更新");return;}
                if(MessageBox.Show("发现本仓库的新版本，是否打开 GitHub Release 下载？", "检查更新",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});
            }catch(Exception ex){MessageBox.Show("检查 GitHub 更新失败："+ex.Message,"检查更新");}
        }
    }
}

