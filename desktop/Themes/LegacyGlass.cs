using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Themes;

// Only the unedited layout of the first bundled preview is ours to migrate.
// Creator layouts (even with the same display name) keep their exact content.
internal static class LegacyGlass
{
    static readonly CommunityTheme stock = new()
    {
        Name = "Blue Glass Studio", Author = "JimmCL", Version = "1.0.0", MinimumLauncherVersion = "2.0.004",
        Layout = new() { Backdrop = "ice", SidebarSide = "right", HomeColumns = 2, CardGap = 16 },
        Material = new() { Kind = "glass", Opacity = .52, Blur = 18, Tint = .035, Highlight = .75,
            Noise = .009, CornerRadius = 21, BorderWidth = 1, Shadow = 12 },
        WindowMaterial = new() { Kind = "glass", DesktopBlur = true, BackdropOpacity = .28,
            Opacity = .22, Blur = 10, Tint = .045, Highlight = .8, Noise = .008,
            CornerRadius = 22, BorderWidth = 1.25, Shadow = 12 },
        Shell = new() { Kind = "grid", Rows = "48,*", Columns = "*,Auto", Children =
        [
            new() { Kind = "slot", Slot = "header", ColumnSpan = 2 },
            new() { Kind = "slot", Slot = "page", Row = 1 },
            new() { Kind = "slot", Slot = "navigation", Row = 1, Column = 1 }
        ] },
        Home = new() { Kind = "grid", Columns = "*,Auto", Children =
        [
            new() { Kind = "slot", Slot = "cards" },
            new() { Kind = "border", Margin = "0,20,20,20", Column = 1,
                Material = new() { Kind = "glass", Opacity = .61, Blur = 24, Highlight = .9,
                    CornerRadius = 26, BorderWidth = 1.5, Shadow = 14 },
                Children = [new() { Kind = "slot", Slot = "launch" }] }
        ] },
        Launch = new() { Kind = "grid", Rows = "49,*,35,10,54", Margin = "20,0,20,20", Children =
        [
            new() { Kind = "slot", Slot = "modes" }, new() { Kind = "slot", Slot = "profile", Row = 1 },
            new() { Kind = "slot", Slot = "versions", Row = 2 }, new() { Kind = "slot", Slot = "play", Row = 4 }
        ] }
    };

    internal static bool TryUpgrade(DesktopSettings settings)
    {
        // Preview 3 persisted its solid switch as only a window radius and a
        // floating flag. Bring that exact built-in combination onto the common
        // home grid. No user card list, asset or authored layout is replaced.
        if (settings.WindowShape is { RoundedLayout:null, FloatingSidebar:true, CornerRadius:int radius } &&
            (settings.CommunityTheme == null || settings.CommunityTheme is
                { Name:"JimmCL Rounded", Author:"JimmCL", Version:"1.0.0", Home:null, Shell:null, Launch:null,
                  Pages.Count:0, Styles.Count:0, Layout.HomeColumns:2, Layout.SidebarSide:"left", WindowMaterial:null,
                  Material.Kind:"solid", Material.CornerRadius:12, Extensions:null } ))
        {
            var layout = MainWindow.BuiltInAppearance(false,true,Math.Clamp(radius,0,32));
            var upgraded = settings.CommunityTheme ?? layout;
            upgraded.BaseTheme = settings.Theme == 0 ? 0 : 42;
            upgraded.Home = layout.Home;
            upgraded.Material = layout.Material;
            upgraded.WindowShape = layout.WindowShape;
            upgraded.Version = layout.Version;
            settings.CommunityTheme = upgraded;
            settings.WindowShape = layout.WindowShape! with { };
            return true;
        }
        if (settings.CommunityTheme is not { } current) return false;
        if (current is { Name: "JimmCL Glass", Author: "JimmCL", Version: "1.1.0", Layout.Backdrop: "desktop",
            WindowMaterial: { Kind: "glass" } glass })
        {
            // Only migrate values shipped in the previous preset. Keep the
            // chosen palette, content, layout and all explicit slider edits.
            if (glass.BorderWidth == 1) glass.BorderWidth = 0;
            if (glass.Shadow == 8) glass.Shadow = 0;
            if (glass.Noise == .005) glass.Noise = 0;
            if (current.Material.Noise == .005) current.Material.Noise = 0;
            current.Version = "1.1.1";
            return true;
        }
        if (!MatchesStockLayout(current)) return false;
        var replacement = MainWindow.GlassThemeExample();
        var next = CommunityThemeStore.Clone(current);
        next.Name = replacement.Name;
        next.Author = replacement.Author;
        next.Version = replacement.Version;
        next.MinimumLauncherVersion = replacement.MinimumLauncherVersion;
        next.Layout = replacement.Layout;
        next.Shell = replacement.Shell;
        next.Home = replacement.Home;
        next.Launch = replacement.Launch;
        next.Styles = replacement.Styles;
        // Unchanged preset materials follow the updated preset. Personal
        // material edits and disabled desktop blur remain the user's choice.
        if (current.Material == stock.Material) next.Material = replacement.Material;
        if (current.WindowMaterial == stock.WindowMaterial) next.WindowMaterial = replacement.WindowMaterial;
        // Do not re-Apply a package: that would replace actual cards, media,
        // palette and font settings or overwrite the recovery baseline.
        settings.CommunityTheme = next;
        return true;
    }

