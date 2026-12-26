using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Animation;

namespace JimmCL.Desktop;

// Shared by the original game and Horizon, as in PageDownloadInstall.
internal sealed class InstallTransition
{
    private readonly Grid host;
    private int stageGeneration;
    private Control? activeOutgoing;
    private Control? activeIncoming;
    private Action? settleActive;
    private Action? cancelActive;

    internal InstallTransition(Grid host)
    {
        this.host = host;
        host.DetachedFromVisualTree += (_,_) =>
        {
            // A cached install page can reattach before the next frame.
            settleActive?.Invoke();
            ++stageGeneration;
        };
    }

    internal void Reset()
    {
        ++stageGeneration;
        var cancel = cancelActive;
        settleActive = cancelActive = null;
        activeOutgoing = activeIncoming = null;
        cancel?.Invoke();
    }

    // CE PageDownloadInstall stage transition with the original JimmCL
    // SelectPageSwitch distances, 10/100 ms offsets and 70/90/160 ms tracks.
    internal void Switch(Control outgoing,Control incoming,bool back,bool keepOutgoing = false)
    {
        if (outgoing == incoming || (outgoing == activeOutgoing && incoming == activeIncoming)) return;
        int generation = ++stageGeneration;
        int direction = back ? -1 : 1;
        // A different selection while going back reuses only the list. Capture
        // its current frame before removing the previous detail.
        bool reuseOut = outgoing == activeOutgoing || outgoing == activeIncoming;
        bool reuseIn = incoming == activeIncoming || incoming == activeOutgoing;
        double outOpacity = reuseOut ? outgoing.Opacity : 1;
        double outX = reuseOut && outgoing.RenderTransform is TranslateTransform previousOut ? previousOut.X : 0;
        double inOpacity = reuseIn ? incoming.Opacity : 0;
        double inX = reuseIn && incoming.RenderTransform is TranslateTransform previousIn ? previousIn.X : 50 * direction;
        if (!reuseOut || !reuseIn)
        {
            if (activeIncoming != null &&
                (ReferenceEquals(activeIncoming, outgoing) || ReferenceEquals(activeIncoming, incoming)))
                settleActive?.Invoke();
            else
                cancelActive?.Invoke();
        }
        settleActive = cancelActive = null;
        activeOutgoing = activeIncoming = null;
        var from = new TranslateTransform(outX,0);
        var to = new TranslateTransform(inX,0);
        incoming.IsVisible = outgoing.IsVisible = true;
        incoming.IsHitTestVisible = outgoing.IsHitTestVisible = false;
        incoming.RenderTransform = to;
        outgoing.RenderTransform = from;
        incoming.Opacity = inOpacity;
        outgoing.Opacity = outOpacity;
        var clock = TopLevel.GetTopLevel(host);
        long previous = System.Diagnostics.Stopwatch.GetTimestamp();
        double elapsed = 0;
        var ease = new Motion.FluentEaseOut(Motion.EasePower.ExtraStrong);

        void Frame(TimeSpan stamp)
        {
            if (generation != stageGeneration) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            // Don't lose the whole switch to a slow first layout pass.
            elapsed += Math.Min(40,System.Diagnostics.Stopwatch.GetElapsedTime(previous,now).TotalMilliseconds);
            previous = now;
            if (elapsed >= 260 || TopLevel.GetTopLevel(host) != clock) { Finish(); return; }
            outgoing.Opacity = outOpacity * (1 - Math.Clamp((elapsed - 10)/70,0,1));
            from.X = outX + (-direction * 50 - outX) * Math.Clamp((elapsed - 10)/90,0,1);
            if (!back && elapsed >= 100) outgoing.IsVisible = false;
            incoming.Opacity = inOpacity + (1 - inOpacity) * Math.Clamp((elapsed - 100)/70,0,1);
            to.X = inX * (1-ease.Ease((elapsed-100)/160));
            clock!.RequestAnimationFrame(Frame);
        }
        void Finish()
        {
            outgoing.IsVisible = false;
            if (back && !keepOutgoing) host.Children.Remove(outgoing);
            outgoing.RenderTransform = incoming.RenderTransform = null;
            outgoing.Opacity = incoming.Opacity = 1;
            incoming.IsVisible = true;
            incoming.IsHitTestVisible = true;
            if (generation == stageGeneration)
            {
                activeOutgoing = activeIncoming = null;
                settleActive = cancelActive = null;
            }
        }
        void Cancel()
        {
            var keep = back ? incoming : outgoing;
            var drop = back ? outgoing : incoming;
            drop.IsVisible = false;
            drop.IsHitTestVisible = false;
            drop.Opacity = 1;
            drop.RenderTransform = null;
            if (host.Children.Contains(drop)) host.Children.Remove(drop);
            keep.IsVisible = true;
            keep.IsHitTestVisible = true;
            keep.Opacity = 1;
            keep.RenderTransform = null;
        }
        activeOutgoing = outgoing;
        activeIncoming = incoming;
        settleActive = Finish;
        cancelActive = Cancel;
        if (clock != null && Application.Current?.Resources["JimmMotion"] is not false) clock.RequestAnimationFrame(Frame);
        else Finish();
    }

