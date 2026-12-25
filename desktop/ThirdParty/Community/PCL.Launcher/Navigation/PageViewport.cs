// PCL-Community/PCL-CE, Apache-2.0. See NOTICE.md for changes.
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace JimmCL.Desktop.Navigation;

internal sealed class PageViewport : Control
{
    private readonly HashSet<Control> _retained = [];

    public void Prepare(Control page)
    {
        if (page.Parent is not null) return;
        LogicalChildren.Add(page);
        _retained.Add(page);
        foreach (var child in page.GetLogicalDescendants())
            if (child is Control control and (ComboBox or TextBox))
                control.ApplyTemplate();
    }

    // A page evicted from the JimmCL cache must no longer be a logical child.
    public void ReleaseUnused(IEnumerable<Control> pages)
    {
        foreach (var page in _retained.Except(pages).ToArray())
        {
            _retained.Remove(page);
            if (!ReferenceEquals(Content, page)) LogicalChildren.Remove(page);
        }
    }

    public Control? Content
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            if (field is not null)
            {
                VisualChildren.Remove(field);
                if (!_retained.Contains(field))
                    LogicalChildren.Remove(field);
            }

            field = value;
            if (value is not null)
            {
                if (!_retained.Contains(value))
                    LogicalChildren.Add(value);
                VisualChildren.Add(value);
            }

            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Content?.Measure(availableSize);
        return Content?.DesiredSize ?? default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Content?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}