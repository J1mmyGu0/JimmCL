using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace JimmCL.Desktop.Themes;

// Theme authors compose real launcher controls through named slots. Descriptors
// cannot instantiate CLR types, bind private account data, or execute scripts.
internal static class ThemeLayout
{
    internal static readonly HashSet<string> Routes = ["home","instances","instance","mods","accounts","activity","online-tasks",
        "install","horizon","lunar","browse","horizon-mod","pack","datapack","resourcepack","shader","world","plugin","skins",
        "friends","rooms","servers","settings","link-settings","appearance","system","language","updates","help","about","tools","migration"];
    public static void Validate(LayoutNode? root, params string[] requiredSlots)
    {
        if (root == null) return;
        var slots = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        void Visit(LayoutNode n, int depth)
        {
            if (n == null || ++count > 128 || depth > 12) throw new InvalidDataException("Layout exceeds 128 nodes or 12 levels.");
            if (n.Kind is not ("grid" or "stack" or "border" or "text" or "slot" or "button" or "image"))
                throw new InvalidDataException("Unknown layout node: " + n.Kind);
            foreach (double? number in new[] { n.Width, n.Height })
                if (number is { } v && (!double.IsFinite(v) || v < 24 || v > 2400)) throw new InvalidDataException("Layout dimensions must be 24–2400.");
            if (!double.IsFinite(n.Gap) || n.Gap < 0 || n.Gap > 80 || !double.IsFinite(n.FontSize) || n.FontSize < 8 || n.FontSize > 96)
                throw new InvalidDataException("Invalid layout spacing or font size.");
            if (n.Row < 0 || n.Column < 0 || n.Row > 15 || n.Column > 15 || n.RowSpan < 1 || n.ColumnSpan < 1 || n.RowSpan > 16 || n.ColumnSpan > 16 || n.Row + n.RowSpan > 16 || n.Column + n.ColumnSpan > 16)
                throw new InvalidDataException("Grid positions must fit within 16 rows and columns.");
            _ = Spacing(n.Margin); _ = Spacing(n.Padding);
            if (n.Align is not ("stretch" or "left" or "center" or "right")) throw new InvalidDataException("Invalid layout alignment.");
            if (n.Orientation is not ("vertical" or "horizontal")) throw new InvalidDataException("Invalid stack orientation.");
            if (n.Ink is not ("text" or "accent" or "muted" or "surface" or "white" or "transparent")) throw new InvalidDataException("Use a named palette token for Ink.");
            if (n.Text == null || n.Text.Length > 2048 || n.Children == null) throw new InvalidDataException("Invalid layout text or children.");
            if (n.Kind == "grid") { _ = Columns(n.Columns); _ = Rows(n.Rows); }
            if (n.Kind is "text" or "slot" or "button" or "image" && n.Children.Count != 0) throw new InvalidDataException("Leaf nodes cannot have children.");
            if (n.Kind == "border" && n.Children.Count > 1) throw new InvalidDataException("A border has one child; put multiple controls in a grid or stack.");
            if (n.Kind == "slot" && (!requiredSlots.Contains(n.Slot) || !slots.Add(n.Slot))) throw new InvalidDataException("Unknown or duplicate slot: " + n.Slot);
            if (n.Kind == "button" && !Routes.Contains(n.Target)) throw new InvalidDataException("Unknown navigation target: " + n.Target);
            if (n.Kind == "image" && (n.Asset == null || !n.Asset.StartsWith("assets/", StringComparison.Ordinal) || n.Asset.Contains("..") || n.Asset.Contains('\\') || n.Asset.Contains(':')))
                throw new InvalidDataException("Images must reference an assets/ entry in the layout package.");
            foreach (var child in n.Children) Visit(child, depth + 1);
        }
        Visit(root, 0);
        if (!slots.SetEquals(requiredSlots)) throw new InvalidDataException("Required slots: " + string.Join(", ", requiredSlots));
    }

