// Adapted from PCL-Community/PCL-CE, Apache-2.0. See NOTICE.md for changes.
// Keep CE's separate shadow and surface layers. Use native Avalonia transitions
// and the per-window frame clock instead of importing the CE application services.
using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Data;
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
    const int SwapDuration = 320;
    const int SmallSwapDuration = 220;
    static readonly FluentEaseOut SmallSwapEase = new(EasePower.ExtraStrong);
    static readonly SmoothSpringEasing ExpandHeightSpring = new(.73,24,.32);
    static readonly SmoothSpringEasing CollapseHeightSpring = new(.78,24,.32);

    sealed class MotionEasing(JimmCL.Desktop.Motion.IEasing inner) : Avalonia.Animation.Easings.Easing
    {
        public override double Ease(double progress) => inner.Ease(progress);
    }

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
    TranslateTransform? swapSlide;
    RotateTransform? rotation;
    Button? clearButton;
    TextBlock? titleText;
    Control? swapIndicator;
    Avalonia.Controls.Shapes.Path? swapChevron;
    int generation;
    bool motion = true;
    bool canExpand = true;
    bool swapAnimating;
    bool naturalAnimating;
    double? naturalTarget;

    internal Control? Child { get => surface.Child; set => surface.Child = value; }
    internal Thickness Padding { get => surface.Padding; set => surface.Padding = value; }
    internal event Action<bool>? ExpansionChanged;
    internal bool IsExpanded { get; private set; } = true;
    internal Button? ClearButton => clearButton;
    internal bool CanExpand
    {
        get => canExpand;
        set
        {
            canExpand = value;
            if (swapIndicator != null) swapIndicator.IsVisible = value;
        }
    }

    public MyCard()
    {
        ClipToBounds = false;
        Children.Add(chrome);
        Children.Add(surface);
        PointerEntered += (_,_) => AnimateShadow(true);
        PointerExited += (_,_) => AnimateShadow(false);
        SizeChanged += OnCardSizeChanged;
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
                Duration = TimeSpan.FromMilliseconds(180),
                Easing = new Avalonia.Animation.Easings.CubicEaseOut() }] : null;
        if (titleText != null)
            titleText.Transitions = motion ? [new BrushTransition { Property = TextBlock.ForegroundProperty,
                Duration = TimeSpan.FromMilliseconds(90) }] : null;
        if (swapChevron != null)
            swapChevron.Transitions = motion ? [new BrushTransition
            {
                Property = Avalonia.Controls.Shapes.Shape.StrokeProperty, Duration = TimeSpan.FromMilliseconds(90)
            }] : null;
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        generation++;
        swapAnimating = naturalAnimating = false;
        chrome.Transitions = null;
        AnimateShadow(false);
        if (swapControl != null) FinishSwap();
        base.OnDetachedFromVisualTree(e);
    }
    void AnimateShadow(bool hover)
    {
        chrome.Color = hover && this.TryFindResource("JimmCardGlow",out var color) && color is Color glow ? glow : Color.FromRgb(47,50,59);
        chrome.Opacity = hover ? DropShadowHoverOpacity : DropShadowIdleOpacity;
        if (titleText != null) titleText.Foreground = Brush.Parse(hover ? "#0B5BCB" : "#343D4A");
        if (swapChevron != null) swapChevron.Stroke = Brush.Parse(hover ? "#0B5BCB" : "#343D4A");
    }
    void OnCardSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!motion || !IsExpanded || swapAnimating || naturalAnimating) return;
        if (e.PreviousSize.Height <= 0 || e.NewSize.Height <= 0) return;
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > .5) return;
        if (naturalTarget is double target && Math.Abs(e.NewSize.Height - target) <= 1.5) return;
        double start = e.PreviousSize.Height, end = e.NewSize.Height;
        if (Math.Abs(end - start) <= 1) return;
        var clock = TopLevel.GetTopLevel(this);
        if (clock == null) return;
        naturalAnimating = true;
        int ticket = ++generation;
        bool small = Math.Abs(end - start) <= 800;
        JimmCL.Desktop.Motion.Easing curve = small ? SmallSwapEase
            : end > start ? ExpandHeightSpring : CollapseHeightSpring;
        double duration = small ? SmallSwapDuration : SwapDuration;
        surface.ClipToBounds = true;
        Height = start;
        long previous = Stopwatch.GetTimestamp();
        double ms = 0;
        clock.RequestAnimationFrame(NextFrame);
        void NextFrame(TimeSpan _)
        {
            if (generation != ticket) return;
            long now = Stopwatch.GetTimestamp();
            ms += Math.Min(40, Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now;
            double elapsed = ms / duration;
            if (elapsed >= 1)
            {
                naturalAnimating = false;
                naturalTarget = end;
                surface.ClipToBounds = false;
                Height = double.NaN;
                return;
            }
            Height = start + (end - start) * curve.Ease(elapsed);
            clock.RequestAnimationFrame(NextFrame);
        }
    }
    // Adapted from PCL-Community/PCL-CE InstallLoaderCard.axaml(.cs): the 30x30
    // header clear button with a 10px cross sits independently of the toggle at
    // right 32/top 5, while the card header owns title, detail and arrow. Adapted
    // to Port's lightweight MyCard: optional independent clear action, title
    // width for the 132px install header column, and an expansion guard.
    internal static MyCard Collapsible(string title, Control body, Control? detail = null, Action? populate = null,
        Action? clear = null, string? clearTip = null, double? titleWidth = null)
    {
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Bold,
            FontSize = 13, Margin = new Thickness(15,0,14,0), TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Brush.Parse("#343D4A") };
        if (titleWidth.HasValue) label.Width = titleWidth.Value;
        var rotation = new RotateTransform();
        var chevron = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L4,4 L8,0"),
            Stretch = Stretch.None,
            Stroke = Brush.Parse("#343D4A"),
            StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var arrow = new Border
        {
            Width = 18, Height = 18, Margin = new Thickness(0,0,12,0),
            Background = Brushes.Transparent,
            RenderTransform = rotation,
            RenderTransformOrigin = RelativePoint.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = chevron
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
        var slide = new TranslateTransform();
        body.RenderTransform = slide;
        var card = new MyCard { Child = new StackPanel { Children = { toggle,body } }, rotation = rotation,
            swapControl = body, swapSlide = slide, IsExpanded = false, populate = populate, titleText = label };
        card.swapIndicator = arrow;
        card.swapChevron = chevron;
        if (clear != null)
        {
            var glyph = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("F1 M2,0 L0,2 8,10 0,18 2,20 10,12 18,20 20,18 12,10 20,2 18,0 10,8 2,0Z"),
                Width = 10, Height = 10, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            glyph.Bind(Avalonia.Controls.Shapes.Shape.FillProperty,
                new Binding(nameof(TextBlock.Foreground)) { Source = label, Mode = BindingMode.OneWay });
            var button = new Button
            {
                Content = glyph, Width = 30, Height = 30,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 5, 32, 0), IsVisible = false,
                Background = Brush.Parse("#14000000"), CornerRadius = new CornerRadius(15),
                BorderThickness = new Thickness(0), Padding = new Thickness(0), MinHeight = 0
            };
            button.Classes.Add("flat");
            if (!string.IsNullOrEmpty(clearTip)) ToolTip.SetTip(button, clearTip);
            button.Click += (_, e) =>
            {
                e.Handled = true;
                clear();
                card.Expand(false);
            };
            card.Children.Add(button);
            card.clearButton = button;
        }
        toggle.Click += (_,_) => card.Expand(!card.IsExpanded);
        card.FinishSwap();
        return card;
    }
    Action? populate;
    internal void Expand(bool expanded)
    {
        if (swapControl == null || expanded == IsExpanded) return;
        if (expanded && !CanExpand) return;
        if (expanded)
        {
            populate?.Invoke();
            populate = null;
            if (!CanExpand) return;
        }
        IsExpanded = expanded;
        ExpansionChanged?.Invoke(expanded);
        int ticket = ++generation;
        naturalAnimating = false;
        naturalTarget = null;
        swapAnimating = true;
        rotation!.Angle = expanded ? 180 : 0;
        var clock = TopLevel.GetTopLevel(this);
        if (!motion || clock == null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            FinishSwap();
            return;
        }

        double start = Bounds.Height;
        double startOpacity = swapControl.IsVisible ? swapControl.Opacity : 0;
        double startY = swapSlide?.Y ?? 0;
        double endOpacity = expanded ? 1 : 0;
        double endY = expanded ? 0 : -6;
        if (expanded && !startOpacity.Equals(1) && start <= SwappedHeight + 1)
        {
            startOpacity = 0;
            startY = -10;
        }
        swapControl.Opacity = startOpacity;
        if (swapSlide != null) swapSlide.Y = startY;
        swapControl.IsVisible = true;
        double end = SwappedHeight;
        if (expanded)
        {
            // The outer surface can still have a valid *collapsed* measure on
            // this input tick. Measure the now-visible body itself unconstrained.
            swapControl.InvalidateMeasure();
            swapControl.Measure(new Size(Bounds.Width,double.PositiveInfinity));
            end = SwappedHeight + swapControl.DesiredSize.Height;
        }
        if (expanded && end <= SwappedHeight)
        {
            surface.InvalidateMeasure();
            surface.Measure(new Size(Bounds.Width,double.PositiveInfinity));
            end = Math.Max(end,surface.DesiredSize.Height);
        }
        if (Math.Abs(end-start) < .5) { FinishSwap(); return; }
        bool small = Math.Abs(end - start) <= 800;
        JimmCL.Desktop.Motion.Easing curve = small ? SmallSwapEase : expanded ? ExpandHeightSpring : CollapseHeightSpring;
        double duration = small ? SmallSwapDuration : SwapDuration;
        long previous = Stopwatch.GetTimestamp();
        double ms = 0;
        surface.ClipToBounds = true;
        Height = start;
        clock.RequestAnimationFrame(NextFrame);
        void NextFrame(TimeSpan _)
        {
            if (generation != ticket) return;
            long now = Stopwatch.GetTimestamp();
            ms += Math.Min(40,Stopwatch.GetElapsedTime(previous,now).TotalMilliseconds);
            previous = now;
            double elapsed = ms / duration;
            if (elapsed >= 1) { FinishSwap(); return; }
            double eased = curve.Ease(elapsed);
            double fade = SmallSwapEase.Ease(Math.Clamp(expanded ? elapsed * 1.15 : elapsed * 1.4, 0, 1));
            Height = Math.Max(SwappedHeight,start + (end-start)*eased);
            swapControl.Opacity = Math.Clamp(startOpacity + (endOpacity - startOpacity) * fade, 0, 1);
            if (swapSlide != null) swapSlide.Y = startY + (endY - startY) * eased;
            clock.RequestAnimationFrame(NextFrame);
        }
    }
    void FinishSwap()
    {
        swapAnimating = false;
        naturalAnimating = false;
        if (swapControl == null) return;
        swapControl.IsVisible = IsExpanded;
        swapControl.Opacity = 1;
        if (swapSlide != null) swapSlide.Y = 0;
        surface.ClipToBounds = false;
        Height = IsExpanded ? double.NaN : SwappedHeight;
    }
}
