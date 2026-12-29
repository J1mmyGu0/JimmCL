using System.IO.Compression;
using SkiaSharp;

namespace JimmCL.Desktop.ResourcesUi;

internal sealed partial class LocalMod
{
    // Only realized rows read images. Keep a small thumbnail with the scan
    // result, never a stream, the original texture or a global bitmap cache.
    internal string? ArchivePath { get; init; }
    static readonly SemaphoreSlim IconReaders = new(2);
    byte[]? thumbnail;

    internal async Task<byte[]?> ReadIconAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ArchivePath == null || IconEntries.Length == 0) return null;
        if (Volatile.Read(ref thumbnail) is { } cached) return cached.Length == 0 ? null : cached;
        await IconReaders.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var bytes = await Task.Run(() => LoadThumbnail(ArchivePath,ct),ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            Volatile.Write(ref thumbnail,bytes ?? []);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            // A concurrent update or enable/disable can move the archive.
            return null;
        }
        finally { IconReaders.Release(); }
    }

    byte[]? LoadThumbnail(string path,CancellationToken ct)
    {
        const int maxBytes = 2 * 1024 * 1024;
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
        using var file = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
        using var zip = new ZipArchive(file,ZipArchiveMode.Read);
        foreach (string candidate in IconEntries)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (zip.GetEntry(candidate) is not { Length: > 0 and <= maxBytes } entry) continue;
                using var input = entry.Open();
                var bytes = new byte[(int)entry.Length];
                input.ReadExactly(bytes);
                if (input.ReadByte() != -1) continue;
                ct.ThrowIfCancellationRequested();
                if (ThumbnailPng(bytes) is { } png) return png;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                // An unusable declared variant must not hide a valid fallback.
            }
        }
        return null;
    }

    static byte[]? ThumbnailPng(byte[] bytes)
    {
        const int edge = 68; // 34 DIPs at 200% scaling
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null) return null;
        int w = codec.Info.Width, h = codec.Info.Height;
        if (w is < 1 or > 4096 || h is < 1 or > 4096 || (long)w*h > 4*1024*1024) return null;
        using var source = new SKBitmap(w,h,SKColorType.Bgra8888,SKAlphaType.Premul);
        if (codec.GetPixels(source.Info,source.GetPixels(),source.RowBytes,SKCodecOptions.Default) != SKCodecResult.Success)
            return null;
        double ratio = (double)edge / Math.Max(w,h);
        using var scaled = ratio < 1 ? source.Resize(new SKImageInfo(
            Math.Max(1,(int)Math.Round(w*ratio)),Math.Max(1,(int)Math.Round(h*ratio)),
            SKColorType.Bgra8888,SKAlphaType.Premul),new SKSamplingOptions(SKFilterMode.Linear)) : null;
        if (ratio < 1 && scaled == null) return null;
        using var png = (scaled ?? source).Encode(SKEncodedImageFormat.Png,100);
        return png?.ToArray();
    }
}
