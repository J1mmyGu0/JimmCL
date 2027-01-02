using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;
using JimmCL.Desktop.Skins;

namespace JimmCL.Desktop;

internal sealed record DropResult(string File, bool Installed, string Message, bool Skipped = false);

public sealed partial class MainWindow
{
    Border? fileDropOverlay;
    bool importingDroppedFiles;

    enum DropTarget { None, Files, Provider, Shortcut }

    static DropTarget ClassifyDrop(IDataTransfer transfer, out IStorageItem[] files)
    {
        files = transfer.TryGetFiles() ?? [];
        // Explorer files keep their normal route. Chrome also advertises its
        // draggable links as synthetic files that have no local path.
        bool shortcut = files is [IStorageFile file] && file.Path is { IsAbsoluteUri: true, Scheme: "virtual-file" } &&
            file.Name.EndsWith(".url", StringComparison.OrdinalIgnoreCase);
#if !JIMMCL_ONLINE_ONLY
        if (files.Length == 0 || shortcut)
        {
            if (IsLittleSkinDrop(transfer)) return DropTarget.Provider;
            if (shortcut) return DropTarget.Shortcut;
        }
#endif
        return !shortcut && files.Length > 0 ? DropTarget.Files : DropTarget.None;
    }

    void InitializeFileDrops()
    {
        if (Content is not Grid root) return;
        var install = T("松开以识别并安装文件\n支持整合包、资源包、光影包、世界存档、数据包、Mod 和皮肤",
            "Drop modpacks, resources, shaders, worlds, data packs, mods or skins\nFiles are identified by their contents",
            "放開以辨識並安裝檔案\n支援整合包、資源包、光影包、世界存檔、資料包、Mod 和皮膚");
        var label = new TextBlock
        {
            Text = install, FontSize = 20, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(30), Foreground = Blue
        };
        fileDropOverlay = new Border
        {
            Name = "FileDropOverlay", IsVisible = false, IsHitTestVisible = false, Child = label,
            Background = Ink("#DCECF2FF"), BorderBrush = Blue, BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(8), Margin = new Thickness(8)
        };
        Grid.SetRowSpan(fileDropOverlay, 20);
        Grid.SetColumnSpan(fileDropOverlay, 20);
        root.Children.Add(fileDropOverlay);
        DragDrop.SetAllowDrop(this, true);

        // Use one route per event, even when the child receiving the drag is a text editor.
        IDataTransfer? hovering = null;
        IStorageFile? previewShortcut = null;
        DropTarget target = DropTarget.None;
        void Clear(IDataTransfer? dropping = null)
        {
            // Win32 virtual files own their drag operation. A reused transfer
            // hands the same stream to Drop, otherwise release the preview here.
            if (!ReferenceEquals(hovering, dropping)) previewShortcut?.Dispose();
            previewShortcut = null;
            hovering = null;
            fileDropOverlay.IsVisible = false;
        }
        void Over(object? sender, DragEventArgs e)
        {
            if (!ReferenceEquals(hovering, e.DataTransfer))
            {
                Clear();
                target = ClassifyDrop(e.DataTransfer, out var files);
                if (target is DropTarget.Provider or DropTarget.Shortcut)
                    previewShortcut = files.SingleOrDefault() as IStorageFile;
                hovering = e.DataTransfer;
            }
            if (target == DropTarget.None) { fileDropOverlay.IsVisible = false; return; }
            bool allow = accepted && !disposed && OverlayHost.Children.Count == 1 && !importingDroppedFiles && operation is null;
            string message = importDataPackDrop != null ? T("松开以安装数据包 ZIP","Drop data pack ZIP files to install","放開以安裝資料包 ZIP") :
                importSaveDrop == null ? install :
                T("松开以导入存档文件夹或 ZIP", "Drop a save folder or ZIP to import", "放開以匯入存檔資料夾或 ZIP");
#if !JIMMCL_ONLINE_ONLY
            if (target is DropTarget.Provider or DropTarget.Shortcut)
            {
                allow = CanDropProvider;
                message = target == DropTarget.Provider
                    ? T("松开以设置外置登录","Drop to set up external sign-in","放開以設定外部登入") + "\n" + ExternalLogin.LittleSkin.Server
                    : T("松开以检查外置登录地址","Drop to check the sign-in URL","放開以檢查外部登入網址");
            }
#endif
            label.Text = message;
            fileDropOverlay.IsVisible = allow;
            e.DragEffects = allow ? Effect(e, target) : DragDropEffects.None;
            e.Handled = true;
        }
        static DragDropEffects Effect(DragEventArgs e, DropTarget target) =>
            target != DropTarget.Files && e.DragEffects.HasFlag(DragDropEffects.Link) &&
            !e.DragEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Link : DragDropEffects.Copy;

        AddHandler(DragDrop.DragEnterEvent, Over, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, Over, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => Clear(), RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            Clear(e.DataTransfer);
            // Recheck the actual drop and read its data before yielding.
            var dropped = ClassifyDrop(e.DataTransfer, out var files);
            if (dropped == DropTarget.None) return;
            e.Handled = true;
            e.DragEffects = Effect(e, dropped);
#if !JIMMCL_ONLINE_ONLY
            if (dropped is DropTarget.Provider or DropTarget.Shortcut)
            {
                using var shortcut = files.SingleOrDefault() as IStorageFile;
                if (!CanDropProvider) { e.DragEffects = DragDropEffects.None; return; }
                await DropProviderAsync(dropped == DropTarget.Shortcut ? shortcut : null);
                return;
            }
#endif
            var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
            if (paths.Length > 0) await ImportDroppedPathsAsync(paths);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        Deactivated += (_, _) => Clear();
        Closed += (_, _) => Clear();
    }

    internal async Task<IReadOnlyList<DropResult>> ImportDroppedPathsAsync(IEnumerable<string> paths)
    {
        var results = new List<DropResult>();
        if (disposed || !accepted) return results;
        if (importingDroppedFiles || operation is not null || OverlayHost.Children.Count != 1)
        {
            Report(T("有任务或对话框正在处理，请完成后再拖入文件。",
                "Finish the current task or dialog before dropping files.", "有工作或對話框正在處理，請完成後再拖入檔案。"));
            return results;
        }
        string[] files = paths.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).Take(101).ToArray();
        if (files.Length > 100)
        {
            Report(T("每次最多拖入 100 个文件。", "Drop at most 100 files at a time.", "每次最多拖入 100 個檔案。"), HintKind.Red);
            return results;
        }
        importingDroppedFiles = true;
        try
        {
            // Preserve the selected world's or instance's importer only for
            // matching content. A texture pack dropped here is still a texture pack.
            if (importDataPackDrop != null || importSaveDrop != null)
            {
                bool dataPage = importDataPackDrop != null;
                var page = importDataPackDrop ?? importSaveDrop;
                var matches = await Task.Run(() => files.Where(f => MatchesDropPage(f, dataPage)).ToArray());
                if (disposed || page != (importDataPackDrop ?? importSaveDrop)) return results;
                if (matches.Length > 0)
                {
                    await page!(matches);
                    files = files.Except(matches).ToArray();
                    if (files.Length == 0 || disposed) return results;
                }
            }
            await Run(async ct =>
            {
                if (!await AcceptTerms(true)) return;
                var selection = ctx.CaptureInstance();
                var recognized = new List<DroppedFile>();
                TaskProgress().Report(T("正在识别文件…", "Identifying files…", "正在辨識檔案…"));
                foreach (string path in files)
                {
                    ct.ThrowIfCancellationRequested();
                    try { recognized.Add(await Task.Run(() => DroppedFiles.Inspect(path, ct), ct)); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
                    {
                        results.Add(new(Path.GetFileName(path), false, DropInspectionError(path, ex)));
                    }
                }
                bool singlePack = files.Length == 1 && recognized is [{ Kind: DroppedFileKind.Pack }];
                var archives = recognized.Where(IsLocalArchive).ToArray();
                if (archives.Length != 0)
                {
                    await InstallDroppedArchives(archives, selection, results, ct);
                    recognized.RemoveAll(IsLocalArchive);
                }
                // Capture the mod destination once. A pack in the same batch
                // changes the selected version, but must not redirect these mods.
                string? modVersion = null, modFolder = null;
                (string Minecraft, string Loader) profile = ("", "");
                if (recognized.Any(f => f.Kind == DroppedFileKind.Mod))
                {
                    modVersion = await DropModTargetAsync(ct);
                    if (modVersion is not null)
                    {
                        profile = ctx.Describe(modVersion);
                        var location = new DesktopContext.InstanceLocation(ctx.Root, modVersion, ctx.For(modVersion).Isolate, S.IsolationMode, S.Isolate);
                        modFolder = ResourceFiles.Resolve(await Task.Run(location.Resolve, ct), "mods");
                    }
                }
                foreach (var item in recognized)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        bool done;
                        switch (item.Kind)
                        {
                            case DroppedFileKind.Mod:
                                if (modFolder is null)
                                {
                                    results.Add(new(Path.GetFileName(item.Path), false, T("未选择安装目标", "No installation target selected", "未選擇安裝目標")));
                                    continue;
                                }
                                if (!DroppedFiles.Compatible(item, profile.Loader, profile.Minecraft))
                                {
                                    results.Add(new(Path.GetFileName(item.Path), false, T("与目标版本或加载器不兼容", "Incompatible game version or loader", "與目標版本或載入器不相容") + $" ({modVersion})"));
                                    continue;
                                }
                                done = await DroppedFiles.CopyModAsync(item.Path, modFolder, destination => ctx.WarnAsync(
                                    T("同名 Mod 已存在，是否覆盖？旧文件将保留在备份文件夹。", "Replace this existing mod? A backup of the old file will be kept.",
                                        "同名 Mod 已存在，是否覆寫？舊檔將保留在備份資料夾。") + "\n" + destination), ct);
                                break;
                            case DroppedFileKind.Pack:
                                done = singlePack
                                    ? await ImportGameArchive(item.Path, ct)
                                    : await new Packs(ctx, new Catalog(ctx)).Install(item.Path, ct);
                                break;
                            case DroppedFileKind.Skin:
                                done = await ApplyDroppedSkinAsync(item.Path, ct);
                                break;
                            default:
                                throw new InvalidDataException();
                        }
                        results.Add(new(Path.GetFileName(item.Path), done, done ? T("已安装", "Installed", "已安裝") :
                            T("已取消或跳过", "Canceled or skipped", "已取消或略過")));
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        results.Add(new(Path.GetFileName(item.Path), false, ex.Message));
                        if (singlePack) throw;
                    }
                }
                // The regular pack installer owns the result hint and cancellation.
                // A second modal here would obscure it and keep the task running.
                if (singlePack) return;
                if (files.Length == 1 && files[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                    results is [var result])
                {
                    if (!result.Skipped || result.Message != DropSkipped)
                        Report(result.Message, result.Installed ? HintKind.Green : result.Skipped ? HintKind.Blue : HintKind.Red);
                    return;
                }
                int count = results.Count(r => r.Installed);
                string summary = string.Format(T("已安装 {0} 个文件；跳过或失败 {1} 个。", "Installed {0} files; skipped or failed: {1}.",
                    "已安裝 {0} 個檔案；略過或失敗 {1} 個。"), count, results.Count - count);
                Report(summary, results.All(r => r.Installed) ? HintKind.Green : HintKind.Blue);
                if (current == "mods") RefreshPage();
                var details = new TextBlock { Name = "FileDropResults", Text = summary + "\n\n" +
                    string.Join("\n", results.Select(r => $"{DropLabel(r.File)} — {r.Message}")), TextWrapping = TextWrapping.Wrap };
                await PromptAsync("", T("文件安装结果", "File installation results", "檔案安裝結果"), T("完成", "Done", "完成"), [],
                    singleButton: true, content: new ScrollViewer { MaxHeight = 330, Content = details });
            });
        }
        finally { importingDroppedFiles = false; }
        return results;
    }

