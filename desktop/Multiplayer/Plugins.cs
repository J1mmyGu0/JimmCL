using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using JimmCL.Desktop.Multiplayer.Engine;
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
        var items = Column(0);
        var selection = new HashSet<Plugin>();
        List<Plugin> plugins = [], visible = [];
        int filter = 0;
        var tabs = Row();
        tabs.ItemSpacing = 4;
        string[] labels = [T("全部", "All", "全部"), T("启用", "Enabled", "啟用"), T("禁用", "Disabled", "停用")];
        var selectedCount = Text("");
        selectedCount.Foreground = Blue;
        selectedCount.HorizontalAlignment = HorizontalAlignment.Center;
        var selectionBar = Surface(new Control(), new Thickness(15, 9));
        selectionBar.HorizontalAlignment = HorizontalAlignment.Center;
        selectionBar.VerticalAlignment = VerticalAlignment.Bottom;
        selectionBar.Margin = new Thickness(0, 0, 0, 13);
        var enable = Link(new Button { Content = T("启用", "Enable", "啟用") });
        var disable = Link(new Button { Content = T("禁用", "Disable", "停用") });
        var spacer = new Control { Height = 64, IsVisible = false };
        Action? onDraw = null;
        var drawn = new Dictionary<Plugin, Button>();
        void UpdateSelection()
        {
            foreach (var (plugin, row) in drawn)
            {
                var selected = selection.Contains(plugin);
                if (selected == (row.BorderThickness.Left > 0)) continue;
                if (selected)
                {
                    row.Background = Brush.Parse("#EFF2FA");
                    row.BorderBrush = Brush.Parse("#D5E1FF");
                }
                else
                {
                    row.ClearValue(Button.BackgroundProperty);
                    row.ClearValue(Button.BorderBrushProperty);
                }
                row.BorderThickness = new Thickness(selected ? .7 : 0);
            }
            selectionBar.IsVisible = spacer.IsVisible = selection.Count != 0;
            selectedCount.Text = T($"已选择 {selection.Count} 个文件", $"{selection.Count} selected", $"已選擇 {selection.Count} 個檔案");
            onDraw?.Invoke();
        }
        int origin = -1;
        bool dragging = false;
        HashSet<Plugin> baseline = [];
        enable.Click += (_, _) => Toggle(true);
        disable.Click += (_, _) => Toggle(false);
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
                button.Padding = new Thickness(10, 0);
                button.CornerRadius = new CornerRadius(14);
                button.Background = filter == i ? Blue : Brushes.Transparent;
                button.Foreground = filter == i ? Brushes.White : Blue;
                tabs.Children.Add(button);
            }
            foreach (var plugin in visible)
            {
                var row = Link(ActionButton(plugin.Name, () =>
                {
                    if (dragging) { dragging = false; return; }
                    if (!selection.Remove(plugin)) selection.Add(plugin);
                    UpdateSelection();
                }), 44);
                drawn.Add(plugin, row);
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
                    int end = Math.Clamp((int)(e.GetPosition(items).Y / 44), 0, visible.Count - 1);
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
                row.HorizontalAlignment = row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                row.Padding = new Thickness(7, 0);
                var name = Text(plugin.Name, 14);
                name.TextWrapping = TextWrapping.NoWrap;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                if (!plugin.Enabled)
                {
                    name.TextDecorations = TextDecorations.Strikethrough;
                    name.Foreground = Muted;
                }
                var info = Caption(Path.GetFileNameWithoutExtension(plugin.FileName.Replace(".jar.disabled", ".jar")) + "  " + plugin.Description);
                var version = Caption(plugin.Version.Length > 0 ? " |  " + plugin.Version : "");
                var cube = Glyph("M12 1L23 7V19L12 25L1 19V7Z M12 3.5L4 8L12 12.5L20 8Z M3 10V17.7L11 22V14.5Z M21 10L13 14.5V22L21 17.7Z", 27, Muted);
                row.Content = Line("Auto,*", 9, cube, Column(1, Line("Auto,*", 4, name, version), info));
                var detail = string.Join("\n", new[] { plugin.FileName, plugin.Version, plugin.Author, plugin.Description }
                    .Where(s => !string.IsNullOrWhiteSpace(s)));
                ToolTip.SetTip(row, detail);
                row.PointerReleased += async (_, e) =>
                {
                    if (e.InitialPressMouseButton == MouseButton.Right)
                        await context.ConfirmAsync(detail, plugin.Name, T("确定", "OK", "確定"));
                };
                items.Children.Add(row);
            }
            if (items.Children.Count == 0)
                items.Children.Add(Text(T("暂无匹配的插件", "No matching plugins", "沒有符合的外掛程式")));
            UpdateSelection();
        }
        void Refresh()
        {
            selection.Clear();
            plugins = JimmServerPlugins.List(folder);
            Draw();
        }
        void RequireStopped()
        {
            if (store.IsRunning(server) || preparing.ContainsKey(server.Id)) throw new InvalidOperationException(StopForChanges);
        }
        var install = ButtonFor(T("从文件安装", "Install from file", "從檔案安裝"), async () =>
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
            finally { Refresh(); }
        });
        void Toggle(bool enabled)
        {
            try
            {
                RequireStopped();
                foreach (var plugin in selection.Where(p => p.Enabled != enabled))
                    JimmServerPlugins.SetEnabled(folder, plugin, enabled);
            }
            catch (Exception ex) { Status(ex.Message); }
            try { Refresh(); } catch (Exception ex) { Status(ex.Message); }
        }
        var archive = ButtonFor(T("删除", "Remove", "刪除"), async () =>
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
            finally { Refresh(); }
        });
        search.TextChanged += (_, _) => { selection.Clear(); Draw(); };
        void SelectAll()
        {
            selection.UnionWith(visible);
            UpdateSelection();
        }
        void ClearSelection() { selection.Clear(); UpdateSelection(); }
        var download = ActionButton(T("下载新插件", "Download plugins", "下載新外掛"), () =>
        {
            JimmServerStore.PreferredPluginServerId = server.Id;
            context.Navigate("plugin");
        });
        var open = Sized(ActionButton(T("打开文件夹", "Open folder", "開啟資料夾"), () => Open(Directory.CreateDirectory(folder).FullName)), 110, Blue);
        var all = Sized(ActionButton(T("全选", "Select all", "全選"), SelectAll), 110);
        var tools = Surface(Row(open, Sized(install, 110), Sized(download, 110), all), new Thickness(15));
        var actions = Row(enable, disable, Link(archive), Link(ActionButton(T("取消选择", "Deselect", "取消選擇"), ClearSelection)));
        selectionBar.Child = Column(4, selectedCount, actions);
        var reload = ReloadButton(() => { Refresh(); return Task.CompletedTask; });
        var list = Surface(Column(7, Line("*,Auto", 9, tabs, reload), items), new Thickness(18, 12, 18, 21));
        var emptyLabel = Text(T("尚未安装插件", "No plugins installed", "尚未安裝外掛"), 15);
        emptyLabel.FontWeight = FontWeight.SemiBold;
        var emptyInfo = Text(T("你可以下载新的插件，或者从已经下载好的文件安装插件。",
            "Download new plugins or install them from files.", "你可以下載新的外掛，或從已下載好的檔案安裝外掛。"));
        var empty = Surface(Stack(Line("*,Auto", 8, emptyLabel, ReloadButton(() => { Refresh(); return Task.CompletedTask; })),
            emptyInfo), new Thickness(25, 16, 25, 22));
        var page = Page(heading, empty, tools, list, spacer);
        var pane = new Grid { Children = { page, selectionBar } };
        void Sync()
        {
            bool editable = !store.IsRunning(server) && !preparing.ContainsKey(server.Id);
            all.IsEnabled = install.IsEnabled = archive.IsEnabled = editable;
            enable.IsEnabled = editable && selection.Any(p => !p.Enabled);
            disable.IsEnabled = editable && selection.Any(p => p.Enabled);
            heading.IsVisible = all.IsVisible = list.IsVisible = plugins.Count > 0;
            empty.IsVisible = plugins.Count == 0;
        }
        onDraw = Sync;
        pane.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && selection.Count != 0) { ClearSelection(); e.Handled = true; }
            else if (!search.IsFocused && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && e.Key == Key.A)
            { SelectAll(); e.Handled = true; }
        };
        pane.AttachedToVisualTree += (_, _) =>
        {
            updateServer = Sync;
            try { Refresh(); }
            catch (Exception ex) { Status(ex.Message); }
        };
        pane.DetachedFromVisualTree += (_, _) => { if (updateServer == Sync) updateServer = null; };
        return pane;
    }
}
