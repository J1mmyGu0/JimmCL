using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop.Motion;
using JimmCL.Desktop.Themes;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // JimmCL .NET Framework: Controls/MyMsg/{MyMsgText,MyMsgInput,MyMsgSelect}
    // and Pages/PageLaunch/MyMsgLogin share the same PanMain and PanMsg motion.
    static SelectableTextBlock DialogCaption(string text) => new()
    {
        // Skia rounds the last advance up and places the baseline one DIP lower
        // than WPF Display. Compensate inside the original 18-DIP line box.
        Text = text, Padding = new Thickness(1,0,0,2), FontSize = 15, LineHeight = 18,
        Foreground = Ink("#5C5C5C"), TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.None, VerticalAlignment = VerticalAlignment.Top
    };

    Control DialogText(string message, (string Label,string Url)[] links)
    {
        var caption = DialogCaption(message);
        if (links.Length == 0) return caption;

        // One blank line before the links, then one line per link. Keep them
        // keyboard accessible and keep the caption selectable independently.
        var body = new StackPanel { Children = { caption } };
        foreach (var (label,url) in links)
        {
            var link = new Button
            {
                Content = label, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(1,body.Children.Count == 1 ? 16 : 0,1,0),
                ContentTemplate = new FuncDataTemplate<string>((text,_) => new TextBlock
                {
                    Text = text, TextDecorations = TextDecorations.Underline,
                    LineHeight = 18, TextWrapping = TextWrapping.Wrap
                })
            };
            link.Classes.AddRange(["link","dialogLink"]);
            ToolTip.SetTip(link,url);
            link.Click += (_,_) => ctx.Open(url);
            body.Children.Add(link);
        }
        body.Margin = new Thickness(0,0,0,2);
        return body;
    }

    static Button DialogButton(string text, bool highlight = false, bool warning = false)
    {
        var button = new Button
        {
            Content = text, Height = 31, Padding = new Thickness(12,0,12,2),
            Margin = new Thickness(12,0,0,0), VerticalAlignment = VerticalAlignment.Center
        };
        button.Classes.Add("dialogAction");
        button.Classes.Set("highlight",highlight);
        button.Classes.Set("warning",warning);
        return button;
    }

    sealed class ClassicDialog : Grid
    {
        readonly Border dimmer;
        readonly Border card;
        readonly TitleTrack track = new();
        readonly RotateTransform rotate = new();
        readonly TranslateTransform slide = new();
        readonly MainWindow owner;
        readonly Control? previousFocus;
        readonly bool animate;

        public ClassicDialog(MainWindow owner,string title,Control content,bool warning,params Button[] buttons)
        {
            this.owner = owner;
            previousFocus = owner.FocusManager?.GetFocusedElement() as Control;
            animate = owner.S.Animations;
            Background = Brushes.Transparent;
            // Clicking off the editor keeps Enter and Escape inside the dialog.
            Focusable = content is TextBox;
            IsTabStop = false;
            KeyboardNavigation.SetTabNavigation(this,KeyboardNavigationMode.Cycle);

            var accent = warning ? Ink("#FF4C4C") : (IBrush)Application.Current!.Resources["ColorBrush2"]!;
            var heading = new TextBlock
            {
                Text = title, FontSize = 23, LineHeight = 26, Foreground = accent,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None,
                Margin = new Thickness(7,-1,70,9), UseLayoutRounding = false,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            };
            var rule = new Border { Height = 2, Background = accent };
            var rows = new Grid
            {
                RowDefinitions = new("Auto,2,13,*,Auto"), Margin = new Thickness(22,22,22,23),
                VerticalAlignment = VerticalAlignment.Top
            };
            Cell(rows,heading,0);
            Cell(rows,rule,1);
            if (content is TextBox input)
            {
                input.MinWidth = 450;
                input.Margin = new Thickness(7,0,7,12);
                Cell(rows,input,3);
            }
            else
            {
                var viewer = new ScrollViewer
                {
                    Content = content, Margin = new Thickness(0,0,0,17), Padding = new Thickness(7,0,15,0),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalAlignment = VerticalAlignment.Top
                };
                viewer.AddHandler(PointerWheelChangedEvent,(_,e) =>
                {
                    if (e.Delta.Y == 0 || viewer.Extent.Height <= viewer.Viewport.Height) return;
                    owner.ScrollBy(viewer,-84 * e.Delta.Y);
                    e.Handled = true;
                },RoutingStrategies.Tunnel);
                Cell(rows,viewer,3);
            }
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(150,0,8,0)
            };
            foreach (var button in buttons) actions.Children.Add(button);
            Cell(rows,actions,4);

            dimmer = new Border { Background = Ink(warning ? "#8C500000" : "#5A000000") };
            var shadow = NavigationColor("ColorObject1",Color.Parse("#2F323B"));
            // Clip only the contents so the frame's outer shadow remains visible.
            var viewport = new Border { ClipToBounds = true, Child = rows };
            card = new Border
            {
                Name = "PanBorder", MinWidth = 400, Margin = new Thickness(25),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = Ink("#FBFBFB"),
                BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 2, OffsetY = 2, Blur = 22,
                    Color = Color.FromArgb(204,shadow.R,shadow.G,shadow.B) }),
                RenderTransformOrigin = new RelativePoint(0,.5,RelativeUnit.Relative),
                RenderTransform = new TransformGroup { Children = { rotate,slide } },
                Child = viewport
            };
            void RefreshCorners()
            {
                // MyCard uses the theme material first, then the window's layout radius.
                // Keep the original classic dialog shape for an unstyled window.
                var radius = new CornerRadius(7);
                if (owner.TryFindResource("JimmCommunityMaterial",out var resource) && resource is MaterialOptions material)
                    radius = new CornerRadius(double.IsFinite(material.CornerRadius) ? Math.Clamp(material.CornerRadius,0,32) : 6);
                else if (owner.RoundedLayout && owner.TryFindResource("JimmCardRadius",out var value) && value is CornerRadius corners)
                    radius = corners;
                card.CornerRadius = viewport.CornerRadius = radius;
            }
            card.ResourcesChanged += (_,_) => RefreshCorners();
            RefreshCorners();
            TextOptions.SetTextHintingMode(card,TextHintingMode.Strong);
            card.PointerPressed += (_,e) =>
            {
                if (e.GetPosition(rule).Y <= 2) LauncherChrome.DragTitleBar(owner,e);
            };
            Children.Add(dimmer);
            Children.Add(card);
        }

        public bool IsTop => owner.OverlayHost.Children.LastOrDefault() == this;

        public void Show(Control focus)
        {
            var layers = owner.OverlayHost.Children;
            layers[^1].IsEnabled = false;
            layers.Add(this);
            track.Run(this,animate,360,ms =>
            {
                dimmer.Opacity = Math.Min(1,ms / 200);
                card.Opacity = Math.Clamp((ms-60) / 120,0,1);
                double t = Math.Max(0,(ms-60) / 300);
                slide.Y = 40 * (1-TitleBack.Ease(t));
                rotate.Angle = -4 * (1-TitleSoftOut.Ease(t));
            });
            focus.Focus();
        }

        public async Task ExitAsync()
        {
            if (!animate || owner.disposed || !IsTop) return;
            card.IsHitTestVisible = false;
            double shade = dimmer.Opacity, opacity = card.Opacity, y = slide.Y, angle = rotate.Angle;
            var turn = new FluentEaseIn(EasePower.Weak);
            track.Run(this,true,230,ms =>
            {
                double t = Math.Min(1,ms / 150);
                slide.Y = TitleMix(y,20,TabSlideEase.Ease(t));
                rotate.Angle = TitleMix(angle,6,turn.Ease(t));
                card.Opacity = TitleMix(opacity,0,(ms-20)/80);
                dimmer.Opacity = shade * (1-TitleSoftOut.Ease(Math.Max(0,(ms-30)/200)));
            });
            await Task.Delay(230);
        }

        public void Remove()
        {
            bool top = IsTop;
            var layers = owner.OverlayHost.Children;
            if (!layers.Remove(this) || !top) return;
            layers[^1].IsEnabled = true;
            if (!owner.disposed && previousFocus?.IsEffectivelyEnabled == true &&
                TopLevel.GetTopLevel(previousFocus) == owner) previousFocus.Focus();
        }
    }

    readonly SemaphoreSlim promptQueue = new(1,1);

    internal async Task<bool> PromptAsync(string message,string title,string confirm,(string Label,string Url)[] links,
        bool singleButton = false,Control? content = null,bool warning = false)
    {
        if (disposed) return false;
        try { await promptQueue.WaitAsync(closing.Token); }
        catch (OperationCanceledException) { return false; }
        ClassicDialog? dialog = null;
        try
        {
            if (disposed) return false;
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var yes = DialogButton(confirm,!singleButton && !warning,warning);
            yes.Click += (_,_) => result.TrySetResult(true);
            var no = DialogButton(T("取消","Cancel","取消"));
            no.Click += (_,_) => result.TrySetResult(false);
            if (content is StackPanel choices)
            {
                var options = choices.Children.OfType<RadioButton>().ToArray();
                if (options.Length > 0)
                {
                    yes.IsEnabled = options.Any(option => option.IsChecked == true);
                    foreach (var option in options)
                    {
                        option.MinHeight = 24;
                        option.IsCheckedChanged += (_,_) => yes.IsEnabled = options.Any(o => o.IsChecked == true);
                    }
                }
            }
            dialog = new ClassicDialog(this,title,content ?? DialogText(message,links),warning,
                singleButton ? [yes] : [yes,no]);
            dialog.AddHandler(KeyDownEvent,(_,e) =>
            {
                if (e.Key == Key.Escape) { result.TrySetResult(false); e.Handled = true; }
                else if (e.Key == Key.Enter && e.Source is not Button && yes.IsEnabled)
                { result.TrySetResult(true); e.Handled = true; }
            },RoutingStrategies.Tunnel);
            using var registration = closing.Token.Register(() => result.TrySetResult(false));
            dialog.Show(content is TextBox ? content : yes.IsEnabled ? yes : no);
            bool confirmed = await result.Task;
            await dialog.ExitAsync();
            return confirmed && !disposed;
        }
        finally
        {
            dialog?.Remove();
            promptQueue.Release();
        }
    }
}
