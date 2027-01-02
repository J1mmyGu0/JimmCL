using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;

namespace JimmCL.Desktop.Navigation;

/// <summary>
/// Gives string tooltips a TextBlock whose wrapping is chosen from its measured
/// natural width. Fluent's default string template always wraps, and Avalonia's
/// Win32 popup width truncation at fractional scaling can then push the final
/// glyph or word into a clipped second line (AvaloniaUI/Avalonia#23042 and
/// #22493). Short hints stay NoWrap; only text too long for 320 DIP wraps.
/// </summary>
internal sealed class TooltipContentTemplate : IDataTemplate
{
    public bool Match(object? data) => true;

    public Control? Build(object? parameter) => parameter switch
    {
        null => null,
        Control control => control,
        string text => new TooltipText(text),
        _ => new TooltipText(parameter.ToString() ?? "")
    };
}

internal sealed class TooltipText : TextBlock
{
    // Fluent's ToolTip ContentPresenter caps its content at 320 DIP.
    // Keep that fallback for a first measure that offers infinite width.
    const double DefaultTooltipWidth = 320;
    double naturalWidth = double.NaN;
    bool wrappingChosen;

    internal TooltipText(string text)
    {
        Text = text;
        TextWrapping = TextWrapping.NoWrap;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (double.IsNaN(naturalWidth))
        {
            // Measure the unwrapped text once, before choosing its wrapping.
            naturalWidth = base.MeasureOverride(new Size(double.PositiveInfinity, double.PositiveInfinity)).Width;
        }
        if (!wrappingChosen)
        {
            double limit = double.IsFinite(availableSize.Width) && availableSize.Width > 0
                ? availableSize.Width : DefaultTooltipWidth;
            // The popup can later be a subpixel narrower than its desired width
            // at fractional display scaling. Keep the first (space-based) choice
            // instead of turning a fits-on-one-line hint into a wrapped one.
            TextWrapping = naturalWidth > limit + 0.01 ? TextWrapping.Wrap : TextWrapping.NoWrap;
            wrappingChosen = true;
        }
        return base.MeasureOverride(availableSize);
    }
}
