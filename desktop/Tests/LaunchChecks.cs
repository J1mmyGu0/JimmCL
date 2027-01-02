using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

// Exercise the actual PageLaunchLeft layers. Only the launch callback is fake:
// it never resolves an account, transfers files or starts a game.
internal static class LaunchChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture,
        Action<int> pump, Action<Button> click, Action<bool,string> require)
    {
        T Named<T>(string name) where T : Control =>
            w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        var left = Named<Border>("PanLaunchLeft");
        var input = (Grid)left.Child!;
        int detachments = 0;
        void OnDetached(object? sender, VisualTreeAttachmentEventArgs args) => detachments++;
        input.DetachedFromVisualTree += OnDetached;
        void Wait(Func<bool> ready, string reason)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.ElapsedMilliseconds < 2500) pump(5);
            require(ready(), reason);
        }
        var immediate = w.StartFromHome(left, input, "Test-1", null, (_, _) => Task.CompletedTask);
        Wait(() => immediate.IsCompleted, "preflight did not finish");
        require(immediate.IsCompletedSuccessfully && left.Child == input && input.Opacity == 1 &&
            input.IsHitTestVisible && input.RenderTransform == null, "launch preflight flashed the wrong layer");
        require(detachments == 0, "a quick launch reloaded the login panel");

        LaunchRun? session = null;
        const string version = "Horizon · Nightly 2026-12-13 · 7ec3f5b";
        var busy = w.StartFromHome(left, input, version, "horizon", (ct, run) =>
        {
            session = run;
            run.Complete(LaunchStepId.Login);
            run.Start(LaunchStepId.Files);
            return Task.Delay(Timeout.Infinite, ct);
        });
        var layer = Named<Grid>("PanLaunching");
        var title = Named<TextBlock>("LabLaunchingTitle");
        var caption = Named<TextBlock>("LabLaunchingName");
        var cancel = Named<Button>("BtnCancel");
        var progress = Named<Grid>("GridProgress");
        var info = Named<Grid>("PanLaunchingInfo");
        var download = Named<TextBlock>("LabLaunchingDownload");
        var tip = Named<Grid>("PanLaunchingHint");
        var bar = progress.ColumnDefinitions[0];
        require(session != null && Math.Abs(session.Snapshot().Progress - 2d / 13d) < 1e-6,
            "Horizon launch should use its own WPF weights");
        require(!input.IsHitTestVisible, "login still accepts clicks while launching");
        require(detachments == 0 && left.Child == input && input.IsAttachedToVisualTree(),
            "entering launch progress detached the login panel");
        if (motion)
        {
            require(layer.Opacity == 0 && input.Opacity == 1, "missing preflight grace period");
            Wait(() => layer.Opacity > 0, "launch layer never appeared");
            require(layer.Opacity < 1, "launch layer skipped fade-in");
            Wait(() => layer.Opacity >= .4, "launch layer failed to brighten");
            capture("launch-enter");
        }
        pump(motion ? 660 : 165);
        require(!input.IsVisible && layer.IsHitTestVisible && layer.Opacity == 1, "launch layer did not settle");
        require(title.FontSize == 20 && title.FontWeight == FontWeight.Normal &&
            title.RenderTransform is SkewTransform { AngleX: -3 } && caption.Text == version &&
            caption.TextWrapping == TextWrapping.NoWrap && caption.TextTrimming == TextTrimming.CharacterEllipsis &&
            caption.Bounds.Width <= 221, "launch title or version no longer matches WPF");
        require(Named<TextBlock>("LabLaunchingStage").Text == "准备 Horizon 资源" &&
            Named<TextBlock>("LabLaunchingMethod").Text == "Horizon 正版登录", "wrong Horizon launch stage");
        require(!download.IsVisible && !tip.IsVisible && bar.Width.Value > 0 && bar.Width.Value <= 2d / 13d,
            "checking files showed a fake transfer rate or wrong progress");
        var point = progress.TranslatePoint(default, left)!.Value;
        var stop = cancel.TranslatePoint(default, left)!.Value;
        var heading = title.TranslatePoint(default, left)!.Value;
        Console.WriteLine($"Launch {scale}x: title {heading}, progress {point}, cancel {stop}, info {info.Bounds.Size}");
        // Reference: the original 300 x 487 WPF left pane, excluding the 48 DIP title bar.
        var name = caption.TranslatePoint(default, left)!.Value;
        var pick = Named<MyLoading>("LoadLaunching");
        var icon = pick.TranslatePoint(default, left)!.Value;
        require(Math.Abs(icon.Y - 111) < 3 && Math.Abs(heading.Y - 176) < 3 &&
            Math.Abs(name.Y - 204) < 3 && Math.Abs(point.Y - 233) < 3,
            "launch icon, heading, caption or progress baseline drifted");
        require(icon.Y + pick.Bounds.Height <= heading.Y && heading.Y + title.Bounds.Height <= name.Y &&
            name.Y + caption.Bounds.Height < point.Y, "overlapping launch controls");
        require(Math.Abs(info.TranslatePoint(default, left)!.Value.Y - 264) < 3 &&
            Math.Abs(info.Bounds.Height - 60) < 3, "launch details row height");
        require(Math.Abs(point.X - 30) < 1 && Math.Abs(progress.Bounds.Width - 240) < 1 &&
            Math.Abs(progress.Bounds.Height - 4) < 1, "launch bar geometry");
        require(Math.Abs(stop.X - 20) < 1 && Math.Abs(cancel.Bounds.Width - 260) < 1 &&
            Math.Abs(cancel.Bounds.Height - 35) < 1 && Math.Abs(stop.Y + 55 - left.Bounds.Height) < 1,
            "cancel should span the left panel");
        capture("launch-progress");
        session!.RecordDownload(4096);
        Wait(() => download.IsVisible && download.Opacity == 1, "byte count never produced a speed row");
        require(download.Text?.EndsWith("/s") == true, "launch transfer rate missing units");
        pump(120);
        capture("launch-transfer");
        session.Complete(LaunchStepId.Files);
        session.Complete(LaunchStepId.StartProcess);
        session.Start(LaunchStepId.WaitWindow);
        Wait(() => tip.IsVisible && tip.Opacity == 1 && !download.IsVisible, "missing post-launch hint");
        pump(215);
        require(title.Text == "已启动游戏" && Named<TextBlock>("LabLaunchingProgress").Opacity == 0 &&
            Math.Abs(bar.Width.Value - 1) < 1e-6, "waiting for the game should complete the bar");
        capture("launch-window");
        // The headless pointer helpers may process several render ticks before
        // MouseUp returns. Observe the entire transition, including those ticks.
        var fade = new List<double>();
        void ObserveReturn(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != Visual.OpacityProperty || input.Opacity is <= 0 or >= 1) return;
            fade.Add(input.Opacity);
            if (input.Opacity >= .35) capture("launch-exit");
        }
        input.PropertyChanged += ObserveReturn;
        try
        {
            click(cancel);
            if (motion)
            {
                Wait(() => input.Opacity == 1, "login layer did not return");
                require(fade.Distinct().Count() >= 2 && fade.SequenceEqual(fade.Order()), "login layer skipped fade-in");
            }
        }
        finally { input.PropertyChanged -= ObserveReturn; }
        Wait(() => busy.IsCompleted, "cancel did not finish");
        busy.GetAwaiter().GetResult();
        input.DetachedFromVisualTree -= OnDetached;
        require(detachments == 0, "canceling launch reloaded the login panel");
        require(left.Child == input && input.IsVisible && input.Opacity == 1 && input.IsHitTestVisible &&
            input.RenderTransform == null && !layer.IsAttachedToVisualTree(), "launch left an orphan layer");
    }
}
