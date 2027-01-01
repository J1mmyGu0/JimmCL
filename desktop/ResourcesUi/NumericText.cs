using Avalonia.Controls;
using Avalonia.Media;

namespace JimmCL.Desktop.ResourcesUi;

// PCL English only ships a regular face. Skia's synthetic bold loses the
// diagonal of digit 2; use the real numbered-heading face whenever a bold
// label contains digits.
internal static class NumericText
{
    public static void UseLegibleBoldFace(TextBlock label)
    {
        bool boldWithDigits = label.FontWeight >= FontWeight.SemiBold &&
            label.Text?.Any(char.IsDigit) == true;
        label.Classes.Set("versionHeading", boldWithDigits);
    }
}
