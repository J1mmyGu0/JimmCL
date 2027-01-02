using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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
                (theme.Layout.Backdrop == "desktop" || wallpaper != null))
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
                glassBackdrop.Configure(theme.Layout.Backdrop == "desktop" && !externalWallpaper ? null : wallpaper,
                    theme.BaseTheme,material with { CornerRadius = frame.CornerRadius.TopLeft },
                    externalWallpaper ? 1 : WindowBackdropOpacity(material,ActualTransparencyLevel));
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
    // The desktop remains the OS compositor's responsibility. Only a local
    // wallpaper can become a texture shared with child lenses.
    internal sealed class LiquidBackdrop : Control
    {
        Bitmap? source;
        GlassTexture? texture;
        GlassScene? scene;
        Control? host;
        ISolidColorBrush? fill;
        WindowMaterialOptions? settings;
        int palette;
        double opacity;
        internal bool IsDesktopGlass => source == null;

        internal LiquidBackdrop()
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
            AttachedToVisualTree += (_,_) =>
            {
                host = this.GetVisualParent() as Control;
                if (settings != null) Refresh();
            };
            DetachedFromVisualTree += (_,_) =>
            {
                if (host?.GetValue(GlassLens.SceneProperty) == scene)
                    host?.ClearValue(GlassLens.SceneProperty);
                host = null;
                scene = null;
                texture?.Release(); texture = null;
            };
        }

        internal void Configure(Bitmap? image,int theme,WindowMaterialOptions material,double amount = 1)
        {
            if (settings == material && image == source && theme == palette && opacity == amount) return;
            if (image != source || theme != palette)
            {
                texture?.Release();
                texture = null;
            }
            source = image;
            palette = theme;
            opacity = amount;
            settings = material with { };
            Refresh();
        }
        void Refresh()
        {
            var material = settings!;
            fill = Frost(((ISolidColorBrush)ThemeLayout.Brush("accent",palette)).Color,opacity,material.Opacity,material.Tint);
            scene = null;
            if (source != null && opacity > 0)
            {
                try
                {
                    texture ??= new GlassTexture(ReadTexture(source));
                    scene = new GlassScene(texture,opacity,material.Refraction,material.CornerRadius);
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
                {
                    // The normal image brush remains available on backends
                    // that cannot expose pixels to the local texture.
                }
            }
            host?.SetValue(GlassLens.SceneProperty,scene);
            InvalidateVisual();
        }
        public override void Render(DrawingContext context)
        {
            if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
            if (source == null && fill != null) context.FillRectangle(fill,new Rect(Bounds.Size));
            if (scene != null) GlassLens.PaintBackground(context,Bounds.Size,scene);
            else if (source != null && opacity > 0)
                context.FillRectangle(new ImageBrush(source) { Stretch = Stretch.UniformToFill,Opacity = opacity },new Rect(Bounds.Size));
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
        internal static ISolidColorBrush Frost(Color blue,double opacity,double surface,double tint)
        {
            // A light frost keeps the desktop visible but limits how dark the
            // reading surface gets over a black application. Keep the opacity
            // slider continuous and the unblurred fallback opaque.
            double a = Math.Clamp(surface+(1-surface)*opacity,0,1);
            a += .28 * (1-a);
            double mix = a == 0 ? 0 : (surface*tint+(1-surface)*opacity*.18)/a;
            byte Channel(byte channel) => (byte)Math.Round(255-(255-channel)*mix);
            return new SolidColorBrush(Color.FromArgb((byte)Math.Round(a*255),Channel(blue.R),Channel(blue.G),Channel(blue.B)));
        }
    }
}
