using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    (string Path,long Timestamp,long Bytes) wallpaperSource;

    void RefreshWallpaper()
    {
        try
        {
            if (S.CommunityTheme?.Layout.Backdrop != "desktop" && File.Exists(S.Background))
            {
                var file = new FileInfo(S.Background);
                var stamp = (file.FullName,file.LastWriteTimeUtc.Ticks,file.Length);
                if (wallpaper != null && wallpaperSource == stamp) return;
                // Keep enough detail for high DPI. Never overwrite or shrink the source.
                var next = LoadDisplayImage(file.FullName,1920,1200);
                var old = wallpaper;
                wallpaper = next;
                wallpaperSource = stamp;
                old?.Dispose();
                return;
            }
        }
        catch (Exception ex) { Report(ex.Message); }
        wallpaper?.Dispose();
        wallpaper = null;
        wallpaperSource = default;
    }

    internal static Bitmap LoadDisplayImage(string path,int maxWidth,int maxHeight)
    {
        using var stream = File.OpenRead(path);
        // Read the header before decoding. For JPEG this lets the codec use its
        // scaled IDCT and write straight into the final bitmap without the 4K buffer.
        using var codec = SKCodec.Create(new SKManagedStream(stream,false));
        if (codec == null) throw new InvalidDataException(Path.GetFileName(path));
        int width = codec.Info.Width, height = codec.Info.Height;
        double ratio = Math.Min((double)maxWidth / width,(double)maxHeight / height);
        if (ratio >= 1) return new Bitmap(path);
        if (codec.EncodedOrigin == SKEncodedOrigin.TopLeft && codec.EncodedFormat == SKEncodedImageFormat.Jpeg)
        {
            var size = codec.GetScaledDimensions((float)ratio);
            if (size.Width < width && size.Width > 0 && size.Height > 0 &&
                size.Width <= maxWidth * 1.25 && size.Height <= maxHeight * 1.25)
            {
                var result = new WriteableBitmap(new PixelSize(size.Width,size.Height),new Vector(96,96),
                    PixelFormat.Bgra8888,AlphaFormat.Premul);
                bool decoded = false;
                try
                {
                    using var target = result.Lock();
                    var info = new SKImageInfo(size.Width,size.Height,SKColorType.Bgra8888,SKAlphaType.Opaque);
                    decoded = codec.GetPixels(info,target.Address,target.RowBytes,SKCodecOptions.Default) == SKCodecResult.Success;
                }
                finally { if (!decoded) result.Dispose(); }
                if (decoded) return result;
            }
        }
        using var input = File.OpenRead(path);
        return Bitmap.DecodeToWidth(input,Math.Max(1,(int)Math.Round(width*ratio)));
    }
}
