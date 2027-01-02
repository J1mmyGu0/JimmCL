using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class AboutMenuChecks
{
    public static void Run(Action<bool,string> require)
    {
        Check("zh-CN",1,false,"更多","设置","关于与鸣谢","帮助","官方网站",require);
        Check("zh-CN",1.5,true,"更多","设置","关于与鸣谢","帮助","官方网站",require);
        Check("zh-TW",1,true,"更多","設定","關於與鳴謝","說明","官方網站",require);
        Check("en-US",1,false,"More","Settings","About & credits","Help","Official website",require);
    }

    static void Check(string language,double scale,bool rounded,string more,string settings,
        string about,string help,string site,Action<bool,string> require)
    {
        var temp = Directory.CreateTempSubdirectory("jimmcl-about-");
        var config = new DesktopSettings
        {
            Language = language, Root = Path.Combine(temp.FullName,"game"), Theme = 42, RoundedLayout = rounded,
            UpdateMode = 2, ShowStartupLogo = false, Animations = false, UpdateRelease = false, UpdateSnapshot = false, HomeCards = []
        };
        if (scale == 1.5)
        {
            config.CommunityTheme = MainWindow.BuiltInAppearance(true,true,18);
            config.WindowShape = config.CommunityTheme.WindowShape!;
        }
        File.WriteAllBytes(Path.Combine(temp.FullName,MainWindow.LauncherConsentFileName),[1]);
        var window = new MainWindow(temp.FullName,config) { Width = 831, Height = 555 };
        void Pump(int ms = 60)
        {
            var timer = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(4);
            } while (timer.ElapsedMilliseconds < ms);
        }
        IEnumerable<T> Find<T>() where T : Control =>
            window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        Button Nav(string css,string name) => Find<Button>().Single(b =>
            b.Classes.Contains(css) && AutomationProperties.GetName(b) == name);
        Point Position(Control control) => control.TranslatePoint(default,window)!.Value;
        void Click(Button button)
        {
            button.BringIntoView(); Pump();
            var spot = button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;
            window.MouseMove(spot); window.MouseDown(spot,MouseButton.Left); window.MouseUp(spot,MouseButton.Left);
            window.MouseMove(new Point(12,12)); Pump(140);
        }
        void Save(string state)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } dir) return;
            Directory.CreateDirectory(dir);
            using var image = window.CaptureRenderedFrame()!;
            using var file = File.Create(Path.Combine(dir,$"about-{language}-{scale*100:0}-{state}.png"));
            image.Save(file,new PngBitmapEncoderOptions());
        }
        try
        {
            window.SetRenderScaling(scale);
            window.Show(); Pump(180);
            var tabs = Find<Button>().Where(b => b.Classes.Contains("chrome") &&
                AutomationProperties.GetName(b) is { } name && (name == more || name == settings)).ToArray();
            require(tabs.Length == 2 && Position(Nav("chrome",more)).X < Position(Nav("chrome",settings)).X,
                "More tab precedes Settings");
            Click(Nav("chrome",more));
            require(Position(Nav("side",about)).Y < Position(Nav("side",help)).Y &&
                Nav("side",about).Classes.Contains("current"),"About opens first, above Help");
            var author = Find<TextBlock>().Single(t => t.Text == "叶满径");
            var original = Find<TextBlock>().Single(t => t.Text == "龙腾猫跃");
            var repo = Find<Button>().Single(b => ToolTip.GetTip(b) as string == "https://github.com/Meloong-Git/PCL");
            var collaborator = Find<TextBlock>().Single(t => t.Text == "leaf-CatLin");
            var role = language switch
            {
                "zh-CN" => "JimmCL协力开发者喵",
                "zh-TW" => "JimmCL協力開發者喵",
                _ => "JimmCL co-developer"
            };
            var authors = author.GetVisualAncestors().OfType<Grid>().First();
            var portrait = authors.Children.OfType<Image>().Single(i => Grid.GetRow(i) == 1);
            var profile = authors.Children.OfType<Button>().Single(b => Grid.GetRow(b) == 1);
            require(Position(author).Y < Position(collaborator).Y && Position(collaborator).Y < Position(original).Y &&
                Math.Abs(Position(original).Y - Position(repo).Y) < 18 && Grid.GetRow(repo) == 2,
                "JimmCL developer, co-developer and original PCL author appear in order");
            require(portrait.Source is Bitmap && portrait.Clip is Avalonia.Media.EllipseGeometry &&
                Math.Abs(Position(portrait).Y - Position(collaborator).Y) < 10 &&
                collaborator.Parent is StackPanel labels && labels.Children.OfType<TextBlock>().Any(t => t.Text == role),
                "co-developer has a bundled circular portrait and localized role");
            require(ToolTip.GetTip(profile) as string == "https://github.com/leaf-CatLin" &&
                Math.Abs(Position(profile).X - Position(repo).X) < 1 && profile.IsEffectivelyEnabled,
                "co-developer links to the correct GitHub profile");
            var website = Find<Button>().Single(b => b.Name == "BtnAboutWebsite");
            var version = Find<TextBlock>().Single(t => t.Name == "LabAboutVersion");
            require(website.Content as string == site && ToolTip.GetTip(website) as string == "https://jimmcl.yjlt.top/" &&
                website.GetVisualAncestors().OfType<MyCard>().First() == version.GetVisualAncestors().OfType<MyCard>().First(),
                "localized website belongs to product card");
            Save("top");
            var thanks = Find<Grid>().Single(g => g.Name == "AboutAcknowledgements");
            var text = thanks.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            require(text.Contains("JimmCL 0x01") && text.Contains("bangbang93") &&
                !text.Any(t => t?.Contains("PCL",StringComparison.OrdinalIgnoreCase) == true),"JimmCL acknowledgements");
            var copy = thanks.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BtnAboutCopyGroup");
            var group = thanks.GetVisualDescendants().OfType<SelectableTextBlock>().Single();
            require(group.Text?.Contains("1135741043") == true && Position(copy).X > Position(group).X &&
                thanks.Children.OfType<Image>().First().Source is Bitmap,"group avatar, number and copy action");
            var scroll = thanks.GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.Offset = new Vector(0,Position(thanks).Y - Position(scroll).Y - 48);
            Pump(); Save("thanks");
            Click(copy);
            require(window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult() == "1135741043","copy raw group number");
            Save("copied");
            Click(Nav("chrome",settings));
            require(!website.IsAttachedToVisualTree() && Nav("chrome",settings).IsEffectivelyVisible,"Settings opens independently");
        }
        finally { window.Close(); Pump(); temp.Delete(true); }
    }
}
