using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class SimpleHomeLayoutChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> require)
    {
        Check("zh-CN",true,1.5,require);
        Check("en-US",false,1,require);
        Check("zh-TW",false,1.5,require);
    }

    static void Check(string language,bool glass,double scale,Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-simple-");
        var settings = new DesktopSettings
        {
            Language = language, Root = Path.Combine(dir.FullName,"game"), OfflineName = "Player",
            Animations = glass, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
            Theme = 42, RoundedLayout = glass, LayoutRadius = 18, TwoColumnHome = glass,
            HomeCards = [new("simple-home"),new("shortcuts"),new("version"),new("launches"),new("playtime")]
        };
        if (glass)
        {
            settings.CommunityTheme = MainWindow.BuiltInAppearance(true,true,18);
            settings.WindowShape = settings.CommunityTheme.WindowShape!;
        }
        Directory.CreateDirectory(settings.Root);
        File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
        var window = new MainWindow(dir.FullName,settings,new Offline()) { Width = 1330,Height = 820 };
        void Pump(int ms = 60)
        {
            var watch = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(4);
            } while (watch.ElapsedMilliseconds < ms);
        }
        T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>()
            .Single(c => c.Name == name && c.IsEffectivelyVisible);
        Rect Bounds(Control c) => new(c.TranslatePoint(default,window)!.Value,c.Bounds.Size);
        void Click(Button button)
        {
            var p = Bounds(button).Center;
            window.MouseMove(p); window.MouseDown(p,MouseButton.Left); window.MouseUp(p,MouseButton.Left);
            window.MouseMove(new Point(10,10)); Pump();
        }
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length:>0 } output) return;
            Directory.CreateDirectory(output);
            using var image = window.CaptureRenderedFrame()!;
            using var file = File.Create(Path.Combine(output,$"simple-home-{language}-{name}.png"));
            image.Save(file,new PngBitmapEncoderOptions());
        }
        try
        {
            window.SetRenderScaling(scale); window.Show(); Pump(120);
            if (glass)
            {
                var ready = window.WaitForWindowEntranceAsync(default);
                var wait = Stopwatch.StartNew();
                while (!ready.IsCompleted && wait.ElapsedMilliseconds < 4500) Pump(16);
                require(ready.IsCompletedSuccessfully && window.GlassFinish,"the glass window has settled");
                Pump(120);
            }
            var card = Find<MyCard>("HomeCard_simple-home");
            var body = Find<Grid>("SimpleWelcome");
            var calendar = Find<Grid>("SimpleCalendar");
            var days = Find<Grid>("SimpleDays");
            var tools = Find<Grid>("SimpleTools");
            var overview = Find<StackPanel>("SimpleHome");
            var folders = tools.Children.OfType<MyCard>().ToArray();
            var links = overview.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("HomeGo_") == true).ToArray();
            var refresh = Find<Button>("SimpleRefresh");
            var month = (TextBlock)Find<Button>("SimpleToday").Content!;
            var now = DateTime.Today;
            string Title(int offset) => now.AddMonths(offset).ToString("Y",CultureInfo.GetCultureInfo(language));
            void CheckLayout(bool wide)
            {
                var state = $"{language} {window.Bounds.Width}x{window.Bounds.Height}";
                Capture(wide ? "wide" : "narrow");
                var left = Bounds(calendar);
                var right = Bounds(overview);
                require(Math.Abs(left.Width-right.Width)<2 && left.Right < right.Left && left.Width > body.Bounds.Width * .45 &&
                    Math.Abs(card.Bounds.Width-Find<HomeCardPanel>("HomeCards").Bounds.Width)<1.5 &&
                    Math.Abs(left.Width-days.Bounds.Width)<1 && (!wide || card.Bounds.Height < 400) &&
                    Bounds(folders.Last()).Bottom < window.Bounds.Height,
                    $"{state} calendar fills the left half, total height {card.Bounds.Height}, widths {left.Width}/{right.Width}");
                require(links.Length == 4 && links.All(b => Bounds(b).Left > left.Right) &&
                    links.Select(b => Bounds(b).Y).Distinct().Count() == (wide ? 1 : 2) &&
                    Bounds(Find<Button>("SimpleVersionButton")).Left > left.Right &&
                    Bounds(Find<Button>("SimpleInfo")).Left > left.Right && Bounds(refresh).Left > left.Right &&
                    folders.Length == 4 && tools.ColumnDefinitions.Count == (wide ? 2 : 1),
                    $"{state} all actions stay on the right and adapt to available width");
                var first = Bounds(Find<MyCard>("HomeCard_shortcuts"));
                var second = Bounds(Find<MyCard>("HomeCard_version"));
                require(first.Top > Bounds(card).Bottom &&
                    (wide && glass ? Math.Abs(first.Top-second.Top) < 1 && first.Right < second.Left : second.Top > first.Bottom),
                    $"{state} regular cards resume the selected column layout below Simple Home");
                var clipped = body.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible &&
                    t.Name != "SimpleMessage" && !string.IsNullOrEmpty(t.Text) &&
                    (t.TextLayout.TextLines.Any(l => l.HasCollapsed) || t.TextLayout.Height > t.Bounds.Height+1 ||
                        Bounds(t).Right > Bounds(body).Right + 1)).Select(t => t.Text).ToArray();
                require(clipped.Length == 0,$"{state} fully readable captions [{string.Join(", ",clipped)}]");
            }
            CheckLayout(true);
            Click(Find<Button>("SimpleNextMonth"));
            require(month.Text == Title(1),language+" next month");
            Click(Find<Button>("SimplePreviousMonth"));
            Click(Find<Button>("SimplePreviousMonth"));
            require(month.Text == Title(-1),language+" previous month");
            Click(refresh);
            require(month.Text == Title(0) && !string.IsNullOrEmpty(Find<TextBlock>("SimpleMessage").Text) &&
                days.Children.Count == 7 + DateTime.DaysInMonth(now.Year,now.Month),language+" refresh restores today and its message");
            var toggle = folders[0].GetVisualDescendants().OfType<Button>().First();
            Click(toggle); Pump(glass ? 450 : 40);
            require(folders[0].IsExpanded && Find<Button>("SimplePage_tools").Bounds.Width>0,
                language+" first group opens");
            Capture("tools");
            window.Width = 810; window.Height = 555; Pump(160);
            require(folders[0].IsExpanded && Find<Button>("SimplePage_settings").Bounds.Width>0,
                language+" resizing does not discard an open tool group");
            Click(toggle); Pump(glass ? 450 : 40);
            require(!folders[0].IsExpanded,language+" tool group closes at narrow width");
            CheckLayout(false);
            foreach (var folder in folders) folder.Expand(true);
            Pump(glass ? 500 : 55);
            var pages = tools.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("SimplePage_") == true).ToArray();
            require(pages.Length == 7 && pages.All(b => b.IsEffectivelyVisible && b.Bounds.Height>0 &&
                b.GetVisualDescendants().OfType<TextBlock>().All(t => !t.TextLayout.TextLines.Any(l => l.HasCollapsed))),
                language+" seven tool shortcuts keep their full text");
        }
        finally { settings.Animations = false; window.Close(); Pump(); dir.Delete(true); }
    }
}
