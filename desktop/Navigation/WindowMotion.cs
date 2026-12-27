using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // FormMain.xaml's PanBack includes the shadow. Move that visual as a unit,
    // without moving the OS window or remeasuring the current page.
    readonly TitleTrack windowTrack = new();
    bool openingWindow, exitingWindow, finishClose;

    void PrepareWindowMotion(Grid root)
    {
        root.RenderTransformOrigin = RelativePoint.Center;
        if (!S.Animations) return;
        root.Opacity = 0;
        openingWindow = true;
        var tilt = new RotateTransform(-4);
        var shift = new TranslateTransform(0, 60);
        root.RenderTransform = new TransformGroup { Children = { tilt, shift } };
        Opened += async (_, _) =>
        {
            // A fully transparent first frame can leave the compositor idle.
            // Start the fade from the UI dispatcher after the splash handoff.
            await Task.Delay(100);
            if (disposed) return;
            windowTrack.Run(root, S.Animations, 600, ms =>
            {
                if (!openingWindow) return;
                root.Opacity = Math.Clamp(ms / 250, .001, 1);
                shift.Y = 60 * (1 - TitleBack.Ease(ms / 600));
                tilt.Angle = -4 * (1 - TitleBack.Ease(ms / 500));
                if (ms >= 600) Finish();
            });
            // Minimized and occluded windows can stop receiving render ticks.
            await Task.Delay(600);
            if (!disposed && openingWindow) Finish();
            void Finish()
            {
                root.Opacity = 1;
                root.RenderTransform = null;
                openingWindow = false;
            }
        };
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
        root.IsHitTestVisible = false;
        var tilt = new RotateTransform();
        var shift = new TranslateTransform();
        var zoom = new ScaleTransform(1, 1);
        root.RenderTransform = new TransformGroup { Children = { tilt, shift, zoom } };
        windowTrack.Run(root, true, 180, ms =>
        {
            double t = ms / 180;
            zoom.ScaleX = zoom.ScaleY = 1 - .12 * t;
            shift.Y = 20 * TitleSoftOut.Ease(t);
            tilt.Angle = .6 * TabFadeEase.Ease(t);
            root.Opacity = 1 - TitleSoftOut.Ease((ms - 40) / 140);
        });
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
