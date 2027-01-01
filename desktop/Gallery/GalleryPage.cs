using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using JimmCL.Desktop.Gallery;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;
using NumericText = JimmCL.Desktop.ResourcesUi.NumericText;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal Control ScreenshotGalleryPage(string folder, string versionLabel) =>
        new ScreenshotGalleryView(this, folder, versionLabel).Root;

    internal Control GlobalScreenshotGalleryPage() =>
        new ScreenshotGalleryView(this, null, "").Root;

    sealed class ScreenshotGalleryView
    {
        const int BatchSize = 60;
        const int ThumbnailEdge = 384;
        const string FolderGlyph = "M10 4H4C2.9 4 2.01 4.9 2.01 6L2 18C2 19.1 2.9 20 4 20H20C21.1 20 22 19.1 22 18V8C22 6.9 21.1 6 20 6H12L10 4Z";
        const string PhotoGlyph = "M19 3H5C3.9 3 3 3.9 3 5V19C3 20.1 3.9 21 5 21H19C20.1 21 21 20.1 21 19V5C21 3.9 20.1 3 19 3ZM19 19H5V5H19V19ZM9 13.5L11.5 16.5L15 12L18 17H6L9 13.5Z";

        readonly MainWindow owner;
        readonly DesktopContext context;
        readonly bool global;
        readonly string folder;
        readonly string versionLabel;
        readonly ScrollViewer galleryScroll;
        readonly StackPanel folderList = new() { Spacing = 2 };
        readonly List<Action> tileCleanups = [];
        readonly List<Border> previews = [];
        readonly List<ScreenshotSource> sources = [];
        readonly Dictionary<string, ScreenshotSource> sourceMap = new(StringComparer.Ordinal);
        readonly TextBlock titleText = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock subtitleText = new() { FontSize = 12.5, Foreground = D.Grey, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock pathText = new() { FontSize = 11.5, Foreground = D.Grey, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock warningText = D.HintText();
        readonly Border warningBorder;
        readonly TextBlock loadingText = new() { FontSize = 13, Foreground = D.Grey, IsVisible = true };
        readonly TextBlock emptyTitle = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock emptyDetail = new() { FontSize = 12.5, Foreground = D.Grey, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 460 };
        readonly StackPanel emptyPanel = new() { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 28, 0, 34) };
        readonly Border emptyHost = new() { IsVisible = false };
        readonly StackPanel morePanel = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 12, Margin = new Thickness(0, 8, 0, 4), IsVisible = false };
        readonly TextBlock moreText = new() { FontSize = 12, Foreground = D.Grey, VerticalAlignment = VerticalAlignment.Center };
        readonly Button moreButton;
        readonly Button refreshButton;
        readonly Button openFolderButton;
        readonly ComboBox sortBox;
        readonly UniformGrid tiles = new() { Name = "GalleryTiles", Columns = 2, Margin = new Thickness(-4) };

        GallerySession? active;
        ScreenshotScan? scan;
        List<ScreenshotItem> currentItems = [];
        string? selectedSource;
        bool newestFirst = true;
        int shownCount;
        int scanGeneration;
        CancellationTokenSource? scanCts;
        public Control Root { get; }

        string T(string zh, string en, string tw) => owner.T(zh, en, tw);
        static string Format(string template, params object[] values) => string.Format(CultureInfo.CurrentCulture, template, values);

        sealed class GallerySession
        {
            internal readonly CancellationTokenSource Cts;
            internal readonly SemaphoreSlim Gate = new(3);

            internal GallerySession(CancellationToken closing)
            {
                Cts = CancellationTokenSource.CreateLinkedTokenSource(closing);
            }
        }

        public ScreenshotGalleryView(MainWindow owner, string? folder, string versionLabel)
        {
            this.owner = owner;
            this.folder = folder ?? "";
            this.global = folder == null;
            this.versionLabel = versionLabel;
            context = owner.ctx;
            warningBorder = D.Hint(warningText, true);
            warningBorder.IsVisible = false;
            loadingText.Text = T("正在读取截图…", "Loading screenshots…", "正在讀取截圖…");
            moreButton = MakeButton(T("加载更多", "Load more", "載入更多"), () =>
            {
                shownCount += BatchSize;
                RenderItems(false);
            });
            refreshButton = MakeButton(T("刷新", "Refresh", "重新整理"), () =>
            {
                if (active is { } session) _ = RefreshAsync(session);
            });
            openFolderButton = MakeButton(T("打开此文件夹", "Open folder", "開啟資料夾"), OpenSelectedFolder);
            sortBox = new ComboBox
            {
                ItemsSource = new[] { T("最新优先", "Newest first", "最新優先"), T("最早优先", "Oldest first", "最早優先") },
                SelectedIndex = 0, MinWidth = 132, HorizontalAlignment = HorizontalAlignment.Right
            };
            sortBox.SelectionChanged += (_, _) =>
            {
                bool next = sortBox.SelectedIndex != 1;
                if (newestFirst == next) return;
                newestFirst = next;
                if (scan != null) RenderItems(true);
            };

            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var icon = D.Glyph(PhotoGlyph, 20, 20);
            icon.Stroke = owner.Blue;
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            heading.Children.Add(icon);
            heading.Children.Add(titleText);
            SetTitle(global ? T("全部文件夹", "All folders", "全部資料夾") : versionLabel);
            if (!global)
            {
                pathText.Text = folder;
                pathText.IsVisible = true;
                ToolTip.SetTip(pathText, folder);
            }
            var headingInfo = new StackPanel { Spacing = 3, Children = { heading, subtitleText, pathText } };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Top };
            buttons.Children.Add(openFolderButton);
            buttons.Children.Add(refreshButton);
            var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            titleRow.Children.Add(headingInfo);
            Grid.SetColumn(buttons, 1);
            titleRow.Children.Add(buttons);
            var sortLabel = D.Caption(T("排序", "Sort", "排序"), 12, true);
            var sortRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var sortGroup = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            sortGroup.Children.Add(sortLabel);
            sortGroup.Children.Add(sortBox);
            Grid.SetColumn(sortGroup, 1);
            sortRow.Children.Add(sortGroup);
            var header = D.Card(new StackPanel { Spacing = 12, Children = { titleRow, sortRow } }, new Thickness(18, 15, 18, 13));

            var emptyIcon = D.Glyph(PhotoGlyph, 38, 38);
            emptyIcon.Stroke = D.Grey;
            emptyIcon.Stretch = Stretch.Uniform;
            emptyPanel.Children.Add(emptyIcon);
            emptyPanel.Children.Add(emptyTitle);
            emptyPanel.Children.Add(emptyDetail);
            emptyHost.Child = D.Card(emptyPanel, new Thickness(20));

            morePanel.Children.Add(moreText);
            morePanel.Children.Add(moreButton);
            var sheet = D.Sheet();
            sheet.Children.Add(header);
            sheet.Children.Add(warningBorder);
            sheet.Children.Add(loadingText);
            sheet.Children.Add(tiles);
            sheet.Children.Add(emptyHost);
            sheet.Children.Add(morePanel);
            galleryScroll = new ScrollViewer { Name = "GalleryScroll", Content = sheet };
            tiles.SizeChanged += (_, _) => UpdateTileLayout();

            if (global)
            {
                var leftTitle = new TextBlock { Text = T("文件夹", "Folders", "資料夾"), FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(6, 0, 0, 3) };
                var leftHint = new TextBlock
                {
                    Text = T("选择要查看的截图文件夹", "Choose a screenshots folder", "選擇要檢視的截圖資料夾"),
                    FontSize = 11.5, Foreground = D.Grey, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 4, 7)
                };
                var leftStack = new StackPanel { Margin = new Thickness(15, 16, 10, 16), Spacing = 2 };
                leftStack.Children.Add(leftTitle);
                leftStack.Children.Add(leftHint);
                leftStack.Children.Add(folderList);
                var left = new ScrollViewer { Content = leftStack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
                Root = new SplitPage(190, left, galleryScroll, scaleLeft: false, key: "gallery");
            }
            else
            {
                Root = galleryScroll;
            }
            Root.AttachedToVisualTree += (_, _) => BeginSession();
            Root.DetachedFromVisualTree += (_, _) => EndSession();
        }

        static Button MakeButton(string text, Action click)
        {
            var button = new Button { Content = text, MinHeight = 30, Padding = new Thickness(12, 0) };
            button.Click += (_, _) => click();
            return button;
        }

        void BeginSession()
        {
            if (active != null) return;
            var session = new GallerySession(owner.closing.Token);
            active = session;
            scan = null;
            currentItems = [];
            selectedSource = null;
            sources.Clear();
            sourceMap.Clear();
            folderList.Children.Clear();
            scanGeneration++;
            scanCts?.Cancel();
            scanCts?.Dispose();
            scanCts = null;
            foreach (var cleanup in tileCleanups.ToArray()) cleanup();
            tileCleanups.Clear();
            previews.Clear();
            tiles.Children.Clear();
            morePanel.IsVisible = false;
            tiles.IsVisible = false;
            emptyHost.IsVisible = false;
            warningText.Text = "";
            warningBorder.IsVisible = false;
            loadingText.Text = T("正在读取截图…", "Loading screenshots…", "正在讀取截圖…");
            loadingText.IsVisible = true;
            newestFirst = true;
            if (sortBox.SelectedIndex != 0) sortBox.SelectedIndex = 0;
            shownCount = BatchSize;
            UpdateHeader();
            _ = RefreshAsync(session);
        }

        void EndSession()
        {
            var session = active;
            active = null;
            scanCts?.Cancel();
            scanCts?.Dispose();
            scanCts = null;
            scanGeneration++;
            if (session != null)
            {
                try { session.Cts.Cancel(); } catch (ObjectDisposedException) { }
            }
            foreach (var cleanup in tileCleanups.ToArray()) cleanup();
            tileCleanups.Clear();
            previews.Clear();
            tiles.Children.Clear();
            session?.Cts.Dispose();
        }

        async Task RefreshAsync(GallerySession session)
        {
            if (!ReferenceEquals(active, session) || session.Cts.IsCancellationRequested) return;
            scanCts?.Cancel();
            scanCts?.Dispose();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(session.Cts.Token);
            scanCts = cts;
            int request = ++scanGeneration;
            var ct = cts.Token;
            loadingText.Text = T("正在读取截图…", "Loading screenshots…", "正在讀取截圖…");
            loadingText.IsVisible = true;
            try
            {
                ScreenshotCatalog? catalog = null;
                ScreenshotScan result;
                if (global)
                {
                    string root = context.Root;
                    var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        string versions = Path.Combine(root, "versions");
                        if (Directory.Exists(versions))
                            foreach (string directory in Directory.EnumerateDirectories(versions))
                            {
                                string id = Path.GetFileName(directory);
                                if (id.Length == 0) continue;
                                string key = Path.Combine(root, "versions", id);
                                names[id] = context.Settings.Instances.TryGetValue(key, out var settings)
                                    ? DisplayName(id, settings) : id;
                            }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
                    string sharedLabel = T("共享游戏目录", "Shared game folder", "共享遊戲目錄");
                    catalog = await Task.Run(() => ScreenshotIndex.ScanAll(root, id => names.GetValueOrDefault(id, id), sharedLabel, ct), ct);
                    result = new ScreenshotScan(catalog.Items, catalog.Warnings);
                }
                else
                {
                    result = await Task.Run(() => ScreenshotIndex.ScanFolder(folder, ct), ct);
                }
                if (ct.IsCancellationRequested || request != scanGeneration || !ReferenceEquals(active, session)) return;
                scan = result;
                if (global && catalog != null)
                {
                    sources.Clear();
                    sources.AddRange(catalog.Sources);
                    sourceMap.Clear();
                    foreach (var source in catalog.Sources) sourceMap[source.Id] = source;
                    if (selectedSource != null && !sourceMap.ContainsKey(selectedSource)) selectedSource = null;
                }
                warningText.Text = result.Warnings.Count == 0 ? "" : Format(
                    global ? T("部分截图文件夹无法读取：{0}", "Some screenshot folders could not be read: {0}", "部分截圖資料夾無法讀取：{0}")
                        : T("无法读取截图文件夹：{0}", "The screenshots folder could not be read: {0}", "無法讀取截圖資料夾：{0}"),
                    string.Join(" · ", result.Warnings.Take(3)));
                warningBorder.IsVisible = result.Warnings.Count > 0;
                UpdateHeader();
                if (global) RenderFolders();
                RenderItems(true);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested || request != scanGeneration || !ReferenceEquals(active, session)) return;
                warningText.Text = ex.Message;
                warningBorder.IsVisible = true;
            }
            finally
            {
                if (ReferenceEquals(scanCts, cts))
                {
                    loadingText.IsVisible = false;
                    scanCts = null;
                    cts.Dispose();
                }
            }
        }

        void SetTitle(string text)
        {
            titleText.Text = text;
            NumericText.UseLegibleBoldFace(titleText);
        }

        void UpdateHeader()
        {
            if (global)
            {
                if (selectedSource != null && sourceMap.TryGetValue(selectedSource, out var source))
                {
                    SetTitle(source.Label);
                    subtitleText.Text = Format(T("{0} 张截图", "{0} screenshots", "{0} 張截圖"), source.Count);
                    pathText.Text = source.Folder;
                    pathText.IsVisible = true;
                    ToolTip.SetTip(pathText, source.Folder);
                    openFolderButton.IsVisible = true;
                    openFolderButton.IsEnabled = Directory.Exists(source.Folder);
                }
                else
                {
                    SetTitle(T("全部文件夹", "All folders", "全部資料夾"));
                    subtitleText.Text = scan == null ? T("正在读取截图…", "Loading screenshots…", "正在讀取截圖…")
                        : Format(T("共 {0} 张 · {1} 个文件夹", "{0} screenshots · {1} folders", "共 {0} 張 · {1} 個資料夾"),
                            scan.Items.Count, sources.Count);
                    pathText.IsVisible = false;
                    openFolderButton.IsVisible = false;
                }
                return;
            }
            SetTitle(versionLabel);
            subtitleText.Text = scan == null ? T("正在读取截图…", "Loading screenshots…", "正在讀取截圖…")
                : Format(T("{0} 张截图", "{0} screenshots", "{0} 張截圖"), scan.Items.Count);
            pathText.Text = folder;
            pathText.IsVisible = true;
            ToolTip.SetTip(pathText, folder);
            openFolderButton.IsVisible = true;
            openFolderButton.IsEnabled = Directory.Exists(folder);
        }

        void RenderFolders()
        {
            folderList.Children.Clear();
            if (scan == null) return;
            AddFolderRow(null, T("全部文件夹", "All folders", "全部資料夾"), scan.Items.Count, null);
            var shared = sources.Where(source => source.Shared).ToList();
            var versions = sources.Where(source => !source.Shared).ToList();
            if (shared.Count > 0)
            {
                AddSection(T("共享", "Shared", "共享"));
                foreach (var source in shared) AddFolderRow(source.Id, source.Label, source.Count, source.Folder);
            }
            if (versions.Count > 0)
            {
                AddSection(T("版本文件夹", "Version folders", "版本資料夾"));
                foreach (var source in versions) AddFolderRow(source.Id, source.Label, source.Count, source.Folder);
            }
        }

        void AddSection(string text)
        {
            var label = D.Caption(text, 11.5, true);
            label.Margin = new Thickness(7, 8, 0, 2);
            folderList.Children.Add(label);
        }

        void AddFolderRow(string? id, string label, int count, string? path)
        {
            bool selected = selectedSource == id;
            var icon = D.Glyph(FolderGlyph, 15, 15);
            icon.Stroke = selected ? owner.Blue : D.Grey;
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            var name = new TextBlock
            {
                Text = label, FontSize = 13, FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = selected ? owner.Blue : D.Ink, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0)
            };
            NumericText.UseLegibleBoldFace(name);
            var number = D.Caption(count.ToString(CultureInfo.InvariantCulture), 11.5, true);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            row.Children.Add(icon);
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            Grid.SetColumn(number, 2);
            row.Children.Add(number);
            var button = D.Surface(new Border { Child = row, Padding = new Thickness(9, 7, 9, 7) }, () =>
            {
                selectedSource = id;
                if (scan != null)
                {
                    UpdateHeader();
                    RenderFolders();
                    RenderItems(true);
                }
            });
            button.Classes.Add("galleryFolder");
            button.Tag = id;
            AutomationProperties.SetName(button, $"{label} ({count})");
            if (path != null) ToolTip.SetTip(button, path);
            var outer = new Border
            {
                Child = button, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
                BorderBrush = selected ? owner.Blue : Brushes.Transparent,
                Background = selected ? Application.Current?.Resources["ColorBrush7"] as IBrush : Brushes.Transparent,
                Margin = new Thickness(0, 1, 0, 1)
            };
            folderList.Children.Add(outer);
        }

        void UpdateTileLayout()
        {
            int columns = Math.Clamp((int)(tiles.Bounds.Width / 220), 1, 4);
            if (columns != tiles.Columns) tiles.Columns = columns;
            double width = Math.Max(120, (tiles.Bounds.Width - 8 * (columns + 1)) / columns);
            double height = Math.Round(Math.Clamp(width * 9d / 16d, 104, 230));
            foreach (var preview in previews) preview.Height = height;
        }

        void RenderItems(bool reset)
        {
            if (scan == null) return;
            var rows = ScreenshotIndex.Sort(global ? ScreenshotIndex.Filter(scan.Items, selectedSource) : scan.Items, newestFirst).ToList();
            if (reset)
            {
                foreach (var cleanup in tileCleanups.ToArray()) cleanup();
                tileCleanups.Clear();
                previews.Clear();
                tiles.Children.Clear();
                shownCount = BatchSize;
            }
            currentItems = rows;
            int target = Math.Min(shownCount, rows.Count);
            int start = reset ? 0 : tiles.Children.Count;
            for (int i = start; i < target; i++) AddTile(rows[i]);
            bool empty = rows.Count == 0;
            tiles.IsVisible = !empty;
            morePanel.IsVisible = !empty;
            moreText.Text = Format(T("已显示 {0} / {1}", "Showing {0} / {1}", "已顯示 {0} / {1}"), target, rows.Count);
            moreButton.IsVisible = rows.Count > shownCount;
            moreButton.IsEnabled = rows.Count > shownCount;
            emptyHost.IsVisible = empty;
            if (empty)
            {
                if (global)
                {
                    if (selectedSource != null && sourceMap.TryGetValue(selectedSource, out var source))
                    {
                        emptyTitle.Text = T("此文件夹暂无截图", "No screenshots in this folder", "此資料夾暫無截圖");
                        emptyDetail.Text = source.Folder;
                    }
                    else
                    {
                        emptyTitle.Text = T("还没有游戏截图", "No game screenshots yet", "還沒有遊戲截圖");
                        emptyDetail.Text = T("在游戏中按 F2 截图后，图片会出现在这里。也可以从版本设置打开截图文件夹。",
                            "Press F2 in a game to take a screenshot. It will appear here. You can also open the screenshots folder from version settings.",
                            "在遊戲中按 F2 截圖後，圖片會出現在這裡。也可以從版本設定開啟截圖資料夾。");
                    }
                }
                else
                {
                    emptyTitle.Text = T("此版本暂无截图", "No screenshots in this version", "此版本暫無截圖");
                    emptyDetail.Text = folder;
                }
            }
            UpdateTileLayout();
        }

        void AddTile(ScreenshotItem item)
        {
            var placeholder = D.Icon("Blocks/Grass", 46);
            placeholder.HorizontalAlignment = HorizontalAlignment.Center;
            placeholder.VerticalAlignment = VerticalAlignment.Center;
            var image = new Image { Name = "GalleryThumb", Stretch = Stretch.UniformToFill, IsVisible = false };
            var layer = new Grid { ClipToBounds = true, Children = { placeholder, image } };
            var preview = new Border
            {
                Height = 124, CornerRadius = new CornerRadius(5), ClipToBounds = true,
                Background = Application.Current?.Resources["ColorBrush6"] as IBrush ?? Brushes.LightGray,
                Child = layer
            };
            previews.Add(preview);
            var title = D.Caption(item.FileName, 12.5);
            title.TextWrapping = TextWrapping.NoWrap;
            var local = item.TakenUtc.ToLocalTime();
            string metaText = string.IsNullOrEmpty(item.SourceLabel) ? $"{local:yyyy/MM/dd HH:mm}" : $"{item.SourceLabel} · {local:yyyy/MM/dd HH:mm}";
            var meta = D.Caption(metaText, 11.5, true);
            meta.TextWrapping = TextWrapping.NoWrap;
            var content = new StackPanel { Spacing = 4, Margin = new Thickness(7, 7, 7, 8), Children = { preview, title, meta } };
            Button button = null!;
            button = D.Surface(content, () => OpenViewer(item));
            button.Classes.Add("galleryTile");
            button.Tag = item;
            button.Margin = new Thickness(4);
            AutomationProperties.SetName(button, item.FileName);
            ToolTip.SetTip(button, item.Path);

            var stateSession = active;
            if (stateSession == null)
            {
                tiles.Children.Add(button);
                return;
            }
            bool cleaned = false;
            bool visible = false;
            bool failed = false;
            CancellationTokenSource? loadCts = null;
            int requestId = 0;

            bool IsWanted()
            {
                if (cleaned || failed || stateSession.Cts.IsCancellationRequested ||
                    !ReferenceEquals(active, stateSession) || !button.IsEffectivelyVisible) return false;
                var origin = button.TranslatePoint(new Point(0, 0), galleryScroll);
                if (origin is not { } p) return false;
                return p.X < galleryScroll.Bounds.Width && p.X + button.Bounds.Width > 0 &&
                       p.Y < galleryScroll.Bounds.Height && p.Y + button.Bounds.Height > 0;
            }

            void ClearImage()
            {
                var source = image.Source as Bitmap;
                image.Source = null;
                image.IsVisible = false;
                placeholder.IsVisible = true;
                source?.Dispose();
            }

            void CancelLoad()
            {
                var pending = loadCts;
                loadCts = null;
                if (pending == null) return;
                try { pending.Cancel(); } catch (ObjectDisposedException) { }
            }

            void SetVisible(bool value)
            {
                if (cleaned || value == visible) return;
                visible = value;
                requestId++;
                CancelLoad();
                if (!value) { ClearImage(); return; }
                if (failed) return;
                _ = LoadThumbAsync();
            }

            void Evaluate() => SetVisible(IsWanted());

            void Cleanup()
            {
                if (cleaned) return;
                cleaned = true;
                visible = false;
                requestId++;
                CancelLoad();
                ClearImage();
            }

            async Task LoadThumbAsync()
            {
                if (cleaned || failed || !visible) return;
                int request = ++requestId;
                var cts = CancellationTokenSource.CreateLinkedTokenSource(stateSession.Cts.Token);
                loadCts = cts;
                var token = cts.Token;
                bool acquired = false;
                try
                {
                    await Task.Delay(50, token);
                    if (token.IsCancellationRequested || cleaned || !visible || request != requestId) return;
                    await stateSession.Gate.WaitAsync(token);
                    acquired = true;
                    if (token.IsCancellationRequested || cleaned || !visible || request != requestId) return;
                    var bitmap = await Task.Run(() => ScreenshotImages.Decode(item.Path, ThumbnailEdge, token), token);
                    if (token.IsCancellationRequested || cleaned || !visible || request != requestId ||
                        !ReferenceEquals(loadCts, cts) || !ReferenceEquals(active, stateSession))
                    {
                        bitmap?.Dispose();
                        return;
                    }
                    if (bitmap == null)
                    {
                        failed = true;
                        return;
                    }
                    image.Source = bitmap;
                    image.IsVisible = true;
                    placeholder.IsVisible = false;
                }
                catch (OperationCanceledException) { }
                catch (Exception) { if (!cleaned && visible) failed = true; }
                finally
                {
                    if (acquired) stateSession.Gate.Release();
                    if (ReferenceEquals(loadCts, cts)) loadCts = null;
                    cts.Dispose();
                }
            }

            tileCleanups.Add(Cleanup);
            button.DetachedFromVisualTree += (_, _) => Cleanup();
            button.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(Evaluate, DispatcherPriority.Loaded);
            button.EffectiveViewportChanged += (_, _) => Evaluate();
            button.SizeChanged += (_, _) => Evaluate();
            tiles.Children.Add(button);
        }

        void OpenSelectedFolder()
        {
            if (global)
            {
                if (selectedSource != null && sourceMap.TryGetValue(selectedSource, out var source) && Directory.Exists(source.Folder))
                    context.Open(source.Folder);
                return;
            }
            if (Directory.Exists(folder)) context.Open(folder);
        }

        void OpenViewer(ScreenshotItem item)
        {
            int index = currentItems.FindIndex(row => row.Path.Equals(item.Path, StringComparison.Ordinal));
            if (index < 0) return;
            string label = global
                ? string.IsNullOrEmpty(item.SourceLabel) ? T("全部文件夹", "All folders", "全部資料夾") : item.SourceLabel
                : versionLabel;
            new ScreenshotViewer(owner, currentItems, index, label).Show();
        }
    }
}
