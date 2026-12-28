using Avalonia.Controls;
using JimmCL.Desktop.Game;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

// Per-card compatibility, selected/error/"可以添加" header state, disabled
// expansion and independent header clear are adapted from WPF
// PageDownloadInstall.xaml(.vb) (Load*GetError/ReloadSelected) and
// PCL-Community/PCL-CE InstallLoaderSelector.cs (GetCardError/RefreshCard).
// Only Port's three add-on cards are kept; CE's extra loaders and
// NeoForge+OptiFine policy are intentionally not imported. Lists load lazily,
// matching Port's existing backend, but loaded/empty states feed real errors.
internal sealed class LoaderCards
{
    private readonly DesktopContext app;
    private readonly string game;
    private readonly int gameDrop;
    private readonly Action changed;
    private readonly CancellationToken token;
    private readonly D.Fold optCard, fabricCard;
    private readonly D.Fold? liteCard;
    private StackPanel? optRows, fabricRows, liteRows;
    private List<OptBuild>? optList;
    private List<ResourceFile>? bridges;
    private LiteBuild? liteChoice;
    private bool fetchingOpt, fetchingBridge, fetchingLite, liteLoaded;
    private string? bridgeError;
    private bool autoBridge;
    private string? loader, loaderBuild;
    internal LiteBuild? Lite { get; private set; }
    internal OptBuild? Opt { get; private set; }
    internal ResourceFile? Bridge { get; private set; }
    public string Suffix => (Lite == null ? "" : "-LiteLoader") + (Opt == null ? "" : "-OptiFine_" + Opt.Label);
    private string T(string zh, string en, string tw) => app.T(zh, en, tw);
    private string Idle => T("可以添加", "Available", "可以新增");
    private string Empty => T("没有可用版本", "No compatible build", "沒有可用版本");
    private string Loading => T("正在获取版本列表…", "Loading versions…", "正在取得版本清單…");
    private string ClearTip => T("取消安装", "Clear selection", "取消安裝");
    private string Incompatible(string name) =>
        T($"与 {name} 不兼容", $"Incompatible with {name}", $"與 {name} 不相容");

    public LoaderCards(DesktopContext context, string mc, Action refresh, CancellationToken ct, int drop = 0, bool editing = false)
    {
        app = context;
        game = mc;
        gameDrop = drop != 0 ? drop : D.VersionDrop(mc);
        token = ct;
        changed = refresh;
        optCard = new D.Fold("OptiFine", rows => { optRows = rows; _ = LoadOpt(); }, "Blocks/GrassPath",
            ClearOptiFine, ClearTip, editing);
        fabricCard = new D.Fold("OptiFabric", rows => { fabricRows = rows; ShowBridgeBody(); }, "Blocks/OptiFabric",
            ClearOptiFabric, ClearTip, editing);
        if (Version.TryParse(game, out var v) && v >= new Version(1, 7) && v < new Version(1, 13))
            liteCard = new D.Fold("LiteLoader", rows => { liteRows = rows; _ = LoadLite(); }, "Blocks/Egg",
                ClearLite, ClearTip, editing);
    }

    internal void AddTo(StackPanel sheet)
    {
        sheet.Children.Add(optCard.View);
        sheet.Children.Add(fabricCard.View);
        if (liteCard != null) sheet.Children.Add(liteCard.View);
    }

    // Called when the Fabric main loader is cleared: WPF Fabric_Clear also clears
    // OptiFabric and resets auto-selection; OptiFine itself is preserved.
    internal void ClearBridge(bool resetAuto)
    {
        Bridge = null;
        if (resetAuto) autoBridge = false;
    }

    // WPF Forge_Loaded filters Forge builds against the selected OptiFine.
    internal bool AllowsForgeBuild(string build) => Opt == null || AllowsOpt(Opt, "Forge", build);

    private void ClearOptiFine()
    {
        Opt = null;
        Bridge = null;
        autoBridge = false;
        optCard.Expand(false);
        changed();
    }

    private void ClearOptiFabric()
    {
        Bridge = null;
        autoBridge = true;
        fabricCard.Expand(false);
        changed();
    }

    private void ClearLite()
    {
        Lite = null;
        liteCard?.Expand(false);
        changed();
    }

