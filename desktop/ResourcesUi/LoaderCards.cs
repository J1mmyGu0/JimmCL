using Avalonia.Controls;
using JimmCL.Desktop.Game;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

internal sealed class LoaderCards
{
    private readonly DesktopContext app;
    private readonly string game;
    private readonly Action changed;
    private readonly CancellationToken token;
    private readonly D.Fold optCard, fabricCard;
    private readonly D.Fold? liteCard;
    private StackPanel? optRows;
    private List<OptBuild>? optList;
    private bool fetchingOpt, fetchingBridge;
    private string? loader, loaderBuild;
    private List<ResourceFile>? bridges;
    internal LiteBuild? Lite { get; private set; }
    internal OptBuild? Opt { get; private set; }
    internal ResourceFile? Bridge { get; private set; }
    public string Suffix => (Lite == null ? "" : "-LiteLoader") + (Opt == null ? "" : "-OptiFine_" + Opt.Label);
    private string T(string zh, string en, string tw) => app.T(zh, en, tw);
    private string Idle => T("可以添加", "Available", "可以新增");
    private string Empty => T("没有可用版本", "No compatible build", "沒有可用版本");
    private string Loading => T("正在获取版本列表…", "Loading versions…", "正在取得版本清單…");
    private string Remove => T("取消选择", "Clear selection", "取消選取");
    private string More => T("显示更多", "Show more", "顯示更多");

    public LoaderCards(DesktopContext context, string mc, Action refresh, CancellationToken ct)
    {
        app = context;
        game = mc;
        token = ct;
        changed = refresh;
        optCard = new D.Fold("OptiFine", rows => { optRows = rows; _ = LoadOpt(); }, "Blocks/GrassPath");
        fabricCard = new D.Fold("OptiFabric", rows => _ = LoadBridge(rows), "Blocks/OptiFabric");
        if (Version.TryParse(game, out var v) && v >= new Version(1, 7) && v < new Version(1, 13))
            liteCard = new D.Fold("LiteLoader", rows => _ = LoadLite(rows), "Blocks/Egg");
    }

    internal void AddTo(StackPanel sheet)
    {
        sheet.Children.Add(optCard.View);
        sheet.Children.Add(fabricCard.View);
        if (liteCard != null) sheet.Children.Add(liteCard.View);
    }

    internal void Sync(string? selected, string? build)
    {
        bool different = loader != selected || loaderBuild != build;
        loader = selected;
        loaderBuild = build;
        if (selected is not (null or "Forge")) Lite = null;
        if (Opt?.Allows(loader, build) != true) Opt = null;
        if (Opt == null || loader != "Fabric") Bridge = null;
        if (liteCard != null)
        {
            liteCard.View.IsVisible = selected is null or "Forge";
            liteCard.Detail.Text = Lite?.Version ?? Idle;
            liteCard.Expand(false);
        }
        optCard.Detail.Text = Opt?.Label ?? (Blocked() ?? Idle);
        optCard.Expand(false);
        fabricCard.View.IsVisible = Opt != null && loader == "Fabric";
        fabricCard.Detail.Text = Bridge?.Version ?? (fetchingBridge ? Loading : T("请选择匹配版本", "Select a compatible build", "請選取相符版本"));
        fabricCard.Expand(false);
        if (different && optRows != null) _ = LoadOpt();
    }

    private string? Blocked()
    {
        if (!Version.TryParse(game, out var version) || version < new Version(1, 7)) return Empty;
        if (loader is "NeoForge" or "Quilt") return T("与当前加载器不兼容", "Incompatible loader", "與目前載入器不相容");
        if (loader == "Forge" && version >= new Version(1, 13) && version <= new Version(1, 14, 3))
            return T("与 Forge 不兼容", "Incompatible with Forge", "與 Forge 不相容");
        if (loader == "Fabric" && version > new Version(1, 20, 4))
            return T("与 Fabric 不兼容", "Incompatible with Fabric", "與 Fabric 不相容");
        if (loader == "Fabric" && version < new Version(1, 16))
            return T("此版本需要 OptiFabric Origins", "Requires OptiFabric Origins", "此版本需要 OptiFabric Origins");
        if (loader == null && version >= new Version(1, 14))
            return T("请先选择兼容的加载器", "Choose a compatible loader first", "請先選取相容的載入器");
        return null;
    }

    private static Button Button(string title, Action action)
    {
        var button = new Button { Content = title };
        button.Click += (_, _) => action();
        return button;
    }

    private void Error(StackPanel body, Exception ex, Action retry)
    {
        if (token.IsCancellationRequested) return;
        body.Children.Clear();
        body.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        body.Children.Add(Button(T("重试", "Retry", "重試"), retry));
    }

