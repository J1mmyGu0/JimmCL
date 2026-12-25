using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace JimmCL.Desktop.Navigation;

// Same four layers and timing as upstream/Plain Craft Launcher 2/Controls/TitleSnow.vb.
internal sealed class TitleSnow : Control
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(1000d / 30) };
    readonly Stopwatch clock = new();
    readonly List<(DrawingGroup Drawing, double Fall, double Drift, double Sway)> layers = [];
    readonly bool enabled;
    Window? window;

    public TitleSnow(bool enabled)
    {
        this.enabled = enabled;
        IsHitTestVisible = false;
        ClipToBounds = true;
        var rng = new Random(42);
        AddLayer(128,.55,48,15.9,2.5,3.8);
        AddLayer(94,.72,68,10.2,-3.5,2.7);
        AddLayer(64,.92,88,7.4,4,3.2);
        AddLayer(32,1.2,115,5.3,5.5,2.3);

        void AddLayer(int count, double radius, byte alpha, double fall, double drift, double sway)
        {
            var drawing = new DrawingGroup();
            using var dc = drawing.Open();
            var brush = new SolidColorBrush(Color.FromArgb(alpha,255,255,255));
            for (int i = 0; i < count; i++)
            {
                double r = radius * (.75 + rng.NextDouble() * .5);
                var center = new Point(r + rng.NextDouble() * (896 - 2*r), r + rng.NextDouble() * (96 - 2*r));
                dc.DrawEllipse(brush,null,center,r,r);
            }
            layers.Add((drawing,fall,drift,sway));
        }
        timer.Tick += (_,_) => InvalidateVisual();
        AttachedToVisualTree += (_,_) =>
        {
            window = TopLevel.GetTopLevel(this) as Window;
            if (window != null) window.PropertyChanged += StateChanged;
            Refresh();
        };
        DetachedFromVisualTree += (_,_) =>
        {
            if (window != null) window.PropertyChanged -= StateChanged;
            window = null;
            Refresh();
        };
    }
    void StateChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == IsVisibleProperty) Refresh();
    }
    void Refresh()
    {
        if (enabled && window is { IsVisible:true } && window.WindowState != WindowState.Minimized)
        { clock.Start(); timer.Start(); }
        else { timer.Stop(); clock.Stop(); }
    }
    public override void Render(DrawingContext context)
    {
        double t = clock.Elapsed.TotalSeconds;
        foreach (var (drawing,fall,drift,sway) in layers)
        {
            double x = Math.Sin(t * Math.PI / sway) * drift;
            double y = (t / fall % 1) * 96;
            for (double left = x > 0 ? x - 896 : x; left < Bounds.Width; left += 896)
                for (double top = y - 96; top < Bounds.Height; top += 96)
                {
                    using var translation = context.PushTransform(Matrix.CreateTranslation(left,top));
                    drawing.Draw(context);
                }
        }
    }
}
