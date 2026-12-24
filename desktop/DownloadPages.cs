using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Mirror PageDownloadInstall.ShowMinecraftVersionList, keeping the manifest ID
    // untouched for installation (notably 20w14infinite, displayed as 20w14∞).
    private enum ReleaseGroup { Release, Snapshot, Ancient, April }
    private static ReleaseGroup Classify(GameVersion version)
    {
        if (version.Type == "release") return ReleaseGroup.Release;
        if (version.Type == "special") return ReleaseGroup.April;
        if (version.Type != "snapshot") return ReleaseGroup.Ancient;
        string id = version.Id.ToLowerInvariant();
        if (id is "20w14infinite" or "20w14∞" or "3d shareware v1.34" or "1.rv-pre1" or "15w14a"
            or "2.0" or "22w13oneblockatatime" or "23w13a_or_b" or "24w14potato" or "25w14craftmine"
            or "26w14a" || version.ReleaseTime.UtcDateTime.AddHours(2) is { Month: 4, Day: 1 })
            return ReleaseGroup.April;
        return id.StartsWith("1.", StringComparison.Ordinal) && !id.Contains("combat") && !id.Contains("rc")
            && !id.Contains("experimental") && !id.Contains("pre") ? ReleaseGroup.Release : ReleaseGroup.Snapshot;
    }

    private static string BlockFor(GameVersion version) => Classify(version) switch
    {
        ReleaseGroup.Release => "Blocks/Grass", ReleaseGroup.Snapshot => "Blocks/CommandBlock",
        ReleaseGroup.Ancient => "Blocks/CobbleStone", _ => "Blocks/GoldBlock"
    };

    private void VersionNotes(GameVersion version)
    {
        bool en = ctx.Language == "en-US";
        string prefix = en ? "Java_Edition_" : "Java版";
        string id = version.Id;
        string title = id.ToLowerInvariant() switch
        {
            "3d shareware v1.34" => "3D_Shareware_v1.34",
            "1.rv-pre1" => prefix + "1.RV-Pre1",
            "20w14infinite" => "20w14∞",
            "1.0.0-rc2-2" => prefix + "RC2",
            "b1.9-pre6" => prefix + "Beta_1.9_Prerelease_6",
            "inf-20100618" => prefix + "Infdev_20100618",
            _ when id.StartsWith('b') => prefix + "Beta_" + id[1..].TrimEnd('a', 'b', 'c', 'd', 'e'),
            _ when id.StartsWith('a') => prefix + "Alpha_v" + id[1..].TrimEnd('a', 'b', 'c', 'd', 'e'),
            _ when id.StartsWith('c') => prefix + "Classic_" + id[1..],
            _ => (id.Contains('w') ? "" : prefix) + id.Replace(" Pre-Release ", "-pre")
        };
        ctx.Open((en ? "https://minecraft.wiki/w/" : "https://zh.minecraft.wiki/w/") +
            Uri.EscapeDataString(title.Replace("_experimental-snapshot-", "-exp")));
    }

    private Control Install()
    {
        var host = new Grid();
        var sheet = D.Sheet();
        var main = new ScrollViewer { Content = sheet };
        host.Children.Add(main);
        var versions = new StackPanel { Spacing = 15 };
        var latest = D.Content();
        var title = D.Caption(T("最新版本", "Latest versions", "最新版本"), 14);
        title.FontWeight = FontWeight.SemiBold;
        var filter = new TextBox { PlaceholderText = T("输入版本号", "Filter by version", "輸入版本號"),
            FontSize = 12, Width = 145, MinHeight = 25, Height = 25, Padding = new Thickness(7, 2) };
        string[] names = [T("正式版", "Releases", "正式版"), T("预览版", "Snapshots", "預覽版"),
            T("远古版", "Old versions", "遠古版"), T("愚人节版", "April Fools", "愚人節版")];
        IReadOnlyList<GameVersion> manifest = [];
        bool loading = false;
        var reload = D.Surface(D.Glyph("M15,6 A7,7 0 1 0 15,11 M15,1 L15,6 10,6", 14, 14), () => _ = Reload());
        reload.Width = 30;
        reload.Height = 27;
        ToolTip.SetTip(reload, T("刷新", "Refresh", "重新整理"));
        var header = D.Line("*,Auto,Auto", title, filter, reload);
        header.Margin = new Thickness(15, 0, 8, 0);
        header.Height = 40;
        sheet.Children.Add(D.Card(new StackPanel { Children = { header, latest } }, new Thickness(0)));
        sheet.Children.Add(versions);
        void SelectGame(GameVersion game)
        {
            var detail = InstallOptions(game, () =>
            {
                if (host.Children.Count > 1) host.Children.RemoveAt(1);
                main.IsVisible = true;
            });
            main.IsVisible = false;
            host.Children.Add(detail);
        }
        Control VersionRow(GameVersion v, string? label = null)
        {
            string time = v.ReleaseTime == default ? "" : v.ReleaseTime.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
            var item = D.Item(BlockFor(v), v.Id == "20w14infinite" ? "20w14∞" : v.Id,
                label == null ? time : label + time, () => SelectGame(v));
            item.Height = 42;
            var menu = new StackPanel { Orientation = Orientation.Horizontal, Opacity = 0, VerticalAlignment = VerticalAlignment.Center };
            void Add(string tip, string path, Action action)
            {
                var button = D.Surface(D.Glyph(path, 15, 15), action);
                button.Width = button.Height = 30;
                ToolTip.SetTip(button, tip);
                menu.Children.Add(button);
            }
            void Save(bool server) => _ = Run(async ct =>
            {
                if (await ctx.ChooseFolderAsync() is not { } folder) return;
                string missing = server ? T("此版本未提供官方服务端下载。", "No official server download for this version.", "此版本未提供官方伺服器下載。")
                    : T("此版本未提供客户端下载。", "No client download for this version.", "此版本未提供用戶端下載。");
                var path = await GameEngine.SaveVersionAsync(folder, v.Id, server, missing, ct);
                Report(T("下载完成", "Download complete", "下載完成") + " · " + path);
            });
            Add(T("更新日志", "Changelog", "更新記錄"), "M8,1 A7,7 0 1 0 8.01,1 M8,4 V5 M8,8 V12", () => VersionNotes(v));
            Add(T("另存为", "Save to folder", "另存新檔"), "M8,0 V11 M3,6 8,11 13,6 M1,11 V15 H15 V11", () => Save(false));
            Add(T("下载服务端", "Download server", "下載伺服器"), "M1,1 H15 V6 H1 Z M1,10 H15 V15 H1 Z M4,3 V4 M4,12 V13", () => Save(true));
            var row = D.Line("*,Auto", item, menu);
            void Focus() => menu.Opacity = row.IsPointerOver || row.IsKeyboardFocusWithin ? 1 : 0;
            row.PointerEntered += (_, _) => Focus();
            row.PointerExited += (_, _) => Focus();
            row.GotFocus += (_, _) => Focus();
            row.LostFocus += (_, _) => Focus();
            return row;
        }
        void Render()
        {
            string query = filter.Text?.Trim() ?? "";
            latest.Children.Clear();
            versions.Children.Clear();
            var groups = manifest.Where(v => v.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(v => v.ReleaseTime).ToLookup(Classify);
            var release = groups[ReleaseGroup.Release].FirstOrDefault();
            var snapshot = groups[ReleaseGroup.Snapshot].FirstOrDefault();
            if (release != null) latest.Children.Add(VersionRow(release,
                T("最新正式版，发布于 ", "Latest release, published ", "最新正式版，發佈於 ")));
            if (snapshot != null && (release == null || snapshot.ReleaseTime > release.ReleaseTime))
                latest.Children.Add(VersionRow(snapshot, T("最新预览版，发布于 ", "Latest snapshot, published ", "最新預覽版，發佈於 ")));
            if (latest.Children.Count == 0) latest.Children.Add(groups.Count == 0
                ? D.Caption(T("没有匹配的版本", "No matching versions", "沒有相符的版本"))
                : VersionRow(groups.SelectMany(x => x).First()));
            foreach (var group in Enum.GetValues<ReleaseGroup>())
            {
                var list = groups[group].ToList();
                if (list.Count == 0) continue;
                var card = new D.Fold(names[(int)group], body =>
                    D.Fill(body, list, v => VersionRow(v), T("显示更多", "Show more", "顯示更多")));
                versions.Children.Add(card.View);
                if (query.Length > 0) card.Expand(true);
            }
        }
        async Task Reload()
        {
            if (loading) return;
            loading = true;
            latest.Children.Clear();
            latest.Children.Add(D.Caption(T("正在获取游戏版本列表…", "Loading Minecraft versions…", "正在取得遊戲版本清單…")));
            try
            {
                manifest = await Game.CatalogAsync(closing.Token);
                Render();
            }
            catch (Exception ex)
            {
                latest.Children.Clear();
                latest.Children.Add(Text(ex.Message, 13));
                latest.Children.Add(ActionButton(T("重试", "Retry", "重試"), Reload));
            }
            finally { loading = false; }
        }
        filter.TextChanged += (_, _) => { if (!loading && manifest.Count > 0) Render(); };
        host.Loaded += async (_, _) => { if (manifest.Count == 0) await Reload(); };
        return host;
    }

    private Control InstallOptions(GameVersion game, Action back, string? sourceId = null)
    {
        string mc = game.Id;
        var sheet = D.Sheet();
        sheet.Spacing = 12;
        var scroll = new ScrollViewer { Content = sheet };
        var host = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        host.Children.Add(scroll);
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        var ct = lifetime.Token;
        string? selectedLoader = null, selectedBuild = null;
        ResourceFile? api = null;
        string defaultName = mc;
        var name = new TextBox { Text = sourceId == null ? mc : sourceId + "-custom", FontSize = 15,
            BorderThickness = new Thickness(0), MinHeight = 32 };
        var goBack = D.Surface(D.Glyph("M10,1 L2,9 10,17 M2,9 H20", 17, 15), () =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
            back();
        });
        goBack.Width = 34;
        goBack.Height = 34;
        ToolTip.SetTip(goBack, T("返回", "Back", "返回"));
        var top = D.Line("42,46,*", goBack, D.Icon(BlockFor(game)), name);
        top.Height = 62;
        sheet.Children.Add(D.Card(top, new Thickness(10, 0, 16, 0)));
        if (sourceId != null)
            sheet.Children.Add(D.Card(Text(T("将新建一个实例，原实例及其 Mod、存档保持不变。",
                "A new instance will be created. Existing mods and saves remain in the original instance.",
                "將建立新實例，原實例及其 Mod、存檔保持不變。"), 13)));
        var hint = Text(T("如果不安装 Fabric API，大多数 Mod 都会无法使用！",
            "Most Fabric mods require Fabric API.", "如果不安裝 Fabric API，大多數 Mod 都會無法使用！"), 13);
        hint.Foreground = Brush.Parse("#BC442D");
        var warning = D.Card(hint);
        warning.Background = Brush.Parse("#FFFFEFEB");
        warning.IsVisible = false;
        sheet.Children.Add(warning);
        var loaders = new Dictionary<string, D.Fold>();
        var idle = T("可以添加", "Available", "可以新增");
        var remove = T("取消选择", "Clear selection", "取消選取");
        var more = T("显示更多", "Show more", "顯示更多");
        var fetching = T("正在获取版本列表…", "Loading versions…", "正在取得版本清單…");
        var empty = T("没有可用版本", "No compatible versions", "沒有可用版本");
        D.Fold addApi;
        var apiRows = D.Content();
        bool apiBusy = false, apiReady = false;
        var apiBuilds = new List<ResourceFile>();
        LoaderCards? components = null;
        void Update()
        {
            components!.Sync(selectedLoader, selectedBuild);
            string next = selectedLoader == null ? mc : $"{mc}-{selectedLoader.ToLowerInvariant()}-{selectedBuild}";
            next += components.Suffix;
            if (name.Text == defaultName) name.Text = next;
            defaultName = next;
            foreach (var (loader, card) in loaders)
            {
                card.Detail.Text = selectedLoader == loader ? selectedBuild : idle;
                card.Detail.Foreground = selectedLoader == loader ? Brush.Parse("#2674CB") : D.Grey;
                card.Expand(false);
            }
            addApi.View.IsVisible = selectedLoader == "Fabric";
            addApi.Detail.Text = api?.Version ?? (apiBusy ? fetching : idle);
            addApi.Expand(false);
            warning.IsVisible = selectedLoader == "Fabric" && api == null && !apiBusy;
        }
        void PickApi(ResourceFile? file)
        {
            api = file;
            Update();
        }
        async Task LoadApi()
        {
            if (apiBusy) return;
            apiBusy = true;
            addApi.Detail.Text = fetching;
            warning.IsVisible = false;
            apiRows.Children.Clear();
            apiRows.Children.Add(D.Caption(fetching));
            try
            {
                var project = new Project(Kind.Mod, Source.Modrinth, "P7dR8mSH", "Fabric API", "", "", 0, "", "");
                var files = await new Catalog(ctx).Versions(project, ct);
                ct.ThrowIfCancellationRequested();
                apiBuilds = files.Where(f => f.Supports(mc, "fabric")).ToList();
                apiReady = true;
                apiRows.Children.Clear();
                if (apiBuilds.Count == 0) apiRows.Children.Add(D.Caption(empty));
                else
                {
                    apiRows.Children.Add(D.Item("Blocks/Grass", remove, "", () => PickApi(null)));
                    D.Fill(apiRows, apiBuilds, f => D.Item("Blocks/Fabric", f.Version, f.Published.Split('T')[0], () => PickApi(f)), more);
                    if (selectedLoader == "Fabric") api = apiBuilds.FirstOrDefault(f => f.Channel == "release") ?? apiBuilds[0];
                }
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                apiRows.Children.Clear();
                apiRows.Children.Add(Text(ex.Message, 13));
                apiRows.Children.Add(ActionButton(T("重试", "Retry", "重試"), LoadApi));
            }
            finally
            {
                apiBusy = false;
                addApi.Detail.Text = api?.Version ?? (apiReady && apiBuilds.Count == 0 ? empty : idle);
                warning.IsVisible = selectedLoader == "Fabric" && api == null;
            }
        }
        addApi = new D.Fold("Fabric API", body =>
        {
            apiRows.Margin = new Thickness(0);
            body.Children.Add(apiRows);
        }, "Blocks/Fabric");
        components = new LoaderCards(ctx, mc, Update, ct);
        void Pick(string? loader, string? version)
        {
            if (selectedLoader != loader) api = loader == "Fabric" ? apiBuilds.FirstOrDefault() : null;
            selectedLoader = loader;
            selectedBuild = version;
            Update();
            if (loader == "Fabric" && !apiReady) _ = LoadApi();
        }
        void AddLoader(string kind, string icon)
        {
            async Task Load(StackPanel body)
            {
                body.Children.Clear();
                body.Children.Add(D.Caption(fetching));
                try
                {
                    var items = await Game.LoadersAsync(mc, kind, ct);
                    ct.ThrowIfCancellationRequested();
                    body.Children.Clear();
                    if (items.Count == 0) body.Children.Add(D.Caption(empty));
                    else
                    {
                        body.Children.Add(D.Item("Blocks/Grass", remove, "", () => Pick(null, null)));
                        D.Fill(body, items, build => D.Item(icon, build, "", () => Pick(kind, build)), more);
                    }
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) return;
                    body.Children.Clear();
                    body.Children.Add(Text(ex.Message, 13));
                    body.Children.Add(ActionButton(T("重试", "Retry", "重試"), () => Load(body)));
                }
            }
            var card = new D.Fold(kind, body => _ = Load(body), icon);
            loaders.Add(kind, card);
            sheet.Children.Add(card.View);
        }
        if (Version.TryParse(mc, out _)) AddLoader("Forge", "Blocks/Anvil");
        if (game.ReleaseTime == default ? Version.TryParse(mc, out var parsed) && parsed >= new Version(1, 20, 1)
            : game.ReleaseTime.UtcDateTime >= new DateTime(2023, 6, 11))
            AddLoader("NeoForge", "Blocks/NeoForge");
        if (Version.TryParse(mc, out var mcVersion) ? mcVersion >= new Version(1, 14) : game.ReleaseTime.Year >= 2018)
        {
            AddLoader("Fabric", "Blocks/Fabric");
            sheet.Children.Add(addApi.View);
            AddLoader("Quilt", "Blocks/GrassPath");
        }
        components.AddTo(sheet);
        if (sourceId != null && sourceId == ctx.Version)
        {
            var configured = ResourceFiles.Profile(ctx);
            var loader = loaders.Keys.FirstOrDefault(k => k.Equals(configured.Loader, StringComparison.OrdinalIgnoreCase));
            if (loader != null && configured.LoaderVersion.Length > 0) Pick(loader, configured.LoaderVersion);
            else Update();
        }
        else Update();
        var download = ActionButton(T("开始下载", "Start download", "開始下載"), () => Run(async token =>
        {
            string requested = ResourceFiles.Leaf((name.Text ?? "").Trim());
            string root = ctx.Root;
            string? loader = selectedLoader, build = selectedBuild;
            var addon = api;
            var lite = components.Lite;
            var opt = components.Opt;
            var bridge = components.Bridge;
            bool layered = lite != null || opt != null;
            if (opt != null && loader == "Fabric" && bridge == null)
                throw new InvalidOperationException(T("请先选择兼容的 OptiFabric。", "Select a compatible OptiFabric build.", "請先選取相容的 OptiFabric。"));
            if (loader == "Fabric" && apiBusy)
                throw new InvalidOperationException(T("正在获取 Fabric API，请稍后重试。", "Fabric API is loading. Please wait.", "正在取得 Fabric API，請稍後重試。"));
            var engine = new GameEngine(root);
            string id = mc;
            string parentId = loader == null ? mc : $"{mc}-{loader.ToLowerInvariant()}-{build}";
            if (((layered || sourceId != null) && requested == parentId) ||
                ((layered || sourceId != null || requested != defaultName) && Directory.Exists(ResourceFiles.Resolve(root, "versions/" + requested))))
                throw new IOException(T("实例名称已存在", "Instance name already in use", "實例名稱已存在") + " · " + requested);
            if (opt != null && !await ctx.ConfirmAsync(T(
                "OptiFine 将从 BMCLAPI 下载。该来源没有提供发布者校验值，仅检查文件大小和 JAR 结构。是否继续？",
                "Download OptiFine from BMCLAPI? No publisher digest is available. Only size and JAR structure can be checked.",
                "OptiFine 將從 BMCLAPI 下載。此來源沒有提供發佈者驗證值，僅檢查檔案大小和 JAR 結構。是否繼續？") + "\n" + opt.File)) return;
            if (loader != null && build != null)
                id = await engine.InstallLoaderAsync(mc, loader, build, new Progress<string>(ctx.Status), token);
            else await engine.InstallAsync(mc, new Progress<string>(ctx.Status), token);
            if (requested != id)
            {
                // Keep the downloaded base intact; named instances inherit the verified profile.
                var versions = ResourceFiles.DirectoryFor(root, "versions");
                string dest = ResourceFiles.Resolve(versions, requested);
                string stage = ResourceFiles.TempIn(versions);
                try
                {
                    Directory.CreateDirectory(stage);
                    var metadata = new JsonObject { ["id"] = requested, ["inheritsFrom"] = id, ["type"] = game.Type };
                    if (layered)
                    {
                        Report(T("正在安装附加组件", "Installing components", "正在安裝附加元件") + " · " + requested);
                        await OptComponents.Apply(root, stage, metadata, lite, opt, loader != null || lite != null, token);
                    }
                    foreach (var file in new[] { addon, bridge }.OfType<ResourceFile>())
                        await ResourceFiles.Download(ctx.Http, file, ResourceFiles.DirectoryFor(stage, "mods"), Kind.Mod, token);
                    await File.WriteAllTextAsync(Path.Combine(stage, requested + ".json"), metadata.ToJsonString(), token);
                    token.ThrowIfCancellationRequested();
                    Directory.Move(stage, dest);
                    id = requested;
                }
                finally
                {
                    if (Directory.Exists(stage)) Directory.Delete(stage, true);
                }
            }
            else if (addon != null)
            {
                string mods = ResourceFiles.DirectoryFor(root, $"versions/{id}/mods");
                string dest = ResourceFiles.Resolve(mods, ResourceFiles.Leaf(addon.Name));
                if (!File.Exists(dest)) await ResourceFiles.Download(ctx.Http, addon, mods, Kind.Mod, token);
            }
            if (ctx.Root == root)
            {
                if (addon != null || layered || sourceId != null) ctx.For(id).Isolate = true;
                Activate(id);
            }
            Report(T("安装完成", "Installed", "安裝完成") + " · " + id);
        }), true);
        download.HorizontalAlignment = HorizontalAlignment.Center;
        download.MinWidth = 180;
        download.Margin = new Thickness(0, 0, 0, 15);
        Grid.SetRow(download, 1);
        host.Children.Add(download);
        var move = new TranslateTransform(45, 0);
        host.RenderTransform = move;
        host.Loaded += (_, _) =>
        {
            move.Transitions = new Transitions { new DoubleTransition { Property = TranslateTransform.XProperty,
                Duration = TimeSpan.FromMilliseconds(165), Easing = new CubicEaseOut() } };
            move.X = 0;
        };
        return host;
    }
}
