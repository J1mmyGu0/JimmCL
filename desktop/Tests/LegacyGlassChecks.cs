using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class LegacyGlassChecks
{
    // Independent copy of the public 1.0.0 preview example, with only JSON
    // whitespace reduced. No installed application or machine path is read.
    const string PreviousExample = """
    {"Format":1,"Name":"Blue Glass Studio","Author":"JimmCL","Version":"1.0.0","MinimumLauncherVersion":"2.0.004",
     "BaseTheme":42,"Font":"","BackgroundAsset":"","LogoAsset":"",
     "Layout":{"Backdrop":"ice","SidebarSide":"right","HomeColumns":2,"CardGap":16,"ContentWidth":0},
     "Material":{"Kind":"glass","Opacity":0.52,"Blur":18,"Tint":0.035,"Highlight":0.75,"Noise":0.009,"CornerRadius":21,"BorderWidth":1,"Shadow":12},
     "WindowMaterial":{"DesktopBlur":true,"BackdropOpacity":0.28,"Kind":"glass","Opacity":0.22,"Blur":10,"Tint":0.045,"Highlight":0.8,"Noise":0.008,"CornerRadius":22,"BorderWidth":1.25,"Shadow":12},
     "Cards":[{"Kind":"version","Title":"","Markup":"","Icon":"custom","Hidden":false},{"Kind":"shortcuts","Title":"","Markup":"","Icon":"custom","Hidden":false},{"Kind":"tips","Title":"","Markup":"","Icon":"custom","Hidden":false}],
     "Shell":{"Kind":"grid","Rows":"48,*","Columns":"*,Auto","Children":[{"Kind":"slot","Slot":"header","ColumnSpan":2},{"Kind":"slot","Slot":"page","Row":1},{"Kind":"slot","Slot":"navigation","Row":1,"Column":1}]},
     "Home":{"Kind":"grid","Columns":"*,Auto","Children":[{"Kind":"slot","Slot":"cards"},{"Kind":"border","Margin":"0,20,20,20","Column":1,"Material":{"Kind":"glass","Opacity":0.61,"Blur":24,"Tint":0,"Highlight":0.9,"Noise":0,"CornerRadius":26,"BorderWidth":1.5,"Shadow":14},"Children":[{"Kind":"slot","Slot":"launch"}]}]},
     "Launch":{"Kind":"grid","Rows":"49,*,35,10,54","Margin":"20,0,20,20","Children":[{"Kind":"slot","Slot":"modes"},{"Kind":"slot","Slot":"profile","Row":1},{"Kind":"slot","Slot":"versions","Row":2},{"Kind":"slot","Slot":"play","Row":4}]},
     "Pages":{},"Styles":[{"Selector":"Button","Setters":{"CornerRadius":"14"}}]}
    """;
    static CommunityTheme Previous() => CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes(PreviousExample));
    static DesktopSettings Settings(CommunityTheme theme) => new() { CommunityTheme = theme,Theme = 0,
        CommunityThemeId = new string('a',32),Language = "en-US",Root = "game",Font = "User font",
        Background = "user-background.png",LogoImage = "user-logo.png",LogoMode = 3,LogoText = "Local identity",
        HomeCards = [new("custom","User card","<TextBlock Text=\"Keep me\"/>")],
        CommunityAppearanceBackup = new() { Theme = 0,Font = "Previous font",Cards = [new("tips")] } };

    internal static void Run(Action<bool,string> require)
    {
        var solid = new DesktopSettings { Theme=0, WindowShape = new() { CornerRadius=18,FloatingSidebar=true },
            HomeCards=[new("tips"),new("shortcuts")] };
        require(LegacyGlass.TryUpgrade(solid) && solid.CommunityTheme is { WindowMaterial:null, Home:not null, Layout.HomeColumns:2 } &&
            solid.HomeCards.Count==2 && solid.Theme==0 && !LegacyGlass.TryUpgrade(solid),
            "old solid shortcut adopts the shared layout once without changing the local card list");
        var v11 = MainWindow.GlassThemeExample();
        v11.Version = "1.1.0";
        v11.WindowMaterial = v11.WindowMaterial! with { Noise=.005, Shadow=8, BorderWidth=1 };
        v11.Material.Noise = .005;
        var tuned = CommunityThemeStore.Clone(v11);
        tuned.WindowMaterial = tuned.WindowMaterial! with { Refraction=.45, BorderWidth=2 };
        var old = Settings(v11);
        var edited = Settings(tuned);
        require(LegacyGlass.TryUpgrade(old) && old.CommunityTheme!.WindowMaterial is { Noise:0, Shadow:0, BorderWidth:0 }
            && old.CommunityTheme.Material.Noise == 0 && !LegacyGlass.TryUpgrade(old),"retire old stock animation and bright frame exactly once");
        require(LegacyGlass.TryUpgrade(edited) && edited.CommunityTheme!.WindowMaterial is { Refraction:.45, BorderWidth:2 },
            "preserve nonstandard light and frame values during migration");
        var oldJson = Encoding.UTF8.GetString(CommunityThemeStore.SerializeManifest(v11))
            .Replace("\"Refraction\":", "\"MotionSpeed\": 1.25, \"Refraction\":");
        var migrated = CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes(oldJson));
        require(oldJson.Contains("MotionSpeed") && !Encoding.UTF8.GetString(CommunityThemeStore.SerializeManifest(migrated)).Contains("MotionSpeed"),
            "obsolete motion cannot reappear after importing an older preset");
        var original = Previous();
        var settings = Settings(original);
        var backup = settings.CommunityAppearanceBackup;
        var cards = settings.HomeCards;
        require(LegacyGlass.TryUpgrade(settings),"recognize the original public Blue Glass Studio layout");
        var current = settings.CommunityTheme!;
        var expected = MainWindow.GlassThemeExample();
        require(current.Name == "JimmCL Glass" && current.Version == expected.Version && current.Shell == null &&
            current.Layout.SidebarSide == "left" && current.Launch == null && current.Home!.Columns == "Auto,*" && current.Styles.Count == 0,
            "untouched preview upgrades to the new native left-navigation layout");
        require(current.Material == expected.Material && current.WindowMaterial == expected.WindowMaterial,
            "unchanged preset materials adopt current glass defaults");
        require(current.Cards.SequenceEqual(original.Cards) && current.BaseTheme == original.BaseTheme &&
            settings.Theme == 0 && ReferenceEquals(cards,settings.HomeCards) && ReferenceEquals(backup,settings.CommunityAppearanceBackup) &&
            settings.Font == "User font" && settings.Background == "user-background.png" && settings.LogoImage == "user-logo.png" &&
            settings.LogoMode == 3 && settings.LogoText == "Local identity" && settings.CommunityThemeId == new string('a',32),
            "migration preserves current palette, cards, media, font, package identity and recovery backup");
        require(original.Name == "Blue Glass Studio" && original.Layout.SidebarSide == "right" && original.Material.Opacity == .52,
            "migration does not mutate the original loaded package object");
        require(!LegacyGlass.TryUpgrade(settings),"the migration is idempotent");

        var customized = Previous();
        customized.BaseTheme = 0; customized.Font = "Creator font"; customized.BackgroundAsset = "assets/background.png";
        customized.LogoAsset = "assets/logo.png"; customized.StoredId = new string('b',32);
        customized.Cards = [new("custom","Edited card","<TextBlock Text=\"Edited\"/>")];
        customized.Material = customized.Material with { Opacity = .81,Blur = 7 };
        customized.WindowMaterial = customized.WindowMaterial! with { DesktopBlur = false,BackdropOpacity = .63,CornerRadius = 11 };
        settings = Settings(customized);
        require(LegacyGlass.TryUpgrade(settings),"personal content and global material edits do not keep the obsolete stock layout");
        current = settings.CommunityTheme!;
        require(current.BaseTheme == 0 && current.Font == "Creator font" && current.BackgroundAsset == customized.BackgroundAsset &&
            current.LogoAsset == customized.LogoAsset && current.StoredId == customized.StoredId && current.Cards.SequenceEqual(customized.Cards) &&
            current.Material == customized.Material && current.WindowMaterial == customized.WindowMaterial,
            "global and window material edits and theme-owned content survive migration exactly");
        customized = Previous(); customized.WindowMaterial = null; settings = Settings(customized);
        require(LegacyGlass.TryUpgrade(settings) && settings.CommunityTheme!.WindowMaterial == null,
            "explicitly disabled window material is not silently enabled");

        var normalized = Previous();
        normalized.Shell!.Rows = "48.0, 1*"; normalized.Shell.Columns = "1*, auto";
        normalized.Shell.Padding = "0, 0"; normalized.Shell.Margin = "0,0,0,0";
        normalized.Home!.Columns = "1*, AUTO"; normalized.Home.Rows = "1*";
        normalized.Home.Children[1].Margin = "0.0, 20.0,20,20";
        normalized.Launch!.Rows = "49.0, 1*,35.0,10,54";
        normalized.Styles[0].Setters["CornerRadius"] = "14.0,14,14,14";
        require(LegacyGlass.TryUpgrade(Settings(normalized)),"equivalent whitespace, numeric and default serialization matches semantically");

        var edits = new (string Label,Action<CommunityTheme> Edit)[]
        {
            ("name",t => t.Name += " copy"), ("author",t => t.Author = "Creator"), ("version",t => t.Version = "1.0.1"),
            ("minimum version",t => t.MinimumLauncherVersion = "2.0.005"),
            ("layout",t => t.Layout.CardGap = 18), ("shell",t => t.Shell!.Children[1].Margin = "1"),
            ("home",t => t.Home!.Children.Reverse()), ("launch",t => t.Launch!.Rows = "50,*,35,10,54"),
            ("nested material",t => t.Home!.Children[1].Material!.Opacity = .62),
            ("style",t => t.Styles[0].Setters["CornerRadius"] = "15"),
            ("extra style",t => t.Styles.Add(new() { Selector = "Button",Setters = new() { ["Opacity"] = ".9" } })),
            ("page",t => t.Pages["language"] = new() { Kind = "slot",Slot = "content" }),
            ("unknown metadata",t => t.Extensions = new() { ["CreatorRevision"] = JsonSerializer.SerializeToElement(1) })
        };
        foreach (var (label,edit) in edits)
        {
            var theme = Previous(); edit(theme); settings = Settings(theme);
            byte[] before = JsonSerializer.SerializeToUtf8Bytes(settings.CommunityTheme);
            require(!LegacyGlass.TryUpgrade(settings) && ReferenceEquals(theme,settings.CommunityTheme) &&
                before.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(settings.CommunityTheme)),
                "user-edited " + label + " is left completely untouched");
        }
        CheckStartup(require);
    }

    static void CheckStartup(Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-legacy-glass-");
        var store = new CommunityThemeStore(root.FullName);
        var saved = store.Save(new(Previous(),[]));
        var settings = new DesktopSettings { Root = Path.Combine(root.FullName,"game"),Language = "en-US",
            Animations = false,ShowStartupLogo = false,UpdateMode = 2,HomeCards = [] };
        Directory.CreateDirectory(settings.Root);
        store.Apply(settings,saved);
        string manifest = Path.Combine(root.FullName,"themes",saved.StoredId,"theme.json");
        byte[] before = File.ReadAllBytes(manifest);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(root.FullName,settings);
            require(settings.CommunityTheme?.Name == "JimmCL Glass" && settings.CommunityTheme.Shell == null &&
                settings.CommunityTheme.Layout.SidebarSide == "left","startup migrates the old preset before shell initialization");
            require(before.SequenceEqual(File.ReadAllBytes(manifest)),"loading never rewrites the creator's stored package");
        }
        finally { window?.Close(); Dispatcher.UIThread.RunJobs(); root.Delete(true); }
    }
}
