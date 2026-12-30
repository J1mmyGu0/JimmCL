using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.Social;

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

    // Mirrors GameFolderMigration.MoveMinecraft. No recursive copies, deletes
    // or merges. Only the selected, confirmed .minecraft folder can move.
    internal async Task<string> MoveGameDirectory(Maintenance.ImportPlan plan,bool preview)
    {
        string original = Path.TrimEndingDirectorySeparator(Path.GetFullPath(plan.Preferences.Root ??
            Path.Combine(Path.GetDirectoryName(plan.Source) ?? plan.Source,".minecraft")));
        string target = Path.GetFullPath(Path.Combine(ctx.Data,"Minecraft"));
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        void Validate()
        {
            if (!Directory.Exists(original) || !Path.GetFileName(original).Equals(".minecraft",comparison) ||
                !Directory.Exists(Path.Combine(original,"versions")) || Directory.Exists(target) || File.Exists(target) ||
                !string.Equals(Path.GetPathRoot(original),Path.GetPathRoot(target),comparison) ||
                target.StartsWith(original + Path.DirectorySeparatorChar,comparison) ||
                plan.Source.StartsWith(original + Path.DirectorySeparatorChar,comparison))
                throw new IOException(T("未找到可移动的 .minecraft，或目标已存在。","No movable .minecraft was found, or the destination already exists.","找不到可移動的 .minecraft，或目標已存在。"));
            foreach (var path in new[] { original,ctx.Data })
                for (DirectoryInfo? dir = new(path); dir != null; dir = dir.Parent)
                    if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException(T("无法移动链接目录。","Cannot move linked folders.","無法移動連結目錄。"));
            if (!preview && IsGameOrDownloadBusy)
                throw new InvalidOperationException(T("请先关闭游戏并等待任务结束。","Close running games and finish active tasks first.","請先關閉遊戲並等候工作結束。"));
        }
        Validate();
        var paths = original + "\n→ " + target;
        if (preview) return paths;
        if (!await ctx.WarnAsync(T("移动整个游戏目录（含所有存档）？共用此目录的其他启动器也需要重新选择位置。",
            "Move the entire game folder, including worlds? Other launchers sharing it will need the new location.",
            "移動整個遊戲目錄（含所有存檔）？共用此目錄的其他啟動器也需要重新選擇位置。") +
            "\n" + paths)) return "";
        Validate();
        bool selected = Path.TrimEndingDirectorySeparator(ctx.Root).Equals(original,comparison);
        var previousRoot = S.Root;
        var oldProfiles = S.Instances;
        var oldFolders = S.Folders;
        var profiles = oldProfiles.ToDictionary(pair =>
            pair.Key.StartsWith(original + Path.DirectorySeparatorChar,comparison)
                ? Path.Combine(target, Path.GetRelativePath(original,pair.Key)) : pair.Key, pair => pair.Value);
        Directory.Move(original,target);
        try
        {
            S.Instances = profiles;
            if (selected) S.Root = target;
            S.Folders = oldFolders.Where(f => !f.Equals(original,comparison)).ToList();
            if (!S.Folders.Contains(target)) S.Folders.Add(target);
            ctx.Save();
        }
        catch
        {
            S.Instances = oldProfiles; S.Root = previousRoot; S.Folders = oldFolders;
            Directory.Move(target,original);
            throw;
        }
        VersionDisplay.Move(original,target);
        plan.Preferences.Root = target;
        cached.Clear();
        return T("已移动到 ","Moved to ","已移動至 ") + target;
    }

    readonly GamePresence gamePresence = new();
    int runningGames => gamePresence.Count;
    internal string SocialGame => gamePresence.Current;
    partial void OnSocialGameChanged();
    // ModLaunch.vb, resolution_width / resolution_height. PanForm excludes
    // the launcher's outer shadow. Minecraft consumes pixels, not Avalonia DIP.
    internal static GameOptions LaunchOptions(DesktopSettings settings, InstanceSettings instance,
        string? javaPath, bool isolate, Size launcher, double scale)
    {
        // Before WindowMode was saved, a 960x540 instance meant "inherit".
        int mode = instance.WindowMode ?? (instance.FullScreen ? 1 :
            instance.Width != 960 || instance.Height != 540 ? 2 : 0);
        (int width, int height) = mode == 2 ? (instance.Width, instance.Height) :
            mode != 0 ? (854, 480) : settings.WindowMode switch
            {
                2 => (settings.LaunchWidth, settings.LaunchHeight),
                3 when launcher.Width > 0 && launcher.Height > 29.5 && scale > 0 =>
                    ((int)Math.Round(launcher.Width * scale), (int)Math.Round((launcher.Height - 29.5) * scale)),
                _ => (854, 480)
            };
        return new GameOptions(string.IsNullOrWhiteSpace(instance.JavaPath) ? javaPath : instance.JavaPath,
            instance.MemoryMb > 0 ? instance.MemoryMb : settings.MemoryMb, isolate,
            string.IsNullOrEmpty(instance.Jvm) ? settings.Jvm : instance.Jvm,
            string.IsNullOrEmpty(instance.Arguments) ? settings.Arguments : instance.Arguments)
        {
            Width = Math.Max(100,width), Height = Math.Max(100,height),
            GameTitle = settings.GameTitle, GameInfo = settings.GameInfo, GamePriority = settings.GamePriority,
            AutoMemory = instance.MemoryMb <= 0 && settings.AutoMemory, OptimizeMemory = settings.OptimizeMemory,
            FullScreen = mode == 1 || (mode == 0 && settings.WindowMode == 1)
        };
    }

    async Task Launch(CancellationToken token) => await Launch(token, new LaunchRun());
    async Task Launch(CancellationToken token, LaunchRun run,string? launchId = null,System.Net.IPEndPoint? friendRoom = null)
    {
        var engine = Game;
        string id = launchId ?? ctx.Version;
        var instance = ctx.For(id);
        string? address = null;
        int port = 25565;
        if (friendRoom != null) { address = friendRoom.Address.ToString(); port = friendRoom.Port; }
        else if (instance.Server.Trim() is { Length: > 0 } server)
        {
            var uri = new Uri("minecraft://" + server);
            address = uri.Host; port = uri.Port > 0 ? uri.Port : 25565;
        }
        var options = LaunchOptions(S, instance, ctx.JavaPath, ctx.UsesIsolation(id), frame.Bounds.Size, RenderScaling) with
        {
            Server = address, ServerPort = port, OfflineSkinPath = ctx.Account.Type == "legacy" ? ctx.OfflineSkinPath : null
        };
        Report(T("正在备份存档与配置…","Backing up saves and config…","正在備份存檔與設定…"));
        Maintenance.InstanceBackupInfo? launchBackup = null;
        string instanceDir = Maintenance.InstanceBackups.InstanceDirectory(ctx, id);
        try
        {
            if (Maintenance.InstanceBackups.PendingCrash(ctx, id, instanceDir) is { } crash)
            {
                bool restore = await ctx.ConfirmAsync(
                    T("检测到上次游戏异常退出。是否一键回滚存档与配置到启动前的自动备份？",
                        "The previous game session exited abnormally. Roll saves and config back to the pre-launch backup?",
                        "偵測到上次遊戲異常結束。是否一鍵還原存檔與設定到啟動前的自動備份？"),
                    T("异常退出恢复","Crash recovery","異常結束復原"), T("一键回滚","Roll back","一鍵還原"));
                if (restore)
                {
                    int restored = await Task.Run(() => Maintenance.InstanceBackups.RestoreAsync(ctx, id, instanceDir, crash, token), token);
                    Maintenance.InstanceBackups.DismissCrash(ctx, id);
                    Report(T($"已回滚 {restored} 个文件","Rolled back "+restored+" files","已還原 "+restored+" 個檔案"), HintKind.Green);
                }
                else Maintenance.InstanceBackups.DismissCrash(ctx, id);
            }
            launchBackup = await Task.Run(() => Maintenance.InstanceBackups.CreateBackup(ctx, id, instanceDir, true, token), token);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Report(T("自动备份存档失败：","Automatic save backup failed: ","自動備份存檔失敗：") + ex.Message, HintKind.Red); }
        Report(T("正在准备游戏…","Preparing Minecraft…","正在準備遊戲…"));
        var process = await engine.LaunchAsync(id, options, ctx.GetAccountAsync,
            TaskProgress(), run, token);
Maintenance.InstanceBackups.MarkRunning(ctx, id, launchBackup?.Archive, process.Id);
        gamePresence.Started(run);
        OnSocialGameChanged();
        playlist.OnGameStarted();
        Report(T("游戏已启动","Minecraft started","遊戲已啟動") + " · " + id, HintKind.Green);
        var playStarted = DateTime.Now;
        var visibility = S.VisibilityMode ?? (S.HideDuringPlay ? 2 : 4);
        _ = WaitForGame();
        if (visibility == 0) { Close(); return; }
        if (visibility is 1 or 2) Hide();
        if (visibility == 3) WindowState = WindowState.Minimized;
        async Task WaitForGame()
        {
            try
            {
                await process.WaitForExitAsync(closing.Token);
                Maintenance.InstanceBackups.MarkExited(ctx, id, process.Id, process.ExitCode);
                if (disposed) return;
                gamePresence.Exited(run);
                OnSocialGameChanged();
                playlist.OnGameExited();
                if (visibility == 1 && runningGames == 0) { Close(); return; }
                if (!IsVisible && runningGames == 0) Show();
                Report($"{id} · {T("游戏已退出","Game exited","遊戲已結束")} ({process.ExitCode})");
            }
            catch (OperationCanceledException)
            {
                // The launcher is closing while the game may still be running. Stop
                // treating this session as crash-monitored so a normal exit later is
                // not reported as a crash on the next launch.
                try
                {
                    if (process.HasExited) Maintenance.InstanceBackups.MarkExited(ctx, id, process.Id, process.ExitCode);
                    else Maintenance.InstanceBackups.DismissCrash(ctx, id);
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
            }
            catch (Exception ex) { Report(ex.Message, HintKind.Red); }
            finally
            {
                PlaytimeStore.AddSession(ctx.Data, id, playStarted, DateTime.Now);
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (!disposed && !closing.IsCancellationRequested && current == "home" && launchingHome == null)
                        ctx.Refresh();
                }, Avalonia.Threading.DispatcherPriority.Background);
            }
        }
    }

    static NumericUpDown Number(int value,int min,int max,int step = 1) =>
        new() { Minimum = min, Maximum = max, Increment = step, Value = Math.Clamp(value,min,max), MinWidth = 122, FormatString = "0" };

}
