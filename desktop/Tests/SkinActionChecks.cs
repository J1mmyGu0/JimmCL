using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Skins;

internal static class SkinActionChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        // Render the real detail controls directly. The browse page would start
        // an online search on attachment. No account or action is invoked here.
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        var wardrobe = new WardrobeView(ctx, new(ctx), new(ctx), new(ctx));
        var entry = new LittleSkinEntry(1, "Alex", "Demo", 1, 87294, SkinModel.Slim);
        var skin = SkinImage.Decode(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "Skins", "Alex.png")));
        var preview = new SkinTexture(336, 280, SkinImage.RenderPixels(skin, true));
        var face = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++)
            Array.Copy(skin.Pixels, ((8 + y) * skin.Width + 8) * 4, face, y * 32, 32);
        var body = wardrobe.BuildRemoteDetail(entry, preview, new SkinTexture(8, 8, face));
        var page = new ScrollViewer { Content = new Border { Child = body }, Padding = new Thickness(25) };
        void Wait(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 3500) pump(12);
            require(ready(), $"skin detail navigation at {scale}x");
            pump(motion ? 560 : 30);
        }
        var away = new Point(w.Width / 2, 32);
        w.MouseMove(away);
        w.ShowDetail(entry.Name, page);
        Wait(() => w.IsCurrentDetail(page, out var changing) && !changing);
        var buttons = body.GetVisualDescendants().OfType<Button>().ToArray();
        var apply = buttons.Single(b => b.Content as string == "应用皮肤");
        Color Theme(string key) => ((ISolidColorBrush)Application.Current!.Resources[key]!).Color;
        static bool Matches(Button button, Color expected) =>
            button.Foreground is ISolidColorBrush fg && fg.Color == expected;
        var idle = Theme("ColorBrush1");
        var stroke = Color.Parse("#E3E6EC");
        var blue = Theme("JimmBlue");
        require(buttons.Length == 5 && buttons.All(b => Matches(b, idle) &&
            b.BorderBrush is ISolidColorBrush border && border.Color == stroke), "skin action highlighted at rest");
        capture("skin-idle");
        w.MouseMove(apply.TranslatePoint(new Point(apply.Bounds.Width / 2, apply.Bounds.Height / 2), w)!.Value);
        pump(motion ? 180 : 30);
        require(apply.IsPointerOver && idle != blue && buttons.All(b => Matches(b, b == apply ? blue : idle)) &&
            apply.BorderBrush is ISolidColorBrush hoverBorder && hoverBorder.Color != stroke,
            "only the hovered skin action should turn accent-colored");
        capture("skin-hover");
        w.MouseMove(away);
        pump(motion ? 180 : 30);
        require(!apply.IsPointerOver && Matches(apply, idle) &&
            apply.BorderBrush is ISolidColorBrush restBorder && restBorder.Color == stroke,
            "skin action stayed highlighted after pointer exit");
        capture("skin-exit");
        w.Back();
        Wait(() => !page.IsAttachedToVisualTree() && w.GetVisualDescendants().OfType<Button>()
            .Any(b => b.IsEffectivelyVisible && b.Content as string == "版本选择"));
    }
}
