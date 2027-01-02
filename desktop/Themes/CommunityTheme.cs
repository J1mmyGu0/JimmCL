using System.Text.Json;
using System.Text.Json.Serialization;

namespace JimmCL.Desktop.Themes
{
    public sealed record ThemeStyleRule
    {
        public string Selector { get; set; } = "";
        public Dictionary<string, string> Setters { get; set; } = [];
    }

    public sealed record LayoutOptions
    {
        public string Backdrop { get; set; } = "plain";
        public string SidebarSide { get; set; } = "left";
        public int HomeColumns { get; set; } = 1;
        public double CardGap { get; set; } = 15;
        public double ContentWidth { get; set; }
    }

    public record MaterialOptions
    {
        public string Kind { get; set; } = "solid";
        public double Opacity { get; set; } = .92;
        public double Blur { get; set; }
        public double Tint { get; set; }
        public double Highlight { get; set; }
        public double Noise { get; set; }
        public double CornerRadius { get; set; } = 6;
        public double BorderWidth { get; set; }
        public double Shadow { get; set; }
    }

    public sealed record WindowMaterialOptions : MaterialOptions
    {
        public bool DesktopBlur { get; set; }
        public double BackdropOpacity { get; set; } = .28;
        public double Refraction { get; set; }
    }

    public sealed record LayoutNode
    {
        public string Kind { get; set; } = "stack";
        public string Rows { get; set; } = "";
        public string Columns { get; set; } = "";
        public string Orientation { get; set; } = "vertical";
        public double Gap { get; set; }
        public string Padding { get; set; } = "0";
        public string Margin { get; set; } = "0";
        public double? Width { get; set; }
        public double? Height { get; set; }
        public string Text { get; set; } = "";
        public string Slot { get; set; } = "";
        public string Target { get; set; } = "";
        public string Asset { get; set; } = "";
        public string Ink { get; set; } = "text";
        public double FontSize { get; set; } = 14;
        public string Align { get; set; } = "stretch";
        public int Row { get; set; }
        public int Column { get; set; }
        public int RowSpan { get; set; } = 1;
        public int ColumnSpan { get; set; } = 1;
        public MaterialOptions? Material { get; set; }
        public List<LayoutNode> Children { get; set; } = [];
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; set; }
    }

    internal sealed record CommunityTheme
    {
        public int Format { get; set; } = 1;
        public string Name { get; set; } = "My layout";
        public string Author { get; set; } = "";
        public string Version { get; set; } = "1.0.0";
        public string MinimumLauncherVersion { get; set; } = "2.0.005";
        public int BaseTheme { get; set; } = 42;
        public string Font { get; set; } = "";
        public string BackgroundAsset { get; set; } = "";
        public string LogoAsset { get; set; } = "";
        public LayoutOptions Layout { get; set; } = new();
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public WindowShapeOptions? WindowShape { get; set; }
        public MaterialOptions Material { get; set; } = new();
        public WindowMaterialOptions? WindowMaterial { get; set; }
        public List<HomeCardSpec> Cards { get; set; } = [];
        public LayoutNode? Shell { get; set; }
        public LayoutNode? Home { get; set; }
        public LayoutNode? Launch { get; set; }
        public Dictionary<string, LayoutNode> Pages { get; set; } = [];
        public List<ThemeStyleRule> Styles { get; set; } = [];
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; set; }
        [JsonIgnore] public string StoredId { get; set; } = "";
    }

    internal sealed record ThemePackage(CommunityTheme Theme, Dictionary<string, byte[]> Assets);

    // Local recovery only. This is never part of a ThemePackage manifest.
    internal sealed record CommunityAppearanceBackup
    {
        public int Theme { get; set; } = 42;
        public string Font { get; set; } = "";
        public string Background { get; set; } = "";
        public int LogoMode { get; set; } = 1;
        public string LogoImage { get; set; } = "";
        public string LogoText { get; set; } = "";
        public List<HomeCardSpec> Cards { get; set; } = [];
    }
}

namespace JimmCL.Desktop
{
    public sealed partial class DesktopSettings
    {
        // Local slider memory. Never include dormant material settings in a shared preset.
        [JsonInclude] internal Themes.WindowMaterialOptions? LastGlass { get; set; }
        [JsonInclude] internal Themes.MaterialOptions? LastGlassCard { get; set; }
        [JsonInclude] internal int? LastLayoutRadius { get; set; }
        [JsonInclude] internal Themes.MaterialOptions? PreviousSolidCard { get; set; }
        [JsonInclude] internal string? PreviousBackdrop { get; set; }
        [JsonInclude] internal Themes.CommunityTheme? CommunityTheme { get; set; }
        public string CommunityThemeId { get; set; } = "";
        [JsonInclude] internal Themes.CommunityAppearanceBackup? CommunityAppearanceBackup { get; set; }
    }
}
