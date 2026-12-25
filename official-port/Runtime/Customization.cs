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
        public const string CurrentTag="v1.3.007b";
#if JIMMCL_LOCAL_LUNAR
        public static readonly bool IsLocalPreview=true;
#else
        public static readonly bool IsLocalPreview=CurrentTag.Contains("-skins.") || CurrentTag.Contains("-wardrobe.");
#endif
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
        public static void ConfigureUpdates(){Settings.Set("SystemSystemUpdate",3);if(IsLocalPreview)return;if(ModMain.FrmMain!=null)AutoUpdater.Attach(ModMain.FrmMain);}
        // Published update candidates keep the original strict numeric format. A fork
        // build may have one lowercase suffix on its installed version (1.3.007b):
        // older launchers ignore that tag as an update, and this fork must not offer
        // itself or its numeric parent as an upgrade. It can still see a later numeric
        // stable release. Keep the original spelling in URLs and UI.
        static Version ReleaseOrder(string text)
        {
            if (text == null || !System.Text.RegularExpressions.Regex.IsMatch(text, @"\A[0-9]+\.[0-9]+\.[0-9]+\z") ||
                !Version.TryParse(text, out var version)) return null;
            return text[text.LastIndexOf('.') + 1] == '0'
                ? new Version(version.Major, version.Minor, 0, version.Build)
                : new Version(version.Major, version.Minor, version.Build, 0);
        }

        static Version InstalledReleaseOrder(string text)
        {
            if (text != null && System.Text.RegularExpressions.Regex.IsMatch(text, @"\A[0-9]+\.[0-9]+\.[0-9]+[a-z]\z"))
                text = text.Substring(0, text.Length - 1);
            return ReleaseOrder(text);
        }

        internal static bool IsNewerVersion(string candidate, string installed)
        {
            var next = ReleaseOrder(candidate);
            var current = InstalledReleaseOrder(installed);
            return next != null && current != null && next > current;
        }

        public static string NewReleaseUrl(string json)
        {
            var release=JObject.Parse(json);
            string tag=(string)release["tag_name"],url=(string)release["html_url"];
            if(string.IsNullOrWhiteSpace(tag)||string.IsNullOrWhiteSpace(url)|| (bool?)release["draft"]==true || (bool?)release["prerelease"]==true)return null;
            if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.Host!="github.com")throw new InvalidOperationException("更新地址不是 GitHub。");
            if (!tag.StartsWith("v", StringComparison.Ordinal)) return null;
            return IsNewerVersion(tag.Substring(1), CurrentTag.Substring(1).Split('-')[0]) ? url : null;
        }
        public static async void CheckUpdate()
        {
            if(IsLocalPreview){ModMain.MyMsgBox("This local preview pauses automatic updates.","JimmCL");return;}
            await AutoUpdater.Check(true);
        }
    }
}



