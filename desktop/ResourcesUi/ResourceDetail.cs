using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using JimmCL.Desktop.Multiplayer.Engine;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    private void ShowProject(Project project, Query query)
    {
        var work = new Work(context);
        var sheet = D.Sheet();
        sheet.Margin = new Thickness(25);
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
        foreach (var button in links.Children.OfType<Button>())
        {
            button.Height = 35;
            button.Margin = new Thickness(0, 0, 20, 0);
        }
        var summary = Column(ProjectSummary(project, true), links);
        var servers = new JimmServerStore(Path.Combine(context.Data, "Servers"));
        List<JimmServerStore.Profile> profiles = project.Kind == Kind.Plugin ? servers.PluginServers() : [];
        var target = Options([T("另存为…", "Save as…", "另存新檔…"),
            .. profiles.Select(s => $"{s.Name} · {s.Core} {s.Version}")]);
        if (profiles.Count > 0)
        {
            int selected = profiles.FindIndex(p => p.Id == JimmServerStore.PreferredPluginServerId);
            target.SelectedIndex = selected >= 0 ? selected + 1 : 1;
            summary.Children.Add(D.Line("Auto,*", Label(T("目标服务器  ", "Server  ", "目標伺服器  ")), target));
        }
        var intro = D.Card(summary, new Thickness(22, 18, 22, 19));
        intro.Margin = new Thickness(0, 0, 0, 10);
        sheet.Children.Add(intro);
        var loading = new JimmCL.Desktop.MyLoading
        {
            Text = T("正在获取版本列表", "Loading versions", "正在取得版本清單"),
            Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!,
            Margin = new Thickness(20, 20, 20, 17)
        };
        loading.Running = false;
        var loadingCard = D.Card(loading);
        loadingCard.Margin = new Thickness(0, 0, 0, 10);
        loadingCard.IsVisible = false;
        work.Message.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) work.Message.IsVisible = !string.IsNullOrWhiteSpace(work.Message.Text);
        };
        work.Message.IsVisible = false;
        sheet.Children.Add(loadingCard);
        sheet.Children.Add(work.Message);
        var filterButtons = new WrapPanel();
        var filters = D.Card(filterButtons, new Thickness(12, 8));
        filters.IsVisible = false;
        sheet.Children.Add(filters);
        var releases = new StackPanel { Spacing = 15 };
        sheet.Children.Add(releases);
        bool ready = false;
        string more = T("显示更多", "Show more", "顯示更多");
        var dependencies = new Dictionary<string, Project>(StringComparer.Ordinal);
        string? lastFolder = null;

        async Task Save(ResourceFile file, CancellationToken token)
        {
            // Match the original save dialog. Start in the selected instance's
            // matching subfolder and remember another folder chosen for this project.
            string? folder = lastFolder;
            if (folder == null && project.Kind is Kind.Mod or Kind.Shader or Kind.Resourcepack)
            {
                var profile = ResourceFiles.Profile(context);
                bool compatible = project.Kind != Kind.Mod || (file.Games.Length == 0 || file.Games.Contains(profile.Game))
                    && (file.Loaders.Length == 0 || file.Loaders.Contains(profile.Loader, StringComparer.OrdinalIgnoreCase));
                folder = compatible && context.Version.Length > 0
                    ? ResourceFiles.DirectoryFor(context.Instance, project.Kind switch
                        { Kind.Mod => "mods", Kind.Shader => "shaderpacks", _ => "resourcepacks" })
                    : context.Root;
            }
            var provider = context.Window.StorageProvider;
            var original = ResourceFiles.Leaf(file.Name);
            string extension = Path.GetExtension(original);
            var location = folder == null || !Directory.Exists(folder) ? null : await provider.TryGetFolderFromPathAsync(folder);
            var targetFile = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("另存为", "Save as", "另存新檔"), SuggestedFileName = original,
                SuggestedStartLocation = location, DefaultExtension = extension.TrimStart('.')
            });
            if (targetFile?.TryGetLocalPath() is not { } path) return;
            var name = ResourceFiles.Leaf(Path.GetFileName(path));
            if (!Path.GetExtension(name).Equals(extension, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(T("请保留文件扩展名", "Keep the file extension", "請保留檔案副檔名") + " " + extension);
            lastFolder = Path.GetDirectoryName(path)!;
            token.ThrowIfCancellationRequested();
            context.Status(await ResourceFiles.Download(context.Http, file with { Name = name }, lastFolder, project.Kind, token));
        }

        Control FileRow(ResourceFile file, bool duplicate)
        {
            string icon = "ReleaseTypes/" + (file.Channel switch { "release" => "Release", "beta" => "Beta", _ => "Alpha" });
            string meta = $"{file.Published.Split('T')[0]}    {file.Size / 1048576d:N2} MiB    {string.Join(" / ", file.Loaders)}";
            // WPF lets packs/maps install directly; data packs only use Save As.
            // Plugins keep their existing server-target flow in the desktop port.
            bool direct = project.Kind is Kind.Modpack or Kind.World or Kind.Plugin;
            void Primary() => work.Run(async token =>
            {
                var server = target.SelectedIndex > 0 ? profiles[target.SelectedIndex - 1] : null;
                if (project.Kind == Kind.Plugin && server == null)
                {
                    if (profiles.Count == 0 && !await context.ConfirmAsync(T(
                        "未找到兼容的服务器，可将插件另存为文件。",
                        "No compatible server was found. The plugin can be saved as a file.",
                        "找不到相容的伺服器，可將外掛另存為檔案。"))) return;
                    await Save(file, token);
                    return;
                }
                if (direct) await Install(project, file, token, server);
                else await Save(file, token);
            });
            var row = D.Item(icon, duplicate || file.Version.Length == 0 ? file.Name : file.Version, meta, Primary);
            row.Height = 42;
            ToolTip.SetTip(row, file.Name + "\n" + string.Join(", ", file.Games));
            if (!direct) return row;
            var save = D.Surface(D.Glyph("M8,0 V11 M3,6 8,11 13,6 M1,11 V15 H15 V11", 14, 15), () => work.Run(token => Save(file, token)));
            save.Width = save.Height = 28;
            ToolTip.SetTip(save, T("另存为", "Save as", "另存新檔"));
            return D.Line("*,Auto", row, save);
        }

        void VersionList(StackPanel body, IReadOnlyList<ResourceFile> rows)
        {
            // One dependency list per expanded card. Modpack relations describe
            // the contents of a pack and must not be presented as prerequisites.
            string[] ids = project.Kind == Kind.Modpack ? [] : rows.SelectMany(x => x.Required)
                .Where(id => id.Length > 0 && id != project.Id).Distinct().Order().ToArray();
            if (ids.Length > 0)
            {
                var required = new StackPanel();
                var header = Label(T("前置资源", "Dependencies", "前置資源"), 14);
                header.Margin = new Thickness(6, 2, 0, 5);
                var versions = Label(T("版本列表", "Versions", "版本清單"), 14);
                versions.Margin = new Thickness(6, 12, 0, 5);
                body.Children.Add(header);
                body.Children.Add(required);
                body.Children.Add(versions);
                CancellationTokenSource? pending = null;
                bool loaded = false;
                required.AttachedToVisualTree += async (_, _) =>
                {
                    if (loaded) return;
                    using var request = new CancellationTokenSource();
                    pending = request;
                    required.Children.Clear();
                    try
                    {
                        foreach (string id in ids)
                        {
                            if (!dependencies.TryGetValue(id, out var item))
                            {
                                try { item = await catalog.GetProject(project.Source, id, request.Token); }
                                catch (Exception) when (!request.IsCancellationRequested) { continue; }
                                request.Token.ThrowIfCancellationRequested();
                                dependencies[id] = item;
                            }
                            required.Children.Add(D.Surface(ProjectSummary(item, false), () => ShowProject(item, query)));
                        }
                        header.IsVisible = versions.IsVisible = required.Children.Count > 0;
                        loaded = true;
                    }
                    catch (Exception) when (request.IsCancellationRequested) { }
                    finally { if (pending == request) pending = null; }
                };
                required.DetachedFromVisualTree += (_, _) => pending?.Cancel();
            }
            bool duplicate = rows.DistinctBy(x => x.Version).Count() < rows.Count;
            D.Fill(body, rows, file => FileRow(file, duplicate), more);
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
                    var card = new D.Fold(title, body => VersionList(body, rows));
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
        void Load()
        {
            loading.IsError = false;
            loading.Text = T("正在获取版本列表", "Loading versions", "正在取得版本清單");
            loading.Progress = 0;
            loading.Running = true;
            loadingCard.IsVisible = true;
            filters.IsVisible = releases.IsVisible = false;
            work.Message.IsVisible = false;
            work.Run(async token =>
            {
                releases.Children.Clear();
                filterButtons.Children.Clear();
                try
                {
                    var files = await catalog.Versions(project, token);
                    token.ThrowIfCancellationRequested();
                    Populate(files);
                    ready = true;
                    loading.Running = false;
                    loadingCard.IsVisible = false;
                    releases.IsVisible = true;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    loading.Running = false;
                    loading.IsError = true;
                    loading.TextError = work.Describe(ex);
                    context.Status(work.Describe(ex));
                }
            });
        }
        loadingCard.PointerReleased += (_, e) =>
        {
            if (loading.IsError && e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) Load();
        };
        view.Loaded += (_, _) => { if (!ready) Load(); };
        view.DetachedFromVisualTree += (_, _) => work.Cancel();
        context.ShowDetail(project.Name, view);
    }
}
