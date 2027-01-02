using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class StartupBusyChecks
{
    internal static void Run(Action<bool,string> require)
    {
        CheckUpdatedConsent("en-US", true, require);
        CheckUpdatedConsent("zh-CN", false, require);
        foreach (string language in new[] { "zh-CN","zh-TW","en-US" }) CheckBusyLogin(language,require);
        CheckColdEntrance(require);
    }

    static void Pump(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    static void Wait(MainWindow window,Func<bool> ready,Action<bool,string> require,string reason)
    {
        var clock = Stopwatch.StartNew();
        while (!ready() && clock.ElapsedMilliseconds < 5000) { Pump(window); Thread.Sleep(5); }
        require(ready(),reason);
    }

    static void CheckUpdatedConsent(string language, bool accept, Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-updated-terms-");
        File.WriteAllBytes(Path.Combine(root.FullName, "launcher-consent.v1"), [1]);
        string consent = Path.Combine(root.FullName, MainWindow.LauncherConsentFileName);
        var settings = new DesktopSettings
        {
            Root = root.FullName, Language = language, Animations = false,
            ShowStartupLogo = false, UpdateMode = 2, HomeCards = []
        };
        var window = new MainWindow(root.FullName, settings, new HeldDeviceCode());
        try
        {
            window.PrepareFirstPage();
            window.Show();
            string label = accept ? "I have read and agree" : "取消";
            Button? Choice() => window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.IsEffectivelyVisible && button.Classes.Contains("dialogAction") &&
                    Equals(button.Content, label));
            Wait(window, () => Choice() != null, require, "Old consent prompts for revision 2: " + language);
            string expectedTerms = language == "en-US" ? "7. Reverse engineering and unpacking release builds" : "7. 发布版的逆向与解包";
            require(window.GetVisualDescendants().OfType<SelectableTextBlock>()
                .Any(text => text.Text?.Contains(expectedTerms, StringComparison.Ordinal) == true),
                "Consent displays the updated release terms: " + language);
            require(!File.Exists(consent), "The new revision requires an explicit choice");
            Choice()!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(window, () => accept ? File.Exists(consent) : !window.IsVisible, require,
                "Accept records the current revision and decline closes the window: " + language);
            require(File.Exists(consent) == accept, "Decline does not record acceptance");
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
            root.Delete(true);
        }
    }

    static void CheckBusyLogin(string language,Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-busy-login-");
        var settings = new DesktopSettings
        {
            Root = root.FullName, Language = language, PreferMicrosoft = true,
            Animations = false, ShowStartupLogo = false, UpdateMode = 2
        };
        File.WriteAllBytes(Path.Combine(root.FullName,MainWindow.LauncherConsentFileName),[1]);
        var handler = new HeldDeviceCode();
        var window = new MainWindow(root.FullName,settings,handler);
        try
        {
            window.Show();
            Button? Login() => window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "BtnLogin" && button.IsEffectivelyVisible);
            Wait(window,() => Login() != null,require,"busy-login sign-in page: " + language);
            var login = Login()!;
            var caption = login.Content;
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var download = window.Run(ct => release.Task.WaitAsync(ct));
            require(!download.IsCompleted && window.IsGameOrDownloadBusy,"download occupies task slot");
            for (int i = 0; i < 3; i++) login.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            string notice = language switch
            {
                "zh-CN" => "有任务正在运行，请等待当前任务完成后再登录",
                "zh-TW" => "有工作正在執行，請等待目前工作完成後再登入",
                _ => "Another task is running. Wait for it to finish before signing in"
            };
            Wait(window,() => window.GetVisualDescendants().OfType<TextBlock>()
                .Any(label => label.IsEffectivelyVisible && label.Text?.StartsWith(notice,StringComparison.Ordinal) == true),
                require,"busy login gives localized visible feedback: " + language);
            var hint = window.GetVisualDescendants().OfType<StackPanel>().Single(c => c.Name == "PanHint");
            var tasks = window.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "BtnExtraDownload");
            Wait(window,() => hint.Bounds.Height > 0 && tasks.Bounds.Height > 0,require,"busy message and task button are laid out");
            require(tasks.IsEffectivelyVisible && hint.Children.Count == 1 &&
                hint.TranslatePoint(new Point(0,hint.Bounds.Height),window)!.Value.Y <= tasks.TranslatePoint(default,window)!.Value.Y,
                "task button must not obscure the busy-login notice: " + language);
            require(handler.DeviceRequests == 0 && Equals(login.Content,caption) && login.IsEnabled &&
                !download.IsCompleted,"busy clicks preserve download, button and account flow");
            release.TrySetResult();
            Wait(window,() => download.IsCompleted,require,"download releases task slot");
            login.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(window,() => handler.DeviceRequests == 1,require,"sign-in starts after download completion");
            require(!login.IsEnabled,"sign-in disables repeated clicks once it owns the task slot");
            login.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            require(handler.DeviceRequests == 1,"repeated click never starts a second device request");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            root.Delete(true);
        }
    }

    static void CheckColdEntrance(Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-cold-frame-");
        var settings = new DesktopSettings
        {
            Root = root.FullName, Language = "en-US", Animations = true, ShowStartupLogo = false,
            UpdateMode = 2, HomeCards = [new("news")]
        };
        File.WriteAllBytes(Path.Combine(root.FullName,MainWindow.LauncherConsentFileName),[1]);
        int requests = 0;
        MainWindow.HomeFeedFixture = _ =>
        {
            Interlocked.Increment(ref requests);
            return "{\"entries\":[{\"title\":\"Startup fixture\",\"date\":\"2026-01-01\",\"readMoreLink\":\"https://www.minecraft.net/article/fixture\"}]}";
        };
        var window = new MainWindow(root.FullName,settings);
        try
        {
            window.PrepareFirstPage();
            window.Show();
            var surface = (Grid)window.Content!;
            require(surface.Opacity > 0 && surface.Opacity < .01 && surface.CacheMode is Avalonia.Media.BitmapCache,"cold tree participates in rendering before fade");
            bool stalled = false, beganDuringWarmup = false;
            // Model the cold compositor/font draw that used to consume most of
            // the fade. The entrance clock must begin after this warm-up work.
            int frame = 0;
            void ColdDraw(TimeSpan time)
            {
                if (++frame < 4) { window.RequestAnimationFrame(ColdDraw); return; }
                beganDuringWarmup = window.WindowEntranceStarted.IsCompleted;
                Thread.Sleep(180);
                stalled = true;
            }
            window.RequestAnimationFrame(ColdDraw);
            var stages = new HashSet<int>();
            int requestsBeforeFinish = 0;
            var clock = Stopwatch.StartNew();
            while (surface.RenderTransform != null && clock.ElapsedMilliseconds < 4000)
            {
                Pump(window);
                if (surface.RenderTransform != null)
                {
                    requestsBeforeFinish = Math.Max(requestsBeforeFinish,Volatile.Read(ref requests));
                    if (surface.Opacity is > .01 and < .95) stages.Add((int)(surface.Opacity * 100));
                }
                Thread.Sleep(8);
            }
            require(stalled && !beganDuringWarmup,"cold frame preparation does not consume entrance duration");
            require(stages.Count >= 3 && stages.Any(stage => stage < 35),"cold entrance keeps early and intermediate fade frames");
            require(surface.Opacity == 1 && surface.RenderTransform == null,"entrance reaches clean final pose");
            require(requestsBeforeFinish == 0,"home feed does not replace content during entrance");
            Wait(window,() => Volatile.Read(ref requests) == 1,require,"home feed resumes after entrance");
            Console.WriteLine($"Cold-frame fixture: {clock.ElapsedMilliseconds} ms including injected 180 ms warm-up; {stages.Count} intermediate opacity stages.");
        }
        finally
        {
            settings.Animations = false;
            window.Close();
            Dispatcher.UIThread.RunJobs();
            MainWindow.HomeFeedFixture = null;
            root.Delete(true);
        }
    }

    sealed class HeldDeviceCode : HttpMessageHandler
    {
        internal int DeviceRequests;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if (request.RequestUri is { Host: "login.microsoftonline.com" } uri &&
                uri.AbsolutePath.EndsWith("/devicecode",StringComparison.Ordinal))
            {
                Interlocked.Increment(ref DeviceRequests);
                await Task.Delay(Timeout.Infinite,ct);
            }
            return new(HttpStatusCode.NotFound) { Content = JsonContent.Create(new { error = "fixture" }) };
        }
    }
}
