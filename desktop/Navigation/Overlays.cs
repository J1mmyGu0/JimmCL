using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    readonly Grid OverlayHost = new();
    Action? refreshExtraLabels;
    internal async Task<bool> PromptAsync(string message,string title,string confirm,(string Label,string Url)[] links,bool singleButton = false,Control? content = null,bool animate = false)
    {
        if (disposed) return false;
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(content ?? new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        var sources = new WrapPanel { ItemSpacing = 10, LineSpacing = 8 };
        foreach (var link in links)
        {
            var button = Click(link.Label,() => ctx.Open(link.Url));
            button.Classes.Add("link");
            sources.Children.Add(button);
        }
        if (links.Length > 0) body.Children.Add(sources);
        var yes = Click(confirm,() => result.TrySetResult(true));
        yes.Classes.Add("primary");
        var no = Click(T("取消","Cancel","取消"),() => result.TrySetResult(false));
        yes.Height = no.Height = 35;
        yes.MinWidth = no.MinWidth = 88;
        var actions = singleButton ? Line(10,yes) : Line(10,yes,no);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var heading = Text(title);
        heading.FontSize = 20;
        heading.Foreground = Blue;
        var rows = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 15 };
        rows.Children.Add(heading);
        Cell(rows,new Border { Background = Blue, Height = 1, Opacity = .5 },1);
        Cell(rows,new ScrollViewer { Content = body, MaxHeight = 320 },2);
        Cell(rows,actions,3);
        var dialog = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(6),
            BoxShadow = BoxShadows.Parse("0 4 18 0 #42263655"), Padding = new Thickness(24),
            Margin = new Thickness(28), MaxWidth = message.Length > 350 ? 580 : 490,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = rows };
        var veil = new Border { Background = Ink("#710E192E"), Child = dialog };
        var previous = OverlayHost.Children[^1];
        previous.IsEnabled = false;
        OverlayHost.Children.Add(veil);
        veil.AddHandler(KeyDownEvent,(_,e) =>
        {
            if (e.Key == Key.Escape) { result.TrySetResult(false); e.Handled = true; }
        },RoutingStrategies.Tunnel);
        using var registration = closing.Token.Register(() => result.TrySetResult(false));
        try
        {
            (singleButton ? yes : no).Focus();
            if (!animate || !S.Animations) return await result.Task;

            var track = new TitleTrack();
            var slide = new TranslateTransform();
            dialog.RenderTransform = slide;
            track.Run(veil,true,240,ms =>
            {
                veil.Opacity = Math.Min(1,ms / 150);
                slide.Y = 18 * (1 - TitleBack.Ease(ms / 240));
            });
            bool confirmed = await result.Task;
            if (disposed) return false;

            dialog.IsEnabled = false;
            double opacity = veil.Opacity, offset = slide.Y;
            track.Run(veil,true,140,ms =>
            {
                veil.Opacity = opacity * (1 - ms / 140);
                slide.Y = TitleMix(offset,12,TitleSoftOut.Ease(ms / 140));
            });
            await Task.Delay(140);
            return confirmed;
        }
        finally
        {
            OverlayHost.Children.Remove(veil);
            previous.IsEnabled = true;
        }
    }
    // FormMain.BtnExtraBack / MyScrollViewer.PerformVerticalOffsetDelta
    readonly ConditionalWeakTable<ScrollViewer, ScrollMotion> scrollMotions = new();
    void ScrollBy(ScrollViewer viewer,double delta,bool absolute = false) =>
        scrollMotions.GetValue(viewer,static v => new ScrollMotion(v)).Perform(delta,absolute,S.Animations);

    // Each wheel impulse keeps its own WPF sixth-power easing. Accumulate the
    // unapplied distance and write Offset only once per viewer per render frame.
    sealed class ScrollMotion
    {
        readonly ScrollViewer viewer;
        readonly List<(double Delta,long Start)> active = new();
        double target, last;
        bool scheduled;
        public ScrollMotion(ScrollViewer viewer)
        {
            this.viewer = viewer;
            viewer.DetachedFromVisualTree += (_,_) => active.Clear();
        }

        double Limit => Math.Max(0,viewer.Extent.Height-viewer.Viewport.Height);
        public void Perform(double distance,bool absolute,bool animate)
        {
            double from = viewer.Offset.Y;
            if (absolute || !animate || Math.Abs(from-last) > 1 ||
                active.Count > 0 && Math.Sign(active[^1].Delta) != Math.Sign(distance))
                active.Clear();
            double origin = active.Count == 0 ? from : target;
            target = Math.Clamp(absolute ? distance : origin + distance,0,Limit);
            last = from;
            if (!animate || TopLevel.GetTopLevel(viewer) is not { } window)
            {
                active.Clear();
                viewer.Offset = new Vector(viewer.Offset.X,target);
                return;
            }
            if (target == origin) return;
            active.Add((target-origin,Stopwatch.GetTimestamp()));
            if (scheduled) return;
            scheduled = true;
            window.RequestAnimationFrame(Frame);
        }

        void Frame(TimeSpan _)
        {
            scheduled = false;
            if (active.Count == 0) return;
            if (TopLevel.GetTopLevel(viewer) is not { } window || Math.Abs(viewer.Offset.Y-last) > 1)
            {
                active.Clear(); // Detached, thumb dragged or scrolled by the application.
                return;
            }
            long now = Stopwatch.GetTimestamp();
            double y = target;
            int expired = 0;
            foreach (var impulse in active)
            {
                double remaining = 1 - Stopwatch.GetElapsedTime(impulse.Start,now).TotalMilliseconds/300;
                if (remaining <= 0) { expired++; continue; }
                double cube = remaining*remaining*remaining;
                y -= impulse.Delta*cube*cube;
            }
            if (expired > 0) active.RemoveRange(0,expired);
            viewer.Offset = new Vector(viewer.Offset.X,Math.Clamp(y,0,Limit));
            last = viewer.Offset.Y;
            if (active.Count == 0) return;
            scheduled = true;
            window.RequestAnimationFrame(Frame);
        }
    }

    // FormMain.MyExtraButton and PCL-CE MyExtraButton.axaml: move the face
    // independently of the hit target and clip the fill from the bottom up.
    sealed class ExtraButton : Button
    {
        // Avalonia's Button selectors match StyleKey, not derived CLR types.
        protected override Type StyleKeyOverride => typeof(Button);
        readonly TitleTrack reveal = new(), press = new(), ripple = new();
        readonly ScaleTransform scale = new(0,0), push = new(), wave = new();
        readonly RectangleGeometry fill = new();
        readonly Border progress = new() { Name = "PanProgress", CornerRadius = new(20),
            Background = Ink("#2FFFFFFF"), IsVisible = false };
        readonly Border pulse = new() { Name = "Ribble", CornerRadius = new(20), IsVisible = false, IsHitTestVisible = false };
        static readonly Motion.FluentEaseOut PressEase = new(Motion.EasePower.Strong);
        static readonly Motion.FluentEaseIn HideEase = new(Motion.EasePower.Weak);
        static readonly Motion.FluentEaseInOut WaveEase = new(Motion.EasePower.Strong, .3);
        bool shown, rightHeld;
        bool Animate => !this.TryFindResource("JimmMotion",out var motion) || motion is not false;
        public bool Shown => shown;
        public ExtraButton(Control icon, Action? rightClick)
        {
            Classes.Add("flat");
            Classes.Add("extra");
            ToolTip.SetPlacement(this, PlacementMode.Left);
            ToolTip.SetHorizontalOffset(this, -8);
            ToolTip.SetVerticalOffset(this, 16);
            Width = 40;
            Height = 0;
            Background = Brushes.Transparent;
            CornerRadius = new CornerRadius(20);
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Stretch;
            IsVisible = false;
            ClipToBounds = false;
            RenderTransform = scale;
            RenderTransformOrigin = RelativePoint.Center;
            progress.Clip = fill;
            pulse.RenderTransform = wave;
            pulse.RenderTransformOrigin = RelativePoint.Center;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            Content = new Grid
            {
                Name = "PanScale", Margin = new(0,10,0,0), Background = Brushes.Transparent,
                RenderTransform = push, RenderTransformOrigin = RelativePoint.Center,
                Children = { pulse, new Border { Name = "PanColor", CornerRadius = new(20) }, progress, icon }
            };
            PropertyChanged += (_,e) =>
            {
                if (e.Property == IsPressedProperty && !rightHeld) Push(IsPressed);
            };
            PointerExited += (_,_) =>
            {
                rightHeld = false;
                Push(false, true);
            };
            if (rightClick == null) return;
            PointerPressed += (_,e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed || IsPressed) return;
                rightHeld = true;
                e.Pointer.Capture(this);
                Push(true);
                e.Handled = true;
            };
            PointerReleased += (_,e) =>
            {
                if (!rightHeld || e.InitialPressMouseButton != MouseButton.Right) return;
                rightHeld = false;
                e.Pointer.Capture(null);
                Push(false);
                if (IsPointerOver) rightClick();
                e.Handled = true;
            };
            PointerCaptureLost += (_,_) =>
            {
                if (!rightHeld) return;
                rightHeld = false;
                Push(false, true);
            };
        }

        void Push(bool down, bool leave = false)
        {
            double from = push.ScaleX;
            press.Run(this, Animate, down ? 800 : leave ? 500 : 300, ms =>
            {
                push.ScaleX = push.ScaleY = down
                    ? from + (.85-from)*PressEase.Ease(ms/800) - .05*TabSlideEase.Ease(ms/60)
                    : from + (1-from)*(leave ? TabSlideEase.Ease(ms/500) : TitleForward.Ease(ms/300));
            });
        }

        public void SetProgress(double? fraction)
        {
            double value = fraction is double n && double.IsFinite(n) ? Math.Clamp(n,0,1) : 0;
            progress.IsVisible = value >= .0001;
            fill.Rect = new Rect(0,40*(1-value),40,40*value);
        }

        public void Ribble()
        {
            if (!shown || !Animate) return;
            pulse.IsVisible = true;
            ripple.Run(this,true,1000,ms =>
            {
                wave.ScaleX = wave.ScaleY = 1 + 13*WaveEase.Ease(ms/1000);
                pulse.Opacity = .5*(1-ms/1000);
                if (ms >= 1000) pulse.IsVisible = false;
            });
        }

        public void Show(bool value,bool animate)
        {
            if (shown == value) return;
            shown = value;
            double from = IsVisible ? scale.ScaleX : 0, height = Height;
            IsVisible = true;
            IsHitTestVisible = value;
            if (!value) pulse.IsVisible = false;
            reveal.Run(this,animate,value ? 560 : 500,ms =>
            {
                double t = Math.Clamp((ms-60)/500,0,1);
                scale.ScaleX = scale.ScaleY = value
                    ? from + (.3-from)*TitleSoftOut.Ease(t) + .7*TitleBack.Ease(t)
                    : from*(1-HideEase.Ease(ms/100));
                Height = value ? height+(50-height)*TitleSoftOut.Ease(ms/200)
                    : height*(1-TabSlideEase.Ease((ms-100)/400));
                if (!value && ms >= 500) IsVisible = false;
            });
        }
    }

    void InitializeExtras(Grid layout)
    {
        var buttons = new StackPanel { Margin = new Thickness(15), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        ExtraButton Extra(Control icon,Action action,Action? rightClick = null)
        {
            var btn = new ExtraButton(icon,rightClick);
            btn.Click += (_,_) => action();
            buttons.Children.Add(btn);
            return btn;
        }
        ScrollViewer? knownScroll = null;
        // The transcript follows new messages at the bottom. A floating
        // back-to-top button here would cover the message composer.
        static bool Usable(ScrollViewer x) => x.Name is not ("PanVersionLeft" or "FriendTranscript") && x.IsEffectivelyVisible &&
            x.Viewport.Height > 220 && x.Extent.Height > x.Viewport.Height && x.Bounds.Width > 240;
        ScrollViewer? CurrentScroll()
        {
            if (page.Content is not { } content) return knownScroll = null;
            if (content is ScrollViewer own && Usable(own)) return knownScroll = own;
            if (knownScroll is { } known && Usable(known) && content.IsVisualAncestorOf(known)) return known;
            return knownScroll = content.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(Usable);
        }
        var top = Extra(Glyph("BtnExtraBack",16),() =>
        {
            if (CurrentScroll() is { } viewer) ScrollBy(viewer,0,absolute:true);
        });
        top.Name = "BtnExtraBack";
        void RefreshTop()
        {
            bool visible = CurrentScroll() is { } viewer && viewer.Offset.Y > Bounds.Height + (top.Shown ? 0 : 700);
            top.Show(visible,S.Animations);
        }
        page.AddHandler(ScrollViewer.ScrollChangedEvent, (_,_) => RefreshTop(), RoutingStrategies.Bubble);
        page.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.Handled || e.Delta.Y == 0 || e.Delta.X != 0 || e.KeyModifiers != KeyModifiers.None ||
                e.Source is not Visual source) return;
            // Let the native input controls, popups and nested lists handle their own wheel.
            foreach (var child in source.GetSelfAndVisualAncestors())
            {
                if (child is ComboBoxItem or ComboBox { IsDropDownOpen:true } or TextBox { AcceptsReturn:true }) return;
                if (child is not ScrollViewer scroller || scroller.Extent.Height <= scroller.Viewport.Height) continue;
                bool left = scroller.Name == "PanVersionLeft";
                if (!left && scroller != CurrentScroll()) return;
                e.Handled = true;
                ScrollBy(scroller,-e.Delta.Y*(left ? 84 : 120));
                break;
            }
        }, RoutingStrategies.Tunnel);
        var tasks = Extra(Glyph("BtnExtraDownload",17.6),OpenTaskManager);
        tasks.Name = "BtnExtraDownload";
        taskExtraButton = tasks;
        var play = new PathIcon { Width = 14, Height = 14 };
        var music = Extra(play,playlist.TogglePlayback,playlist.NextTrack);
        music.Name = "BtnExtraMusic";
        var pauseShape = Geometry.Parse("M1,0 H6 V16 H1Z M10,0 H15 V16 H10Z");
        var playShape = Geometry.Parse("M1,0 L15,8 L1,16 Z");
        Cell(layout,buttons,1);
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        refresh.Tick += (_,_) =>
        {
            if (disposed || WindowState == WindowState.Minimized || !IsVisible) return;
            RefreshTop();
            music.Show(playlist.HasTracks,S.Animations);
            play.Data = playlist.IsPlaying ? pauseShape : playShape;
            RefreshTasks();
        };
        void SetLabels()
        {
            ToolTip.SetTip(top,T("返回顶部","Back to top","返回頂部"));
            ToolTip.SetTip(tasks,T("任务管理","Tasks","工作管理"));
            ToolTip.SetTip(music,T("播放或暂停，右键下一首","Play or pause. Right-click for next track.","播放或暫停，右鍵下一首"));
        }
        refreshExtraLabels = SetLabels;
        Opened += (_,_) => { SetLabels(); refresh.Start(); };
        Closed += (_,_) => refresh.Stop();
    }
}
