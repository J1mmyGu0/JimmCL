using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Page transitions often finish before the pixels arrive. Animate only
    // the decoded image, without moving its label, hit area or scroll extent.
    internal sealed class ImageEntrance
    {
        readonly TitleTrack track = new();
        bool seen;

        internal void Show(Image image, Bitmap bitmap, double distance, bool replay = false)
        {
            image.Source = bitmap;
            image.IsVisible = true;
            bool first = !seen;
            seen = true;
            if ((!first && !replay) || TopLevel.GetTopLevel(image) is not MainWindow { TabMotion: true }) return;
            const int duration = 260;
            var shift = new TranslateTransform();
            image.RenderTransform = shift;
            track.Run(image, true, duration, ms =>
            {
                shift.X = distance * (1 - EaseOutCubic(ms / duration));
                image.Opacity = Math.Min(1, ms / 175);
                if (ms >= duration) image.RenderTransform = null;
            }, startOnFirstFrame: true);
        }

        // Releasing an offscreen bitmap does not reset its first-visit state.
        internal void Clear(Image image, IImage? placeholder = null)
        {
            track.Cancel();
            var bitmap = image.Source as Bitmap;
            image.IsVisible = placeholder != null;
            image.Source = placeholder;
            image.RenderTransform = null;
            image.Opacity = 1;
            bitmap?.Dispose();
        }
    }
}
