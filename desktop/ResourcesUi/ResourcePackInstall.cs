using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Game;
using static JimmCL.Desktop.ResourcesUi.ResourceQuickInstall;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    internal sealed record PackDestination(string Label, Target Target, DesktopContext.InstanceLocation? Location, bool Custom = false);
    // Keep an explicit choice within the current game folder, selection and pack type.
    private readonly Dictionary<Kind, (DesktopContext.InstanceLocation Selection, PackDestination Choice)> packDestinations = [];
    private string NoPackFile => T("没有提供可校验的 ZIP 文件。", "No verifiable ZIP file is available.", "沒有提供可驗證的 ZIP 檔案。");
    private string NoPackLabel => T("无可用 ZIP", "No valid ZIP", "無可用 ZIP");

    private PackDestination? LastPack(Kind kind, DesktopContext.InstanceLocation selection) =>
        packDestinations.TryGetValue(kind, out var last) && last.Selection == selection ? last.Choice : null;

    private async Task<TValue> PackCheck<TValue>(string message, Task<TValue> pending)
    {
        if (pending.IsCompleted) return await pending;
        context.Window.ShowPackHint(message);
        try { return await pending; }
        finally { context.Window.ClearPackHint(message); }
    }

    private async Task<List<PackDestination>> PackDestinations(Kind kind, DesktopContext.InstanceLocation selection, CancellationToken ct)
    {
        var overrides = context.Settings.Instances.ToDictionary(p => p.Key, p => p.Value.Isolate);
        return await Task.Run(() =>
        {
            var result = new List<PackDestination>();
            try
            {
                var installed = new GameEngine(selection.Root).Installed().OrderByDescending(id => id == selection.Version);
                foreach (var id in installed)
                {
                    ct.ThrowIfCancellationRequested();
                    var folder = Path.Combine(selection.Root, "versions", id);
                    var location = selection with { Version = id, Custom = overrides.GetValueOrDefault(folder) };
                    try
                    {
                        if (Locate(location, kind) is not { } target) continue;
                        string isolation = Path.GetDirectoryName(target.Folder) == Path.GetFullPath(folder)
                            ? T("独立目录", "Isolated", "獨立目錄") : T("共享目录", "Shared", "共用目錄");
                        var title = id == target.Game ? id : $"{id} · Minecraft {target.Game}";
                        result.Add(new($"{title} · {isolation}", target, location));
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (result.Count == 0 && Directory.Exists(selection.Root))
            {
                string path = ResourceFiles.Resolve(selection.Root, FolderName(kind));
                result.Add(new(T("当前游戏目录", "Current game folder", "目前遊戲目錄"), new(kind, path, "", ""), null));
            }
            return result;
        }, ct);
    }

    // Local drops and catalogue downloads resolve the same isolated or shared
    // version directories. A custom selection is the final pack folder.
    private async Task<(ComboBox Version, Button Browse, Control Row)?> PackPicker(Kind kind,
        List<PackDestination> destinations, int index, CancellationToken ct, Func<Exception,string> describe)
    {
        string custom = T("自选文件夹", "Custom folder", "自選資料夾");
        PackDestination Custom(string folder) => new(custom, new(kind, Path.GetFullPath(folder), "", ""), null, true);
        if (destinations.Count == 0)
        {
            if (kind == Kind.World || await (pickPackFolder ?? context.ChooseFolderAsync)() is not { } picked) return null;
            destinations.Add(Custom(picked));
        }
        var targetBox = new ComboBox
        {
            Name = "PackTargetVersion", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = destinations.Select(x => x.Label).ToArray(), SelectedIndex = index
        };
        var browse = new Button { Name = "PackTargetBrowse", Content = T("选择文件夹…", "Choose folder…", "選擇資料夾…"),
            Margin = new Thickness(8, 0, 0, 0) };
        browse.IsVisible = kind != Kind.World;
        browse.Click += async (_, _) =>
        {
            browse.IsEnabled = false;
            try
            {
                if (await (pickPackFolder ?? context.ChooseFolderAsync)() is not { } picked || ct.IsCancellationRequested) return;
                if (!Directory.Exists(picked)) throw new DirectoryNotFoundException(picked);
                var destination = Custom(picked);
                destinations.RemoveAll(x => x.Custom);
                destinations.Add(destination);
                targetBox.ItemsSource = destinations.Select(x => x.Label).ToArray();
                targetBox.SelectedIndex = destinations.Count - 1;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!ct.IsCancellationRequested) context.Status(describe(ex), HintKind.Red); }
            finally { browse.IsEnabled = true; }
        };
        return (targetBox, browse, DownloadStyle.Line("*,Auto", targetBox, browse));
    }

    internal async Task<PackDestination?> ChooseLocalDestination(Kind kind, DesktopContext.InstanceLocation selection,
        string title, (string Name, ResourcePackVersions? Versions)[] files, bool chooseWorld, CancellationToken ct)
    {
        var targets = await PackCheck(T("正在读取游戏版本…", "Reading game versions…", "正在讀取遊戲版本…"),
            PackDestinations(kind, selection, ct));
        ct.ThrowIfCancellationRequested();
        var picker = await PackPicker(kind, targets, 0, ct, ex => ex.Message);
        if (picker == null) return null;
        var (versions, browse, row) = picker.Value;
        var path = new SelectableTextBlock { Name = "PackTargetPath", TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var descriptions = Column();
        var hints = new List<(ResourcePackVersions Info, TextBlock Hint)>();
        foreach (var (name, info) in files)
        {
            var caption = Label(name, 14, true);
            caption.Name = "DroppedArchiveNames";
            if (kind != Kind.Resourcepack || info == null)
            {
                descriptions.Children.Add(caption);
                continue;
            }

            var detail = Column(caption);
            detail.Spacing = 4;
            string range = info.Format is { } format
                ? T($"资源包格式 {format}", $"Pack format {format}", $"資源包格式 {format}") +
                    (info.Inferred is { } inferred
                        ? T($" · 对应 Minecraft {inferred}", $" · Minecraft {inferred}", $" · 對應 Minecraft {inferred}")
                        : T(" · 适用版本未知", " · Game versions unknown", " · 適用版本未知"))
                : info.MissingMetadata
                ? T("缺少 pack.mcmeta，游戏可能无法识别这个包。", "Missing pack.mcmeta. Minecraft may not recognize this pack.", "缺少 pack.mcmeta，遊戲可能無法辨識這個資源包。")
                : T("无法确定资源包格式，仍可安装。", "Unknown pack format. You can still install it.", "無法確定資源包格式，仍可安裝。");
            var support = Label(range, 13);
            support.Name = "ResourcePackVersions";
            detail.Children.Add(support);
            var hint = Label("", 13, true);
            hint.Name = "ResourcePackCompatibility";
            hints.Add((info, hint));
            detail.Children.Add(hint);
            descriptions.Children.Add(detail);
        }
        void Preview()
        {
            if (versions.SelectedIndex < 0 || versions.SelectedIndex >= targets.Count) return;
            var target = targets[versions.SelectedIndex].Target;
            path.Text = target.Folder;
            string game = target.Game;
            string? expected = ResourcePackVersions.TargetFormat(game);
            foreach (var (info, hint) in hints)
            {
                var fit = info.Compare(game);
                hint.Text = fit switch
                {
                    ResourcePackVersions.Fit.Outside => T($"{game} 使用格式 {expected}，仍可安装，但游戏可能提示不兼容。",
                        $"{game} uses format {expected}. You can still install it, but Minecraft may warn about compatibility.",
                        $"{game} 使用格式 {expected}，仍可安裝，但遊戲可能提示不相容。"),
                    ResourcePackVersions.Fit.Within => T($"与所选版本 {game} 的资源包格式匹配。",
                        $"The pack format matches {game}.", $"與所選版本 {game} 的資源包格式相符。"),
                    ResourcePackVersions.Fit.Unknown when info.Format != null && !string.IsNullOrEmpty(game) =>
                        T($"暂时无法核对 {game} 的资源包格式，仍可安装。", $"Cannot verify the format for {game}. You can still install it.",
                            $"暫時無法核對 {game} 的資源包格式，仍可安裝。"),
                    _ => ""
                };
                hint.IsVisible = hint.Text.Length > 0;
                hint.Foreground = Brush.Parse(fit == ResourcePackVersions.Fit.Outside ? "#924615" : "#2452A5");
            }
        }
        versions.SelectionChanged += (_, _) => Preview();
        Preview();
        var content = Column(descriptions, row,
            Label(T("安装位置", "Destination", "安裝位置"), 13, true), path);
        content.MinWidth = 330;
        content.MaxWidth = 492;
        var confirm = chooseWorld ? T("选择存档", "Choose world", "選擇存檔") :
            kind == Kind.World ? T("导入", "Import", "匯入") : T("安装", "Install", "安裝");
        if (!await context.Window.PromptAsync("", title, confirm, [], content: content) ||
            !browse.IsEnabled || versions.SelectedIndex < 0) return null;
        ct.ThrowIfCancellationRequested();
        return targets[versions.SelectedIndex];
    }

    // Pack metadata is advisory. As in the original launcher, allow an explicit
    // file for a different game version, but show the mismatch before confirming.
    private async Task InstallPack(Project project, IReadOnlyList<ResourceFile> files, ResourceFile? exact, Work work,
        CancellationToken ct, Action? invalidateVersions = null)
    {
        var selection = context.CaptureInstance();
        var available = files.Where(ValidPack).OrderByDescending(f => DateTimeOffset.TryParse(f.Published, out var date)
            ? date : DateTimeOffset.MinValue).ToArray();
        if (available.Length == 0 || exact != null && !available.Contains(exact))
        {
            context.Status(NoPackFile, HintKind.Red);
            return;
        }
        var destinations = await PackCheck(T("正在读取游戏版本…", "Reading game versions…", "正在讀取遊戲版本…"),
            PackDestinations(project.Kind, selection, ct));
        ct.ThrowIfCancellationRequested();
        var remembered = LastPack(project.Kind, selection);
        if (remembered?.Custom == true && Directory.Exists(remembered.Target.Folder)) destinations.Add(remembered);
        int index = Math.Max(0, destinations.FindIndex(x => x == remembered));
        var picker = await PackPicker(project.Kind, destinations, index, ct, work.Describe);
        if (picker == null) return;
        var (targetBox, browse, targetRow) = picker.Value;
        var fileBox = new ComboBox
        {
            Name = "PackTargetFile", HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = exact == null,
            ItemsSource = available.Select(x => x.Version.Length == 0 ? x.Name : x.Version + " · " + x.Name).ToArray()
        };
        var path = new SelectableTextBlock { Name = "PackTargetPath", TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var warning = Label(T("该文件未标明支持此 Minecraft 版本。", "This file does not list this Minecraft version.",
            "該檔案未標示支援此 Minecraft 版本。"), 13);
        warning.IsVisible = false;
        var content = Column(Label(project.Name, 15, true), targetRow, fileBox,
            Label(T("安装路径", "Install path", "安裝路徑"), 13, true), path, warning);
        content.MinWidth = 330;
        content.MaxWidth = 492;
        int format = context.Language.StartsWith("zh", StringComparison.Ordinal) ? context.Settings.DownloadNameFormat : 4;
        PackDestination Destination() => destinations[targetBox.SelectedIndex];
        ResourceFile Selected() => exact ?? available[fileBox.SelectedIndex];
        void Preview()
        {
            if (targetBox.SelectedIndex < 0 || fileBox.SelectedIndex < 0) return;
            var target = Destination().Target;
            var file = Selected();
            path.Text = Path.Combine(target.Folder, DownloadName(project, file, format));
            warning.IsVisible = target.Game.Length > 0 && file.Games.Length > 0 && !file.Supports(target.Game, "");
        }
        void Match()
        {
            if (targetBox.SelectedIndex < 0) return;
            if (Destination().Custom && fileBox.SelectedIndex >= 0)
            {
                Preview();
                return;
            }
            var game = Destination().Target.Game;
            fileBox.SelectedIndex = exact != null ? Array.IndexOf(available, exact) :
                Math.Max(0, Array.FindIndex(available, f => f.Supports(game, "")));
            Preview();
        }
        fileBox.SelectionChanged += (_, _) => Preview();
        targetBox.SelectionChanged += (_, _) => Match();
        Match();
        var title = project.Kind == Kind.Shader ? T("安装光影包", "Install shader pack", "安裝光影包") :
            T("安装资源包", "Install resource pack", "安裝資源包");
        if (!await context.Window.PromptAsync("", title, T("安装", "Install", "安裝"), [], content: content) ||
            !browse.IsEnabled || targetBox.SelectedIndex < 0 || fileBox.SelectedIndex < 0) return;
        ct.ThrowIfCancellationRequested();
        var destination = Destination();
        var selected = Selected();
        var target = destination.Target;
        var name = DownloadName(project, selected, format);
        var installer = new ResourceQuickInstall(context, versionProvider ?? catalog.Versions, catalog.ProjectForVersion);
        var (local, choice) = await PackCheck(T("正在检查安装目录…", "Checking the install folder…", "正在檢查安裝目錄…"),
            Task.Run(async () =>
            {
                var filesOnDisk = Scan(target);
                var state = await installer.Inspect(target with { Game = "" }, filesOnDisk, project, available, ct);
                return (filesOnDisk, state);
            }, ct));
        ct.ThrowIfCancellationRequested();
        var old = choice.Current;
        bool same = old?.Version.Hash.Equals(selected.Hash, StringComparison.OrdinalIgnoreCase) == true;
        if (same && !old!.Disabled)
        {
            packDestinations[project.Kind] = (selection, destination);
            context.Status(T("已安装 ", "Already installed ", "已安裝 ") + old.Name);
            return;
        }
        if (old != null && !same && !await context.ConfirmAsync(
            Path.Combine(target.Folder, old.Name) + "\n→ " + Path.Combine(target.Folder, name),
            T("替换并备份旧版？", "Replace and back up the old version?", "取代並備份舊版？"),
            T("替换", "Replace", "取代"))) return;
        ct.ThrowIfCancellationRequested();
        var change = new Change(selected with { Name = name }, old, same, name);
        // Confirm against a fixed target. A later launcher selection can never
        // redirect a running download to another instance.
        await context.Window.Run(async job =>
        {
            var transfer = context.Window.TaskProgress();
            var message = T("正在安装 ", "Installing ", "正在安裝 ") + name;
            context.Status(message);
            context.Window.ShowPackHint(message);
            try
            {
                await Task.Run(async () =>
                {
                    if (destination.Location is { } location ? Locate(location, project.Kind) != target :
                        !Directory.Exists(destination.Custom ? target.Folder : selection.Root))
                        throw new IOException(T("目标目录已变更，请重试。", "Destination changed. Try again.", "目標目錄已變更，請重試。"));
                    await installer.Apply(target, local, [change], job, transfer);
                }, job);
            }
            catch (Exception ex) when (!job.IsCancellationRequested)
            {
                invalidateVersions?.Invoke();
                throw new IOException(work.Describe(ex), ex);
            }
            finally { context.Window.ClearPackHint(message); }
            packDestinations[project.Kind] = (selection, destination);
            context.Status(T("已安装 ", "Installed ", "已安裝 ") + name, HintKind.Green);
        });
    }
}
