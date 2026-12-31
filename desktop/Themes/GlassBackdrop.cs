using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.VisualTree;
using JimmCL.Desktop.Themes;
using SkiaSharp;

namespace JimmCL.Desktop
{
    public sealed partial class MainWindow
    {
        LiquidBackdrop? glassBackdrop;
        void RefreshGlassBackdrop()
        {
            if (windowLayers == null) return;
            var theme = WindowTheme;
            if (theme?.WindowMaterial is { Kind: "glass" } material &&
                (theme.Layout.Backdrop == "desktop" || wallpaper != null && material.Refraction > 0))
            {
                if (glassBackdrop == null)
                {
                    glassBackdrop = new LiquidBackdrop { Name = "LiquidWindowBackground" };
                    windowLayers.Children.Insert(0,glassBackdrop);
                }
                else if (windowLayers.Children[0] != glassBackdrop)
                {
                    windowLayers.Children.Remove(glassBackdrop);
                    windowLayers.Children.Insert(0,glassBackdrop);
                }
                glassBackdrop.Configure(theme.Layout.Backdrop == "desktop" ? null : wallpaper,
                    theme.BaseTheme,material,WindowBackdropOpacity(material,ActualTransparencyLevel));
            }
            else if (glassBackdrop != null)
            {
                windowLayers.Children.Remove(glassBackdrop);
                glassBackdrop = null;
            }
        }
    }
}

namespace JimmCL.Desktop.Themes
{
    // One uniform translucent fill. Only a user-provided local image can
    // enter the static edge-refraction mesh. This layer has no animation clock.
    internal sealed class LiquidBackdrop : Control
    {
        Bitmap? source;
        Texture? texture;
        IBrush? fill;
        int palette;
        double strength, opacity;
        double surfaceOpacity, tint;
        bool configured;
        internal bool IsDesktopGlass => source == null && texture == null;

        internal LiquidBackdrop()
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
            AttachedToVisualTree += (_,_) =>
            {
                if (texture == null && source != null) SetTexture(source,palette);
            };
            DetachedFromVisualTree += (_,_) => { texture?.Release(); texture = null; };
        }

