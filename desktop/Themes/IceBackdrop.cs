using Avalonia;
using Avalonia.Media;

namespace JimmCL.Desktop.Themes;

// Scalable glass demo background. All colors are tints of the current blue.
internal static class IceBackdrop
{
    internal static DrawingBrush Create(int palette)
    {
        var blue = ((ISolidColorBrush)ThemeLayout.Brush("accent", palette)).Color;
        Color Tint(double amount)
        {
            byte Channel(byte value) => (byte)Math.Round(255 - (255 - value) * amount);
            return Color.FromRgb(Channel(blue.R), Channel(blue.G), Channel(blue.B));
        }
        var drawing = new DrawingGroup();
        void Band(string path, double x, double y, params (double Stop, double Amount)[] stops)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(x < 0 ? 1 : 0, y < 0 ? 1 : 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(x < 0 ? 1 + x : x, y < 0 ? 1 + y : y, RelativeUnit.Relative)
            };
            foreach (var (stop, amount) in stops) brush.GradientStops.Add(new GradientStop(Tint(amount),stop));
            drawing.Children.Add(new GeometryDrawing { Geometry = Geometry.Parse(path), Brush = brush });
        }
        Band("M0,0 H1200 V720 H0 Z", .9, .45, (0,.24),(.34,.055),(.62,.19),(1,.53));
        Band("M0,555 C470,530 620,30 1200,90 V720 H0 Z", .26, 1, (0,.68),(.25,.37),(.58,.09),(1,.34));
        Band("M0,532 C450,522 650,32 1200,90 C635,63 506,542 0,596 Z", 1, -.5, (0,.35),(.20,.04),(.51,.23),(.78,.02),(1,.4));
        Band("M170,720 C641,560 723,187 1200,125 V720 Z", .56, .73, (0,.21),(.29,.04),(.54,.48),(.82,.71),(1,.33));
        Band("M0,363 C347,300 452,690 1200,422 V720 H0 Z", 1, .1, (0,.40),(.25,.1),(.62,.21),(.86,.36),(1,.14));
        Band("M0,363 C347,300 452,690 1200,422 C473,745 146,290 0,383 Z", 1, 0, (0,.14),(.29,.28),(.59,.025),(1,.57));
        Band("M0,395 C253,307 565,810 1200,555 V720 H0 Z", .85, -.45, (0,.59),(.25,.32),(.46,.08),(.83,.46),(1,.15));
        return new DrawingBrush { Drawing = drawing, Stretch = Stretch.Fill };
    }
}
