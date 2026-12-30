using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal static bool IsCommunityPictureUrl(string? url) =>
        IsHomeUrl(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsDefaultPort &&
        uri.Host is "media.forgecdn.net" or "mediafilez.forgecdn.net" or "forgepixel.com" or
            "g-fish.dpdns.org" or "cdn.modrinth.com" or "z4a.net" or "i0.hdslb.com";

    internal Control CommunityPicture(string url, string fallback, double size, bool skin = false)
    {
        var image = D.Icon(fallback, (int)Math.Ceiling(size));
        image.Width = image.Height = size;
        image.Stretch = skin ? Stretch.Uniform : Stretch.UniformToFill;
        var frame = new Border
        {
            Width = size, Height = size, CornerRadius = new(5), ClipToBounds = true, Child = image
        };
#if !SOCIAL_HEADLESS_TESTS
        if (!IsCommunityPictureUrl(url)) return frame;
        var placeholder = image.Source;
        var interpolation = RenderOptions.GetBitmapInterpolationMode(image);
        var edge = Math.Clamp((int)Math.Ceiling(size * 2), 1, 384);
        CancellationTokenSource? pending = null;
        Bitmap? displayed = null;
        bool visible = false;

        async Task Load()
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            pending = request;
            request.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                // Skip rows that pass through the viewport during a fast scroll.
                await Task.Delay(70, request.Token);
                var picture = await Task.Run(() => ReadCommunityPicture(url, edge, request.Token), request.Token);
                if (picture == null) return;
                if (pending != request || request.IsCancellationRequested) { picture.Dispose(); return; }
                displayed = picture;
                RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.MediumQuality);
                image.Source = picture;
                image.Classes.Add("communityLoaded");
            }
            catch (Exception) { /* An unavailable thumbnail leaves the built-in icon in place. */ }
            finally { if (pending == request) pending = null; }
        }

        void SetVisible(bool value)
        {
            if (visible == value) return;
            visible = value;
            if (value) { _ = Load(); return; }
            pending?.Cancel();
            pending = null;
            if (displayed == null) return;
            image.Classes.Remove("communityLoaded");
            image.Source = placeholder;
            RenderOptions.SetBitmapInterpolationMode(image, interpolation);
            displayed.Dispose();
            displayed = null;
        }

        frame.EffectiveViewportChanged += (_, e) => SetVisible(frame.IsEffectivelyVisible &&
            e.EffectiveViewport.Intersects(new Rect(frame.Bounds.Size)));
        frame.DetachedFromVisualTree += (_, _) => SetVisible(false);
#endif
        return frame;
    }

#if !SOCIAL_HEADLESS_TESTS
    static readonly SemaphoreSlim pictureDownloads = new(3);

    // Keep a bounded set of compressed thumbnails across scrolling and page flips.
    // Full decoded bitmaps belong only to rows intersecting the viewport.
    readonly Dictionary<string,byte[]> communityThumbnails = new(StringComparer.Ordinal);
    const int PictureBudget = 6 * 1024 * 1024;
    int communityPictureBytes;

    async Task<Bitmap?> ReadCommunityPicture(string url, int edge, CancellationToken ct)
    {
        const int maxBytes = 2 * 1024 * 1024;
        await pictureDownloads.WaitAsync(ct);
        try
        {
            byte[]? data;
            lock (communityThumbnails) communityThumbnails.TryGetValue(url,out data);
            if (data == null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,url);
                request.Headers.UserAgent.ParseAdd("JimmCL");
                using var response = await HomeClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > maxBytes) return null;
                await response.Content.LoadIntoBufferAsync(maxBytes, ct);
                data = await response.Content.ReadAsByteArrayAsync(ct);
            }
            using var stream = new MemoryStream(data,false);
            // Compressed size alone cannot bound the decoder's pixel allocation.
            int w, h;
            using (var codec = SKCodec.Create(new SKManagedStream(stream, false)))
            {
                if (codec == null || codec.EncodedFormat is not
                    (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp)) return null;
                w = codec.Info.Width;
                h = codec.Info.Height;
                if (w is < 1 or > 4096 || h is < 1 or > 4096 || (long)w * h > 4 * 1024 * 1024) return null;
            }
            ct.ThrowIfCancellationRequested();
            stream.Position = 0;
            var bitmap = Math.Max(w,h) <= edge ? new Bitmap(stream)
                : w >= h ? Bitmap.DecodeToWidth(stream, edge) : Bitmap.DecodeToHeight(stream, edge);
            lock (communityThumbnails)
            {
                if (!communityThumbnails.ContainsKey(url))
                {
                    while (communityPictureBytes + data.Length > PictureBudget || communityThumbnails.Count >= 48)
                    {
                        var old = communityThumbnails.First();
                        communityPictureBytes -= old.Value.Length;
                        communityThumbnails.Remove(old.Key);
                    }
                    communityThumbnails.Add(url,data);
                    communityPictureBytes += data.Length;
                }
            }
            return bitmap;
        }
        finally { pictureDownloads.Release(); }
    }
#endif
}
