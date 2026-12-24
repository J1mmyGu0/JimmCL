using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Controls.Shapes;
using Path = System.IO.Path;

namespace JimmCL.Desktop.ResourcesUi;

// Layout shared by the original game's release cards and the resource file list.
internal static class DownloadStyle
{
    public static readonly IBrush Grey = Brush.Parse("#6E7783");
    private static readonly Dictionary<string, Bitmap> Art = new();
    public static Image Icon(string path, int size = 32)
    {
        if (!Art.TryGetValue(path, out var image))
        {
            string file = Path.Combine(AppContext.BaseDirectory, "Images", path + ".png");
            try { if (File.Exists(file)) Art[path] = image = new Bitmap(file); }
            catch (Exception) { /* A missing optional image must not block downloads. */ }
        }
        var control = new Image { Source = image, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        if (path.StartsWith("Blocks/")) RenderOptions.SetBitmapInterpolationMode(control, BitmapInterpolationMode.None);
        return control;
    }

    public static TextBlock Caption(string text, double size = 13, bool muted = false)
    {
        var label = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        if (muted) label.Foreground = Grey;
        return label;
    }

    public static Grid Line(string columns, params Control[] elements)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        for (int i = 0; i < elements.Length; i++)
        {
            Grid.SetColumn(elements[i], i);
            grid.Children.Add(elements[i]);
        }
        return grid;
    }

    public static Button Surface(Control child, Action action)
    {
        var button = new Button { Content = child, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            BorderThickness = new Thickness(0), Padding = new Thickness(0), MinHeight = 0, Margin = new Thickness(0) };
        button.Classes.Add("flat");
        button.Click += (_, _) => action();
        return button;
    }

    public static Button Item(string icon, string title, string subtitle, Action action)
    {
        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Caption(title, 14));
        if (!string.IsNullOrEmpty(subtitle)) text.Children.Add(Caption(subtitle, 12, true));
        var content = Line("46,*", Icon(icon, subtitle == "" ? 20 : 32), text);
        content.Margin = new Thickness(3, 0, 8, 0);
        var button = Surface(content, action);
        button.Height = subtitle == "" ? 36 : 48;
        ToolTip.SetTip(button, subtitle == "" ? title : title + "\n" + subtitle);
        return button;
    }

    public static MyCard Card(Control content, Thickness? padding = null) => new()
    {
        Child = content, Padding = padding ?? new Thickness(15)
    };

    public static StackPanel Sheet() => new() { Spacing = 15, Margin = new Thickness(25, 15, 25, 25) };

    public static StackPanel Content() => new() { Margin = new Thickness(20, 0, 18, 15) };

    public static Avalonia.Controls.Shapes.Path Glyph(string data, double width, double height) => new()
    {
        Data = StreamGeometry.Parse(data), Width = width, Height = height, Stretch = Stretch.Fill,
        StrokeThickness = 1.5, Stroke = Grey, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    internal sealed class Fold
    {
        public readonly MyCard View;
        public readonly TextBlock Detail = Caption("", 13, true);
        public bool Open => View.IsExpanded;

        public Fold(string title, Action<StackPanel> populate, string? icon = null)
        {
            var body = Content();
            Control caption = icon == null ? Detail : Line("26,*",Icon(icon,18),Detail);
            View = MyCard.Collapsible(title,body,caption,() => populate(body));
        }
        public void Expand(bool expanded) => View.Expand(expanded);
    }

    // Expand large collections a page at a time so collapsed sections create no rows.
    public static void Fill<T>(StackPanel content, IReadOnlyList<T> items, Func<T, Control> render, string more)
    {
        int cursor = 0;
        void Append()
        {
            int end = Math.Min(items.Count, cursor + 45);
            for (; cursor < end; cursor++) content.Children.Add(render(items[cursor]));
            if (cursor == items.Count) return;
            var button = new Button { HorizontalAlignment = HorizontalAlignment.Center,
                Content = $"{more}  ({cursor}/{items.Count})", Margin = new Thickness(0, 6, 0, 0) };
            button.Click += (_, _) => { content.Children.Remove(button); Append(); };
            content.Children.Add(button);
        }
        Append();
    }
}
