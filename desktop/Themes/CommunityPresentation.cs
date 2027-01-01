using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using JimmCL.Desktop.Themes;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    readonly Border shellLayoutHost = new() { Name = "CommunityShell" };
    Grid shellDefault = null!, shellMiddle = null!;
    bool communityKeysInstalled;
    internal static void ValidateCommunityPresentation(CommunityTheme theme)
    {
        ThemeLayout.Validate(theme.Shell,"header","navigation","page");
        ThemeLayout.Validate(theme.Home,"launch","cards");
        ThemeLayout.Validate(theme.Launch,"modes","profile","play","versions");
        foreach (var template in theme.Pages.Values) ThemeLayout.Validate(template,"content");
        ThemeStyles.Validate(theme.Styles);
    }

    void ApplyCommunityPresentation()
    {
        var theme = S.CommunityTheme;
        Classes.Set("liquid", theme?.WindowMaterial?.Kind == "glass");
        leftFill.Background = GlassFinish ? Ink("#54F5F9FF") : Ink("#F1FFFFFF");
        try { if (theme != null) ValidateCommunityPresentation(theme); }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException)
        {
            Report(T("自定义外观配置无效，已使用内置布局：", "Invalid appearance configuration; using built-in layout: ", "自訂外觀設定無效，已使用內建配置：") + ex.Message,HintKind.Red);
            theme = null;
        }
        if (theme == null) Resources.Remove("JimmCommunityMaterial");
        else Resources["JimmCommunityMaterial"] = theme.Material;
        ThemeStyles.Apply(this,theme);
        if (!communityKeysInstalled)
        {
            communityKeysInstalled = true;
            KeyDown += (_,e) =>
            {
                if (e.Key == Key.F12 && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) &&
                    (S.CommunityTheme != null || S.WindowShape != new WindowShapeOptions()))
                {
                    RestoreBuiltInAppearance();
                    e.Handled = true;
                }
            };
        }
        if (theme == null && shellLayoutHost.Child == shellDefault && leftFill.IsVisible && !FloatingSidebar) return;
        // Always validate before moving native controls out of their existing parents.
        Detach(header); Detach(sidebar); Detach(page);
        shellLayoutHost.Child = null;
        Grid.SetRow(header,0); Grid.SetColumn(header,0); Grid.SetRowSpan(header,1); Grid.SetColumnSpan(header,1);
        Grid.SetRow(sidebar,0); Grid.SetColumn(sidebar,0); Grid.SetRow(page,0); Grid.SetColumn(page,1);
        try
        {
            if (theme?.Shell != null)
            {
                shellLayoutHost.Child = ThemeLayout.Build(theme.Shell,new Dictionary<string,Control>
                    { ["header"] = header, ["navigation"] = sidebar, ["page"] = page },theme.BaseTheme,
                    OpenPage,CommunityImage,theme.Material);
            }
            else
            {
                bool right = theme?.Layout.SidebarSide == "right";
                shellMiddle.ColumnDefinitions = new(right ? "*,Auto" : "Auto,*");
                Grid.SetColumn(sidebar,right ? 1 : 0); Grid.SetColumn(page,right ? 0 : 1);
                shellMiddle.Children.Add(sidebar); shellMiddle.Children.Add(page);
                shellDefault.Children.Add(header);
                shellLayoutHost.Child = shellDefault;
            }
        }
        catch
        {
            Detach(header); Detach(sidebar); Detach(page);
            Grid.SetColumn(sidebar,0); Grid.SetColumn(page,1);
            shellMiddle.ColumnDefinitions = new("Auto,*");
            shellMiddle.Children.Add(sidebar); shellMiddle.Children.Add(page);
            shellDefault.Children.Add(header); shellLayoutHost.Child = shellDefault;
            Report(T("外观加载失败，已恢复原布局。","Unable to load the appearance. Restored the original layout.","外觀載入失敗，已恢復原配置。"),HintKind.Red);
            theme = null;
        }
        leftFill.IsVisible = leftShadow.IsVisible = !FloatingSidebar && theme?.Shell == null && theme?.Home == null && theme?.Layout.SidebarSide != "right";
    }

    static void Detach(Control control)
    {
        switch (control.Parent)
        {
            case Panel panel: panel.Children.Remove(control); break;
            case Decorator decorator: decorator.Child = null; break;
            case ContentControl content: content.Content = null; break;
        }
    }
    Bitmap? CommunityImage(string relative)
    {
        if (S.CommunityThemeId.Length != 32 || !S.CommunityThemeId.All(char.IsAsciiHexDigit) ||
            !relative.StartsWith("assets/",StringComparison.Ordinal) || relative.Contains("..") || relative.Contains('\\') || relative.Contains(':')) return null;
        string file = Path.Combine(ctx.Data,"themes",S.CommunityThemeId,relative.Replace('/',Path.DirectorySeparatorChar));
        try
        {
            if (!File.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return null;
            return LoadDisplayImage(file,1920,1200);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
    void ApplyCommunityHome(SplitPage view)
    {
        try { view.ApplyCommunity(this); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or FormatException) { Report(ex.Message,HintKind.Red); }
    }
    internal void RestoreBuiltInAppearance()
    {
        if (S.CommunityTheme == null && S.WindowShape == new WindowShapeOptions()) return;
        new CommunityThemeStore(ctx.Data).RestorePreviousAppearance(S);
        S.RoundedLayout = false;
        ctx.Save(); ReloadSetup();
    }
}
