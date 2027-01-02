using Avalonia;
using Avalonia.Controls;

namespace JimmCL.Desktop;

internal sealed class HomeCardPanel : Panel
{
    internal double Gap { get; set; } = 15;
    internal int Columns { get; set; } = 1;
    int CountColumns(double width) => Columns == 2 && width >= 520 ? 2 : 1;
    internal int ColumnCount => CountColumns(Bounds.Width);
    internal static bool FullRow(Control card) => card.Tag is HomeCardSpec { Kind: "simple-home" };

    // Move the layout slots without reparenting the captured control or
    // changing the persisted list while the pointer is still down.
    List<Control>? order;
    Control? lifted;
    double liftedHeight;
    internal bool Reordering => order != null;
    internal Action<Control,Point>? Repositioned;
    internal void Place(Control card,int index)
    {
        if (lifted != card) liftedHeight = card.Bounds.Height;
        lifted = card;
        order = Children.ToList();
        order.Remove(card);
        order.Insert(index,card);
        InvalidateMeasure();
    }
    internal void EndReorder()
    {
        lifted = null;
        order = null;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size size) => LayoutCards(size.Width,false);
    protected override Size ArrangeOverride(Size size)
    {
        LayoutCards(size.Width,true);
        return size;
    }

    Size LayoutCards(double width,bool arrange)
    {
        int columns = CountColumns(width);
        if (!double.IsFinite(width)) width = columns * 500 + (columns - 1) * Gap;
        double column = Math.Max(0,(width - Gap * (columns - 1)) / columns);
        IReadOnlyList<Control> items = order != null && order.Count == Children.Count ? order : Children;
        double y = 0;
        for (int i = 0; i < items.Count;)
        {
            bool wide = columns == 1 || FullRow(items[i]);
            int count = !wide && i + 1 < items.Count && !FullRow(items[i+1]) ? 2 : 1;
            double w = wide ? width : column;
            double h = 0;
            if (i != 0) y += Gap;
            for (int j = i; j < i + count; j++)
            {
                if (!arrange) items[j].Measure(new Size(w,double.PositiveInfinity));
                h = Math.Max(h,items[j].DesiredSize.Height);
            }
            if (arrange)
            {
                for (int j = i; j < i + count; j++)
                {
                    var card = items[j];
                    var from = card.Bounds.Position;
                    // Reserve the new row, but keep the card being held at
                    // its pickup size until it is released.
                    card.Arrange(new Rect((j-i)*(w+Gap),y,w,card == lifted ? liftedHeight : h));
                    if (card.Bounds.Position != from) Repositioned?.Invoke(card,from);
                }
            }
            y += h;
            i += count;
        }
        return new Size(width,y);
    }

    // Inserting a card from the picker uses the nearest gap, while an
    // existing home card can be dropped directly onto another card's slot.
    internal int DropIndex(Point point)
    {
        for (int i = 0; i < Children.Count; i++)
        {
            var b = Children[i].Bounds;
            if (point.Y < b.Top) return i;
            if (point.Y < b.Bottom && (ColumnCount == 1 || FullRow(Children[i])
                ? point.Y < b.Center.Y : point.X < b.Center.X)) return i;
        }
        return Children.Count;
    }
}
