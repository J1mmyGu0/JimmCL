using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Gallery;
using NumericText = JimmCL.Desktop.ResourcesUi.NumericText;
using SkiaSharp;

internal static class GalleryChecks
{
    private static string WriteImage(string path, string color, DateTime utc, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var bitmap = new SKBitmap(32, 18))
        {
            using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColor.Parse(color));
            using var data = bitmap.Encode(format, 90);
            File.WriteAllBytes(path, data.ToArray());
        }
        File.SetLastWriteTimeUtc(path, utc);
        return path;
    }

    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        require(Path.GetRelativePath(AppContext.BaseDirectory, ctx.Data).StartsWith("isolated-", StringComparison.Ordinal) &&
                ctx.Settings.UpdateMode == 2, "gallery checks require an isolated profile with updates disabled");
        var numericLabel = new TextBlock { Text = "26.2", FontWeight = FontWeight.SemiBold };
        NumericText.UseLegibleBoldFace(numericLabel);
        require(numericLabel.Classes.Contains("versionHeading"), "bold numeric labels use the real family face");
        numericLabel.FontWeight = FontWeight.Normal;
        NumericText.UseLegibleBoldFace(numericLabel);
        require(!numericLabel.Classes.Contains("versionHeading"), "regular numeric labels keep the regular PCL face");
        numericLabel.FontWeight = FontWeight.SemiBold;
        numericLabel.Text = "version";
        NumericText.UseLegibleBoldFace(numericLabel);
        require(!numericLabel.Classes.Contains("versionHeading"), "non-numeric labels do not keep the numeric heading face");
        IEnumerable<T> Visible<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        bool Has(string label) => Visible<TextBlock>().Any(c => c.Text == label);
        void Wait(Func<bool> ready, string message)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 6000) pump(10);
            if (!ready())
            {
                var states = Visible<TextBlock>().Take(24).Select(t => t.Text);
                Console.WriteLine($"Gallery Wait failed ({scale}x, motion={motion}) {message}; tiles={w.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("galleryTile"))}; folders={w.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("galleryFolder"))}; texts={string.Join(" | ", states)}");
            }
            require(ready(), $"Gallery {scale}x: {message}");
        }
        string Label(Button button) => AutomationProperties.GetName(button) ?? button.Content as string ?? "";
        bool IsTab(Button button, string label) => button.Classes.Contains("side") &&
            (Label(button) == label || button.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == label));
        Button Tab(string label) => Visible<Button>().First(button => IsTab(button, label));
        List<Button> Tiles() => Visible<Button>().Where(button => button.Classes.Contains("galleryTile")).ToList();
        string? TileName(int index) => index < Tiles().Count ? (Tiles()[index].Tag as ScreenshotItem)?.FileName : null;
        bool ThumbLoaded(Button button) => button.GetVisualDescendants().OfType<Image>().Any(image =>
            image.Name == "GalleryThumb" && image.IsVisible && image.Source != null);
        int LoadedCount() => Tiles().Count(ThumbLoaded);

        // The gallery belongs to the selected version's actual game directory, not a global collection.
        ctx.SelectVersion("Test-1");
        ctx.For("Test-1").Name = "26.2";
        ctx.For("gallery-decoy").Name = "26.3";
        ctx.Save();
        w.ShowHome();
        Wait(() => Visible<TextBlock>().Any(t => t.Text == "26.2") &&
                   Visible<Button>().Any(button => button.Classes.Contains("launchAction")),
            "home shows the numeric selected version");
        var launchButton = Visible<Button>().First(button => button.Classes.Contains("launchAction"));
        var launchTipContent = ToolTip.GetTip(launchButton) as TextBlock;
        require(launchTipContent is { Text: "26.2", TextWrapping: TextWrapping.NoWrap },
            "launch tooltip carries the numeric version caption on one unwrapped line");
        ToolTip.SetIsOpen(launchButton, true);
        Wait(() => w.GetVisualDescendants().OfType<ToolTip>().Any(t => t.IsEffectivelyVisible), "launch tooltip opens");
        var launchTip = w.GetVisualDescendants().OfType<ToolTip>().First(t => t.IsEffectivelyVisible);
        var launchTipText = launchTip.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == "26.2");
        require(launchTipText != null && launchTipText.TextWrapping == TextWrapping.NoWrap &&
                launchTipText.TextLayout.TextLines.Count == 1,
            "opened launch tooltip keeps the whole numeric version on one line");
        ToolTip.SetIsOpen(launchButton, false);
        pump(60);
        string root = ctx.Root;
        string screens = Path.Combine(ctx.Instance, "screenshots");
        Directory.CreateDirectory(screens);
        WriteImage(Path.Combine(screens, "old-2.png"), "#AA2222", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        WriteImage(Path.Combine(screens, "beta.jpg"), "#2222AA", new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc), SKEncodedImageFormat.Jpeg);
        WriteImage(Path.Combine(screens, "alpha.png"), "#22AA22", new DateTime(2025, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        WriteImage(Path.Combine(screens, "uppercase.PNG"), "#AAAA22", new DateTime(2024, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        string broken = Path.Combine(screens, "broken.webp");
        File.WriteAllText(broken, "this is not an image");
        File.SetLastWriteTimeUtc(broken, new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllBytes(Path.Combine(screens, "zero.png"), []);
        File.WriteAllText(Path.Combine(screens, "notes.txt"), "not a screenshot");
        WriteImage(Path.Combine(screens, "nested", "inner.png"), "#999999", new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        WriteImage(Path.Combine(root, "versions", "gallery-decoy", "screenshots", "decoy.png"), "#8844AA",
            new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc));

        static DateTime Utc(int month) => new(2025, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var scan = ScreenshotIndex.ScanFolder(screens);
        require(scan.Items.Count == 5 && scan.Items.Select(item => item.FileName).OrderBy(x => x).SequenceEqual(
                    ["alpha.png", "beta.jpg", "broken.webp", "old-2.png", "uppercase.PNG"]),
            "version gallery scan aggregates one folder, honoring extensions and skipping zero/non-image/nested files");
        require(scan.Warnings.Count == 0 && scan.Items.All(item => item.Path.StartsWith(screens, StringComparison.OrdinalIgnoreCase)),
            "version gallery scan never includes other versions and has no warnings for a readable folder");
        require(scan.Items.Select(item => item.TakenUtc).SequenceEqual(new[] {
                    new DateTimeOffset(Utc(4)), new DateTimeOffset(Utc(3)), new DateTimeOffset(Utc(2)),
                    new DateTimeOffset(Utc(1)), new DateTimeOffset(2024, 12, 1, 0, 0, 0, TimeSpan.Zero) }),
            "version gallery scan sorts newest first");
        require(ScreenshotIndex.Sort(scan.Items, false).Select(item => item.FileName)
                    .SequenceEqual(["uppercase.PNG", "old-2.png", "beta.jpg", "alpha.png", "broken.webp"]),
            "version gallery oldest-first sorting is exact");
        var missing = ScreenshotIndex.ScanFolder(Path.Combine(root, "no-such-gallery-folder"));
        require(missing.Items.Count == 0 && missing.Warnings.Count == 0, "missing screenshot folders scan as empty without throwing");

        // The new entry is a tab inside version settings (not a top-level gallery tab).
        w.OpenPage("instance");
        Wait(() => Visible<Button>().Any(button => IsTab(button, "图库")) && Has("概览"), "version settings exposes the Gallery tab");
        require(IsTab(Tab("概览"), "概览") && IsTab(Tab("设置"), "设置") && IsTab(Tab("图库"), "图库"),
            "Gallery joins the existing version-settings tabs");
        click(Tab("图库"));
        Wait(() => Tiles().Count == 5 && Has("5 张截图") && Has(screens),
            "version Gallery scans only the selected instance screenshot folder");
        require(Visible<TextBlock>().Any(t => t.Text == "26.2" && t.FontSize == 20 &&
                t.FontWeight == FontWeight.SemiBold && t.Classes.Contains("versionHeading")),
            "numeric version Gallery title uses the real bold numeric face");
        require(!Has("全部文件夹") && !Has("文件夹列表") && !Visible<Button>().Any(button => button.Classes.Contains("galleryFolder")),
            "version Gallery has no global folder sidebar");
        require(Tiles().All(button => (button.Tag as ScreenshotItem)?.Path.StartsWith(screens, StringComparison.OrdinalIgnoreCase) == true) &&
                !Tiles().Any(button => (button.Tag as ScreenshotItem)?.FileName == "decoy.png"),
            "version Gallery only shows screenshots of the current instance");
        capture("gallery-version");

        // Sorting, lazy thumbnails and broken placeholder.
        var sort = Visible<ComboBox>().First(box => box.ItemsSource?.Cast<object>().Any(item => item.ToString() == "最新优先") == true);
        sort.SelectedIndex = 1;
        Wait(() => TileName(0) == "uppercase.PNG", "oldest-first sorting reorders the version gallery");
        sort.SelectedIndex = 0;
        Wait(() => TileName(0) == "broken.webp", "newest-first sorting restores the version gallery");
        Wait(() => LoadedCount() > 0, "a visible valid screenshot loads its thumbnail");
        var brokenButton = Tiles().Single(button => button.Tag is ScreenshotItem item && item.FileName == "broken.webp");
        pump(120);
        require(!ThumbLoaded(brokenButton), "a corrupt screenshot keeps the placeholder instead of crashing");

        // Preview overlay; returning to the gallery keeps the tiles and refresh works.
        click(Tiles()[0]);
        Wait(() => w.GetVisualDescendants().OfType<Grid>().Any(grid => grid.Name == "GalleryViewer" && grid.IsEffectivelyVisible),
            "clicking a tile opens the preview overlay");
        var viewer = w.GetVisualDescendants().OfType<Grid>().First(grid => grid.Name == "GalleryViewer");
        TextBlock ViewerText(string name) => viewer.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == name);
        Image ViewerImage() => viewer.GetVisualDescendants().OfType<Image>().First(image => image.Name == "GalleryViewerImage");
        Wait(() => ViewerText("GalleryViewerCounter").Text == "1 / 5" && ViewerText("GalleryViewerError").IsVisible,
            "broken preview shows an error state without blocking navigation");
        w.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Wait(() => ViewerText("GalleryViewerCounter").Text == "2 / 5" && ViewerImage().Source != null && ViewerImage().IsVisible,
            "Right loads the next good image");
        require(ViewerText("GalleryViewerError").IsVisible == false, "good preview clears the previous error");
        w.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Wait(() => ViewerText("GalleryViewerCounter").Text == "3 / 5" && ViewerImage().Source != null, "Right navigates to the next image");
        w.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Wait(() => ViewerText("GalleryViewerCounter").Text == "2 / 5", "Left navigates back");
        for (int i = 0; i < 4; i++) w.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Wait(() => ViewerText("GalleryViewerCounter").Text == "3 / 5", "preview navigation wraps at both ends");
        w.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Wait(() => ViewerText("GalleryViewerCounter").Text == "4 / 5" &&
                   viewer.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "old-2.png"),
            "Right navigates to the numeric screenshot");
        var viewerName = viewer.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == "old-2.png");
        require(viewerName?.Classes.Contains("versionHeading") == true,
            "numeric screenshot filename uses the real bold numeric face");
        w.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Wait(() => ViewerText("GalleryViewerCounter").Text == "3 / 5", "Left returns to the prior preview");
        capture("gallery-viewer");
        w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Wait(() => !w.GetVisualDescendants().OfType<Grid>().Any(grid => grid.Name == "GalleryViewer"), "Escape closes the preview overlay");
        Wait(() => Tiles().Count == 5 && LoadedCount() > 0, "closing the preview keeps the version gallery and its thumbnails");
        WriteImage(Path.Combine(screens, "new-after-scan.png"), "#55AA99", new DateTime(2025, 7, 1, 0, 0, 0, DateTimeKind.Utc));
        click(Visible<Button>().First(button => button.Content as string == "刷新"));
        Wait(() => Tiles().Count == 6 && Has("6 张截图") && Tiles().Any(button => (button.Tag as ScreenshotItem)?.FileName == "new-after-scan.png"),
            "refresh after leaving the preview discovers a new screenshot");

        // Switching version-settings tabs detaches and reattaches the cached version gallery.
        click(Tab("概览"));
        Wait(() => Has("快捷方式") && Has("版本文件夹"), "version settings overview replaces the Gallery tab content");
        click(Tab("图库"));
        Wait(() => Tiles().Count == 6 && LoadedCount() > 0, "returning to Gallery reattaches the cached view and restores thumbnails");
        WriteImage(Path.Combine(screens, "return-refresh.png"), "#AA55CC", new DateTime(2025, 8, 1, 0, 0, 0, DateTimeKind.Utc));
        click(Visible<Button>().First(button => button.Content as string == "刷新"));
        Wait(() => Tiles().Count == 7 && Has("7 张截图") && Tiles().Any(button => (button.Tag as ScreenshotItem)?.FileName == "return-refresh.png"),
            "refresh works after returning to the cached Gallery tab");

        // The global gallery lives at the bottom of Me and covers shared + every version folder.
        double previousWidth = w.Width, previousHeight = w.Height;
        w.Width = 810;
        w.Height = 470;
        pump(80);
        w.OpenPage("profile");
        Wait(() => Visible<ScrollViewer>().Any(page => page.Name == "MyProfilePage") &&
                   Visible<Button>().Any(button => button.Name == "GlobalGalleryEntry"),
            "Me exposes the Global gallery entry");
        Wait(() =>
        {
            var cards = Visible<MyCard>().Where(card => card.Name?.StartsWith("ProfileCard") == true).ToList();
            return cards.Count == 4 && cards.All(card => card.Opacity == 1 &&
                card.TranslatePoint(new Point(0, 0), w)!.Value.Y + card.Bounds.Height < w.Bounds.Height - 8);
        }, "all four Me cards settle and still fit at the minimum window size with the Gallery entry below them");
        var profileCards = Visible<MyCard>().Where(card => card.Name?.StartsWith("ProfileCard") == true).ToList();
        var globalEntry = Visible<Button>().Single(button => button.Name == "GlobalGalleryEntry");
        var entryY = globalEntry.TranslatePoint(new Point(0, 0), w)!.Value.Y;
        var cardsBottom = profileCards.Max(card => card.TranslatePoint(new Point(0, 0), w)!.Value.Y + card.Bounds.Height);
        require(entryY >= cardsBottom - 1, "Global gallery entry sits below the four Me cards");
        globalEntry.BringIntoView();
        Wait(() =>
        {
            var point = globalEntry.TranslatePoint(new Point(globalEntry.Bounds.Width / 2, globalEntry.Bounds.Height / 2), w);
            return point is { } p && p.X >= 0 && p.X <= w.Bounds.Width && p.Y >= 48 && p.Y <= w.Bounds.Height - 4;
        }, "Global gallery entry scrolls into the visible profile viewport");
        pump(motion ? 900 : 40);
        click(globalEntry);
        pump(250);
        // At 150% with animation the synthetic mouse down can be consumed while the profile scroll settles.
        if (Visible<ScrollViewer>().Any(page => page.Name == "MyProfilePage"))
            globalEntry.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        int globalExpected = ScreenshotIndex.ScanAll(root, id => id, "共享游戏目录").Items.Count;
        Wait(() => Visible<Button>().Any(button => button.Classes.Contains("galleryFolder")) &&
                   Tiles().Count == globalExpected && Has("全部文件夹") &&
                   Tiles().Any(button => (button.Tag as ScreenshotItem)?.FileName == "decoy.png"),
            "Global gallery aggregates shared and every version screenshots folder");
        require(globalExpected >= 8 && Has("版本文件夹") &&
                Visible<Button>().Any(button => (button.Tag as string) == ScreenshotIndex.VersionSourceId("gallery-decoy")),
            "Global gallery exposes shared/version folder entries including the decoy version");
        var decoyFolder = Visible<Button>().First(button =>
            button.Classes.Contains("galleryFolder") && (button.Tag as string) == ScreenshotIndex.VersionSourceId("gallery-decoy"));
        click(decoyFolder);
        Wait(() => Tiles().Count == 1 && (Tiles()[0].Tag as ScreenshotItem)?.FileName == "decoy.png" && Has("1 张截图"),
            "Global gallery folder entry filters to that version folder");
        require(Visible<TextBlock>().Any(t => t.Text == "26.3" && t.FontSize == 20 &&
                t.FontWeight == FontWeight.SemiBold && t.Classes.Contains("versionHeading")),
            "selected numeric global-gallery folder uses the real bold numeric face");
        var selectedFolder = Visible<Button>().First(button =>
            button.Classes.Contains("galleryFolder") && (button.Tag as string) == ScreenshotIndex.VersionSourceId("gallery-decoy"));
        require(selectedFolder.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "26.3" &&
                t.FontWeight == FontWeight.SemiBold && t.Classes.Contains("versionHeading")),
            "selected numeric folder row uses the real bold numeric face");
        var back = Visible<Button>().First(button => button.Classes.Contains("chrome") &&
            AutomationProperties.GetName(button) == "返回");
        click(back);
        Wait(() => Visible<ScrollViewer>().Any(page => page.Name == "MyProfilePage") &&
                   Visible<Button>().Any(button => button.Name == "GlobalGalleryEntry"),
            "Back from Global gallery returns to Me");
        w.Width = previousWidth;
        w.Height = previousHeight;
        pump(80);
        w.OpenPage("instance");
        Wait(() => Visible<Button>().Any(button => IsTab(button, "图库")), "version settings still offers the per-version Gallery tab");
        click(Tab("图库"));
        Wait(() => Tiles().Count == 7 && LoadedCount() > 0, "returning to version settings restores the version gallery");

        // A 60-image batch must only decode the tiles that intersect the gallery viewport.
        foreach (string file in Directory.EnumerateFiles(screens, "*", SearchOption.TopDirectoryOnly)) File.Delete(file);
        for (int i = 0; i < 60; i++)
            WriteImage(Path.Combine(screens, $"bulk-{i:000}.png"), i % 2 == 0 ? "#2266AA" : "#AA6622",
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i));
        ScreenshotImages.ResetDecodeCallsForTests();
        click(Visible<Button>().First(button => button.Content as string == "刷新"));
        Wait(() => Tiles().Count == 60 && LoadedCount() > 0, "a 60-image version folder shows its batch with viewport thumbnails");
        pump(500);
        int firstScreenDecodes = ScreenshotImages.DecodeCallsForTests;
        int firstLoaded = LoadedCount();
        require(firstScreenDecodes is > 0 and < 30 && firstLoaded is > 0 and < 30,
            $"first screen only decodes viewport thumbnails (decodes={firstScreenDecodes}, loaded={firstLoaded}, total=60)");
        require(!ThumbLoaded(Tiles()[^1]), "a far off-screen tile stays a placeholder and is not decoded on the first screen");

        var galleryScroll = Visible<ScrollViewer>().First(box => box.Name == "GalleryScroll");
        galleryScroll.Offset = new Vector(0, Math.Max(0, galleryScroll.Extent.Height - galleryScroll.Viewport.Height));
        pump(40);
        Wait(() => ThumbLoaded(Tiles()[^1]), "scrolling to the bottom loads the bottom tile");
        require(!ThumbLoaded(Tiles()[0]), "scrolling away releases the top tile's decoded bitmap");
        require(LoadedCount() < 30, "only a bounded viewport set of thumbnails remains decoded after scrolling");
        galleryScroll.Offset = default;
        pump(40);
        Wait(() => ThumbLoaded(Tiles()[0]), "scrolling back to the top reloads the top tile");
        require(!ThumbLoaded(Tiles()[^1]), "scrolling back releases the bottom tile's decoded bitmap");
    }
}
