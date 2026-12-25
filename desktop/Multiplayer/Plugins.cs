using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using JimmCL.Desktop.Multiplayer.Engine;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;
using Plugin = JimmCL.Desktop.Multiplayer.Engine.JimmServerPlugins.Entry;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private Control Plugins(Profile server)
    {
        string folder = store.PluginFolder(server);
        var search = Edit();
        search.PlaceholderText = T("搜索插件名称 / 描述 / 作者 / 文件名", "Search name, description, author or file", "搜尋外掛名稱 / 描述 / 作者 / 檔名");
        search.BorderThickness = new Thickness(0);
        search.Background = Brushes.Transparent;
        var heading = Surface(Line("Auto,*", 4,
            Glyph("M9 0A9 9 0 1 0 14 16.5L21 23.5L23.5 21L16.5 14A9 9 0 0 0 9 0Z M9 3A6 6 0 1 0 9 15A6 6 0 1 0 9 3Z", 15), search), new Thickness(14, 6));
        var items = new StackPanel { Spacing = 2 };
        var selection = new HashSet<Plugin>();
        List<Plugin> plugins = [], visible = [];
        int filter = 0;
        var tabs = new WrapPanel { ItemSpacing = 0, LineSpacing = 4 };
        string[] labels = [T("全部", "All", "全部"), T("启用", "Enabled", "啟用"), T("禁用", "Disabled", "停用")];
        var selectedCount = Text("");
        selectedCount.Foreground = Blue;
        selectedCount.HorizontalAlignment = HorizontalAlignment.Center;
        var selectionBar = Surface(new Control(), new Thickness(15, 9));
        selectionBar.HorizontalAlignment = HorizontalAlignment.Center;
        selectionBar.VerticalAlignment = VerticalAlignment.Bottom;
        selectionBar.Margin = new Thickness(0, 0, 0, 13);
        selectionBar.IsVisible = false;
        var enable = Link(new Button { Content = T("启用", "Enable", "啟用") });
        var disable = Link(new Button { Content = T("禁用", "Disable", "停用") });
        var spacer = new Control { Height = 64, IsVisible = false };
        Action? onDraw = null;
        var drawn = new Dictionary<Plugin, (Button Row, Border Accent)>();
        int origin = -1;
        bool dragging = false;
        HashSet<Plugin> baseline = [];
        const double RowHeight = 50, RowGap = 2;
        bool attached = false, loading = true, refreshing = false, loaded = false;
        string? loadError = null;
        int loadVersion = 0;

        var accent = Application.Current?.Resources["JimmBlue"] as IBrush ?? Brush.Parse("#2B4BAD");
        // ReloadAsync/SyncView are shared by the callbacks below. Declare every
        // control they touch here; all are assigned before the first callback can run.
        MyCard errorCard = null!, emptyCard = null!, tools = null!, listCard = null!;
        Button emptyInstall = null!, emptyReload = null!, install = null!, all = null!, archive = null!, reload = null!;
        var loadingView = new MyLoading
        {
            Text = T("正在加载插件列表", "Loading plugin list", "正在載入外掛清單"),
            Foreground = accent, Running = false, Width = 280, Height = 112
        };
        var loadingCard = Surface(loadingView, new Thickness(0));
        loadingCard.HorizontalAlignment = HorizontalAlignment.Center;
        loadingCard.VerticalAlignment = VerticalAlignment.Center;
        loadingCard.Margin = new Thickness(40);
        loadingCard.IsVisible = false;
        var errorTitle = Text(T("插件列表加载失败", "Could not load plugins", "無法載入外掛清單"), 15);
        errorTitle.FontWeight = FontWeight.SemiBold;
        errorTitle.Foreground = Red;
        errorTitle.HorizontalAlignment = HorizontalAlignment.Center;
        errorTitle.TextAlignment = TextAlignment.Center;
        var errorDetail = Text("", 12);
        errorDetail.Foreground = Muted;
        errorDetail.TextAlignment = TextAlignment.Center;
        errorDetail.MaxWidth = 560;
        var errorRetry = Sized(new Button { Content = T("重试", "Retry", "重試") }, 110, accent);
        errorRetry.HorizontalAlignment = HorizontalAlignment.Center;
        var errorBody = Column(8, errorTitle, errorDetail, errorRetry);
        errorBody.HorizontalAlignment = HorizontalAlignment.Center;
        errorBody.MaxWidth = 600;
        errorCard = Surface(errorBody, new Thickness(24));
        errorCard.HorizontalAlignment = HorizontalAlignment.Center;
        errorCard.VerticalAlignment = VerticalAlignment.Center;
        errorCard.Margin = new Thickness(40);
        errorCard.IsVisible = false;
        var emptyLabel = Text(T("尚未安装插件", "No plugins installed", "尚未安裝外掛"), 19);
        emptyLabel.FontWeight = FontWeight.SemiBold;
        emptyLabel.HorizontalAlignment = HorizontalAlignment.Center;
        var emptyRule = new Border { Height = 2, Background = Brush.Parse("#D8DDE7") };
        var emptyInfo = Text(T("你可以下载新的插件，或者从已经下载好的文件安装插件。",
            "Download new plugins or install them from files.", "你可以下載新的外掛，或從已下載好的檔案安裝外掛。"), 13);
        emptyInfo.HorizontalAlignment = HorizontalAlignment.Center;
        emptyInfo.TextAlignment = TextAlignment.Center;
        emptyInfo.MaxWidth = 560;

        Button EmptyButton(string title, Func<Task> handler, bool primary = false)
        {
            var button = Sized(ButtonFor(title, handler), 140, primary ? accent : null);
            return button;
        }
        var emptyDownload = EmptyButton(T("安装新插件", "Install plugins", "安裝新外掛"), () =>
        {
            InstallOnline();
            return Task.CompletedTask;
        }, true);
        emptyInstall = EmptyButton(T("从文件安装", "Install from file", "從檔案安裝"), InstallFromFilesAsync);
        var emptyOpen = EmptyButton(T("打开插件文件夹", "Open plugin folder", "開啟外掛資料夾"), () =>
        {
            OpenFolder();
            return Task.CompletedTask;
        });
        emptyReload = ReloadButton(ReloadAsync);
        var emptyHeading = Line("*,Auto", 8, emptyLabel, emptyReload);
        var emptyBody = Column(10, emptyHeading, emptyRule, emptyInfo, Row(emptyDownload, emptyInstall, emptyOpen));
        emptyBody.HorizontalAlignment = HorizontalAlignment.Center;
        emptyBody.MaxWidth = 640;
        emptyCard = Surface(emptyBody, new Thickness(24, 18, 24, 22));
        emptyCard.HorizontalAlignment = HorizontalAlignment.Center;
        emptyCard.VerticalAlignment = VerticalAlignment.Center;
        emptyCard.Margin = new Thickness(40);
        emptyCard.IsVisible = false;

        string downloadLabel = T("安装新插件", "Install plugins", "安裝新外掛");
        var open = Sized(ActionButton(T("打开文件夹", "Open folder", "開啟資料夾"), OpenFolder), 110);
        install = Sized(ButtonFor(T("从文件安装", "Install from file", "從檔案安裝"), InstallFromFilesAsync), 110);
        var download = Sized(ActionButton(downloadLabel, InstallOnline), 110, accent);
        all = Sized(ActionButton(T("全选", "Select all", "全選"), SelectAll), 110);
        tools = Surface(Row(download, install, open, all), new Thickness(15, 15, 15, 15));
        archive = ButtonFor(T("删除", "Remove", "刪除"), async () =>
        {
            RequireStopped();
            if (selection.Count == 0) return;
            var chosen = selection.ToArray();
            if (!await context.ConfirmAsync(T("将所选插件移至服务器的 PluginArchive 文件夹？",
                "Move selected plugins to this server’s PluginArchive folder?", "將選取的外掛程式移至伺服器的 PluginArchive 資料夾？") +
                "\n" + string.Join("\n", chosen.Select(p => p.FileName)))) return;
            RequireStopped();
            var directory = Directory.CreateDirectory(Path.Combine(store.Folder(server), "PluginArchive"));
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException(directory.FullName);
            var destination = directory.CreateSubdirectory(Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var plugin in chosen)
                {
                    var source = Path.Combine(store.PluginFolder(server), plugin.FileName);
                    if ((File.GetAttributes(source) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                        throw new IOException(plugin.FileName);
                    File.Move(source, Path.Combine(destination.FullName, plugin.FileName));
                }
                Status(destination.FullName);
            }
            finally { await ReloadAsync(); }
        });
        enable.Click += async (_, _) => await ToggleAsync(true);
        disable.Click += async (_, _) => await ToggleAsync(false);
        var actions = Row(enable, disable, Link(archive), Link(ActionButton(T("取消选择", "Deselect", "取消選擇"), ClearSelection)));
        selectionBar.Child = Column(4, selectedCount, actions);
        reload = ReloadButton(ReloadAsync);
        listCard = Surface(Column(7, Line("*,Auto", 9, tabs, reload), items), new Thickness(18, 12, 18, 21));
        reload.VerticalAlignment = VerticalAlignment.Top;
        var page = Page(heading, tools, listCard, spacer);
        var pane = new Grid { Children = { page, emptyCard, loadingCard, errorCard, selectionBar } };

        void SyncView()
        {
            bool editable = !store.IsRunning(server) && !preparing.ContainsKey(server.Id) && !loading;
            loadingView.Running = loading;
            loadingCard.IsVisible = loading;
            errorCard.IsVisible = !loading && loadError != null;
            errorDetail.Text = loadError ?? "";
            bool content = !loading && loadError == null && loaded && plugins.Count > 0;
            emptyCard.IsVisible = !loading && loadError == null && loaded && plugins.Count == 0;
            heading.IsVisible = tools.IsVisible = listCard.IsVisible = content;
            selectionBar.IsVisible = spacer.IsVisible = content && selection.Count > 0;
            all.IsEnabled = install.IsEnabled = archive.IsEnabled = editable;
            emptyInstall.IsEnabled = editable;
            enable.IsEnabled = editable && selection.Any(p => !p.Enabled);
            disable.IsEnabled = editable && selection.Any(p => p.Enabled);
            reload.IsEnabled = emptyReload.IsEnabled = !loading;
        }

        void PaintRow(Plugin plugin, Button row, Border accentBar)
        {
            bool selected = selection.Contains(plugin);
            row.Background = selected ? Brush.Parse("#EEF3FC")
                : row.IsPointerOver ? Brush.Parse("#F4F6FA") : Brushes.Transparent;
            accentBar.Background = selected ? accent : Brushes.Transparent;
        }

        void UpdateSelection()
        {
            foreach (var (plugin, row) in drawn) PaintRow(plugin, row.Row, row.Accent);
            selectedCount.Text = T($"已选择 {selection.Count} 个文件", $"{selection.Count} selected", $"已選取 {selection.Count} 個檔案");
            onDraw?.Invoke();
        }

        void Draw()
        {
            items.Children.Clear();
            tabs.Children.Clear();
            drawn.Clear();
            origin = -1;
            var term = search.Text?.Trim() ?? "";
            var matches = plugins.Where(p => string.Join(" ", p.Name, p.FileName, p.Author, p.Description)
                .Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToList();
            bool Match(Plugin p, int which) => which == 0 || p.Enabled == (which == 1);
            visible = matches.Where(p => Match(p, filter)).ToList();
            for (int i = 0; i < 3; i++)
            {
                int current = i;
                var count = matches.Count(p => Match(p, current));
                if (filter != current && i > 0 && (count == 0 || i == 1 && count == matches.Count)) continue;
                var label = current == 0 && term.Length > 0 ? T("搜索结果", "Results", "搜尋結果") : labels[i];
                var button = Link(ActionButton($"{label} ({count})", () =>
                {
                    filter = current;
                    selection.Clear();
                    Draw();
                }), 27);
                button.Padding = new Thickness(11, 0);
                button.CornerRadius = new CornerRadius(14);
                button.Background = filter == i ? Blue : Brushes.Transparent;
                button.Foreground = filter == i ? Brushes.White : Blue;
                tabs.Children.Add(button);
            }
            foreach (var plugin in visible)
            {
                var row = Link(new Button
                {
                    Height = RowHeight, MinHeight = 0, Padding = new Thickness(6, 0, 10, 0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(4)
                }, RowHeight);
                row.Padding = new Thickness(6, 0, 10, 0);
                var accentBar = new Border
                {
                    Width = 4, Height = 28, CornerRadius = new CornerRadius(2),
                    Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center
                };
                accentBar.AttachedToVisualTree += (_, _) =>
                {
                    if (accentBar.TryFindResource("JimmMotion", out var motion) && motion is false) return;
                    accentBar.Transitions = new Transitions
                    {
                        new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) }
                    };
                };
                var iconBox = new Border
                {
                    Width = 34, Height = 34, CornerRadius = new CornerRadius(6), ClipToBounds = true,
                    Background = Brush.Parse("#0E000000"), HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center, Opacity = plugin.Enabled ? 1 : .62,
                    Child = D.Icon("Icons/NoIcon", 34)
                };
                var name = Text(plugin.Name, 14);
                name.TextWrapping = TextWrapping.NoWrap;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.Foreground = plugin.Enabled ? Brush.Parse("#2F323B") : Muted;
                if (!plugin.Enabled)
                {
                    name.TextDecorations = TextDecorations.Strikethrough;
                }
                var stateText = Caption(plugin.Enabled ? T("已启用", "Enabled", "已啟用") : T("已禁用", "Disabled", "已停用"));
                stateText.FontSize = 11;
                stateText.FontWeight = FontWeight.SemiBold;
                stateText.Foreground = plugin.Enabled ? accent : Muted;
                stateText.VerticalAlignment = VerticalAlignment.Center;
                var versionText = Caption(plugin.Version.Length > 0 ? plugin.Version : "");
                versionText.IsVisible = plugin.Version.Length > 0;
                var titleLine = Line("*,Auto,Auto", 8, name, stateText, versionText);
                var metaParts = new List<string>();
                if (plugin.Author.Length > 0) metaParts.Add(plugin.Author);
                metaParts.Add(plugin.FileName);
                if (plugin.Description.Length > 0) metaParts.Add(plugin.Description.ReplaceLineEndings(" "));
                var meta = Caption(string.Join("  ·  ", metaParts));
                var labels = Column(1, titleLine, meta);
                row.Content = Line("5,40,*", 7, accentBar, iconBox, labels);
                drawn.Add(plugin, (row, accentBar));
                row.Click += (_, _) =>
                {
                    if (dragging) { dragging = false; return; }
                    if (!selection.Remove(plugin)) selection.Add(plugin);
                    UpdateSelection();
                };
                row.PointerEntered += (_, _) => PaintRow(plugin, row, accentBar);
                row.PointerExited += (_, _) => PaintRow(plugin, row, accentBar);
                row.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
                {
                    if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
                    origin = visible.IndexOf(plugin);
                    baseline = [.. selection];
                    dragging = false;
                }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                row.PointerMoved += (_, e) =>
                {
                    if (origin < 0 || !e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
                    int end = Math.Clamp((int)(e.GetPosition(items).Y / (RowHeight + RowGap)), 0, visible.Count - 1);
                    if (end == origin && !dragging) return;
                    dragging = true;
                    selection.Clear();
                    selection.UnionWith(baseline);
                    for (int i = Math.Min(origin, end); i <= Math.Max(origin, end); i++)
                    {
                        if (baseline.Contains(visible[origin])) selection.Remove(visible[i]);
                        else selection.Add(visible[i]);
                    }
                    UpdateSelection();
                };
                var detail = string.Join("\n", new[] { plugin.FileName, plugin.Version, plugin.Author, plugin.Description }
                    .Where(s => !string.IsNullOrWhiteSpace(s)));
                ToolTip.SetTip(row, detail);
                row.PointerReleased += async (_, e) =>
                {
                    if (e.InitialPressMouseButton == MouseButton.Right)
                        await context.ConfirmAsync(detail, plugin.Name, T("确定", "OK", "確定"));
                };
                items.Children.Add(row);
                PaintRow(plugin, row, accentBar);
            }
            if (items.Children.Count == 0)
                items.Children.Add(Text(T("暂无匹配的插件", "No matching plugins", "沒有符合的外掛程式")));
            UpdateSelection();
        }

        async Task ReloadAsync()
        {
            if (!attached || refreshing) return;
            refreshing = true;
            int version = ++loadVersion;
            loading = true;
            loadError = null;
            SyncView();
            try
            {
                var listed = await Task.Run(() => JimmServerPlugins.List(folder));
                if (version != loadVersion || !attached) return;
                plugins = listed;
                loaded = true;
                selection.Clear();
                Draw();
            }
            catch (Exception ex)
            {
                if (version != loadVersion || !attached) return;
                loadError = ex.Message;
                Status(ex.Message);
            }
            finally
            {
                if (version == loadVersion && attached)
                {
                    loading = false;
                    refreshing = false;
                    SyncView();
                }
            }
        }

        void RequireStopped()
        {
            if (store.IsRunning(server) || preparing.ContainsKey(server.Id)) throw new InvalidOperationException(StopForChanges);
        }

        void InstallOnline()
        {
            JimmServerStore.PreferredPluginServerId = server.Id;
            context.Navigate("plugin");
        }

        async Task InstallFromFilesAsync()
        {
            RequireStopped();
            if (TopLevel.GetTopLevel(items) is not { } owner) return;
            var picked = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Java Archive") { Patterns = ["*.jar"] }]
            });
            var files = picked.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
            if (files.Length == 0) return;
            if (!await context.ConfirmAsync(T("仅安装可信的插件，确认安装所选文件？",
                "Install the selected plugins only if you trust their sources. Continue?", "只安裝可信的外掛程式，確定安裝所選檔案？") +
                "\n" + string.Join("\n", files.Select(Path.GetFileName)))) return;
            RequireStopped();
            try { foreach (var file in files) JimmServerPlugins.Install(folder, file); }
            finally { await ReloadAsync(); }
        }

        async Task ToggleAsync(bool enabled)
        {
            try
            {
                RequireStopped();
                foreach (var plugin in selection.Where(p => p.Enabled != enabled))
                    JimmServerPlugins.SetEnabled(folder, plugin, enabled);
            }
            catch (Exception ex) { Status(ex.Message); }
            await ReloadAsync();
        }

        void OpenFolder()
        {
            try { Open(Directory.CreateDirectory(folder).FullName); }
            catch (Exception ex) { Status(ex.Message); }
        }

        void SelectAll()
        {
            selection.UnionWith(visible);
            UpdateSelection();
        }

        void ClearSelection()
        {
            selection.Clear();
            UpdateSelection();
        }

        search.TextChanged += (_, _) => { selection.Clear(); Draw(); };
        pane.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && selection.Count != 0) { ClearSelection(); e.Handled = true; }
            else if (!search.IsFocused && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && e.Key == Key.A)
            { SelectAll(); e.Handled = true; }
        };
        pane.AttachedToVisualTree += (_, _) =>
        {
            attached = true;
            updateServer = SyncView;
            _ = ReloadAsync();
        };
        pane.DetachedFromVisualTree += (_, _) =>
        {
            attached = false;
            refreshing = false;
            loadVersion++;
            if (updateServer == SyncView) updateServer = null;
        };
        errorRetry.Click += (_, _) => { _ = ReloadAsync(); };
        onDraw = SyncView;
        SyncView();
        return pane;
    }
}
