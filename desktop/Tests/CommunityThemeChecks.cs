using System.IO.Compression;
using System.Text;
using System.Text.Json;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;
using SkiaSharp;

internal static class CommunityThemeChecks
{
    internal static void Run(Action<bool, string> require)
    {
        var scratch = Directory.CreateTempSubdirectory("jimmcl-theme-checks-");
        try
        {
            string data = Path.Combine(scratch.FullName, "profile");
            Directory.CreateDirectory(data);
            var store = new CommunityThemeStore(data);
            var theme = new CommunityTheme
            {
                Name = "Blue glass desk", Author = "Test creator", BaseTheme = 0,
                BackgroundAsset = "assets/background.png", LogoAsset = "assets/logo.png",
                Layout = new() { HomeColumns = 2, SidebarSide = "right", CardGap = 18, Backdrop = "ice" },
                Material = new() { Kind = "glass", Blur = 12, Tint = .1, Highlight = .4, Noise = .05, Shadow = 8 },
                Cards = [new("version"), new("shortcuts"), new("custom", "A note", "<TextBlock Text=\"Hello\"/>")],
                Shell = new()
                {
                    Kind = "grid", Rows = "48,*", Columns = "220,*", Children =
                    [new() { Kind = "slot", Slot = "header", ColumnSpan = 2 },
                     new() { Kind = "slot", Slot = "navigation", Row = 1 },
                     new() { Kind = "slot", Slot = "page", Row = 1, Column = 1 }]
                },
                Home = new()
                {
                    Kind = "stack", Orientation = "horizontal", Gap = 16, Children =
                    [new() { Kind = "slot", Slot = "launch", Width = 260 },
                     new() { Kind = "slot", Slot = "cards" }]
                },
                Pages = new()
                {
                    ["settings"] = new() { Kind = "border", Padding = "12", Material = new() { Kind = "glass", Blur = 20, Opacity = .8 },
                        Children = [new() { Kind = "slot", Slot = "content" }] }
                },
                Extensions = new() { ["CreatorNote"] = JsonSerializer.SerializeToElement("kept for future readers") }
            };
            byte[] png = Png();
            var package = new ThemePackage(theme, new() { ["assets/background.png"] = png, ["assets/logo.png"] = png });
            CommunityThemeStore.Validate(package);
            string archive = Path.Combine(scratch.FullName, "layout.jimmtheme");
            store.Export(archive, package);
            var preview = store.ReadPackage(archive);
            require(!Directory.Exists(Path.Combine(data, "themes")), "theme preview writes no imported theme state");
            require(preview.Theme.Name == theme.Name && preview.Theme.Author == theme.Author && preview.Theme.BaseTheme == 0 &&
                preview.Theme.Layout.SidebarSide == "right" && preview.Theme.Material.Kind == "glass" &&
                preview.Theme.Shell!.Children[2].Slot == "page" && preview.Theme.Home!.Children[0].Width == 260,
                "theme archive preserves creator, layout tree and material settings");
            require(preview.Theme.Extensions!["CreatorNote"].GetString() == "kept for future readers" &&
                preview.Assets["assets/logo.png"].SequenceEqual(png), "theme roundtrip preserves metadata and image bytes");
            require(preview.Theme.Layout.Backdrop == "ice", "built-in ice backdrop survives package roundtrip");
            var readable = new CommunityTheme { Name = "冰蓝工作台", Author = "创作者", Home = new() { Children = [new() { Kind = "slot", Slot = "launch" }, new() { Kind = "slot", Slot = "cards" }] } };
            string readableJson = Encoding.UTF8.GetString(CommunityThemeStore.SerializeManifest(readable));
            var readableRoundTrip = CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes(readableJson));
            require(readableJson.Contains("冰蓝工作台") && readableJson.Contains("创作者") && !readableJson.Contains("\"RowSpan\"") &&
                readableRoundTrip.Home!.Children[0].RowSpan == 1 && readableRoundTrip.Home.Orientation == "vertical",
                "authored JSON preserves Chinese and safely omits redundant node defaults");

            var saved = store.ImportPackage(preview);
            require(Guid.TryParseExact(saved.StoredId, "N", out _) &&
                File.Exists(Path.Combine(data, "themes", saved.StoredId, "assets", "logo.png")),
                "accepted package installs only into a newly managed theme folder");
            var settings = new DesktopSettings
            {
                Root = Path.Combine(data, "games"), ProfileCredential = "private-account-marker", ProfileName = "PrivatePlayer",
                JavaPath = "private-java-path", Version = "private-game-version", Theme = 42,
                Font = "Original local font", Background = Path.Combine(data, "own-background.png"),
                LogoMode = 2, LogoText = "My own logo", LogoImage = Path.Combine(data, "own-logo.png"),
                HomeCards = [new("custom", "Original card", "<TextBlock Text=\"Do not lose me\"/>")]
            };
            store.Apply(settings, saved);
            require(settings.Theme == 0 && settings.CommunityThemeId == saved.StoredId &&
                settings.Background.StartsWith(Path.Combine(data, "themes", saved.StoredId), StringComparison.Ordinal) &&
                settings.LogoMode == 3 && settings.HomeCards.Count == 3,
                "theme application restores visual settings and resolves portable image paths");
            require(settings.ProfileCredential == "private-account-marker" && settings.ProfileName == "PrivatePlayer" &&
                settings.JavaPath == "private-java-path" && settings.Version == "private-game-version",
                "theme application preserves account, game and launch settings");
            var captured = store.CapturePackage(settings);
            string capturedJson = Encoding.UTF8.GetString(CommunityThemeStore.SerializeManifest(captured.Theme));
            require(!capturedJson.Contains("private-") && !capturedJson.Contains("PrivatePlayer") &&
                !capturedJson.Contains(data, StringComparison.OrdinalIgnoreCase) && !capturedJson.Contains(saved.StoredId),
                "portable theme exports contain no account fields, local paths or storage identity");
            require(captured.Assets.Count == 2, "capturing an applied theme includes portable media assets");
            LocalState.Save(data, settings);
            var reloaded = LocalState.Load(data);
            store.Restore(reloaded);
            require(reloaded.CommunityTheme?.StoredId == saved.StoredId && reloaded.CommunityTheme.Material.Blur == 12,
                "theme selection and material survive a real local settings save and reload");
            require(reloaded.CommunityTheme!.Pages["settings"].Material!.Blur == 20,
                "per-page layout and per-border material survive settings persistence");
            var second = CommunityThemeStore.Clone(saved);
            second.Name = "Second layout"; second.BaseTheme = 42;
            store.Apply(reloaded, second);
            store.RestorePreviousAppearance(reloaded);
            require(reloaded.CommunityTheme is null && reloaded.CommunityThemeId.Length == 0 && reloaded.CommunityAppearanceBackup is null &&
                reloaded.Theme == 42 && reloaded.Font == "Original local font" && reloaded.Background == Path.Combine(data, "own-background.png") &&
                reloaded.LogoMode == 2 && reloaded.LogoText == "My own logo" && reloaded.LogoImage == Path.Combine(data, "own-logo.png") &&
                reloaded.HomeCards.Count == 1 && reloaded.HomeCards[0].Title == "Original card",
                "reset after switching themes and restarting restores the original user cards, font, wallpaper and logo");
            var neverThemed = new DesktopSettings { Font = "User font", Background = "User wallpaper", LogoImage = "User logo", HomeCards = [new("tips")] };
            store.RestorePreviousAppearance(neverThemed);
            require(neverThemed.Font == "User font" && neverThemed.Background == "User wallpaper" && neverThemed.LogoImage == "User logo" &&
                neverThemed.HomeCards.Single().Kind == "tips", "reset without an imported theme does not erase independent user media or cards");

            var noAssets = new ThemePackage(new CommunityTheme { Name = "Config template" }, new());
            string json = Path.Combine(scratch.FullName, "layout.json");
            store.Export(json, noAssets);
            require(store.ReadPackage(json).Theme.Name == "Config template", "raw JSON theme authoring roundtrips");
            Directory.CreateDirectory(Path.Combine(scratch.FullName, "assets"));
            File.WriteAllBytes(Path.Combine(scratch.FullName, "assets", "background.png"), png);
            var rawAssetTheme = new CommunityTheme { Name = "Raw assets", BackgroundAsset = "assets/background.png" };
            File.WriteAllBytes(json, CommunityThemeStore.SerializeManifest(rawAssetTheme));
            require(store.ReadPackage(json).Assets["assets/background.png"].SequenceEqual(png),
                "raw JSON only loads referenced relative package assets");

            void Rejected(Action action, string name)
            {
                bool rejected = false;
                try { action(); }
                catch (Exception error) when (error is InvalidDataException or JsonException or System.Xml.XmlException) { rejected = true; }
                require(rejected, name);
            }
            void BadTheme(Action<CommunityTheme> change, string name)
            {
                var invalid = CommunityThemeStore.Clone(theme);
                change(invalid);
                Rejected(() => CommunityThemeStore.Validate(new(invalid, package.Assets)), name);
            }
            BadTheme(t => t.BaseTheme = 7, "community theme rejects an unsupported accent palette");
            BadTheme(t => t.Format = 2, "unknown theme format is rejected");
            BadTheme(t => t.MinimumLauncherVersion = "99999.0.0", "newer-launcher requirement is enforced before import");
            BadTheme(t => t.Material.Blur = double.NaN, "non-finite material values are rejected");
            BadTheme(t => t.Material.Opacity = .01, "unreadable material opacity is rejected");
            BadTheme(t => t.Material.Noise = .5, "excessive material noise is rejected");
            BadTheme(t => t.Layout.SidebarSide = "hidden", "layout options cannot hide navigation through an invalid side");
            BadTheme(t => t.Layout.Backdrop = "red", "built-in backdrops do not admit arbitrary colors");
            BadTheme(t => t.Font = "https://example.test/font.ttf", "font URL inputs are rejected");
            BadTheme(t => t.BackgroundAsset = "../profile.json", "asset path traversal is rejected");
            BadTheme(t => t.BackgroundAsset = "assets/missing.png", "missing referenced image is rejected");
            BadTheme(t => t.Shell!.Children.Add(new() { Kind = "slot", Slot = "page" }), "duplicate functional slots are rejected");
            BadTheme(t => t.Shell!.Children.RemoveAt(0), "shell cannot omit the header recovery controls");
            BadTheme(t => t.Home!.Children[0].Slot = "accounts", "layout cannot instantiate account controls as a custom slot");
            BadTheme(t => t.Home!.Children[0].Kind = "execute", "layout cannot execute a custom node type");
            BadTheme(t => t.Pages["settings"].Children.Clear(), "page layout must keep the real page content slot");
            BadTheme(t => t.Pages["unknown-page"] = new() { Kind = "slot", Slot = "content" }, "unknown page layout targets are rejected");
            BadTheme(t => t.WindowMaterial = new() { BackdropOpacity = 1.1 }, "window backdrop opacity is bounded");
            BadTheme(t => t.WindowShape = new() { CornerRadius = 33 }, "standalone window corners are bounded");
            BadTheme(t => t.WindowMaterial = new() { Refraction = 1.1 }, "refraction is bounded");
            BadTheme(t => t.WindowMaterial = new() { Blur = 48 }, "window blur uses the same limits as the per-card material");
            BadTheme(t => t.Launch = new() { Kind = "slot", Slot = "profile" }, "custom launch layout must retain all native actions");
            BadTheme(t => t.Launch = new() { Children = [new() { Kind = "slot", Slot = "modes" },
                new() { Kind = "slot", Slot = "profile" }, new() { Kind = "slot", Slot = "play" },
                new() { Kind = "slot", Slot = "versions" }, new() { Kind = "image", Asset = "assets/missing.png" }] },
                "custom launch image must be included in the package");
            BadTheme(t => t.Pages["home"] = new() { Kind = "slot", Slot = "content" }, "home customization uses Home rather than the page override map");
            BadTheme(t => t.Pages["settings"].Material!.Blur = double.PositiveInfinity, "per-border material values are bounded");
            BadTheme(t => t.Home!.Children[0].Material = new(), "material on a non-border node is rejected instead of silently ignored");
            BadTheme(t => t.Pages = null!, "null page collections are rejected");
            BadTheme(t => t.Home!.Margin = "-200", "negative margins cannot cover recovery controls");
            BadTheme(t => t.Cards = [new("custom", "Red", "<TextBlock Foreground=\"Red\" Text=\"x\"/>")],
                "custom cards cannot import arbitrary accent colors");
            BadTheme(t => t.Cards = [new("custom", "Bad", "<Button Click=\"Execute\"/>")],
                "custom cards cannot import executable control markup");
            BadTheme(t => t.Cards = [new("saved-home")], "local saved-page references cannot escape into theme exports");
            var blueCard = CommunityThemeStore.Clone(theme);
            blueCard.Cards = [new("custom", "Blue", "<TextBlock Foreground=\"{DynamicResource JimmBlue}\" Text=\"hello\"/>")];
            CommunityThemeStore.Validate(new(blueCard, package.Assets));
            require(true, "custom cards accept the active built-in blue token");
            Rejected(() => CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes("{\"Name\":\"a\",\"name\":\"b\"}")),
                "case-insensitive duplicate JSON fields are rejected");
            Rejected(() => CommunityThemeStore.ValidateImage("assets/CON.png", png), "Windows reserved image names are rejected");
            Rejected(() => CommunityThemeStore.ValidateImage("assets/fake.jpg", png), "mismatched image content and extension are rejected");
            Rejected(() => CommunityThemeStore.ValidateImage("assets/broken.png", [1, 2, 3]), "corrupt image content is rejected");
            Rejected(() => store.Export(Path.Combine(scratch.FullName, "with-assets.json"), package),
                "single raw JSON export cannot silently omit image assets");

