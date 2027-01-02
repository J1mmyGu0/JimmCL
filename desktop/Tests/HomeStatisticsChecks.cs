using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class HomeStatisticsChecks
{
    internal static void Run(Action<bool,string> require)
    {
        Check(1,false,require);
        Check(1.5,true,require);
    }

    static void Check(double scale,bool two,Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-dashboard-stats-");
        var config = new DesktopSettings { Language = "zh-CN", Root = Path.Combine(dir.FullName,"game"),
            Animations = false, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
            Theme = 42, RoundedLayout = two, TwoColumnHome = two, HomeCards = [new("playtime"), new("launches")] };
        if (two)
        {
            config.CollapsedSidebars.Add("home");
            config.HomeCards.AddRange([new("version"),new("shortcuts")]);
            var today = DateOnly.FromDateTime(DateTime.Today);
            int[] minutes = [34,74,28,102,0,0,0];
            var sample = new { Monday = today.AddDays(-(((int)today.DayOfWeek+6)%7)),
                Ticks = minutes.Select(m => TimeSpan.FromMinutes(m).Ticks).ToArray(), LauncherStarts = 35, GameStarts = 24 };
            File.WriteAllBytes(Path.Combine(dir.FullName,"play-statistics.json"), JsonSerializer.SerializeToUtf8Bytes(sample));
        }
        File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
        var window = new MainWindow(dir.FullName,config);
        var context = (DesktopContext)typeof(MainWindow).GetField("ctx",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window)!;
        void Pump()
        {
            var timer = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(4);
            } while (timer.ElapsedMilliseconds < 130);
        }
        T Find<T>(string name) where T : Control =>
            window.GetVisualDescendants().OfType<T>().Single(c => c.IsEffectivelyVisible && c.Name == name);
        void Capture(string name,Window target)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } directory) return;
            Directory.CreateDirectory(directory);
            using var bitmap = target.CaptureRenderedFrame()!;
            using var file = File.Create(Path.Combine(directory,"statistics-"+name+".png"));
            bitmap.Save(file,new PngBitmapEncoderOptions());
        }
        try
        {
            window.SetRenderScaling(scale); window.Show(); Pump();
            require(Find<HomeCardPanel>("HomeCards").ColumnCount == (two ? 2 : 1),"statistics column layout");
            var summary = Find<TextBlock>("WeeklyPlaytimeTotal");
            var runs = Find<TextBlock>("JimmCLStarts");
            var games = Find<TextBlock>("MinecraftStarts");
            require(runs.Text == (two ? "36" : "1") && games.Text == (two ? "24" : "0"),"startup count on first frame");
            require(summary.Text == (two ? "3 小时 58 分钟" : "0 分钟"),"weekly total");
            var bars = Enumerable.Range(0,7).Select(i => Find<Border>("PlaytimeBar"+i)).ToArray();
            require(bars.All(b => b.Bounds.Width > 0) && (two
                ? bars[3].Height > bars[1].Height && bars[1].Height > bars[0].Height && bars[4].Height == 2
                : bars.All(b => b.Height == 2)),"seven daily bars including zero days");
            Capture(two ? "sample" : "empty",window);
            window.Hide(); Pump(); window.Show(); Pump();
            summary = Find<TextBlock>("WeeklyPlaytimeTotal");
            runs = Find<TextBlock>("JimmCLStarts");
            games = Find<TextBlock>("MinecraftStarts");
            context.Statistics.GameStarted(101);
            Pump();
            require(runs.Text == (two ? "36" : "1") && games.Text == (two ? "25" : "1"),
                $"reshowing retains one session, counters {runs.Text}/{games.Text} on visible cards");
            context.Statistics.GameExited(101); Pump();
            require(!context.Statistics.Snapshot().Playing && (two || summary.Text == "不足 1 分钟"),"short game counted on exit");
            if (two)
            {
                var add = Find<Button>("BtnAddHomeCard");
                add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
                var picker = window.OwnedWindows.Single(w => w.Name == "HomeCardWindow");
                picker.SetRenderScaling(scale); Pump();
                var choice = picker.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CardChoice_launches");
                choice.BringIntoView(); Pump();
                Capture("picker",picker);
                picker.Close();
            }
        }
        finally { window.Close(); Pump(); dir.Delete(true); }
    }
}
