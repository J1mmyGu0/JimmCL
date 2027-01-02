// Data pack management follows PCL-Community/PCL-CE 4deb50b, PageInstanceSavesDatapack
// (Apache-2.0, see ThirdParty/Community). Reuse JimmCL's animated local resource rows.
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;
using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop
{
    public sealed partial class MainWindow
    {
        Func<string[], Task>? importDataPackDrop;

        internal Control SaveDataPacks(string worldFolder, Action<Func<Task>>? registerRefresh = null)
        {
            var selection = ctx.CaptureInstance();
            var store = new SaveDataPackStore(selection.Resolve(), worldFolder);
            var library = new DataPackLibrary(ctx.Data);
            string world = Path.GetFileName(worldFolder);
            var search = Field("", T("搜索数据包名称 / 描述", "Search data packs and descriptions", "搜尋資料包名稱 / 描述"));
            search.Name = "DataPackSearch";
            var sort = new ComboBox
            {
                Name = "DataPackSort", MinWidth = 125, Margin = new Thickness(10, 0, 0, 0),
                ItemsSource = new[] { T("按名称排序", "By name", "依名稱排序"), T("按文件名排序", "By filename", "依檔名排序"),
                    T("按创建时间", "Newest first", "依建立時間"), T("按文件大小", "Largest first", "依檔案大小") }, SelectedIndex = 0
            };
            var tools = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
            var tabs = new WrapPanel { ItemSpacing = 2, LineSpacing = 5 };
            var empty = Text("");
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0, 14, 0, 12);
            var list = new ItemsControl
            {
                Name = "DataPackList", ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel())
            };
            var bulk = new ModSelection();
            var sheet = D.Sheet();
            sheet.Margin = new Thickness(25);
            var scroll = new ScrollViewer { Content = sheet };
            var page = new Grid { Name = "SaveDataPacks", Children = { scroll, bulk.Card } };
            var activity = new ProgressBar { Height = 3, IsIndeterminate = true, IsVisible = false };
            sheet.Children.Add(D.Card(Column(D.Line("*,Auto", search, sort), tools), new Thickness(15)));
            sheet.Children.Add(D.Card(Column(tabs, activity, list, empty), new Thickness(15)));
            List<LocalMod> entries = [], visible = [];
            int filter = 0;
            bool dragged = false;
            var rows = new Dictionary<LocalMod, LocalModRow>();
            var actions = new Dictionary<ModAction,Button>();
            Button favorite = null!, share = null!;
            favorite = ActionButton("", () =>
            {
                var selected = visible.Where(x => x.Selected && !x.PackError).ToArray();
                if (Active() && selected.Length > 0)
                {
                    foreach (var item in selected) store.Check(item);
                    library.Favorites(store.Folder, selected, !selected.All(x => x.PackFavorite));
                    Render();
                }
                return Task.CompletedTask;
            });
            share = ActionButton(T("复制链接", "Copy links", "複製連結"), async () =>
            {
                if (!Active() || Clipboard == null) return;
                string links = DataPackLibrary.Links(visible.Where(x => x.Selected && !x.PackError));
                if (links.Length == 0) return;
                await Clipboard.SetTextAsync(links);
                Report(T("已复制可识别的数据包项目链接", "Available data pack links copied", "已複製可辨識的資料包專案連結"), HintKind.Green);
            });
            favorite.Name = "DataPackFavorite";
            share.Name = "DataPackShare";
            favorite.IsVisible = share.IsVisible = false;
            CancellationTokenSource? loading = null;
            bool Active() => !disposed && page.IsAttachedToVisualTree() && selection == ctx.CaptureInstance();
            string invalid = T("数据包损坏或缺少 pack.mcmeta、data 目录", "Invalid data pack or missing pack.mcmeta or data folder",
                "資料包損壞或缺少 pack.mcmeta、data 資料夾");
            string Error(Exception ex) => ex switch
            {
                InvalidDataException or JsonException => invalid,
                IOException or UnauthorizedAccessException => T("请退出游戏，检查文件占用或同名冲突后重试。",
                    "Close Minecraft and check for locked or duplicate files.", "請離開遊戲，檢查檔案占用或同名衝突後再試。"),
                _ => ex.Message
            };
            bool Ready()
            {
                if (!Active() || loading != null) return false;
                if (!IsGameOrDownloadBusy) return true;
                Report(T("请先退出游戏并等待当前任务完成。", "Close Minecraft and wait for the current task.",
                    "請先離開遊戲並等候目前工作完成。"), HintKind.Red);
                return false;
            }

            bool Eligible(LocalMod item, ModAction action) => action switch
            {
                ModAction.Enable => !item.Enabled && !item.PackError,
                ModAction.Disable => item.Enabled && !item.PackError,
                ModAction.Update => item.Update != null,
                _ => true
            };
            void Select(LocalMod item, bool value)
            {
                if (rows.TryGetValue(item, out var row)) row.SetSelected(value);
                else item.Selected = value;
            }
            void SelectionChanged()
            {
                int n = visible.Count(x => x.Selected);
                var valid = visible.Where(x => x.Selected && !x.PackError).ToArray();
                favorite.IsVisible = share.IsVisible = n > 0;
                favorite.IsEnabled = valid.Length > 0;
                favorite.Content = valid.Length > 0 && valid.All(x => x.PackFavorite)
                    ? T("取消收藏", "Unfavorite", "取消收藏") : T("收藏", "Favorite", "收藏");
                share.IsEnabled = valid.Any(x => x.PackUrl != null);
                ToolTip.SetTip(share, T("仅复制已识别的项目链接", "Only known project links are copied", "僅複製已辨識的專案連結"));
                foreach (var (action, button) in actions)
                    button.IsEnabled = visible.Any(x => x.Selected && Eligible(x, action));
                sheet.Margin = new Thickness(25, 25, 25, n > 0 ? 105 : 25);
                bulk.Update(n, T($"已选择 {n} 个数据包", $"{n} data packs selected", $"已選取 {n} 個資料包"));
            }
            void SelectAll(bool select)
            {
                foreach (var item in visible) Select(item, select);
                SelectionChanged();
            }
            void Render()
            {
                var term = search.Text?.Trim() ?? "";
                var matches = entries.Where(x => (x.Name + " " + x.Description).Contains(term, IgnoreCase)).ToList();
                bool Match(LocalMod x, int index) => index switch
                {
                    1 => !x.PackError && x.Enabled, 2 => !x.PackError && !x.Enabled,
                    3 => x.Update != null, 4 => x.PackError, 5 => x.PackFavorite, _ => true
                };
                foreach (var tab in tabs.Children.OfType<Button>().Where(b => b.Tag != null))
                {
                    var (index, title) = ((int, string))tab.Tag!;
                    int count = matches.Count(x => Match(x, index));
                    tab.Content = $"{title} ({count})";
                    tab.IsVisible = index == 0 || index == filter || count > 0;
                    tab.Classes.Set("current", index == filter);
                }
                var filtered = matches.Where(x => Match(x, filter));
                visible = (sort.SelectedIndex switch
                {
                    1 => filtered.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase),
                    2 => filtered.OrderByDescending(x => x.PackCreated),
                    3 => filtered.OrderByDescending(x => x.PackSize),
                    _ => filtered.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase)
                }).ThenBy(x => x.Name).ToList();
                var showing = visible.ToHashSet();
                foreach (var item in entries)
                    if (!showing.Contains(item)) item.Selected = false;
                list.Height = visible.Count * LocalModRow.RowHeight;
                list.ItemsSource = visible;
                empty.Text = entries.Count == 0 ? T("尚未安装数据包，可从本地安装或下载新数据包。",
                    "No data packs installed. Install a ZIP or download a data pack.", "尚未安裝資料包，可從本機安裝或下載新資料包。")
                    : T("没有符合条件的数据包", "No matching data packs", "沒有符合條件的資料包");
                empty.IsVisible = visible.Count == 0;
                SelectionChanged();
            }
            async Task Refresh(bool updates = false)
            {
                if (!Active()) return;
                loading?.Cancel();
                using var source = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                loading = source;
                var ct = source.Token;
                activity.IsVisible = true;
                try
                {
                    var next = await Task.Run(() =>
                    {
                        var items = store.Scan(invalid, ct);
                        try { library.Attach(store.Folder, items); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                        { /* A damaged local index must not hide the world's files. */ }
                        return items;
                    }, ct);
                    if (source != loading || !Active()) return;
                    entries = next;
                    Render();
                    if (updates)
                    {
                        var files = next.Where(x => !x.PackError).ToArray();
                        var game = Profile(ctx).Game;
                        var found = await Task.Run(async () =>
                        {
                            foreach (var item in files) item.Hash = await Sha1(store.Check(item), ct);
                            return await new Catalog(ctx).Updates(files.Select(x => x.Hash), game, "datapack", ct);
                        }, ct);
                        if (source != loading || !Active()) return;
                        foreach (var item in files)
                            if (found.TryGetValue(item.Hash, out var update) && update.Name.EndsWith(".zip", IgnoreCase))
                                item.Update = update;
                        Render();
                        int count = files.Count(x => x.Update != null);
                        Report(T($"发现 {count} 项更新", $"{count} updates available", $"找到 {count} 項更新"));
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex) { if (Active() && source == loading) Report(Error(ex), HintKind.Red); }
                finally { if (loading == source) { loading = null; activity.IsVisible = false; } }
            }

            async Task Mutate(IEnumerable<string> files, Func<string,CancellationToken,Task> change)
            {
                if (!Ready()) return;
                await Run(async ct =>
                {
                    int count = 0;
                    string? error = null;
                    foreach (var name in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (selection != ctx.CaptureInstance()) break;
                        try { await Task.Run(() => change(name, ct), ct); count++; }
                        catch (Exception ex) when (!ct.IsCancellationRequested) { error ??= name + " · " + Error(ex); }
                    }
                    Report(error ?? T($"已处理 {count} 个数据包", $"Processed {count} data packs", $"已處理 {count} 個資料包"),
                        error == null ? HintKind.Green : HintKind.Red);
                });
                if (Active()) await Refresh();
            }
            async Task Change(LocalMod[] selected, ModAction action)
            {
                if (!Ready()) return;
                var items = selected.Where(x => Eligible(x, action)).ToDictionary(x => x.Name);
                if (items.Count == 0) { Report(invalid, HintKind.Red); return; }
                if (action is ModAction.Update or ModAction.Remove)
                {
                    string question = action == ModAction.Update
                        ? T("更新可能导致存档不兼容。请先备份存档。旧版将移至 .jimmcl-backups。",
                            "Updates may break the world. Back it up first. Old files move to .jimmcl-backups.",
                            "更新可能導致存檔不相容。請先備份存檔。舊版將移至 .jimmcl-backups。")
                        : T("将所选数据包移至 .jimmcl-backups 备份目录？", "Move these data packs to .jimmcl-backups?",
                            "將所選資料包移至 .jimmcl-backups 備份目錄？");
                    if (!await ctx.WarnAsync(question + "\n\n" + string.Join("\n", items.Keys.Take(6)), world)) return;
                }
                await Mutate(items.Keys, (name, ct) =>
                {
                    var item = items[name];
                    if (action == ModAction.Update) return store.Download(ctx.Http, item.Update!, item, ct);
                    store.Change(item, action);
                    return Task.CompletedTask;
                });
            }

            async Task Import(string[] paths)
            {
                if (!Ready() || paths.Length == 0 || !await AcceptTerms(true)) return;
                var files = paths.Where(f => File.Exists(f) && !f.Contains("$RECYCLE.BIN", IgnoreCase) &&
                    (f.EndsWith(".zip", IgnoreCase) || f.EndsWith(".zip.disabled", IgnoreCase))).Distinct().ToArray();
                if (files.Length == 0) { Report(invalid, HintKind.Red); return; }
                if (!await ctx.ConfirmAsync(T($"将 {files.Length} 个数据包安装至「{world}」？",
                    $"Install {files.Length} data packs in “{world}”?", $"將 {files.Length} 個資料包安裝至「{world}」？"))) return;
                var accepted = new Dictionary<string,LocalMod?>();
                foreach (var path in files)
                {
                    var previous = entries.FirstOrDefault(x => x.Name == Path.GetFileName(path));
                    if (previous != null && (previous.ArchivePath == path ||
                        !await ctx.WarnAsync(T("将旧文件备份后替换？", "Back up and replace the existing file?", "備份後取代現有檔案？")
                            + "\n" + previous.Name, world))) continue;
                    accepted[path] = previous;
                }
                await Mutate(accepted.Keys, (path, ct) => store.Import(path, accepted[path], ct));
            }
            async Task Export()
            {
                var txt = new RadioButton { GroupName = "DataPackExport", Content = T("TXT 文件名", "TXT file names", "TXT 檔名"), IsChecked = true };
                var csv = new RadioButton { GroupName = "DataPackExport", Content = T("CSV 详细信息", "CSV details", "CSV 詳細資訊") };
                var title = T("导出数据包信息", "Export data pack info", "匯出資料包資訊");
                if (!await PromptAsync("", title, T("保存", "Save", "儲存"), [], content: Column(txt,csv))) return;
                string ext = csv.IsChecked == true ? "csv" : "txt";
                var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = title, SuggestedFileName = $"datapacks.{ext}", DefaultExtension = ext,
                    FileTypeChoices = [new FilePickerFileType(ext.ToUpperInvariant()) { Patterns = ["*." + ext] }]
                });
                if (target?.TryGetLocalPath() is not { } output || !Active()) return;
                if (!Path.GetExtension(output).Equals("." + ext, IgnoreCase)) throw new InvalidDataException(ext);
                await File.WriteAllTextAsync(output, SaveDataPackStore.Export(entries, csv.IsChecked == true), Encoding.UTF8);
                Report(title + " · " + Path.GetFileName(output), HintKind.Green);
            }
            void Tool(string name, string title, Func<Task> action, bool primary = false)
            {
                var button = ActionButton(title, action, primary);
                button.Name = "DataPack" + name;
                button.MinHeight = 30;
                tools.Children.Add(button);
            }
            Tool("Open", T("打开文件夹", "Open folder", "開啟資料夾"), () =>
            {
                if (Active()) ctx.Open(store.OpenFolder());
                return Task.CompletedTask;
            }, true);
            Tool("Install", T("从文件安装", "Install from file", "從檔案安裝"), async () =>
            {
                if (!Ready()) return;
                var picker = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = T("选择数据包", "Choose data packs", "選擇資料包"), AllowMultiple = true,
                    FileTypeFilter = [new FilePickerFileType("ZIP") { Patterns = ["*.zip", "*.zip.disabled"] }]
                });
                await Import(picker.Select(x => x.TryGetLocalPath()).OfType<string>().ToArray());
            });
            if (!Hidden("datapack") && !Hidden("install"))
                Tool("Browse", T("下载新数据包", "Download packs", "下載新資料包"), async () =>
                {
                    if (!Active() || !await AcceptTerms(true)) return;
                    await ctx.LoadCatalogKeysAsync();
                    if (!Active()) return;
                    var scoped = new ResourcePages(ctx) { DataPackTarget = (selection, store) };
                    scoped.SearchOnNextOpen("datapack", search.Text?.Trim() ?? "");
                    ShowDetail(T("下载数据包", "Download data packs", "下載資料包") + " · " + world, scoped.DataPacks());
                });
            Tool("Select", T("全选", "Select all", "全選"), () =>
            {
                SelectAll(visible.Any(x => !x.Selected));
                return Task.CompletedTask;
            });
            Tool("Export", T("导出信息", "Export info", "匯出資訊"), Export);
            if (!Hidden("mod-update")) Tool("Updates", T("检查更新", "Check updates", "檢查更新"), () => Refresh(true));
            Tool("Refresh", T("刷新", "Refresh", "重新整理"), () => Refresh());
            registerRefresh?.Invoke(() => Refresh());
            string[] filters = [T("全部", "All", "全部"), T("启用", "Enabled", "啟用"), T("禁用", "Disabled", "停用"),
                T("可更新", "Updates", "可更新"), T("错误", "Errors", "錯誤"), T("已收藏", "Favorites", "已收藏")];
            for (int i = 0; i < filters.Length; i++)
            {
                int index = i;
                var tab = Click(filters[i], () => { filter = index; Render(); });
                tab.Tag = (index, filters[i]);
                tab.Classes.Add("pill");
                tab.Padding = new Thickness(11, 0);
                tabs.Children.Add(tab);
            }
            tabs.Children.Add(favorite);
            tabs.Children.Add(share);
            void Bulk(ModAction action, string title)
            {
                var button = bulk.Add(action, title);
                actions[action] = button;
                button.Click += async (_, _) => await Change(visible.Where(x => x.Selected).ToArray(), action);
            }
            if (!Hidden("mod-update")) Bulk(ModAction.Update, T("更新", "Update", "更新"));
            Bulk(ModAction.Enable, T("启用", "Enable", "啟用"));
            Bulk(ModAction.Disable, T("禁用", "Disable", "停用"));
            Bulk(ModAction.Remove, T("删除", "Delete", "刪除"));
            bulk.Add(ModAction.Cancel, T("取消选择", "Clear", "取消選擇")).Click += (_, _) => SelectAll(false);

            async Task Details(LocalMod item)
            {
                var info = new List<string> { $"{item.Name} ({item.PackSize:N0} B)" };
                if (!string.IsNullOrWhiteSpace(item.PackAuthor)) info.Add(T("作者", "Author", "作者") + " · " + item.PackAuthor);
                if (!string.IsNullOrWhiteSpace(item.PackProject)) info.Add(T("数据包 ID", "Data pack ID", "資料包 ID") + " · " + item.PackProject);
                if (!string.IsNullOrWhiteSpace(item.PackRelease)) info.Add(T("版本", "Version", "版本") + " · " + item.PackRelease);
                if (item.Version.Length > 0) info.Add("pack_format · " + item.Version);
                if (item.Description.Length > 0) info.Add("\n" + item.Description);
                (string, string)[] links = DataPackLibrary.ProjectUrl(item.PackUrl) is { } url
                    ? [(T("打开项目主页", "Open project page", "開啟專案首頁") + " · " + new Uri(url).Host, url)] : [];
                await PromptAsync(string.Join("\n", info), item.PackError ?
                    T("数据包读取失败", "Cannot read data pack", "資料包讀取失敗") : item.Title,
                    T("确定", "OK", "確定"), links, singleButton: true);
            }
            list.ItemTemplate = new FuncDataTemplate<LocalMod>((item, scope) =>
            {
                if (item == null) return null;
                var row = new LocalModRow(item, T, () =>
                {
                    if (dragged) return;
                    Select(item, !item.Selected);
                    SelectionChanged();
                }, () => _ = Details(item), () =>
                {
                    try { ctx.RevealFile(store.Check(item)); }
                    catch (Exception ex) { Report(Error(ex), HintKind.Red); }
                }, action => _ = Change([item], action));
                row.AttachedToVisualTree += (_, _) => rows[item] = row;
                row.DetachedFromVisualTree += (_, _) => { if (rows.GetValueOrDefault(item) == row) rows.Remove(item); };
                return row;
            });
            int start = -1;
            bool select = false;
            list.AddHandler(InputElement.PointerPressedEvent, (_,e) =>
            {
                start = -1;
                dragged = false;
                if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed || e.Source is not Visual target ||
                    target.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault()?.Name != "ModEntry") return;
                int index = (int)(e.GetPosition(list).Y / LocalModRow.RowHeight);
                if ((uint)index >= visible.Count) return;
                start = index;
                select = !visible[index].Selected;
            }, RoutingStrategies.Tunnel);
            list.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
            {
                if (start < 0 || start >= visible.Count || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) return;
                int index = Math.Clamp((int)(e.GetPosition(list).Y / LocalModRow.RowHeight), 0, visible.Count - 1);
                if (start == index) return;
                dragged = true;
                for (int i = Math.Min(start, index); i <= Math.Max(start, index); i++) Select(visible[i], select);
                start = index;
                SelectionChanged();
            }, RoutingStrategies.Tunnel);
            list.AddHandler(InputElement.PointerReleasedEvent, (_, _) => start = -1, RoutingStrategies.Tunnel);
            list.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => start = -1, RoutingStrategies.Bubble, true);
            search.TextChanged += (_, _) => Render();
            sort.SelectionChanged += (_, _) => Render();
            void Key(object? sender, KeyEventArgs e)
            {
                if (!Active() || !page.IsEffectivelyVisible || OverlayHost.Children.Count != 1) return;
                if (e.Key == Avalonia.Input.Key.F5) _ = Refresh(!Hidden("mod-update"));
                else if (e.Key == Avalonia.Input.Key.A && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && !search.IsFocused)
                    SelectAll(true);
                else return;
                e.Handled = true;
            }
            page.AttachedToVisualTree += (_, _) =>
            {
                importDataPackDrop = Import;
                AddHandler(InputElement.KeyDownEvent, Key, RoutingStrategies.Tunnel);
                _ = Refresh();
            };
            page.DetachedFromVisualTree += (_, _) =>
            {
                if (importDataPackDrop == Import) importDataPackDrop = null;
                RemoveHandler(InputElement.KeyDownEvent, Key);
                loading?.Cancel();
                loading = null;
            };
            return page;
        }
    }
}

