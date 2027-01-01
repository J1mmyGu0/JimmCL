using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace JimmCL.Desktop.Themes;

// The window paints first. Its transform and every card's transform are read
// on the same render thread, including scrolling, viewboxes and fractional DPI.
// No screen capture or readback of the previous frame is needed.
internal sealed class GlassScene(GlassTexture texture, double amount, double bend, double radius)
{
    internal readonly GlassTexture Texture = texture;
    internal readonly float Amount = (float)amount;
    internal readonly float Bend = (float)bend;
    internal readonly double Radius = radius;
    SKMatrix imageToDevice;
    internal void Place(SKMatrix canvas,Size size)
    {
        var image = Texture.Sharp;
        float sx = (float)size.Width/image.Width, sy = (float)size.Height/image.Height;
        sx = sy = Math.Max(sx,sy);
        var placement = SKMatrix.CreateScaleTranslation(sx,sy,
            ((float)size.Width-sx*image.Width)/2,((float)size.Height-sy*image.Height)/2);
        imageToDevice = SKMatrix.Concat(canvas,placement);
    }

    internal SKMatrix ToLocal(SKMatrix inverse) => SKMatrix.Concat(inverse,imageToDevice);
}

internal sealed class GlassLens : Control
{
    internal static readonly AttachedProperty<GlassScene?> SceneProperty =
        AvaloniaProperty.RegisterAttached<GlassLens,Control,GlassScene?>("Scene",inherits:true);
    readonly record struct Pane(float Radius,float Blur,float Light,float Line,Color Tint);
    Pane pane;
    internal GlassLens() => IsHitTestVisible = false;
    internal void Configure(double radius,double blur,double light,double line,Color fill)
    {
        pane = new((float)radius,(float)blur,(float)light,(float)line,fill);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width > 0 && Bounds.Height > 0 && GetValue(SceneProperty) is { } scene)
            context.Custom(new Optics(new Rect(Bounds.Size),scene,pane));
    }
    internal static void PaintBackground(DrawingContext context,Size size,GlassScene scene) =>
        context.Custom(new Optics(new Rect(size),scene,null));

    // Optical reference: Vitra Launcher's separate scene textures, curved
    // refraction and directional reflections. This Skia implementation uses
    // only local immutable images. Theme files cannot supply shader code.
    // https://github.com/Davizcbia/Vitra-Launcher/tree/581ab764c580fff71edcbfc38bce23dc5671918a/core/launcher/project-glass
    sealed class Optics(Rect bounds,GlassScene scene,Pane? card) : ICustomDrawOperation
    {
        readonly GlassTexture images = scene.Texture.Retain();
        readonly SKVertices mesh = Build(bounds.Size,scene,card);
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this,other);
        public void Dispose() { mesh.Dispose(); images.Release(); }

        // Trace Snell refraction once along concentric rounded contours.
        // Texture coordinates are in local DIPs. The entire flat centre is
        // two triangles, regardless of monitor resolution or pane size.
        static SKVertices Build(Size size,GlassScene scene,Pane? card)
        {
            float w = (float)size.Width,h = (float)size.Height,shortSide = Math.Min(w,h);
            var style = card.GetValueOrDefault();
            float radius = Math.Min(card?.Radius ?? (float)scene.Radius,shortSide/2);
            float width = Math.Min(shortSide*.28f,card == null ? 15 : Math.Clamp(radius*.54f+1,5,13));
            float reach = Math.Min(30,Math.Min(shortSide*.33f,width*2.45f))*scene.Bend;
            int steps = (int)Math.Clamp(Math.Ceiling(radius*.55),2,16);
            int stride = 4*(steps+1);
            float stepSize = Math.Min(1,width/5);
            ReadOnlySpan<float> rings = [-1.5f,0,.55f*stepSize,1.25f*stepSize,2.1f*stepSize,
                width*.50f,width*.75f,width,Math.Max(width,radius)];
            var points = new SKPoint[rings.Length*stride];
            var uv = new SKPoint[points.Length];
            var colors = new SKColor[points.Length];
            var indices = new ushort[(rings.Length-1)*stride*6+6];
            int index = 0;
            void Triangle(int a,int b,int c)
            {
                indices[index++]=(ushort)a; indices[index++]=(ushort)b; indices[index++]=(ushort)c;
            }
            // The extra outer ring covers the antialiasing fringe. The
            // actual window mask belongs to the native frame.
            float corner = radius;
            for (int ring = 0; ring < rings.Length; ring++)
            {
                float d = rings[ring];
                float r = Math.Max(0,corner-d);
                float t = Math.Clamp(d/width,0,1);
                double slope = (1-t)*(1-t)*(1+2*t);
                double incidence = Math.Asin(Math.Clamp(slope,0,1));
                double refraction = Math.Asin(slope/1.48);
                float shift = reach*(float)Math.Tan(incidence-refraction);
                for (int side=0; side<4; side++)
                {
                    float cx = side is 0 or 3 ? w-d-r : d+r;
                    float cy = side < 2 ? h-d-r : d+r;
                    for (int step=0; step<=steps; step++)
                    {
                        int j = side*(steps+1)+step;
                        int i = ring*stride+j;
                        double angle = (side+step/(double)steps)*Math.PI/2;
                        float x = (float)Math.Cos(angle), y = (float)Math.Sin(angle);
                        points[i] = new(cx+x*r,cy+y*r);
                        // Once a contour has square corners both adjacent
                        // spans must agree on their shared sampling point.
                        float alongX = r == 0 ? (side is 0 or 3 ? 1 : -1) : x;
                        float alongY = r == 0 ? (side < 2 ? 1 : -1) : y;
                        uv[i] = new(points[i].X-alongX*shift,points[i].Y-alongY*shift);
                        colors[i] = card == null ? SKColors.Transparent : Reflection(style,x,y,Math.Max(0,d),slope);
                        if (ring == 0) continue;
                        int next = ring*stride+(j+1)%stride;
                        Triangle(i-stride,next-stride,i);
                        Triangle(next-stride,next,i);
                    }
                }
            }
            int a = points.Length-stride, k = steps+1;
            Triangle(a,a+k,a+k*2); Triangle(a,a+k*2,a+k*3);
            return SKVertices.CreateCopy(SKVertexMode.Triangles,points,uv,colors,indices);
        }

        static SKColor Reflection(Pane p,float nx,float ny,double depth,double slope)
        {
            // Neutral highlights on the upper and lower arcs. Preserve
            // contrast for text without washing out the bevel underneath it.
            double key = nx*.46+ny*.89;
            double specular = Math.Exp(-Math.Abs(depth-.55)*2.8/Math.Max(.6,p.Line));
            double highlight = Math.Min(.98,p.Light * (specular * Math.Min(1,p.Line) * (.24+.68*key*key)
                + (.065+.14*Math.Max(0,ny))*slope*slope));
            double veil = p.Tint.A/255d * (1-.49*slope);
            double alpha = highlight+(1-highlight)*veil;
            byte Channel(byte value) => (byte)Math.Round((255*highlight+(1-highlight)*veil*value)/Math.Max(.001,alpha));
            return new SKColor(Channel(p.Tint.R),Channel(p.Tint.G),Channel(p.Tint.B),(byte)Math.Round(alpha*255));
        }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature == null)
            {
                if (card is { } fallback)
                    context.FillRectangle(new ImmutableSolidColorBrush(fallback.Tint),bounds,fallback.Radius);
                return;
            }
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            var matrix = canvas.TotalMatrix;
            if (!matrix.TryInvert(out var inverse)) return;
            if (card == null) scene.Place(matrix,bounds.Size);
            var local = scene.ToLocal(inverse);
            if (!local.IsInvertible) return;
            var soft = SKMatrix.Concat(local,SKMatrix.CreateScale(
                images.Sharp.Width/(float)images.Soft.Width,images.Sharp.Height/(float)images.Soft.Height));
            const SKShaderTileMode clamp = SKShaderTileMode.Clamp;
            var sampling = new SKSamplingOptions(SKFilterMode.Linear);
            float frost = (card?.Blur ?? 0)/32;
            frost *= 2-frost;
            using var clearImage = frost < 1 ? images.Sharp.ToShader(clamp,clamp,sampling,local) : null;
            using var softImage = frost > 0 ? images.Soft.ToShader(clamp,clamp,sampling,soft) : null;
            using var mask = frost is > 0 and < 1 ? SKColorFilter.CreateBlendMode(
                SKColors.White.WithAlpha((byte)(frost*255)),SKBlendMode.DstIn) : null;
            using var partial = mask == null ? null : softImage!.WithColorFilter(mask);
            using var mix = partial == null ? null : SKShader.CreateBlend(SKBlendMode.SrcOver,clearImage!,partial);
            var backdrop = mix ?? softImage ?? clearImage!;
            // Fade only the image. The vertex tint and highlights retain
            // their own opacity as the background sheen approaches zero.
            using var attenuation = card != null && scene.Amount < 1 ? SKColorFilter.CreateBlendMode(
                SKColors.White.WithAlpha((byte)Math.Round(scene.Amount*255)),SKBlendMode.DstIn) : null;
            using var faded = attenuation == null ? null : backdrop.WithColorFilter(attenuation);
            using var paint = new SKPaint { Shader = faded ?? backdrop,
                Color = SKColors.White.WithAlpha((byte)Math.Round(255*(card == null ? scene.Amount : 1)*lease.CurrentOpacity)) };
            using var save = new SKAutoCanvasRestore(canvas);
            if (card is { } pane)
            {
                using var clip = new SKRoundRect(new SKRect(0,0,(float)bounds.Width,(float)bounds.Height),pane.Radius);
                canvas.ClipRoundRect(clip,SKClipOperation.Intersect,true);
            }
            canvas.DrawVertices(mesh,SKBlendMode.DstOver,paint);
        }
    }
}
