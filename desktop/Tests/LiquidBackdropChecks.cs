using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using JimmCL.Desktop.Themes;

internal static class LiquidBackdropChecks
{
    internal static void Run(Action<bool,string> require)
    {
        foreach (double scale in new[] { 1d,1.5d }) Check(scale,require);
    }

    static void Check(double scale,Action<bool,string> require)
    {
        using var image = MakeImage(false);
        using var replacement = MakeImage(true);
        var material = new WindowMaterialOptions { Kind = "glass", Opacity = .23, Refraction = .85 };
        var backdrop = new LiquidBackdrop();
        var root = new Grid { Background = Brushes.White, Children = { backdrop } };
        var window = new Window { Width = 320, Height = 210, Content = root };
        window.SetRenderScaling(scale);
        void Pump()
        {
            window.UpdateLayout();
            for (int frame = 0; frame < 3; frame++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }
        byte[] Capture(string name)
        {
            backdrop.InvalidateVisual();
            Pump();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Missing liquid backdrop frame");
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
                using var output = File.Create(Path.Combine(folder,$"liquid-backdrop-{name}-{scale*100}.png"));
                frame.Save(output,new PngBitmapEncoderOptions());
            }
            using var pixels = frame.Lock();
            var data = new byte[pixels.RowBytes * frame.PixelSize.Height];
            Marshal.Copy(pixels.Address,data,0,data.Length);
            return data;
        }
        static double Difference(byte[] left,byte[] right)
        {
            double total = 0;
            for (int i = 0; i < left.Length; i += 4)
                for (int channel = 0; channel < 3; channel++)
                    total += Math.Abs(left[i+channel]-right[i+channel]);
            return total/(left.Length/4*3);
        }
        try
        {
            backdrop.Configure(null,42,material,.12);
            window.Show(); window.Activate();
            root.Background = Brushes.SlateGray;
            var steady = Capture("desktop");
            require(!backdrop.IsHitTestVisible && backdrop.IsDesktopGlass,"glass never intercepts input");
            window.MouseMove(new Point(260,155));
            for (int i=0;i<6;i++) { Thread.Sleep(40); Pump(); }
            require(steady.SequenceEqual(Capture("after-pointer")),"desktop stays motionless during input and over time");
            require(steady.Chunk(4).All(pixel => pixel.SequenceEqual(steady.Take(4))),"desktop body has no shine stripe or texture");
            root.Background = Brushes.Black;
            var dark = Capture("desktop-dark");
            root.Background = Brushes.White;
            var light = Capture("desktop-light");
            require(Difference(dark,light) > 110,"native backdrop remains visible through the tint");
            backdrop.Configure(null,42,material with { Refraction=0 },.12);
            require(light.SequenceEqual(Capture("no-bend")),"edge settings do not paint effects across the pane");
            backdrop.Configure(null,42,material);
            var ice = Capture("fallback");
            backdrop.Configure(null,0,material);
            require(Difference(ice,Capture("original-blue")) > .5,"fallback reflects the chosen palette");
            var rim = new GlassRim();
            rim.Configure(18,.85,true);
            root.Children.Add(rim);
            var edge = Capture("rim");
            var noRim = Capture("stable-rim");
            require(edge.SequenceEqual(noRim) && !rim.IsHitTestVisible,"the optical edge is static and click-through");
            root.Children.Remove(rim);
            var flat = Capture("without-rim");
            int width=(int)(320*scale);
            double Delta(int x) => Enumerable.Range(0,3).Sum(c => Math.Abs(edge[(width*(int)(100*scale)+x)*4+c]-flat[(width*(int)(100*scale)+x)*4+c]));
            require(Delta(1)>0 && Delta((int)(3*scale))>0 && Delta((int)(15*scale))==0 && Delta(width/2)==0,
                "optical edge blends into the unchanged body within a narrow strip");
            backdrop.Configure(image,42,material);
            var custom = Capture("image");
            require(Difference(ice,custom)>10,"explicit local image is distinct from desktop glass");
            window.MouseMove(new Point(12,24));
            require(custom.SequenceEqual(Capture("static-image")),"explicit local images cannot drift with pointer movement");
            backdrop.Configure(replacement,42,material);
            require(Difference(custom,Capture("image-replaced"))>10,"reconfiguration uses the newly selected bitmap");
            backdrop.Configure(image,42,material with { Refraction=0 });
            var unwarped = Capture("unwarped");
            require(Difference(custom,unwarped)>.5,"static refraction affects a local image");
            backdrop.Configure(image,42,material,0);
            require(Capture("hidden").Where((_,i)=>i%4!=3).All(value=>value==255),"zero opacity paints nothing");
            backdrop.Configure(image,42,material);
            root.Children.Remove(backdrop); Pump(); root.Children.Add(backdrop);
            require(custom.SequenceEqual(Capture("reattached")),"detaching and reattaching preserves the bitmap");
            var pane = new MaterialSurface(new MaterialOptions { Kind="glass", Opacity=.23, CornerRadius=18,
                Highlight=.8, BorderWidth=1, Blur=0 },Colors.Blue) { Margin = new Thickness(59,49,59,49) };
            root.Children.Add(pane);
            var lens = Capture("card");
            require(pane.Children.OfType<GlassLens>().Single() is { IsHitTestVisible:false },
                "the active wallpaper supplies a non-interactive card lens");
            backdrop.Configure(image,42,material with { Refraction=0 });
            var flatCard = Capture("card-flat");
            double Region(byte[] a, byte[] b, int x, int y, int w, int h)
            {
                int channelCount=0; double sum=0;
                for (int row=(int)(y*scale);row<(int)((y+h)*scale);row++)
                for (int col=(int)(x*scale);col<(int)((x+w)*scale);col++)
                for (int c=0;c<3;c++)
                {
                    int offset=4*(row*width+col)+c;
                    sum += Math.Abs(a[offset]-b[offset]); channelCount++;
                }
                return sum/channelCount;
            }
            double shift = Region(lens,flatCard,85,49,148,8);
            require(shift > 4 && Region(lens,flatCard,85,70,148,70) < .5,
                $"card edge bends the wallpaper without warping the flat centre ({shift:F1})");
            pane.RenderTransform = new TranslateTransform(18,0);
            var moved = Capture("card-moved");
            require(Region(flatCard,moved,105,76,115,50)<.5,
                "moving the lens keeps the stationary wallpaper registered in the overlap");
            pane.RenderTransform = null;
            backdrop.Configure(image,42,material);
            require(lens.SequenceEqual(Capture("card-returned")),"returning to the starting point restores the same lens");
            pane.SetContrastPreview(true);
            require(!pane.Children.OfType<GlassLens>().Any(),"high contrast removes refractive card optics");
            pane.SetContrastPreview(false);
            backdrop.Configure(null,42,material with { Highlight=.85 },.12);
            require(!pane.Children.OfType<GlassLens>().Any(),"removing the image releases the card lens");
            root.Children.Remove(pane);
            require(light.SequenceEqual(Capture("desktop-restored")),
                "an empty picture folder restores the desktop even with reflections enabled");
            Console.WriteLine($"Card {scale:0.0}x edge difference {shift:F1} with fixed centre.");
            Console.WriteLine($"Static glass {scale:0.0}x: no moving light, edge fades into flat centre.");
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
    }

    static WriteableBitmap MakeImage(bool inverted)
    {
        var bitmap = new WriteableBitmap(new PixelSize(320,210),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
        using var pixels = bitmap.Lock();
        var data = new byte[pixels.RowBytes*210];
        for (int y = 0; y < 210; y++)
            for (int x = 0; x < 320; x++)
            {
                bool light = ((x/18+y/18)%2 == 0) ^ inverted;
                int i = y*pixels.RowBytes+x*4;
                data[i] = light ? (byte)245 : (byte)135;
                data[i+1] = light ? (byte)230 : (byte)55;
                data[i+2] = light ? (byte)205 : (byte)15;
                data[i+3] = 255;
            }
        Marshal.Copy(data,0,pixels.Address,data.Length);
        return bitmap;
    }
}
