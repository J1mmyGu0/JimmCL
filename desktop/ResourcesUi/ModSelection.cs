using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using JimmCL.Desktop.Motion;

namespace JimmCL.Desktop.ResourcesUi;

internal enum ModAction { Enable, Disable, Update, Remove, Cancel }

// PageInstanceMod.xaml CardSelect and MyIconTextButton, shared by both mod lists.
internal sealed class ModSelection
{
    static readonly FluentEaseOut Rise = new(EasePower.Weak);
    static readonly FluentEaseInOut Bounce = new(EasePower.Weak);
    static readonly FluentEaseIn Fall = new(EasePower.Weak);
    static readonly IBrush Disabled = Brush.Parse("#CCCCCC");
    readonly TranslateTransform offset = new(0, -10);
    readonly TextBlock label = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(9), FontSize = 13
    };
    readonly StackPanel actions = new()
    {
        Orientation = Orientation.Horizontal, Margin = new Thickness(5, 28, 5, 5)
    };
    int count, generation;
    public MyCard Card { get; }

    public ModSelection()
    {
        label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("ColorBrush2"));
        Card = new MyCard
        {
            Name = "CardSelect", HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(25, 25, 25, 0),
            IsVisible = false, Opacity = 0, RenderTransform = offset,
            Child = new Grid { Children = { label, actions } }
        };
        Card.DetachedFromVisualTree += (_, _) => { generation++; Finish(); };
    }

    public Button Add(ModAction action, string title)
    {
        var (scale, path) = Logo(action);
        var button = new Button
        {
            Content = title, Classes = { "flat" }, Height = 27, CornerRadius = new CornerRadius(13.5),
            Opacity = 1,
            ContentTemplate = new FuncDataTemplate<string>((text, _) => new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new PathIcon
                    {
                        Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(12, 0, 0, 0), Data = Geometry.Parse(path),
                        RenderTransformOrigin = RelativePoint.Center, RenderTransform = new ScaleTransform(scale, scale)
                    },
                    new TextBlock
                    {
                        Text = text, VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(7, 0, 12, 1), UseLayoutRounding = false
                    }
                }
            })
        };
        AutomationProperties.SetName(button, title);
        void Refresh()
        {
            bool hover = button.IsEnabled && button.IsPointerOver;
            bool pressed = hover && button.IsPressed;
            if (button.Presenter is { } face)
            {
                var duration = TimeSpan.FromMilliseconds(pressed ? 70 : hover ? 100 : 150);
                face.Transitions = MotionEnabled ? [
                    new BrushTransition { Property = Button.BackgroundProperty, Duration = duration },
                    new BrushTransition { Property = Button.ForegroundProperty,
                        Duration = button.IsEnabled ? duration : TimeSpan.FromMilliseconds(100) }
                ] : null;
            }
            IBrush Ink(string key) => button.TryFindResource(key, out var value) && value is IBrush brush
                ? brush : Brushes.Transparent;
            button.Foreground = button.IsEnabled ? Ink(hover ? "ColorBrush3" : "ColorBrush1") : Disabled;
            button.Background = hover ? Ink(pressed ? "ColorBrush6" : "ColorBrushBg1") : Brushes.Transparent;
        }
        button.TemplateApplied += (_, _) => Refresh();
        button.AttachedToVisualTree += (_, _) => Refresh();
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property == Button.IsPointerOverProperty || e.Property == Button.IsPressedProperty ||
                e.Property == Button.IsEnabledProperty) Refresh();
        };
        actions.Children.Add(button);
        return button;
    }

    bool MotionEnabled => !Card.TryFindResource("JimmMotion", out var setting) || setting is not false;

    public void Update(int selected, string text)
    {
        int previous = count;
        count = selected;
        bool show = selected > 0;
        if (show) label.Text = text;
        // Keep the last label during dismissal. Decreasing a nonzero count never restarts the jump.
        if (show ? selected <= previous : previous == 0) return;
        Card.IsHitTestVisible = show;
        int ticket = ++generation;
        if (!MotionEnabled || TopLevel.GetTopLevel(Card) is not { } clock)
        {
            Finish();
            return;
        }
        Card.IsVisible = true;
        double y = offset.Y, opacity = Card.Opacity;
        long start = Stopwatch.GetTimestamp();
        clock.RequestAnimationFrame(Frame);
        void Frame(TimeSpan _)
        {
            if (ticket != generation) return;
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (ms >= (show ? 360 : 90) || !MotionEnabled)
            {
                Finish();
                return;
            }
            if (show)
            {
                Card.Opacity = opacity + (1 - opacity) * Math.Min(1, ms / 60);
                offset.Y = ms < 120 ? y + (-27 - y) * Rise.Ease(ms / 120)
                    : ms < 270 ? -27 + 3 * Bounce.Ease((ms - 120) / 150)
                    : -24 - Bounce.Ease((ms - 270) / 90);
            }
            else
            {
                Card.Opacity = opacity * (1 - ms / 90);
                offset.Y = y + (-10 - y) * Fall.Ease(ms / 90);
            }
            clock.RequestAnimationFrame(Frame);
        }
    }

    void Finish()
    {
        Card.IsVisible = count > 0;
        Card.Opacity = count > 0 ? 1 : 0;
        offset.Y = count > 0 ? -25 : -10;
    }

    // Original BtnSelect* LogoScale and Logo paths from PageInstanceMod.xaml.
    internal static (double Scale, string Path) Logo(ModAction action) => action switch
    {
        ModAction.Update => (1, "M640 768H384l-32-32V509H213L190 454l298-298h45l298 298L810 509h-138v226z m-224-64h192V477l32-32h93L512 223 290 445H384l32 32zM352 831h320v64h-320z"),
        ModAction.Enable => (1.05, "M512 0a512 512 0 1 0 512 512A512 512 0 0 0 512 0z m0 921.6a409.6 409.6 0 1 1 409.6-409.6 409.6 409.6 0 0 1-409.6 409.6z M716.8 339.968l-256 253.44L328.192 460.8A51.2 51.2 0 0 0 256 532.992l168.448 168.96a51.2 51.2 0 0 0 72.704 0l289.28-289.792A51.2 51.2 0 0 0 716.8 339.968z"),
        ModAction.Disable => (1, "M508 990.4c-261.6 0-474.4-212-474.4-474.4S246.4 41.6 508 41.6s474.4 212 474.4 474.4S769.6 990.4 508 990.4zM508 136.8c-209.6 0-379.2 169.6-379.2 379.2 0 209.6 169.6 379.2 379.2 379.2s379.2-169.6 379.2-379.2C887.2 306.4 717.6 136.8 508 136.8zM697.6 563.2 318.4 563.2c-26.4 0-47.2-21.6-47.2-47.2 0-26.4 21.6-47.2 47.2-47.2l379.2 0c26.4 0 47.2 21.6 47.2 47.2C744.8 542.4 724 563.2 697.6 563.2z"),
        ModAction.Remove => (0.96, "M520.192 0C408.43 0 317.44 82.87 313.563 186.734H52.736c-29.038 0-52.663 21.943-52.663 49.079s23.625 49.152 52.663 49.152h58.075v550.473c0 103.35 75.118 187.757 167.717 187.757h472.43c92.599 0 167.716-83.894 167.716-187.757V285.477h52.59c29.038 0 52.59-21.943 52.663-49.08-0.073-27.135-23.625-49.151-52.663-49.151H726.235C723.237 83.017 631.955 0 520.192 0zM404.846 177.957c3.803-50.03 50.176-89.015 107.447-89.015 57.197 0 103.57 38.985 106.788 89.015H404.92zM284.379 933.669c-33.353 0-69.997-39.351-69.997-95.525v-549.01H833.39v549.522c0 56.247-36.645 95.525-69.998 95.525H284.379v-0.512z M357.23 800.695a48.274 48.274 0 0 0 47.616-49.006V471.7a48.274 48.274 0 0 0-47.543-49.08 48.274 48.274 0 0 0-47.69 49.006V751.69c0 27.282 20.846 49.006 47.617 49.006z m166.62 0a48.274 48.274 0 0 0 47.688-49.006V471.7a48.274 48.274 0 0 0-47.689-49.08 48.274 48.274 0 0 0-47.543 49.006V751.69c0 27.282 21.431 49.006 47.543 49.006z m142.92 0a48.274 48.274 0 0 0 47.543-49.006V471.7a48.274 48.274 0 0 0-47.543-49.08 48.274 48.274 0 0 0-47.616 49.006V751.69c0 27.282 20.773 49.006 47.543 49.006z"),
        ModAction.Cancel => (0.8, "M867.648 951.296 512 595.648l-355.648 355.648c-11.52 11.52-30.272 11.52-41.856 0L72.64 909.44c-11.52-11.52-11.52-30.272 0-41.856L428.352 512 72.64 156.352c-11.52-11.52-11.52-30.272 0-41.856l41.856-41.856c11.52-11.52 30.272-11.52 41.856 0L512 428.288l355.648-355.648c11.52-11.52 30.272-11.52 41.856 0l41.856 41.856c11.52 11.52 11.52 30.272 0 41.856L595.648 512l355.648 355.648c11.52 11.52 11.52 30.272 0 41.856l-41.856 41.856C897.984 962.88 879.168 962.88 867.648 951.296L867.648 951.296z"),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}
