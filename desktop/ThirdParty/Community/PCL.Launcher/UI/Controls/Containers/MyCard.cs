// Adapted from PCL-Community/PCL-CE, Apache-2.0. See NOTICE.md for changes.
// Keep CE's separate shadow and surface layers. Use native Avalonia transitions
// and the per-window frame clock instead of importing the CE application services.
using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Motion;
using JimmCL.Desktop.Themes;

namespace JimmCL.Desktop;

internal sealed class MyCard : Grid
{
    const double DropShadowIdleOpacity = 0.07;
    const double DropShadowHoverOpacity = 0.4;
    const int ShadowColorTime = 90;
    const double SwappedHeight = 40;
    static readonly FluentEaseOut SmallSwapEase = new(EasePower.ExtraStrong);

    // JimmCL MyCard.vb, StartHeightAnimation. CE's 320 ms spring overshoots the
    // final row of a long version list. WPF joins a linear sweep and a bounded
    // deceleration using the initial velocity at the join.
    internal readonly struct HeightTrack
    {
        readonly double start, end, join, sweep, easeTime;
        readonly Motion.Easing ease;
        public double Duration => sweep + easeTime;

        internal HeightTrack(double start, double end)
        {
            this.start = start;
            this.end = end;
            double distance = Math.Abs(end - start);
            if (distance <= 800)
            {
                sweep = 0;
                join = start;
                easeTime = 150;
                ease = SmallSwapEase;
                return;
            }

            double tail, speed;
            if (end < start)
            {
                tail = 200;
                speed = Math.Round((distance - tail) / .1);
                easeTime = 150;
            }
            else if (distance > 3000)
            {
                speed = 5000;
                tail = Math.Round(distance - speed * .3);
                easeTime = 400;
            }
            else
            {
                tail = 150;
                speed = 4000;
                easeTime = 200;
            }
            sweep = Math.Round((distance - tail) / speed * 1000);
            join = end - Math.CopySign(tail, end - start);
            ease = new FluentEaseOutWithInitial(speed, easeTime / 1000, tail);
        }

        public double At(double ms) => ms < sweep && sweep > 0
            ? start + (join - start) * Math.Max(0, ms) / sweep
            : join + (end - join) * ease.Ease((ms - sweep) / easeTime);
    }

    sealed class MotionEasing(JimmCL.Desktop.Motion.IEasing inner) : Avalonia.Animation.Easings.Easing
    {
        public override double Ease(double progress) => inner.Ease(progress);
    }

