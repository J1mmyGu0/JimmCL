// Adapted from the press/release motion in PCL-CE MyButton.axaml.cs,
// Apache-2.0. Keep Button's native input, accessibility and command handling.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace JimmCL.Desktop;

internal static class ButtonMotion
{
    private static readonly ConditionalWeakTable<Button, PressState> States = new();
    private sealed class PressState
    {
        internal int Generation;
        internal readonly ScaleTransform Scale = new(1,1);
    }
    public static void Install()
    {
        Button.IsPressedProperty.Changed.AddClassHandler<Button>((button,_) =>
        {
            if (button.Classes.Any(c => c is "chrome" or "side" or "flat" or "pill" or "link")
                || TopLevel.GetTopLevel(button) is not { } window
                || button.Presenter is not ContentPresenter face) return;
            var state = States.GetOrCreateValue(button);
            int ticket = ++state.Generation;
            if (face.RenderTransform != null && face.RenderTransform != state.Scale) return;
            face.RenderTransform = state.Scale;
            bool down = button.IsPressed;
            if (button.TryFindResource("JimmMotion",out var motion) && motion is false)
            {
                state.Scale.ScaleX = state.Scale.ScaleY = down ? .955 : 1;
                return;
            }
            double initial = state.Scale.ScaleX;
            long start = Stopwatch.GetTimestamp();
            window.RequestAnimationFrame(Update);
            void Update(TimeSpan _)
            {
                if (state.Generation != ticket) return;
                if (!button.IsAttachedToVisualTree())
                {
                    state.Scale.ScaleX = state.Scale.ScaleY = 1;
                    return;
                }
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                double scale = !down ? 1 + (initial - 1)*Decay(elapsed-10,300) :
                    elapsed < 80 ? .955 + (initial-.955)*Decay(elapsed,80) : .945 + .01*Decay(elapsed-80,700);
                state.Scale.ScaleX = state.Scale.ScaleY = scale;
                if (elapsed < (down ? 780 : 310)) window.RequestAnimationFrame(Update);
            }
        });
    }
    private static double Decay(double elapsed,double duration) => Math.Pow(1 - Math.Clamp(elapsed/duration,0,1),3);
}