namespace JimmCL.Desktop.ResourcesUi
{
    internal sealed partial class LocalMod
    {
        internal bool PackError { get; set; }
        internal bool PackFavorite { get; set; }
        internal string? PackUrl { get; set; }
        internal string? PackAuthor { get; set; }
        internal string? PackRelease { get; set; }
        internal string? PackProject { get; set; }
        internal long PackSize { get; init; }
        internal DateTime PackCreated { get; init; }
        internal DateTime PackModified { get; init; }

        internal void ReadDataPack(string path)
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.Entries.Count > 100_000 || zip.GetEntry("pack.mcmeta") is not { Length: > 0 } entry ||
                !zip.Entries.Any(f => f.FullName.StartsWith("data/", StringComparison.Ordinal) && f.Name.Length > 0))
                throw new InvalidDataException();
            if (JsonNode.Parse(ReadText(entry)) is not JsonObject root || root["pack"] is not JsonObject pack)
                throw new InvalidDataException();
            static string DescriptionText(JsonNode? node) => node switch
            {
                JsonArray list => string.Concat(list.Select(DescriptionText)),
                JsonObject obj => (obj["text"] ?? obj["translate"])?.ToString() + DescriptionText(obj["extra"]),
                _ => node?.ToString() ?? ""
            };
            Description = System.Text.RegularExpressions.Regex.Replace(DescriptionText(pack["description"]), "§.", "")
                .ReplaceLineEndings(" ").Trim();
            if (Description.Length > 2048) Description = Description[..2048];
            Version = (pack["pack_format"] ?? pack["min_format"])?.ToString() ?? "";
            if (Version.Length > 32) Version = "";
            string? Field(string key) => (pack[key] ?? root[key]) is JsonValue node &&
                node.TryGetValue<string>(out var actual) && actual.Length <= 256 ? actual : null;
            PackUrl = DataPackLibrary.ProjectUrl(Field("homepage") ?? Field("url"));
            PackAuthor = Field("author");
            PackRelease = Field("version");
            PackProject = Field("id");
            if (zip.GetEntry("pack.png") != null) IconEntries = ["pack.png"];
        }
    }

    internal sealed class SaveDataPackStore(string instance, string world)
    {
        readonly InstanceSaveStore saves = new(instance);
        internal string World => saves.Check(world);
        internal string Folder => Resolve(World, "datapacks");
        internal string OpenFolder() => DirectoryFor(World, "datapacks");
        static string Active(string name)
        {
            Leaf(name);
            if (name.EndsWith(".zip.disabled", IgnoreCase)) name = name[..^9];
            if (!name.EndsWith(".zip", IgnoreCase) || name.Length <= 4) throw new InvalidDataException();
            return name;
        }

        internal List<LocalMod> Scan(string error, CancellationToken ct)
        {
            var result = new List<LocalMod>();
            var root = new DirectoryInfo(Folder);
            if (!root.Exists) return result;
            foreach (var file in root.EnumerateFiles())
            {
                ct.ThrowIfCancellationRequested();
                if ((!file.Name.EndsWith(".zip", IgnoreCase) && !file.Name.EndsWith(".zip.disabled", IgnoreCase)) ||
                    (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                LocalMod item;
                try
                {
                    item = new LocalMod(file.Name, Active(file.Name))
                    {
                        ArchivePath = file.FullName, PackSize = file.Length, PackCreated = file.CreationTimeUtc,
                        PackModified = file.LastWriteTimeUtc
                    };
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException) { continue; }
                try { item.ReadDataPack(file.FullName); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or
                    UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException)
                {
                    item.PackError = true;
                    item.Description = error;
                }
                result.Add(item);
            }
            return result;
        }

        internal string Check(LocalMod item)
        {
            var file = new FileInfo(Resolve(Folder, Leaf(item.Name)));
            if (file.FullName != item.ArchivePath || !file.Exists || file.Length != item.PackSize ||
                file.LastWriteTimeUtc != item.PackModified) throw new IOException();
            return file.FullName;
        }

        static string Backup(string path)
        {
            var backup = DirectoryFor(Path.GetDirectoryName(path)!, ".jimmcl-backups/" + Guid.NewGuid().ToString("N"));
            var target = Resolve(backup, Path.GetFileName(path));
            File.Move(path, target);
            return target;
        }

        internal void Change(LocalMod item, ModAction action)
        {
            using var session = InstanceSaveStore.Lock(World);
            string source = Check(item);
            if (action == ModAction.Remove) { Backup(source); return; }
            if (item.PackError || action is not (ModAction.Disable or ModAction.Enable)) throw new InvalidDataException();
            if (item.Enabled == (action == ModAction.Enable)) return;
            File.Move(source, Resolve(Folder, item.Enabled ? item.Name + ".disabled" : item.ActiveName));
        }

        // Stage on the destination volume. Never unpack a ZIP or move the original
        // until the new file is complete, validated and the world is still idle.
        internal async Task Import(string source, LocalMod? replace, CancellationToken ct)
        {
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new IOException();
            if (source.EndsWith(".zip", IgnoreCase))
            {
                var archive = DroppedFiles.Inspect(source, ct);
                if (archive.Kind is not (DroppedFileKind.DataPack or DroppedFileKind.MixedPack))
                    throw new InvalidDataException();
                await Import(archive, replace, ct).ConfigureAwait(false);
                return;
            }
            await Put(Path.GetFileName(source), replace, async temp =>
            {
                await using var input = File.OpenRead(source);
                await using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await input.CopyToAsync(output, ct).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
        }

        internal Task Import(DroppedFile archive, LocalMod? replace, CancellationToken ct) =>
            Put(Path.GetFileName(archive.Path) + (replace is { Enabled: false } ? ".disabled" : ""),
                replace, temp => DroppedFiles.StagePackAsync(archive, temp, ct), ct);

        internal Task Download(HttpClient http, ResourceFile file, LocalMod? replace, CancellationToken ct)
        {
            if (!file.Name.EndsWith(".zip", IgnoreCase)) throw new InvalidDataException();
            var name = file.Name + (replace is { Enabled: false } ? ".disabled" : "");
            return Put(name, replace, temp => Fetch(http, file, temp, ct), ct);
        }

        async Task Put(string name, LocalMod? replace, Func<string,Task> stage, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string active = Active(name);
            string root = World;
            string temp = TempIn(root);
            try
            {
                await stage(temp).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                new LocalMod(name, active).ReadDataPack(temp);
                using var session = InstanceSaveStore.Lock(World);
                string original = replace == null ? "" : Check(replace);
                if (replace is { Hash.Length: > 0 } && await Sha1(original, ct).ConfigureAwait(false) != replace.Hash)
                    throw new IOException();
                string folder = OpenFolder();
                foreach (string variant in new[] { active, active + ".disabled" })
                {
                    var file = Resolve(folder, variant);
                    if (file != original && (File.Exists(file) || Directory.Exists(file))) throw new IOException();
                }
                ct.ThrowIfCancellationRequested();
                var target = Resolve(folder, name);
                var backup = replace == null ? null : Backup(original);
                try { File.Move(temp, target); }
                catch
                {
                    if (backup != null && !File.Exists(original)) File.Move(backup, original);
                    throw;
                }
            }
            finally { File.Delete(temp); }
        }

        internal static string Export(IEnumerable<LocalMod> items, bool csv)
        {
            static string Cell(string value)
            {
                if (value.TrimStart().FirstOrDefault() is '=' or '-' or '+' or '@') value = "'" + value;
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            }
            var output = new StringBuilder();
            if (csv) output.AppendLine("FileName,Enabled,Folder,Size,Version,Description");
            foreach (var item in items.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                output.AppendLine(csv ? $"{Cell(item.Name)},{item.Enabled},False,{item.PackSize},{Cell(item.Version)},{Cell(item.Description)}" : item.Name);
            return output.ToString();
        }
    }

    public sealed partial class ResourcePages
    {
        // Only the dedicated browse page opened from a save has a target.
        // The cached Downloads page and subsequent instance selections never inherit it.
        internal (DesktopContext.InstanceLocation Selection, SaveDataPackStore Store)? DataPackTarget { get; init; }

        private async Task InstallInSave(Project project, ResourceFile file, CancellationToken ct)
        {
            if (DataPackTarget is not { } target) return;
            var owner = context.Window;
            void CheckCurrent()
            {
                ct.ThrowIfCancellationRequested();
                if (owner.IsGameOrDownloadBusy || context.CaptureInstance() != target.Selection)
                    throw new InvalidOperationException(T("请结束游戏及当前任务，再重新打开存档。",
                        "Finish the game and current task, then reopen the save.", "請結束遊戲及目前工作，再重新開啟存檔。"));
            }
            CheckCurrent();
            string name = Path.GetFileName(target.Store.World);
            string path = Resolve(target.Store.Folder, Leaf(file.Name));
            if (!await context.ConfirmAsync(path, T($"安装数据包至「{name}」", $"Install data pack in “{name}”", $"安裝資料包至「{name}」"),
                T("安装", "Install", "安裝"))) return;
            CheckCurrent();
            await owner.Run(async job =>
            {
                try { await Task.Run(() => target.Store.Download(context.Http, file, null, job), job); }
                catch (InvalidDataException) { throw new IOException(T("数据包格式或校验失败。", "Data pack format or verification failed.", "資料包格式或驗證失敗。")); }
                catch (IOException) { throw new IOException(T("存档已被占用或存在同名文件。", "World locked or file already exists.", "存檔已被占用或存在同名檔案。")); }
                try { new DataPackLibrary(context.Data).Remember(target.Store.Folder, file.Name, project, file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    context.Status(T("已安装，但无法保存项目链接。", "Installed, but could not save the project link.", "已安裝，但無法儲存專案連結。"));
                    return;
                }
                context.Status(T($"已安装到「{name}」", $"Installed in “{name}”", $"已安裝至「{name}」"), HintKind.Green);
            });
        }
    }
}
