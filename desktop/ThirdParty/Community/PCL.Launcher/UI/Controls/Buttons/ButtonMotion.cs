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
using JimmCL.Desktop.Navigation;

namespace JimmCL.Desktop;

internal static class ButtonMotion
{
    private static readonly ConditionalWeakTable<Button, PressState> States = new();
    private sealed class PressState
    {
        internal int Generation;
        internal int HoverGeneration;
        internal bool Hovered;
        internal bool Pressed;
        internal readonly ScaleTransform Scale = new(1,1);
        internal readonly SolidColorBrush Bg = new(RestBg);
        internal readonly SolidColorBrush Fg = new(RestFg);
    }
    static readonly Color RestBg = Color.FromArgb(0x00, 0x2F, 0x56, 0xBE);
    static readonly Color HoverBg = Color.FromArgb(0x14, 0x2F, 0x56, 0xBE);
    static readonly Color PressBg = Color.FromArgb(0x30, 0x2F, 0x56, 0xBE);
    static readonly Color RestFg = Color.Parse("#2F323B");
    static readonly Color HoverFg = Color.Parse("#2B4BAD");
    static readonly FluentEaseOut Press = new(EasePower.ExtraStrong);
    static readonly FluentEaseOut Release = new();
    static readonly FluentEaseOut Leave = new(EasePower.Strong);
    static readonly FluentEaseOut HoverEase = new(EasePower.Weak);

    static bool IsStandard(Button button) =>
        button.GetType() == typeof(Button) &&
        !button.Classes.Any(c => c is "chrome" or "side" or "flat" or "pill" or "link");

    public static void Install()
    {
        Button.IsPressedProperty.Changed.AddClassHandler<Button>((button,_) =>
        {
            Animate(button, false);
            if (!IsStandard(button)) return;
            var state = States.GetOrCreateValue(button);
            state.Pressed = button.IsPressed;
            AnimateHover(button, state);
        });
        Button.PointerEnteredEvent.AddClassHandler<Button>((button,_) =>
        {
            if (!IsStandard(button)) return;
            var state = States.GetOrCreateValue(button);
            state.Hovered = true;
            AnimateHover(button, state);
        });
        Button.PointerExitedEvent.AddClassHandler<Button>((button,_) =>
        {
            if (States.TryGetValue(button,out var state))
            {
                if (state.Scale.ScaleX != 1) Animate(button, true);
                if (IsStandard(button))
                {
                    state.Hovered = false;
                    state.Pressed = false;
                    AnimateHover(button, state);
                }
            }
        });
    }

    static Color Lerp(Color from, Color to, double t) => Color.FromArgb(
        (byte)Math.Round(from.A + (to.A - from.A) * t),
        (byte)Math.Round(from.R + (to.R - from.R) * t),
        (byte)Math.Round(from.G + (to.G - from.G) * t),
        (byte)Math.Round(from.B + (to.B - from.B) * t));

    static void AnimateHover(Button button, PressState state)
    {
        if (button.Background != state.Bg) button.Background = state.Bg;
        if (button.Foreground != state.Fg) button.Foreground = state.Fg;
        bool primary = button.Classes.Contains("primary");
        Color targetBg = state.Pressed ? PressBg : state.Hovered ? HoverBg : RestBg;
        Color targetFg = (state.Hovered || state.Pressed || primary) ? HoverFg : RestFg;
        int ticket = ++state.HoverGeneration;
        if (TopLevel.GetTopLevel(button) is not { } window ||
            (button.TryFindResource("JimmMotion", out var motion) && motion is false))
        {
            state.Bg.Color = targetBg;
            state.Fg.Color = targetFg;
            return;
        }
        Color startBg = state.Bg.Color;
        Color startFg = state.Fg.Color;
        double duration = state.Hovered ? (state.Pressed ? 108 : 192) : 180;
        double previous = MotionClock.NowMs;
        double elapsed = 0;
        MotionClock.RequestFrame(window, Step);
        void Step(TimeSpan _)
        {
            if (state.HoverGeneration != ticket || !button.IsAttachedToVisualTree()) return;
            double now = MotionClock.NowMs;
            elapsed += Math.Min(40, Math.Max(0, now - previous));
            previous = now;
            double e = HoverEase.Ease(Math.Clamp(elapsed / duration, 0, 1));
            state.Bg.Color = Lerp(startBg, targetBg, e);
            state.Fg.Color = Lerp(startFg, targetFg, e);
            if (elapsed < duration) MotionClock.RequestFrame(window, Step);
        }
    }

    static void Animate(Button button, bool leaving)
    {
        if (!IsStandard(button)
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
        double start = MotionClock.NowMs;
        MotionClock.RequestFrame(window, Update);
        void Update(TimeSpan _)
        {
            if (state.Generation != ticket) return;
            if (!button.IsAttachedToVisualTree())
            {
                state.Scale.ScaleX = state.Scale.ScaleY = 1;
                return;
            }
            double elapsed = MotionClock.ElapsedMs(start);
            // CE superposes two curves from t=0, including during the first 80ms.
            double scale = leaving ? initial + (1-initial)*Leave.Ease(elapsed/800) :
                down ? initial + (.955-initial)*Press.Ease(elapsed/80) - .01*Release.Ease(elapsed/700) :
                initial + (1-initial)*Release.Ease((elapsed-10)/300);
            state.Scale.ScaleX = state.Scale.ScaleY = scale;
            if (elapsed < (leaving ? 800 : down ? 700 : 310)) MotionClock.RequestFrame(window, Update);
        }
    }
}
