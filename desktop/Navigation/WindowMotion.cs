using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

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

    void PrepareWindowMotion(Grid root)
    {
        root.RenderTransformOrigin = RelativePoint.Center;
        if (!S.Animations)
        {
            Opened += (_,_) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                windowEntranceStarted.TrySetResult();
                windowReady.TrySetResult();
            },Avalonia.Threading.DispatcherPriority.Background);
            return;
        }
        openingWindow = true;
        var enter = WindowEntrance(root);
        Opened += async (_, _) =>
        {
            // Start with measured controls. Slow local storage must not eat
            // the first part of the animation, and fast starts need no delay.
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(static () => {},
                Avalonia.Threading.DispatcherPriority.Loaded);
            if (disposed) return;
            // Opacity zero skips the first draw entirely. Warm the complete tree
            // at near-transparent opacity before starting the clock, so cold font,
            // bitmap and drawing preparation cannot consume the 250 ms fade.
            var painted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RequestAnimationFrame(_ => RequestAnimationFrame(_ => painted.TrySetResult()));
            await Task.WhenAny(painted.Task,Task.Delay(500,closing.Token));
            if (disposed) return;
            bool started = false;
            windowTrack.Run(root,S.Animations,600,ms =>
            {
                if (!started)
                {
                    started = true;
                    StartupTrace.Step("entrance-start");
                    windowEntranceStarted.TrySetResult();
                }
                StartupTrace.WindowFrame();
                enter(ms);
                if (ms < 600) return;
                openingWindow = false;
                StartupTrace.FinishWindowFrames();
                windowReady.TrySetResult();
            }, startOnFirstFrame: true);
            // An occluded or minimized window may not receive animation frames.
            await Task.Delay(1500);
            if (!disposed && openingWindow && !exitingWindow)
            {
                windowTrack.Run(root,false,600,enter);
                openingWindow = false;
                StartupTrace.FinishWindowFrames();
            }
            windowReady.TrySetResult();
        };
    }

    // Both windows use the launcher's original motion curves. A stale frame
    // must never restore opacity after the user has already started closing.
    static Action<double> WindowEntrance(Grid root)
    {
        root.RenderTransformOrigin = RelativePoint.Center;
        root.Opacity = .001;
        var tilt = new RotateTransform(-4);
        var shift = new TranslateTransform(0,60);
        var pose = new TransformGroup { Children = { tilt,shift } };
        root.RenderTransform = pose;
        return ms =>
        {
            if (root.RenderTransform != pose) return;
            root.Opacity = Math.Clamp(ms / 250,.001,1);
            shift.Y = 60 * (1 - TitleBack.Ease(ms / 600));
            tilt.Angle = -4 * (1 - TitleBack.Ease(ms / 500));
            if (ms >= 600) root.RenderTransform = null;
        };
    }

    static void PlayWindowExit(Grid root,TitleTrack track)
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
        track.Run(root,true,180,ms =>
        {
            double t = ms / 180;
            zoom.ScaleX = zoom.ScaleY = 1 - .12 * t;
            shift.Y = TitleMix(offset,20,TitleSoftOut.Ease(t));
            tilt.Angle = TitleMix(angle,.6,TabFadeEase.Ease(t));
            root.Opacity = opacity * (1 - TitleSoftOut.Ease((ms - 40) / 140));
        });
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
            PlayWindowExit(root,track);
            _ = FinishAsync();
        };
        async Task FinishAsync()
        {
            await Task.Delay(230);
            if (disposed || !active()) return;
            completed = true;
            root.Opacity = 0;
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
        PlayWindowExit(root,windowTrack);
        // EndProgram leaves a short tail after the last frame. The timer also
        // completes the close if the compositor stops producing frames.
        _ = CompleteWindowExit(root);
    }

    async Task CompleteWindowExit(Grid root)
    {
        await Task.Delay(230);
        if (!disposed)
        {
            root.Opacity = 0;
            finishClose = true;
            Close();
        }
    }
}
