using Avalonia;
using Avalonia.Controls;
using JimmCL.Desktop.Themes;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal bool GlassFinish => S.CommunityTheme?.WindowMaterial?.Kind == "glass";
    internal bool RoundedLayout => S.RoundedLayout;
    internal double LayoutRadius => Math.Clamp(S.LayoutRadius,0,32);

    // Keep the two layout controls from the previous launcher independent of
    // the material. Read shape settings saved by the original glass preview.
    void ReadLayoutShape()
    {
        if (S.WindowShape != new WindowShapeOptions())
        {
            S.RoundedLayout = S.WindowShape.RoundedLayout ??
                (S.WindowShape.FloatingSidebar || S.WindowShape.CornerRadius != null);
            S.LayoutRadius = S.WindowShape.CornerRadius ?? S.LastLayoutRadius ?? S.LayoutRadius;
        }
        else if (S.RoundedLayout) SyncLayoutShape();
    }

    void SyncLayoutShape()
    {
        S.WindowShape = RoundedLayout
            ? new() { RoundedLayout = true, FloatingSidebar = true, CornerRadius = S.LayoutRadius }
            : new();
        S.LastLayoutRadius = S.LayoutRadius;
        if (S.CommunityTheme is not { } theme) return;
        theme.WindowShape = S.WindowShape with { };
        if (theme.WindowMaterial != null)
            theme.WindowMaterial = theme.WindowMaterial with { CornerRadius = RoundedLayout ? LayoutRadius : 6 };
        theme.Material = theme.Material with { CornerRadius = RoundedLayout ? LayoutRadius : 5 };
        Resources["JimmCommunityMaterial"] = theme.Material;
    }

    // Both finishes use the very same layout tree. A border and its slot
    // are never replaced by a second, independently sized sidebar.
    internal static CommunityTheme BuiltInAppearance(bool glass,bool rounded,int radius = 18)
    {
        var theme = GlassThemeExample();
        theme.Name = glass ? "JimmCL Glass" : "JimmCL Rounded";
        theme.WindowShape = new() { RoundedLayout = rounded, CornerRadius = rounded ? radius : null,
            FloatingSidebar = rounded };
        theme.WindowMaterial = glass ? DefaultWindowGlass() with { CornerRadius = rounded ? radius : 6 } : null;
        theme.Material = glass ? theme.Material with { CornerRadius = rounded ? radius : 5 } :
            SolidPane(rounded ? radius : 5);
        theme.Layout.Backdrop = glass ? "desktop" : "plain";
        theme.Layout.HomeColumns = rounded ? 2 : 1;
        if (!rounded) theme.Home = null;
        else
        {
            var pane = theme.Home!.Children[0];
            double corner = Math.Min(32,radius*22d/18);
            pane.Material = glass ? pane.Material! with { CornerRadius = corner } : SolidPane(corner);
        }
        return theme;
    }

    static MaterialOptions SolidPane(double radius) => new() { Kind = "solid", Opacity = 1, CornerRadius = radius };

    static bool SharedHome(CommunityTheme? theme)
    {
        if (theme == null) return true;
        if (theme is not { Author:"JimmCL", Name:"JimmCL Glass" or "JimmCL Rounded", Layout.SidebarSide:"left" } ||
            theme.Shell != null || theme.Launch != null || theme.Layout.CardGap != 15 || theme.Layout.ContentWidth != 0)
            return false;
        if (theme.Home == null) return true;
        // Preserve creator-authored arrangements even if they kept the preset name.
        var original = GlassThemeExample().Home!;
        if (theme.Home.Children.Count != 2 || theme.Layout.HomeColumns != 2) return false;
        original.Children[0].Material = theme.Home.Children[0].Material;
        return System.Text.Json.JsonSerializer.Serialize(original) == System.Text.Json.JsonSerializer.Serialize(theme.Home);
    }

    CommunityTheme ComposeAppearance(bool glass,bool rounded,int radius,CommunityTheme? source)
    {
        var preset = BuiltInAppearance(glass,rounded,radius);
        var theme = source == null ? preset : CommunityThemeStore.Clone(source);
        bool shared = SharedHome(source);
        if (shared)
        {
            theme.Name = preset.Name;
            theme.Version = preset.Version;
            theme.Home = null;
            theme.Layout.HomeColumns = S.TwoColumnHome ? 2 : 1;
            theme.Cards.Clear();
        }
        theme.BaseTheme = S.Theme == 0 ? 0 : 42;
        theme.WindowShape = preset.WindowShape;
        bool wasGlass = source?.WindowMaterial?.Kind == "glass";
        double cardRadius = rounded ? radius : shared ? 5 : S.PreviousSolidCard?.CornerRadius ?? theme.Material.CornerRadius;
        if (glass)
        {
            var window = wasGlass ? source!.WindowMaterial! : S.LastGlass ?? DefaultWindowGlass();
            theme.WindowMaterial = window with { CornerRadius = rounded ? radius : 6 };
            var card = wasGlass ? source!.Material : S.LastGlassCard ?? GlassThemeExample().Material;
            theme.Material = card with { Kind = "glass",CornerRadius = cardRadius };
            if (!wasGlass) theme.Layout.Backdrop = "desktop";
        }
        else
        {
            theme.WindowMaterial = null;
            var solid = shared ? preset.Material : S.PreviousSolidCard ?? (!wasGlass ? theme.Material : SolidPane(cardRadius));
            theme.Material = solid with { CornerRadius = cardRadius };
            theme.Layout.Backdrop = wasGlass ? S.PreviousBackdrop ?? "plain" : theme.Layout.Backdrop;
        }
        return theme;
    }

    void SetAppearanceLayers(bool glass,bool rounded,int? radius = null,CommunityTheme? adjustment = null)
    {
        var current = S.CommunityTheme;
        int r = Math.Clamp(radius ?? (RoundedLayout ? (int)Math.Round(LayoutRadius) : S.LastLayoutRadius ?? S.LayoutRadius),0,32);
        var next = ComposeAppearance(glass,rounded,r,current);
        if (adjustment?.WindowMaterial is { Kind:"glass" } edited && glass)
        {
            next.WindowMaterial = edited with { CornerRadius = next.WindowMaterial!.CornerRadius };
            next.Material = adjustment.Material with { CornerRadius = next.Material.CornerRadius };
        }
        if (glass && !GlassFinish)
        {
            S.PreviousSolidCard = current?.Material;
            S.PreviousBackdrop = current?.Layout.Backdrop;
        }
        if ((glass ? next : current) is { WindowMaterial: { Kind:"glass" } window } active)
        {
            S.LastGlass = window with { };
            S.LastGlassCard = active.Material with { };
        }
        S.LastLayoutRadius = S.LayoutRadius = r;
        S.RoundedLayout = rounded;
        // Only change visual settings. In particular, never apply a preset's
        // sample cards, capture an account or replace a stored user's assets.
        if (!glass && string.IsNullOrEmpty(S.CommunityThemeId) && SharedHome(current))
        {
            S.CommunityTheme = null;
            SyncLayoutShape();
        }
        else
        {
            S.CommunityTheme = next;
            S.WindowShape = next.WindowShape! with { };
        }
        ctx.Save();
        ReloadSetup();
    }
}
