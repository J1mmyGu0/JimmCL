using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Diagnostics;
using JimmCL.Desktop.Multiplayer.Engine;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages(DesktopContext context)
{
    private readonly Catalog catalog = new(context);
    private string T(string zh, string en, string tw) => context.T(zh, en, tw);

    private static TextBlock Label(string text, double size = 14, bool bold = false) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };

    private static Button ActionButton(string title, Action action)
    {
        var button = new Button { Content = title, Margin = new Thickness(0, 0, 6, 6), MinHeight = 34 };
        button.Click += (_, _) => action();
        return button;
    }

    private static WrapPanel Row(params Control[] children)
    {
        var row = new WrapPanel();
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static StackPanel Column(params Control[] children)
    {
        var column = new StackPanel { Spacing = 8 };
        foreach (var child in children) column.Children.Add(child);
        return column;
    }

    private static ComboBox Select(string[] choices, int index = 0) => new()
    {
        ItemsSource = choices, SelectedIndex = index, MinWidth = 124, Margin = new Thickness(0, 0, 6, 6)
    };

    private static TextBox Input(string hint, double width = 150, string value = "") => new()
    {
        PlaceholderText = hint, Text = value, Width = width, Margin = new Thickness(0, 0, 6, 6)
    };

    private static Border Card(Control content) => new()
    {
        Child = content, Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(9),
        BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(55, 85, 137, 189))
    };

    private Control WithIcon(Project project, Control content)
    {
        if (!Uri.TryCreate(project.Icon, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo.Length > 0 || uri.Host is not
                ("cdn.modrinth.com" or "media.forgecdn.net" or "mediafilez.forgecdn.net" or "www.ddmine.qd.je")) return content;
        var icon = new Image { Width = 58, Height = 58, VerticalAlignment = VerticalAlignment.Top };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("74,*") };
        grid.Children.Add(icon);
        grid.Children.Add(content);
        Grid.SetColumn(content, 1);
        CancellationTokenSource? pending = null;
        icon.AttachedToVisualTree += async (_, _) =>
        {
            using var request = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            pending = request;
            try
            {
                using var reply = await context.Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, request.Token);
                if (!reply.IsSuccessStatusCode || reply.Content.Headers.ContentLength > 2097152) return;
                await reply.Content.LoadIntoBufferAsync(2097152).WaitAsync(request.Token);
                var bytes = await reply.Content.ReadAsByteArrayAsync(request.Token);
                var bitmap = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(bytes);
                    return Bitmap.DecodeToWidth(stream, 116);
                }, request.Token);
                if (request.IsCancellationRequested) bitmap.Dispose();
                else icon.Source = bitmap;
            }
            catch (Exception) { } // A thumbnail failure should leave the project usable.
            finally { if (pending == request) pending = null; }
        };
        icon.DetachedFromVisualTree += (_, _) =>
        {
            pending?.Cancel();
            var old = icon.Source as Bitmap;
            icon.Source = null;
            old?.Dispose();
        };
        return grid;
    }

    private static Grid Page(Control header, Control body)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var scroll = new ScrollViewer { Content = body };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(header);
        grid.Children.Add(scroll);
        return grid;
    }

    private sealed class Work(DesktopContext app)
    {
        private CancellationTokenSource? running;
        public readonly TextBlock Message = Label("");
        public readonly ProgressBar Activity = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };

        public void Cancel() => running?.Cancel();

        private string Explain(Exception ex)
        {
            if (ex is HttpRequestException http)
            {
                if (http.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                    return app.T("资源服务拒绝了请求，请检查 API 密钥和项目分发权限。", "Access denied. Check the API key and distribution permissions.",
                        "資源服務拒絕了請求，請檢查 API 金鑰和專案散佈權限。");
                return app.T("下载失败", "Download failed", "下載失敗") + " · " + http.Message;
            }
            if (ex is OperationCanceledException)
                return app.T("请求超时，请稍后重试。", "Request timed out. Try again later.", "請求逾時，請稍後重試。");
            int i = ex.Message.IndexOf(": ", StringComparison.Ordinal);
            var (prefix, remainder) = i > 0
                ? (ex.Message[..i], ex.Message[i..]) : (ex.Message, "");
            return (prefix switch
            {
                "File exists" => app.T("文件已存在", prefix, "檔案已存在"),
                "No HTTPS download" => app.T("未提供 HTTPS 下载地址", prefix, "未提供 HTTPS 下載網址"),
                "Missing file checksum" => app.T("缺少文件校验值", prefix, "缺少檔案驗證值"),
                "File verification failed" => app.T("文件校验失败", prefix, "檔案驗證失敗"),
                "Invalid resource filename" => app.T("无效的资源文件名", prefix, "無效的資源檔名"),
                "Missing level.dat" => app.T("未找到世界文件 level.dat", prefix, "找不到世界檔案 level.dat"),
                "Multiple worlds in archive" => app.T("压缩包中有多个世界", prefix, "壓縮檔中有多個世界"),
                "Invalid archive" => app.T("文件不是有效的压缩包", prefix, "無效的壓縮檔"),
                "Unsupported pack path" => app.T("整合包中有不支持的文件路径", prefix, "整合包中有不支援的檔案路徑"),
                "Missing plugin.yml or paper-plugin.yml" => app.T("缺少 plugin.yml 或 paper-plugin.yml", prefix, "缺少 plugin.yml 或 paper-plugin.yml"),
                "Cannot identify installed loader version" => app.T("无法识别已安装的加载器版本", prefix, "無法識別已安裝的載入器版本"),
                "Invalid Minecraft dependencies" => app.T("游戏或加载器版本无效", prefix, "遊戲或載入器版本無效"),
                "Unsupported loader" => app.T("暂不支持此加载器", prefix, "暫不支援此載入器"),
                "Unsupported add-on" => app.T("暂不支持此附加组件", prefix, "暫不支援此附加元件"),
                _ => prefix
            }) + remainder;
        }

        public async void Run(Func<CancellationToken, Task> action)
        {
            if (running != null) return;
            using var source = new CancellationTokenSource();
            running = source;
            Activity.IsVisible = true;
            Message.Text = "";
            try { await action(source.Token); }
            catch (OperationCanceledException) when (source.IsCancellationRequested)
            {
                Message.Text = app.T("已取消", "Canceled", "已取消");
            }
            catch (Exception ex)
            {
                string message = Explain(ex);
                Message.Text = message;
                app.Status(message);
            }
            finally
            {
                Activity.IsVisible = false;
                running = null;
            }
        }
    }

    public Control Browse()
    {
        var work = new Work(context);
        var source = Select([T("全部来源", "All sources", "全部來源"), "Modrinth", "CurseForge", T("构筑者", "Builder", "構築者")]);
        var kind = Select(["Mod", T("整合包", "Modpacks", "整合包"), T("资源包", "Resource packs", "資源包"),
            T("光影", "Shaders", "光影"), T("数据包", "Data packs", "資料包"), T("世界", "Worlds", "世界"),
            T("服务端插件", "Server plugins", "伺服器插件")]);
        var search = Input(T("名称或关键词", "Search projects", "名稱或關鍵字"), 225);
        var game = Input(T("游戏版本", "Game version", "遊戲版本"), 120);
        string[] loaders = [T("全部加载器", "All loaders", "全部載入器"), "Fabric", "Forge", "NeoForge", "Quilt", "Paper", "Spigot", "Bukkit", "Purpur", "Folia"];
        var loader = Select(loaders);
        var category = Input(T("类别 ID / 标签", "Category ID / tag", "類別 ID / 標籤"));
        var results = Column();
        var detail = Column();
        var container = new ContentControl { Content = results, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var pager = new WrapPanel();
        Query? previous = null;
        int page = 0;

        void MatchProfile()
        {
            var profile = ResourceFiles.Profile(context);
            game.Text = profile.Game;
            loader.SelectedIndex = Math.Max(0, Array.FindIndex(loaders, x => x.Equals(profile.Loader, StringComparison.OrdinalIgnoreCase)));
        }

        void ShowExport()
        {
            var title = Input(T("整合包名称", "Pack name", "整合包名稱"), 260, context.Version);
            var version = Input(T("整合包版本", "Pack version", "整合包版本"), 140, "1.0.0");
            var enabled = new Dictionary<string, string>
            {
                ["mods"] = "Mod", ["resourcepacks"] = T("资源包", "Resource packs", "資源包"),
                ["shaderpacks"] = T("光影", "Shaders", "光影"), ["datapacks"] = T("数据包", "Data packs", "資料包")
            }.ToDictionary(pair => pair.Key, pair => new CheckBox { Content = pair.Value, IsChecked = true, Margin = new Thickness(0, 0, 16, 4) });
            var gameOptions = new CheckBox { Content = T("游戏设置", "Game options", "遊戲設定") };
            var worlds = new CheckBox { Content = T("所有世界存档（包含玩家数据）", "All worlds, including player data", "所有世界存檔（包含玩家資料）") };
            var offline = new CheckBox { Content = T("包含所有资源文件，便于离线安装", "Bundle all resource files for offline installation", "包含所有資源檔案，方便離線安裝") };
            var back = ActionButton(T("返回列表", "Back to results", "返回列表"), () =>
            {
                container.Content = results;
                pager.IsVisible = true;
            });
            var export = ActionButton(T("选择保存位置", "Choose destination", "選擇儲存位置"), () => work.Run(async ct =>
            {
                string[] folders = enabled.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToArray();
                var options = new PackExport(title.Text ?? context.Version, version.Text ?? "", folders,
                    gameOptions.IsChecked == true, worlds.IsChecked == true, offline.IsChecked == true);
                if (await context.ChooseFolderAsync() is { } path)
                    await new Packs(context, catalog).Export(path, options, ct);
            }));
            pager.IsVisible = false;
            container.Content = Card(Column(Row(back, Label(T("导出整合包", "Export pack", "匯出整合包") + " · .mrpack", 17, true)),
                Row(title, version), Row(enabled.Values.Cast<Control>().ToArray()), gameOptions, worlds, offline,
                Label(T("默认使用 Modrinth 下载链接，未收录的文件会直接打包。",
                    "By default, use Modrinth download links and include unmatched files directly.",
                    "預設使用 Modrinth 下載連結，未收錄的檔案會直接打包。")), Row(export)));
        }

        void Search(int index, bool usePrevious = false) => work.Run(async ct =>
        {
            var query = usePrevious && previous != null ? previous :
                new Query((Kind)kind.SelectedIndex, (Source)source.SelectedIndex, search.Text?.Trim() ?? "",
                    game.Text?.Trim() ?? "", loader.SelectedIndex > 0 ? loaders[loader.SelectedIndex] : "", category.Text?.Trim() ?? "");
            var found = await catalog.SearchAsync(query, index, ct);
            previous = query;
            page = index;
            container.Content = results;
            results.Children.Clear();
            pager.Children.Clear();
            work.Message.Text = string.Join("\n", found.Errors);
            foreach (var project in found.Projects)
            {
                var info = Column(Label(project.Name, 17, true), Label(project.Description),
                    Row(ActionButton(T("查看版本", "Versions", "查看版本"), () => ShowProject(project)),
                        Label($"{project.Source}   {project.Author}   ↓ {project.Downloads:N0}", 12)));
                results.Children.Add(Card(WithIcon(project, info)));
            }
            if (found.Projects.Count == 0)
                results.Children.Add(Label(T("未找到匹配的项目", "No matching projects", "沒有符合的專案")));
            if (page > 0) pager.Children.Add(ActionButton(T("上一页", "Previous", "上一頁"), () => Search(page - 1, true)));
            pager.Children.Add(Label($"  {page + 1}   "));
            if (found.HasMore) pager.Children.Add(ActionButton(T("下一页", "Next", "下一頁"), () => Search(page + 1, true)));
            pager.IsVisible = true;
        });

        void ShowProject(Project project) => work.Run(async ct =>
        {
            var versions = await catalog.Versions(project, ct);
            detail.Children.Clear();
            pager.IsVisible = false;
            var back = ActionButton(T("返回列表", "Back to results", "返回列表"), () =>
            {
                container.Content = results;
                pager.IsVisible = true;
                work.Message.Text = "";
            });
            var website = ActionButton(T("项目主页", "Project page", "專案首頁"), () => work.Run(token =>
            {
                if (Uri.TryCreate(project.Url, UriKind.Absolute, out var uri) && uri.Scheme == "https")
                    Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return Task.CompletedTask;
            }));
            var title = Row(back, website, Label(project.Name, 18, true));
            if (project.WikiId > 0) title.Children.Add(ActionButton(T("MC 百科", "MCMod Wiki", "MC 百科"), () =>
                work.Run(_ =>
                {
                    Process.Start(new ProcessStartInfo($"https://www.mcmod.cn/class/{project.WikiId}.html") { UseShellExecute = true });
                    return Task.CompletedTask;
                })));
            detail.Children.Add(title);
            detail.Children.Add(Label(project.Description));
            var servers = new JimmServerStore(Path.Combine(context.Data, "Servers"));
            List<JimmServerStore.Profile> profiles = project.Kind == Kind.Plugin ? servers.PluginServers() : [];
            var target = Select([T("选择其他目录", "Choose another folder", "選擇其他目錄"),
                .. profiles.Select(s => $"{s.Name} · {s.Core} {s.Version}")], profiles.FirstOrDefault()?.LastStartedUtc != null ? 1 : 0);
            if (profiles.Count > 0)
                detail.Children.Add(Row(Label(T("目标服务器  ", "Server  ", "目標伺服器  ")), target));
            var compatible = new CheckBox { Content = T("仅显示符合上方筛选的版本", "Match version and loader", "僅顯示符合上方篩選的版本"),
                IsChecked = game.Text?.Length > 0 || loader.SelectedIndex > 0 };
            detail.Children.Add(compatible);
            var releases = Column();
            detail.Children.Add(releases);

            void Render()
            {
                string filter = game.Text?.Trim() ?? "";
                string platform = loader.SelectedIndex > 0 ? loaders[loader.SelectedIndex] : "";
                bool filterLoader = project.Kind is Kind.Mod or Kind.Modpack or Kind.Plugin;
                var rows = versions.Where(v => compatible.IsChecked != true || v.Supports(filter, filterLoader ? platform : "")).ToArray();
                releases.Children.Clear();
                if (rows.Length == 0) releases.Children.Add(Label(T("没有符合条件的文件", "No matching files", "沒有符合條件的檔案")));
                int cursor = 0;
                void More()
                {
                    foreach (var file in rows.Skip(cursor).Take(25))
                    {
                        string meta = $"{file.Channel}    {file.Published.Split('T')[0]}    {file.Size / 1048576d:N2} MiB";
                        var actions = Row(
                            ActionButton(T("安装", "Install", "安裝"), () => work.Run(token =>
                                Install(project, file, token, target.SelectedIndex > 0 ? profiles[target.SelectedIndex - 1] : null))),
                            ActionButton(T("另存为", "Save to folder", "另存新檔"), () => work.Run(async token =>
                            {
                                if (await context.ChooseFolderAsync() is { } dest)
                                    context.Status(await ResourceFiles.Download(context.Http, file, dest, project.Kind, token));
                            })));
                        if (file.Required.Length > 0)
                        {
                            actions.Children.Add(ActionButton(T("查看前置", "Dependencies", "查看前置"), () => work.Run(async token =>
                            {
                                foreach (var id in file.Required.Distinct())
                                {
                                    var dependency = await catalog.GetProject(project.Source, id, token);
                                    actions.Children.Add(ActionButton(dependency.Name, () => ShowProject(dependency)));
                                }
                            })));
                        }
                        releases.Children.Add(Card(Column(Label(file.Name, 15, true), Label(meta, 12),
                            Label(string.Join(", ", file.Games) + "   " + string.Join(", ", file.Loaders), 12), actions)));
                    }
                    cursor += 25;
                    if (cursor < rows.Length)
                    {
                        Button? next = null;
                        next = ActionButton(T("显示更多", "Show more", "顯示更多"), () =>
                        {
                            releases.Children.Remove(next!);
                            More();
                        });
                        releases.Children.Add(next);
                    }
                }
                More();
            }
            compatible.IsCheckedChanged += (_, _) => Render();
            Render();
            container.Content = detail;
        });

        search.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Search(0); };
        results.Children.Add(Label(T("选择资源类型并输入关键词，或直接搜索热门项目。", "Search by keyword or leave it blank to browse popular projects.", "選擇資源類型並輸入關鍵字，或直接搜尋熱門專案。")));
        var top = Column(Row(kind, source, search, ActionButton(T("搜索", "Search", "搜尋"), () => Search(0)),
                ActionButton(T("取消", "Cancel", "取消"), work.Cancel)),
            Row(game, loader, category, ActionButton(T("匹配实例", "Use instance", "符合實例"), MatchProfile)),
            Row(ActionButton(T("导入整合包", "Import pack", "匯入整合包"), () => work.Run(async ct =>
            {
                if (await context.ChooseFileAsync() is { } path)
                    await new Packs(context, catalog).Install(path, ct);
            })), ActionButton(T("导出整合包", "Export pack", "匯出整合包"), ShowExport),
            ActionButton(T("导入世界", "Import world", "匯入世界"), () => work.Run(async ct =>
            {
                if (await context.ChooseFileAsync() is { } path)
                    context.Status(await Packs.InstallWorld(path, context.Instance, ct));
            }))),
            work.Activity, work.Message, pager);
        var view = Page(top, container);
        view.DetachedFromVisualTree += (_, _) => work.Cancel();
        return view;
    }

    private async Task Install(Project project, ResourceFile file, CancellationToken ct, JimmServerStore.Profile? server)
    {
        string instance = context.Instance;
        string? dest;
        switch (project.Kind)
        {
            case Kind.Modpack:
            case Kind.World:
                string staging = Directory.CreateTempSubdirectory("JimmCL-pack-").FullName;
                try
                {
                    var path = await ResourceFiles.Download(context.Http, file, staging, project.Kind, ct);
                    if (project.Kind == Kind.World) context.Status(await Packs.InstallWorld(path, instance, ct));
                    else await new Packs(context, catalog).Install(path, ct);
                }
                finally { Directory.Delete(staging, true); }
                return;
            case Kind.Plugin:
                if (server != null)
                {
                    if (file.Games.Length > 0 && !file.Games.Contains(server.Version) &&
                        !await context.ConfirmAsync(T("插件未标明兼容此服务器版本，仍然安装？", "This server version is not listed. Install anyway?",
                            "外掛未標示相容此伺服器版本，仍要安裝？") + "\n" + server.Name + " · " + server.Version)) return;
                    dest = new JimmServerStore(Path.Combine(context.Data, "Servers")).PluginFolder(server);
                    break;
                }
                context.Status(T("选择服务端目录或 plugins 文件夹", "Choose a server or plugins folder", "選擇伺服器目錄或 plugins 資料夾"));
                dest = await context.ChooseFolderAsync();
                if (dest == null) return;
                if (!new DirectoryInfo(dest).Name.Equals("plugins", StringComparison.OrdinalIgnoreCase))
                    dest = ResourceFiles.DirectoryFor(dest, "plugins");
                break;
            case Kind.Datapack:
                context.Status(T("选择世界文件夹", "Select a world folder", "選擇世界資料夾"));
                dest = await context.ChooseFolderAsync();
                if (dest == null) return;
                if (!File.Exists(Path.Combine(dest, "level.dat"))) throw new InvalidDataException("Missing level.dat");
                dest = ResourceFiles.DirectoryFor(dest, "datapacks");
                break;
            default:
                dest = ResourceFiles.DirectoryFor(instance, project.Kind switch
                {
                    Kind.Mod => "mods", Kind.Shader => "shaderpacks", Kind.Resourcepack => "resourcepacks",
                    _ => throw new ArgumentOutOfRangeException()
                });
                break;
        }
        if (!await context.ConfirmAsync(T("安装至", "Install to", "安裝至") + "\n" + Path.Combine(dest, ResourceFiles.Leaf(file.Name)))) return;
        context.Status(await ResourceFiles.Download(context.Http, file, dest, project.Kind, ct));
    }
}