            void Archive(string name, Action<ZipArchive> extra)
            {
                string bad = Path.Combine(scratch.FullName, name + ".jimmtheme");
                using (var file = File.Create(bad))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
                {
                    using (var manifest = zip.CreateEntry("theme.json").Open()) manifest.Write(CommunityThemeStore.SerializeManifest(noAssets.Theme));
                    extra(zip);
                }
                Rejected(() => store.ReadPackage(bad), name);
            }
            Archive("zip path traversal is rejected", zip => { using var entry = zip.CreateEntry("../escape.png").Open(); entry.Write(png); });
            Archive("case-colliding ZIP manifests are rejected", zip => { using var entry = zip.CreateEntry("THEME.JSON").Open(); entry.Write([123, 125]); });
            Archive("ZIP symlink assets are rejected", zip =>
            {
                var entry = zip.CreateEntry("assets/link.png"); entry.ExternalAttributes = unchecked((int)0xA1FF0000);
                using var stream = entry.Open(); stream.Write(png);
            });
            Archive("compressed oversized images are rejected", zip =>
            {
                using var stream = zip.CreateEntry("assets/bomb.png", CompressionLevel.SmallestSize).Open();
                stream.Write(new byte[CommunityThemeStore.MaxAsset + 1]);
            });
            require(!File.Exists(Path.Combine(scratch.FullName, "escape.png")), "theme preview never extracts a traversing ZIP entry");
            require(!Directory.EnumerateDirectories(Path.Combine(data, "themes"), ".import-*").Any(),
                "completed import leaves no staging directories");
            var pruning = new ThemePackage(CommunityThemeStore.Clone(theme), new(package.Assets)
                { ["assets/unused.png"] = png });
            pruning.Theme.BackgroundAsset = pruning.Theme.LogoAsset = "";
            pruning.Theme.Pages["settings"] = new()
            {
                Kind = "grid", Rows = "Auto,*", Children =
                [new() { Kind = "image", Asset = "assets/logo.png" }, new() { Kind = "slot", Slot = "content", Row = 1 }]
            };
            CommunityThemeStore.PruneUnusedAssets(pruning);
            require(pruning.Assets.Count == 1 && pruning.Assets.ContainsKey("assets/logo.png"),
                "clearing background/logo prunes unused files but preserves page image assets");
        }
        finally { scratch.Delete(true); }
    }

    static byte[] Png()
    {
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(SKColors.LightBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
