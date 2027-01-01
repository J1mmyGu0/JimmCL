using SkiaSharp;

namespace JimmCL.Desktop.Themes;

// Window and card operations can outlive their visuals on the compositor
// thread. A chosen image owns one sharp and one half-size blurred texture.
internal sealed class GlassTexture
{
    internal readonly SKImage Sharp;
    internal readonly SKImage Soft;
    int references = 1;

    internal GlassTexture(SKImage image)
    {
        Sharp = image;
        int w = Math.Max(1,image.Width/2), h = Math.Max(1,image.Height/2);
        using var surface = SKSurface.Create(new SKImageInfo(w,h,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var blur = SKImageFilter.CreateBlur(5,5,SKShaderTileMode.Clamp);
        using var paint = new SKPaint { ImageFilter = blur };
        surface.Canvas.Clear();
        surface.Canvas.DrawImage(image,new SKRect(0,0,w,h),new SKSamplingOptions(SKFilterMode.Linear),paint);
        Soft = surface.Snapshot();
    }

    internal GlassTexture Retain() { Interlocked.Increment(ref references); return this; }
    internal void Release()
    {
        if (Interlocked.Decrement(ref references) != 0) return;
        Sharp.Dispose();
        Soft.Dispose();
    }
}
