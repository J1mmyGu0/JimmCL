using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace JimmCL.Desktop.ResourcesUi;

// PCL English only ships a regular face. Skia's synthetic bold loses the
// diagonal of digit 2; use the real numbered-heading face whenever a bold
// label contains digits.
internal static class NumericText
{
    // Apply the workaround to new labels as well as bindings and reused rows.
    // Keep the automatic class separate so removing it never clears an explicit
    // versionHeading set by a page. JimmVersionFont respects the user's font.
    internal static void Install()
    {
        TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((label, _) => Refresh(label));
        TextBlock.FontWeightProperty.Changed.AddClassHandler<TextBlock>((label, _) => Refresh(label));

        static void Refresh(TextBlock label)
        {
            bool fix = label.FontWeight >= FontWeight.SemiBold && label.Text?.Contains('2') == true;
            label.Classes.Set("legibleTwo", fix);
        }
    }

    public static void UseLegibleBoldFace(TextBlock label)
    {
        bool boldWithDigits = label.FontWeight >= FontWeight.SemiBold &&
            label.Text?.Any(char.IsDigit) == true;
        label.Classes.Set("versionHeading", boldWithDigits);
    }
}
