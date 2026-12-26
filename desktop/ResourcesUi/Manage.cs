using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    private string? searchForInstance;

    public Control Manage()
    {
        var work = new Work(context);
        var accent = Application.Current?.Resources["JimmBlue"] as IBrush ?? Brush.Parse("#2B4BAD");
        string[] filters = [T("全部", "All", "全部"), T("启用", "Enabled", "啟用"),
            T("禁用", "Disabled", "停用"), T("可更新", "Updates", "可更新")];
        var tabs = new WrapPanel { ItemSpacing = 0, LineSpacing = 4 };
        int filter = 0;
        var search = new TextBox
        {
            PlaceholderText = T("搜索 Mod 名称 / 描述 / 标签", "Search mods, descriptions and tags", "搜尋 Mod 名稱 / 描述 / 標籤"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Height = 35, MinHeight = 35, Background = Brushes.White
        };
        var list = new StackPanel { Spacing = 2 };
        var main = D.Sheet();
        main.Margin = new Thickness(25, 25, 25, 25);
        var scroll = new ScrollViewer { Content = main };
        var empty = new StackPanel { Spacing = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var emptyCard = D.Card(empty, new Thickness(24));
        emptyCard.Margin = new Thickness(40);
        emptyCard.HorizontalAlignment = HorizontalAlignment.Center;
        emptyCard.VerticalAlignment = VerticalAlignment.Center;
        emptyCard.IsVisible = false;
        var loader = new MyLoading
        {
            Text = T("正在获取 Mod 列表", "Loading mods", "正在取得 Mod 清單"),
            ShowProgress = true,
            Running = false
        };
        var loadingCard = loader.CreateCard();
        var selection = new ModSelection();
        var view = new Grid { Children = { scroll, emptyCard, loadingCard, selection.Card } };
        scroll.IsVisible = false;
        loadingCard.IsVisible = true;
        loader.Running = true;
        List<LocalMod> all = [];
        List<LocalMod> visible = [];
        string folder = "";
        string instance = context.Instance;
        var bulk = new Dictionary<ModAction, Button>();
        var cancel = Command(T("取消", "Cancel", "取消"), work.Cancel, false, 0);
        cancel.Height = 28;
        cancel.MinHeight = 0;
        cancel.Margin = default;
        cancel.IsVisible = false;
        bool refreshing = true, loadFailed = false, operation = false;
        int refreshVersion = 0;

        void UpdateViewState()
        {
            bool loading = refreshing || loadFailed;
            loadingCard.IsVisible = loading;
            loader.Running = refreshing;
            loader.IsError = loadFailed;
            bool working = work.Activity.IsVisible;
            bool showEmpty = !loading && !working && all.Count == 0 && string.IsNullOrWhiteSpace(work.Message.Text);
            emptyCard.IsVisible = showEmpty;
            scroll.IsVisible = !loading && !showEmpty;
            int count = loading || working ? 0 : all.Count(x => x.Selected);
            main.Margin = new Thickness(25, 25, 25, count > 0 ? 105 : 25);
            selection.Update(count, T($"已选择 {count} 个文件", $"{count} files selected", $"已選取 {count} 個檔案"));
            UpdateCancel();
        }

        void SelectionChanged()
        {
            foreach (var (action, button) in bulk)
                button.IsEnabled = all.Any(item => item.Selected && (action switch
                {
                    ModAction.Update => item.Update != null,
                    ModAction.Enable => !item.Enabled,
                    ModAction.Disable => item.Enabled,
                    _ => true
                }));
            UpdateViewState();
        }

        Button IconButton(string tip, string path, Action click)
        {
            var button = D.Surface(D.Glyph(path, 14, 14), click);
            button.Width = button.Height = 25;
            ToolTip.SetTip(button, tip);
            return button;
        }

        Button ToolButton(string title, Action action, bool primary, double width)
        {
            var button = Command(title, action, primary, width);
            button.Height = 35;
            button.Padding = new Thickness(10, 0);
            button.Margin = new Thickness(0, 0, 15, 7);
            return button;
        }

        void Render(bool reset = false)
        {
            string query = search.Text?.Trim() ?? "";
            if (reset) scroll.Offset = default;
            var matches = all.Where(x => $"{x.Name} {x.ModId} {x.Caption} {x.Description}"
                .Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            int enabled = matches.Count(x => x.Enabled);
            int[] counts = [matches.Count, enabled, matches.Count - enabled, matches.Count(x => x.Update != null)];
            foreach (var pill in tabs.Children.OfType<Button>())
            {
                if (pill.Tag is not int index) continue;
                var name = index == 0 && query.Length > 0 ? T("搜索结果", "Results", "搜尋結果") : filters[index];
                pill.Content = $"{name} ({counts[index]})";
                pill.Classes.Set("current", index == filter);
                pill.IsVisible = index == 0 || index == filter || (counts[index] > 0 && (index != 1 || enabled < matches.Count));
            }
            visible = matches.Where(x => filter switch
            {
                1 => x.Enabled, 2 => !x.Enabled, 3 => x.Update != null, _ => true
            }).ToList();
            // WPF RefreshUI keeps SelectedMods only for ShowingMods, so a
            // search/filter must never leave hidden rows selected for bulk work.
            foreach (var item in all)
                if (!visible.Contains(item)) item.Selected = false;
            list.Children.Clear();
            if (visible.Count == 0)
                list.Children.Add(Label(T("这里没有匹配的 Mod", "No matching mods", "這裡沒有符合的 Mod")));
            foreach (var item in visible)
            {
                var check = new CheckBox { IsChecked = item.Selected, VerticalAlignment = VerticalAlignment.Center, MinWidth = 20 };
                check.Margin = new Thickness(2, 0, 4, 0);
                ToolTip.SetTip(check, item.Caption);
                string status = item.Enabled ? T("已启用", "Enabled", "已啟用") : T("已禁用", "Disabled", "已停用");
                var title = D.Caption(item.Title, 14);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.Foreground = item.Enabled ? D.Ink : D.Grey;
                if (!item.Enabled) title.TextDecorations = TextDecorations.Strikethrough;
                var state = D.Caption(status, 11);
                state.Foreground = item.Enabled ? accent : D.Grey;
                state.FontWeight = FontWeight.SemiBold;
                var version = D.Caption(item.Version, 12, true);
                version.IsVisible = item.Version.Length > 0;
                var titleLine = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 7
                };
                titleLine.Children.Add(title);
                Grid.SetColumn(state, 1);
                titleLine.Children.Add(state);
                Grid.SetColumn(version, 2);
                titleLine.Children.Add(version);
                if (item.Update is { } update)
                {
                    var updateButton = IconButton(T("更新", "Update", "更新") + " · " + update.Version,
                        "M8,15 V1 M2,7 L8,1 14,7", () => Change([item], ModAction.Update));
                    updateButton.Margin = new Thickness(-3, 0, 0, 0);
                    Grid.SetColumn(updateButton, 3);
                    titleLine.Children.Add(updateButton);
                }
                var metaParts = new List<string>();
                if (item.Authors.Length > 0) metaParts.Add(item.Authors);
                metaParts.Add(item.Name);
                var meta = D.Caption(string.Join("  ·  ", metaParts), 12, true);
                meta.TextTrimming = TextTrimming.CharacterEllipsis;
                var info = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(titleLine);
                info.Children.Add(meta);
                var caption = D.Surface(info, () => check.IsChecked = check.IsChecked != true);
                caption.Height = 48;
                caption.Padding = new Thickness(0);
                caption.Background = Brushes.Transparent;
                caption.VerticalContentAlignment = VerticalAlignment.Center;
                caption.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                var details = Label(string.Join("\n", new[] { item.Name, item.ModId, item.Description }.Where(s => s.Length > 0)), 12);
                details.IsVisible = false;
                details.Margin = new Thickness(72, 2, 12, 8);
                var actions = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right
                };
                void Info() => details.IsVisible = !details.IsVisible;
                actions.Children.Add(IconButton(T("详情", "Details", "詳細資料"),
                    "M8,1 A7,7 0 1 0 8.01,1 M8,4 V5 M8,8 V12", Info));
                actions.Children.Add(IconButton(T("打开文件位置", "Open file location", "開啟檔案位置"),
                    "M1,3 H6 L8,5 H15 V14 H1 Z", ShowFolder));
                actions.Children.Add(IconButton(item.Enabled ? T("禁用", "Disable", "停用") : T("启用", "Enable", "啟用"),
                    item.Enabled ? "M8,1 A7,7 0 1 0 8.01,1 M4,8 H12" : "M1,8 L6,13 15,3",
                    () => Change([item], item.Enabled ? ModAction.Disable : ModAction.Enable)));
                actions.Children.Add(IconButton(T("删除", "Delete", "刪除"),
                    "M1,4 H15 M6,1 H10 M3,4 L4,15 H12 L13,4 M6,7 V12 M10,7 V12",
                    () => Change([item], ModAction.Remove)));
                var iconBox = new Border
                {
                    Width = 34, Height = 34, CornerRadius = new CornerRadius(6), ClipToBounds = true,
                    Background = Brush.Parse("#0E000000"), HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center, Opacity = item.Enabled ? 1 : .62,
                    Child = D.Icon("Icons/NoIcon", 34)
                };
                iconBox.Margin = new Thickness(0, 0, 6, 0);
                var entry = D.Line("29,40,*,Auto", check, iconBox, caption, actions);
                entry.MinHeight = 48;
                var row = new Border
                {
                    Child = entry, MinHeight = 48, CornerRadius = new CornerRadius(3),
                    Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(0, 0, 2, 0)
                };
                void PaintRow()
                {
                    row.Background = item.Selected ? Brush.Parse("#EEF3FC")
                        : entry.IsPointerOver ? Brush.Parse("#F3F5FA") : Brushes.Transparent;
                    row.BorderBrush = item.Selected ? accent : Brushes.Transparent;
                }
                void UpdateActions() => actions.Opacity = entry.IsPointerOver || entry.IsKeyboardFocusWithin ? 1 : 0;
                PaintRow();
                UpdateActions();
                check.IsCheckedChanged += (_, _) =>
                {
                    item.Selected = check.IsChecked == true;
                    SelectionChanged();
                    PaintRow();
                };
                entry.PointerEntered += (_, _) => { PaintRow(); UpdateActions(); };
                entry.PointerExited += (_, _) => { PaintRow(); UpdateActions(); };
                entry.GotFocus += (_, _) => { PaintRow(); UpdateActions(); };
                entry.LostFocus += (_, _) => { PaintRow(); UpdateActions(); };
                caption.PointerReleased += (_, e) =>
                {
                    if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Right) return;
                    Info();
                    e.Handled = true;
                };
                ToolTip.SetTip(caption, item.Name + (item.Update is { } newer ? "\n↑ " + newer.Version : ""));
                row.AttachedToVisualTree += (_, _) =>
                {
                    if (row.TryFindResource("JimmMotion", out var motion) && motion is false) return;
                    row.Transitions = new Transitions
                    {
                        new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
                        new BrushTransition { Property = Border.BorderBrushProperty, Duration = TimeSpan.FromMilliseconds(120) }
                    };
                    actions.Transitions = new Transitions
                    {
                        new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(90) }
                    };
                };
                list.Children.Add(new StackPanel { Children = { row, details } });
            }
            SelectionChanged();
        }

        async Task Refresh(CancellationToken ct)
        {
            int version = ++refreshVersion;
            refreshing = true;
            loadFailed = false;
            loader.IsError = false;
            loader.Progress = 0;
            UpdateViewState();
            string targetInstance = context.Instance;
            try
            {
                if (instance != targetInstance)
                {
                    instance = targetInstance;
                    all.Clear();
                    Render(true);
                }
                folder = ResourceFiles.DirectoryFor(targetInstance, "mods");
                string currentFolder = folder;
                long lastProgress = Environment.TickCount64 - 100;
                var progress = new Progress<double>(value =>
                {
                    if (version != refreshVersion || !refreshing || targetInstance != context.Instance) return;
                    long now = Environment.TickCount64;
                    if (value < 1 && now - lastProgress < 100) return;
                    lastProgress = now;
                    loader.Progress = value;
                });
                var result = await Task.Run(() => ResourceFiles.EnumerateMods(currentFolder, ct, progress), ct);
                if (version != refreshVersion) return;
                if (targetInstance != context.Instance)
                {
                    instance = context.Instance;
                    all.Clear();
                    Render(true);
                    return;
                }
                all = result;
                Render();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (version != refreshVersion || targetInstance != context.Instance) return;
                loadFailed = true;
                loader.TextError = work.Describe(ex);
                throw;
            }
            finally
            {
                if (version == refreshVersion)
                {
                    refreshing = false;
                    loader.Running = false;
                    UpdateViewState();
                }
            }
        }

        void RunOperation(Func<CancellationToken, Task> action) => work.Run(async ct =>
        {
            operation = true;
            UpdateCancel();
            try { await action(ct); }
            finally { operation = false; UpdateCancel(); }
        });

        void Change(IEnumerable<LocalMod> selection, ModAction action) => RunOperation(async ct =>
        {
            var selected = selection.Where(x => action switch
            {
                ModAction.Disable => x.Enabled, ModAction.Enable => !x.Enabled, ModAction.Update => x.Update != null, _ => true
            }).ToArray();
            if (selected.Length == 0) return;
            if (action is ModAction.Remove or ModAction.Update)
            {
                string question = action == ModAction.Remove
                    ? T("将所选 Mod 移至备份目录？", "Move the selected mods to backup?", "將所選 Mod 移至備份目錄？")
                    : T("更新所选 Mod 并保留旧版？", "Update selected mods and retain backups?", "更新所選 Mod 並保留舊版？");
                if (!await context.ConfirmAsync(question + "\n" + string.Join("\n", selected.Take(6).Select(x => x.Name)) +
                    (selected.Length > 6 ? $"\n… +{selected.Length - 6}" : ""))) return;
            }

            var failures = new List<string>();
            try
            {
                foreach (var mod in selected)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        string source = ResourceFiles.Resolve(folder, mod.Name);
                        switch (action)
                        {
                            case ModAction.Disable:
                                File.Move(source, ResourceFiles.Resolve(folder, mod.ActiveName + ".disabled"));
                                break;
                            case ModAction.Enable:
                                File.Move(source, ResourceFiles.Resolve(folder, mod.ActiveName));
                                break;
                            case ModAction.Update:
                                context.Status("↑ " + mod.Name);
                                await ResourceFiles.ReplaceMod(context.Http, folder, mod, ct);
                                break;
                            case ModAction.Remove:
                                var backup = ResourceFiles.DirectoryFor(folder, ".jimmcl-backups/" + Guid.NewGuid().ToString("N"));
                                File.Move(source, Path.Combine(backup, mod.Name));
                                break;
                        }
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested) { failures.Add($"{mod.Name} · {ex.Message}"); }
                }
                work.Message.Text = string.Join("\n", failures.Take(4));
            }
            finally { await Refresh(CancellationToken.None); }
        });

        async Task RefreshWithUpdates(CancellationToken ct)
        {
            await Refresh(ct);
            if (all.Count == 0) return;
            var (version, platform, _) = ResourceFiles.Profile(context);
            if (version.Length == 0 || platform.Length == 0)
                throw new InvalidOperationException(T("当前实例未识别到 Mod 加载器。", "No mod loader detected for this instance.", "目前實例未偵測到 Mod 載入器。"));
            var snapshot = all.ToArray();
            await Task.Run(async () =>
            {
                foreach (var mod in snapshot)
                {
                    string filename = ResourceFiles.Resolve(folder, mod.Name);
                    mod.Hash = await ResourceFiles.Sha1(filename, ct);
                    if (context.CurseForgeKey.Length > 0)
                        mod.Fingerprint = ResourceFiles.CurseFingerprint(filename, ct);
                }
            }, ct);
            var errors = new List<string>();
            var updates = new Dictionary<string, ResourceFile>(StringComparer.OrdinalIgnoreCase);
            try { updates = await catalog.Updates(snapshot.Select(x => x.Hash), version, platform, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { errors.Add("Modrinth · " + ex.Message); }
            if (context.CurseForgeKey.Length > 0)
            {
                try
                {
                    foreach (var (hash, candidate) in await catalog.CurseUpdates(snapshot, version, platform, ct))
                    {
                        if (!updates.TryGetValue(hash, out var previous) ||
                            DateTimeOffset.Parse(candidate.Published) > DateTimeOffset.Parse(previous.Published))
                            updates[hash] = candidate;
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested) { errors.Add("CurseForge · " + ex.Message); }
            }
            ct.ThrowIfCancellationRequested();
            foreach (var mod in snapshot) mod.Update = updates.GetValueOrDefault(mod.Hash);
            Render();
            work.Message.Text = T($"发现 {updates.Count} 项更新", $"{updates.Count} updates available", $"找到 {updates.Count} 項更新") +
                (errors.Count == 0 ? "" : "\n" + string.Join("\n", errors));
        }

        void ShowFolder() => context.Open(folder);

        search.TextChanged += (_, _) => Render(true);
        for (int i = 0; i < filters.Length; i++)
        {
            int index = i;
            var tab = Command(filters[i], () => { filter = index; Render(true); }, false, 0);
            tab.Tag = index;
            tab.Classes.Add("pill");
            tab.Margin = new Thickness(2, 0);
            tab.Padding = new Thickness(11, 0);
            tabs.Children.Add(tab);
        }
        void Bulk(string title, ModAction action)
        {
            var button = selection.Add(action, title);
            button.Click += (_, _) => Change(all.Where(x => x.Selected), action);
            bulk.Add(action, button);
        }
        Bulk(T("更新", "Update", "更新"), ModAction.Update);
        Bulk(T("启用", "Enable", "啟用"), ModAction.Enable);
        Bulk(T("禁用", "Disable", "停用"), ModAction.Disable);
        Bulk(T("删除", "Delete", "刪除"), ModAction.Remove);
        selection.Add(ModAction.Cancel, T("取消选择", "Clear selection", "取消選擇")).Click += (_, _) =>
        {
            foreach (var item in all) item.Selected = false;
            Render();
        };
        void Import() => RunOperation(async ct =>
        {
            var files = await context.Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("选择要安装的 Mod", "Choose mods to install", "選取要安裝的 Mod"),
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType(T("Mod 文件", "Mod files", "Mod 檔案")) { Patterns = ["*.jar", "*.litemod", "*.zip"] }]
            });
            if (files.Count == 0) return;
            var errors = new List<string>();
            try
            {
                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    if (file.TryGetLocalPath() is not { } path) { errors.Add(file.Name); continue; }
                    try { await ResourceFiles.ImportMod(path, folder, ct); }
                    catch (Exception ex) when (!ct.IsCancellationRequested) { errors.Add(file.Name + " · " + ex.Message); }
                }
                work.Message.Text = string.Join("\n", errors.Take(4));
            }
            finally { await Refresh(CancellationToken.None); }
        });
        void DownloadNew()
        {
            searchForInstance = search.Text?.Trim() ?? "";
            context.Navigate("browse");
        }
        void SelectAll()
        {
            bool select = visible.Any(item => !item.Selected);
            foreach (var item in visible) item.Selected = select;
            Render();
        }
        string open = T("打开文件夹", "Open folder", "開啟資料夾");
        string import = T("从文件安装", "Install from file", "從檔案安裝");
        string downloadLabel = T("下载新 Mod", "Download mods", "下載新 Mod");
        var toolbox = new WrapPanel { ItemSpacing = 0, LineSpacing = 0 };
        toolbox.Children.Add(ToolButton(open, ShowFolder, true, 110));
        toolbox.Children.Add(ToolButton(import, Import, false, 110));
        toolbox.Children.Add(ToolButton(downloadLabel, DownloadNew, false, 110));
        toolbox.Children.Add(ToolButton(T("全选", "Select all", "全選"), SelectAll, false, 110));
        main.Children.Add(search);
        main.Children.Add(D.Card(toolbox, new Thickness(15, 11, 15, 8)));
        var reload = D.Surface(D.Glyph("M15,6 A7,7 0 1 0 15,11 M15,1 L15,6 10,6", 14, 14), () => work.Run(RefreshWithUpdates));
        reload.Width = reload.Height = 28;
        ToolTip.SetTip(reload, T("刷新并检查更新", "Refresh and check updates", "重新整理並檢查更新"));
        void UpdateCancel() => cancel.IsVisible = work.Activity.IsVisible && operation && !refreshing;
        loadingCard.PointerReleased += (_, e) =>
        {
            if (loader.IsError && !refreshing && !work.Activity.IsVisible &&
                e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left)
                work.Run(Refresh);
        };
        work.Activity.PropertyChanged += (_, e) =>
        {
            if (e.Property != Visual.IsVisibleProperty) return;
            UpdateViewState();
        };
        work.Message.IsVisible = false;
        work.Message.FontSize = 13;
        work.Message.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBlock.TextProperty) return;
            work.Message.IsVisible = !string.IsNullOrWhiteSpace(work.Message.Text);
            UpdateViewState();
        };
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8
        };
        header.Children.Add(tabs);
        Grid.SetColumn(cancel, 1);
        header.Children.Add(cancel);
        Grid.SetColumn(reload, 2);
        reload.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(reload);
        main.Children.Add(Card(Column(header, work.Activity, work.Message, list)));
        var title = Label(T("尚未安装 Mod", "No mods installed", "尚未安裝 Mod"), 19);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(title);
        empty.Children.Add(new Border { Height = 2, Background = Brush.Parse("#D8DDE7") });
        var emptyInfo = Label(T("你可以下载新的 Mod，或者从已经下载好的文件安装 Mod。\n如果你已经安装了 Mod，可能是版本隔离设置有误，请在设置中调整版本隔离选项。",
            "Download a new mod or install a local file.\nIf your mods are missing, version isolation may be misconfigured; adjust it in Settings.",
            "你可以下載新的 Mod，或從已下載的檔案安裝 Mod。\n若已安裝 Mod，可能是版本隔離設定有誤，請在設定中調整版本隔離選項。"), 13);
        emptyInfo.TextAlignment = TextAlignment.Center;
        empty.Children.Add(emptyInfo);
        var emptyActions = new WrapPanel { ItemSpacing = 0, LineSpacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
        emptyActions.Children.Add(ToolButton(T("下载 Mod", "Download mods", "下載 Mod"), DownloadNew, true, 140));
        emptyActions.Children.Add(ToolButton(T("从文件安装 Mod", "Install from file", "從檔案安裝 Mod"), Import, false, 140));
        emptyActions.Children.Add(ToolButton(T("打开 Mod 文件夹", "Open mods folder", "開啟 Mod 資料夾"), ShowFolder, false, 140));
        empty.Children.Add(emptyActions);
        view.AttachedToVisualTree += (_, _) => work.Run(Refresh);
        view.DetachedFromVisualTree += (_, _) => work.Cancel();
        return view;
    }

}
