using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Clients;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    GameEngine Game => new(ctx.Root);
    static string DisplayName(string id, InstanceSettings settings) => string.IsNullOrWhiteSpace(settings.Name) ? id : settings.Name;
    void Activate(string id)
    {
        ctx.SelectVersion(id);
        cached.Clear();
        _ = Navigate("home");
    }
    void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        ctx.Open(folder);
    }

    async Task MoveGameDirectory()
    {
        if (operation != null || runningGames != 0)
            throw new InvalidOperationException(T("请先关闭游戏并等待任务结束。","Close running games and finish active tasks first.","請先關閉遊戲並等候工作結束。"));
        var original = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ctx.Root));
        var parent = await ctx.ChooseFolderAsync();
        if (parent == null) return;
        var target = Path.GetFullPath(Path.Combine(parent, ".minecraft"));
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!Path.GetFileName(original).Equals(".minecraft",comparison) ||
            Directory.Exists(target) || File.Exists(target) ||
            target.StartsWith(original + Path.DirectorySeparatorChar,comparison) ||
            ctx.Data.StartsWith(original + Path.DirectorySeparatorChar,comparison))
            throw new InvalidOperationException(T("请选择同一磁盘上没有 .minecraft 的其他目录。",
                "Choose a different folder on the same volume without a .minecraft directory.","請選取同一磁碟上沒有 .minecraft 的其他資料夾。"));
        foreach (var path in new[] { original,parent })
            for (DirectoryInfo? dir = new(path); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(T("无法移动链接目录。","Cannot move linked folders.","無法移動連結目錄。"));
        if (!await ctx.ConfirmAsync(T("移动整个游戏目录（含所有存档）？共用此目录的其他启动器也需要重新选择位置。",
            "Move the entire game folder, including worlds? Other launchers sharing it will need the new location.",
            "移動整個遊戲目錄（含所有存檔）？共用此目錄的其他啟動器也需要重新選擇位置。") +
            "\n" + original + "\n→ " + target)) return;
        if (ctx.Root != original || operation != null || runningGames != 0) return;
        var oldProfiles = S.Instances;
        var oldFolders = S.Folders;
        var profiles = oldProfiles.ToDictionary(pair =>
            pair.Key.StartsWith(original + Path.DirectorySeparatorChar,comparison)
                ? Path.Combine(target, Path.GetRelativePath(original,pair.Key)) : pair.Key, pair => pair.Value);
        Directory.Move(original,target);
        try
        {
            S.Instances = profiles;
            S.Root = target;
            S.Folders = oldFolders.Where(f => !f.Equals(original,comparison)).ToList();
            ctx.Save();
        }
        catch
        {
            S.Instances = oldProfiles; S.Root = original; S.Folders = oldFolders;
            Directory.Move(target,original);
            throw;
        }
        cached.Clear();
        RefreshPage();
    }

    int runningGames;
    async Task Launch(CancellationToken token)
    {
        var engine = Game;
        string id = ctx.Version;
        var instance = ctx.For(id);
        string? address = null;
        int port = 25565;
        if (instance.Server.Trim() is { Length: > 0 } server)
        {
            var uri = new Uri("minecraft://" + server);
            address = uri.Host; port = uri.Port > 0 ? uri.Port : 25565;
        }
        int mode = instance.WindowMode ?? (instance.FullScreen ? 1 : instance.Width != 960 || instance.Height != 540 ? 2 : 0);
        var options = new GameOptions(string.IsNullOrWhiteSpace(instance.JavaPath) ? ctx.JavaPath : instance.JavaPath,
            instance.MemoryMb > 0 ? instance.MemoryMb : S.MemoryMb,
            ctx.UsesIsolation(id), string.IsNullOrEmpty(instance.Jvm) ? S.Jvm : instance.Jvm,
            string.IsNullOrEmpty(instance.Arguments) ? S.Arguments : instance.Arguments)
        {
            Width = mode == 2 ? instance.Width : S.WindowMode == 2 ? S.LaunchWidth : 960,
            Height = mode == 2 ? instance.Height : S.WindowMode == 2 ? S.LaunchHeight : 540,
            FullScreen = mode == 1 || (mode == 0 && S.WindowMode == 1),
            Server = address, ServerPort = port, OfflineSkinPath = ctx.Account.Type == "legacy" ? ctx.OfflineSkinPath : null
        };
        Report(T("正在准备游戏…","Preparing Minecraft…","正在準備遊戲…"));
        var account = await ctx.GetAccountAsync(token);
        var process = await engine.LaunchAsync(id, account, options, new Progress<string>(ctx.Status), token);
        runningGames++;
        playlist.OnGameStarted();
        Report(T("游戏已启动","Minecraft started","遊戲已啟動") + " · " + id);
        var visibility = S.VisibilityMode ?? (S.HideDuringPlay ? 2 : 4);
        if (visibility == 0) { Close(); return; }
        if (visibility is 1 or 2) Hide();
        if (visibility == 3) WindowState = WindowState.Minimized;
        _ = WaitForGame();
        async Task WaitForGame()
        {
            try
            {
                await process.WaitForExitAsync(closing.Token);
                if (disposed) return;
                runningGames--;
                playlist.OnGameExited();
                if (visibility == 1 && runningGames == 0) { Close(); return; }
                if (!IsVisible && runningGames == 0) Show();
                Report($"{id} · {T("游戏已退出","Game exited","遊戲已結束")} ({process.ExitCode})");
                if (process.ExitCode != 0 && await ctx.ConfirmAsync(T("要打开百宝箱分析崩溃日志吗？","Open Toolbox to inspect the crash log?","要開啟百寶箱分析當機記錄嗎？")))
                    await Navigate("tools");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Report(ex.Message); }
        }
    }

    static NumericUpDown Number(int value,int min,int max,int step = 1) =>
        new() { Minimum = min, Maximum = max, Increment = step, Value = Math.Clamp(value,min,max), MinWidth = 122, FormatString = "0" };

}
