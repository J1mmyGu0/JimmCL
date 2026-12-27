// Adapted from PCL-CE UI/Controls/Feedback/MyLoading.cs (Apache-2.0, see NOTICE.md)
// and JimmCL Controls/MyLoading.xaml.vb. Use the window clock for both the
// swing and the interruptible error transition instead of CE runtime services.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Path = Avalonia.Controls.Shapes.Path;

namespace JimmCL.Desktop;

internal sealed class MyLoading : Grid
{
    private const string PickaxeData =
        "M 963.6 858.2 410.816 305.504 C 508.116 213.304 609.204 196.8 711.104 128.6 " +
        "837.11367 49.573762 879.34045 50.334062 751.5 49.5 611.3 52 471.8 96.2 353.3 182.4 " +
        "309.8 155.7 252.1 161.2 214.5 198.9 176.9 236.6 171.3 294.2 198 337.7 " +
        "111.8 456.3 67.6 595.8 65.1 735.9 63.315254 883.82034 65.077966 837.29308 144.2 695.488 " +
        "212.4 593.588 228.888 492.4 321.088 395.2 L 873.9 948 c 0.60001 0.59999 1.6 0.6 2.2 0 " +
        "l 87.5 -87.5 c 0.6 -0.7 0.6 -1.6 0 -2.3 z";
    private const string ArrowData = "M0,0L2,0L1,4";
    private const string CrossData = "F1 M2,0 L0,2 8,10 0,18 2,20 10,12 18,20 20,18 12,10 20,2 18,0 10,8 2,0Z";
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#FF4C4C"));

    private readonly RotateTransform pickaxeRotation = new() { Angle = 55, CenterX = 30, CenterY = 30 };
    private readonly TranslateTransform leftShift = new();
    private readonly TranslateTransform rightShift = new();
    private readonly Path pickaxe;
    private readonly Path left;
    private readonly Path right;
    private readonly Path cross;
    private readonly Rectangle line;
    private readonly TextBlock label;
    private IBrush foreground = new SolidColorBrush(Color.Parse("#1370F3"));
    private TopLevel? clock;
    private long started;
    private bool looping;
    private bool running = true;
    private bool error;
    private bool showProgress;
    private double progress;
    private string text = "加载中";
    private string textError = "加载失败";

