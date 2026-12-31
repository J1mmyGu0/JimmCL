namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal static string ValidateThemeCardMarkup(string markup) => ParseHomeMarkup(markup, default, inline: true);
}
