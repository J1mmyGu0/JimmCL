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
        if (Uri.TryCreate(project.Url, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps &&
            (project.Source == Source.Builder ? project.Url == BuilderEndpoint.Home : !BuilderEndpoint.IsBuilderHost(url)))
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
        var servers = new JimmServerStore(LegacyDirectories.Resolve(context.Data, "Servers"));
        var intro = D.Card(summary, new Thickness(22, 18, 22, 19));
        intro.Margin = new Thickness(0, 0, 0, 10);
        sheet.Children.Add(intro);
        var loader = new MyLoading
        {
            Text = T("正在获取版本列表", "Loading versions", "正在取得版本清單"),
            Running = false
        };
        var loadingCard = loader.CreateCard();
        loadingCard.IsVisible = false;
        sheet.Children.Add(loadingCard);
        var filterButtons = new WrapPanel();
        var filters = D.Card(filterButtons, new Thickness(12, 8));
        filters.IsVisible = false;
        sheet.Children.Add(filters);
        var releases = new StackPanel { Spacing = 15 };
        sheet.Children.Add(releases);
        bool ready = false;
        string more = T("显示更多", "Show more", "顯示更多");
        var dependencies = new Dictionary<string, Project>(StringComparer.Ordinal);
        IReadOnlyList<ResourceFile> packFiles = [];
        string? lastFolder = null;
        int nameFormat = context.Language.StartsWith("zh", StringComparison.Ordinal) ? context.Settings.DownloadNameFormat : 4;

        async Task Save(ResourceFile file, CancellationToken token)
        {
            // Match the original save dialog. Start in the selected instance's
            // matching subfolder and remember another folder chosen for this project.
            string? folder = lastFolder;
            if (folder == null && project.Kind is Kind.Mod or Kind.Shader or Kind.Resourcepack)
            {
                var profile = ResourceFiles.Profile(context);
                bool compatible = project.Kind != Kind.Mod || (file.Games.Length == 0 || file.Games.Contains(profile.Game))
                    && (file.Loaders.Length == 0 || file.Loaders.Any(value =>
                        LoaderOptions.Category(value).Equals(LoaderOptions.Category(profile.Loader), StringComparison.OrdinalIgnoreCase)));
                folder = compatible && context.Version.Length > 0
                    ? ResourceFiles.Resolve(context.Instance, project.Kind switch
                        { Kind.Mod => "mods", Kind.Shader => "shaderpacks", _ => "resourcepacks" })
                    : context.Root;
                if (!Directory.Exists(folder)) folder = context.Instance;
            }
            var provider = context.Window.StorageProvider;
            var original = ResourceFiles.Leaf(file.Name);
            string extension = Path.GetExtension(original);
            string suggested = DownloadName(project, file, nameFormat);
            async Task<string?> Pick()
            {
                if (pickSavePath != null) return await pickSavePath(folder, suggested);
                var location = folder == null || !Directory.Exists(folder) ? null : await provider.TryGetFolderFromPathAsync(folder);
                var targetFile = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = T("另存为", "Save as", "另存新檔"), SuggestedFileName = suggested,
                    SuggestedStartLocation = location, DefaultExtension = extension.TrimStart('.')
                });
                return targetFile?.TryGetLocalPath();
            }
            if (await Pick() is not { } path) return;
            var name = ResourceFiles.Leaf(Path.GetFileName(path));
            if (!Path.GetExtension(name).Equals(extension, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(T("请保留文件扩展名", "Keep the file extension", "請保留檔案副檔名") + " " + extension);
            lastFolder = Path.GetDirectoryName(path)!;
            token.ThrowIfCancellationRequested();
            string destination = lastFolder;
            await context.Window.Run(async job =>
            {
                context.Status(T("正在下载 ", "Downloading ", "正在下載 ") + name);
                var progress = context.Window.TaskProgress();
                try { await Task.Run(() => ResourceFiles.Download(context.Http, file with { Name = name }, destination, project.Kind, job, progress), job); }
                catch (Exception ex) when (!job.IsCancellationRequested) { throw new IOException(work.Describe(ex), ex); }
                context.Status(T($"下载 {name} 成功！", $"Downloaded {name}.", $"下載 {name} 成功！"), HintKind.Green);
            });
        }

        async Task PluginClick(ResourceFile file, CancellationToken token)
        {
            List<JimmServerStore.Profile> candidates;
            try
            {
                candidates = servers.PluginServers().Where(server => SupportsPluginServer(file, server))
                    .OrderByDescending(server => server.Id == JimmServerStore.PreferredPluginServerId).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { candidates = []; }
            if (candidates.Count == 0)
            {
                if (!await context.ConfirmAsync(T(
                    "未找到兼容的服务器，可将插件另存为文件。",
                    "No compatible server was found. The plugin can be saved as a file.",
                    "找不到相容的伺服器，可將外掛另存為檔案。"),
                    T("安装插件", "Install plugin", "安裝外掛"), T("另存为", "Save as", "另存新檔"))) return;
                await Save(file, token);
                return;
            }
            if (await ChoosePluginServer(candidates) is not { } selected) return;
            if (selected == candidates.Count)
            {
                await Save(file, token);
                return;
            }
            var server = candidates[selected];
            if (server.Core == "Custom" && !await context.ConfirmAsync(T(
                "请确认自定义核心支持此插件。", "Confirm that the custom core supports this plugin.",
                "請確認自訂核心支援此外掛。"),
                T("安装插件", "Install plugin", "安裝外掛"), T("安装插件", "Install plugin", "安裝外掛"))) return;
            token.ThrowIfCancellationRequested();
            await context.Window.Run(async job =>
            {
                string label = T("安装插件：", "Install plugin: ", "安裝外掛：") + file.Name + " · " + server.Name;
                context.Status(label);
                // Once confirmed, the task must survive navigation to the task manager.
                await InstallPlugin(servers, file, server, label, job);
            });
        }

        Control FileRow(ResourceFile file, bool duplicate)
        {
            string icon = "ReleaseTypes/" + (file.Channel switch { "release" => "Release", "beta" => "Beta", _ => "Alpha" });
            string meta = $"{file.Published.Split('T')[0]}    {file.Size / 1048576d:N2} MiB    {string.Join(" / ", file.Loaders)}";
            bool pack = project.Kind is Kind.Shader or Kind.Resourcepack;
            bool inSave = project.Kind == Kind.Datapack && DataPackTarget.HasValue;
            bool direct = inSave || pack || project.Kind is Kind.Modpack or Kind.World or Kind.Plugin;
            void Primary() => work.Run(async token =>
            {
                if (pack)
                {
                    await InstallPack(project, packFiles, file, work, token);
                    return;
                }
                if (project.Kind == Kind.Plugin)
                {
                    await PluginClick(file, token);
                    return;
                }
                if (inSave) await InstallInSave(project, file with { Name = DownloadName(project, file, nameFormat) }, token);
                else if (direct) await context.Window.Run(job => Install(project, file with { Name = DownloadName(project, file, nameFormat) }, job));
                else await Save(file, token);
            });
            var row = D.Item(icon, duplicate || file.Version.Length == 0 ? file.Name : file.Version, meta, Primary);
            row.Height = 42;
            ToolTip.SetTip(row, file.Name + "\n" + string.Join(", ", file.Games));
            if (!direct) return row;
            var save = D.Surface(D.Glyph("M8,0 V11 M3,6 8,11 13,6 M1,11 V15 H15 V11", 14, 15), () => work.Run(token => Save(file, token)));
            save.Width = save.Height = 28;
            ToolTip.SetTip(save, T("另存为", "Save as", "另存新檔"));
            if (pack)
            {
                save.Name = "ResourcePackSaveAs";
                save.Tag = file;
                var install = new Button
                {
                    Name = "ResourcePackInstall", Tag = file, Content = T("安装", "Install", "安裝"),
                    Height = 30, MinWidth = 64, Margin = new Thickness(6,0), VerticalAlignment = VerticalAlignment.Center
                };
                if (!ResourceQuickInstall.ValidPack(file))
                {
                    row.IsEnabled = install.IsEnabled = false;
                    install.Content = NoPackLabel;
                    ToolTip.SetTip(install, NoPackFile);
                }
                install.Click += (_, _) => Primary();
                return D.Line("*,Auto,Auto", row, install, save);
            }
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
            if (project.Kind is Kind.Resourcepack or Kind.Shader) packFiles = files;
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
                    bool targetLoader = !split || query.Loader.Length > 0 &&
                        LoaderOptions.Category(key.Loader).Equals(LoaderOptions.Category(query.Loader), StringComparison.OrdinalIgnoreCase);
                    if (pinned.Length > 0 && key.Name == query.Game && targetLoader && versions.SequenceEqual(pinned)) continue;
                    Add($"{key.Loader} {key.Name}".Trim(), versions, releases.Children.Count == 0 && groups.Count <= 2);
                }
                if (releases.Children.Count == 0)
                    releases.Children.Add(D.Card(Label(project.Source == Source.Builder && files.Count == 0
                        ? T("构筑者暂未提供可校验的 Mod 文件。", "Builder has no verifiable mod files for this project.", "構築者暫未提供可驗證的 Mod 檔案。")
                        : T("没有符合条件的文件", "No matching files", "沒有符合條件的檔案"))));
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
            loader.IsError = false;
            loader.Text = T("正在获取版本列表", "Loading versions", "正在取得版本清單");
            loader.Progress = 0;
            loader.Running = true;
            loadingCard.IsVisible = true;
            filters.IsVisible = releases.IsVisible = false;
            work.Run(async token =>
            {
                releases.Children.Clear();
                filterButtons.Children.Clear();
                try
                {
                    var files = await (versionProvider ?? catalog.Versions)(project, token);
                    token.ThrowIfCancellationRequested();
                    Populate(files);
                    ready = true;
                    loader.Running = false;
                    loadingCard.IsVisible = false;
                    releases.IsVisible = true;
                    Navigation.PageMotion.Enter(releases, false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    loader.Running = false;
                    loader.IsError = true;
                    loader.TextError = work.Describe(ex);
                }
            });
        }
        loadingCard.PointerReleased += (_, e) =>
        {
            if (loader.IsError && e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) Load();
        };
        view.Loaded += (_, _) => { if (!ready) Load(); };
        view.DetachedFromVisualTree += (_, _) => work.Cancel();
        context.ShowDetail(project.Name, view);
    }

    private static string DownloadName(Project project, ResourceFile file, int format)
    {
        string original = ResourceFiles.Leaf(file.Name);
        string name = original;
        if (project.Kind != Kind.Plugin && project.WikiId > 0 && !string.IsNullOrWhiteSpace(project.Name))
        {
            string chinese = project.Name;
            int cut = chinese.IndexOf(" (", StringComparison.Ordinal);
            if (cut >= 0) chinese = chinese[..cut];
            cut = chinese.IndexOf(" - ", StringComparison.Ordinal);
            if (cut >= 0) chinese = chinese[..cut];
            chinese = chinese.Replace("\\", "＼").Replace("/", "／").Replace("|", "｜")
                .Replace(":", "：").Replace("<", "＜").Replace(">", "＞").Replace("*", "＊")
                .Replace("?", "？").Replace("\"", "").Replace("： ", "：");
            name = format switch
            {
                0 => $"【{chinese}】{original}",
                1 => $"[{chinese}] {original}",
                2 => $"{chinese}-{original}",
                3 => $"{Path.GetFileNameWithoutExtension(original)}-{chinese}{Path.GetExtension(original)}",
                _ => original
            };
        }
        if (project.Kind == Kind.Mod) name = name.Replace('~', '-');
        return name.Length > 240 || name.Any(char.IsControl) ? original : ResourceFiles.Leaf(name);
    }

    private static bool SupportsPluginServer(ResourceFile file, JimmServerStore.Profile? server)
    {
        if (server is null || server.Core is not ("Paper" or "Custom") || string.IsNullOrWhiteSpace(server.Version) ||
            file.Games is null || !file.Games.Contains(server.Version)) return false;
        if (file.Loaders is null || file.Loaders.Length == 0) return true;
        string[] supported = server.Core == "Paper"
            ? ["paper", "spigot", "bukkit"]
            : ["paper", "spigot", "bukkit", "purpur", "folia"];
        return file.Loaders.Intersect(supported, StringComparer.OrdinalIgnoreCase).Any();
    }

    private static bool ValidPluginDownloadName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length is > 4 and <= 255 &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name == name.Trim() &&
        !System.Text.RegularExpressions.Regex.IsMatch(name,
            @"^(?:con|prn|aux|nul|clock\$|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *\.",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static bool ValidPluginFileName(string name) =>
        ValidPluginDownloadName(name) && name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);

    private async Task<int?> ChoosePluginServer(IReadOnlyList<JimmServerStore.Profile> candidates)
    {
        var choices = new StackPanel { Spacing = 6 };

        for (int i = 0; i < candidates.Count; i++)
        {
            var item = candidates[i];
            var choice = new RadioButton
            {
                Content = $"{item.Name} · {item.Core} · Minecraft {item.Version}",
                GroupName = "PluginServer",
                IsChecked = i == 0
            };
            ToolTip.SetTip(choice, choice.Content);
            choices.Children.Add(choice);
        }
        var saveAs = new RadioButton { Content = T("另存为…", "Save as…", "另存新檔…"), GroupName = "PluginServer" };
        choices.Children.Add(saveAs);
        bool install = await context.Window.PromptAsync("",
            T("选择安装插件的服务器", "Choose a server for the plugin", "選擇安裝外掛的伺服器"),
            T("确定", "OK", "確定"), [], content: choices);
        if (!install) return null;
        var selected = choices.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true);
        return selected == null ? null : choices.Children.IndexOf(selected);
    }

    private async Task InstallPlugin(JimmServerStore serverStore, ResourceFile file, JimmServerStore.Profile server,
        string label, CancellationToken token)
    {
        if (!ValidPluginFileName(file.Name) || !SupportsPluginServer(file, server))
            throw new InvalidDataException(T("服务器配置已更改，请重新选择。", "The server configuration changed. Choose again.",
                "伺服器設定已變更，請重新選擇。"));
        string folder = serverStore.PluginFolder(server);
        string target = ResourceFiles.Resolve(folder, file.Name);
        if (File.Exists(target) || File.Exists(target + ".disabled") || Directory.Exists(target))
        {
            context.Status(T("服务器已有同名插件，请先在插件管理中处理。",
                "This server already has a plugin with that name. Manage it first.",
                "伺服器已有同名外掛，請先在外掛管理中處理。"), HintKind.Red);
            return;
        }
        string staging = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var transfer = context.Window.TaskProgress();
            transfer.BeginBatch(1);
            await ResourceFiles.Fetch(context.Http, file, staging, token, transfer);
            ResourceFiles.VerifyArchive(staging, Kind.Plugin);
            token.ThrowIfCancellationRequested();
            if (!string.Equals(Path.GetFullPath(serverStore.PluginFolder(server)), Path.GetFullPath(folder),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new IOException(T("服务器配置已更改，请重新选择。", "The server configuration changed. Choose again.",
                    "伺服器設定已變更，請重新選擇。"));
            if (File.Exists(target + ".disabled") || Directory.Exists(target))
                throw new IOException(T("服务器已有同名插件，请先在插件管理中处理。",
                    "This server already has a plugin with that name. Manage it first.",
                    "伺服器已有同名外掛，請先在外掛管理中處理。"));
            File.Move(staging, target);
            transfer.CompleteFile();
            JimmServerStore.NotifyPluginInstalled();
            context.Status(T(label + "成功！", label + " succeeded!", label + "成功！"), HintKind.Green);
        }
        finally { File.Delete(staging); }
    }
}
