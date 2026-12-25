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
    internal async Task<bool> PromptAsync(string message,string title,string confirm,(string Label,string Url)[] links,bool singleButton = false)
    {
        if (disposed) return false;
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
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
    void InitializeExtras(Grid layout)
    {
        var buttons = new StackPanel { Spacing = 8, Margin = new Thickness(15), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        Button Extra(Control icon,Action action)
        {
            var btn = Bare("flat","",icon);
            btn.Width = btn.Height = 36;
            btn.Foreground = Brushes.White;
            btn.Background = Ink("#E42A49AC");
            btn.CornerRadius = new CornerRadius(18);
            btn.IsVisible = false;
            btn.Click += (_,_) => action();
            buttons.Children.Add(btn);
            return btn;
        }
        ScrollViewer? scroll = null;
        var top = Extra(Glyph("BtnExtraBack",16),() => scroll?.ScrollToHome());
        var tasks = Extra(Glyph("BtnExtraDownload",18),OpenTaskManager);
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
            if (scroll == null || !scroll.IsAttachedToVisualTree())
                scroll = page.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(x => x.IsEffectivelyVisible && x.Viewport.Height > 220);
            top.IsVisible = scroll?.Offset.Y > 350;
            music.IsVisible = playlist.HasTracks;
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