    internal void Sync(string? selected, string? build)
    {
        bool different = loader != selected || loaderBuild != build;
        loader = selected;
        loaderBuild = build;
        if (selected is not (null or "Forge")) Lite = null;
        if (Opt == null || loader != "Fabric") Bridge = null;

        bool startBridge = false;
        bool bridgeUsable = loader == "Fabric" && Opt != null && !D.IsOptiFabricOldRange(gameDrop);
        if (bridgeUsable && Bridge == null && !autoBridge)
        {
            if (bridges != null)
            {
                if (bridges.Count > 0)
                {
                    autoBridge = true;
                    Bridge = bridges[0];
                    fabricCard.Expand(false);
                }
            }
            else if (!fetchingBridge && bridgeError == null)
            {
                startBridge = true;
            }
        }

        string? optError = OptiFineError();
        bool standaloneNote = StandaloneOptiFineNote();
        optCard.Detail.Text = Opt?.Label ?? optError ?? Idle;
        optCard.SetSelected(Opt != null);
        optCard.CanExpand = optError == null || standaloneNote;
        if (optError != null && !standaloneNote) optCard.Expand(false);

        if (liteCard != null)
        {
            liteCard.View.IsVisible = selected is null or "Forge";
            string? liteError = liteLoaded && liteChoice == null ? Empty : null;
            liteCard.Detail.Text = Lite?.Version ?? liteError ?? Idle;
            liteCard.SetSelected(Lite != null);
            liteCard.CanExpand = liteError == null;
            if (liteError != null) liteCard.Expand(false);
        }

        fabricCard.View.IsVisible = Opt != null && loader == "Fabric";
        string? bridgeCardError = startBridge ? Loading : OptiFabricError();
        fabricCard.Detail.Text = Bridge?.Version ?? bridgeCardError ?? Idle;
        fabricCard.SetSelected(Bridge != null);
        fabricCard.CanExpand = bridgeCardError == null;
        if (bridgeCardError != null) fabricCard.Expand(false);

        if (different && optRows != null && !fetchingOpt) _ = LoadOpt();
        if (startBridge) _ = LoadBridge();
    }

    private bool StandaloneOptiFineNote() =>
        Opt == null && loader == null && Version.TryParse(game, out var v) && v >= new Version(1, 14);

    private string? OptiFineStaticError()
    {
        if (!Version.TryParse(game, out var version) || version < new Version(1, 7)) return Empty;
        if (loader == "NeoForge") return Incompatible("NeoForge");
        if (loader is "Quilt" or "LegacyFabric" or "Cleanroom") return Incompatible(loader == "LegacyFabric" ? "Legacy Fabric" : loader);
        if (loader == "Forge" && D.IsForgeOptiFineBlocked(game)) return Incompatible("Forge");
        if (loader == "Fabric" && D.IsFabricOptiFineBlocked(game)) return Incompatible("Fabric");
        if (StandaloneOptiFineNote())
            return T("请先选择兼容的加载器", "Choose a compatible loader first", "請先選取相容的載入器");
        return null;
    }

    private string? OptiFineError()
    {
        string? staticError = OptiFineStaticError();
        if (staticError != null) return staticError;
        if (optList == null) return null;
        if (optList.Count == 0) return Empty;
        if (loader == "Forge")
        {
            if (optList.Any(x => AllowsOpt(x, "Forge", loaderBuild))) return null;
            return optList.Any(x => x.Forge is not ("N/A" or ""))
                ? T("仅兼容特定版本的 Forge", "Compatible only with specific Forge versions", "僅相容特定版本的 Forge")
                : Incompatible("Forge");
        }
        if (loader == null)
            return optList.Any(x => AllowsOpt(x, null, loaderBuild)) ? null : Empty;
        return optList.Any(x => AllowsOpt(x, loader, loaderBuild)) ? null : Empty;
    }

    private string? OptiFabricError()
    {
        if (D.IsOptiFabricOldRange(gameDrop))
            return T("不兼容老版本 Fabric，请手动下载 OptiFabric Origins",
                "Incompatible with older Fabric; download OptiFabric Origins manually",
                "與舊版 Fabric 不相容，請手動下載 OptiFabric Origins");
        if (loader != "Fabric" && Opt == null)
            return T("需要安装 OptiFine 与 Fabric", "OptiFine and Fabric are required", "需要安裝 OptiFine 與 Fabric");
        if (loader != "Fabric")
            return T("需要安装 Fabric", "Fabric is required", "需要安裝 Fabric");
        if (Opt == null)
            return T("需要安装 OptiFine", "OptiFine is required", "需要安裝 OptiFine");
        if (fetchingBridge) return Loading;
        if (bridges == null) return null;
        return bridges.Count > 0 ? null : Empty;
    }

