using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Navigation;

internal static class TitleSnowChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("JimmCL-snow-");
        var glass = MainWindow.BuiltInAppearance(true,true,18);
        var settings = new DesktopSettings
        {
            Root = dir.FullName, LegacyFoldersScanned = true, Language = "zh-CN", Theme = 42,
            Animations = true, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false,
            UpdateSnapshot = false, CommunityTheme = glass, WindowShape = glass.WindowShape!, HomeCards = []
        };
        File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
        var window = new MainWindow(dir.FullName,settings,new Offline());
        void Pump(int ms)
        {
            var clock = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(8);
            } while (clock.ElapsedMilliseconds < ms);
        }
        try
        {
            window.SetRenderScaling(1.5);
            window.Show();
            window.Activate();
            var timeout = Stopwatch.StartNew();
            while (!window.WaitForWindowEntranceAsync(default).IsCompleted && timeout.ElapsedMilliseconds < 4500) Pump(40);
            Pump(240);
            var snow = window.GetVisualDescendants().OfType<TitleSnow>().Single();
            require(window.HasDesktopGlass && !snow.IsHitTestVisible,"transparent snow layer in desktop glass mode");
            byte[] Sample()
            {
                // Stay clear of the wordmark, navigation capsule and buttons.
                var start = snow.TranslatePoint(new Point(121,4),window)!.Value;
                int x = (int)(start.X*1.5), y = (int)(start.Y*1.5);
                using var frame = window.CaptureRenderedFrame()!;
                using var pixels = frame.Lock();
                const int stride = 150 * 4;
                var data = new byte[60 * stride];
                for (int i=0;i<60;i++) Marshal.Copy(pixels.Address+(y+i)*pixels.RowBytes+x*4,data,i*stride,stride);
                return data;
            }
            void Check(bool falling,string stage)
            {
                Pump(130);
                var first = Sample();
                // RunJobs alone does not dispatch timers in the headless host.
                using var stop = new CancellationTokenSource(270);
                Dispatcher.UIThread.MainLoop(stop.Token);
                Pump(30);
                int changed = first.Zip(Sample(),(a,b) => Math.Abs(a-b)).Count(d => d > 4);
                Console.WriteLine($"{stage}: active={window.IsActive}, changed={changed}");
                require(falling ? changed > 30 : changed == 0,$"{stage}: {changed} changed snow channels");
            }
            window.MouseMove(new Point(150,25));
            Check(true,"hovered glass title");
            window.MouseMove(new Point(-20,-20));
            Check(true,"pointer outside");
            // The headless platform does not deactivate the first window when
            // showing another. Dispatch its normal platform focus callbacks.
            void Notify(string name) => typeof(WindowBase).GetMethod(name,
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window,null);
            Notify("HandleDeactivated");
            require(!window.IsActive,"the desktop glass window lost focus");
            Check(true,"unfocused glass title");
            Notify("HandleActivated");
            require(window.IsActive,"the glass window regained focus");
            Check(true,"focused again");
            window.WindowState = WindowState.Minimized;
            Pump(100);
            window.WindowState = WindowState.Normal;
            Check(true,"restored");
            window.Resources["JimmMotion"] = false;
            Check(false,"animations off");
            window.Resources.Remove("JimmMotion");
            Check(true,"animations restored");
        }
        finally
        {
            settings.Animations = false;
            window.Close();
            Dispatcher.UIThread.RunJobs();
            dir.Delete(true);
        }
    }
}
