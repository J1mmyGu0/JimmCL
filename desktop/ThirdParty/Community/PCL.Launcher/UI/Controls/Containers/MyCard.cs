// Adapted from PCL-Community/PCL-CE, Apache-2.0. See NOTICE.md for changes.
// Keep CE's separate shadow and surface layers. Use native Avalonia transitions
// and the per-window frame clock instead of importing the CE application services.
using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop.Motion;

namespace JimmCL.Desktop;

internal sealed class MyCard : Grid
{
    const double DropShadowIdleOpacity = 0.07;
    const double DropShadowHoverOpacity = 0.4;
    const int ShadowColorTime = 90;
    const double SwappedHeight = 40;
    const double MaxAnimatedHeightDelta = 1200;
    const int SwapDuration = 320;
    static readonly SmoothSpringEasing ExpandHeightSpring = new(.73,24,.32);
    static readonly SmoothSpringEasing CollapseHeightSpring = new(.78,24,.32);

    readonly CardShadow chrome = new()
    {
        CornerRadius = new CornerRadius(5), ShadowBlur = 3, Opacity = DropShadowIdleOpacity,
        Color = Color.FromRgb(47,50,59), IsHitTestVisible = false
    };
    readonly Border surface = new()
    {
        CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromArgb(245,255,255,255))
    };
    Control? swapControl;
    RotateTransform? rotation;
    int generation;
    bool motion = true;

    internal Control? Child { get => surface.Child; set => surface.Child = value; }
    internal Thickness Padding { get => surface.Padding; set => surface.Padding = value; }
    internal event Action<bool>? ExpansionChanged;
    internal bool IsExpanded { get; private set; } = true;

    public MyCard()
    {
        ClipToBounds = false;
        Children.Add(chrome);
        Children.Add(surface);
        PointerEntered += (_,_) => AnimateShadow(true);
        PointerExited += (_,_) => AnimateShadow(false);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        motion = !this.TryFindResource("JimmMotion",out var enabled) || enabled is not false;
        var time = TimeSpan.FromMilliseconds(ShadowColorTime);
        chrome.Transitions = motion ? [
            new ColorTransition { Property = CardShadow.ColorProperty, Duration = time },
            new DoubleTransition { Property = OpacityProperty, Duration = time }
        ] : null;
        if (rotation != null)
            rotation.Transitions = motion ? [new DoubleTransition { Property = RotateTransform.AngleProperty,
                Duration = TimeSpan.FromMilliseconds(200), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }] : null;
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        generation++;
        chrome.Transitions = null;
        AnimateShadow(false);
        if (swapControl != null) FinishSwap();
        base.OnDetachedFromVisualTree(e);
    }
    void AnimateShadow(bool hover)
    {
        chrome.Color = hover && this.TryFindResource("JimmCardGlow",out var color) && color is Color glow ? glow : Color.FromRgb(47,50,59);
        chrome.Opacity = hover ? DropShadowHoverOpacity : DropShadowIdleOpacity;
    }
    internal static MyCard Collapsible(string title, Control body, Control? detail = null, Action? populate = null)
    {
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Bold,
            FontSize = 13, Margin = new Thickness(15,0,14,0), TextTrimming = TextTrimming.CharacterEllipsis };
        var rotation = new RotateTransform();
        var arrow = new PathIcon
        {
            Data = Geometry.Parse("M2,4 l-2,2 10,10 10,-10 -2,-2 -8,8 -8,-8 z"),
            Width = 10, Height = 6, Margin = new Thickness(0,0,16,0), RenderTransform = rotation,
            RenderTransformOrigin = RelativePoint.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var row = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Children = { label } };
        if (detail != null)
        {
            Grid.SetColumn(detail,1);
            row.Children.Add(detail);
        }
        Grid.SetColumn(arrow,2);
        row.Children.Add(arrow);
        var toggle = new Button { Content = row, Height = SwappedHeight, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Classes = { "flat" } };
        Avalonia.Automation.AutomationProperties.SetName(toggle,title);
        var card = new MyCard { Child = new StackPanel { Children = { toggle,body } }, rotation = rotation,
            swapControl = body, IsExpanded = false, populate = populate };
        toggle.Click += (_,_) => card.Expand(!card.IsExpanded);
        card.FinishSwap();
        return card;
    }
    Action? populate;
    internal void Expand(bool expanded)
    {
        if (swapControl == null || expanded == IsExpanded) return;
        if (expanded) { populate?.Invoke(); populate = null; }
        IsExpanded = expanded;
        ExpansionChanged?.Invoke(expanded);
        int ticket = ++generation;
        rotation!.Angle = expanded ? 180 : 0;
        var clock = TopLevel.GetTopLevel(this);
        if (!motion || clock == null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            FinishSwap();
            return;
        }

        double start = Bounds.Height;
        swapControl.IsVisible = true;
        double end = SwappedHeight;
        if (expanded)
        {
            surface.Measure(new Size(Bounds.Width,double.PositiveInfinity));
            end = Math.Max(SwappedHeight,surface.DesiredSize.Height);
        }
        if (Math.Abs(end-start) is > MaxAnimatedHeightDelta or < .5) { FinishSwap(); return; }
        var curve = expanded ? ExpandHeightSpring : CollapseHeightSpring;
        long begin = Stopwatch.GetTimestamp();
        surface.ClipToBounds = true;
        Height = start;
        clock.RequestAnimationFrame(NextFrame);
        void NextFrame(TimeSpan _)
        {
            if (generation != ticket) return;
            double elapsed = Stopwatch.GetElapsedTime(begin).TotalMilliseconds / SwapDuration;
            if (elapsed >= 1) { FinishSwap(); return; }
            Height = Math.Max(SwappedHeight,start + (end-start)*curve.Ease(elapsed));
            clock.RequestAnimationFrame(NextFrame);
        }
    }
    void FinishSwap()
    {
        if (swapControl == null) return;
        swapControl.IsVisible = IsExpanded;
        surface.ClipToBounds = false;
        Height = IsExpanded ? double.NaN : SwappedHeight;
    }
}