    private async Task LoadOpt()
    {
        if (optRows == null || fetchingOpt) return;
        fetchingOpt = true;
        try
        {
            optRows.Children.Clear();
            if (Blocked() == null)
            {
                optRows.Children.Add(D.Caption(Loading));
                optList ??= await OptComponents.OptList(game, token);
                token.ThrowIfCancellationRequested();
                optRows.Children.Clear();
            }
            if (Blocked() is string reason)
            {
                optRows.Children.Add(D.Caption(reason));
                if (loader == null && Version.TryParse(game, out var mc) && mc >= new Version(1, 14))
                {
                    optRows.Children.Add(new TextBlock
                    {
                        Text = T("单独安装需要运行 OptiFine 官方安装器。安装到当前游戏目录后，刷新实例列表即可。",
                            "For standalone use, install OptiFine with its official installer in the current game folder, then refresh the instance list.",
                            "單獨安裝需要執行 OptiFine 官方安裝程式。安裝到目前遊戲目錄後，重新整理實例清單即可。"),
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Avalonia.Thickness(0, 7)
                    });
                    optRows.Children.Add(Button(T("打开 OptiFine 官网", "Open OptiFine", "開啟 OptiFine 官網"),
                        () => app.Open("https://optifine.net/downloads")));
                }
                return;
            }
            var builds = optList!.Where(x => x.Allows(loader, loaderBuild)).ToArray();
            if (builds.Length == 0)
            {
                string[] required = optList!.Select(x => x.Forge).Where(x => x is not ("N/A" or "")).Distinct().ToArray();
                optRows.Children.Add(D.Caption(Empty + (loader == "Forge" && required.Length > 0 ? " · Forge " + string.Join(", ", required) : "")));
                return;
            }
            optRows.Children.Add(D.Item("Blocks/Grass", Remove, "", () => { Opt = null; Bridge = null; changed(); }));
            D.Fill(optRows, builds, item => D.Item("Blocks/GrassPath", item.Label,
                item.Forge is "N/A" or "" ? "OptiFine" : "Forge " + item.Forge, () =>
                {
                    Opt = item;
                    if (loader == "Fabric") Bridge = bridges?.FirstOrDefault();
                    changed();
                    if (loader == "Fabric" && Bridge == null) fabricCard.Expand(true);
                }), More);
        }
        catch (Exception ex) { Error(optRows, ex, () => _ = LoadOpt()); }
        finally { fetchingOpt = false; }
    }

    private async Task LoadBridge(StackPanel body)
    {
        if (fetchingBridge) return;
        fetchingBridge = true;
        body.Children.Clear();
        body.Children.Add(D.Caption(Loading));
        try
        {
            await app.LoadCatalogKeysAsync();
            if (string.IsNullOrWhiteSpace(app.CurseForgeKey))
                throw new InvalidOperationException(T("下载 OptiFabric 需要先在设置中填写 CurseForge API 密钥。",
                    "Set a CurseForge API key in Settings to download OptiFabric.",
                    "下載 OptiFabric 需要先在設定中填寫 CurseForge API 金鑰。"));
            var project = new Project(Kind.Mod, Source.CurseForge, "322385", "OptiFabric", "", "", 0, "", "");
            var files = await new Catalog(app).Versions(project, token);
            token.ThrowIfCancellationRequested();
            bridges = files.Where(x => x.Games.Contains(game) && x.Hash.Length == 40 && x.Url.StartsWith("https://")
                 && x.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)).ToList();
            body.Children.Clear();
            if (bridges.Count == 0) { body.Children.Add(D.Caption(Empty)); return; }
            D.Fill(body, bridges, item => D.Item("Blocks/OptiFabric", item.Version, item.Published.Split('T')[0],
                () => { Bridge = item; changed(); }), More);
            if (loader == "Fabric" && Opt != null)
            {
                Bridge = bridges[0];
                changed();
            }
        }
        catch (Exception ex) { Error(body, ex, () => _ = LoadBridge(body)); }
        finally { fetchingBridge = false; }
    }

    private async Task LoadLite(StackPanel body)
    {
        body.Children.Clear();
        body.Children.Add(D.Caption(Loading));
        try
        {
            var lite = await OptComponents.Lite(game, token);
            token.ThrowIfCancellationRequested();
            body.Children.Clear();
            if (lite == null) { body.Children.Add(D.Caption(Empty)); return; }
            body.Children.Add(D.Item("Blocks/Grass", Remove, "", () => { Lite = null; changed(); }));
            body.Children.Add(D.Item("Blocks/Egg", lite.Version, lite.File, () => { Lite = lite; changed(); }));
        }
        catch (Exception ex) { Error(body, ex, () => _ = LoadLite(body)); }
    }
}
