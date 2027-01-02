using Avalonia.Controls;
using Avalonia.Layout;
using JimmCL.Desktop.ResourcesUi;
using Drop = JimmCL.Desktop.ResourcesUi.DroppedFileKind;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    static bool IsLocalArchive(DroppedFile file) =>
        file.Kind is Drop.ResourcePack or Drop.ShaderPack or Drop.World or Drop.DataPack or Drop.MixedPack;

    // Only the visible label drops Minecraft's colour/formatting codes.
    // The source path and on-disk name must remain byte-for-byte compatible.
    static string DropLabel(string path)
    {
        var name = Path.GetFileName(path);
        var clean = System.Text.RegularExpressions.Regex.Replace(name, "§[0-9a-fklmnorA-FKLMNOR]", "").Trim();
        return clean.Length > Path.GetExtension(name).Length ? clean : name;
    }

    string DropSkipped => T("已取消或跳过", "Canceled or skipped", "已取消或略過");
    string ArchiveErrorMessage(Exception error) => DroppedFiles.ArchiveError(error) switch
    {
        DroppedArchiveError.Unsafe => T("压缩包中有不安全或重复的路径，无法安装。",
            "This archive contains unsafe or conflicting paths.", "壓縮檔中有不安全或重複的路徑，無法安裝。"),
        DroppedArchiveError.TooLarge => T("压缩包内容过大或文件过多，无法安装。",
            "This archive is too large or has too many entries.", "壓縮檔內容過大或檔案過多，無法安裝。"),
        DroppedArchiveError.MultipleRoots => T("压缩包内有多份资源，请分别拖入要安装的包。",
            "Multiple resources found. Drop each package separately.", "壓縮檔內有多份資源，請分別拖入要安裝的套件。"),
        DroppedArchiveError.Unsupported => T("未识别出 Minecraft 资源。请检查 ZIP 内是否另有需要安装的压缩包。",
            "No Minecraft resource found. Check whether the ZIP contains another package to install.",
            "未辨識出 Minecraft 資源。請檢查 ZIP 內是否另有需要安裝的壓縮檔。"),
        _ => T("无法读取压缩包或资源信息，请检查文件是否完整、是否加密。",
            "Cannot read the archive or its metadata. Check for damage or encryption.",
            "無法讀取壓縮檔或資源資訊，請檢查檔案是否完整、是否加密。")
    };

    static bool MatchesDropPage(string path, bool dataPage)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return dataPage ? path.EndsWith(".zip.disabled", StringComparison.OrdinalIgnoreCase) : Directory.Exists(path);
        try
        {
            var kind = DroppedFiles.Inspect(path).Kind;
            return dataPage ? kind is Drop.DataPack or Drop.MixedPack : kind == Drop.World;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException) { return false; }
    }

    async Task<DroppedFile?> ResolveMixedPack(DroppedFile file)
    {
        var textures = new RadioButton { Name = "DropAsResource", GroupName = "DropType",
            Content = T("作为资源包安装到游戏版本", "Install as a resource pack for a version", "作為資源包安裝到遊戲版本") };
        var data = new RadioButton { Name = "DropAsData", GroupName = "DropType",
            Content = T("作为数据包安装到存档", "Install as a data pack in a world", "作為資料包安裝到存檔") };
        if (!await PromptAsync("", T("选择安装方式", "Choose how to install", "選擇安裝方式"),
            T("下一步", "Next", "下一步"), [], content: Column(Text(DropLabel(file.Path), 17),
            Text(T("这个包同时包含资源和数据。", "This package contains both assets and data.", "這個套件同時包含資源和資料。")),
            textures, data))) return null;
        return file with { Kind = textures.IsChecked == true ? Drop.ResourcePack : Drop.DataPack };
    }

    async Task<SaveDataPackStore?> ChooseDropWorld(string instance, CancellationToken ct)
    {
        var worlds = await Task.Run(() => new InstanceSaveStore(instance).List(false, ct)
            .Where(w => w.HasLevel).OrderByDescending(w => w.Modified).ToArray(), ct);
        if (worlds.Length == 0) throw new InvalidDataException(T("所选版本没有可用存档，请先创建或导入一个世界。",
            "Create or import a world for this version first.", "所選版本沒有可用存檔，請先建立或匯入一個世界。"));
        var picker = new ComboBox { Name = "DroppedWorldTarget", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = worlds.Select(w => w.Name).ToArray(), SelectedIndex = 0 };
        var path = Text("");
        void Update()
        {
            if (picker.SelectedIndex >= 0) path.Text = Path.Combine(worlds[picker.SelectedIndex].Folder, "datapacks");
        }
        Update();
        picker.SelectionChanged += (_, _) => Update();
        if (!await PromptAsync("", T("选择目标存档", "Choose destination world", "選擇目標存檔"),
            T("安装", "Install", "安裝"), [], content: Column(picker, path)) || picker.SelectedIndex < 0) return null;
        return new SaveDataPackStore(instance, worlds[picker.SelectedIndex].Folder);
    }

    async Task InstallDroppedArchives(DroppedFile[] files, DesktopContext.InstanceLocation selection,
        List<DropResult> results, CancellationToken ct)
    {
        var resolved = new List<DroppedFile>();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (file.Kind != Drop.MixedPack) resolved.Add(file);
            else if (await ResolveMixedPack(file) is { } chosen) resolved.Add(chosen);
            else results.Add(new(Path.GetFileName(file.Path), false, DropSkipped, Skipped:true));
        }
        // Resolve destinations before a modpack from the same drop changes the
        // selected version. Each kind asks once, even in a large batch.
        foreach (var group in resolved.GroupBy(f => f.Kind))
        {
            var (kind, title, installed) = group.Key switch
            {
                Drop.ResourcePack => (Kind.Resourcepack, T("安装资源包","Install resource pack","安裝資源包"),
                    T("已安装资源包","Resource pack installed","已安裝資源包")),
                Drop.ShaderPack => (Kind.Shader, T("安装光影包","Install shader pack","安裝光影包"),
                    T("已安装光影包","Shader pack installed","已安裝光影包")),
                Drop.World => (Kind.World, T("导入世界存档","Import world","匯入世界存檔"),
                    T("已导入世界存档","World imported","已匯入世界存檔")),
                Drop.DataPack => (Kind.World, T("安装数据包","Install data pack","安裝資料包"),
                    T("已安装数据包","Data pack installed","已安裝資料包")),
                _ => throw new InvalidDataException()
            };
            string? targetError = null;
            ResourcePages.PackDestination? destination = null;
            SaveDataPackStore? store = null;
            string instance = "";
            try
            {
                destination = await resources.ChooseLocalDestination(kind, selection, title,
                    group.Select(f => (DropLabel(f.Path), f.Versions)).ToArray(), group.Key == Drop.DataPack, ct);
                if (destination != null && kind == Kind.World)
                {
                    instance = Path.GetDirectoryName(destination.Target.Folder)!;
                    if (group.Key == Drop.DataPack && (store = await ChooseDropWorld(instance, ct)) == null)
                        destination = null;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            { targetError = ex.Message; }
            foreach (var file in group)
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file.Path);
                if (targetError != null || destination == null)
                {
                    results.Add(new(name, false, targetError ?? DropSkipped, Skipped:targetError == null));
                    continue;
                }
                var target = destination.Target;
                var transfer = TaskProgress();
                transfer.BeginBatch(1, waitForCommit: true);
                var message = title + " · " + DropLabel(name);
                transfer.Report(message);
                ShowPackHint(message);
                try
                {
                    bool changed = await Task.Run(() => destination.Location is { } location
                        ? ResourceQuickInstall.Locate(location, kind) != target
                        : !Directory.Exists(destination.Custom ? target.Folder : selection.Root), ct);
                    if (changed) throw new IOException(T("目标目录已变更，请重试。","Destination changed. Try again.","目標目錄已變更，請重試。"));
                    bool asked = false;
                    Task<bool> Replace(string path)
                    {
                        asked = true;
                        return ctx.WarnAsync(path,
                            T("备份并替换同名文件？","Back up and replace this file?","備份並取代同名檔案？"),
                            T("替换","Replace","取代"));
                    }
                    bool done = true;
                    if (store != null)
                    {
                        var previous = await Task.Run(() => store.Scan("", ct).FirstOrDefault(m =>
                            m.ActiveName.Equals(name, ResourceFiles.IgnoreCase)), ct);
                        if (previous != null && (previous.ArchivePath == file.Path || !await Replace(previous.ArchivePath!)))
                            done = false;
                        else await Task.Run(() => store.Import(file, previous, ct), ct);
                    }
                    else if (group.Key == Drop.World)
                        await Task.Run(() => new InstanceSaveStore(instance).Import(file.Path, ct), ct);
                    else
                        done = await DroppedFiles.InstallResourceAsync(file, target.Folder, ctx, Replace, ct, transfer);
                    var outcome = done ? installed : asked ? DropSkipped :
                        T("目标位置已有相同文件，无需重复安装。","The same file is already installed.","目標位置已有相同檔案，無需重複安裝。");
                    results.Add(new(name, done, outcome, Skipped:!done));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                    System.Text.Json.JsonException or ArgumentException or NotSupportedException or InvalidOperationException)
                {
                    string error = group.Key == Drop.World ? SaveError(ex) :
                        ex is InvalidDataException or System.Text.Json.JsonException ? ArchiveErrorMessage(ex) : ex.Message;
                    results.Add(new(name, false, error));
                }
                finally { transfer.CompleteFile(); ClearPackHint(message); }
            }
        }
    }
}