    // Mirrors Port's OptBuild.Allows for Forge/vanilla, with the WPF Fabric gate
    // (1.14-1.20.4) instead of Port's too narrow 1.16-1.20.4 restriction.
    private static bool AllowsOpt(OptBuild item, string? loader, string? build) => loader switch
    {
        "Forge" => item.Forge != "N/A" && Version.TryParse(item.Game, out var v) &&
            (v < new Version(1, 13) || v > new Version(1, 14, 3)) &&
            (item.Forge == "" || (item.Forge.Contains('.') ? build?.Split('-')[0] : build?.Split('-')[0].Split('.').Last()) == item.Forge),
        "Fabric" => Version.TryParse(item.Game, out var f) && f >= new Version(1, 14) && f <= new Version(1, 20, 4),
        null => Version.TryParse(item.Game, out var s) && s >= new Version(1, 7) && s < new Version(1, 14),
        _ => false
    };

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
        body.Children.Add(MyLoading.Inline(ex.Message, retry));
    }

    private async Task LoadOpt()
    {
        if (optRows == null || fetchingOpt) return;
        fetchingOpt = true;
        try
        {
            optRows.Children.Clear();
            string? staticError = OptiFineStaticError();
            if (staticError != null)
            {
                optRows.Children.Add(D.Caption(staticError));
                if (StandaloneOptiFineNote())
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
            optRows.Children.Add(MyLoading.Inline(Loading));
            optList ??= await OptComponents.OptList(game, token);
            token.ThrowIfCancellationRequested();
            optRows.Children.Clear();
            string? listError = OptiFineError();
            if (listError != null)
            {
                optRows.Children.Add(D.Caption(listError));
                changed();
                return;
            }
            var builds = optList.Where(x => AllowsOpt(x, loader, loaderBuild)).ToArray();
            if (builds.Length == 0)
            {
                string reason = loader == "Forge"
                    ? (optList.Any(x => x.Forge is not ("N/A" or ""))
                        ? T("仅兼容特定版本的 Forge", "Compatible only with specific Forge versions", "僅相容特定版本的 Forge")
                        : Incompatible("Forge"))
                    : Empty;
                optRows.Children.Add(D.Caption(reason));
                changed();
                return;
            }
            D.RenderAll(optRows, builds, item => D.Item("Blocks/GrassPath", item.Label,
                item.Forge is "N/A" or "" ? "OptiFine" : "Forge " + item.Forge, () =>
                {
                    Opt = item;
                    optCard.Expand(false);
                    changed();
                }));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (optRows != null) Error(optRows, ex, () => _ = LoadOpt()); }
        finally { fetchingOpt = false; }
    }

    private static DateTimeOffset PublishedAt(ResourceFile file) =>
        DateTimeOffset.TryParse(file.Published, out var time) ? time : DateTimeOffset.MinValue;

    private void ShowBridgeBody()
    {
        if (fabricRows == null) return;
        if (fetchingBridge)
        {
            fabricRows.Children.Clear();
            fabricRows.Children.Add(MyLoading.Inline(Loading));
            return;
        }
        if (bridgeError != null)
        {
            Error(fabricRows, new InvalidOperationException(bridgeError), () => _ = LoadBridge());
            return;
        }
        if (bridges == null)
        {
            _ = LoadBridge();
            return;
        }
        RenderBridges();
    }

    private void RenderBridges()
    {
        if (fabricRows == null) return;
        fabricRows.Children.Clear();
        if (bridges == null || bridges.Count == 0)
        {
            fabricRows.Children.Add(D.Caption(Empty));
            return;
        }
        D.RenderAll(fabricRows, bridges, item => D.Item("Blocks/OptiFabric", item.Version, item.Published.Split('T')[0],
            () =>
            {
                Bridge = item;
                autoBridge = true;
                fabricCard.Expand(false);
                changed();
            }));
    }

    private async Task LoadBridge()
    {
        if (fetchingBridge) return;
        fetchingBridge = true;
        bridgeError = null;
        if (fabricRows != null)
        {
            fabricRows.Children.Clear();
            fabricRows.Children.Add(MyLoading.Inline(Loading));
        }
        bool notify = false;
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
            bridges = files.Where(x => x.Games.Contains(game, StringComparer.OrdinalIgnoreCase) && x.Hash.Length == 40 &&
                    x.Url.StartsWith("https://") && x.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(PublishedAt)
                .ThenByDescending(x => x.Published, StringComparer.Ordinal)
                .ToList();
            if (fabricRows != null) RenderBridges();
            if (loader == "Fabric" && Opt != null && !D.IsOptiFabricOldRange(gameDrop) &&
                Bridge == null && !autoBridge && bridges.Count > 0)
            {
                autoBridge = true;
                Bridge = bridges[0];
                fabricCard.Expand(false);
            }
            notify = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            bridgeError = ex.Message;
            if (fabricRows != null) Error(fabricRows, ex, () => _ = LoadBridge());
            notify = true;
        }
        finally
        {
            fetchingBridge = false;
            if (notify) changed();
        }
    }

    private async Task LoadLite()
    {
        if (liteRows == null || fetchingLite) return;
        fetchingLite = true;
        try
        {
            liteRows.Children.Clear();
            liteRows.Children.Add(MyLoading.Inline(Loading));
            var lite = await OptComponents.Lite(game, token);
            token.ThrowIfCancellationRequested();
            liteChoice = lite;
            liteLoaded = true;
            liteRows.Children.Clear();
            if (lite == null)
            {
                liteRows.Children.Add(D.Caption(Empty));
                changed();
                return;
            }
            liteRows.Children.Add(D.Item("Blocks/Egg", lite.Version, lite.File, () =>
            {
                Lite = lite;
                liteCard?.Expand(false);
                changed();
            }));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (liteRows != null) Error(liteRows, ex, () => _ = LoadLite()); }
        finally { fetchingLite = false; }
    }
}
