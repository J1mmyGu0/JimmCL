using Avalonia.Media.Imaging;
using SkiaSharp;

namespace JimmCL.Desktop.Gallery;

/// <summary>Bounded, cancellable local image decoding shared by thumbnails and the viewer.</summary>
internal static class ScreenshotImages
{
    private const int MaxSide = 16384;
    private const long MaxPixels = 100_000_000;
#if SOCIAL_HEADLESS_TESTS
    private static int decodeCallsForTests;
    internal static int DecodeCallsForTests => Volatile.Read(ref decodeCallsForTests);
    internal static void ResetDecodeCallsForTests() => Interlocked.Exchange(ref decodeCallsForTests, 0);
#endif

    internal static Bitmap? Decode(string path, int maxEdge, CancellationToken ct)
    {
#if SOCIAL_HEADLESS_TESTS
        Interlocked.Increment(ref decodeCallsForTests);
#endif
        ct.ThrowIfCancellationRequested();
        // A background thumbnail read must not lock a screenshot against
        // deletion or atomic replacement while a folder is being refreshed.
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        int width, height;
        using (var codec = SKCodec.Create(new SKManagedStream(stream, false)))
        {
            if (codec is null) return null;
            if (codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp))
                return null;
            width = codec.Info.Width;
            height = codec.Info.Height;
        }
        if (width < 1 || height < 1 || width > MaxSide || height > MaxSide || (long)width * height > MaxPixels)
            return null;
        ct.ThrowIfCancellationRequested();
        stream.Position = 0;
        int edge = Math.Max(1, maxEdge);
        Bitmap bitmap = Math.Max(width, height) <= edge ? new Bitmap(stream)
            : width >= height ? Bitmap.DecodeToWidth(stream, edge) : Bitmap.DecodeToHeight(stream, edge);
        if (!ct.IsCancellationRequested) return bitmap;
        bitmap.Dispose();
        ct.ThrowIfCancellationRequested();
        return null;
    }
}
