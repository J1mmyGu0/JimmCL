// Adapted from PCL-Community/PCL-CE, Apache-2.0. See NOTICE.md for changes.
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace JimmCL.Desktop.Navigation;

/// <summary>分段控件中的一个内容项。</summary>
public sealed class SegmentedItem : Border
{
    public SegmentedItem()
    {
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
    }
}
