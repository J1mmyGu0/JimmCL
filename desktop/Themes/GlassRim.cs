using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace JimmCL.Desktop.Themes;

// A curved transparent lip around the pane. Trace light through a rounded
// cross-section once, then reuse just its corners and sides. The centre is
// untouched. No screen reads, per-frame shaders, pointer handlers or timers.
internal class GlassRim : Control
{
    const int Scale = 3;
    readonly record struct Key(int Radius,int Light,bool Window);
    static readonly Dictionary<Key,WeakReference<Bitmap>> tiles = new();
    Bitmap? tile;
    Key key;
    internal static readonly StyledProperty<double> HeaderHeightProperty =
        AvaloniaProperty.Register<GlassRim,double>(nameof(HeaderHeight));
    internal double HeaderHeight => GetValue(HeaderHeightProperty);

    static GlassRim() => AffectsRender<GlassRim>(HeaderHeightProperty);

    internal GlassRim()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapInterpolationMode(this,BitmapInterpolationMode.LowQuality);
    }

    internal void Configure(double radius,double light,bool window)
    {
        var next = new Key((int)Math.Round(Math.Clamp(radius,0,32)),(int)Math.Round(Math.Clamp(light,0,1)*12),window);
        if (next == key && tile != null) return;
        key = next;
        IsVisible = next.Light > 0;
        if (!IsVisible) { tile = null; return; }
        if (!tiles.TryGetValue(next,out var cached) || !cached.TryGetTarget(out tile))
        {
            tile = Trace(next);
            tiles[next] = new(tile);
        }
        InvalidateVisual();
    }

    static Bitmap Trace(Key key)
    {
        int radius = key.Radius;
        int side = 2 * Math.Max(14,radius+2) + 4;
        int pixels = side * Scale;
        var image = new WriteableBitmap(new PixelSize(pixels,pixels),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
        using var data = image.Lock();
        byte[] buffer = new byte[data.RowBytes*pixels];
        double extent = Math.Clamp(radius*.48+2,4,key.Window ? 13 : 10);
        double strength = key.Light/12d;
        double half = side*.5;
        static double Bell(double x) => Math.Exp(-x*x);
        for (int y=0; y<pixels; y++)
        for (int x=0; x<pixels; x++)
        {
            double u=(x+.5)/Scale-half, v=(y+.5)/Scale-half;
            double dx=Math.Abs(u)-half+radius,dy=Math.Abs(v)-half+radius;
            double nx=Math.Max(0,dx), ny=Math.Max(0,dy);
            double len=Math.Sqrt(nx*nx+ny*ny);
            double d=radius-len-Math.Min(Math.Max(dx,dy),0);
            if (d<0 || d>=extent) continue;
            // Outward normal at the nearest point on the rounded outline.
            if (len>0) { nx/=len; ny/=len; }
            else { nx=dx>dy ? 1 : 0; ny=1-nx; }
            double facing=-(.56*nx*Math.Sign(u)+.83*ny*Math.Sign(v));
            double t=1-d/extent;
            double angle=Math.Asin(t*t);
            double refracted=Math.Asin(t*t/1.48);
            double bend=Math.Tan(angle-refracted);
            double grazing=Math.Pow(1-Math.Cos(angle),3);
            // Project two broad light sources through the rim. The reflected
            // streak swaps sides as the normal turns around each corner.
            double keyLight=Math.Max(0,facing), fill=Math.Max(0,-facing);
            double glint=(.18+.68*keyLight+.33*fill)*Bell((d-.68)/.75);
            double caustic=(.16+.41*fill)*Bell((bend-.22)/.12)*t;
            double haze=(.10+.24*keyLight)*t*t;
            double shade=(.065+.19*fill+.04*keyLight)*Bell((bend-.40)/.20)*t;
            double white=Math.Clamp((glint+caustic+haze+.22*grazing)*strength,0,.93);
            double dark=shade*strength*(1-white);
            double a=white+dark;
            int i=y*data.RowBytes+4*x;
            buffer[i]=(byte)Math.Round(255*white+130*dark);
            buffer[i+1]=(byte)Math.Round(255*white+76*dark);
            buffer[i+2]=(byte)Math.Round(255*white+36*dark);
            buffer[i+3]=(byte)Math.Round(255*a);
        }
        Marshal.Copy(buffer,0,data.Address,buffer.Length);
        return image;
    }

    public override void Render(DrawingContext context)
    {
        if (tile == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        double width=Bounds.Width,height=Bounds.Height;
        double topInset = HeaderHeight;
        if (height <= topInset) return;
        using var body = context.PushClip(new Rect(0,topInset,width,height-topInset));
        double size=tile.Size.Width, source=(size-4*Scale)/2;
        double cap=Math.Min(source/Scale,Math.Min(width,height)*.5);
        // Stretch only straight spans, never a corner. Use the same sampling
        // scale across the thickness, including at fractional monitor DPI.
        void Draw(double sx,double sy,double sw,double sh,double x,double y,double w,double h)
        {
            if (w>0 && h>0) context.DrawImage(tile,new Rect(sx,sy,sw,sh),new Rect(x,y,w,h));
        }
        double middle=size-2*source;
        foreach (bool far in new[]{false,true})
        {
            double s=far ? size-source : 0;
            double x=far ? width-cap : 0,y=far ? height-cap : 0;
            Draw(0,s,source,source,0,y,cap,cap);
            Draw(size-source,s,source,source,width-cap,y,cap,cap);
            Draw(source,s,middle,source,cap,y,width-2*cap,cap);
            Draw(s,source,source,middle,x,cap,cap,height-2*cap);
        }
    }
}

// The button has its own shape (including the taller launch capsule). Reuse
// the card optics and their cached tiles without adding a blur per button.
internal sealed class ButtonRim : GlassRim
{
    public static readonly StyledProperty<CornerRadius> RadiusProperty =
        AvaloniaProperty.Register<ButtonRim,CornerRadius>(nameof(Radius));
    public static readonly StyledProperty<MaterialOptions?> MaterialProperty =
        AvaloniaProperty.Register<ButtonRim,MaterialOptions?>(nameof(Material));

    public ButtonRim() => SizeChanged += (_,_) => Refresh();
    public CornerRadius Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty,value); }
    public MaterialOptions? Material { get => GetValue(MaterialProperty); set => SetValue(MaterialProperty,value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RadiusProperty || change.Property == MaterialProperty) Refresh();
    }

    void Refresh()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var radius = Math.Min(Radius.TopLeft,Math.Min(Bounds.Width,Bounds.Height)/2);
        var light = Material is { Kind: "glass" } m ? m.Highlight * Math.Min(1,m.BorderWidth) : .75;
        Configure(radius,light,false);
    }
}
