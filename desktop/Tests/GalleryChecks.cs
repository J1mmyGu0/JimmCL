using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Gallery;
using NumericText = JimmCL.Desktop.ResourcesUi.NumericText;
using SkiaSharp;

internal static class GalleryChecks
{
    private static string WriteImage(string path, string color, DateTime utc, SKEncodedImageFormat format = SKEncodedImageFormat.Png, int scale = 1)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var bitmap = new SKBitmap(32 * scale, 18 * scale))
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

        // Observe the decoded image itself. A page or folder transition can
        // otherwise make stationary thumbnails appear to be moving.
        var samples = new Dictionary<Image,List<(double Alpha,double X)>>();
        static double Offset(Image image) => Math.Abs((image.RenderTransform as TranslateTransform)?.X ?? 0);
        void Observe(Image image)
        {
            if (image.Name != "GalleryThumb" || image.Source is not Avalonia.Media.Imaging.Bitmap ||
                TopLevel.GetTopLevel(image) != w) return;
            if (!samples.TryGetValue(image,out var frames)) samples[image] = frames = [];
            frames.Add((image.Opacity,Offset(image)));
        }
        using var decoded = Image.SourceProperty.Changed.AddClassHandler<Image>((image,_) => Observe(image));
        using var opacity = Visual.OpacityProperty.Changed.AddClassHandler<Image>((image,_) => Observe(image));
        using var shown = Visual.IsVisibleProperty.Changed.AddClassHandler<Image>((image,_) => Observe(image));
        Image CheckThumb(Button tile,string stage,bool? animate = null)
        {
            Wait(() => ThumbLoaded(tile),stage + " decodes a visible screenshot");
            var image = tile.GetVisualDescendants().OfType<Image>().Single(i => i.Name == "GalleryThumb");
            require(image.GetVisualAncestors().OfType<StackPanel>().Any(p => p.Name == "GalleryResults"),
                stage + " groups the thumbnails under the results panel");
            bool Settled() => image.Opacity == 1 && Offset(image) == 0;
            if (animate ?? motion) Wait(Settled,stage + " finishes sliding");
            var frames = samples[image];
            var moving = frames.Where(f => f.Alpha is > 0 and < 1 && f.X > 0).ToList();
            require(Settled() && ((animate ?? motion)
                ? frames.Any(f => f.Alpha == 0) && moving.Count >= 2 && moving[0].X > moving[^1].X &&
                    moving[0].Alpha < moving[^1].Alpha
                : frames.All(f => f.Alpha == 1 && f.X == 0)),
                $"{stage} thumbnail motion at {scale}x ({moving.Count} intermediate frames)");
            return image;
        }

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
        WriteImage(Path.Combine(screens, "alpha.png"), "#22AA22", new DateTime(2025, 3, 1, 0, 0, 0, DateTimeKind.Utc), scale: 80);
        WriteImage(Path.Combine(screens, "uppercase.PNG"), "#AAAA22", new DateTime(2024, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        string broken = Path.Combine(screens, "broken.webp");
        File.WriteAllText(broken, "this is not an image");
        File.SetLastWriteTimeUtc(broken, new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllBytes(Path.Combine(screens, "zero.png"), []);
        File.WriteAllText(Path.Combine(screens, "notes.txt"), "not a screenshot");
        WriteImage(Path.Combine(screens, "nested", "inner.png"), "#999999", new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        WriteImage(Path.Combine(root, "versions", "gallery-decoy", "screenshots", "decoy.png"), "#8844AA",
            new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(Path.Combine(root, "versions", "gallery-empty", "screenshots"));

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
        CheckThumb(Tiles()[1],"version entry");
        capture("gallery-version");

        // Sorting, lazy thumbnails and broken placeholder.
        var sort = Visible<ComboBox>().First(box => box.ItemsSource?.Cast<object>().Any(item => item.ToString() == "最新优先") == true);
        sort.SelectedIndex = 1;
        Wait(() => TileName(0) == "uppercase.PNG", "oldest-first sorting reorders the version gallery");
        CheckThumb(Tiles()[0],"oldest first");
        sort.SelectedIndex = 0;
        Wait(() => TileName(0) == "broken.webp", "newest-first sorting restores the version gallery");
        Wait(() => LoadedCount() > 0, "a visible valid screenshot loads its thumbnail");
        CheckThumb(Tiles()[1],"newest first");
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
        bool Showing(string counter, string filename) => ViewerText("GalleryViewerCounter").Text == counter &&
            viewer.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == filename) &&
            ViewerImage() is { Source: not null, IsEffectivelyVisible: true } && !ViewerText("GalleryViewerError").IsVisible;
        Button ViewerButton(string name) => viewer.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Name == name && b.IsEffectivelyVisible);
        Point Center(Control control, Control relativeTo) =>
            control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), relativeTo)!.Value;
        void Hover(Button button, string frame)
        {
            var idle = (button.Background as ISolidColorBrush)?.Color;
            var bounds = button.Bounds;
            w.MouseMove(Center(button, w));
            pump(motion ? 200 : 60);
            require(button.IsPointerOver && button.IsEffectivelyEnabled && button.Bounds == bounds &&
                button.Presenter?.Background is ISolidColorBrush { Color.A: > 0 } hover && hover.Color != idle,
                $"{frame} highlights the rendered button without moving its hit area");
            capture(frame);
        }
        void CheckViewerLayout()
        {
            var previous = ViewerButton("GalleryViewerPrevious");
            var next = ViewerButton("GalleryViewerNext");
            var close = ViewerButton("GalleryViewerClose");
            var folder = ViewerButton("GalleryViewerFolder");
            require(Label(previous) == "上一张" && Label(next) == "下一张" && Label(close) == "关闭" &&
                Label(folder) == "在文件夹中显示", "the preview actions have accessible names");
            foreach (var button in new[] { previous, next, close })
            {
                require(button.Bounds.Width > 0 && Math.Abs(button.Bounds.Width - button.Bounds.Height) < 1 &&
                    ToolTip.GetTip(button) as string == Label(button) &&
                    button.Content is Avalonia.Controls.Shapes.Path { Data: not null } icon &&
                    icon.IsEffectivelyVisible && icon.Bounds.Width > 0 && icon.Bounds.Height > 0 &&
                    Math.Abs(Center(icon, button).X - button.Bounds.Width / 2) < 1 &&
                    Math.Abs(Center(icon, button).Y - button.Bounds.Height / 2) < 1,
                    $"{button.Name} has a centered vector icon in a square target at {scale}x");
            }
            var left = Center(previous, viewer);
            var right = Center(next, viewer);
            var corner = Center(close, viewer);
            var size = viewer.Bounds.Size;
            require(Math.Abs(left.Y - size.Height / 2) < 1 && Math.Abs(right.Y - size.Height / 2) < 1 &&
                Math.Abs(previous.Bounds.Width - next.Bounds.Width) < 1 && Math.Abs(left.X + right.X - size.Width) < 1 &&
                left.X >= previous.Bounds.Width / 2 && left.X < size.Width / 4 &&
                right.X <= size.Width - next.Bounds.Width / 2 && right.X > size.Width * .75,
                $"viewer arrows mirror each other on the vertical midpoint at {scale}x ({left}, {right}, {size})");
            require(corner.X > size.Width * .75 && corner.X + close.Bounds.Width / 2 <= size.Width &&
                corner.Y >= close.Bounds.Height / 2 && corner.Y < size.Height / 4,
                "the close icon is fully visible in the top right");
            var footer = Center(folder, viewer);
            require(footer.X > size.Width * .5 && footer.Y > size.Height * .75 &&
                footer.X + folder.Bounds.Width / 2 <= size.Width && footer.Y + folder.Bounds.Height / 2 <= size.Height,
                "the folder action fits in the bottom right");
        }
        Wait(() => ViewerText("GalleryViewerCounter").Text == "1 / 5" && ViewerText("GalleryViewerError").IsVisible,
            "broken preview shows an error state without blocking navigation");
        require(!ViewerButton("GalleryViewerCopy").IsEnabled, "broken screenshots cannot be copied");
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
        Wait(() => Showing("3 / 5", "beta.jpg"), "Left returns to the prior preview");
        pump(40);
        CheckViewerLayout();
        capture("gallery-viewer");
        var previousButton = ViewerButton("GalleryViewerPrevious");
        var nextButton = ViewerButton("GalleryViewerNext");
        var closeButton = ViewerButton("GalleryViewerClose");
        var copy = ViewerButton("GalleryViewerCopy");
        require(copy.IsEnabled && Label(copy) == "复制" && Center(copy,viewer).X < Center(ViewerButton("GalleryViewerFolder"),viewer).X,
            "Copy precedes the folder button in the footer");
        // UseHeadless supplies an in-memory clipboard. Leave the Windows clipboard untouched.
        click(copy);
        Wait(() => copy.Content as string == "已复制", "copy a JPEG to the in-memory clipboard");
        capture("gallery-copied");
        var originalImage = ViewerImage().Source;
        Hover(previousButton, "gallery-viewer-previous-hover");
        click(previousButton);
        Wait(() => Showing("2 / 5", "alpha.png") && !ReferenceEquals(ViewerImage().Source, originalImage),
            "clicking Previous replaces the decoded image and filename");
        var copied = w.Clipboard!.TryGetBitmapAsync();
        Wait(() => copied.IsCompleted, "read the headless clipboard after changing pictures");
        require(copied.GetAwaiter().GetResult() is { PixelSize: { Width: 32, Height: 18 } } &&
            copy.Content as string == "复制", "clipboard still contains a bitmap after the preview was disposed");
        w.KeyPressQwerty(PhysicalKey.C, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
        w.KeyReleaseQwerty(PhysicalKey.C,RawInputModifiers.None);
        Wait(() => copy.Content as string == "已复制", "keyboard shortcut copies the new screenshot");
        var full = w.Clipboard!.TryGetBitmapAsync();
        Wait(() => full.IsCompleted, "read the newly copied PNG");
        require(full.GetAwaiter().GetResult() is { PixelSize: { Width: 2560, Height: 1440 } } &&
            ViewerImage().Source is Avalonia.Media.Imaging.Bitmap { PixelSize.Width: < 2560 },
            "the clipboard receives the original resolution even when the viewer downsamples");
        var priorImage = ViewerImage().Source;
        Hover(nextButton, "gallery-viewer-next-hover");
        click(nextButton);
        Wait(() => Showing("3 / 5", "beta.jpg") && !ReferenceEquals(ViewerImage().Source, priorImage),
            "clicking Next restores the next valid preview");
        // Hover only. Activating the folder command would open the system file manager.
        Hover(ViewerButton("GalleryViewerFolder"), "gallery-viewer-folder-hover");
        Hover(closeButton, "gallery-viewer-close-hover");
        CheckViewerLayout();
        click(closeButton);
        Wait(() => !viewer.IsAttachedToVisualTree() && ViewerImage().Source == null && Tiles().Count == 5 && Tiles()[0].IsEffectivelyEnabled,
            "clicking Close releases the preview and re-enables the gallery");
        click(Tiles()[1]);
        Wait(() => Visible<Grid>().Any(g => g.Name == "GalleryViewer"), "a second tile reopens the preview");
        viewer = Visible<Grid>().Single(g => g.Name == "GalleryViewer");
        Wait(() => Showing("2 / 5", "alpha.png"), "the reopened viewer starts at the chosen tile");
        w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Wait(() => !w.GetVisualDescendants().OfType<Grid>().Any(grid => grid.Name == "GalleryViewer"), "Escape closes the preview overlay");
        Wait(() => Tiles().Count == 5 && LoadedCount() > 0, "closing the preview keeps the version gallery and its thumbnails");
        WriteImage(Path.Combine(screens, "new-after-scan.png"), "#55AA99", new DateTime(2025, 7, 1, 0, 0, 0, DateTimeKind.Utc));
        click(Visible<Button>().First(button => button.Content as string == "刷新"));
        Wait(() => Tiles().Count == 6 && Has("6 张截图") && Tiles().Any(button => (button.Tag as ScreenshotItem)?.FileName == "new-after-scan.png"),
            "refresh after leaving the preview discovers a new screenshot");
        CheckThumb(Tiles()[0],"version refresh");

        // Switching version-settings tabs detaches and reattaches the cached version gallery.
        click(Tab("概览"));
        Wait(() => Has("快捷方式") && Has("版本文件夹"), "version settings overview replaces the Gallery tab content");
        click(Tab("图库"));
        Wait(() => Tiles().Count == 6 && LoadedCount() > 0, "returning to Gallery reattaches the cached view and restores thumbnails");
        CheckThumb(Tiles()[0],"version tab return");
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
        pump(motion ? 900 : 40);
        globalEntry.BringIntoView();
        pump(motion ? 280 : 20);
        Wait(() =>
        {
            var point = globalEntry.TranslatePoint(new Point(globalEntry.Bounds.Width / 2, globalEntry.Bounds.Height / 2), w);
            return point is { } p && p.X >= 0 && p.X <= w.Bounds.Width && p.Y >= 48 && p.Y <= w.Bounds.Height - 4;
        }, "Global gallery entry scrolls into the visible profile viewport");
        int globalExpected = ScreenshotIndex.ScanAll(root, id => id, "共享游戏目录").Items.Count;
        // Headless input and layout can dispatch several animation frames before a
        // click returns. Observe from before the action, including the initial mount.
        string? sample = "gallery-global";
        int intermediate = 0;
        using var observe = Visual.OpacityProperty.Changed.AddClassHandler<StackPanel>((panel, _) =>
        {
            if (sample == null || panel.Name != "GalleryResults" || TopLevel.GetTopLevel(panel) != w ||
                panel.Opacity is not (> 0 and < 1) || panel.RenderTransform is not TranslateTransform { X: > 0 }) return;
            intermediate++;
            if (panel.Opacity >= .55) capture(sample + "-motion");
        });
        bool clickedEntry = false;
        globalEntry.Click += (_, _) => clickedEntry = true;
        capture("gallery-entry");
        var entryCenter = Center(globalEntry, w);
        w.MouseMove(entryCenter);
        ToolTip.SetIsOpen(globalEntry, true);
        pump(100);
        require(w.InputHitTest(entryCenter) is Control hit && (hit == globalEntry || hit.GetVisualAncestors().Contains(globalEntry)),
            "the gallery tooltip leaves the button center clickable at minimum height");
        click(globalEntry);
        Wait(() => clickedEntry, "a pointer click activates the global gallery entry");
        Wait(() => Visible<Button>().Any(button => button.Classes.Contains("galleryFolder")) &&
                   Tiles().Count == globalExpected && Has("全部文件夹") &&
                   Tiles().Any(button => (button.Tag as ScreenshotItem)?.FileName == "decoy.png"),
            "Global gallery aggregates shared and every version screenshots folder");
        require(globalExpected >= 8 && Has("版本文件夹") &&
                Visible<Button>().Any(button => (button.Tag as string) == ScreenshotIndex.VersionSourceId("gallery-decoy")),
            "Global gallery exposes shared/version folder entries including the decoy version");
        var results = Visible<StackPanel>().Single(panel => panel.Name == "GalleryResults");
        var folders = Visible<StackPanel>().Single(panel => panel.Name == "GalleryFolders");
        var slide = (TranslateTransform)results.RenderTransform!;
        void CheckReveal()
        {
            if (motion) Wait(() => intermediate > 1, $"{sample} fades and slides through multiple frames");
            else require(intermediate == 0 && results.Opacity == 1 && slide.X == 0, $"{sample} is immediate without animations");
            Wait(() => results.Opacity == 1 && slide.X == 0, $"{sample} settles without residual motion");
            sample = null;
            intermediate = 0;
        }
        IEnumerable<Button> Folders() => folders.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("galleryFolder"));
        Button Folder(string? id) => Folders().Single(button => (button.Tag as string) == id);
        bool Current(Button button) => button.GetVisualParent() is Border border && border.Classes.Contains("current");
        string decoy = ScreenshotIndex.VersionSourceId("gallery-decoy");
        string empty = ScreenshotIndex.VersionSourceId("gallery-empty");
        CheckReveal();
        Wait(() => LoadedCount() > 0,"global gallery decodes a thumbnail");
        CheckThumb(Tiles().First(ThumbLoaded),"global entry");
        pump(motion ? 350 : 25);
        capture("gallery-global");
        sample = "gallery-folder";
        click(Folder(decoy));
        Wait(() => Tiles().Count == 1 && (Tiles()[0].Tag as ScreenshotItem)?.FileName == "decoy.png" && Has("1 张截图"),
            "Global gallery folder entry filters to that version folder");
        CheckReveal();
        CheckThumb(Tiles().Single(),"global folder switch");
        require(Visible<TextBlock>().Any(t => t.Text == "26.3" && t.FontSize == 20 &&
                t.FontWeight == FontWeight.SemiBold && t.Classes.Contains("versionHeading")),
            "selected numeric global-gallery folder uses the real bold numeric face");
        var selectedFolder = Visible<Button>().First(button =>
            button.Classes.Contains("galleryFolder") && (button.Tag as string) == ScreenshotIndex.VersionSourceId("gallery-decoy"));
        require(selectedFolder.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "26.3" &&
                t.FontWeight == FontWeight.SemiBold && t.Classes.Contains("versionHeading")),
            "selected numeric folder row uses the real bold numeric face");
        click(Tiles().Single());
        Wait(() => Visible<Grid>().Any(g => g.Name == "GalleryViewer"), "single-image folder opens the same viewer");
        viewer = Visible<Grid>().Single(g => g.Name == "GalleryViewer");
        Wait(() => Showing("1 / 1", "decoy.png"), "single-image preview loads at minimum window size");
        require(!Visible<Button>().Any(b => b.Name is "GalleryViewerPrevious" or "GalleryViewerNext"),
            "a single screenshot has no redundant navigation targets");
        click(ViewerButton("GalleryViewerClose"));
        Wait(() => !viewer.IsAttachedToVisualTree() && Current(selectedFolder) && selectedFolder.IsEffectivelyEnabled,
            "closing the single-image preview preserves its folder selection");
        var toggle = Visible<Button>().Single(button => button.Name == "BtnToggleSidebar");
        click(toggle);
        pump(motion ? 330 : 30);
        void CheckCompact()
        {
            require(folders.Bounds.Width < 72 && !folders.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible),
                "compact gallery hides headings, hints, folder labels and counts");
            foreach (var button in Folders())
            {
                var glyph = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
                    .Single(p => p.Name == "GalleryFolderIcon");
                var center = glyph.TranslatePoint(new Point(glyph.Bounds.Width / 2, glyph.Bounds.Height / 2), button);
                require(button.Bounds.Width >= 32 && glyph.IsEffectivelyVisible && center is { } p &&
                    Math.Abs(p.X - button.Bounds.Width / 2) < 1 && ToolTip.GetTip(button) as string == Label(button),
                    "each compact gallery control has a centered icon, usable target and named tooltip");
            }
            require(Folders().Count(Current) == 1, "compact gallery has exactly one highlighted folder");
        }
        CheckCompact();
        require(Current(selectedFolder) && Label(selectedFolder) == "26.3 (1)", "compact mode preserves the selected version");
        capture("gallery-compact");
        sample = "gallery-empty";
        click(Folder(empty));
        Wait(() => Has("此文件夹暂无截图") && Tiles().Count == 0 && Current(Folder(empty)), "compact icon opens an empty folder");
        CheckReveal();
        capture("gallery-empty");

        // Refresh rebuilds the folder list under an already-collapsed sidebar.
        string many = ScreenshotIndex.VersionSourceId("gallery-many");
        for (int i = 0; i < 61; i++)
            WriteImage(Path.Combine(root, "versions", "gallery-many", "screenshots", $"many-{i}.png"), "#2277AA", Utc(9).AddMinutes(i));
        click(Visible<Button>().First(button => button.Content as string == "刷新"));
        Wait(() => Folders().Any(b => (b.Tag as string) == many), "refresh adds a new version in compact mode");
        pump(35);
        CheckCompact();
        ScreenshotImages.ResetDecodeCallsForTests();
        sample = "gallery-many";
        click(Folder(many));
        Wait(() => Tiles().Count == 60 && Current(Folder(many)), "compact folder loads the first batch");
        CheckReveal();
        Wait(() => LoadedCount() > 0, "the new batch receives thumbnails after decoding");
        require(ScreenshotImages.DecodeCallsForTests < 30 && !ThumbLoaded(Tiles()[^1]),
            "opening a large folder only decodes visible tiles");
        var globalScroll = Visible<ScrollViewer>().Single(box => box.Name == "GalleryScroll");
        globalScroll.Offset = new Vector(0, globalScroll.Extent.Height - globalScroll.Viewport.Height);
        pump(25);
        // Dispatch a burst in a single UI turn, before any pending reveal can start.
        foreach (string? id in new[] { empty, null, decoy })
            Folder(id).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Wait(() => Current(Folder(decoy)) && TileName(0) == "decoy.png" && LoadedCount() == 1 &&
            results.Opacity == 1 && slide.X == 0, "rapid compact switches keep only the latest folder and preview");
        require(globalScroll.Offset.Y == 0 && Tiles().Count == 1, "switching folders resets the previous scroll position");
        CheckThumb(Tiles().Single(),"rapid folder switch");
        capture("gallery-compact-switched");
        click(toggle);
        pump(motion ? 330 : 30);
        require(Has("文件夹") && Has("选择要查看的截图文件夹") && Has("版本文件夹") && Current(Folder(decoy)) &&
            Folder(decoy).GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "26.3"),
            "expansion restores the folder heading, hint and selected row");
        capture("gallery-expanded");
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

        void CheckScroll(string stage)
        {
            var galleryScroll = Visible<ScrollViewer>().Single(box => box.Name == "GalleryScroll");
            var top = Tiles()[0];
            var first = CheckThumb(top,stage + " first screen");
            galleryScroll.Offset = new Vector(0, Math.Max(0, galleryScroll.Extent.Height - galleryScroll.Viewport.Height));
            Wait(() => ThumbLoaded(Tiles()[^1]), "scrolling to the bottom loads the bottom tile");
            require(!ThumbLoaded(top) && first.Source == null, "scrolling away releases the top tile's decoded bitmap");
            require(LoadedCount() < 30, "only a bounded viewport set of thumbnails remains decoded after scrolling");
            CheckThumb(Tiles()[^1],stage + " newly visible bottom tile");
            int before = samples[first].Count;
            galleryScroll.Offset = default;
            Wait(() => ThumbLoaded(top), "scrolling back to the top reloads the top tile");
            require(!ThumbLoaded(Tiles()[^1]), "scrolling back releases the bottom tile's decoded bitmap");
            require(first.Source != null && samples[first].Count > before &&
                    samples[first].Skip(before).All(f => f.Alpha == 1 && f.X == 0),
                stage + " restores the decoded bitmap without replaying the completed slide");
        }
        CheckScroll("version");

        // Both CLI gallery runs also exercise glass with the same animation preference.
        var theme = ctx.Settings.CommunityTheme;
        var reduced = MainWindow.GlassReducedMotionFixture;
        var reload = typeof(MainWindow).GetMethod("ReloadSetup",BindingFlags.NonPublic | BindingFlags.Instance)!;
        try
        {
            MainWindow.GlassReducedMotionFixture = () => false;
            ctx.Settings.CommunityTheme = MainWindow.BuiltInAppearance(glass:true,rounded:false);
            reload.Invoke(w,null);
            Wait(() => w.GlassFinish && Has("快捷方式") && Tiles().Count == 0,"glass version overview");
            pump(motion ? 450 : 25);
            click(Tab("图库"));
            Wait(() => TileName(0) == "bulk-059.png","glass version gallery opens");
            CheckThumb(Tiles()[0],"glass version entry");
            sort = Visible<ComboBox>().Single(box => box.ItemsSource?.Cast<object>().Any(i => i.ToString() == "最新优先") == true);
            sort.SelectedIndex = 1;
            Wait(() => TileName(0) == "bulk-000.png","glass gallery sort");
            CheckThumb(Tiles()[0],"glass oldest first");
            var prior = Tiles()[0];
            click(Visible<Button>().First(button => button.Content as string == "刷新"));
            Wait(() => Tiles().Count == 60 && Tiles()[0] != prior,"glass refresh replaces the batch");
            CheckScroll("glass refresh");
            click(Tab("概览"));
            Wait(() => Has("快捷方式") && Tiles().Count == 0,"leave the glass gallery");
            click(Tab("图库"));
            Wait(() => Tiles().Count == 60,"return to the glass gallery");
            CheckThumb(Tiles()[0],"glass version tab return");
            var global = w.GlobalScreenshotGalleryPage();
            w.ShowDetail("全局图库",global);
            Wait(() => w.IsCurrentDetail(global,out bool changing) && !changing && LoadedCount() > 0,"glass global gallery opens");
            folders = Visible<StackPanel>().Single(p => p.Name == "GalleryFolders");
            CheckThumb(Tiles().First(ThumbLoaded),"glass global entry");
            click(Folder(decoy));
            Wait(() => TileName(0) == "decoy.png" && Tiles().Count == 1,"glass folder switch");
            CheckThumb(Tiles().Single(),"glass selected folder");
            MainWindow.GlassReducedMotionFixture = () => true;
            click(Folder(many));
            Wait(() => Tiles().Count == 60 && Current(Folder(many)),"glass reduced-motion folder switch");
            CheckThumb(Tiles()[0],"glass reduced motion",false);
        }
        finally
        {
            MainWindow.GlassReducedMotionFixture = reduced;
            ctx.Settings.CommunityTheme = theme;
            reload.Invoke(w,null);
            pump(motion ? 550 : 40);
        }
    }
}