    static bool MatchesStockLayout(CommunityTheme theme)
    {
        if (theme.Format != stock.Format || theme.Name != stock.Name || theme.Author != stock.Author ||
            theme.Version != stock.Version || theme.MinimumLauncherVersion != stock.MinimumLauncherVersion ||
            theme.Layout != stock.Layout || theme.Pages.Count != 0 || theme.Extensions is { Count: > 0 } ||
            theme.Styles.Count != 1 || theme.Styles[0].Selector != "Button" || theme.Styles[0].Setters.Count != 1 ||
            !theme.Styles[0].Setters.TryGetValue("CornerRadius",out string? corner)) return false;
        try
        {
            return Spacing(corner) == "14,14,14,14" && SameNode(theme.Shell,stock.Shell) &&
                SameNode(theme.Home,stock.Home) && SameNode(theme.Launch,stock.Launch);
        }
        catch (Exception error) when (error is FormatException or InvalidDataException or ArgumentException or OverflowException)
        { return false; }
    }

    static bool SameNode(LayoutNode? first,LayoutNode? second) =>
        JsonNode.DeepEquals(Normalized(first),Normalized(second));

    static JsonNode? Normalized(LayoutNode? value)
    {
        if (value == null) return null;
        var clone = JsonSerializer.Deserialize<LayoutNode>(JsonSerializer.Serialize(value))!;
        void Normalize(LayoutNode node)
        {
            node.Margin = Spacing(node.Margin);
            node.Padding = Spacing(node.Padding);
            if (node.Kind == "grid") { node.Rows = Tracks(node.Rows); node.Columns = Tracks(node.Columns); }
            if (node.Extensions is { Count: 0 }) node.Extensions = null;
            foreach (var child in node.Children) Normalize(child);
        }
        Normalize(clone);
        return JsonSerializer.SerializeToNode(clone);
    }

    static string Spacing(string value)
    {
        var spacing = ThemeLayout.Spacing(value);
        return string.Join(",",new[] { spacing.Left,spacing.Top,spacing.Right,spacing.Bottom }
            .Select(number => number.ToString("R",CultureInfo.InvariantCulture)));
    }
    static string Tracks(string value) => string.Join(",",(string.IsNullOrWhiteSpace(value) ? "*" : value).Split(',').Select(part =>
    {
        string token = part.Trim();
        if (token.Equals("Auto",StringComparison.OrdinalIgnoreCase)) return "Auto";
        if (token == "*") return "*";
        bool star = token.EndsWith('*');
        double number = double.Parse(star ? token[..^1] : token,NumberStyles.Float,CultureInfo.InvariantCulture);
        return star && number == 1 ? "*" : number.ToString("R",CultureInfo.InvariantCulture) + (star ? "*" : "");
    }));
}
