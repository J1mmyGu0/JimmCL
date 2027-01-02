using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Maintenance;

internal static class AppearanceChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        require(Path.GetRelativePath(AppContext.BaseDirectory,ctx.Data).StartsWith("isolated-",StringComparison.Ordinal) &&
            ctx.Settings.UpdateMode == 2, "appearance checks require an isolated profile with updates disabled");
        IEnumerable<T> Visible<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        bool Has(string label) => Visible<TextBlock>().Any(c => c.Text == label);
        void Wait(Func<bool> ready, string message)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 3500) pump(8);
            require(ready(), $"Appearance {scale}x: {message}");
        }
        void Settle() => pump(motion ? 690 : 28);
        RadioButton Choice(int id) => Visible<RadioButton>().Single(b => b.Name == "RadioLauncherTheme" + id);
        void NoPclVersion()
        {
            // Keep author and license credits. Check specifically for a base version or version line.
            require(!Visible<TextBlock>().Any(t => Regex.IsMatch(t.Text ?? "",
                @"\bPCL\s*(?:版本|基版|Version|Release|Snapshot|快照|正式版|[vV])?\s*[:：]?\s*\d+(?:\.\d+)+",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)), "unexpected PCL version on the product page");
        }

        require(Has("启动游戏"), "appearance check should start at home");
        w.OpenPage("appearance");
        Wait(() => Has("原版蓝") && Has("星空蓝"), "theme choices");
        Settle();
        var blue = Choice(0);
        var star = Choice(42);
        var viewer = blue.GetVisualAncestors().OfType<ScrollViewer>().First();
        var font = Visible<ComboBox>().Single(c => c.Name == "UiGlobalFont");
        // Keep the first card's heading in frame while catching resets to zero.
        viewer.Offset = new Vector(0,12);
        pump(35);
        double offset = viewer.Offset.Y;
        int original = ctx.Settings.Theme;
        require(offset > 0 && original is 0 or 42, "scroll away from the top before switching themes");
        for (int i = 0; i < 8; i++)
        {
            int id = ctx.Settings.Theme == 0 ? 42 : 0;
            var next = id == 0 ? blue : star;
            var other = id == 0 ? star : blue;
            var expected = Color.Parse(id == 0 ? "#127AE1" : "#2B4BAD");
            click(next);
            pump(motion ? 300 : 35);
            require(ctx.Settings.Theme == id && LocalState.Load(ctx.Data).Theme == id &&
                next.IsChecked == true && other.IsChecked == false, $"theme click {i + 1} was not persisted");
            require(ReferenceEquals(next,Choice(id)) && viewer.IsAttachedToVisualTree() &&
                font.IsEffectivelyVisible && Math.Abs(viewer.Offset.Y - offset) < .6,
                $"theme click {i + 1} rebuilt or moved the page");
            var res = Application.Current!.Resources;
            require(res["ColorObject3"] is Color accent && accent == expected &&
                res["JimmBlue"] is ISolidColorBrush brush && brush.Color == expected, "stale accent color");
            CheckRenderedChoice(w,next,expected,require);
            if (i < 2) capture(id == 0 ? "appearance-original" : "appearance-star");
        }
        require(ctx.Settings.Theme == original, "the theme fixture must restore the initial choice");
        viewer.ScrollToEnd();
        Settle();
        capture("appearance-options");
        var hideAdd = Visible<CheckBox>().Single(b => b.Name == "Hide-home-add");
        var home = hideAdd.GetVisualAncestors().OfType<MyCard>().First();
        require(home.GetVisualDescendants().OfType<Button>().SequenceEqual([hideAdd]) &&
            !home.GetVisualDescendants().OfType<TextBox>().Any() &&
            home.GetVisualDescendants().OfType<TextBlock>().All(t => t.Text == "主页" || t.Text == hideAdd.Content as string),
            "home settings should only show the Add cards visibility toggle, without legacy controls or hints");
        var mask = Visible<CheckBox>().Single(b => b.Name == "Hide-modify");
        click(mask);
        Settle();
        require(w.Hidden("modify") && LocalState.Load(ctx.Data).HiddenPages.Contains("modify"),"hide modify setting");
        click(mask);
        Settle();
        require(!w.Hidden("modify"),"restore modify setting");
        var none = Visible<RadioButton>().Single(b => b.Name == "RadioLogoType0");
        none.BringIntoView(); Settle();
        click(none); pump(60);
        require(ctx.Settings.LogoMode == 0 && !Visible<Grid>().Any(g => g.Name == "PanTitleBrand"), "hide title logo");
        click(Visible<RadioButton>().Single(b => b.Name == "RadioLogoType1")); pump(60);
        require(ctx.Settings.LogoMode == 1 && Visible<Grid>().Any(g => g.Name == "PanTitleBrand"), "restore title logo");
        viewer.ScrollToHome(); Settle();
        CheckWriteFailure(w,ctx.Data,motion,capture,pump,require);
        CheckStartupLogoBackup(w,ctx.Data,require);
        SocialHidingChecks.Run(w,ctx,motion,pump,click,require);

        w.OpenPage("about");
        Wait(() => Visible<TextBlock>().Any(t => t.Name == "LabAboutVersion"), "about page");
        Settle();
        require(Visible<TextBlock>().Single(t => t.Name == "LabAboutVersion").Text == "2.0.006" && Has("PCL 原作者"),
            "about should show JimmCL 2.0.006 and keep the original author credit");
        require(Visible<SelectableTextBlock>().Any(t => t.Text?.Contains("1135741043") == true) &&
            Visible<Button>().Any(b => b.Name == "BtnAboutWebsite" && ToolTip.GetTip(b) as string == "https://jimmcl.yjlt.top/") &&
            Visible<Button>().Any(b => b.Name == "BtnAboutCopyGroup"), "About exposes the QQ group and website");
        NoPclVersion();
        capture("about-version");
        var updates = Visible<Button>().Single(b => b.Name == "BtnAboutUpdate");
        updates.BringIntoView();
        pump(60);
        click(updates);
        Wait(() => Has("更新设置") && Has("JimmCL 2.0.006"), "updates page version");
        Settle();
        NoPclVersion();
        require(Visible<TextBlock>().Single(t => t.Text == "JimmCL 2.0.006").Classes.Contains("versionHeading"),
            "update version must use the same legible numeric face as release headings");
        capture("updates-version");
        w.ShowHome();
        Wait(() => Has("启动游戏"), "return to home");
        Settle();
    }

    private static void CheckRenderedChoice(MainWindow w, RadioButton selected, Color expected, Action<bool,string> require)
    {
        var ring = selected.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "Ring");
        var label = selected.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == (string)selected.Content!);
        var start = label.TranslatePoint(default,selected)!.Value;
        require(start.Y >= -1 && start.Y + label.Bounds.Height <= selected.Bounds.Height + 1 &&
            label.Bounds.Height >= label.TextLayout.Height - 1, "radio caption clipped vertically");
        // A template can have correct bounds and still be clipped by its presenter.
        // Sample the rendered center and the four extremes of the ring at this DPI.
        using var frame = w.GetLastRenderedFrame() ?? throw new InvalidOperationException("missing theme frame");
        using var pixels = new WriteableBitmap(frame.PixelSize,frame.Dpi,PixelFormat.Bgra8888,AlphaFormat.Premul);
        using var buffer = pixels.Lock();
        frame.CopyPixels(buffer);
        var center = ring.TranslatePoint(new Point(ring.Bounds.Width/2,ring.Bounds.Height/2),w)!.Value;
        Color Pixel(double dx, double dy)
        {
            int x = (int)Math.Floor((center.X + dx) * w.RenderScaling);
            int y = (int)Math.Floor((center.Y + dy) * w.RenderScaling);
            if ((uint)x >= buffer.Size.Width || (uint)y >= buffer.Size.Height)
                throw new InvalidOperationException("theme indicator outside the frame");
            return Color.FromUInt32(unchecked((uint)Marshal.ReadInt32(buffer.Address,y*buffer.RowBytes + x*4)));
        }
        var dot = Pixel(0,0);
        require(Math.Abs(dot.R-expected.R) < 5 && Math.Abs(dot.G-expected.G) < 5 &&
            Math.Abs(dot.B-expected.B) < 5, $"theme dot did not render in the active color ({dot})");
        foreach (var (x,y) in new[] { (0,-1), (0,1), (-1,0), (1,0) })
            require(new[] { 7.5, 8, 8.5, 9 }.Any(r => Pixel(x*r,y*r).R < 200), "theme ring clipped");
    }

    private static void CheckStartupLogoBackup(MainWindow w, string parent, Action<bool,string> require)
    {
        var folder = Directory.CreateDirectory(Path.Combine(parent,"logo-" + Guid.NewGuid().ToString("N")));
        try
        {
            using var profile = new DesktopContext(w,Path.Combine(folder.FullName,"target"));
            profile.Http.Dispose();
            var source = folder.CreateSubdirectory("legacy").FullName;
            ImportedPreferences Scan(string ini)
            {
                File.WriteAllText(Path.Combine(source,"Setup.ini"),ini);
                return LegacyMigration.Scan(source,profile).Preferences;
            }
            const string key = nameof(DesktopSettings.ShowStartupLogo);
            require(profile.Settings.ShowStartupLogo && Scan("UiLauncherLogo:invalid").ShowStartupLogo == null,
                "missing or invalid legacy logo settings should keep the default");
            var off = Scan("UiLauncherLogo:False");
            var preview = LegacyMigration.ApplyPreferences(profile,off,preserveExisting:true,apply:false);
            require(preview.Applied.Contains(key) && !preview.SaveNeeded && profile.Settings.ShowStartupLogo,
                "legacy logo preview mutated the profile");
            require(LegacyMigration.ApplyPreferences(profile,off,true,true).SaveNeeded && !profile.Settings.ShowStartupLogo,
                "legacy logo opt-out was lost");
            var on = Scan("UiLauncherLogo=True");
            require(LegacyMigration.ApplyPreferences(profile,on,true,true).Preserved.Contains(key) && !profile.Settings.ShowStartupLogo,
                "preserve-existing overwrote the logo opt-out");
            require(LegacyMigration.ApplyPreferences(profile,on,false,true).SaveNeeded && profile.Settings.ShowStartupLogo,
                "explicit logo opt-in was ignored");
            foreach (bool value in new[] { false, true })
            {
                profile.Settings.ShowStartupLogo = value;
                var pack = BackupPacks.CreateBackup(profile,folder.FullName);
                using (var archive = ZipFile.OpenRead(pack.Path))
                using (var ini = new StreamReader(archive.GetEntry("JimmCL/Setup.ini")!.Open()))
                    require(Scan(ini.ReadToEnd()).ShowStartupLogo == value, "backup INI lost the original launcher preference");
                profile.Settings.ShowStartupLogo = !value;
                profile.Save();
                var plan = BackupPacks.Inspect(profile,pack.Path);
                require(plan.Settings.ShowStartupLogo == value && BackupPacks.Restore(profile,plan).SettingsRestored &&
                    LocalState.Load(profile.Data).ShowStartupLogo == value, "backup manifest lost the logo choice");
            }
            var legacy = Path.Combine(folder.FullName,"old.zip");
            using (var archive = ZipFile.Open(legacy,ZipArchiveMode.Create))
            using (var manifest = new StreamWriter(archive.CreateEntry("JimmCL-backup.json").Open()))
                manifest.Write("""{"format":"jimmcl-desktop-maintenance","version":1,"kind":"backup","settings":{"Theme":42}}""");
            profile.Settings.ShowStartupLogo = false;
            BackupPacks.Restore(profile,BackupPacks.Inspect(profile,legacy));
            require(!LocalState.Load(profile.Data).ShowStartupLogo, "a pre-logo backup re-enabled the startup logo");
        }
        finally { folder.Delete(true); }
    }

    private static void CheckWriteFailure(MainWindow w, string parent, bool motion, Action<string> capture,
        Action<int> pump, Action<bool,string> require)
    {
        var folder = Directory.CreateDirectory(Path.Combine(parent,"blocked-" + Guid.NewGuid().ToString("N")));
        try
        {
            using var blocked = new DesktopContext(w,folder.FullName);
            blocked.Http.Dispose();
            blocked.Settings.Language = "zh-CN";
            var target = Path.Combine(folder.FullName,"desktop.json");
            Directory.CreateDirectory(target); // A directory blocks the atomic rename on every platform.
            var hints = w.GetVisualDescendants().OfType<StackPanel>().Single(c => c.Name == "PanHint");
            IEnumerable<Border> Warnings() => hints.Children.OfType<Border>().Where(c =>
                c.Child is TextBlock label && label.Text?.StartsWith("设置未保存",StringComparison.Ordinal) == true);
            blocked.Settings.Theme = 42;
            blocked.Save();
            pump(motion ? 390 : 30);
            require(Warnings().Count() == 1 && Warnings().Single().Background is LinearGradientBrush gradient &&
                gradient.GradientStops[0].Color.R == 255, "missing red write failure warning");
            capture("appearance-write-failure");
            // Dismiss just the test warning, so ordinary hint merging cannot hide a duplicate report.
            hints.Children.Remove(Warnings().Single());
            blocked.Settings.Theme = 0;
            blocked.Save();
            blocked.Save();
            pump(25);
            require(!Warnings().Any() && !folder.EnumerateFiles("*.tmp").Any(), "duplicate error or leaked temporary settings");
            Directory.Delete(target);
            blocked.Save();
            require(File.Exists(target) && LocalState.Load(folder.FullName).Theme == 0 && !Warnings().Any(),
                "retry did not persist the latest edit");
        }
        finally { folder.Delete(true); }
    }
}
