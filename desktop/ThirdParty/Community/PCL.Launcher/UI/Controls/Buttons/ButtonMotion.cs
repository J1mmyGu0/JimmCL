// Adapted from the press/release motion in PCL-CE MyButton.axaml.cs,
// Apache-2.0. Keep Button's native input, accessibility and command handling.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop.Motion;

namespace JimmCL.Desktop;

internal static class ButtonMotion
{
    private static readonly ConditionalWeakTable<Button, PressState> States = new();
    private sealed class PressState
    {
        internal int Generation;
        internal readonly ScaleTransform Scale = new(1,1);
    }
    static readonly FluentEaseOut Press = new(EasePower.ExtraStrong);
    static readonly FluentEaseOut Release = new();
    static readonly FluentEaseOut Leave = new(EasePower.Strong);
    public static void Install()
    {
        Button.IsPressedProperty.Changed.AddClassHandler<Button>((button,_) => Animate(button, false));
        Button.PointerExitedEvent.AddClassHandler<Button>((button,_) =>
        {
            if (States.TryGetValue(button,out var state) && state.Scale.ScaleX != 1) Animate(button, true);
        });
    }
    static void Animate(Button button, bool leaving)
    {
        if (button.Classes.Any(c => c is "chrome" or "side" or "flat" or "pill" or "link")
            || TopLevel.GetTopLevel(button) is not { } window
            || button.Presenter is not ContentPresenter face) return;
        var state = States.GetOrCreateValue(button);
        int ticket = ++state.Generation;
        if (face.RenderTransform != null && face.RenderTransform != state.Scale) return;
        face.RenderTransform = state.Scale;
        bool down = !leaving && button.IsPressed;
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
            // CE superposes two curves from t=0, including during the first 80ms.
            double scale = leaving ? initial + (1-initial)*Leave.Ease(elapsed/800) :
                down ? initial + (.955-initial)*Press.Ease(elapsed/80) - .01*Release.Ease(elapsed/700) :
                initial + (1-initial)*Release.Ease((elapsed-10)/300);
            state.Scale.ScaleX = state.Scale.ScaleY = scale;
            if (elapsed < (leaving ? 800 : down ? 700 : 310)) window.RequestAnimationFrame(Update);
        }
    }
}
