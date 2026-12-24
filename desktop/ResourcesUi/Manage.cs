using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    private bool searchForInstance;

    public Control Manage()
    {
        var work = new Work(context);
        string[] filters = [T("全部", "All", "全部"), T("已启用", "Enabled", "已啟用"),
            T("已禁用", "Disabled", "已停用"), T("可更新", "Updates", "可更新")];
        var tabs = new WrapPanel();
        int filter = 0;
        var search = new TextBox { PlaceholderText = T("搜索 Mod 名称 / 描述 / 标签", "Search mods, descriptions and tags", "搜尋 Mod 名稱 / 描述 / 標籤"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Height = 35, Background = Brushes.White };
        var list = new StackPanel { Spacing = 2 };
        var main = D.Sheet();
        var scroll = new ScrollViewer { Content = main };
        var empty = new StackPanel { Spacing = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var emptyCard = D.Card(empty, new Thickness(24));
        emptyCard.Margin = new Thickness(40);
        emptyCard.HorizontalAlignment = HorizontalAlignment.Center;
        emptyCard.VerticalAlignment = VerticalAlignment.Center;
        emptyCard.IsVisible = false;
        var summary = Label("", 13);
        summary.HorizontalAlignment = HorizontalAlignment.Center;
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var selection = D.Card(Column(summary, actions), new Thickness(16, 10, 10, 4));
        selection.IsVisible = false;
        selection.VerticalAlignment = VerticalAlignment.Bottom;
        selection.HorizontalAlignment = HorizontalAlignment.Center;
        selection.Margin = new Thickness(20, 0, 20, 12);
        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var view = new Grid { Children = { scroll, emptyCard, selection } };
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
            selection.IsVisible = count > 0;
            main.Margin = new Thickness(25, 25, 25, count > 0 ? 105 : 25);
            summary.Text = T($"已选择 {count} 个文件", $"{count} files selected", $"已選取 {count} 個檔案");
        }

        void Render(bool reset = false)
        {
            string query = search.Text?.Trim() ?? "";
            emptyCard.IsVisible = all.Count == 0 && !work.Activity.IsVisible;
            scroll.IsVisible = !emptyCard.IsVisible;
            if (reset) scroll.Offset = default;
            foreach (var pill in tabs.Children.OfType<Button>()) pill.Classes.Set("current", Equals(pill.Tag, filter));
            visible = all.Where(x => filter switch
            {
                1 => x.Enabled, 2 => !x.Enabled, 3 => x.Update != null, _ => true
            }).Where(x => $"{x.Name} {x.ModId} {x.Caption} {x.Description}".Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            page = reset ? 0 : Math.Min(page, Math.Max(0, (visible.Count - 1) / pageSize));
            list.Children.Clear();
            if (visible.Count == 0)
                list.Children.Add(Label(T("这里没有匹配的 Mod", "No matching mods", "這裡沒有符合的 Mod")));
            foreach (var item in visible.Skip(page * pageSize).Take(pageSize))
            {

                var check = new CheckBox { IsChecked = item.Selected, VerticalAlignment = VerticalAlignment.Center, MinWidth = 20 };
                ToolTip.SetTip(check, item.Caption);
                check.IsCheckedChanged += (_, _) => { item.Selected = check.IsChecked == true; SelectionChanged(); };
                var status = item.Enabled ? T("已启用", "Enabled", "已啟用") : T("已禁用", "Disabled", "已停用");
                var details = Label(string.Join("\n", new[] { item.Name, item.ModId, item.Description }.Where(s => s.Length > 0)), 12);
                details.IsVisible = false;
                details.Margin = new Thickness(62, 2, 12, 8);
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                void Link(string title, Action click)
                {
                    var link = Command(title, click, false, 0);
                    link.Classes.Add("link");
                    link.Margin = new Thickness(8, 0, 4, 0);
                    row.Children.Add(link);
                }
                if (item.Update is { } update) Link(T("更新", "Update", "更新"), () => Change([item], ModAction.Update));
                Link(item.Enabled ? T("禁用", "Disable", "停用") : T("启用", "Enable", "啟用"),
                    () => Change([item], item.Enabled ? ModAction.Disable : ModAction.Enable));
                Link(T("移除", "Remove", "移除"), () => Change([item], ModAction.Remove));
                var caption = D.Item(item.Enabled ? "Blocks/RedstoneLampOn" : "Blocks/RedstoneLampOff", item.Title,
                    string.Join("  ·  ", new[] { status, item.Version, item.Authors }.Where(s => s.Length > 0)), () => details.IsVisible = !details.IsVisible);
                caption.Opacity = item.Enabled ? 1 : .63;
                ToolTip.SetTip(caption, item.Name + (item.Update is { } newer ? "\n↑ " + newer.Version : ""));
                list.Children.Add(new StackPanel { Children = { D.Line("29,*,Auto", check, caption, row), details } });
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
        for (int i = 0; i < filters.Length; i++)
        {
            int index = i;
            var tab = Command(filters[i], () => { filter = index; Render(true); }, false, 0);
            tab.Tag = index;
            tab.Classes.Add("pill");
            tab.Margin = new Thickness(2, 0);
            tab.Padding = new Thickness(9, 4);
            tabs.Children.Add(tab);
        }
        actions.Children.Add(ActionButton(T("启用", "Enable", "啟用"), () => Change(all.Where(x => x.Selected), ModAction.Enable)));
        actions.Children.Add(ActionButton(T("禁用", "Disable", "停用"), () => Change(all.Where(x => x.Selected), ModAction.Disable)));
        actions.Children.Add(ActionButton(T("更新", "Update", "更新"), () => Change(all.Where(x => x.Selected), ModAction.Update)));
        actions.Children.Add(ActionButton(T("移除", "Remove", "移除"), () => Change(all.Where(x => x.Selected), ModAction.Remove)));
        actions.Children.Add(ActionButton(T("取消选择", "Clear selection", "取消選擇"), () =>
        {
            foreach (var item in all) item.Selected = false;
            Render();
        }));

        foreach (var action in actions.Children.OfType<Button>()) action.Classes.Add("link");
        void Import() => work.Run(async ct =>
        {
            if (await context.ChooseFileAsync() is not { } path) return;
            await ResourceFiles.ImportMod(path, folder, ct);
            await Refresh(ct);
        });
        void DownloadNew()
        {
            searchForInstance = true;
            context.Navigate("browse");
        }
        void SelectAll()
        {
            foreach (var item in visible) item.Selected = true;
            Render();
        }
        string open = T("打开文件夹", "Open folder", "開啟資料夾");
        string import = T("从文件安装", "Install from file", "從檔案安裝");
        var toolbox = Row(Command(open, () => ShowFolder(false), true, 110), Command(import, Import, false, 110),
            Command(T("下载新 Mod", "Download mods", "下載新 Mod"), DownloadNew, false, 110),
            Command(T("全选", "Select all", "全選"), SelectAll, false, 110));
        foreach (var tool in toolbox.Children.OfType<Button>()) tool.Height = 35;
        main.Children.Add(search);
        main.Children.Add(D.Card(toolbox, new Thickness(15, 15, 0, 15)));
        var reload = D.Surface(D.Glyph("M15,6 A7,7 0 1 0 15,11 M15,1 L15,6 10,6", 14, 14), () => work.Run(Refresh));
        reload.Width = 28;
        ToolTip.SetTip(reload, T("刷新", "Refresh", "重新整理"));
        var updates = Command(T("检查更新", "Check updates", "檢查更新"), CheckUpdates, false, 0);
        updates.Classes.Add("link");
        var cancel = Command(T("取消", "Cancel", "取消"), work.Cancel, false, 0);
        cancel.IsVisible = false;
        work.Activity.PropertyChanged += (_, e) =>
        {
            if (e.Property != Visual.IsVisibleProperty) return;
            cancel.IsVisible = work.Activity.IsVisible;
            emptyCard.IsVisible = !cancel.IsVisible && all.Count == 0 && string.IsNullOrEmpty(work.Message.Text);
            scroll.IsVisible = !emptyCard.IsVisible;
        };
        work.Message.IsVisible = false;
        work.Message.FontSize = 13;
        work.Message.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) work.Message.IsVisible = !string.IsNullOrEmpty(work.Message.Text);
        };
        main.Children.Add(Card(Column(D.Line("*,Auto,Auto,Auto", tabs, updates, cancel, reload), work.Activity, work.Message, list, footer)));
        var options = new D.Fold(T("更新选项与备份", "Update options and backups", "更新選項與備份"), body =>
            body.Children.Add(Row(game, loader, ActionButton(T("备份目录", "Backups", "備份目錄"), () => ShowFolder(true)))));
        main.Children.Add(options.View);
        var title = Label(T("尚未安装 Mod", "No mods installed", "尚未安裝 Mod"), 19);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(title);
        empty.Children.Add(Label(T("你可以下载新的 Mod，或者从已经下载好的文件安装 Mod。\n如果你已经安装了 Mod，请检查实例隔离设置。",
            "Download a new mod or install a local file.\nIf your mods are missing, check instance isolation.",
            "你可以下載新的 Mod，或從已下載的檔案安裝 Mod。\n若已安裝 Mod，請檢查實例隔離設定。"), 13));
        empty.Children.Add(Row(Command(T("下载 Mod", "Download mods", "下載 Mod"), DownloadNew, true, 132),
            Command(import, Import, false, 132), Command(open, () => ShowFolder(false), false, 132)));
        view.AttachedToVisualTree += (_, _) => work.Run(Refresh);
        view.DetachedFromVisualTree += (_, _) => work.Cancel();
        return view;
    }

    private enum ModAction { Enable, Disable, Update, Remove }
}
