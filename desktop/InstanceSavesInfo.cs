// JimmCL port of the save detail fields and Chunkbase link behavior from
// PCL-Community/PCL-CE PageInstanceSavesInfoViewModel (Apache-2.0),
// 4deb50b70549534392991a32f63cb2aa6743e2d0.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop.ResourcesUi;
using World = JimmCL.Desktop.InstanceSaveStore.World;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Control SaveDetails(InstanceSaveStore store, World world, DesktopContext.InstanceLocation selection)
    {
        var side = new StackPanel { Margin = new Thickness(0, 10) };
        var glass = GlassNavigation ? new GlassMenuPresenter(this, side, false, prefix: "GlassSave") : null;
        var host = new InstancePane(this);
        var entries = new List<SideEntry>();
        var info = T("存档信息", "Save info", "存檔資訊");
        var packs = T("数据包", "Data packs", "資料包");
        var open = T("打开文件夹", "Open folder", "開啟資料夾");
        var sheet = DownloadStyle.Sheet();
        var details = new ScrollViewer { Name = "SaveInfo", Content = sheet };
        bool Active() => !disposed && host.IsAttachedToVisualTree() && selection == ctx.CaptureInstance();
        void Select(string name)
        {
            foreach (var entry in entries) entry.Select(name, TabMotion);
        }
        var tab = VersionNav(info, async () =>
        {
            Select(info);
            await host.Switch(info, details);
        }, entries, icon: ResourceGlyph.Create("info"), glass: glass);
        tab.Name = "SaveInfoTab";
        side.Children.Add(tab);
        Func<Task>? refreshPacks = null;
        async Task OpenDataPacks()
        {
            if (!Active() || !await AcceptTerms(true) || !Active()) return;
            Select(packs);
            try
            {
                await host.Switch(packs, () => SaveDataPacks(store.Check(world.Folder), refresh => refreshPacks = refresh));
            }
            catch (Exception ex) { Select(host.Mounted ?? info); Report(SaveError(ex), HintKind.Red); }
        }
        var datapacks = VersionNav(packs, OpenDataPacks, entries, icon: ResourceGlyph.Create("file-archive"), glass: glass);
        datapacks.Name = "SaveDataPacksTab";
        string refreshText = T("刷新数据包", "Refresh data packs", "重新整理資料包");
        var refresh = ActionButton(refreshText, async () =>
        {
            if (host.Mounted == packs && refreshPacks != null && Active()) await refreshPacks();
            else await OpenDataPacks();
        });
        FlatButton(refresh);
        refresh.Name = "SaveDataPacksRefresh";
        refresh.Width = refresh.Height = 24;
        refresh.MinHeight = refresh.MinWidth = 0;
        refresh.HorizontalContentAlignment = HorizontalAlignment.Center;
        refresh.Content = ResourceGlyph.Create("refresh-cw", 16);
        refresh.HorizontalAlignment = HorizontalAlignment.Right;
        refresh.Margin = new Thickness(0, 0, 8, 0);
        ToolTip.SetTip(refresh, refreshText);
        Avalonia.Automation.AutomationProperties.SetName(refresh, refreshText);
        OnSidebarMode(refresh, compact => refresh.IsVisible = !compact);
        var packNav = new Grid { Children = { datapacks, refresh }, IsVisible = false };
        VersionTools(packNav, refresh);
        side.Children.Add(packNav);
        var actions = Text(T("快捷操作", "Quick actions", "快捷操作"), 12);
        actions.Margin = new Thickness(15, 12, 5, 5);
        actions.Opacity = .65;
        OnSidebarMode(actions, compact => actions.IsVisible = !compact);
        side.Children.Add(actions);
        side.Children.Add(VersionNav(open, () =>
        {
            ctx.Open(store.Check(world.Folder));
            return Task.CompletedTask;
        }, icon: ResourceGlyph.Create("folder-open"), glass: glass));
        Select(info);
        _ = host.Switch(info, details);
        CancellationTokenSource? pending = null;
        async Task Reload()
        {
            if (!Active()) return;
            pending?.Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            packNav.IsVisible = false;
            sheet.Children.Clear();
            sheet.Children.Add(Card(Text(T("正在读取存档…", "Reading save…", "正在讀取存檔…"))));
            try
            {
                var save = await Task.Run(() => InstanceSaveData.Read(store.Check(world.Folder), request.Token), request.Token);
                if (!Active() || request.IsCancellationRequested) return;
                sheet.Children.Clear();
                packNav.IsVisible = save.VersionId >= 1443;
                Render(save);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex)
            {
                sheet.Children.Clear();
                sheet.Children.Add(Card(Text(SaveError(ex)), ActionButton(T("重试", "Retry", "重試"), Reload)));
            }
            finally { if (pending == request) pending = null; }
        }
        void Render(InstanceSaveData data)
        {
            string unknown = T("未知", "Unknown", "未知");
            string Yes(bool value) => value ? T("是", "Yes", "是") : T("否", "No", "否");
            var names = new[] { T("和平", "Peaceful", "和平"), T("简单", "Easy", "簡單"), T("普通", "Normal", "普通"), T("困难", "Hard", "困難") };
            var mode = data.Hardcore ? T("极限", "Hardcore", "極限") : data.Mode switch
            {
                0 => T("生存", "Survival", "生存"), 1 => T("创造", "Creative", "創造"),
                2 => T("冒险", "Adventure", "冒險"), 3 => T("旁观", "Spectator", "旁觀"), _ => unknown
            };
            var grid = new StackPanel { Spacing = 5 };
            void Entry(string label, string value, Control? tools = null)
            {
                var caption = Text(label); caption.Opacity = .72;
                var field = new SelectableTextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center };
                var line = DownloadStyle.Line("118,*,Auto", caption, field, tools ?? new Border());
                line.MinHeight = 22;
                grid.Children.Add(line);
            }
            string gameVersion = data.Version ?? unknown;
            if (data.VersionId is int id) gameVersion += $"  ({id})";
            Entry(T("游戏版本", "Game version", "遊戲版本"), gameVersion);
            Entry(T("存档名称", "World name", "存檔名稱"), data.Title ?? world.Name);
            string seed = data.Seed?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? unknown;
            var copy = ActionButton(T("复制", "Copy", "複製"), async () =>
            {
                if (Clipboard == null) return;
                await Clipboard.SetTextAsync(seed);
                Report(T("已复制种子", "Seed copied", "已複製種子"), HintKind.Green);
            });
            copy.Name = "CopySaveSeed";
            var map = Click("Chunkbase", () =>
            {
                if (data.MapUrl() is { } url) ctx.Open(url);
                else Report(T("无法为未知版本或预览版生成地图链接。", "The map requires a known release version.", "無法為未知版本或預覽版產生地圖連結。"));
            });
            map.Name = "SaveSeedMap";
            map.Content = DownloadStyle.Line("Auto,Auto", Text("Chunkbase"), ResourceGlyph.Create("external-link", 14));
            copy.IsEnabled = map.IsEnabled = data.Seed.HasValue;
            Entry(T("种子", "Seed", "種子"), seed, Row(copy, map));
            Entry(T("游戏模式", "Game mode", "遊戲模式"), mode);
            Entry(T("难度", "Difficulty", "難度"), data.Difficulty is int d ? names[d] : unknown);
            if (data.Locked is bool locked) Entry(T("锁定难度", "Difficulty locked", "鎖定難度"), Yes(locked));
            string duration = unknown;
            if (data.Ticks is >= 0 and <= 18_000_000_000_000 and long ticks)
            {
                var time = TimeSpan.FromSeconds(ticks / 20);
                duration = T($"{time.Days} 天 {time.Hours} 小时 {time.Minutes} 分 {time.Seconds} 秒",
                    $"{time.Days}d {time.Hours}h {time.Minutes}m {time.Seconds}s", $"{time.Days} 天 {time.Hours} 小時 {time.Minutes} 分 {time.Seconds} 秒");
            }
            Entry(T("游玩时长", "Time played", "遊玩時長"), duration);
            Entry(T("上次游玩", "Last played", "上次遊玩"), data.LastPlayed?.ToString("g") ?? unknown);
            if (data.Spawn is { } pos) Entry(T("出生点", "Spawn point", "出生點"), $"{pos.X}, {pos.Y}, {pos.Z}");
            sheet.Children.Add(Card(Text(info, 17), grid));
            if (data.Fallback)
            {
                sheet.Children.Add(Card(Text(T("无法读取 level.dat，目前只读显示 level.dat_old 中的备份信息。",
                    "Could not read level.dat. Showing the read-only backup from level.dat_old.",
                    "無法讀取 level.dat，目前唯讀顯示 level.dat_old 中的備份資訊。"))));
                return;
            }
            if (data.Version == null || data.Cheats == null || data.Difficulty == null)
                sheet.Children.Add(Card(Text(T("此存档没有记录部分信息，仅可修改已存在的设置。",
                    "Some fields are absent in this save. Only existing settings can be edited.",
                    "此存檔沒有記錄部分資訊，僅能修改已存在的設定。"))));
            if (data.Cheats == null && data.Difficulty == null) return;
            var editor = Column(Text(T("存档设置", "World settings", "存檔設定"), 17));
            var cheats = Check(T("允许作弊", "Allow commands", "允許作弊"), data.Cheats == true);
            cheats.Name = "SaveCheats";
            var difficulty = new ComboBox { Name = "SaveDifficulty", MinWidth = 120, ItemsSource = names, SelectedIndex = data.Difficulty ?? -1 };
            var lockedBox = Check(T("锁定难度", "Lock difficulty", "鎖定難度"), data.Locked == true);
            lockedBox.Name = "SaveLockDifficulty";
            if (data.Cheats != null) editor.Children.Add(cheats);
            if (data.Difficulty != null)
            {
                var fields = Row(Text(T("难度", "Difficulty", "難度")), difficulty);
                if (data.Locked != null && !data.Hardcore) fields.Children.Add(lockedBox);
                editor.Children.Add(fields);
            }
            var apply = ActionButton(T("保存设置", "Save settings", "儲存設定"), async () =>
            {
                if (!Active() || IsGameOrDownloadBusy)
                {
                    Report(T("请先退出游戏并结束当前任务。", "Close the game and finish active tasks first.", "請先離開遊戲並結束目前工作。"));
                    return;
                }
                bool? allow = data.Cheats == null ? null : cheats.IsChecked;
                int? level = difficulty.SelectedIndex < 0 ? data.Difficulty : difficulty.SelectedIndex;
                bool? lockedValue = data.Locked == null || data.Hardcore ? data.Locked : lockedBox.IsChecked;
                if (allow == data.Cheats && level == data.Difficulty && lockedValue == data.Locked)
                {
                    Report(T("设置没有变化。", "No changes to save.", "設定沒有變更。"));
                    return;
                }
                if (!await ctx.ConfirmAsync(T("修改前会保留原始 level.dat 文件。", "A backup of level.dat will be kept.", "修改前會保留原始 level.dat 檔案。"),
                    world.Name, T("保存", "Save", "儲存")) || !Active() || IsGameOrDownloadBusy) return;
                try
                {
                    await Task.Run(() =>
                    {
                        store.Check(world.Folder);
                        data.Apply(allow, level, lockedValue, closing.Token);
                    });
                    Report(T("已保存存档设置", "World settings saved", "已儲存存檔設定"), HintKind.Green);
                }
                catch (Exception ex) { Report(SaveError(ex), HintKind.Red); }
                await Reload();
            }, true);
            apply.Name = "SaveApply";
            editor.Children.Add(apply);
            sheet.Children.Add(Card(editor));
        }
        details.Loaded += async (_, _) => await Reload();
        details.DetachedFromVisualTree += (_, _) => pending?.Cancel();
        int width = Math.Max(158, new[] { info, packs, open }.Max(s => VersionLabelWidth(s, 14)) + 84);
        return VersionSplit(width, glass ?? (Control)side, host);
    }
}
