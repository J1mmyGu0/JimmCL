using Avalonia.Controls;
using System.Diagnostics;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    public Control Manage()
    {
        var work = new Work(context);
        var filter = Select([T("全部", "All", "全部"), T("已启用", "Enabled", "已啟用"),
            T("已禁用", "Disabled", "已停用"), T("可更新", "Updates", "可更新")]);
        var search = Input(T("搜索名称、作者、文件名", "Search names, authors, files", "搜尋名稱、作者、檔名"), 238);
        var list = Column();
        var summary = Label("");
        var actions = new WrapPanel();
        var footer = new WrapPanel();
        List<LocalMod> all = [];
        List<LocalMod> visible = [];
        string folder = "";
        string instance = context.Instance;
        int page = 0;
        const int pageSize = 45;
        var profile = ResourceFiles.Profile(context);
        var game = Input(T("游戏版本", "Game version", "遊戲版本"), 130, profile.Game);
        var loader = Input(T("加载器", "Loader", "載入器"), 120, profile.Loader);

        void SelectionChanged()
        {
            int count = all.Count(x => x.Selected);
            actions.IsVisible = count > 0;
            summary.Text = T($"已选 {count} 项，共 {all.Count} 项", $"{count} selected of {all.Count}", $"已選 {count} 項，共 {all.Count} 項");
        }

        void Render(bool reset = false)
        {
            var query = search.Text?.Trim() ?? "";
            visible = all.Where(x => filter.SelectedIndex switch
            {
                1 => x.Enabled, 2 => !x.Enabled, 3 => x.Update != null, _ => true
            }).Where(x => $"{x.Name} {x.ModId} {x.Caption} {x.Description}".Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            page = reset ? 0 : Math.Min(page, Math.Max(0, (visible.Count - 1) / pageSize));
            list.Children.Clear();
            if (visible.Count == 0)
                list.Children.Add(Label(T("这里没有匹配的 Mod", "No matching mods", "這裡沒有符合的 Mod")));
            foreach (var item in visible.Skip(page * pageSize).Take(pageSize))
            {
                var check = new CheckBox { Content = Label(item.Caption, 15, true), IsChecked = item.Selected };
                check.IsCheckedChanged += (_, _) => { item.Selected = check.IsChecked == true; SelectionChanged(); };
                var status = item.Enabled ? T("已启用", "Enabled", "已啟用") : T("已禁用", "Disabled", "已停用");
                var details = Label(item.ModId + "\n" + item.Description);
                details.IsVisible = false;
                var row = Row(
                    ActionButton(T("详情", "Details", "詳細資訊"), () => details.IsVisible = !details.IsVisible),
                    ActionButton(item.Enabled ? T("禁用", "Disable", "停用") : T("启用", "Enable", "啟用"),
                        () => Change([item], item.Enabled ? ModAction.Disable : ModAction.Enable)),
                    ActionButton(T("移除", "Remove", "移除"), () => Change([item], ModAction.Remove)));
                if (item.Update is { } update)
                    row.Children.Add(ActionButton("↑ " + update.Version, () => Change([item], ModAction.Update)));
                list.Children.Add(Card(Column(check, Label(status + "  ·  " + item.Name, 12), details, row)));
            }
            footer.Children.Clear();
            if (page > 0) footer.Children.Add(ActionButton(T("上一页", "Previous", "上一頁"), () => { page--; Render(); }));
            if (visible.Count > pageSize)
                footer.Children.Add(Label($"{page + 1} / {(visible.Count + pageSize - 1) / pageSize}  "));
            if ((page + 1) * pageSize < visible.Count)
                footer.Children.Add(ActionButton(T("下一页", "Next", "下一頁"), () => { page++; Render(); }));
            SelectionChanged();
        }

        async Task Refresh(CancellationToken ct)
        {
            if (instance != context.Instance)
            {
                instance = context.Instance;
                var current = ResourceFiles.Profile(context);
                game.Text = current.Game;
                loader.Text = current.Loader;
                all.Clear();
                Render(true);
            }
            folder = ResourceFiles.DirectoryFor(context.Instance, "mods");
            all = await Task.Run(() => ResourceFiles.EnumerateMods(folder, ct), ct);
            Render();
        }

        void Change(IEnumerable<LocalMod> selection, ModAction action) => work.Run(async ct =>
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

        void CheckUpdates() => work.Run(async ct =>
        {
            string version = game.Text?.Trim() ?? "";
            string platform = loader.Text?.Trim() ?? "";
            if (version.Length == 0 || platform.Length == 0)
                throw new InvalidOperationException(T("请填写游戏版本和加载器", "Enter the game version and loader", "請填寫遊戲版本和載入器"));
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
        });

        void ShowFolder(bool backup) => work.Run(ct =>
        {
            string path = backup ? ResourceFiles.DirectoryFor(folder, ".jimmcl-backups") : folder;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return Task.CompletedTask;
        });

        search.TextChanged += (_, _) => Render(true);
        filter.SelectionChanged += (_, _) => Render(true);
        actions.Children.Add(ActionButton(T("启用", "Enable", "啟用"), () => Change(all.Where(x => x.Selected), ModAction.Enable)));
        actions.Children.Add(ActionButton(T("禁用", "Disable", "停用"), () => Change(all.Where(x => x.Selected), ModAction.Disable)));
        actions.Children.Add(ActionButton(T("更新", "Update", "更新"), () => Change(all.Where(x => x.Selected), ModAction.Update)));
        actions.Children.Add(ActionButton(T("移除", "Remove", "移除"), () => Change(all.Where(x => x.Selected), ModAction.Remove)));
        actions.Children.Add(ActionButton(T("取消选择", "Clear selection", "取消選擇"), () =>
        {
            foreach (var item in all) item.Selected = false;
            Render();
        }));
        actions.IsVisible = false;

        var header = Column(
            Row(search, filter, ActionButton(T("全选筛选结果", "Select results", "全選篩選結果"), () =>
            {
                foreach (var item in visible) item.Selected = true;
                Render();
            }), summary),
            Row(ActionButton(T("安装本地 Mod", "Add local mod", "安裝本機 Mod"), () => work.Run(async ct =>
            {
                if (await context.ChooseFileAsync() is not { } path) return;
                await ResourceFiles.ImportMod(path, folder, ct);
                await Refresh(ct);
            })), ActionButton(T("打开目录", "Open folder", "開啟目錄"), () => ShowFolder(false)),
                ActionButton(T("备份目录", "Backups", "備份目錄"), () => ShowFolder(true)),
                ActionButton(T("刷新", "Refresh", "重新整理"), () => work.Run(Refresh)),
                ActionButton(T("取消", "Cancel", "取消"), work.Cancel)),
            Row(game, loader, ActionButton(T("检查更新", "Check for updates", "檢查更新"), CheckUpdates)),
            actions, work.Activity, work.Message, footer);
        var view = Page(header, list);
        view.AttachedToVisualTree += (_, _) => work.Run(Refresh);
        view.DetachedFromVisualTree += (_, _) => work.Cancel();
        return view;
    }

    private enum ModAction { Enable, Disable, Update, Remove }
}
