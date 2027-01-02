// Save-list actions and sort order adapted for JimmCL from PCL-Community/PCL-CE
// PageInstanceSaves (4deb50b70549534392991a32f63cb2aa6743e2d0, Apache-2.0).
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.ResourcesUi;
using World = JimmCL.Desktop.InstanceSaveStore.World;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Func<string[],Task>? importSaveDrop;
    int saveSort;
    string SaveError(Exception ex) => ex switch
    {
        InvalidDataException or EndOfStreamException => T("存档缺失、已损坏或格式不受支持。请检查 level.dat。",
            "The world is missing, damaged or unsupported. Check level.dat.", "存檔缺失、已損壞或格式不受支援。請檢查 level.dat。"),
        IOException or UnauthorizedAccessException => T("无法访问存档。请先退出游戏，再刷新列表并确认文件未被占用。",
            "Cannot access the save. Close Minecraft, check file access and refresh the list.", "無法存取存檔。請先離開遊戲，再重新整理清單並確認檔案未被占用。"),
        _ => ex.Message
    };

    Control InstanceSaves()
    {
        var selection = ctx.CaptureInstance();
        InstanceSaveStore? store = null;
        var search = Field("", T("搜索存档", "Search saves", "搜尋存檔"));
        search.Name = "SaveSearch";
        var sort = new ComboBox
        {
            Name = "SaveSort", MinWidth = 130, Margin = new Thickness(10, 0, 0, 0),
            ItemsSource = new[] { T("按名称排序", "By name", "依名稱排序"), T("按创建时间", "Newest first", "依建立時間"),
                T("按修改时间", "Last modified", "依修改時間") }, SelectedIndex = saveSort
        };
        var results = new StackPanel { Name = "SaveList", Spacing = 2 };
        var count = Text("", 17);
        var controls = new WrapPanel();
        var body = Card(count, results);
        var view = (ScrollViewer)Scroll(Card(DownloadStyle.Line("*,Auto", search, sort), controls), body);
        view.Name = "InstanceSaves";
        List<World> entries = [];
        bool trash = false, quick = false;
        var reloadDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        FileSystemWatcher? watcher = null;
        CancellationTokenSource? pending = null;
        bool Active() => view.IsAttachedToVisualTree() && selection == ctx.CaptureInstance() && !disposed;
        bool Busy()
        {
            if (Active() && !IsGameOrDownloadBusy) return false;
            Report(T("请先结束游戏和当前任务，再重新打开存档页。", "Finish the game and active tasks, then reopen Saves.",
                "請先結束遊戲和目前工作，再重新開啟存檔頁。"), HintKind.Red);
            return true;
        }
        Button Add(string name, string caption, Func<Task> action)
        {
            var button = ActionButton(caption, action);
            button.Name = name;
            button.Margin = new Thickness(0, 0, 8, 3);
            button.MinHeight = 30;
            controls.Children.Add(button);
            return button;
        }
        Button? deleted = null;
        Add("OpenSaves", T("打开文件夹", "Open folder", "開啟資料夾"), () =>
        {
            if (store != null && Active()) { ctx.Open(store.OpenRoot()); Watch(); }
            return Task.CompletedTask;
        });
        Add("DownloadSaves", T("下载新存档", "Download worlds", "下載新存檔"), async () =>
        {
            if (Active() && await AcceptTerms(true))
            {
                resources.SearchOnNextOpen("world", "");
                OpenPage("world");
            }
        });
        Add("PasteSaves", T("粘贴", "Paste", "貼上"), Paste);
        Add("ImportSaves", T("导入", "Import", "匯入"), async () =>
        {
            if (Busy()) return;
            var folders = new RadioButton { GroupName = "SaveImport", Content = T("存档文件夹", "World folder", "存檔資料夾"), IsChecked = true };
            var archive = new RadioButton { GroupName = "SaveImport", Content = T("ZIP 压缩包", "ZIP archive", "ZIP 壓縮檔") };
            if (!await PromptAsync("", T("导入存档", "Import a world", "匯入存檔"), T("选择", "Choose", "選擇"), [], content: Column(folders, archive))) return;
            if (await (folders.IsChecked == true ? ctx.ChooseFolderAsync() : ctx.ChooseFileAsync()) is { } path)
                await Import([path]);
        });
        deleted = Add("DeletedSaves", T("回收站", "Removed saves", "資源回收筒"), ToggleRemoved);
        Add("ReloadSaves", T("刷新", "Refresh", "重新整理"), Refresh);
        async Task ToggleRemoved()
        {
            trash = !trash;
            deleted!.Content = trash ? T("返回存档", "Back to saves", "返回存檔") : T("回收站", "Removed saves", "資源回收筒");
            entries.Clear();
            results.Children.Clear();
            search.Text = "";
            await Refresh();
        }

        async Task Paste()
        {
            if (Clipboard == null || Busy()) return;
            var items = await Clipboard.TryGetFilesAsync();
            await Import(items?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? []);
        }
        async Task Import(string[] paths)
        {
            if (store == null || Busy()) return;
            if (paths.Length is 0 or > 100)
            {
                Report(T("请选择 1 到 100 个存档文件夹或 ZIP。", "Choose 1 to 100 world folders or ZIPs.", "請選擇 1 到 100 個存檔資料夾或 ZIP。"));
                return;
            }
            var destination = store;
            await Run(async token =>
            {
                int successes = 0;
                var failures = new List<string>();
                foreach (var path in paths.Distinct())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        await Task.Run(() => destination.Import(path, token), token);
                        successes++;
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                    { failures.Add(Path.GetFileName(path) + " · " + SaveError(ex)); }
                }
                var summary = T($"已导入 {successes} 个存档", $"Imported {successes} saves", $"已匯入 {successes} 個存檔");
                Report(failures.Count == 0 ? summary : summary + " · " + failures[0], failures.Count == 0 ? HintKind.Green : HintKind.Red);
            });
            if (Active())
            {
                search.Text = "";
                if (trash) await ToggleRemoved(); else await Refresh();
            }
        }

        async Task Move(World world, bool restore)
        {
            if (store == null || Busy()) return;
            var current = store;
            bool confirm = restore
                ? await ctx.ConfirmAsync(world.Name, T("恢复存档", "Restore save", "還原存檔"), T("恢复", "Restore", "還原"))
                : await ctx.WarnAsync(T($"将「{world.Name}」移至此实例的存档回收站？之后可以恢复。",
                    $"Move “{world.Name}” to removed saves? It can be restored later.", $"將「{world.Name}」移至此實例的存檔資源回收筒？之後可以還原。"),
                    T("删除存档", "Remove save", "刪除存檔"), T("移至回收站", "Move to trash", "移至資源回收筒"));
            if (!confirm || Busy()) return;
            try
            {
                var path = await Task.Run(() => restore ? current.Restore(world.Folder) : current.Remove(world.Folder, world));
                Report((restore ? T("已恢复 ", "Restored ", "已還原 ") : T("已移至回收站 ", "Moved to trash ", "已移至資源回收筒 ")) +
                    Path.GetFileName(path), HintKind.Green);
            }
            catch (Exception ex) { Report(SaveError(ex), HintKind.Red); }
            await Refresh();
        }

        Control Entry(World world)
        {
            var current = store!;
            bool removed = trash;
            var row = new Grid { Name = "SaveRow", Height = 48, Tag = world.Folder };
            var info = PairLabel(world.Name, (removed ? T("删除于 ", "Removed ", "刪除於 ") : T("修改于 ", "Modified ", "修改於 ")) +
                world.Modified.ToLocalTime().ToString("g"));
            var strip = DownloadStyle.Line("42,*,Auto", VersionIcon(world.Icon ?? "Grass", 32), info, new Border { Width = removed ? 80 : 135 });
            Task Details()
            {
                if (Active()) ShowDetail(world.Name, SaveDetails(current, world, selection));
                return Task.CompletedTask;
            }
            var main = ActionButton(world.Name, removed ? () => Move(world, true) : Details);
            main.Name = "SaveDetails";
            FlatButton(main);
            main.Content = strip;
            AutomationProperties.SetName(main, world.Name);
            row.Children.Add(main);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(tools);
            if (removed)
            {
                var restore = ActionButton(T("恢复", "Restore", "還原"), () => Move(world, true));
                restore.Name = "RestoreSave";
                tools.Children.Add(restore);
                return row;
            }
            void Tool(string name, string caption, string glyph, Func<Task> action)
            {
                var button = ActionButton(caption, action);
                FlatButton(button);
                button.Width = button.Height = 25;
                button.MinHeight = button.MinWidth = 0;
                button.HorizontalContentAlignment = HorizontalAlignment.Center;
                button.Content = ResourceGlyph.Create(glyph, 17);
                AutomationProperties.SetName(button, caption);
                ToolTip.SetTip(button, caption);
                button.Name = name;
                tools.Children.Add(button);
            }
            Tool("OpenSaveFolder", T("打开文件夹", "Open folder", "開啟資料夾"), "folder-open", () =>
            {
                ctx.Open(current.Check(world.Folder));
                return Task.CompletedTask;
            });
            Tool("DeleteSave", T("删除存档", "Remove save", "刪除存檔"), "trash-2", () => Move(world, false));
            Tool("CopySave", T("复制存档", "Copy save", "複製存檔"), "copy", async () =>
            {
                if (Clipboard == null || await StorageProvider.TryGetFolderFromPathAsync(current.Check(world.Folder)) is not { } folder) return;
                await Clipboard.SetFilesAsync([folder]);
                Report(T("已复制存档文件夹，请在游戏关闭时粘贴。", "World folder copied. Paste it while Minecraft is closed.",
                    "已複製存檔資料夾，請在遊戲關閉時貼上。"), HintKind.Green);
            });
            Tool("InspectSave", T("存档详情", "Save details", "存檔詳情"), "info", Details);
            if (quick && world.HasLevel) Tool("LaunchSave", T("启动此存档", "Play this world", "啟動此存檔"), "play", async () =>
            {
                if (!Busy()) await QuickPlaySave(current.Check(world.Folder));
            });
            VersionTools(row, tools);
            return row;
        }

        void Render()
        {
            results.Children.Clear();
            var text = search.Text?.Trim().ToLowerInvariant().Replace(" ", "") ?? "";
            bool Matches(World w)
            {
                if (text.Length == 0) return true;
                var name = w.Name.ToLowerInvariant().Replace(" ", "");
                return name.Contains(text, StringComparison.Ordinal) ||
                    text.Length <= 128 && Maintenance.HelpSearch.Similarity(name, text) >= .35;
            }
            var found = entries.Where(Matches);
            var sorted = (saveSort switch
            {
                1 => found.OrderByDescending(w => w.Created),
                2 => found.OrderByDescending(w => w.Modified),
                _ => found.OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            }).ThenBy(w => w.Name, StringComparer.Ordinal).ToArray();
            count.Text = (trash ? T("已删除的存档", "Removed saves", "已刪除的存檔") : T("存档", "Saves", "存檔")) + $" ({sorted.Length})";
            if (sorted.Length == 0)
                results.Children.Add(Text(text.Length > 0 ? T("没有匹配的存档。", "No matching saves.", "沒有符合的存檔。") :
                    trash ? T("回收站为空。", "No removed saves.", "資源回收筒為空。") :
                    T("暂无存档。可以下载新世界，或拖入存档文件夹和 ZIP。", "No saves yet. Download a world or drop a save folder or ZIP here.",
                        "暫無存檔。可以下載新世界，或拖入存檔資料夾和 ZIP。")));
            else DownloadStyle.Fill(results, sorted, Entry, T("显示更多", "Show more", "顯示更多"));
        }
        void Watch()
        {
            watcher?.Dispose();
            watcher = null;
            if (store == null || !Active()) return;
            try
            {
                var root = store.Root;
                var path = Directory.Exists(root) ? root : Path.GetDirectoryName(root)!;
                if (!Directory.Exists(path)) return;
                watcher = new FileSystemWatcher(path) { NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
                void Changed(object sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() =>
                {
                    if (!ReferenceEquals(watcher, sender) || !Active()) return;
                    reloadDelay.Stop();
                    reloadDelay.Start();
                });
                watcher.Created += Changed;
                watcher.Deleted += Changed;
                watcher.Changed += Changed;
                watcher.Renamed += Changed;
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or ArgumentException) { }
        }
        async Task Refresh()
        {
            reloadDelay.Stop();
            pending?.Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            try
            {
                if (!Active()) return;
                bool removed = trash;
                var data = await Task.Run(() =>
                {
                    var storage = new InstanceSaveStore(selection.Resolve());
                    return (storage, items: storage.List(removed, request.Token), launch: InstanceSaveStore.CanPlay(selection));
                }, request.Token);
                if (request.IsCancellationRequested || !Active()) return;
                (store, entries, quick) = data;
                Render();
                Watch();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex)
            {
                entries.Clear();
                results.Children.Clear();
                count.Text = SaveError(ex);
                results.Children.Add(ActionButton(T("重试", "Retry", "重試"), Refresh));
            }
            finally { if (pending == request) pending = null; }
        }
        search.TextChanged += (_, _) => Render();
        sort.SelectionChanged += (_, _) => { saveSort = Math.Max(0, sort.SelectedIndex); Render(); };
        view.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.V || e.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta) || search.IsKeyboardFocusWithin) return;
            e.Handled = true;
            try { await Paste(); } catch (Exception ex) { Report(SaveError(ex), HintKind.Red); }
        };
        reloadDelay.Tick += async (_, _) => { reloadDelay.Stop(); await Refresh(); };
        view.Loaded += async (_, _) => { importSaveDrop = Import; await Refresh(); };
        view.DetachedFromVisualTree += (_, _) =>
        {
            if (importSaveDrop == Import) importSaveDrop = null;
            pending?.Cancel();
            reloadDelay.Stop();
            watcher?.Dispose();
            watcher = null;
        };
        return view;
    }
}
