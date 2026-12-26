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
    internal async Task<bool> PromptAsync(string message,string title,string confirm,(string Label,string Url)[] links,bool singleButton = false,Control? content = null)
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
            return await result.Task;
        }
        finally
        {
            OverlayHost.Children.Remove(veil);
            previous.IsEnabled = true;
        }
    }
    // FormMain.BtnExtraBack / MyScrollViewer.PerformVerticalOffsetDelta
    readonly TitleTrack scrollTrack = new();
    ScrollViewer? movingScroll;
    double scrollTarget;
    void ScrollTo(ScrollViewer viewer, double target)
    {
        double from = viewer.Offset.Y;
        movingScroll = viewer;
        scrollTarget = Math.Clamp(target,0,Math.Max(0,viewer.Extent.Height-viewer.Viewport.Height));
        scrollTrack.Run(viewer,S.Animations,300,ms =>
        {
            viewer.Offset = new Vector(viewer.Offset.X,TitleMix(from,scrollTarget,1-Math.Pow(1-ms/300,6)));
            if (ms >= 300) movingScroll = null;
        });
    }

    sealed class ExtraButton : Button
    {
        readonly TitleTrack reveal = new();
        readonly ScaleTransform scale = new();
        readonly Motion.BackEaseWithPowerOut back = new(Motion.EasePower.Weak);
        bool shown;
        public bool Shown => shown;
        public ExtraButton()
        {
            Classes.Add("flat");
            Classes.Add("extra");
            Width = 40;
            Height = 0;
            CornerRadius = new CornerRadius(20);
            Margin = new Thickness(0,10,0,0);
            IsVisible = false;
            ClipToBounds = false;
            RenderTransform = scale;
            RenderTransformOrigin = RelativePoint.Center;
        }

        public void Show(bool value,bool animate)
        {
            if (shown == value) return;
            shown = value;
            double from = IsVisible ? scale.ScaleX : 0, height = Height;
            IsVisible = true;
            IsHitTestVisible = value;
            reveal.Run(this,animate,value ? 560 : 200,ms =>
            {
                double t = Math.Clamp((ms-60)/500,0,1);
                scale.ScaleX = scale.ScaleY = value
                    ? from + (.3-from)*(1-(1-t)*(1-t)) + .7*back.Ease(t)
                    : from*(1-Math.Pow(Math.Min(1,ms/100),2));
                double y = Math.Min(1,ms/200);
                Height = value ? height+(40-height)*(1-(1-y)*(1-y)) : height*(1-y*y);
                if (!value && ms >= 200) IsVisible = false;
            });
        }
    }

    void InitializeExtras(Grid layout)
    {
        var buttons = new StackPanel { Margin = new Thickness(15), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        ExtraButton Extra(Control icon,Action action)
        {
            var btn = new ExtraButton { Content = icon, Foreground = Brushes.White };
            btn.Click += (_,_) => action();
            buttons.Children.Add(btn);
            return btn;
        }
        ScrollViewer? CurrentScroll() => page.GetVisualDescendants().OfType<ScrollViewer>()
            .FirstOrDefault(x => x.Name != "PanVersionLeft" && x.IsEffectivelyVisible && x.Viewport.Height > 220 &&
                x.Extent.Height > x.Viewport.Height && x.Bounds.Width > 240);
        var top = Extra(Glyph("BtnExtraBack",16),() =>
        {
            if (CurrentScroll() is { } viewer) ScrollTo(viewer,0);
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
                ScrollTo(scroller,(movingScroll == scroller ? scrollTarget : scroller.Offset.Y) - e.Delta.Y*(left ? 84 : 120));
                break;
            }
        }, RoutingStrategies.Tunnel);
        var tasks = Extra(Glyph("BtnExtraDownload",18),OpenTaskManager);
        tasks.Name = "BtnExtraDownload";
        taskExtraButton = tasks;
        var play = new PathIcon { Width = 14, Height = 14 };
        var music = Extra(play,playlist.TogglePlayback);
        music.PointerPressed += (_,e) =>
        {
            if (!e.GetCurrentPoint(music).Properties.IsRightButtonPressed) return;
            playlist.NextTrack();
            e.Handled = true;
        };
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
