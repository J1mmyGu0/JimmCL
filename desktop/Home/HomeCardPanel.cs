using Avalonia;
using Avalonia.Controls;

namespace JimmCL.Desktop;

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
