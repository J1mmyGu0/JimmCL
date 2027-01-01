using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop.Themes;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Grid windowLayers = null!;
    MaterialSurface? windowSurface;
    // Temporary material only. A live preview must not change the profile,
    // reload the shell, or persist a draft on another settings save.
    CommunityTheme? glassPreview;
    CommunityTheme? WindowTheme => glassPreview ?? S.CommunityTheme;
    internal bool HasDesktopGlass => !externalWallpaper && WindowTheme is { Layout.Backdrop: "desktop", WindowMaterial.Kind: "glass" };
    internal bool StaticGlass => HasDesktopGlass;
    internal bool FloatingSidebar => S.WindowShape.FloatingSidebar;
    readonly Dictionary<Window,Border> companions = new();

    // Detached panels use the same local wallpaper or native desktop frost.
    internal void ApplyCompanionAppearance(Window window,Border border)
    {
        if (companions.TryAdd(window,border))
        {
            window.PropertyChanged += CompanionState;
            window.Closed += (_,_) => { window.PropertyChanged -= CompanionState; companions.Remove(window); };
        }
        var theme = S.CommunityTheme;
        var material = theme?.WindowMaterial;
        bool glass = material?.Kind == "glass";
        bool desktop = !externalWallpaper && glass && material!.DesktopBlur;
        window.Classes.Set("liquid",glass);
        ApplyLayoutShape(window);
        window.Resources["JimmDesktopFrost"] = glass;
        window.Resources["JimmStaticGlass"] = glass;
        if (theme != null) window.Resources["JimmCommunityMaterial"] = theme.Material;
        else window.Resources.Remove("JimmCommunityMaterial");
        window.TransparencyBackgroundFallback = Ink("#F5F5F5");
        window.TransparencyLevelHint = desktop
            ? [WindowTransparencyLevel.AcrylicBlur,WindowTransparencyLevel.Blur,WindowTransparencyLevel.Transparent]
            : [WindowTransparencyLevel.Transparent];
        PaintCompanion(window,border);
        foreach (var sky in border.GetVisualDescendants().OfType<Navigation.TitleSnow>()) sky.Refresh();
    }

    void CompanionState(object? sender,AvaloniaPropertyChangedEventArgs e)
    {
        if ((e.Property == ActualTransparencyLevelProperty || e.Property == WindowStateProperty) &&
            sender is Window w && companions.TryGetValue(w,out var border)) PaintCompanion(w,border);
    }

    void PaintCompanion(Window window,Border border)
    {
        var m = S.CommunityTheme?.WindowMaterial;
        bool glass = m?.Kind == "glass";
        bool edge = OperatingSystem.IsWindows() && !externalWallpaper && glass && m!.DesktopBlur;
        double radius = window.WindowState is WindowState.Maximized or WindowState.FullScreen ? 0 :
            S.WindowShape.CornerRadius ?? m?.CornerRadius ?? (OperatingSystem.IsMacOS() ? 0 : 6);
        LauncherChrome.SetGlassFrame(window,edge,radius);
        border.CornerRadius = new CornerRadius(radius);
        UpdateGlassRim(border,m,radius);
        if (border.Parent is MyDropShadow shadow)
            shadow.Color = edge ? Colors.Transparent : Color.Parse("#21000000");
        if (border.Child is Grid body)
        {
            var surface = body.Children.OfType<LiquidBackdrop>().FirstOrDefault();
            if (glass)
            {
                if (surface == null)
                {
                    surface = new LiquidBackdrop();
                    Grid.SetRowSpan(surface,Math.Max(1,body.RowDefinitions.Count));
                    body.Children.Insert(0,surface);
                }
                surface.Configure(externalWallpaper ? wallpaper : null,S.Theme,m! with { CornerRadius = radius },
                    externalWallpaper ? 1 : WindowBackdropOpacity(m,window.ActualTransparencyLevel));
            }
            else if (surface != null) body.Children.Remove(surface);
        }
        border.Background = glass ? Brushes.Transparent : Ink("#F5F5F5");
    }

    internal static double WindowBackdropOpacity(WindowMaterialOptions? material, WindowTransparencyLevel actual) =>
        material is { Kind: "glass", DesktopBlur: true } &&
        (actual == WindowTransparencyLevel.AcrylicBlur || actual == WindowTransparencyLevel.Blur)
            ? material.BackdropOpacity : 1;

    static void UpdateGlassRim(Border frame,WindowMaterialOptions? material,double radius)
    {
        var root = (frame.Parent is MyDropShadow shadow ? shadow.Parent : frame.Parent) as Grid;
        if (root == null) return;
        var rim = root.Children.OfType<GlassRim>().FirstOrDefault();
        if (material is not { Kind: "glass", Highlight: > 0 } ||
            frame.GetPlatformSettings()?.GetColorValues().ContrastPreference == Avalonia.Platform.ColorContrastPreference.High)
        {
            if (rim != null) root.Children.Remove(rim);
            return;
        }
        if (rim == null) root.Children.Add(rim = new GlassRim { Name = "GlassWindowRim" });
        rim.Margin = frame.Margin;
        rim.Configure(radius,material.Highlight*material.Refraction,true,48);
    }

    void InitializeWindowMaterial(Grid layers)
    {
        windowLayers = layers;
        PropertyChanged += (_, e) =>
        {
            if (disposed || WindowTheme?.WindowMaterial == null && S.WindowShape.CornerRadius == null && !RoundedLayout) return;
            if (e.Property == ActualTransparencyLevelProperty) { UpdateWindowCorners(); SetSurface(current == "home"); }
            if (e.Property == WindowStateProperty || e.Property == CanResizeProperty) UpdateWindowCorners();
        };
    }

    void ApplyWindowMaterial()
    {
        if (glassPreview == null)
            foreach (var (win,border) in companions.ToArray()) ApplyCompanionAppearance(win,border);
        var material = WindowTheme?.WindowMaterial;
        // Request a native blur for pixels *behind* the transparent window.
        // Avalonia's local BackdropEffect processes only our own wallpaper.
        TransparencyLevelHint = !externalWallpaper && material is { Kind: "glass", DesktopBlur: true }
            ? [WindowTransparencyLevel.AcrylicBlur,WindowTransparencyLevel.Blur,WindowTransparencyLevel.Transparent]
            : [WindowTransparencyLevel.Transparent];
        if (windowSurface != null) windowLayers.Children.Remove(windowSurface);
        windowSurface = null;
        if (material != null)
        {
            windowSurface = new MaterialSurface(material,((ISolidColorBrush)Blue).Color) { Name = "CommunityWindowMaterial" };
            windowLayers.Children.Insert(glassBackdrop == null ? 0 : 1,windowSurface);
        }
        // Main and companion headers share the opaque palette brush. Only
        // the selected navigation button has its own reflective finish.
        UpdateWindowCorners();
        SetSurface(current == "home");
    }

    void UpdateWindowCorners()
    {
        foreach (var sky in header.GetVisualDescendants().OfType<Navigation.TitleSnow>()) sky.Refresh();
        var material = WindowTheme?.WindowMaterial;
        bool expanded = WindowState is WindowState.Maximized or WindowState.FullScreen;
        double radius = expanded ? 0 : (glassPreview == null ? S.WindowShape.CornerRadius : glassPreview.WindowShape?.CornerRadius)
            ?? material?.CornerRadius ?? (OperatingSystem.IsMacOS() ? 0 : 6);
        bool desktopGlass = OperatingSystem.IsWindows() && !externalWallpaper && material is { Kind: "glass", DesktopBlur: true };
        LauncherChrome.SetGlassFrame(this,desktopGlass,radius);
        frame.CornerRadius = new CornerRadius(radius);
        UpdateGlassRim(frame,material,radius);
        if (frame.Parent is MyDropShadow shadow)
        {
            shadow.CornerRadius = frame.CornerRadius;
            // Desktop blur cannot leave a transparent custom-shadow gutter:
            // Windows paints acrylic there too. Grips remain inside the frame.
            shadow.ShadowRadius = expanded || desktopGlass ? 0 : Math.Min(10,material?.Shadow ?? 10);
            shadow.Color = desktopGlass || expanded ? Colors.Transparent : material == null ? Color.Parse("#21000000") :
                Color.FromArgb((byte)Math.Min(90,material.Shadow*3),20,43,70);
        }
        if (material != null)
            // LauncherFrame owns the one rounded clip. A second slightly
            // inset clip/stroke produces a bright seam on fractional DPI.
            windowSurface?.Apply(material with { CornerRadius = 0, Shadow = 0 },((ISolidColorBrush)Blue).Color);
    }
}
