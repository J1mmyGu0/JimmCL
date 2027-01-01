using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using JimmCL.Desktop.Updates;
using SkiaSharp;

namespace JimmCL.Desktop.Themes;

// Theme packages are data. No XAML loader, assembly loading, shell, remote URL
// fetch, installed account state or absolute source path participates here.
internal sealed class CommunityThemeStore(string data)
{
    internal const int MaxManifest = 256 * 1024;
    internal const int MaxAsset = 8 * 1024 * 1024;
    internal const int MaxAssets = 32 * 1024 * 1024;
    internal const int MaxPackage = 40 * 1024 * 1024;
    internal const int MaxEntries = 24;
    internal static readonly JsonSerializerOptions Json = CreateJsonOptions();
    static JsonSerializerOptions CreateJsonOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(LayoutNode)) return;
            var defaults = new LayoutNode();
            foreach (var property in info.Properties)
            {
                if (property.IsExtensionData || property.Name == nameof(LayoutNode.Kind) || property.Get is null) continue;
                object? defaultValue = property.Get(defaults);
                property.ShouldSerialize = (_, value) => value is System.Collections.ICollection collection
                    ? collection.Count != 0 : value is not null && !Equals(value, defaultValue);
            }
        });
        return new()
        {
            WriteIndented = true, PropertyNameCaseInsensitive = true, MaxDepth = 32,
            // This is a JSON file/text editor, never embedded in an HTML script.
            // Keep Chinese and markup readable for appearance authors.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, TypeInfoResolver = resolver
        };
    }
    static readonly Regex AssetName = new(@"\Aassets/[A-Za-z0-9][A-Za-z0-9._-]{0,79}\.(?:png|jpg|jpeg|webp)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex ReleaseVersion = new(@"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z", RegexOptions.CultureInvariant);
    static readonly HashSet<string> PageIds =
    [
        "instances", "instance", "mods", "accounts", "activity", "online-tasks", "install", "horizon", "lunar",
        "browse", "horizon-mod", "pack", "datapack", "resourcepack", "shader", "world", "plugin", "skins", "friends", "rooms",
        "servers", "profile", "settings", "link-settings", "appearance", "system", "language", "updates", "help", "about", "tools", "migration"
    ];
    readonly string directory = Path.Combine(Path.GetFullPath(data), "themes");

    internal static CommunityTheme Clone(CommunityTheme theme)
    {
        var copy = JsonSerializer.Deserialize<CommunityTheme>(JsonSerializer.SerializeToUtf8Bytes(theme, Json), Json)!;
        copy.StoredId = theme.StoredId;
        return copy;
    }

    internal CommunityTheme Capture(DesktopSettings settings)
    {
        var theme = settings.CommunityTheme is { } selected ? Clone(selected) : new CommunityTheme();
        theme.StoredId = settings.CommunityThemeId ?? "";
        theme.BaseTheme = settings.Theme == 0 ? 0 : 42;
        theme.Font = settings.Font;
        theme.WindowShape = settings.WindowShape with { };
        // Deliberately select visual data; never serialize DesktopSettings itself.
        theme.Cards = settings.HomeCards.Where(card => card.Kind != "saved-home").Select(card => card with { }).ToList();
        return theme;
    }

    internal ThemePackage CapturePackage(DesktopSettings settings,bool includeBackground = true)
    {
        var theme = Capture(settings);
        var assets = theme.StoredId.Length == 0
            ? new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            : LoadAssets(theme).Assets;
        if (includeBackground && theme.Layout.Backdrop != "desktop") Include(settings.Background, "background", value => theme.BackgroundAsset = value);
        if (settings.LogoMode == 3) Include(settings.LogoImage, "logo", value => theme.LogoAsset = value);
        return new(theme, assets);

        void Include(string path, string name, Action<string> assign)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".jpeg") extension = ".jpg";
            string asset = "assets/" + name + extension;
            var bytes = ReadImageAsset(path, asset);
            assets[asset] = bytes;
            assign(asset);
        }
    }

    internal ThemePackage ReadPackage(string path)
    {
        var bytes = ReadBoundedFile(path, MaxPackage);
        ThemePackage package;
        if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            var theme = ParseManifest(bytes);
            var assets = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string asset in ReferencedAssets(theme))
            {
                ValidateAssetName(asset);
                string source = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, asset.Replace('/', Path.DirectorySeparatorChar));
                RejectLink(new DirectoryInfo(Path.GetDirectoryName(source)!));
                assets.Add(asset, ReadBoundedFile(source, MaxAsset));
            }
            package = new(theme, assets);
        }
        else
        {
            using var input = new MemoryStream(bytes, false);
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            if (zip.Entries.Count is < 1 or > MaxEntries) throw Bad("A package may contain at most 24 files.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var assets = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            byte[]? manifest = null;
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                string name = entry.FullName;
                if (!seen.Add(name)) throw Bad("Duplicate file names are not allowed.");
                // Reject Unix links and DOS reparse attributes instead of extracting them.
                if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || (entry.ExternalAttributes & 0x400) != 0)
                    throw Bad("Linked files are not allowed in a package.");
                if (name == "assets/" && entry.Length == 0) continue;
                int limit;
                if (name.Equals("theme.json", StringComparison.OrdinalIgnoreCase)) limit = MaxManifest;
                else { ValidateAssetName(name); limit = MaxAsset; }
                if (entry.Length <= 0 || entry.Length > limit || (total += entry.Length) > MaxAssets + MaxManifest)
                    throw Bad("The theme package is too large or contains an empty file.");
                using var stream = entry.Open();
                byte[] content = ReadBounded(stream, (int)entry.Length);
                if (content.LongLength != entry.Length) throw Bad("A package file has an invalid length.");
                if (limit == MaxManifest) manifest = content;
                else assets.Add(name, content);
            }
            package = new(ParseManifest(manifest ?? throw Bad("The package has no theme.json.")), assets);
        }
        Validate(package);
        return package;
    }

    internal static CommunityTheme ParseManifest(byte[] bytes)
    {
        if (bytes.Length is < 2 or > MaxManifest) throw Bad("The theme manifest is too large or empty.");
        try
        {
            // Duplicate names are ambiguous across JSON readers; reject rather
            // than accepting a package that previews differently elsewhere.
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
            CheckDuplicateProperties(document.RootElement);
            return JsonSerializer.Deserialize<CommunityTheme>(bytes, Json) ?? throw Bad("Missing theme definition.");
        }
        catch (JsonException error)
        {
            throw Bad($"Invalid JSON at line {(error.LineNumber ?? 0) + 1}, byte {(error.BytePositionInLine ?? 0) + 1}.");
        }
    }

    static void CheckDuplicateProperties(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in node.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw Bad("Duplicate JSON property names are not allowed.");
                CheckDuplicateProperties(property.Value);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var child in node.EnumerateArray()) CheckDuplicateProperties(child);
    }

    internal CommunityTheme ImportPackage(ThemePackage package)
    {
        Validate(package);
        Directory.CreateDirectory(directory);
        RejectLink(new DirectoryInfo(directory));
        string id = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(directory, ".import-" + id);
        string destination = Path.Combine(directory, id);
        try
        {
            Directory.CreateDirectory(staging);
            File.WriteAllBytes(Path.Combine(staging, "theme.json"), SerializeManifest(package.Theme));
            if (package.Assets.Count > 0) Directory.CreateDirectory(Path.Combine(staging, "assets"));
            foreach (var (name, bytes) in package.Assets)
                File.WriteAllBytes(Path.Combine(staging, name.Replace('/', Path.DirectorySeparatorChar)), bytes);
            Directory.Move(staging, destination);
            var result = Clone(package.Theme);
            result.StoredId = id;
            return result;
        }
        finally
        {
            // Only this GUID staging directory, under our validated theme root.
            if (Directory.Exists(staging) && Path.GetDirectoryName(Path.GetFullPath(staging)) == directory)
            {
                RejectLink(new DirectoryInfo(staging));
                Directory.Delete(staging, true);
            }
        }
    }

    internal CommunityTheme Save(ThemePackage package) => ImportPackage(package);

    internal ThemePackage LoadAssets(CommunityTheme theme)
    {
        var assets = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        if (ReferencedAssets(theme).Any() && !Guid.TryParseExact(theme.StoredId, "N", out _))
            throw Bad("The theme has no local asset directory.");
        foreach (string name in ReferencedAssets(theme))
            assets.Add(name, ReadBoundedFile(ResolveAsset(theme, name), MaxAsset));
        var package = new ThemePackage(Clone(theme), assets);
        Validate(package);
        return package;
    }

    internal void Apply(DesktopSettings settings, CommunityTheme theme)
    {
        // A saved theme is validated again when applied; edited files cannot
        // inject new executable content or escape the managed asset folder.
        var package = LoadAssets(theme);
        // Preserve the user's previous cards and media once, before the first
        // replacement. Switching between community layouts keeps this baseline.
        settings.CommunityAppearanceBackup ??= new()
        {
            Theme = settings.Theme, Font = settings.Font, Background = settings.Background,
            LogoMode = settings.LogoMode, LogoImage = settings.LogoImage, LogoText = settings.LogoText,
            Cards = settings.HomeCards.Select(card => card with { }).ToList()
        };
        settings.CommunityTheme = Clone(package.Theme);
        settings.PreviousSolidCard = null;
        settings.PreviousBackdrop = null;
        settings.WindowShape = theme.WindowShape is { } shape ? shape with { } : new();
        settings.CommunityThemeId = theme.StoredId;
        settings.Theme = theme.BaseTheme;
        settings.Font = theme.Font;
        if (theme.Layout.Backdrop != "desktop")
            settings.Background = theme.BackgroundAsset.Length == 0 ? "" : ResolveAsset(theme, theme.BackgroundAsset);
        settings.LogoImage = theme.LogoAsset.Length == 0 ? "" : ResolveAsset(theme, theme.LogoAsset);
        settings.LogoMode = theme.LogoAsset.Length == 0 ? 1 : 3;
        settings.HomeCards = theme.Cards.Select(card => card with { }).ToList();
    }

    internal void RestorePreviousAppearance(DesktopSettings settings)
    {
        if (settings.CommunityAppearanceBackup is { } previous)
        {
            settings.Theme = previous.Theme == 0 ? 0 : 42;
            settings.Font = previous.Font ?? "";
            settings.Background = previous.Background ?? "";
            settings.LogoMode = previous.LogoMode is >= 0 and <= 3 ? previous.LogoMode : 1;
            settings.LogoImage = previous.LogoImage ?? "";
            settings.LogoText = previous.LogoText ?? "";
            settings.HomeCards = (previous.Cards ?? []).Where(card => card != null).Select(card => card with { }).ToList();
        }
        else if (settings.CommunityTheme is not null || !string.IsNullOrEmpty(settings.CommunityThemeId))
        {
            // Old local previews may lack a baseline. Remove only assets owned
            // by this feature; don't erase an independently selected wallpaper.
            if (IsManagedAsset(settings.Background)) settings.Background = "";
            if (IsManagedAsset(settings.LogoImage))
            {
                settings.LogoImage = "";
                if (settings.LogoMode == 3) settings.LogoMode = 1;
            }
        }
        settings.CommunityTheme = null;
        settings.PreviousSolidCard = null;
        settings.PreviousBackdrop = null;
        settings.WindowShape = new();
        settings.CommunityThemeId = "";
        settings.CommunityAppearanceBackup = null;
    }

    bool IsManagedAsset(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        try { return Path.GetFullPath(path).StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal void Restore(DesktopSettings settings)
    {
        if (settings.CommunityTheme is not { } theme) return;
        theme.StoredId = settings.CommunityThemeId ?? "";
        _ = LoadAssets(theme);
    }

    internal void Export(string path, ThemePackage package)
    {
        Validate(package);
        string output = Path.GetFullPath(path);
        string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (Path.GetExtension(output).Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                if (package.Assets.Count != 0) throw Bad("Choose .jimmtheme to include image assets in one portable file.");
                File.WriteAllBytes(temporary, SerializeManifest(package.Theme));
            }
            else
            {
                using var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var zip = new ZipArchive(file, ZipArchiveMode.Create);
                Write(zip, "theme.json", SerializeManifest(package.Theme));
                foreach (var asset in package.Assets.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    Write(zip, asset.Key, asset.Value);
            }
            File.Move(temporary, output, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal void Export(string path, CommunityTheme theme) => Export(path, LoadAssets(theme));

    static void Write(ZipArchive zip, string name, byte[] bytes)
    {
        using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        entry.Write(bytes);
    }

    internal static byte[] SerializeManifest(CommunityTheme theme)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(theme, Json);
        if (bytes.Length > MaxManifest) throw Bad("The theme manifest exceeds 256 KiB.");
        return bytes;
    }

    internal static void Validate(ThemePackage package) => Validate(package,decodeImages:true);

    // Draft assets come only from validated packages or ReadImageAsset. Editing
    // a number or a title does not require decoding every full-resolution image.
    // Imports, application and exports still validate the actual bytes.
    internal static void ValidateDraft(ThemePackage package) => Validate(package,decodeImages:false);

    static void Validate(ThemePackage package,bool decodeImages)
    {
        var theme = package.Theme ?? throw Bad("Missing theme definition.");
        if (theme.Format != 1) throw Bad("This theme format is not supported by this version of JimmCL.");
        CheckText(theme.Name, 80, false, "name");
        CheckText(theme.Author, 120, true, "author");
        if (!ReleaseVersion.IsMatch(theme.Version ?? "") || !Version.TryParse(theme.Version, out _))
            throw Bad("Use a numeric theme version such as 1.0.0.");
        if (!ReleaseVersion.IsMatch(theme.MinimumLauncherVersion ?? "") ||
            !Version.TryParse(theme.MinimumLauncherVersion, out var minimum))
            throw Bad("Use a numeric minimum launcher version.");
        string current = UpdateReleaseParser.CurrentVersion().Split('-')[0].TrimEnd('r');
        if (minimum > Version.Parse(current)) throw Bad("This theme requires a newer launcher version.");
        if (theme.BaseTheme is not (0 or 42)) throw Bad("Choose Original Blue (0) or Star Blue (42).");
        CheckText(theme.Font, 160, true, "font");
        if (theme.Font.IndexOfAny([':', '/', '\\', '{', '}']) >= 0) throw Bad("Use an installed font family name, not a font file or URL.");
        if (theme.Layout is not { } layout || theme.Material is not { } material) throw Bad("Layout and material definitions are required.");
        if (theme.WindowShape?.CornerRadius is < 0 or > 32) throw Bad("WindowShape.CornerRadius must be between 0 and 32.");
        if (layout.SidebarSide is not ("left" or "right") || layout.HomeColumns is < 1 or > 2)
            throw Bad("Invalid sidebar side or home column count.");
        if (layout.Backdrop is not ("plain" or "ice" or "desktop")) throw Bad("Unknown backdrop. Choose desktop, plain or ice.");
        Range(layout.CardGap, 0, 64, "card gap");
        if (layout.ContentWidth != 0) Range(layout.ContentWidth, 480, 1600, "content width");
        ValidateMaterial(material);
        if (theme.WindowMaterial is { } window)
        {
            ValidateMaterial(window);
            Range(window.BackdropOpacity, 0, 1, "window backdrop opacity");
            Range(window.Refraction, 0, 1, "refraction");
        }
        ValidateNodes(theme.Shell, true); ValidateNodes(theme.Home, false);
        ValidateNodes(theme.Launch, "modes","profile","play","versions");
        if (theme.Pages is null || theme.Pages.Count > 32) throw Bad("A theme may contain at most 32 page layouts.");
        foreach (var (id, layoutNode) in theme.Pages)
        {
            if (!PageIds.Contains(id) || layoutNode is null) throw Bad("Unknown page layout target.");
            ValidateNodes(layoutNode, "content");
        }
        ThemeStyles.Validate(theme.Styles);
        ValidateCards(theme.Cards);
        if (package.Assets is null || package.Assets.Count > MaxEntries - 1) throw Bad("Too many theme assets.");
        long total = 0;
        var assetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, bytes) in package.Assets)
        {
            if (!assetNames.Add(name)) throw Bad("Case-colliding image file names are not portable.");
            if (bytes == null || (total += bytes.Length) > MaxAssets) throw Bad("Theme assets exceed 32 MiB.");
            if (decodeImages) ValidateImage(name, bytes);
            else ValidateAssetName(name);
        }
        foreach (string reference in ReferencedAssets(theme))
        {
            ValidateAssetName(reference);
            if (!package.Assets.Keys.Contains(reference, StringComparer.Ordinal))
                throw Bad("An image referenced by the theme is missing or its letter case differs.");
        }
        _ = SerializeManifest(theme);
    }

    internal static void ValidateMaterial(MaterialOptions material)
    {
        if (material is null || material.Kind is not ("solid" or "glass")) throw Bad("Unknown material kind.");
        Range(material.Opacity, .05, 1, "opacity"); Range(material.Blur, 0, 32, "blur");
        Range(material.Tint, 0, .3, "tint"); Range(material.Highlight, 0, 1, "highlight");
        Range(material.Noise, 0, .2, "noise"); Range(material.CornerRadius, 0, 32, "corner radius");
        Range(material.BorderWidth, 0, 3, "border width"); Range(material.Shadow, 0, 32, "shadow");
    }

    internal static void ValidateNodes(LayoutNode? root, bool shell) =>
        ValidateNodes(root, shell ? ["header", "navigation", "page"] : ["launch", "cards"]);

    internal static void ValidateNodes(LayoutNode? root, params string[] requiredSlots)
    {
        if (root is null) return;
        int count = 0;
        void Walk(LayoutNode node, int depth)
        {
            if (node is null || ++count > 128 || depth > 12) throw Bad("A layout exceeds the 128-node or 12-level limit.");
            if (node.Children is null || node.Children.Count > 32) throw Bad("Too many children in a layout node.");
            CheckText(node.Text, 2048, true, "layout text", allowNewlines: true);
            foreach (string value in new[] { node.Kind, node.Orientation, node.Slot, node.Target, node.Asset, node.Align, node.Ink })
                CheckText(value, 160, true, "layout attribute");
            foreach (string value in new[] { node.Rows, node.Columns, node.Margin, node.Padding })
                CheckText(value, 200, true, "layout geometry");
            if (node.Kind == "image") ValidateAssetName(node.Asset);
            if (node.Material is { } material)
            {
                if (node.Kind != "border") throw Bad("A local material is supported only on a border node.");
                ValidateMaterial(material);
            }
            foreach (var child in node.Children) Walk(child, depth + 1);
        }
        Walk(root, 1);
        try { ThemeLayout.Validate(root, requiredSlots); }
        catch (Exception error) when (error is FormatException or ArgumentException or OverflowException)
        { throw Bad("Invalid layout geometry."); }
    }

    static void ValidateCards(List<HomeCardSpec> cards)
    {
        if (cards is null || cards.Count > 32) throw Bad("A theme may contain at most 32 home cards.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            if (card is null || (!HomeCardSpec.Kinds.Contains(card.Kind) && CommunityCard.Find(card.Kind) is null))
                throw Bad("Unsupported home card kind; saved local pages cannot be shared in themes.");
            if (card.Kind != "custom" && !seen.Add(card.Kind)) throw Bad("Duplicate built-in home card.");
            CheckText(card.Title, 40, card.Kind != "custom", "card title");
            if (card.Markup is null || card.Markup.Length > HomeCardSpec.MaxMarkup) throw Bad("A custom card is too large.");
            if (!HomeCardSpec.Kinds.Contains(card.Icon)) throw Bad("Unknown home card icon.");
            if (card.Kind != "custom") continue;
            // Reuse the same restricted fragment parser as the existing editor.
            string markup = MainWindow.ValidateThemeCardMarkup(card.Markup);
            using var reader = XmlReader.Create(new StringReader("<Root xmlns:local='urn:jimmcl-help' xmlns:my='urn:jimmcl-help'>" + markup + "</Root>"),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = HomeCardSpec.MaxMarkup + 256 });
            XElement root;
            try { root = XElement.Load(reader); } catch (XmlException) { throw Bad("Invalid custom card markup."); }
            foreach (var attribute in root.Descendants().Attributes())
            {
                string name = attribute.Name.LocalName;
                if (!name.Contains("Color", StringComparison.OrdinalIgnoreCase) &&
                    name is not ("Foreground" or "Background" or "BorderBrush" or "Fill" or "Stroke")) continue;
                if (!Regex.IsMatch(attribute.Value, @"\A(?:Transparent|\{(?:DynamicResource|StaticResource) (?:ColorBrush[1-8]|ColorBrushBg1|JimmBlue)\})\z",
                        RegexOptions.CultureInvariant)) throw Bad("Custom card colors must use the built-in blue palette tokens.");
            }
        }
    }

    internal static void ValidateImage(string name, byte[] bytes)
    {
        ValidateAssetName(name);
        if (bytes.Length is < 1 or > MaxAsset) throw Bad("An image asset exceeds 8 MiB or is empty.");
        using var stream = new MemoryStream(bytes, false);
        using var codec = SKCodec.Create(new SKManagedStream(stream, false));
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp))
            throw Bad("Use a valid PNG, JPEG or WebP image.");
        var info = codec.Info;
        if (info.Width is < 1 or > 8192 || info.Height is < 1 or > 8192 || (long)info.Width * info.Height > 16 * 1024 * 1024)
            throw Bad("An image exceeds the 8192-pixel edge or 16-megapixel limit.");
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (codec.EncodedFormat == SKEncodedImageFormat.Png && extension != ".png" ||
            codec.EncodedFormat == SKEncodedImageFormat.Jpeg && extension is not (".jpg" or ".jpeg") ||
            codec.EncodedFormat == SKEncodedImageFormat.Webp && extension != ".webp")
            throw Bad("An image file extension does not match its content.");
        using var bitmap = new SKBitmap(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw Bad("An image is incomplete or cannot be decoded.");
    }

    internal static byte[] ReadImageAsset(string path, string assetName)
    {
        byte[] bytes = ReadBoundedFile(path, MaxAsset);
        ValidateImage(assetName, bytes);
        return bytes;
    }

    // Call after clearing/replacing a background or logo reference. A page or
    // layout image may still use the same entry, so never clear the whole map.
    internal static void PruneUnusedAssets(ThemePackage package)
    {
        var used = ReferencedAssets(package.Theme).ToHashSet(StringComparer.Ordinal);
        foreach (string name in package.Assets.Keys.Where(name => !used.Contains(name)).ToArray())
            package.Assets.Remove(name);
    }

    internal static void ValidateAssetName(string name)
    {
        if (name is null || !name.StartsWith("assets/", StringComparison.Ordinal) || !AssetName.IsMatch(name))
            throw Bad("Image assets must use a simple file name under assets/.");
        string stem = Path.GetFileNameWithoutExtension(name).Split('.')[0];
        if (Regex.IsMatch(stem, @"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw Bad("Reserved device names cannot be used for assets.");
    }

    static IEnumerable<string> ReferencedAssets(CommunityTheme theme)
    {
        if (theme.BackgroundAsset is null || theme.LogoAsset is null) throw Bad("Image references cannot be null.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (theme.BackgroundAsset.Length > 0) names.Add(theme.BackgroundAsset);
        if (theme.LogoAsset.Length > 0) names.Add(theme.LogoAsset);
        int count = 0;
        void Visit(LayoutNode? node, int depth)
        {
            if (node is null) return;
            if (++count > 512 || depth > 12 || node.Children is null) throw Bad("Invalid layout asset references.");
            if (node.Kind == "image")
            {
                ValidateAssetName(node.Asset);
                names.Add(node.Asset);
            }
            foreach (var child in node.Children) Visit(child, depth + 1);
        }
        Visit(theme.Shell, 1); Visit(theme.Home, 1); Visit(theme.Launch, 1);
        if (theme.Pages is null || theme.Pages.Count > 32) throw Bad("Invalid page layouts.");
        foreach (var page in theme.Pages.Values) Visit(page, 1);
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
            throw Bad("Image references must use identical letter case.");
        return names;
    }

    string ResolveAsset(CommunityTheme theme, string asset)
    {
        ValidateAssetName(asset);
        if (!Guid.TryParseExact(theme.StoredId, "N", out _)) throw Bad("Invalid local theme identity.");
        RejectLink(new DirectoryInfo(directory));
        string folder = Path.Combine(directory, theme.StoredId);
        RejectLink(new DirectoryInfo(folder));
        RejectLink(new DirectoryInfo(Path.Combine(folder, "assets")));
        return Path.Combine(folder, asset.Replace('/', Path.DirectorySeparatorChar));
    }

    static byte[] ReadBoundedFile(string path, int limit)
    {
        var file = new FileInfo(path);
        RejectLink(file);
        if (!file.Exists || file.Length is <= 0 || file.Length > limit) throw Bad("A theme file is missing, empty or too large.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ReadBounded(stream, (int)Math.Min(stream.Length,limit));
    }

    static byte[] ReadBounded(Stream stream, int limit)
    {
        byte[] buffer = new byte[limit + 1];
        int count = stream.ReadAtLeast(buffer, buffer.Length, false);
        if (count > limit) throw Bad("A theme file exceeds its size limit.");
        return buffer[..count];
    }

    static void RejectLink(FileSystemInfo item)
    {
        item.Refresh();
        if (item.Exists && (item.Attributes & FileAttributes.ReparsePoint) != 0)
            throw Bad("Linked theme files or directories are not supported.");
    }

    static void CheckText(string? value, int max, bool empty, string field, bool allowNewlines = false)
    {
        if (value is null || value.Length > max || !empty && string.IsNullOrWhiteSpace(value) ||
            value.Any(c => char.IsControl(c) && (!allowNewlines || c is not ('\r' or '\n' or '\t'))))
            throw Bad("Invalid theme " + field + ".");
    }

    static void Range(double value, double min, double max, string field)
    {
        if (!double.IsFinite(value) || value < min || value > max) throw Bad("Invalid theme " + field + ".");
    }

    static InvalidDataException Bad(string message) => new(message);
}
