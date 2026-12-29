using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Collections.Concurrent;
using System.Diagnostics;
using JimmCL.Desktop.Multiplayer.Engine;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages(DesktopContext context)
{
    private readonly Catalog catalog = new(context);
    private readonly Func<Query, int, CancellationToken, Task<HitPage>>? searchProvider;
    private readonly Func<Project, CancellationToken, Task<List<ResourceFile>>>? versionProvider;

    internal ResourcePages(DesktopContext context, Func<Query, int, CancellationToken, Task<HitPage>> search,
        Func<Project, CancellationToken, Task<List<ResourceFile>>> versions) : this(context)
    {
        searchProvider = search;
        versionProvider = versions;
    }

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

    private static MyCard Card(Control content) => DownloadStyle.Card(content);

    // Decoded Builder icons live for the whole process; the raw bytes are also cached on disk
    // by BuilderApi, so reopening the launcher or repeating a search shows icons immediately.
    private static readonly ConcurrentDictionary<string, Bitmap> BuilderIcons = new();

    private Control WithIcon(Project project, Control content)
    {
        if (!Uri.TryCreate(project.Icon, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == "https" || (uri.Scheme == "http" && uri.Host.Equals(BuilderApi.Host, StringComparison.OrdinalIgnoreCase))) ||
            !uri.IsDefaultPort || uri.UserInfo.Length > 0 || uri.Host is not
                ("cdn.modrinth.com" or "media.forgecdn.net" or "mediafilez.forgecdn.net" or "www.ddmine.qd.je")) return content;
        bool builder = uri.Host.Equals(BuilderApi.Host, StringComparison.OrdinalIgnoreCase);
        string iconKey = uri.AbsoluteUri;
        var icon = new Image { Width = 58, Height = 58, VerticalAlignment = VerticalAlignment.Top };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("74,*") };
        grid.Children.Add(icon);
        grid.Children.Add(content);
        Grid.SetColumn(content, 1);
        if (builder && BuilderIcons.TryGetValue(iconKey, out var ready))
        {
            icon.Source = ready;
            return grid;
        }
        // Builder 服务器单张图标约 3–6 秒，先用默认图标占位，避免列表出现空白块。
        if (builder) DownloadStyle.SetIcon(icon, "Icons/NoIcon");
        CancellationTokenSource? pending = null;
        bool ownsBitmap = false;
        icon.AttachedToVisualTree += async (_, _) =>
        {
            if (builder && BuilderIcons.TryGetValue(iconKey, out var cachedIcon))
            {
                icon.Source = cachedIcon;
                return;
            }
            using var request = new CancellationTokenSource(TimeSpan.FromSeconds(builder ? 45 : 12));
            pending = request;
            try
            {
                byte[]? bytes;
                if (builder)
                {
                    bytes = await BuilderApi.GetImageAsync(uri, context.Data, request.Token);
                }
                else
                {
                    using var reply = await context.Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, request.Token);
                    if (!reply.IsSuccessStatusCode || reply.Content.Headers.ContentLength > 2097152) return;
                    await reply.Content.LoadIntoBufferAsync(2097152).WaitAsync(request.Token);
                    bytes = await reply.Content.ReadAsByteArrayAsync(request.Token);
                }
                if (bytes is null || bytes.Length == 0)
                {
                    if (builder) DownloadStyle.SetIcon(icon, "Icons/NoIcon");
                    return;
                }
                var bitmap = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(bytes);
                    return Bitmap.DecodeToWidth(stream, 116);
                }, request.Token);
                if (request.IsCancellationRequested)
                {
                    bitmap.Dispose();
                    return;
                }
                if (builder && BuilderIcons.Count < 256)
                {
                    BuilderIcons[iconKey] = bitmap;
                    ownsBitmap = false;
                }
                else ownsBitmap = true;
                icon.Source = bitmap;
            }
            catch (Exception) { } // A thumbnail failure should leave the project usable.
            finally { if (pending == request) pending = null; }
        };
        icon.DetachedFromVisualTree += (_, _) =>
        {
            pending?.Cancel();
            var old = icon.Source as Bitmap;
            icon.Source = null;
            if (ownsBitmap) old?.Dispose();
            ownsBitmap = false;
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
        public string Describe(Exception ex) => Explain(ex);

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
                app.Status(message, HintKind.Red);
            }
            finally
            {
                Activity.IsVisible = false;
                running = null;
            }
        }
    }

    public Control Browse() => Browse(Kind.Mod);
    public Control PacksPage() => Browse(Kind.Modpack);
    public Control DataPacks() => Browse(Kind.Datapack);
    public Control ResourcePacks() => Browse(Kind.Resourcepack);
    public Control Shaders() => Browse(Kind.Shader);
    public Control Worlds() => Browse(Kind.World);
    public Control Plugins() => Browse(Kind.Plugin);

    private void ShowExport()
    {
        var work = new Work(context);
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
        var export = ActionButton(T("选择保存位置", "Choose destination", "選擇儲存位置"), () => work.Run(async ct =>
        {
            string[] folders = enabled.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToArray();
            var options = new PackExport(title.Text ?? context.Version, version.Text ?? "", folders,
                gameOptions.IsChecked == true, worlds.IsChecked == true, offline.IsChecked == true);
            if (await context.ChooseFolderAsync() is { } path)
            {
                ct.ThrowIfCancellationRequested();
                await context.Window.Run(job => new Packs(context, catalog).Export(path, options, job));
            }
        }));
        var form = Card(Column(Row(Label(T("导出整合包", "Export pack", "匯出整合包") + " · .mrpack", 17, true)),
            Row(title, version), Row(enabled.Values.Cast<Control>().ToArray()), gameOptions, worlds, offline,
            Label(T("默认使用 Modrinth 下载链接，未收录的文件会直接打包。",
                "By default, use Modrinth download links and include unmatched files directly.",
                "預設使用 Modrinth 下載連結，未收錄的檔案會直接打包。")), Row(export), work.Activity, work.Message));
        var sheet = DownloadStyle.Sheet();
        sheet.Children.Add(form);
        context.ShowDetail(T("导出整合包", "Export pack", "匯出整合包"), new ScrollViewer { Content = sheet });
    }

    private async Task Install(Project project, ResourceFile file, CancellationToken ct)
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
                    var path = await ResourceFiles.Download(context.Http, file, staging, project.Kind, ct, context.Window.TaskProgress());
                    if (project.Kind == Kind.World) context.Status(await Packs.InstallWorld(path, instance, ct), HintKind.Green);
                    else await new Packs(context, catalog).Install(path, ct);
                }
                finally { Directory.Delete(staging, true); }
                return;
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
