using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop;

internal static class WindowExitChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> require)
    {
        Check(false,false,require);
        Check(true,false,require);
        Check(true,true,require);
    }

    static void Check(bool glass,bool paused,Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("JimmCL-exit-");
        var theme = glass ? MainWindow.BuiltInAppearance(true,true,18) : null;
        var settings = new DesktopSettings
        {
            Root = dir.FullName, LegacyFoldersScanned = true, Language = "zh-CN", Theme = 42,
            Animations = false, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false,
            UpdateSnapshot = false, CommunityTheme = theme, HomeCards = [new("playtime"),new("launches")]
        };
        if (theme != null) settings.WindowShape = theme.WindowShape!;
        File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
        var window = new MainWindow(dir.FullName,settings,new Offline());
        var prior = MainWindow.NavigationClockFixture;
        try
        {
            window.SetRenderScaling(glass ? 1.5 : 1);
            window.Show();
            var root = (Grid)window.Content!;
            void Tick()
            {
                Dispatcher.UIThread.RunJobs();
                if (window.IsVisible) window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(4);
            }
            Tick();
            settings.Animations = true;
            int attempts = 0, closes = 0;
            window.Closing += (_,e) => e.Cancel = ++attempts == 1;
            window.Closed += (_,_) => closes++;
            window.Close();
            require(window.IsVisible && root.IsHitTestVisible && root.CacheMode == null,
                "cancelling close leaves the live page interactive");
            if (paused) MainWindow.NavigationClockFixture = () => 0;
            var fade = new List<double>();
            root.PropertyChanged += (_,e) =>
            {
                if (e.Property == Visual.OpacityProperty) fade.Add(root.Opacity);
            };
            window.Close();
            window.Close();
            require(window.IsVisible && !root.IsHitTestVisible && root.CacheMode is BitmapCache,
                "close prepares one cached layer and rejects repeated clicks");
            // Simulate a first paint that took longer than the old fixed close timer.
            if (!paused) Thread.Sleep(270);
            var time = Stopwatch.StartNew();
            while (window.IsVisible && time.ElapsedMilliseconds < 3000) Tick();
            require(closes == 1 && attempts == 2 && !window.IsVisible && root.Opacity == 0,
                "exit is bounded and raises one close even with a stalled animation clock");
            if (paused) return;
            require(fade.Count(value => value is > 0 and < 1) >= 3 &&
                fade.Zip(fade.Skip(1)).All(pair => pair.Second <= pair.First),
                "a delayed first paint still gets a continuous fade");
            require(root.RenderTransform is TransformGroup { Children: [RotateTransform,TranslateTransform,
                ScaleTransform { ScaleX: .88, ScaleY: .88 }] }, "exit reaches the last scale before disposal");
        }
        finally
        {
            MainWindow.NavigationClockFixture = prior;
            settings.Animations = false;
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
            dir.Delete(true);
        }
    }
}