    public MyLoading()
    {
        MinWidth = 50;
        MinHeight = 50;
        Background = new SolidColorBrush(Color.Parse("#01EAF2FE"));
        RowDefinitions = new RowDefinitions("*,Auto,Auto,*");

        pickaxe = new Path
        {
            Stretch = Stretch.Uniform, Height = 35, Margin = new Thickness(10, 6, 0, 0),
            StrokeThickness = 2, Data = Geometry.Parse(PickaxeData), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, RenderTransform = pickaxeRotation,
            RenderTransformOrigin = RelativePoint.TopLeft, Name = "PathPickaxe"
        };
        left = MakeArrow(-45, new Thickness(7, 41, 0, 0), leftShift);
        right = MakeArrow(45, new Thickness(14, 41, 0, 0), rightShift);
        cross = new Path
        {
            Name = "PathError", Opacity = 0, Stretch = Stretch.Uniform, Width = 17, Height = 17, Data = Geometry.Parse(CrossData),
            Margin = new Thickness(4, 23, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransformOrigin = new RelativePoint(.5, .5, RelativeUnit.Relative),
            RenderTransform = new ScaleTransform(.6, .6)
        };
        line = new Rectangle
        {
            Width = 25, Height = 2, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        label = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top, FontSize = 16, Margin = new Thickness(0, 10, 0, 0),
            Text = text
        };
        SetRow(label, 2);
        var icon = new Grid
        {
            Width = 60, Height = 47, UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top
        };
        icon.Children.Add(pickaxe);
        icon.Children.Add(left);
        icon.Children.Add(right);
        icon.Children.Add(cross);
        icon.Children.Add(line);
        SetRow(icon, 1);
        Children.Add(icon);
        Children.Add(label);
        ApplyForeground();
        AttachedToVisualTree += (_, _) => EnsureLoop();
        Loaded += (_, _) => EnsureLoop();
        DetachedFromVisualTree += (_, _) =>
        {
            ++cycleId;
            ++errorId;
            looping = false;
            clock = null;
            ResetSwing();
            EndErrorTransition();
        };
    }

    internal static MyLoading Inline(string message, Action? retry = null)
    {
        var loader = new MyLoading
        {
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(10, 14),
            Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!,
            Text = message.TrimEnd('…', '.'), Running = retry == null
        };
        if (retry != null)
        {
            loader.TextError = message;
            loader.IsError = true;
            loader.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            loader.PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) retry();
            };
        }
        return loader;
    }

    internal MyCard CreateCard()
    {
        Margin = new Thickness(20,20,20,17);
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!;
        return new MyCard
        {
            Child = this, Padding = new Thickness(0), Margin = new Thickness(40,0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private int cycleId, errorId;
    private bool MotionEnabled => HasAnimation && this.IsAttachedToVisualTree() &&
        (!this.TryFindResource("JimmMotion", out var motion) || motion is not false);

    private void ResetSwing()
    {
        pickaxeRotation.Angle = 55;
        left.Opacity = right.Opacity = 0;
    }

    private static Path MakeArrow(double angle, Thickness margin, TranslateTransform shift) => new()
    {
        Opacity = 0, Stretch = Stretch.Uniform, Width = 3, Height = 5, Data = Geometry.Parse(ArrowData),
        Margin = margin, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        RenderTransformOrigin = new RelativePoint(.5, .5, RelativeUnit.Relative),
        RenderTransform = new TransformGroup { Children = { new RotateTransform(angle), shift } }
    };

    internal bool HasAnimation { get; set; } = true;
    internal bool ShowProgress
    {
        get => showProgress;
        set { if (showProgress == value) return; showProgress = value; RefreshText(); }
    }
    internal double Progress
    {
        get => progress;
        set { progress = Math.Clamp(value, 0, 1); RefreshText(); }
    }
    internal string Text
    {
        get => text;
        set { text = value ?? ""; RefreshText(); }
    }
    internal string TextError
    {
        get => textError;
        set { textError = value ?? ""; RefreshText(); }
    }
    internal IBrush Foreground
    {
        get => foreground;
        set { foreground = value; ApplyForeground(); }
    }
    internal bool Running
    {
        get => running;
        set
        {
            if (running == value) return;
            running = value;
            if (value) EnsureLoop();
        }
    }
    internal bool IsError
    {
        get => error;
        set
        {
            if (error == value) return;
            error = value;
            RefreshText();
            AnimateError();
            if (!value) EnsureLoop();
        }
    }

    private void EndErrorTransition()
    {
        cross.Opacity = error ? 1 : 0;
        var transform = (ScaleTransform)cross.RenderTransform!;
        transform.ScaleX = transform.ScaleY = error ? 1 : .5;
        ApplyForeground();
    }

    private void AnimateError()
    {
        int id = ++errorId;
        if (!MotionEnabled || TopLevel.GetTopLevel(this) is not { } top ||
            pickaxe.Stroke is not ISolidColorBrush source ||
            (error ? ErrorBrush : foreground) is not ISolidColorBrush target)
        {
            EndErrorTransition();
            return;
        }
        // Wait for the downward stroke to finish before showing the cross.
        double delay = !error ? 0 : looping && Stopwatch.GetElapsedTime(started).TotalMilliseconds % 1500 < 600 ? 700 : 300;
        var scale = (ScaleTransform)cross.RenderTransform!;
        double opacity = cross.Opacity, size = scale.ScaleX;
        var ease = new Motion.BackEaseWithPowerOut();
        var from = source.Color;
        var to = target.Color;
        var tween = new SolidColorBrush(from);
        ApplyForeground(tween);
        var start = Stopwatch.GetTimestamp();
        void Step(TimeSpan _)
        {
            if (id != errorId) return;
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (ms >= (error ? delay+400 : 300) || !MotionEnabled) { EndErrorTransition(); return; }
            double t = Math.Min(1,ms/300);
            byte Blend(byte a, byte b) => (byte)Math.Round(a+(b-a)*t);
            tween.Color = Color.FromArgb(Blend(from.A,to.A),Blend(from.R,to.R),Blend(from.G,to.G),Blend(from.B,to.B));
            double phase = Math.Max(0,ms-delay);
            cross.Opacity = opacity + ((error ? 1 : 0)-opacity)*Math.Min(1,phase/100);
            scale.ScaleX = scale.ScaleY = size + ((error ? 1 : .5)-size)*
                (error ? ease.Ease(phase/400) : Math.Min(1,phase/200));
            top.RequestAnimationFrame(Step);
        }
        top.RequestAnimationFrame(Step);
    }

    private void RefreshText()
    {
        string result = error ? textError : showProgress ? $"{text} - {Math.Floor(progress * 100)}%" : text;
        if (label.Text != result) label.Text = result;
        label.IsVisible = result.Length > 0;
    }

    private void ApplyForeground(IBrush? current = null)
    {
        IBrush brush = current ?? (error ? ErrorBrush : foreground);
        pickaxe.Stroke = brush;
        line.Fill = brush;
        left.Fill = brush;
        right.Fill = brush;
        cross.Fill = brush;
        label.Foreground = brush;
    }

    private void EnsureLoop()
    {
        if (looping || !running || error || !HasAnimation || !this.IsAttachedToVisualTree() ||
            TopLevel.GetTopLevel(this) is not { } top) return;
        if (this.TryFindResource("JimmMotion", out var motion) && motion is false) return;
        clock = top;
        looping = true;
        started = Stopwatch.GetTimestamp();
        int id = ++cycleId;
        void Frame(TimeSpan _)
        {
            if (id != cycleId) return;
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            // The current strike completes on failure. A retry starts the next loop.
            if (!MotionEnabled || TopLevel.GetTopLevel(this) != clock ||
                (error ? elapsed >= 1500 : !running))
            {
                looping = false;
                ResetSwing();
                return;
            }
            DrawSwing(elapsed);
            // The first 250 ms are motionless. Keep scheduling renders during this
            // interval even if no other control is invalidating the window.
            InvalidateVisual();
            if (elapsed >= 1500) started = Stopwatch.GetTimestamp();
            top.RequestAnimationFrame(Frame);
        }
        top.RequestAnimationFrame(Frame);
    }

    private void DrawSwing(double elapsed)
    {
        double cycle = elapsed % 1500;
        if (cycle < 250) pickaxeRotation.Angle = 55;
        else if (cycle < 600) pickaxeRotation.Angle = 55 - 75 * EaseInBack((cycle - 250) / 350);
        else
        {
            // After-group barrier semantics: +50 OutFluent and +25 OutElastic
            // start concurrently at 600 ms and both finish at 1500 ms.
            double t = (cycle - 600) / 900;
            pickaxeRotation.Angle = -20 + 50 * OutFluent(t) + 25 * OutElastic(t);
        }

        bool showSpark = cycle is >= 600 and < 750;
        double sparkMove = Math.Clamp((cycle - 600) / 180, 0, 1);
        double sparkEase = OutFluent(sparkMove);
        double sparkOpacity = cycle < 650 ? 1 : 1 - Math.Clamp((cycle - 650) / 100, 0, 1);
        left.Opacity = right.Opacity = showSpark ? sparkOpacity : 0;
        leftShift.X = rightShift.X = 0;
        leftShift.Y = rightShift.Y = 0;
        if (showSpark)
        {
            leftShift.X = -5 * sparkEase;
            rightShift.X = 5 * sparkEase;
            leftShift.Y = rightShift.Y = -6 * sparkEase;
        }

    }

    private static double OutFluent(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);
    private static double EaseInBack(double t)
    {
        double p = Math.Clamp(t, 0, 1);
        return p * p * Math.Cos(1.5 * Math.PI * (1 - p));
    }
    private static double OutElastic(double t)
    {
        double p = Math.Clamp(t, 0, 1);
        double q = 1 - p;
        return 1 - Math.Pow(q, 1.25) * Math.Cos(2.5 * Math.PI * Math.Pow(p, 1.5));
    }
}
