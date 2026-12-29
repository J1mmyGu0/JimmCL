using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    readonly StackPanel friendToasts = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0,0,14,14), Spacing = 5
    };

    void DismissMessagePreview(string conversation)
    {
        foreach (var host in new[] { friendToasts,floatingNotices })
            foreach (var toast in host.Children.OfType<Border>().Where(b => b.Name == "FriendToast" && b.Tag as string == conversation).ToArray())
                host.Children.Remove(toast);
    }

    async Task ShowFriendToast(string? pin,string summary,bool playing = false,string? conversation = null)
    {
        var code = pin == null ? null : Friends.Profile?.Contacts.FirstOrDefault(x => x.Code.Pin == pin)?.Code;
        if (disposed || pin != null && code == null) return;
        var host = FriendsWindow is { IsVisible:true, WindowState:not WindowState.Minimized }
            ? floatingNotices : friendToasts;
        if (host.Children.Count >= 3)
        {
            if (pin != null) return;
            host.Children.RemoveAt(0);
        }
        string line = string.Join(' ',summary.Split(['\r','\n','\t'],StringSplitOptions.RemoveEmptyEntries));
        if (line.Length > 160) line = string.Concat(line.AsSpan(0,159),"…");
        var title = D.Caption(code == null ? Friends.Profile?.Name ?? DefaultFriendName : Friends.NameOf(code),14);
        title.Foreground = PresenceBrush(true,playing ? "game" : "");
        title.FontWeight = FontWeight.SemiBold;
        var subtitle = D.Caption(line,12,true);
        subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        subtitle.TextWrapping = TextWrapping.NoWrap;
        var body = D.Line("44,*",FriendHead(code,34),Words(title,subtitle));
        var slide = new TranslateTransform(0,64);
        var card = new Border
        {
            Name = "FriendToast", Tag = conversation, Width = 266, Padding = new Thickness(10,8),
            Child = body, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
            Background = Brushes.White, BorderBrush = Ink("#C2D0F5"),
            BoxShadow = BoxShadows.Parse("0 2 10 0 #33243665"),
            RenderTransform = slide, IsHitTestVisible = false
        };
        host.Children.Add(card);
        var animation = new TitleTrack();
        animation.Run(card,S.Animations,200,ms => slide.Y = 64*(1-Math.Clamp(ms/200,0,1)));
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3),closing.Token);
            if (!host.Children.Contains(card)) return;
            animation.Run(card,S.Animations,190,ms =>
            {
                slide.Y = 64*Math.Clamp(ms/190,0,1);
                card.Opacity = 1-Math.Clamp(ms/190,0,1);
                if (ms >= 190) host.Children.Remove(card);
            });
        }
        catch (OperationCanceledException) { host.Children.Remove(card); }
    }
}