        internal void Configure(Bitmap? image,int theme,WindowMaterialOptions material,double amount = 1)
        {
            if (configured && image == source && theme == palette && strength == material.Refraction &&
                opacity == amount && surfaceOpacity == material.Opacity && tint == material.Tint &&
                (image == null || texture != null)) return;
            configured = true;
            if (image != source || palette != theme || image != null && texture == null) SetTexture(image,theme);
            strength = material.Refraction;
            opacity = amount;
            surfaceOpacity = material.Opacity;
            tint = material.Tint;
            fill = Frost(((ISolidColorBrush)ThemeLayout.Brush("accent",palette)).Color,opacity,surfaceOpacity,tint);
            InvalidateVisual();
        }
        void SetTexture(Bitmap? image,int theme)
        {
            if (source != null) texture?.Release();
            palette = theme; source = image; texture = null;
            if (image != null)
            {
                try { texture = new Texture(ReadTexture(image)); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
                {
                    // A backend that cannot expose bitmap pixels still paints
                    // the original image, without animation or an extra timer.
                }
            }
        }
        public override void Render(DrawingContext context)
        {
            if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
            if (source == null)
            {
                if (fill != null) context.FillRectangle(fill,new Rect(Bounds.Size));
                return;
            }
            if (opacity <= 0) return;
            if (texture == null)
            {
                if (source != null) context.FillRectangle(new ImageBrush(source) { Stretch = Stretch.UniformToFill,Opacity = opacity },new Rect(Bounds.Size));
                return;
            }
            context.Custom(new Mesh(new Rect(Bounds.Size),texture,strength,opacity));
        }

        static SKImage ReadTexture(Bitmap source)
        {
            var size = source.PixelSize;
            if (source.Format == PixelFormat.Bgra8888 || source.Format == PixelFormat.Rgba8888)
            {
                using var surface = new SKBitmap(size.Width,size.Height,
                    source.Format == PixelFormat.Bgra8888 ? SKColorType.Bgra8888 : SKColorType.Rgba8888,SKAlphaType.Premul);
                source.CopyPixels(new PixelRect(size),surface.GetPixels(),surface.ByteCount,surface.RowBytes);
                return SKImage.FromBitmap(surface);
            }
            using var bytes = new MemoryStream();
            source.Save(bytes,new PngBitmapEncoderOptions());
            return SKImage.FromEncodedData(bytes.ToArray()) ?? throw new InvalidDataException("Unsupported backdrop");
        }
        internal static IBrush Frost(Color blue,double opacity,double surface,double tint)
        {
            double a = Math.Clamp(surface+(1-surface)*opacity,0,1);
            double mix = a == 0 ? 0 : (surface*tint+(1-surface)*opacity*.18)/a;
            byte Channel(byte channel) => (byte)Math.Round(255-(255-channel)*mix);
            return new SolidColorBrush(Color.FromArgb((byte)Math.Round(a*255),Channel(blue.R),Channel(blue.G),Channel(blue.B)));
        }

        // Render operations can outlive the control on the compositor thread.
        sealed class Texture(SKImage image)
        {
            int references = 1;
            public SKImage Retain() { Interlocked.Increment(ref references); return image; }
            public void Release() { if (Interlocked.Decrement(ref references) == 0) image.Dispose(); }
        }
        sealed class Mesh(Rect bounds,Texture texture,double strength,double opacity) : ICustomDrawOperation
        {
            readonly SKImage image = texture.Retain();
            const int Columns = 44, Rows = 30, Stride = Columns+1;
            static readonly ushort[] indices = Indices();
            static ushort[] Indices()
            {
                var result = new List<ushort>(Columns*Rows*6);
                for (int iy=0;iy<Rows;iy++) for (int ix=0;ix<Columns;ix++)
                {
                    int i = iy*Stride+ix;
                    foreach (int delta in new[]{0,1,Stride,1,Stride+1,Stride}) result.Add((ushort)(i+delta));
                }
                return result.ToArray();
            }
            public Rect Bounds => bounds;
            public bool HitTest(Point p) => false;
            public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this,other);
            public void Dispose() => texture.Release();
            public void Render(ImmediateDrawingContext context)
            {
                var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (feature == null) return;
                using var lease = feature.Lease();
                var canvas = lease.SkCanvas;
                double w = bounds.Width, h = bounds.Height;
                double scale = Math.Min(image.Width/w,image.Height/h);
                var points = new SKPoint[Stride*(Rows+1)];
                var uv = new SKPoint[points.Length];
                for (int iy=0;iy<=Rows;iy++)
                for (int ix=0;ix<=Columns;ix++)
                {
                    double u = ix/(double)Columns, v = iy/(double)Rows;
                    // A static rounded lens bends only the outer strips.
                    double sx = strength*8/w*(Math.Exp(-u*w/8)-Math.Exp(-(1-u)*w/8));
                    double sy = strength*8/h*(Math.Exp(-v*h/8)-Math.Exp(-(1-v)*h/8));
                    int id = iy*Stride+ix;
                    points[id] = new((float)(u*w),(float)(v*h));
                    uv[id] = new((float)(image.Width*.5+(u-.5+sx)*w*scale),
                        (float)(image.Height*.5+(v-.5+sy)*h*scale));
                }
                using var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles,points,uv,null,indices);
                using var shader = image.ToShader(SKShaderTileMode.Mirror,SKShaderTileMode.Mirror,new SKSamplingOptions(SKFilterMode.Linear));
                using var paint = new SKPaint { Shader = shader, Color = SKColors.White.WithAlpha((byte)(opacity*255)) };
                canvas.DrawVertices(vertices,SKBlendMode.Modulate,paint);
            }
        }
    }
}