    readonly CardShadow chrome = new()
    {
        CornerRadius = new CornerRadius(5), ShadowBlur = 3, Opacity = DropShadowIdleOpacity,
        Color = Color.FromRgb(47,50,59), IsHitTestVisible = false
    };
    // As in CE's MyCard.MeasureOverride, measure the contents at their natural
    // height during a reveal. Keep that same slot for arrange too. Only the
    // visible border and its clip change every frame, not the list behind it.
    sealed class CardSurface : Border
    {
        protected override Size MeasureOverride(Size availableSize) =>
            base.MeasureOverride(ClipToBounds ? new Size(availableSize.Width, double.PositiveInfinity) : availableSize);

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (!ClipToBounds || Child == null) return base.ArrangeOverride(finalSize);
            base.ArrangeOverride(new Size(finalSize.Width, Child.DesiredSize.Height + Padding.Top + Padding.Bottom));
            return finalSize;
        }
    }

    readonly CardSurface surface = new()
    {
        CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromArgb(245,255,255,255))
    };
    MaterialSurface? material;
    MaterialOptions? materialOverride;

    internal void ApplyMaterial(MaterialOptions? options)
    {
        materialOverride = options;
        RefreshMaterial();
    }

    void RefreshMaterial()
    {
        var options = materialOverride ??
            (this.TryFindResource("JimmCommunityMaterial",out var resource) ? resource as MaterialOptions : null);
        if (options == null)
        {
            if (material == null) return;
            Children.Remove(material);
            material = null;
            surface.Background = new SolidColorBrush(Color.FromArgb(245,255,255,255));
            surface.Bind(Border.CornerRadiusProperty, new DynamicResourceExtension("JimmCardRadius"));
            chrome.IsVisible = true;
            return;
        }
        var accent = this.TryFindResource("ColorObject2",out var palette) && palette is Color color
            ? color : Color.FromRgb(11,91,203);
        if (material == null)
        {
            material = new MaterialSurface(options,accent);
            Children.Insert(1,material);
        }
        else material.Apply(options,accent);
        surface.Background = Brushes.Transparent;
        surface.CornerRadius = new CornerRadius(double.IsFinite(options.CornerRadius) ? Math.Clamp(options.CornerRadius,0,32) : 6);
        chrome.IsVisible = false;
    }
    Control? swapControl;
    RotateTransform? rotation;
    double collapsedAngle;
    Button? clearButton;
    TextBlock? titleText;
    PathIcon? swapIndicator;
    int generation;
    bool motion = true;
    bool canExpand = true;
    bool heightAnimating;
    int descendantAnimations;
    MyCard[]? ancestors;
    double restoreHeight = SwappedHeight;
    double? settledHeight;

    internal Control? Child { get => surface.Child; set => surface.Child = value; }
    internal Thickness Padding { get => surface.Padding; set => surface.Padding = value; }
    internal IDisposable? SetThemePadding(Thickness value) => surface.SetValue(Border.PaddingProperty, value, BindingPriority.Animation);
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
        chrome.Bind(Border.CornerRadiusProperty, new DynamicResourceExtension("JimmCardRadius"));
        surface.Bind(Border.CornerRadiusProperty, new DynamicResourceExtension("JimmCardRadius"));
        Children.Add(chrome);
        Children.Add(surface);
        PointerEntered += (_,_) => AnimateShadow(true);
        PointerExited += (_,_) => AnimateShadow(false);
        SizeChanged += OnCardSizeChanged;
        ResourcesChanged += (_,_) => RefreshMaterial();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        RefreshMaterial();
        motion = !this.TryFindResource("JimmMotion",out var enabled) || enabled is not false;
        AnimateShadow(false);
        var time = TimeSpan.FromMilliseconds(ShadowColorTime);
        chrome.Transitions = motion && material == null ? [
            new ColorTransition { Property = CardShadow.ColorProperty, Duration = time },
            new DoubleTransition { Property = OpacityProperty, Duration = time }
        ] : null;
        if (rotation != null)
            rotation.Transitions = motion ? [new DoubleTransition { Property = RotateTransform.AngleProperty,
                Duration = TimeSpan.FromMilliseconds(250),
                Easing = new MotionEasing(new FluentEaseOut(EasePower.ExtraStrong)) }] : null;
        if (titleText != null)
            titleText.Transitions = motion ? [new BrushTransition { Property = TextBlock.ForegroundProperty,
                Duration = TimeSpan.FromMilliseconds(90) }] : null;
        if (swapIndicator != null)
            swapIndicator.Transitions = motion ? [new BrushTransition
            {
                Property = PathIcon.ForegroundProperty, Duration = TimeSpan.FromMilliseconds(90)
            }] : null;
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        generation++;
        chrome.Transitions = null;
        if (titleText != null) titleText.Transitions = null;
        if (swapIndicator != null) swapIndicator.Transitions = null;
        if (rotation != null)
        {
            rotation.Transitions = null;
            rotation.Angle = IsExpanded ? 180 : collapsedAngle;
        }
        AnimateShadow(false);
        if (heightAnimating) FinishSwap();
        settledHeight = null;
        base.OnDetachedFromVisualTree(e);
    }
    void AnimateShadow(bool hover)
    {
        if (material == null)
        {
            var fallback = Color.FromRgb(47,50,59);
            chrome.Color = this.TryFindResource(hover ? "ColorObject4" : "ColorObject1",out var color)
                && color is Color theme ? theme : fallback;
            chrome.Opacity = hover ? DropShadowHoverOpacity : DropShadowIdleOpacity;
        }
        if (titleText == null && swapIndicator == null) return;
        var ink = this.TryFindResource(hover ? "ColorBrush2" : "ColorBrush1",out var resource)
            && resource is IBrush brush ? brush : Brush.Parse(hover ? "#0B5BCB" : "#2F323B");
        if (titleText != null) titleText.Foreground = ink;
        if (swapIndicator != null) swapIndicator.Foreground = ink;
    }
    void OnCardSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // HomeCardPanel owns the shared row height. Animating each sibling's
        // stretched height feeds it back into the next measure of the same row.
        if (Parent is HomeCardPanel board && (board.Reordering || board.ColumnCount == 2)) return;
        if (!motion || !IsExpanded || heightAnimating || descendantAnimations != 0) return;
        var settled = settledHeight;
        settledHeight = null;
        if (e.PreviousSize.Height <= 0 || e.NewSize.Height <= 0) return;
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > .5) return;
        if (settled is double target && Math.Abs(e.NewSize.Height - target) <= 1.5) return;
        double start = e.PreviousSize.Height, end = e.NewSize.Height;
        if (Math.Abs(end - start) < 1) return;
        var clock = TopLevel.GetTopLevel(this);
        if (clock == null) return;
        restoreHeight = Height;
        AnimateHeight(clock, start, end, ++generation);
    }

    void AnimateHeight(TopLevel clock, double start, double end, int ticket)
    {
        // A parent card follows the child's changing size in the same layout
        // pass. Starting its own SizeChanged animation here would fight the child.
        if (!heightAnimating)
        {
            ancestors = this.GetVisualAncestors().OfType<MyCard>().ToArray();
            foreach (var parent in ancestors) parent.descendantAnimations++;
        }
        bool measuring = double.IsNaN(end);
        var track = measuring ? default : new HeightTrack(start, end);
        heightAnimating = true;
        surface.ClipToBounds = true;
        Height = start;
        long previous = Stopwatch.GetTimestamp();
        double ms = 0;
        Action<TimeSpan> next = null!;
        next = NextFrame;
        clock.RequestAnimationFrame(next);
        void NextFrame(TimeSpan _)
        {
            if (generation != ticket) return;
            long now = Stopwatch.GetTimestamp();
            double elapsed = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds;
            previous = now;
            if (IsExpanded && swapControl != null && double.IsNaN(restoreHeight))
            {
                if (measuring && !swapControl.IsMeasureValid)
                {
                    if (!IsEffectivelyVisible) { FinishSwap(); return; }
                    clock.RequestAnimationFrame(next);
                    return;
                }
                double target = SwappedHeight + swapControl.DesiredSize.Height;
                if (measuring || swapControl.IsMeasureValid && Math.Abs(target - end) > 1.5)
                {
                    // Content can finish loading during the animation. Retarget
                    // from the last displayed frame, never flash the full list.
                    measuring = false;
                    end = target;
                    start = Bounds.Height;
                    if (Math.Abs(end-start) < .5) { FinishSwap(); return; }
                    track = new HeightTrack(start, end);
                    ms = 0;
                }
            }
            // A delayed first layout must not consume the steep leading part
            // of the WPF easing before the user sees any intermediate frame.
            ms += Math.Min(ms == 0 ? 8 : 32, elapsed);
            double value = track.At(ms);
            double scale = clock.RenderScaling;
            // Once the rendered pixel reaches its destination there is no
            // geometry change left to wake an otherwise idle compositor.
            if (ms >= track.Duration || UseLayoutRounding && Math.Round(value * scale) == Math.Round(end * scale))
            {
                settledHeight = end;
                FinishSwap();
                return;
            }
            if (!UseLayoutRounding || Math.Round(value * scale) != Math.Round(Height * scale)) Height = value;
            else InvalidateVisual();
            clock.RequestAnimationFrame(next);
        }
    }
    // Adapted from PCL-Community/PCL-CE InstallLoaderCard.axaml(.cs): the 30x30
    // header clear button with a 10px cross sits independently of the toggle at
    // right 32/top 5, while the card header owns title, detail and arrow. Adapted
    // to Port's lightweight MyCard: optional independent clear action, title
    // width for the 132px install header column, and an expansion guard.
    internal static MyCard Collapsible(string title, Control body, Control? detail = null, Action? populate = null,
        Action? clear = null, string? clearTip = null, double? titleWidth = null, bool swapLogoRight = false)
    {
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Bold,
            FontSize = 13, Margin = new Thickness(15,0,14,0), TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Brush.Parse("#343D4A") };
        // PCL English only ships a regular face. Skia's synthetic bold loses
        // the diagonal of the digit 2. Use a real bold face for version headings.
        if (title.Any(char.IsDigit)) label.Classes.Add("versionHeading");
        if (titleWidth.HasValue) label.Width = titleWidth.Value;
        var rotation = new RotateTransform(swapLogoRight ? 270 : 0);
        var arrow = new PathIcon
        {
            Data = Geometry.Parse("M2,4 l-2,2 10,10 10,-10 -2,-2 -8,8 -8,-8 z"),
            Width = 10, Height = 6, Margin = new Thickness(0,0,16,0), RenderTransform = rotation,
            RenderTransformOrigin = RelativePoint.Center, VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brush.Parse("#343D4A")
        };
        var row = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Children = { label } };
        if (detail != null)
        {
            Grid.SetColumn(detail,1);
            row.Children.Add(detail);
        }
        Grid.SetColumn(arrow,2);
        row.Children.Add(arrow);
        var toggle = new Button { Content = row, Height = SwappedHeight, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Classes = { "flat" } };
        Avalonia.Automation.AutomationProperties.SetName(toggle,title);
        var card = new MyCard { Child = new StackPanel { Children = { toggle,body } }, rotation = rotation, collapsedAngle = rotation.Angle,
            swapControl = body, IsExpanded = false, populate = populate, titleText = label };
        card.swapIndicator = arrow;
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
        if (IsExpanded != expanded) return;
        int ticket = ++generation;
        settledHeight = null;
        restoreHeight = expanded ? double.NaN : SwappedHeight;
        rotation!.Angle = expanded ? 180 : collapsedAngle;
        var clock = TopLevel.GetTopLevel(this);
        if (!motion || clock == null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            FinishSwap();
            return;
        }

        double start = Bounds.Height;
        swapControl.IsVisible = true;
        // Let the regular layout pass measure the newly visible body once.
        // A reversal can reuse the measurement from the in-flight animation.
        double end = !expanded ? SwappedHeight : swapControl.IsMeasureValid
            ? SwappedHeight + swapControl.DesiredSize.Height : double.NaN;
        if (Math.Abs(end-start) < .5) { FinishSwap(); return; }
        AnimateHeight(clock, start, end, ticket);
    }
    void FinishSwap()
    {
        heightAnimating = false;
        if (swapControl != null) swapControl.IsVisible = IsExpanded;
        surface.ClipToBounds = false;
        Height = restoreHeight;
        // Cover the final layout pass, including the switch back to Auto. A
        // detached or minimized top level may no longer deliver a render frame.
        if (ancestors is { Length: > 0 } parents)
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var parent in parents) parent.descendantAnimations--;
            }, DispatcherPriority.Loaded);
        ancestors = null;
    }
}
