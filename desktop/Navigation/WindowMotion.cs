using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using System.Diagnostics;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // FormMain.xaml's PanBack includes the shadow. Move that visual as a unit,
    // without moving the OS window or remeasuring the current page.
    readonly TitleTrack windowTrack = new();
    readonly TaskCompletionSource windowReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource windowEntranceStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task WindowEntranceStarted => windowEntranceStarted.Task;
    bool openingWindow, exitingWindow, finishClose;

    internal Task WaitForWindowEntranceAsync(CancellationToken token) => openingWindow
        ? windowReady.Task.WaitAsync(token) : Task.CompletedTask;

    // Card previews in their own window do not participate in the main window's
    // entrance. Attached home cards wait before changing layout or decoding data.
    Task WaitForWindowEntranceAsync(Control owner, CancellationToken token) =>
        TopLevel.GetTopLevel(owner) == this ? WaitForWindowEntranceAsync(token) : Task.CompletedTask;

    internal StartupLogo? OpeningLogo { get; set; }

    // Animation callbacks can run several frames ahead of the renderer. Wait
    // for completed draws, including the first texture upload, before moving.
    async Task WarmEntranceAsync(Grid root)
    {
        var compositor = ElementComposition.GetElementVisual(root)?.Compositor;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        timeout.CancelAfter(1200);
        int stable = 0;
        try
        {
            for (int i = 0; stable < 4; i++)
            {
                var start = Stopwatch.GetTimestamp();
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                RequestAnimationFrame(_ => frame.TrySetResult());
                // Both values round to one alpha level, never zero (culled).
                root.Opacity = i % 2 == 0 ? .005 : .004;
                await frame.Task.WaitAsync(timeout.Token);
                if (compositor != null)
                    await compositor.RequestCompositionBatchCommitAsync().Rendered.WaitAsync(timeout.Token);
                stable = Stopwatch.GetElapsedTime(start).TotalMilliseconds <= 34 ? stable + 1 : 0;
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
    }

    void PrepareWindowMotion(Grid root)
    {
        root.RenderTransformOrigin = RelativePoint.Center;
        openingWindow = S.Animations;
        var enter = openingWindow ? WindowEntrance(root) : null;
        var cache = openingWindow ? new BitmapCache() : null;
        if (cache != null) root.CacheMode = cache;
        void Ready()
        {
            if (cache != null && root.CacheMode == cache) root.CacheMode = null;
            openingWindow = false;
            StartupTrace.FinishWindowFrames();
            // Closing a native window waits for its compositor. Keep that
            // work outside the moving part of the transition.
            OpeningLogo?.Dismiss();
            OpeningLogo = null;
            windowReady.TrySetResult();
        }
        Opened += async (_, _) =>
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(static () => {},
                Avalonia.Threading.DispatcherPriority.Loaded);
            if (disposed) return;
            if (enter == null)
            {
                windowEntranceStarted.TrySetResult();
                Ready();
                return;
            }
            await WarmEntranceAsync(root);
            if (disposed) return;
            StartupTrace.Step("entrance-start");
            windowEntranceStarted.TrySetResult();
            windowTrack.Run(root,S.Animations,600,ms =>
            {
                StartupTrace.WindowFrame();
                enter(ms);
                OpeningLogo?.SetElapsed(ms);
                if (ms >= 600) Ready();
            }, startOnFirstFrame: true);
            // An occluded or minimized window may not receive animation frames.
            await Task.WhenAny(windowReady.Task,Task.Delay(1800,closing.Token));
            if (!disposed && openingWindow && !exitingWindow)
            {
                windowTrack.Run(root,false,600,enter);
                Ready();
            }
        };
    }

    // Both windows use the launcher's original motion curves. A stale frame
    // must never restore opacity after the user has already started closing.
    static Action<double> WindowEntrance(Grid root)
    {
        root.RenderTransformOrigin = RelativePoint.Center;
        root.Opacity = .004;
        var tilt = new RotateTransform(-4);
        var shift = new TranslateTransform(0,60);
        var pose = new TransformGroup { Children = { tilt,shift } };
        root.RenderTransform = pose;
        return ms =>
        {
            if (root.RenderTransform != pose) return;
            root.Opacity = Math.Clamp(ms / 250,.004,1);
            shift.Y = 60 * (1 - TitleBack.Ease(ms / 600));
            tilt.Angle = -4 * (1 - TitleBack.Ease(ms / 500));
            if (ms >= 600) root.RenderTransform = null;
        };
    }

    static Action<double> WindowExit(Grid root)
    {
        root.IsHitTestVisible = false;
        double opacity = root.Opacity;
        double angle = 0, offset = 0;
        if (root.RenderTransform is TransformGroup { Children: [RotateTransform rotation, TranslateTransform translation] })
        {
            angle = rotation.Angle;
            offset = translation.Y;
        }
        var tilt = new RotateTransform(angle);
        var shift = new TranslateTransform(0,offset);
        var zoom = new ScaleTransform(1,1);
        root.RenderTransform = new TransformGroup { Children = { tilt,shift,zoom } };
        return ms =>
        {
            double t = ms / 180;
            zoom.ScaleX = zoom.ScaleY = 1 - .12 * t;
            shift.Y = TitleMix(offset,20,TitleSoftOut.Ease(t));
            tilt.Angle = TitleMix(angle,.6,TabFadeEase.Ease(t));
            root.Opacity = opacity * (1 - TitleSoftOut.Ease((ms - 40) / 140));
        };
    }

    async Task AnimateCloseAsync(Grid root, TitleTrack track)
    {
        // Freeze an interrupted entrance at its current pose. Cache the whole
        // page once instead of rasterizing every card at each angle and scale.
        track.Cancel();
        var draw = WindowExit(root);
        root.CacheMode ??= new BitmapCache();
        var compositor = ElementComposition.GetElementVisual(root)?.Compositor;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        limit.CancelAfter(1000); // Hidden or occluded windows can stop receiving frames.
        try
        {
            if (compositor != null)
                await compositor.RequestCompositionBatchCommitAsync().Rendered.WaitAsync(limit.Token);
            if (disposed || TopLevel.GetTopLevel(root) == null) return;
            var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            track.Run(root,true,180,ms =>
            {
                draw(ms);
                if (ms >= 180) end.TrySetResult();
            }, startOnFirstFrame: true);
            await end.Task.WaitAsync(limit.Token);
            // Send the transparent frame before native teardown or saving state.
            if (compositor != null)
                await compositor.RequestCompositionBatchCommitAsync().Rendered.WaitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            track.Cancel();
            root.Opacity = 0;
        }
        // Rendered may resume us synchronously inside the compositor. Closing
        // there would recursively render the same batch during native disposal.
        await Avalonia.Threading.Dispatcher.Yield();
    }

    void PrepareNetworkWindowMotion(Window window,Grid root) =>
        PrepareAuxiliaryWindowMotion(window,root,() => FriendsWindow == window);

    void PrepareAuxiliaryWindowMotion(Window window,Grid root,Func<bool> active)
    {
        var track = new TitleTrack();
        bool exiting = false, completed = false;
        if (S.Animations)
        {
            var enter = WindowEntrance(root);
            window.Opened += async (_,_) =>
            {
                if (exiting) return;
                track.Run(root,S.Animations,600,enter);
                // Minimized or occluded windows may stop receiving frames.
                await Task.Delay(600);
                if (!exiting && active()) enter(600);
            };
        }
        window.Closing += (_,e) =>
        {
            if (disposed || completed || e.Cancel || !window.IsVisible || window.WindowState == WindowState.Minimized ||
                e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown or
                    WindowCloseReason.OwnerWindowClosing) return;
            if (exiting) { e.Cancel = true; return; }
            if (!S.Animations) return;
            exiting = e.Cancel = true;
            _ = FinishAsync();
        };
        async Task FinishAsync()
        {
            await AnimateCloseAsync(root,track);
            if (disposed || !active()) return;
            completed = true;
            window.Close();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Raise subscribers once per request, before taking over the normal
        // close. Never hold up an OS shutdown or wait on a hidden window.
        if (finishClose) return;
        if (e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown
            or WindowCloseReason.OwnerWindowClosing || !IsVisible || WindowState == WindowState.Minimized)
        {
            base.OnClosing(e);
            return;
        }
        if (exitingWindow) { e.Cancel = true; return; }
        base.OnClosing(e);
        if (e.Cancel || openingWindow || !S.Animations || Content is not Grid root) return;
        e.Cancel = true;
        exitingWindow = true;
        _ = CompleteWindowExit(root);
    }

    async Task CompleteWindowExit(Grid root)
    {
        await AnimateCloseAsync(root,windowTrack);
        if (!disposed)
        {
            finishClose = true;
            Close();
        }
    }
}
