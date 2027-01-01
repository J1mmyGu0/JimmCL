using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    (string Path,long Timestamp,long Bytes) wallpaperSource;

    bool externalWallpaper;

    // The Windows single-file host extracts into a cache. Find the real
    // launcher folder using the same isolation guard as other portable media.
    internal static string PicturesFolder(string data,string? program) =>
        program == null ? Path.Combine(data,"Pictures") : Path.Combine(program,"JimmCL","Pictures");

    static IEnumerable<FileInfo> LocalPictures(string data)
    {
        var program = LocalState.ProgramFolder(data);
        var folder = PicturesFolder(data,program);
        if (program != null)
        {
            var parent = Path.GetDirectoryName(folder)!;
            if (Directory.Exists(parent) && File.GetAttributes(parent).HasFlag(FileAttributes.ReparsePoint)) return [];
            Directory.CreateDirectory(folder);
        }
        if (!Directory.Exists(folder) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) return [];
        return new DirectoryInfo(folder).EnumerateFiles("*",new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            IgnoreInaccessible = true
        }).Where(file => file.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp"
                && file.Length is > 0 and <= 67108864)
            .OrderByDescending(file => file.LastWriteTimeUtc).ThenBy(file => file.Name,StringComparer.Ordinal).ToArray();
    }

    // Recheck when returning from the file manager, without a timer or a
    // persistent file handle. Never persist the portable path in a theme.
    internal void RefreshBackgroundFiles()
    {
        if (disposed) return;
        var previous = wallpaper;
        bool wasExternal = externalWallpaper;
        RefreshWallpaper();
        if (previous != wallpaper || wasExternal != externalWallpaper) ApplyWindowMaterial();
    }

    void RefreshWallpaper()
    {
        bool Load(FileInfo file,bool portable)
        {
            var stamp = (file.FullName,file.LastWriteTimeUtc.Ticks,file.Length);
            if (wallpaper == null || wallpaperSource != stamp)
            {
                var next = LoadDisplayImage(file.FullName,1920,1200);
                var old = wallpaper;
                wallpaper = next;
                wallpaperSource = stamp;
                old?.Dispose();
            }
            externalWallpaper = portable;
            return true;
        }

        try
        {
            foreach (var file in LocalPictures(ctx.Data))
            {
                try { if (Load(file,true)) return; }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
                    or ArgumentException or InvalidOperationException or NotSupportedException)
                {
                    // A partial file or an invalid image must not mask the next usable one.
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        try
        {
            if (S.CommunityTheme?.Layout.Backdrop != "desktop" && File.Exists(S.Background) &&
                Load(new FileInfo(S.Background),false)) return;
        }
        catch (Exception ex) { Report(ex.Message); }
        externalWallpaper = false;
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
