using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Motion;

namespace JimmCL.Desktop;

internal enum HintKind { Blue, Green, Red }

public sealed partial class MainWindow
{
    // FormMain.PanHint and ModMain.HintTick. Only the left edge is rounded.
    // Each message has its own lifetime, independent of the task status line.
    readonly StackPanel hints = new()
    {
        Name = "PanHint", HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0,0,0,20),
        ClipToBounds = true, IsHitTestVisible = false
    };
    HintKind statusKind;

    static string HintText(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"[\r\n]+", " ");

    void RemoveHint(string text)
    {
        foreach (var item in hints.Children.OfType<HintStrip>().Where(h => h.Message == HintText(text)).ToArray())
            hints.Children.Remove(item);
    }

    void ClearHints() => hints.Children.Clear();

    // A pack transfer owns one transient hint while the normal status line
    // belongs to the task manager. Remove it before Run shows the outcome.
    internal void ShowPackHint(string message) => EnqueueHint(message, HintKind.Blue);
    internal void ClearPackHint(string message) => RemoveHint(message);

    void ShowHint()
    {
        if (disposed || isLaunching || operation != null || string.IsNullOrWhiteSpace(status.Text)) return;
        EnqueueHint(status.Text, statusKind);
    }

    void EnqueueHint(string text, HintKind kind)
    {
        if (disposed || hints.Children.Count >= 20) return;
        string message = HintText(text);
        if (hints.Children.OfType<HintStrip>().FirstOrDefault(h => !h.Hiding && h.Message == message) is { } previous)
        {
            previous.Show(kind, S.Animations, repeat: true);
            return;
        }
        var strip = new HintStrip(message);
        hints.Children.Add(strip);
        strip.Show(kind, S.Animations);
    }

    sealed class HintStrip : Border
    {
        int lifetime;
        readonly TitleTrack motion = new();
        readonly TranslateTransform offset = new();
        readonly GradientStop start = new(Colors.Transparent,0);
        readonly GradientStop end = new(Colors.Transparent,1);
        readonly FluentEaseOut ease = new();
        bool entering, animate;
        public bool Hiding { get; private set; }
        public string Message { get; }

        public HintStrip(string message)
        {
            Message = message;
            HorizontalAlignment = HorizontalAlignment.Right;
            Margin = new Thickness(20,0,0,0);
            CornerRadius = new CornerRadius(6,0,0,6);
            RenderTransform = offset;
            Background = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(0,1,RelativeUnit.Relative),
                GradientStops = [start,end]
            };
            Child = new TextBlock
            {
                Text = message, FontSize = 13, Margin = new Thickness(12,5),
                Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1, VerticalAlignment = VerticalAlignment.Center
            };
            DetachedFromVisualTree += (_,_) => ++lifetime;
        }

        public void Show(HintKind kind,bool animations,bool repeat = false)
        {
            if (entering) return;
            // Only the initial WPF "Hint Show" blocks reuse. Further repeats
            // restart the tint and timeout even during the 250 ms flash.
            entering = !repeat;
            animate = animations;
            bool expand = !repeat && Parent is Panel host && host.Children.Count > 1;
            (Color a,Color b) = kind switch
            {
                HintKind.Green => (Color.FromArgb(215,33,177,33), Color.FromArgb(215,29,160,29)),
                HintKind.Red => (Color.FromArgb(215,255,53,11), Color.FromArgb(215,255,43,0)),
                _ => (Color.FromArgb(215,37,155,252), Color.FromArgb(215,10,142,252))
            };
            _ = Expire(++lifetime);
            double duration = repeat ? 250 : 350;
            motion.Run(this, animate, duration, ms =>
            {
                double blend = .3 + .7*Math.Clamp((ms-(repeat ? 0 : 100))/250,0,1);
                byte Tint(byte channel) => (byte)Math.Round(255+(channel-255)*blend);
                Color Mix(Color c) => Color.FromArgb(Tint(c.A),Tint(c.R),Tint(c.G),Tint(c.B));
                start.Color = Mix(a);
                end.Color = Mix(b);
                offset.X = repeat ? 0 : 50*(1-ease.Ease(ms/260));
                Opacity = repeat ? 1 : Math.Min(1,ms/100);
                Height = expand ? 26*ease.Ease(ms/150) : 26;
                if (ms >= duration) entering = false;
            });
        }

        async Task Expire(int generation)
        {
            await Task.Delay(800 + Math.Clamp(Message.Length,5,23)*180).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation == lifetime && Parent is Panel) HideStrip();
            });
        }

        void HideStrip()
        {
            Hiding = true;
            motion.Run(this, animate, 300, ms =>
            {
                offset.X = 50*Math.Pow(Math.Min(1,ms/200),3);
                Opacity = Math.Max(0,1-ms/150);
                Height = 26*(1-ease.Ease((ms-200)/100));
                if (ms >= 300 && Parent is Panel host) host.Children.Remove(this);
            });
        }
    }
}