    string DropInspectionError(string path, Exception error)
    {
        if (error is UnauthorizedAccessException)
            return T("无法读取文件，请检查访问权限", "Cannot read the file. Check access permissions.", "無法讀取檔案，請檢查存取權限");
        if (!File.Exists(path)) return T("文件不存在或不是本地文件", "The file is missing or is not a local file.", "檔案不存在或不是本機檔案");
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jar" => T("不是可识别的 Minecraft Mod，或文件已损坏", "Not a recognized Minecraft mod, or the file is damaged.", "不是可辨識的 Minecraft Mod，或檔案已損毀"),
            ".zip" or ".mrpack" => ArchiveErrorMessage(error),
            ".png" => T("需要有效的 64 × 64 或 64 × 32 皮肤 PNG（不超过 2 MB）", "Use a valid 64 × 64 or 64 × 32 skin PNG, at most 2 MB.", "需要有效的 64 × 64 或 64 × 32 皮膚 PNG（不超過 2 MB）"),
            _ => T("请拖入 Minecraft 资源 ZIP、MRPACK、Mod JAR 或皮肤 PNG", "Drop a Minecraft ZIP, MRPACK, mod JAR or skin PNG.", "請拖入 Minecraft 資源 ZIP、MRPACK、Mod JAR 或皮膚 PNG")
        };
    }

    async Task<string?> DropModTargetAsync(CancellationToken ct)
    {
        string root = ctx.Root;
        var installed = await Task.Run(() => new GameEngine(root).Installed().ToArray(), ct);
        if (clients.Selected() is null && installed.Contains(ctx.Version)) return ctx.Version;
        if (installed.Length == 0)
        {
            await PromptAsync(T("请先安装带有 Mod 加载器的游戏版本，然后重新拖入 Mod。", "Install a game version with a mod loader, then drop the mods again.",
                "請先安裝包含 Mod 載入器的遊戲版本，再重新拖入 Mod。"), T("选择安装目标", "Choose installation target", "選擇安裝目標"),
                T("确定", "OK", "確定"), [], singleButton: true);
            return null;
        }
        var target = new ComboBox { Name = "DroppedModTarget", ItemsSource = installed, SelectedIndex = 0, MinWidth = 260 };
        if (!await PromptAsync("", T("选择 Mod 安装目标", "Choose the mod installation target", "選擇 Mod 安裝目標"),
                T("安装", "Install", "安裝"), [], content: Column(Text(T("选择游戏版本", "Choose a game version", "選擇遊戲版本")), target))) return null;
        return target.SelectedItem as string;
    }

    async Task<bool> ApplyDroppedSkinAsync(string path, CancellationToken ct)
    {
        byte[] png = await WardrobeStore.ReadPngAsync(path, ct);
        var texture = SkinImage.Decode(png);
        if (!SkinImage.IsJavaSkin(texture)) throw new InvalidDataException(T("需要 64 × 64 或 64 × 32 皮肤。", "A 64 × 64 or 64 × 32 skin is required.", "需要 64 × 64 或 64 × 32 皮膚。"));
        using var classicPreview = SkinImage.CreateBitmap(new SkinTexture(336, 280, SkinImage.RenderPixels(texture, false)), false);
        using var slimPreview = SkinImage.CreateBitmap(new SkinTexture(336, 280, SkinImage.RenderPixels(texture, true)), false);
        var preview = new Image { Name = "DroppedSkinPreview", Source = classicPreview, Width = 252, Height = 210 };
        var model = new ComboBox { Name = "DroppedSkinModel", ItemsSource = new[] { T("经典模型", "Classic model", "經典模型"),
            T("纤细模型", "Slim model", "纖細模型") }, SelectedIndex = 0, MinWidth = 200 };
        model.SelectionChanged += (_, _) => preview.Source = model.SelectedIndex == 1 ? slimPreview : classicPreview;
        string uuid = ctx.Account.Uuid, credential = S.ProfileCredential;
        bool offline = !LaunchPolicy.OnlineOnly && ctx.Account is { Type: "legacy", AuthServer: null };
        string notice = offline ? T("应用到当前离线角色", "Apply to the current offline character", "套用至目前的離線角色") :
            T("应用到当前微软角色；旧皮肤会先备份。", "Apply to the current Microsoft character; the previous skin will be backed up.", "套用至目前的 Microsoft 角色；舊皮膚會先備份。");
        if (!await PromptAsync("", T("预览并应用皮肤", "Preview and apply skin", "預覽並套用皮膚"), T("应用皮肤", "Apply skin", "套用皮膚"), [],
                content: Column(Text(Path.GetFileName(path)), preview, model, Text(notice)))) return false;
        if (ctx.Account.Uuid != uuid || S.ProfileCredential != credential)
            throw new InvalidOperationException(T("当前账号已改变，请重新拖入皮肤。", "The selected account changed. Drop the skin again.", "目前帳號已變更，請重新拖入皮膚。"));
        if (offline)
        {
            ctx.OfflineSkinPath = new WardrobeStore(ctx).Save(png, Path.GetFileNameWithoutExtension(path), model.SelectedIndex == 1);
            RefreshPage();
            return true;
        }
        var account = await ctx.GetAccountAsync(ct);
        if (!MinecraftSkinClient.IsMicrosoftAccount(account))
            throw new InvalidOperationException(T("请先登录微软账号。", "Sign in to a Microsoft account first.", "請先登入 Microsoft 帳號。"));
        await new MinecraftSkinClient(ctx).ApplySkinAsync(png, model.SelectedIndex == 1, account.AccessToken, account.Uuid, "local-file", ct,
            () => ctx.Account is { Type: "msa", AuthServer: null } selected && selected.Uuid == account.Uuid &&
                selected.AccessToken == account.AccessToken && S.ProfileCredential == credential);
        return true;
    }
}
