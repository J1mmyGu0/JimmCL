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
    private static readonly IBrush DefaultGrey = Brush.Parse("#6E7783");
    public static IBrush Grey => Application.Current?.Resources["JimmSecondaryText"] as IBrush ?? DefaultGrey;
    private static readonly IBrush DefaultInk = Brush.Parse("#2F323B");
    public static IBrush Ink => Application.Current?.Resources["ColorBrush1"] as IBrush ?? DefaultInk;
    private static readonly Dictionary<string, Bitmap> Art = new();
    private static Bitmap? ArtFor(string path)
    {
        if (!Art.TryGetValue(path, out var image))
        {
            string file = Path.Combine(AppContext.BaseDirectory, "Images", path + ".png");
            try { if (File.Exists(file)) Art[path] = image = new Bitmap(file); }
            catch (Exception) { /* A missing optional image must not block downloads. */ }
        }
        return image;
    }
    public static Image Icon(string path, int size = 32)
    {
        var control = new Image
        {
            Source = ArtFor(path), Width = size, Height = size, Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapInterpolationMode(control, BitmapInterpolationMode.HighQuality);
        return control;
    }
    public static void SetIcon(Image control, string path) => control.Source = ArtFor(path);

    public static TextBlock Caption(string text, double size = 13, bool muted = false)
    {
        var label = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        if (muted) label.Foreground = Grey;
        return label;
    }

    // Adapted from WPF MyHint.xaml(.vb) / PCL-CE MyHint.cs: a left 3px accent bar
    // with the WPF red/yellow fill and text colours for install warnings and
    // the live instance-name validation result.
    public static TextBlock HintText(string text = "") => new()
    {
        Text = text, FontSize = 13, LineHeight = 16, TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };
    public static Border Hint(TextBlock label, bool yellow = false)
    {
        label.Foreground = Brush.Parse(yellow ? "#D86C00" : "#BF0B0B");
        return new Border
        {
            Background = Brush.Parse(yellow ? "#FFEBD7" : "#FFDDDF"),
            BorderBrush = Brush.Parse(yellow ? "#F57A00" : "#D82929"),
            BorderThickness = new Thickness(3, 0, 0, 0),
            CornerRadius = new CornerRadius(2), Child = label,
            Padding = new Thickness(12, 9, 12, 8)
        };
    }

    // Version gates mirror WPF PageDownloadInstall: Forge blocks OptiFine on
    // 1.13-1.14.3, Fabric blocks it after 1.20.4, and 1.14-1.15 (drop 140-150)
    // disables OptiFabric in favour of manual OptiFabric Origins.
    public static bool IsForgeOptiFineBlocked(string version) =>
        Version.TryParse(version, out var v) && v >= new Version(1, 13) && v <= new Version(1, 14, 3);
    public static bool IsFabricOptiFineBlocked(string version) =>
        Version.TryParse(version, out var v) && v > new Version(1, 20, 4);
    public static bool IsOptiFabricOldRange(int drop) => drop is >= 140 and <= 150;
    public static int VersionDrop(string version, DateTimeOffset released = default)
    {
        if (Version.TryParse(version, out var parsed) && parsed.Major == 1)
            return parsed.Minor * 10;
        if (version.Length >= 4 && char.IsDigit(version[0]) && char.IsDigit(version[1]) && version[2] == 'w' &&
            int.TryParse(version.AsSpan(0, 2), out int year) && int.TryParse(version.AsSpan(3, 2), out int week))
        {
            if (year >= 20) return 160;
            if (year == 19) return week >= 42 ? 150 : 140;
            if (year == 18 && week >= 43) return 140;
        }
        if (released != default)
        {
            var time = released.UtcDateTime;
            if (time >= new DateTime(2020, 6, 23)) return 160;
            if (time >= new DateTime(2019, 12, 10)) return 150;
            if (time >= new DateTime(2019, 4, 23)) return 140;
            if (time >= new DateTime(2018, 10, 24)) return 130;
        }
        return 0;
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
        button.Classes.Add("surface");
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
        private Control? headerIcon;
        private Button? undo;
        private Action? restore;
        private Grid? compare;
        private TextBlock? previous, proposed;
        private readonly string? art;
        public bool Open => View.IsExpanded;
        public Control? ClearButton => View.ClearButton;
        public bool CanExpand
        {
            get => View.CanExpand;
            set
            {
                View.CanExpand = value;
                if (!value && editing && headerIcon?.IsVisible != true)
                    Detail.Foreground = Brush.Parse("#A8A8A8");
            }
        }
        private readonly bool editing;

        public Fold(string title, Action<StackPanel> populate, string? icon = null, Action? clear = null,
            string? clearTip = null, bool editing = false)
        {
            this.editing = editing;
            var body = Content();
            art = icon;
            Control caption;
            if (icon == null) caption = Detail;
            else
            {
                headerIcon = Icon(icon, 18);
                headerIcon.HorizontalAlignment = HorizontalAlignment.Left;
                headerIcon.Margin = new Thickness(0, 0, 7, 0);
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
                header.Children.Add(headerIcon);
                Grid.SetColumn(Detail, 1);
                header.Children.Add(Detail);
                caption = header;
            }
            View = MyCard.Collapsible(title, body, caption, () => populate(body), clear, clearTip,
                icon == null ? null : 103, swapLogoRight: editing);
            if (editing && View.ClearButton is { } button)
            {
                button.Background = Brushes.Transparent;
                if (button.Content is Control glyph) glyph.Opacity = .75;
            }
        }
        public void Expand(bool expanded) => View.Expand(expanded);
        // PageDownloadModify.ShowComparison keeps the original component visible
        // even after removal, with a separate single-step restore action.
        public void Compare(string? from, string? to, string none, string remove, string tooltip, Action? restoreOriginal)
        {
            if (from == to)
            {
                if (compare != null) compare.IsVisible = false;
                if (undo != null) undo.IsVisible = false;
                Detail.IsVisible = true;
                return;
            }
            if (compare == null)
            {
                previous = Caption("", 13, true);
                proposed = Caption("", 13);
                var left = Icon(art!, 18);
                var right = Icon(art!, 18);
                var arrow = Glyph("M1,7 H15 M10,2 L15,7 10,12", 14, 10);
                compare = Line("Auto,*,34,Auto,*", left, previous, arrow, right, proposed);
                foreach (var item in new[] { left, right }) item.Margin = new Thickness(0, 0, 7, 0);
                ((Grid)Detail.Parent!).Children.Add(compare);
                Grid.SetColumn(compare, 1);
                var icon = Glyph("M5,2 L1,6 5,10 M1,6 H9 A4,4 0 1 1 9,14 H4", 13, 12);
                undo = Surface(icon, () => restore?.Invoke());
                undo.Name = "BtnComponentRestore";
                undo.Width = undo.Height = 30;
                undo.CornerRadius = new CornerRadius(15);
                undo.HorizontalAlignment = HorizontalAlignment.Right;
                undo.VerticalAlignment = VerticalAlignment.Top;
                ToolTip.SetTip(undo, tooltip);
                View.Children.Add(undo);
            }
            restore = restoreOriginal;
            bool canRestore = restoreOriginal != null;
            previous!.Text = from ?? none;
            proposed!.Text = to ?? remove;
            previous.TextTrimming = proposed.TextTrimming = TextTrimming.CharacterEllipsis;
            compare.Children[0].IsVisible = from != null;
            compare.Children[3].IsVisible = to != null;
            bool hasClear = ClearButton?.IsVisible == true;
            compare.Margin = new Thickness(0, 0, (hasClear ? 30 : 0) + (canRestore ? 30 : 0) + 8, 0);
            compare.IsVisible = true;
            Detail.IsVisible = false;
            if (headerIcon != null) headerIcon.IsVisible = false;
            undo!.IsVisible = canRestore;
            undo.Margin = new Thickness(0, 5, hasClear ? 62 : 32, 0);
        }
        public void SetSelected(bool selected)
        {
            Detail.Foreground = selected ? Ink : Grey;
            if (headerIcon != null) headerIcon.IsVisible = selected;
            if (View.ClearButton != null) View.ClearButton.IsVisible = selected;
        }
    }

    // WPF render lists in full without a "show more" row.
    public static void RenderAll<T>(StackPanel content, IReadOnlyList<T> items, Func<T, Control> render)
    {
        foreach (var item in items) content.Children.Add(render(item));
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
