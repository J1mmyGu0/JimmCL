using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Multiplayer.Engine;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    private void ShowProject(Project project, Query query)
    {
        var work = new Work(context);
        var sheet = D.Sheet();
        var view = new ScrollViewer { Content = sheet };
        var links = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (Uri.TryCreate(project.Url, UriKind.Absolute, out var url) && url.Scheme == "https")
            links.Children.Add(Command(T("转到 ", "Open ", "前往 ") + project.Source, () => context.Open(url.AbsoluteUri), true));
        if (project.WikiId > 0)
            links.Children.Add(Command(T("转到 MC 百科", "MCMod Wiki", "前往 MC 百科"),
                () => context.Open($"https://www.mcmod.cn/class/{project.WikiId}.html")));
        links.Children.Add(Command(T("复制名称", "Copy name", "複製名稱"), () => work.Run(async _ =>
        {
            if (TopLevel.GetTopLevel(view)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(project.Name);
                context.Status(T("已复制名称", "Name copied", "已複製名稱"));
            }
        })));
        var summary = Column(ProjectSummary(project, true), links);
        var servers = new JimmServerStore(Path.Combine(context.Data, "Servers"));
        List<JimmServerStore.Profile> profiles = project.Kind == Kind.Plugin ? servers.PluginServers() : [];
        var target = Options([T("选择其他目录", "Choose another folder", "選擇其他目錄"),
            .. profiles.Select(s => $"{s.Name} · {s.Core} {s.Version}")]);
        if (profiles.Count > 0)
        {
            int selected = profiles.FindIndex(p => p.Id == JimmServerStore.PreferredPluginServerId);
            target.SelectedIndex = selected >= 0 ? selected + 1 : profiles[0].LastStartedUtc != null ? 1 : 0;
            summary.Children.Add(D.Line("Auto,*", Label(T("目标服务器  ", "Server  ", "目標伺服器  ")), target));
        }
        sheet.Children.Add(D.Card(summary, new Thickness(22, 18, 22, 19)));
        var cancel = Command(T("取消", "Cancel", "取消"), work.Cancel, false, 60);
        var busy = D.Line("*,Auto", work.Activity, cancel);
        busy.IsVisible = false;
        work.Activity.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty) busy.IsVisible = work.Activity.IsVisible;
        };
        work.Message.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) work.Message.IsVisible = !string.IsNullOrWhiteSpace(work.Message.Text);
        };
        work.Message.IsVisible = false;
        sheet.Children.Add(busy);
        sheet.Children.Add(work.Message);
        var filterButtons = new WrapPanel();
        var filters = D.Card(filterButtons, new Thickness(12, 8));
        filters.IsVisible = false;
        sheet.Children.Add(filters);
        var releases = new StackPanel { Spacing = 15 };
        sheet.Children.Add(releases);
        bool ready = false;
        string more = T("显示更多", "Show more", "顯示更多");
        Control FileRow(ResourceFile file)
        {
            string icon = "ReleaseTypes/" + (file.Channel switch { "release" => "Release", "beta" => "Beta", _ => "Alpha" });
            string meta = $"{file.Published.Split('T')[0]}    {file.Size / 1048576d:N2} MiB    {string.Join(" / ", file.Loaders)}";
            void InstallFile() => work.Run(token => Install(project, file, token,
                target.SelectedIndex > 0 ? profiles[target.SelectedIndex - 1] : null));
            var row = D.Item(icon, file.Version.Length > 0 ? file.Version : file.Name, meta, InstallFile);
            ToolTip.SetTip(row, file.Name + "\n" + string.Join(", ", file.Games));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var extra = new WrapPanel();
            if (file.Required.Length > 0)
            {
                var dependencies = Command(T("前置", "Requires", "前置"), () => work.Run(async token =>
                {
                    if (extra.Children.Count > 0) { extra.IsVisible = !extra.IsVisible; return; }
                    var items = new List<Project>();
                    foreach (var id in file.Required.Distinct()) items.Add(await catalog.GetProject(project.Source, id, token));
                    foreach (var p in items) extra.Children.Add(ActionButton(p.Name, () => ShowProject(p, query)));
                }), false, 48);
                buttons.Children.Add(dependencies);
            }
            buttons.Children.Add(Command(T("安装", "Install", "安裝"), InstallFile, true, 52));
            var save = D.Surface(D.Glyph("M8,0 V11 M3,6 8,11 13,6 M1,11 V15 H15 V11", 14, 15), () => work.Run(async token =>
            {
                if (await context.ChooseFolderAsync() is { } dest)
                    context.Status(await ResourceFiles.Download(context.Http, file, dest, project.Kind, token));
            }));
            save.Width = 29;
            save.Height = 28;
            ToolTip.SetTip(save, T("另存为", "Save to folder", "另存新檔"));
            buttons.Children.Add(save);
            return new StackPanel { Children = { D.Line("*,Auto", row, buttons), extra } };
        }
        string Group(string version, bool byDrop, bool old)
        {
            if (string.IsNullOrWhiteSpace(version)) return T("其他", "Other", "其他");
            if (version.Contains('w') || version.Contains("-pre") || version.Contains("-rc"))
                return T("快照版", "Snapshots", "快照版");
            if (!Version.TryParse(version, out var n) || old && n.Major == 1 && n.Minor < 12)
                return T("远古版", "Old versions", "遠古版");
            return byDrop ? $"{n.Major}.{n.Minor}" : version;
        }

        void Populate(List<ResourceFile> files)
        {
            var games = files.SelectMany(x => x.Games.DefaultIfEmpty("")).Distinct()
                .OrderByDescending(x => Version.TryParse(x, out var ver) ? ver : new Version()).ToArray();
            var loaders = files.SelectMany(v => v.Loaders).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            bool split = project.Kind == Kind.Mod && loaders.Length > 1;
            bool byDrop = false, old = false;
            string FilterName(string game) => Group(game, byDrop, old);
            string[] options = [];
            foreach (var mode in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                (byDrop, old) = mode;
                options = games.Select(FilterName).Distinct().ToArray();
                if (options.Length < 9) break;
            }
            var selected = files.Where(x => (query.Game != "" || query.Loader != "") && x.Supports(query.Game, query.Loader)).ToArray();
            string filter = selected.Length > 0 && query.Game.Length > 0 ? FilterName(query.Game) : "";
            void Render()
            {
                releases.Children.Clear();
                foreach (var btn in filterButtons.Children.OfType<Button>())
                    btn.Classes.Set("current", (string?)btn.Tag == filter);
                var groups = new Dictionary<(string Name, string Loader), List<ResourceFile>>();
                foreach (var item in files)
                {
                    foreach (var game in item.Games.DefaultIfEmpty("").Distinct())
                    {
                        if (filter.Length > 0 && FilterName(game) != filter) continue;
                        string name = Group(game, false, false);
                        foreach (string loader in split && Version.TryParse(name, out _) ? item.Loaders.DefaultIfEmpty("") : new[] { "" })
                        {
                            var key = (name, loader);
                            if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = []);
                            if (group.Count == 0 || group[^1].Id != item.Id) group.Add(item);
                        }
                    }
                }
                void Add(string title, IReadOnlyList<ResourceFile> rows, bool expand)
                {
                    var card = new D.Fold(title, body => D.Fill(body, rows, FileRow, more));
                    if (expand) card.Expand(true);
                    releases.Children.Add(card.View);
                }
                var pinned = selected.Where(f => filter == "" || f.Games.Any(g => FilterName(g) == filter)).ToArray();
                if (pinned.Length > 0)
                    Add($"{query.Loader} {query.Game}".Trim() + T("（所选版本）", " (selected)", "（所選版本）"), pinned, true);
                foreach (var (key, versions) in groups.OrderByDescending(pair =>
                    Version.TryParse(pair.Key.Name, out var v) ? v : new Version()).ThenBy(pair => pair.Key.Loader))
                {
                    if (pinned.Length > 0 && key.Name == query.Game && versions.SequenceEqual(pinned)) continue;
                    Add($"{key.Loader} {key.Name}".Trim(), versions, releases.Children.Count == 0 && groups.Count <= 2);
                }
                if (releases.Children.Count == 0)
                    releases.Children.Add(D.Card(Label(T("没有符合条件的文件", "No matching files", "沒有符合條件的檔案"))));
            }
            filters.IsVisible = options.Length > 1;
            foreach (var option in options.Prepend(""))
            {
                var button = new Button { Content = option == "" ? T("全部", "All", "全部") : option, Tag = option,
                    Padding = new Thickness(9, 4), Margin = new Thickness(2), MinHeight = 26 };
                button.Classes.Add("pill");
                button.Click += (_, _) => { filter = option; Render(); };
                filterButtons.Children.Add(button);
            }
            Render();
        }
        void Load() => work.Run(async token =>
        {
            releases.Children.Clear();
            filterButtons.Children.Clear();
            try
            {
                var files = await catalog.Versions(project, token);
                token.ThrowIfCancellationRequested();
                Populate(files);
                ready = true;
            }
            finally
            {
                if (!ready) releases.Children.Add(Command(T("重试", "Retry", "重試"), Load));
            }
        });
        view.Loaded += (_, _) => { if (!ready) Load(); };
        view.DetachedFromVisualTree += (_, _) => work.Cancel();
        context.ShowDetail(project.Name, view);
    }
}
