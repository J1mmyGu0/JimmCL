using System.Collections.Concurrent;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    // Resolves required dependencies recursively for the current instance profile and
    // installs the newest compatible release of each one. Existing files are skipped.
    private async Task InstallDependenciesAsync(Project root, IReadOnlyList<string> initialIds,
        Dictionary<string, Project> projectCache, CancellationToken ct)
    {
        var profile = ResourceFiles.Profile(context);
        if (profile.Game.Length == 0 || (root.Kind == Kind.Mod && profile.Loader.Length == 0))
            throw new InvalidOperationException(T("当前实例无法识别游戏版本或 Mod 加载器，请先选择已安装的版本。",
                "The current instance has no recognized game version or mod loader. Select an installed version first.",
                "目前實例無法辨識遊戲版本或 Mod 載入器，請先選擇已安裝的版本。"));

        var queue = new Queue<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in initialIds.Concat(projectCache.Keys))
            if (id.Length > 0 && id != root.Id && seen.Add(id)) queue.Enqueue(id);
        var plan = new List<(Project Project, ResourceFile File)>();
        var missing = new List<string>();
        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string id = queue.Dequeue();
            if (!projectCache.TryGetValue(id, out var dependency))
            {
                try { dependency = await catalog.GetProject(root.Source, id, ct); }
                catch (Exception) when (!ct.IsCancellationRequested) { missing.Add(id); continue; }
                projectCache[id] = dependency;
            }
            List<ResourceFile> versions;
            try { versions = await catalog.Versions(dependency, ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { missing.Add(dependency.Name); continue; }
            var file = versions
                .Where(v => v.Supports(profile.Game, profile.Loader) &&
                    v.Hash.Length is 40 or 128 && v.Hash.All(Uri.IsHexDigit) && v.Size > 0)
                .OrderByDescending(v => v.Channel.Equals("release", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(v => v.Published, StringComparer.Ordinal)
                .FirstOrDefault();
            if (file == null)
            {
                missing.Add(dependency.Name);
                continue;
            }
            plan.Add((dependency, file));
            foreach (string next in file.Required)
                if (next.Length > 0 && next != root.Id && seen.Add(next)) queue.Enqueue(next);
        }

        if (plan.Count == 0)
        {
            string detail = missing.Count > 0 ? "\n" + T("未找到兼容版本：", "No compatible version found: ", "找不到相容版本：") + string.Join("、", missing.Distinct()) : "";
            throw new InvalidOperationException(T("未找到当前实例可用的前置资源。", "No compatible dependencies were found for this instance.", "找不到目前實例可用的前置資源。") + detail);
        }

        var summary = string.Join("\n", plan.Take(12).Select(p => $"· {p.Project.Name}  {p.File.Version}"));
        if (plan.Count > 12) summary += "\n… +" + (plan.Count - 12);
        string message = T($"将为当前实例（{profile.Game} · {profile.Loader} {profile.LoaderVersion}）安装 {plan.Count} 个前置资源：",
            $"Install {plan.Count} dependencies for {profile.Game} · {profile.Loader} {profile.LoaderVersion}:",
            $"將為目前實例（{profile.Game} · {profile.Loader} {profile.LoaderVersion}）安裝 {plan.Count} 個前置資源：")
            + "\n" + summary;
        if (missing.Count > 0)
            message += "\n\n" + T("以下前置未找到兼容版本，将跳过：", "Skipped (no compatible version): ", "以下前置找不到相容版本，將略過：") + string.Join("、", missing.Distinct());
        if (!await context.ConfirmAsync(message, T("一键安装前置", "Install dependencies", "一鍵安裝前置"),
                T("安装", "Install", "安裝"))) return;

        string folder = ResourceFiles.DirectoryFor(context.Instance, "mods");
        var failures = new ConcurrentBag<string>();
        int installed = 0, skipped = 0, completed = 0;
        var transfer = context.Window.TaskProgress();
        transfer.BeginBatch(plan.Count);
        await ResourceFiles.ForEachParallelAsync(plan, ResourceFiles.ResourceParallelism, async (item, _, token) =>
        {
            token.ThrowIfCancellationRequested();
            try
            {
                string name = ResourceFiles.Leaf(item.File.Name);
                string target = ResourceFiles.Resolve(folder, name);
                if (File.Exists(target))
                {
                    bool same = item.File.Hash.Length == 40 &&
                        (await ResourceFiles.Sha1(target, token)).Equals(item.File.Hash, StringComparison.OrdinalIgnoreCase);
                    if (same || item.File.Hash.Length != 40)
                    {
                        Interlocked.Increment(ref skipped);
                        return;
                    }
                    throw new IOException(T("已存在同名但不同版本的文件：", "A different file with the same name exists: ", "已存在同名但不同版本的檔案：") + name);
                }
                await ResourceFiles.Download(context.Http, item.File, folder, Kind.Mod, token, transfer, resetBatch: false);
                Interlocked.Increment(ref installed);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                failures.Add(item.Project.Name + " · " + ex.Message);
            }
            finally
            {
                int done = Interlocked.Increment(ref completed);
                transfer.Report($"{item.Project.Name} · {done}/{plan.Count}");
            }
        }, ct);

        string result = T($"前置安装完成：已安装 {installed} 个，跳过 {skipped} 个。",
            $"Dependencies installed: {installed} installed, {skipped} skipped.",
            $"前置安裝完成：已安裝 {installed} 個，略過 {skipped} 個。");
        if (!failures.IsEmpty)
        {
            result += " " + T($"失败 {failures.Count} 个：", $"{failures.Count} failed: ", $"失敗 {failures.Count} 個：") +
                string.Join("；", failures.Take(4));
            context.Status(result, HintKind.Red);
        }
        else context.Status(result, HintKind.Green);
    }
}