using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace JimmCL.Desktop.Themes;

// Only the material is refracted, never the foreground text or controls.
internal sealed class MaterialSurface : Grid
{
    readonly Border face = new();
    Border? backdrop;
    NoiseSurface? grain;
    GlassRim? rim;
    GlassLens? lens;
    static readonly Lazy<Bitmap> noiseTile = new(CreateNoise);
    MaterialOptions options = new();
    Color accent;
    bool configured, desktopFrost;
    IPlatformSettings? platform;
    bool? contrastOverride;

    internal MaterialSurface(MaterialOptions options,Color accent)
    {
        Name = "CommunityMaterialSurface";
        IsHitTestVisible = false;
        Children.Add(face);
        SizeChanged += (_,_) => UpdateClip();
        Apply(options,accent);
    }

    bool UsesDesktopFrost() => this.TryFindResource("JimmDesktopFrost",out var flag)
        ? flag is true : TopLevel.GetTopLevel(this) is MainWindow { HasDesktopGlass: true };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (configured && change.Property == GlassLens.SceneProperty)
        {
            desktopFrost = UsesDesktopFrost();
            Refresh();
        }
    }

    internal void Apply(MaterialOptions value,Color themeAccent)
    {
        bool desktop = UsesDesktopFrost();
        if (configured && options == value && accent == themeAccent && desktopFrost == desktop) return;
        desktopFrost = desktop;
        options = value with { };
        accent = themeAccent;
        configured = true;
        Refresh();
    }

    internal void SetContrastPreview(bool? highContrast)
    {
        contrastOverride = highContrast;
        Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        platform = this.GetPlatformSettings();
        if (platform != null) platform.ColorValuesChanged += ColorsChanged;
        desktopFrost = UsesDesktopFrost();
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (platform != null) platform.ColorValuesChanged -= ColorsChanged;
        platform = null;
        base.OnDetachedFromVisualTree(e);
    }

    void ColorsChanged(object? sender,PlatformColorValues values) => Refresh();

    static double Value(double number,double min,double max,double fallback = 0) =>
        Math.Clamp(double.IsFinite(number) ? number : fallback,min,max);

    void Refresh()
    {
        bool highContrast = contrastOverride ?? platform?.GetColorValues().ContrastPreference == ColorContrastPreference.High;
        double opacity = highContrast ? 1 : Value(options.Opacity,0,1,.92);
        bool refract = !highContrast && options is not WindowMaterialOptions && options.Kind == "glass"
            && GetValue(GlassLens.SceneProperty) != null;
        double blur = highContrast || options.Kind != "glass" || desktopFrost || refract ? 0 : Value(options.Blur,0,32);
        double tint = highContrast ? 0 : Value(options.Tint,0,.3);
        double highlight = highContrast ? 0 : Value(options.Highlight,0,1);
        double noise = highContrast ? 0 : Value(options.Noise,0,.2);
        double edge = highContrast ? Math.Max(1,Value(options.BorderWidth,0,3)) : Value(options.BorderWidth,0,3);
        double radius = Value(options.CornerRadius,0,32,6);
        double depth = highContrast ? 0 : Value(options.Shadow,0,32);
        var corner = new CornerRadius(radius);
        bool curved = !refract && !highContrast && desktopFrost && options is not WindowMaterialOptions &&
            options.Kind == "glass" && highlight > 0 && edge > 0;
        if (curved)
        {
            if (rim == null) Children.Add(rim = new GlassRim { Name = "GlassCardRim" });
            rim.Configure(radius,highlight*Math.Min(1,edge),false);
            edge = 0;
        }
        else if (rim != null)
        {
            Children.Remove(rim); rim = null;
        }

        if (blur > 0)
        {
            if (backdrop == null)
            {
                backdrop = new Border { Background = Brushes.Transparent, BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout,
                    BackdropEffectCache = new VolatileBackdropEffectCache() };
                Children.Insert(0,backdrop);
            }
            if (backdrop.BackdropEffect is not BlurEffect old || old.Radius != blur)
                backdrop.BackdropEffect = new BlurEffect { Radius = blur };
        }
        else if (backdrop != null)
        {
            Children.Remove(backdrop);
            backdrop = null;
        }

        // Fold the soft reflection into the pane's fill. The curved lip above
        // it only touches the perimeter, so its centre stays transparent.
        Color Composite(double amount)
        {
            var light = amount * highlight / 255;
            var alpha = opacity + light * (1-opacity);
            var mix = alpha > 0 ? tint * opacity * (1-light)/alpha : 0;
            byte Channel(byte channel) => (byte)Math.Round(255 + (channel-255)*mix);
            return Color.FromArgb((byte)Math.Round(255*alpha),Channel(accent.R),Channel(accent.G),Channel(accent.B));
        }
        if (refract)
        {
            if (lens == null) Children.Insert(Children.IndexOf(face)+1,lens = new GlassLens { Name = "GlassCardLens" });
            lens.Configure(radius,Value(options.Blur,0,32),highlight,edge,Composite(0));
            edge = 0;
        }
        else if (lens != null)
        {
            Children.Remove(lens); lens = null;
        }
        face.CornerRadius = corner;
        face.Background = refract ? Brushes.Transparent : !highContrast && desktopFrost && options is WindowMaterialOptions ? null :
            highlight == 0 ? new SolidColorBrush(Composite(0)) : new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0,0,RelativeUnit.Relative),
            EndPoint = new RelativePoint(.8,1,RelativeUnit.Relative),
            GradientStops = desktopFrost
                ? [new(Composite(53),0),new(Composite(8),.3),new(Composite(0),.69),new(Composite(21),1)]
                : [new(Composite(112),0),new(Composite(29),.32),new(Composite(0),.68),new(Composite(21),1)]
        };
        face.BorderThickness = new Thickness(edge);
        face.BorderBrush = edge == 0 ? null : highContrast ? Brushes.Black : new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0,0,RelativeUnit.Relative),
            EndPoint = new RelativePoint(1,1,RelativeUnit.Relative),
            GradientStops =
            [
                new(Color.FromArgb((byte)(90 + highlight * 165),255,255,255),0),
                new(Color.FromArgb(60,accent.R,accent.G,accent.B),.55),
                new(Color.FromArgb((byte)(40 + highlight * 110),255,255,255),1)
            ]
        };
        face.BoxShadow = depth > 0 ? new BoxShadows(new BoxShadow
        {
            Color = Color.FromArgb(refract ? (byte)44 : (byte)36,20,43,70),
            Blur = depth,
            OffsetY = Math.Min(8,depth / 4)
        }) : default;
        if (noise > 0)
        {
            if (grain == null) Children.Add(grain = new NoiseSurface());
            grain.Opacity = noise;
        }
        else if (grain != null)
        {
            Children.Remove(grain);
            grain = null;
        }
        UpdateClip();
    }

    void UpdateClip()
    {
        if (grain == null && backdrop == null) return;
        var radius = Value(options.CornerRadius,0,32,6);
        var clip = radius > 0 ? new RectangleGeometry(new Rect(Bounds.Size),radius,radius) : null;
        if (grain != null) grain.Clip = clip;
        if (backdrop != null) backdrop.Clip = clip;
    }

    sealed class NoiseSurface : Control
    {
        public override void Render(DrawingContext context)
        {
            // Draw in DIPs, letting the compositor scale the complete tile.
            // An ImageBrush with absolute tile bounds leaves pixel-sized gaps
            // between tiles on fractional monitor scales in the Skia backend.
            var source = new Rect(0,0,64,64);
            using (context.PushClip(new Rect(Bounds.Size)))
                for (double y = 0; y < Bounds.Height; y += 64)
                    for (double x = 0; x < Bounds.Width; x += 64)
                        context.DrawImage(noiseTile.Value,source,new Rect(x,y,64,64));
        }
    }

    static Bitmap CreateNoise()
    {
        var bitmap = new WriteableBitmap(new PixelSize(64,64),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
        using var pixels = bitmap.Lock();
        var bytes = new byte[pixels.RowBytes * 64];
        uint state = 0x12345678;
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                int i = y * pixels.RowBytes + x * 4;
                byte value = (byte)(state & 255);
                bytes[i] = bytes[i+1] = bytes[i+2] = value;
                bytes[i+3] = 255;
            }
        Marshal.Copy(bytes,0,pixels.Address,bytes.Length);
        return bitmap;
    }
}