    internal static Thickness Spacing(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 80) throw new InvalidDataException("Invalid spacing.");
        var parts = value.Split(',').Select(x => double.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToArray();
        if (parts.Length is not (1 or 2 or 4) || parts.Any(x => !double.IsFinite(x) || x < 0 || x > 120)) throw new InvalidDataException("Spacing accepts 1, 2 or 4 nonnegative values up to 120.");
        return parts.Length == 1 ? new(parts[0]) : parts.Length == 2 ? new(parts[0], parts[1]) : new(parts[0], parts[1], parts[2], parts[3]);
    }
    static string Definitions(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "*";
        var cells = text.Split(',');
        if (cells.Length > 16) throw new InvalidDataException("At most 16 grid tracks are supported.");
        foreach (string cell in cells)
        {
            string token = cell.Trim();
            if (token.Equals("auto", StringComparison.OrdinalIgnoreCase) || token == "*") continue;
            if (token.EndsWith('*')) token = token[..^1];
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n) || n <= 0 || n > 2400)
                throw new InvalidDataException("Invalid grid track: " + cell);
        }
        return text;
    }
    static ColumnDefinitions Columns(string value) => new(Definitions(value));
    static RowDefinitions Rows(string value) => new(Definitions(value));
    internal static IBrush Brush(string token, int theme) => token switch
    {
        "accent" => new SolidColorBrush(Color.Parse(theme == 0 ? "#127AE1" : "#2B4BAD")),
        "muted" => new SolidColorBrush(Color.Parse("#667085")),
        "surface" or "white" => Brushes.White, "transparent" => Brushes.Transparent,
        _ => new SolidColorBrush(Color.Parse("#2F323B"))
    };
    internal static Control Build(LayoutNode node, IReadOnlyDictionary<string, Control> slots, int theme,
        Action<string> navigate, Func<string, Bitmap?> image, MaterialOptions material)
    {
        Control BuildNode(LayoutNode n)
        {
            Control control;
            switch (n.Kind)
            {
                case "slot":
                    control = slots[n.Slot];
                    // Keep constraints on the native interactive control intact.
                    control = new Border { Child = control };
                    break;
                case "grid":
                    var grid = new Grid { ColumnDefinitions = Columns(n.Columns), RowDefinitions = Rows(n.Rows) };
                    foreach (var child in n.Children) grid.Children.Add(BuildNode(child));
                    control = grid; break;
                case "stack":
                    var stack = new StackPanel { Orientation = n.Orientation == "horizontal" ? Orientation.Horizontal : Orientation.Vertical, Spacing = n.Gap };
                    foreach (var child in n.Children) stack.Children.Add(BuildNode(child));
                    control = stack; break;
                case "border":
                    var card = new MyCard { Padding = Spacing(n.Padding) };
                    card.ApplyMaterial(n.Material ?? material);
                    if (n.Children.Count != 0) card.Child = BuildNode(n.Children[0]);
                    control = card; break;
                case "button":
                    var button = new Button { Content = n.Text, FontSize = n.FontSize, Padding = Spacing(n.Padding) };
                    button.Classes.Add("primary"); button.Click += (_, _) => navigate(n.Target); control = button; break;
                case "image":
                    Bitmap? bitmap = null;
                    var picture = new Image { Stretch = Stretch.UniformToFill };
                    picture.DetachedFromVisualTree += (_, _) => { picture.Source = null; bitmap?.Dispose(); };
                    picture.AttachedToVisualTree += (_, _) => { if (picture.Source == null) picture.Source = bitmap = image(n.Asset); };
                    control = picture; break;
                default:
                    control = new TextBlock { Text = n.Text, FontSize = n.FontSize, Foreground = Brush(n.Ink, theme), TextWrapping = TextWrapping.Wrap };
                    break;
            }
            control.Margin = Spacing(n.Margin);
            if (n.Width is { } width) control.Width = width;
            if (n.Height is { } height) control.Height = height;
            control.HorizontalAlignment = n.Align switch { "left" => HorizontalAlignment.Left, "right" => HorizontalAlignment.Right, "center" => HorizontalAlignment.Center, _ => HorizontalAlignment.Stretch };
            Grid.SetRow(control, n.Row); Grid.SetColumn(control, n.Column); Grid.SetRowSpan(control, n.RowSpan); Grid.SetColumnSpan(control, n.ColumnSpan);
            return control;
        }
        return BuildNode(node);
    }
}

// Row-major two-column layout keeps card order stable, including drag and keys.
internal sealed class HomeCardPanel : Panel
{
    internal double Gap { get; set; } = 15;
    internal int Columns { get; set; } = 1;
    int CountColumns(double width) => Columns == 2 && width >= 520 ? 2 : 1;
    internal int ColumnCount => CountColumns(Bounds.Width);
    protected override Size MeasureOverride(Size size)
    {
        int columns = CountColumns(size.Width);
        double width = double.IsFinite(size.Width) ? Math.Max(0, (size.Width - Gap * (columns - 1)) / columns) : 500;
        double height = 0;
        for (int i = 0; i < Children.Count; i += columns)
        {
            double row = 0;
            for (int j = i; j < Math.Min(i + columns, Children.Count); j++)
            { Children[j].Measure(new Size(width, double.PositiveInfinity)); row = Math.Max(row, Children[j].DesiredSize.Height); }
            height += row + (i > 0 ? Gap : 0);
        }
        return new Size(double.IsFinite(size.Width) ? size.Width : columns * width + (columns - 1) * Gap, height);
    }
    protected override Size ArrangeOverride(Size size)
    {
        int columns = CountColumns(size.Width);
        double width = Math.Max(0, (size.Width - Gap * (columns - 1)) / columns), y = 0;
        for (int i = 0; i < Children.Count; i += columns)
        {
            double row = Children.Skip(i).Take(columns).Max(c => c.DesiredSize.Height);
            for (int j = i; j < Math.Min(i + columns, Children.Count); j++) Children[j].Arrange(new Rect((j - i) * (width + Gap), y, width, row));
            y += row + Gap;
        }
        return size;
    }
    internal int DropIndex(Point point)
    {
        for (int i = 0; i < Children.Count; i++)
        {
            var b = Children[i].Bounds;
            if (point.Y < b.Top) return i;
            if (point.Y < b.Bottom && (CountColumns(Bounds.Width) == 1 ? point.Y < b.Center.Y : point.X < b.Center.X)) return i;
        }
        return Children.Count;
    }
}
