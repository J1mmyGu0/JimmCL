using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class MaterialChecks
{
    internal static void Run(Action<bool,string> require)
    {
        foreach (double scale in new[] { 1d,1.5d })
        {
            Check(scale,require);
            CheckOptics(scale,require);
        }
    }

    static void Check(double scale,Action<bool,string> require)
    {
        var label = new TextBlock { Text = "Glass / 玻璃", FontSize = 22, Foreground = Brushes.Black,
            Margin = new Thickness(16,12,0,0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        var card = new MyCard { Width = 180, Height = 120, Child = label };
        var root = new Grid { Children = { new Stripes(),card } };
        var window = new Window { Width = 260, Height = 180, Content = root };
        window.SetRenderScaling(scale);
        byte[] Capture(string name)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Missing material frame");
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
                using var output = File.Create(Path.Combine(folder,$"material-{name}-{scale * 100}.png"));
                frame.Save(output,new PngBitmapEncoderOptions());
            }
            using var pixels = frame.Lock();
            var bytes = new byte[pixels.RowBytes * frame.PixelSize.Height];
            Marshal.Copy(pixels.Address,bytes,0,bytes.Length);
            return bytes;
        }
        int At(double x,double y) => ((int)(y * scale) * (int)(260 * scale) + (int)(x * scale)) * 4;
        double Contrast(byte[] bytes)
        {
            var samples = Enumerable.Range(65,120).Select(x =>
            {
                int i = At(x,119);
                return (bytes[i] + bytes[i+1] + bytes[i+2]) / 3d;
            }).ToArray();
            return samples.Max() - samples.Min();
        }
        HashSet<int> TextCore(byte[] bytes)
        {
            var pixels = new HashSet<int>();
            for (double y = 45; y < 78; y += 1 / scale)
                for (double x = 56; x < 197; x += 1 / scale)
                {
                    int i = At(x,y);
                    if (bytes[i] == 0 && bytes[i+1] == 0 && bytes[i+2] == 0) pixels.Add(i);
                }
            return pixels;
        }
        int BlackText(byte[] bytes) => TextCore(bytes).Count;
        try
        {
            window.Show();
            var original = Capture("default");
            require(!card.GetVisualDescendants().OfType<MaterialSurface>().Any(),"default card keeps its existing surface");
            var options = new MaterialOptions { Kind = "glass", Opacity = .22, Blur = 0,
                CornerRadius = 16, BorderWidth = 0, Shadow = 0 };
            root.Resources["JimmCommunityMaterial"] = options;
            var sharp = Capture("clear");
            var material = card.GetVisualDescendants().OfType<MaterialSurface>().Single();
            require(!material.IsHitTestVisible && label.Opacity == 1 && label.Effect == null,
                "material neither captures input nor fades/blurs text");
            root.Resources["JimmCommunityMaterial"] = options with { Blur = 14 };
            var blurred = Capture("blur");
            double sharpContrast = Contrast(sharp), blurredContrast = Contrast(blurred);
            require(sharpContrast > 70 && blurredContrast < sharpContrast * .45,
                $"backdrop really blurs stripes at {scale}x: {sharpContrast:F1} -> {blurredContrast:F1}");
            // Antialiased glyph edges legitimately mix with the changed backdrop.
            // Fully covered ink pixels must remain exactly black at the same locations.
            require(BlackText(sharp) > 20 && TextCore(sharp).SetEquals(TextCore(blurred)),
                "glass changes the backdrop while text remains sharp and opaque");
            // The rounded top-left pixel lies outside the surface and keeps the pattern.
            int outside = At(41,31);
            require(sharp.AsSpan(outside,4).SequenceEqual(blurred.AsSpan(outside,4)),"rounded glass clips blur outside its bounds");

            foreach (var (name,variant) in new (string,MaterialOptions)[]
            {
                ("opacity",options with { Opacity = .8 }),
                ("tint",options with { Tint = .25 }),
                ("highlight",options with { Highlight = .8 }),
                ("grain",options with { Noise = .15 }),
                ("corners",options with { CornerRadius = 0 }),
                ("border",options with { BorderWidth = 3 }),
                ("shadow",options with { Shadow = 20 })
            })
            {
                card.ApplyMaterial(variant);
                var changed = Capture(name);
                require(!changed.SequenceEqual(sharp),"material editor control changes pixels: " + name);
                if (name == "grain")
                {
                    int painted = 0, sampled = 0;
                    for (double y = 90; y < 138; y += 1 / scale)
                        for (double x = 52; x < 208; x += 1 / scale)
                        {
                            int i = At(x,y);
                            sampled++;
                            if (!changed.AsSpan(i,3).SequenceEqual(sharp.AsSpan(i,3))) painted++;
                        }
                    require(painted > sampled * .97,"noise tiles cover the material without high-DPI blank seams");
                }
            }

            card.ApplyMaterial(options with { Blur = 8, Highlight = .7, Noise = .08, Tint = .12, BorderWidth = 1, Shadow = 12 });
            var detailed = Capture("styled");
            require(!detailed.SequenceEqual(blurred),"highlight, grain, tint, border and shadow change the render");
            root.Resources["JimmCommunityMaterial"] = options with { Opacity = 1 };
            require(!Capture("override").SequenceEqual(sharp),"preview material override remains independent of ancestor material");
            material.SetContrastPreview(true);
            var contrast = Capture("contrast");
            require(contrast[At(100,110)+2] == 255 &&
                material.GetVisualDescendants().All(visual => visual.BackdropEffect == null),
                "high contrast uses opaque white without backdrop blur");
            material.SetContrastPreview(null);
            card.ApplyMaterial(null);
            root.Resources.Remove("JimmCommunityMaterial");
            var restored = Capture("restored");
            require(!card.GetVisualDescendants().OfType<MaterialSurface>().Any() && label.Effect == null,
                "removing a theme restores default card without replacing its content");
            require(original.SequenceEqual(restored),"returning to a built-in theme restores original card pixels");
            Console.WriteLine($"Material {scale:0.0}x stripe contrast {sharpContrast:F1} -> {blurredContrast:F1}; black text pixels {BlackText(sharp)} -> {BlackText(blurred)}.");
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
    }

    static void CheckOptics(double scale,Action<bool,string> require)
    {
        var options = new MaterialOptions { Kind = "glass", Opacity = .27, Blur = 14,
            Highlight = .88, Tint = .02, CornerRadius = 26, BorderWidth = 1, Shadow = 16 };
        var shell = new MaterialSurface(options with { Opacity = .16, Blur = 5 },Color.Parse("#006FFF"))
            { Margin = new Thickness(12) };
        var play = new Button { Content = "Play / 启动游戏", Width = 180, Height = 42,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var heading = new TextBlock { Text = "Liquid glass / 流动光感", FontSize = 21, Foreground = Brushes.Black };
        var body = new StackPanel { Margin = new Thickness(22), Spacing = 13, Children =
        {
            heading,
            new TextBlock { Text = "Blue palette · clear controls", Foreground = Brushes.Black, FontSize = 14 },
            play
        } };
        var card = new MyCard { Width = 320, Height = 186, Child = body };
        card.ApplyMaterial(options);
        var root = new Grid { Children = { new GlassBackdrop(),shell,card } };
        root.Resources["JimmMotion"] = true;
        var window = new Window { Width = 480, Height = 300, Content = root };
        window.SetRenderScaling(scale);
        int clicked = 0;
        play.Click += (_,_) => clicked++;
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
            Pump();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Missing optical glass frame");
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
                using var output = File.Create(Path.Combine(folder,$"glass-{name}-{scale * 100}.png"));
                frame.Save(output,new PngBitmapEncoderOptions());
            }
            using var pixels = frame.Lock();
            var bytes = new byte[pixels.RowBytes * frame.PixelSize.Height];
            Marshal.Copy(pixels.Address,bytes,0,bytes.Length);
            return bytes;
        }
        int At(double x,double y) => ((int)(y * scale) * (int)(480 * scale) + (int)(x * scale)) * 4;
        double Difference(byte[] a,byte[] b,double left,double top,double width,double height)
        {
            double total = 0; int count = 0;
            for (double y = top; y < top+height; y += 1/scale)
                for (double x = left; x < left+width; x += 1/scale)
                {
                    int i = At(x,y);
                    total += Math.Abs(a[i]-b[i]) + Math.Abs(a[i+1]-b[i+1]) + Math.Abs(a[i+2]-b[i+2]);
                    count += 3;
                }
            return total/count;
        }
        try
        {
            window.Show();
            Pump();
            var cardSurface = card.GetVisualDescendants().OfType<MaterialSurface>().Single();
            require(shell.Children.Count == 2 && cardSurface.Children.Count == 2,"custom image blur uses only the blur and pane");
            window.MouseMove(new Point(24,22));
            var left = Capture("light-left");
            window.MouseMove(new Point(453,276));
            var right = Capture("light-right");
            require(left.SequenceEqual(right),"mouse movement never repaints glass highlights or the window");
            var textAt = heading.TranslatePoint(new Point(),window)!.Value;
            int black = 0, changed = 0;
            for (double y = textAt.Y; y < textAt.Y + heading.Bounds.Height; y += 1/scale)
                for (double x = textAt.X; x < textAt.X + heading.Bounds.Width; x += 1/scale)
                {
                    int i = At(x,y);
                    if (left[i] == 0 && left[i+1] == 0 && left[i+2] == 0)
                    {
                        black++;
                        if (right[i] != 0 || right[i+1] != 0 || right[i+2] != 0) changed++;
                    }
                }
            require(black > 20 && changed == 0,"moving optics preserve fully opaque, sharp foreground glyphs");
            var target = play.TranslatePoint(new Point(play.Bounds.Width/2,play.Bounds.Height/2),window)!.Value;
            window.MouseMove(target);
            window.MouseDown(target,MouseButton.Left);
            window.MouseUp(target,MouseButton.Left);
            require(clicked == 1,"glass layers leave the original button hit target operational");

            root.Resources["JimmMotion"] = false;
            window.MouseMove(new Point(24,22));
            var disabled = Capture("motion-disabled");
            window.MouseMove(new Point(453,276));
            require(disabled.SequenceEqual(Capture("motion-disabled-after-pointer")),
                "disabled animations keep a fixed glass highlight under pointer movement");
            root.Resources["JimmMotion"] = true;
            shell.SetContrastPreview(true);
            cardSurface.SetContrastPreview(true);
            window.MouseMove(new Point(24,22));
            var contrast = Capture("contrast");
            window.MouseMove(new Point(453,276));
            require(contrast.SequenceEqual(Capture("contrast-after-pointer")),
                "high contrast removes dynamic optics and keeps a static opaque surface");
            shell.SetContrastPreview(null);
            cardSurface.SetContrastPreview(null);
            var idle = Capture("idle");
            require(idle.SequenceEqual(Capture("idle-repeat")),"idle glass keeps a stable frame without autonomous light motion");
            root.Children.Remove(shell);
            require(!shell.IsAttachedToVisualTree() && cardSurface.IsAttachedToVisualTree(),"window material detaches independently");
            card.ApplyMaterial(null);
            require(!cardSurface.IsAttachedToVisualTree(),"card surface detaches cleanly");
            Console.WriteLine($"Optical glass {scale:0.0}x edge shift {Difference(left,right,95,58,290,5):F2}; foreground ink {black} unchanged.");
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
    }

    sealed class GlassBackdrop : Control
    {
        readonly IBrush background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0,0,RelativeUnit.Relative),
            EndPoint = new RelativePoint(1,1,RelativeUnit.Relative),
            GradientStops = [new(Color.Parse("#D9F2FF"),0),new(Color.Parse("#2478D4"),.44),new(Color.Parse("#A9D5F6"),1)]
        };
        public override void Render(DrawingContext context)
        {
            context.DrawRectangle(background,null,new Rect(Bounds.Size));
            context.DrawEllipse(Brush.Parse("#3058B7"),null,new Point(75,255),165,135);
            context.DrawEllipse(Brush.Parse("#E1F7FF"),null,new Point(410,40),135,80);
            context.DrawLine(new Pen(Brush.Parse("#8EEBFF"),12),new Point(-30,90),new Point(440,280));
        }
    }

    sealed class Stripes : Control
    {
        public override void Render(DrawingContext context)
        {
            for (int x = 0; x < Bounds.Width; x += 6)
                context.DrawRectangle((x / 6) % 2 == 0 ? Brush.Parse("#1554AA") : Brush.Parse("#D9EBFF"),null,
                    new Rect(x,0,6,Bounds.Height));
        }
    }
}