    internal static Button DownloadButton(string downloadLabel, string? iconData = null)
    {
        var downloadIcon = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(iconData ?? "M955 610h-59c-15 0-29 13-29 29v196c0 15-13 29-29 29h-649c-15 0-29-13-29-29v-196c0-15-13-29-29-29h-59c-15 0-29 13-29 29V905c0 43 35 78 78 78h787c43 0 78-35 78-78V640c0-15-13-29-29-29zM492 740c11 11 29 11 41 0l265-265c11-11 11-29 0-41l-41-41c-11-11-29-11-41 0l-110 110c-11 11-33 3-33-13V68C571 53 555 39 541 39h-59c-15 0-29 13-29 29v417c0 17-21 25-33 13l-110-110c-11-11-29-11-41 0L226 433c-11 11-11 29 0 41L492 740z"),
            Width = 18, Height = 18, Margin = new Thickness(2,0,0,0), Stretch = Stretch.Uniform, Fill = Brushes.White,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        var downloadText = new TextBlock
        {
            Text = downloadLabel, FontSize = 16, Foreground = Brushes.White,
            Margin = new Thickness(12, 0, 0, 0.8), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        var downloadContent = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Children = { downloadIcon, downloadText }
        };
        var download = new Button
        {
            Content = downloadContent, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom, Height = 42, Padding = new Thickness(20, 0),
            CornerRadius = new CornerRadius(20.8), BorderThickness = new Thickness(0),
            Foreground = Brushes.White,
            Background = (IBrush)Application.Current!.Resources["JimmBlue"]!,
            Margin = new Thickness(20,30,20,20)
        };
        Avalonia.Automation.AutomationProperties.SetName(download, downloadLabel);
        download.Classes.Add("install");
        var scale = new ScaleTransform();
        download.RenderTransform = scale;
        download.RenderTransformOrigin = RelativePoint.Center;
        int generation = 0;
        var back = new Motion.BackEaseWithPowerOut();
        var fluent = new Motion.FluentEaseOut(Motion.EasePower.Middle);
        var strong = new Motion.FluentEaseOut(Motion.EasePower.Strong);
        void Animate(bool appear, bool pressed)
        {
            int session = ++generation;
            if (Application.Current?.Resources["JimmMotion"] is false || TopLevel.GetTopLevel(download) is not { } top)
            {
                download.Opacity = scale.ScaleX = scale.ScaleY = 1;
                return;
            }
            // WPF MyExtraTextButton: scale the floating surface separately from its 10 DIP top inset.
            double initial = appear ? 0 : scale.ScaleX;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            void Frame(TimeSpan stamp)
            {
                if (session != generation || TopLevel.GetTopLevel(download) != top) return;
                double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                double t = Math.Max(0, ms - 50);
                double value = appear ? .15 * back.Ease(t/400) + .85 * fluent.Ease(t/160)
                    : pressed ? initial + (.85-initial)*strong.Ease(ms/800) - .05*fluent.Ease(ms/60)
                    : initial + (1-initial)*back.Ease(ms/300);
                download.Opacity = appear ? Math.Clamp(t/80,0,1) : 1;
                scale.ScaleX = scale.ScaleY = value;
                if (ms < (appear ? 450 : pressed ? 800 : 300)) top.RequestAnimationFrame(Frame);
            }
            Frame(default);
        }
        download.AttachedToVisualTree += (_,_) => Animate(true,false);
        download.PropertyChanged += (_,e) =>
        {
            if (e.Property == Button.IsPressedProperty) Animate(false,download.IsPressed);
        };
        return download;
    }

    internal static void SetDownloadLabel(Button button, string label)
    {
        ((TextBlock)((StackPanel)button.Content!).Children[1]).Text = label;
        Avalonia.Automation.AutomationProperties.SetName(button, label);
    }
}
