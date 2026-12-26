using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    private readonly Dictionary<Kind, string> pendingSearches = new();
    private ResourceFiles.ModSnapshot? lastMods;
    private DesktopContext.InstanceLocation lastModTarget;
    private ModScan? preparedMods;

    // Scan while the previous tab exits. If the user reverses direction
    // before attachment, the caller's lease cancels the unclaimed scan.
    internal IDisposable PrepareMods()
    {
        preparedMods?.Dispose();
        var target = context.CaptureInstance();
        preparedMods = new ModScan(target, target == lastModTarget ? lastMods : null);
        return new Preparation(this, preparedMods);
    }

    private sealed class Preparation(ResourcePages owner, ModScan scan) : IDisposable
    {
        public void Dispose()
        {
            if (owner.preparedMods != scan) return;
            owner.preparedMods = null;
            scan.Dispose();
        }
    }

    private sealed class ModScan : IProgress<double>, IDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private long last = Environment.TickCount64 - 100;
        internal readonly DesktopContext.InstanceLocation Target;
        internal readonly Task<ResourceFiles.ModSnapshot> Result;
        internal Action<double>? Progress;

        internal ModScan(DesktopContext.InstanceLocation target, ResourceFiles.ModSnapshot? previous)
        {
            Target = target;
            var ct = stop.Token;
            Result = Task.Run(() =>
            {
                string instance = target.Resolve();
                ct.ThrowIfCancellationRequested();
                string folder = ResourceFiles.DirectoryFor(instance, "mods");
                return ResourceFiles.ScanMods(folder, ct, this, previous);
            }, ct);
        }

        public void Cancel() => stop.Cancel();
        public void Dispose()
        {
            Progress = null;
            if (!Result.IsCompleted) stop.Cancel();
            stop.Dispose();
            if (!Result.IsCompletedSuccessfully && !Result.IsCanceled)
                _ = Result.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }

        public void Report(double value)
        {
            // Coalesce file reports before dispatching to the UI thread.
            long now = Environment.TickCount64;
            if (value < 1 && now - last < 100) return;
            last = now;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Progress?.Invoke(value));
        }
    }

    internal string FileFailure(string name, Exception error)
    {
        string reason = error switch
        {
            UnauthorizedAccessException or IOException { HResult: unchecked((int)0x80070005) } =>
                T("访问被拒绝。请检查文件及所在文件夹的写入权限。",
                  "Access denied. Check write permissions on the file and its folder.",
                  "存取遭拒。請檢查檔案及所在資料夾的寫入權限。"),
            IOException when OperatingSystem.IsWindows() && (error.HResult & 0xffff) is 32 or 33 =>
                T("文件正在使用中，请关闭占用它的程序后重试。",
                  "File in use. Close the application using it and try again.",
                  "檔案使用中，請關閉佔用它的程式後再試。"),
            FileNotFoundException or DirectoryNotFoundException =>
                T("找不到文件或文件夹，请刷新列表。", "File or folder missing. Refresh the list.",
                  "找不到檔案或資料夾，請重新整理清單。"),
            _ => error.Message
        };
        return name + " · " + reason;
    }

    private void ToggleMod(string folder, LocalMod mod, bool enabled)
    {
        var target = enabled ? mod.ActiveName : mod.ActiveName + ".disabled";
        var source = ResourceFiles.Resolve(folder, mod.Name);
        var destination = ResourceFiles.Resolve(folder, target);
        if (File.Exists(destination) || (!enabled && File.Exists(ResourceFiles.Resolve(folder, mod.ActiveName + ".old"))))
            throw new IOException(T("同时存在启用和禁用的文件，请先检查文件冲突。",
                "Both enabled and disabled files exist. Check the conflicting files first.",
                "同時存在啟用和停用的檔案，請先檢查檔案衝突。"));
        File.Move(source, destination);
    }

    public Control Manage()
    {
        var work = new Work(context);
        var accent = Application.Current?.Resources["JimmBlue"] as IBrush ?? Brush.Parse("#2B4BAD");
        string[] filters = [T("全部", "All", "全部"), T("启用", "Enabled", "啟用"),
            T("禁用", "Disabled", "停用"), T("可更新", "Updates", "可更新")];
        var tabs = new StackPanel
        {
            Name = "PanFilter", Orientation = Orientation.Horizontal, Height = 28,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        int filter = 0;
        var search = new TextBox
        {
            PlaceholderText = T("搜索 Mod 名称 / 描述 / 标签", "Search mods, descriptions and tags", "搜尋 Mod 名稱 / 描述 / 標籤"),
            Name = "SearchBox", Height = 40, MaxLength = 50, FontSize = 13.5,
            Background = Brushes.Transparent, BorderThickness = default, Padding = new(32, 0, 40, 0),
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var glass = new PathIcon
        {
            Data = Geometry.Parse(ModGlyphs.Search), Width = 14, Height = 14, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Margin = new(14, 0, 0, 0)
        };
        var clear = D.Surface(new PathIcon { Data = Geometry.Parse(ModGlyphs.Clear), Width = 12, Height = 12 },
            () => { search.Clear(); search.Focus(); });
        clear.Name = "BtnClear";
        clear.IsHitTestVisible = clear.IsTabStop = false;
        clear.Opacity = 0;
        clear.Width = clear.Height = 24;
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.HorizontalContentAlignment = HorizontalAlignment.Center;
        clear.Margin = new(0, 0, 10, 0);
        clear.CornerRadius = new(12);
        if (context.Settings.Animations) clear.Transitions = [new DoubleTransition
            { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(90) }];
        // PCL-CE VirtualizedRows.Configure: keep the page's single scroll
        // viewer and materialize only the viewport inside the existing card.
        var list = new ItemsControl
        {
            Name = "PanList",
            ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel())
        };
        var rows = new Dictionary<LocalMod, LocalModRow>();
        var main = D.Sheet();
        main.Margin = new Thickness(25, 25, 25, 25);
        var scroll = new ScrollViewer { Content = main };
        var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var emptyCard = D.Card(empty, new Thickness(20,17));
        emptyCard.Name = "PanEmpty";
        emptyCard.Margin = new Thickness(40);
        emptyCard.HorizontalAlignment = HorizontalAlignment.Center;
        emptyCard.VerticalAlignment = VerticalAlignment.Center;
        emptyCard.IsVisible = false;
        var loader = new MyLoading
        {
            Text = T("正在加载 Mod 列表", "Loading mods", "正在載入 Mod 清單"),
            ShowProgress = true,
            Running = false
        };
        var loadingCard = loader.CreateCard();
        var selection = new ModSelection();
        var view = new Grid { Children = { scroll, emptyCard, loadingCard, selection.Card } };
        scroll.IsVisible = false;
        loadingCard.IsVisible = true;
        List<LocalMod> all = [];
        List<LocalMod> visible = [];
        string folder = "";
        string instance = "";
        ModScan? activeScan = null;
        var bulk = new Dictionary<ModAction, Button>();
        var cancel = Command(T("取消", "Cancel", "取消"), work.Cancel, false, 0);
        cancel.Height = 28;
        cancel.MinHeight = 0;
        cancel.Margin = default;
        cancel.IsVisible = false;
        bool refreshing = true, loadFailed = false, operation = false;
        int refreshVersion = 0;
        int first = -1, last = -1;
        bool dragged = false, toSelected = false;
        list.ItemTemplate = new FuncDataTemplate<LocalMod>((item, _) => item is null ? null : CreateRow(item));

        void SelectItem(LocalMod item, bool selected)
        {
            if (rows.TryGetValue(item, out var row)) row.SetSelected(selected);
            else item.Selected = selected;
        }

        LocalModRow CreateRow(LocalMod item)
        {
            var row = new LocalModRow(item, T, () =>
            {
                if (dragged || work.Activity.IsVisible) return;
                SelectItem(item, !item.Selected);
                SelectionChanged();
            }, () => Info(item), () =>
            {
                try { context.RevealFile(ResourceFiles.Resolve(folder, item.Name)); }
                catch (Exception ex) { context.Status(FileFailure(item.Name, ex), HintKind.Red); }
            }, action => Change([item], action), context.Settings.ModNameStyle == 1);
            row.AttachedToVisualTree += (_, _) => rows[item] = row;
            row.DetachedFromVisualTree += (_, _) =>
            {
                if (rows.TryGetValue(item, out var current) && ReferenceEquals(current, row)) rows.Remove(item);
            };
            return row;
        }

        void UpdateViewState()
        {
            bool loading = refreshing || loadFailed;
            loadingCard.IsVisible = loading;
            loader.Running = refreshing;
            loader.IsError = loadFailed;
            bool working = work.Activity.IsVisible;
            bool showEmpty = !loading && all.Count == 0;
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
            // The scan publishes the final visibility once, after binding the
            // rows. Don't briefly mount the loading card for a warm scan.
            if (!refreshing) UpdateViewState();
        }

        async void Info(LocalMod item)
        {
            try
            {
                string path = ResourceFiles.Resolve(folder, item.Name);
                long bytes = new FileInfo(path).Length;
                string size = bytes >= 1048576 ? $"{bytes / 1048576d:0.##} MB"
                    : bytes >= 1024 ? $"{bytes / 1024d:0.##} KB" : $"{bytes} B";
                string text = string.IsNullOrWhiteSpace(item.Description) ? "" : item.Description + "\n\n";
                text += T("文件：", "File: ", "檔案：") + item.Name + $" ({size})";
                if (item.Version.Length > 0) text += "\n" + T("版本：", "Version: ", "版本：") + item.Version;
                if (await context.ConfirmAsync(text, item.Title, T("百科搜索", "Search MCMod", "百科搜尋")))
                    context.Open("https://www.mcmod.cn/s?key=" + Uri.EscapeDataString(item.Title) + "&site=all&filter=0");
            }
            catch (Exception ex) { context.Status(FileFailure(item.Name, ex), HintKind.Red); }
        }

        Button ToolButton(string title, Action action, bool primary, double width)
        {
            var button = Command(title, action, primary, width);
            button.Height = 35;
            button.Padding = new Thickness(13, 0);
            button.Margin = new Thickness(0, 0, width == 140 ? 17 : 15, 0);
            return button;
        }

        void Render(bool reset = false)
        {
            EndSwipe();
            string query = search.Text?.Trim() ?? "";
            if (reset) scroll.Offset = default;
            var matches = query.Length == 0 ? all : all.Where(x => $"{x.Name} {x.ModId} {x.Caption} {x.Description}"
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
            var showing = visible.ToHashSet();
            foreach (var item in all)
                if (!showing.Contains(item)) item.Selected = false;
            // Keep the full scroll extent stable while MyCard animates and the
            // panel measures the first few rows. Swipe positions use this same pitch.
            list.Height = visible.Count * LocalModRow.RowHeight;
            list.ItemsSource = visible;
            list.IsVisible = visible.Count != 0;
            SelectionChanged();
        }

        // PageInstanceMod.EndModSwipe and MyLocalModItem.Button_MouseSwipe.
        // Keep the union of every crossed row, including skipped pointer samples.
        void EndSwipe()
        {
            first = last = -1;
            selection.Card.IsHitTestVisible = selection.Card.IsVisible;
        }
        list.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            dragged = false;
            if (work.Activity.IsVisible || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed ||
                e.Source is not Visual target ||
                target.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault()?.Name != "ModEntry") return;
            int index = (int)Math.Floor(e.GetPosition(list).Y / LocalModRow.RowHeight);
            if ((uint)index >= visible.Count) return;
            first = last = index;
            toSelected = !visible[index].Selected;
            selection.Card.IsHitTestVisible = false;
        }, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (first < 0 || visible.Count == 0) return;
            if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) { EndSwipe(); return; }
            int index = Math.Clamp((int)Math.Floor(e.GetPosition(list).Y / LocalModRow.RowHeight), 0, visible.Count - 1);
            if (first <= index && index <= last) return;
            int start = dragged && index > last ? last + 1 : Math.Min(first, index);
            int end = dragged && index < first ? first - 1 : Math.Max(last, index);
            dragged = true;
            first = Math.Min(first, index);
            last = Math.Max(last, index);
            for (int i = start; i <= end; i++) SelectItem(visible[i], toSelected);
            SelectionChanged();
            selection.Card.IsHitTestVisible = false;
        }, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerReleasedEvent, (_, _) => EndSwipe(), RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => EndSwipe(), RoutingStrategies.Bubble, true);

        Task Refresh(CancellationToken ct) => Scan(ct, false);

        async Task Scan(CancellationToken ct, bool entering)
        {
            if (!view.IsAttachedToVisualTree()) return;
            var target = context.CaptureInstance();
            var prepared = entering ? preparedMods : null;
            if (prepared != null && prepared.Target != target) prepared = null;
            if (prepared != null) preparedMods = null;
            using var scan = prepared ?? new ModScan(target, entering && target == lastModTarget ? lastMods : null);
            using var registration = ct.Register(scan.Cancel);
            activeScan?.Cancel();
            activeScan = scan;
            int version = ++refreshVersion;
            bool waiting = !scan.Result.IsCompleted;
            refreshing = true;
            loadFailed = false;
            loader.IsError = false;
            if (waiting)
            {
                loader.Progress = 0;
                UpdateViewState();
                scan.Progress = value => { if (activeScan == scan) loader.Progress = value; };
            }
            try
            {
                var result = await scan.Result;
                ct.ThrowIfCancellationRequested();
                if (version != refreshVersion) return;
                if (target != context.CaptureInstance()) { await Scan(ct, entering); return; }
                lastModTarget = target;
                lastMods = result;
                folder = result.Folder;
                instance = Path.GetDirectoryName(folder)!;
                if (entering) scroll.Offset = default;
                if (ReferenceEquals(result.Items, all)) return;
                if (entering)
                {
                    filter = 0;
                    if (!string.IsNullOrEmpty(search.Text)) search.Clear();
                }
                all = result.Items;
                Render();
            }
            catch (OperationCanceledException) when (version != refreshVersion) { }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (version != refreshVersion) return;
                loadFailed = true;
                loader.TextError = ex is IOException or UnauthorizedAccessException
                    ? FileFailure("mods", ex) : work.Describe(ex);
            }
            finally
            {
                if (version == refreshVersion)
                {
                    activeScan = null;
                    refreshing = false;
                    loader.Running = false;
                    UpdateViewState();
                    // On a slow disk the parent motion targeted the loading
                    // card. Animate the actual cards when the scan replaces it.
                    if (waiting && entering && !loadFailed && view.Parent is Control { Opacity: > 0, IsHitTestVisible: true })
                        Navigation.PageMotion.Enter(view, false);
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
                            case ModAction.Enable:
                                ToggleMod(folder, mod, action == ModAction.Enable);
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
                    catch (Exception ex) when (!ct.IsCancellationRequested) { failures.Add(FileFailure(mod.Name, ex)); }
                }
            }
            finally
            {
                // Successful moves and failed moves can coexist. Only the
                // directory on disk determines which rows are now disabled.
                await Refresh(CancellationToken.None);
                foreach (string error in failures.Take(4)) context.Status(error, HintKind.Red);
            }
        });

        async Task RefreshWithUpdates(CancellationToken ct)
        {
            await Refresh(ct);
            ct.ThrowIfCancellationRequested();
            if (loadFailed || all.Count == 0) return;
            await context.LoadCatalogKeysAsync();
            ct.ThrowIfCancellationRequested();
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
            context.Status(T($"发现 {updates.Count} 项更新", $"{updates.Count} updates available", $"找到 {updates.Count} 項更新"));
            foreach (var error in errors) context.Status(error, HintKind.Red);
        }

        void ShowFolder()
        {
            try { context.Open(ResourceFiles.DirectoryFor(instance, "mods")); }
            catch (Exception ex) { context.Status(FileFailure("mods", ex), HintKind.Red); }
        }

        search.TextChanged += (_, _) =>
        {
            bool hasText = !string.IsNullOrEmpty(search.Text);
            clear.IsHitTestVisible = clear.IsTabStop = hasText;
            clear.Opacity = hasText ? 1 : 0;
            Render(true);
        };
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
        if (!context.Window.Hidden("mod-update")) Bulk(T("更新", "Update", "更新"), ModAction.Update);
        Bulk(T("启用", "Enable", "啟用"), ModAction.Enable);
        Bulk(T("禁用", "Disable", "停用"), ModAction.Disable);
        Bulk(T("删除", "Delete", "刪除"), ModAction.Remove);
        selection.Add(ModAction.Cancel, T("取消选择", "Clear selection", "取消選擇")).Click += (_, _) =>
        {
            SelectVisible(false);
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
                    catch (Exception ex) when (!ct.IsCancellationRequested) { errors.Add(FileFailure(file.Name, ex)); }
                }
                foreach (var error in errors.Take(4)) context.Status(error, HintKind.Red);
            }
            finally { await Refresh(CancellationToken.None); }
        });
        void DownloadNew()
        {
            pendingSearches[Kind.Mod] = search.Text?.Trim() ?? "";
            context.Navigate("browse");
        }
        void SelectAll()
        {
            bool select = visible.Any(item => !item.Selected);
            SelectVisible(select);
        }
        void SelectVisible(bool selected)
        {
            foreach (var item in visible) SelectItem(item, selected);
            SelectionChanged();
        }
        string open = T("打开文件夹", "Open folder", "開啟資料夾");
        string import = T("从文件安装", "Install from file", "從檔案安裝");
        string downloadLabel = T("下载新 Mod", "Download mods", "下載新 Mod");
        var toolbox = new WrapPanel { ItemSpacing = 0, LineSpacing = 0 };
        toolbox.Children.Add(ToolButton(open, ShowFolder, true, 110));
        toolbox.Children.Add(ToolButton(import, Import, false, 110));
        toolbox.Children.Add(ToolButton(downloadLabel, DownloadNew, false, 110));
        toolbox.Children.Add(ToolButton(T("全选", "Select all", "全選"), SelectAll, false, 110));
        main.Children.Add(D.Card(new Grid { Children = { search, glass, clear } }, default(Thickness)));
        main.Children.Add(D.Card(toolbox, new Thickness(15, 15, 0, 15)));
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
        var header = new Grid { Margin = new(15, 13, 15, 0), Height = 28 };
        header.Children.Add(tabs);
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(cancel);
        var items = new StackPanel { Margin = new(20, 7, 18, 22), Children = { work.Activity, list } };
        var listCard = D.Card(new StackPanel { Children = { header, items } }, default(Thickness));
        listCard.Name = "PanListBack";
        listCard.MinHeight = 55;
        main.Children.Add(listCard);
        var title = Label(T("尚未安装 Mod", "No mods installed", "尚未安裝 Mod"), 19);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Foreground = accent;
        title.Margin = new(0, 0, 0, 9);
        empty.Children.Add(title);
        empty.Children.Add(new Border { Height = 2, Background = accent });
        var emptyInfo = Label(T("你可以下载新的 Mod，或者从已经下载好的文件安装 Mod。\n如果你已经安装了 Mod，可能是版本隔离设置有误，请在设置中调整版本隔离选项。",
            "Download a new mod or install a local file.\nIf your mods are missing, version isolation may be misconfigured; adjust it in Settings.",
            "你可以下載新的 Mod，或從已下載的檔案安裝 Mod。\n若已安裝 Mod，可能是版本隔離設定有誤，請在設定中調整版本隔離選項。"), 13);
        emptyInfo.Margin = new(10, 10, 10, 0);
        empty.Children.Add(emptyInfo);
        var emptyActions = new WrapPanel { ItemSpacing = 0, LineSpacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
        emptyActions.Children.Add(ToolButton(T("下载 Mod", "Download mods", "下載 Mod"), DownloadNew, true, 140));
        emptyActions.Children.Add(ToolButton(T("从文件安装 Mod", "Install from file", "從檔案安裝 Mod"), Import, false, 140));
        emptyActions.Children.Add(ToolButton(T("打开 Mod 文件夹", "Open mods folder", "開啟 Mod 資料夾"), ShowFolder, false, 140));
        emptyActions.Margin = new(15, 20, 0, 5);
        empty.Children.Add(emptyActions);
        void KeyDown(object? sender, KeyEventArgs e)
        {
            if (!view.IsEffectivelyVisible || !view.IsEffectivelyEnabled || work.Activity.IsVisible || refreshing) return;
            if (e.Key == Key.F5 && !context.Window.Hidden("mod-update")) work.Run(RefreshWithUpdates);
            else if (e.Key == Key.A && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 &&
                !(search.IsFocused && !string.IsNullOrEmpty(search.Text))) SelectVisible(true);
            else return;
            e.Handled = true;
        }
        view.AttachedToVisualTree += (_, _) =>
        {
            context.Window.AddHandler(InputElement.KeyDownEvent, KeyDown, RoutingStrategies.Tunnel);
            _ = Scan(CancellationToken.None, true);
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            context.Window.RemoveHandler(InputElement.KeyDownEvent, KeyDown);
            refreshVersion++;
            activeScan?.Cancel();
            activeScan = null;
            work.Cancel();
            EndSwipe();
            foreach (var item in all) item.Selected = false;
            selection.Update(0, "");
        };
        return view;
    }

}
