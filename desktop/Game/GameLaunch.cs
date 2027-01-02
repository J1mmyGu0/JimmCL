using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    public Task<Process> LaunchAsync(string id, GameAccount account, GameOptions options,
        IProgress<string> progress, CancellationToken ct)
        => LaunchCoreAsync(id, options, _ => Task.FromResult(account), progress, new LaunchRun(), ct);

    public Task<Process> LaunchAsync(string id, GameAccount account, GameOptions options,
        IProgress<string> progress, LaunchRun run, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(run);
        return LaunchCoreAsync(id, options, _ => Task.FromResult(account), progress, run, ct);
    }

    // PlayPages uses this overload so account resolution/refresh happens inside the
    // Login step, after Java, matching WPF's loader order (Java, Login, Files, ...).
    public Task<Process> LaunchAsync(string id, GameOptions options,
        Func<CancellationToken, Task<GameAccount>> resolveAccount, IProgress<string> progress,
        LaunchRun run, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resolveAccount);
        ArgumentNullException.ThrowIfNull(run);
        return LaunchCoreAsync(id, options, resolveAccount, progress, run, ct);
    }

    private async Task<Process> LaunchCoreAsync(string id, GameOptions options,
        Func<CancellationToken, Task<GameAccount>> resolveAccount, IProgress<string> progress,
        LaunchRun run, CancellationToken ct)
    {
        Process? process = null;
        string? natives = null;
        bool windowSeen = false;
        void Begin(LaunchStepId step)
        {
            ct.ThrowIfCancellationRequested();
            run.Start(step);
        }
        try
        {
            progress.Report($"Minecraft · {id}");
            Begin(LaunchStepId.Java);
            var plan = await PlanAsync(id, ct).ConfigureAwait(false);
            var game = plan.Game;
            string java = string.IsNullOrWhiteSpace(options.JavaPath)
                ? await SelectJavaAsync(game.Major, game.Component, progress, ct, run).ConfigureAwait(false)
                : options.JavaPath.Trim().Trim('"');
            if (Directory.Exists(java)) java = Path.Combine(java, "bin", JavaExecutable);
            run.Complete(LaunchStepId.Java);

            Begin(LaunchStepId.Login);
            var account = await resolveAccount(ct).ConfigureAwait(false);
            LaunchPolicy.RequireOnline(account);
            if (string.IsNullOrWhiteSpace(account.Name) || string.IsNullOrWhiteSpace(account.Uuid))
                throw new ArgumentException("Select a player profile.", nameof(resolveAccount));
#if !JIMMCL_ONLINE_ONLY
            var authentication = await AuthenticationArgumentsAsync(account, ct).ConfigureAwait(false);
#endif
            run.Complete(LaunchStepId.Login);

            Begin(LaunchStepId.Files);
            await DownloadPreparedAsync(plan, false, progress, ct, run).ConfigureAwait(false);
            run.Complete(LaunchStepId.Files);

            string folder = options.Isolate ? VersionDirectory(id) : home;
            natives = Path.Combine(home, "bin", "JimmCL-" + Guid.NewGuid().ToString("N"));
            string logs = Directory.CreateDirectory(Path.Combine(folder, "logs")).FullName;

            Begin(LaunchStepId.Arguments);
            if (options.OptimizeMemory)
                await Task.Run(Utility.UtilityPages.OptimizeManagedMemory, ct).ConfigureAwait(false);
            var (minecraft, loader) = Describe(id);
            if (loader == "Cleanroom") DisableCleanroomSplash(folder);
            if (options.AutoMemory)
            {
                int mods = loader is "" or "OptiFine" ? 0 : LaunchMemory.ModCount(folder);
                options = options with { MemoryMb = LaunchMemory.AutomaticMb(LaunchMemory.Read().Available,loader,mods) };
            }
            options = options with { GameInfo = LaunchText(options.GameInfo, id, minecraft, account.Name, DateTime.Now) };
            var args = BuildArguments(game, id, folder, natives, account, options);
#if !JIMMCL_ONLINE_ONLY
            args.InsertRange(0, authentication);
#endif
            // A single long Windows command line can exceed CreateProcess' limit with modded classpaths.
            if (OperatingSystem.IsWindows() && game.Major >= 9 && args.Sum(item => item.Length + 3) > 30000)
            {
                int main = args.IndexOf(Last(game.Chain, "mainClass")!.ToString());
                string file = Path.Combine(natives, "jvm.args");
                Directory.CreateDirectory(natives);
                var lines = args.Take(main).Select(value => "\"" +
                    value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"");
                await File.WriteAllLinesAsync(file, lines, new UTF8Encoding(false), ct).ConfigureAwait(false);
                args = args.Skip(main).ToList();
                args.Insert(0, "@" + file);
            }
            run.Complete(LaunchStepId.Arguments);

            Begin(LaunchStepId.Natives);
            await ExtractNativesAsync(game.Libraries, natives, ct).ConfigureAwait(false);
            run.Complete(LaunchStepId.Natives);

            Begin(LaunchStepId.PreLaunch);
            await ConfigureSkinAsync(game, folder, account.Type == "legacy" ? options.OfflineSkinPath : null, ct)
                .ConfigureAwait(false);
            run.Complete(LaunchStepId.PreLaunch);

            // This port has no user-defined launch commands; the step still exists to keep WPF's weights.
            Begin(LaunchStepId.CustomCommand);
            run.Complete(LaunchStepId.CustomCommand);

            Begin(LaunchStepId.StartProcess);
            var start = new ProcessStartInfo(java)
            {
                UseShellExecute = false, WorkingDirectory = folder, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true
            };
            // Catalogue credentials belong to the launcher, not to the game or its mods.
            start.Environment.Remove("JIMMCL_CURSEFORGE_API_KEY");
            start.Environment.Remove("JIMMCL_BUILDER_MOD_API_KEY");
            foreach (string argument in args) start.ArgumentList.Add(argument);
            progress.Report($"{id} · Java {game.Major}");
            if (run.ValidateFriendConnection != null)
                await run.ValidateFriendConnection().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var startedUtc = DateTime.UtcNow;
            process = Process.Start(start) ?? throw new InvalidOperationException("Java did not start.");
            if (options.GamePriority is 0 or 2)
            {
                try { process.PriorityClass = Priority(options.GamePriority); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or NotSupportedException or InvalidOperationException)
                {
                    progress.Report("Java · " + ex.Message);
                }
            }
            run.World = new LanWorld(process);
            string logPath = Path.Combine(logs, $"JimmCL-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{process.Id}.log");
            var drain = FollowGameAsync(process, logPath, natives, account.AccessToken, run.World);
            run.Diagnostics = new CrashSession(folder,startedUtc,process.Id,logPath,drain,minecraft,loader).Track();
            run.Complete(LaunchStepId.StartProcess);

            Begin(LaunchStepId.WaitWindow);
            await WaitForGameWindowAsync(process, ct, OperatingSystem.IsWindows()).ConfigureAwait(false);
            windowSeen = true;
            _ = WatchTitle(process, options.GameTitle, id, minecraft, account.Name);
            run.Complete(LaunchStepId.WaitWindow);

            Begin(LaunchStepId.End);
            run.StartedGame = (minecraft, loader);
            run.Complete(LaunchStepId.End);
            return process;
        }
        catch (OperationCanceledException)
        {
            run.Diagnostics?.Untrack();
            run.Cancel();
            if (!windowSeen) StopUnlaunchedProcess(process);
            if (process is null && natives is not null) CleanupNatives(natives);
            throw;
        }
        catch (Exception error)
        {
            if (error is not GameWindowExit) run.Diagnostics?.Untrack();
            run.Fail();
            if (!windowSeen) StopUnlaunchedProcess(process);
            if (process is null && natives is not null) CleanupNatives(natives);
            throw;
        }
    }

    internal static async Task WaitForGameWindowAsync(Process process, CancellationToken ct, bool supportsWindowHandle)
    {
        // MainWindowHandle always returns zero on Unix. Give the JVM a short
        // grace period for startup errors, then let PlayPages track its lifetime.
        var timeout = supportsWindowHandle ? TimeSpan.FromSeconds(60) : TimeSpan.FromMilliseconds(1500);
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            process.Refresh();
            if (process.HasExited)
                throw new GameWindowExit(process.ExitCode);
            if (supportsWindowHandle && process.MainWindowHandle != IntPtr.Zero) return;
            if (Stopwatch.GetElapsedTime(started) >= timeout) return;
            await Task.Delay(150, ct).ConfigureAwait(false);
        }
    }

    private static void StopUnlaunchedProcess(Process? process)
    {
        if (process is null) return;
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
                                       or System.ComponentModel.Win32Exception or IOException)
        {
            // The process exited or could not be signalled; launch cancellation still completes.
        }
    }

    private List<string> BuildArguments(Prepared game, string id, string folder, string natives,
        GameAccount account, GameOptions options)
    {
        var ordered = OrderClasspath(game.Libraries.Select(library =>
            (library.Coordinate, library.Extract, library.File.Path)));
        string classpath = string.Join(Path.PathSeparator.ToString(), ordered.Append(game.Client));
        var (server, port) = ServerAddress(options.Server, options.ServerPort);
        string address = server.Contains(':') ? $"[{server}]:{port}" : $"{server}:{port}";
        string token = account.Type == "legacy" && account.AccessToken.Length == 0 ? "0" : account.AccessToken;
        var variables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["natives_directory"] = natives, ["pure_directory"] = home,
            ["classpath"] = classpath, ["classpath_separator"] = Path.PathSeparator.ToString(),
            ["library_directory"] = Libraries, ["libraries_directory"] = Libraries,
            ["primary_jar"] = game.Client, ["launcher_name"] = "JimmCL",
            ["launcher_version"] = JimmCL.Desktop.Updates.UpdateReleaseParser.CurrentVersion(),
            ["version_name"] = id, ["version_type"] = options.GameInfo,
            ["game_directory"] = folder, ["assets_root"] = Assets, ["assets_index_name"] = game.AssetId,
            ["game_assets"] = Path.Combine(Assets, "virtual", game.AssetId),
            ["auth_player_name"] = account.Name, ["auth_uuid"] = account.Uuid.Replace("-", ""),
            ["auth_access_token"] = token, ["access_token"] = token,
            ["auth_session"] = token, ["user_type"] = account.Type,
            ["auth_xuid"] = account.Xuid, ["xuid"] = account.Xuid,
            ["clientid"] = account.ClientId, ["client_id"] = account.ClientId,
            ["user_properties"] = "{}", ["profile_properties"] = "{}",
            ["resolution_width"] = options.Width.ToString(), ["resolution_height"] = options.Height.ToString(),
            ["quickPlaySingleplayer"] = options.World ?? "",
            ["quickPlayMultiplayer"] = address, ["quickPlayPath"] = Path.Combine(folder, "quickPlay", "log.json"),
            ["path"] = game.Logging ?? ""
        };
        string Expand(string value) => Regex.Replace(value, @"\$\{(\w+)\}", match =>
            variables.GetValueOrDefault(match.Groups[1].Value, match.Value));
        string main = Last(game.Chain, "mainClass")?.ToString()
            ?? throw new InvalidDataException("Minecraft main class is missing.");
        var jvm = new List<string>();
        var args = new List<string>();
        foreach (var profile in game.Chain)
        {
            if (profile["minecraftArguments"] is { } legacy)
            {
                args.Clear();
                args.AddRange(SplitArguments(legacy.ToString()));
            }
            jvm.AddRange(ReadArguments(profile["arguments"]?["jvm"], options));
            args.AddRange(ReadArguments(profile["arguments"]?["game"], options));
        }
        if (options.GameInfo.Length == 0)
            for (int i = args.Count - 2; i >= 0; i--)
                if (args[i] == "--versionType" && args[i + 1] == "${version_type}") args.RemoveRange(i,2);
        if (!jvm.Any(x => x.StartsWith("-Djava.library.path="))) jvm.Add("-Djava.library.path=" + natives);
        if (game.Libraries.Any(library => library.Coordinate.StartsWith("org.lwjgl:", StringComparison.OrdinalIgnoreCase)))
            jvm.Add("-Dorg.lwjgl.system.SharedLibraryExtractPath=" + Path.Combine(natives, "lwjgl3"));
        if (OperatingSystem.IsMacOS() && !jvm.Contains("-XstartOnFirstThread")) jvm.Add("-XstartOnFirstThread");
        if (!jvm.Any(x => x is "-cp" or "-classpath" or "--class-path"))
        {
            jvm.Add("-cp");
            jvm.Add(classpath);
        }
        if (game.Logging is not null && Last(game.Chain, "logging")?["client"]?["argument"] is { } config)
            jvm.Add(config.ToString());
        jvm.Add("-Xmx" + Math.Max(options.MemoryMb, 256) + "M");
        jvm.AddRange(SplitArguments(options.ExtraJvm));
        if (options.Width > 0 && options.Height > 0 && !args.Contains("--width"))
            args.AddRange(["--width", options.Width.ToString(), "--height", options.Height.ToString()]);
        if (options.FullScreen && !args.Contains("--fullscreen")) args.Add("--fullscreen");
        if (server.Length > 0 && !args.Contains("--quickPlayMultiplayer") && !args.Contains("--server"))
        {
            if (DateTimeOffset.TryParse(game.Chain[0]["releaseTime"]?.ToString(), out var release) &&
                release > new DateTimeOffset(2023, 4, 4, 0, 0, 0, TimeSpan.Zero))
                args.AddRange(["--quickPlayMultiplayer", address]);
            else args.AddRange(["--server", server, "--port", port.ToString()]);
        }
        args.AddRange(SplitArguments(options.ExtraGame));
        if (options.World is { Length: > 0 } world) SelectLocalWorld(args,folder,world);
        return jvm.Append(main).Concat(args).Select(Expand).ToList();
    }

    /// <summary>
    /// Classpath precedence for Cleanroom: LWJGL3 main/native jars, then its lwjgly compatibility
    /// layer, then the remaining libraries (including legacy LWJGL2). Other instances keep their
    /// original library order.
    /// </summary>
    internal static List<string> OrderClasspath(IEnumerable<(string Coordinate, bool Extract, string Path)> libraries)
    {
        var original = libraries.ToList();
        bool lwjgl3 = original.Any(library => library.Coordinate.StartsWith("org.lwjgl:", StringComparison.OrdinalIgnoreCase));
        if (!lwjgl3)
            return original.Where(library => !library.Extract).Select(library => library.Path).ToList();
        var lwjgl = new List<string>();
        var compat = new List<string>();
        string? optifine = null;
        var other = new List<string>();
        foreach (var library in original)
        {
            bool isLwjgl3 = library.Coordinate.StartsWith("org.lwjgl:", StringComparison.OrdinalIgnoreCase);
            bool isLwjgly = library.Coordinate.StartsWith("com.cleanroommc:lwjgly:", StringComparison.OrdinalIgnoreCase);
            if (library.Extract)
            {
                if (isLwjgl3) lwjgl.Add(library.Path);
                continue;
            }
            if (library.Coordinate.StartsWith("optifine:OptiFine", StringComparison.OrdinalIgnoreCase))
                optifine = library.Path;
            else if (isLwjgl3) lwjgl.Add(library.Path);
            else if (isLwjgly) compat.Add(library.Path);
            else other.Add(library.Path);
        }
        if (optifine is not null) other.Insert(Math.Max(0, other.Count - 2), optifine);
        return lwjgl.Concat(compat).Concat(other).ToList();
    }

    /// <summary>Cleanroom's LWJGL3 runtime crashes with Forge 1.12.2's SplashProgress thread.</summary>
    internal static void DisableCleanroomSplash(string folder)
    {
        try
        {
            string path = Path.Combine(folder, "config", "splash.properties");
            string text = File.Exists(path) ? File.ReadAllText(path) : "";
            string updated;
            if (text.Length == 0) updated = "enabled=false" + Environment.NewLine;
            else if (Regex.IsMatch(text, @"(?m)^\s*enabled\s*=\s*true\s*$"))
                updated = Regex.Replace(text, @"(?m)^\s*enabled\s*=\s*true\s*$", "enabled=false");
            else if (Regex.IsMatch(text, @"(?m)^\s*enabled\s*=")) return;
            else updated = text.TrimEnd() + Environment.NewLine + "enabled=false" + Environment.NewLine;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, updated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static void SelectLocalWorld(List<string> args, string folder, string world)
    {
        ResourcesUi.ResourceFiles.Leaf(world);
        if (!File.Exists(Path.Combine(ResourcesUi.ResourceFiles.Resolve(Path.Combine(folder,"saves"),world),"level.dat")))
            throw new FileNotFoundException("Missing level.dat");
        // An explicit singleplayer selection wins over saved auto-join options.
        for (int i = args.Count-1; i >= 0; --i)
        {
            var flag = args[i];
            int equals = flag.IndexOf('=');
            if (equals >= 0) flag = flag[..equals];
            if (flag is "--quickPlaySingleplayer" or "--quickPlayMultiplayer" or "--quickPlayRealms" or "--server" or "--port")
            {
                bool hasValue = equals < 0 && i+1 < args.Count && !args[i+1].StartsWith("--",StringComparison.Ordinal);
                args.RemoveRange(i,hasValue ? 2 : 1);
            }
        }
        args.AddRange(["--quickPlaySingleplayer","${quickPlaySingleplayer}"]);
    }

    private static (string Host, int Port) ServerAddress(string? value, int port)
    {
        if (string.IsNullOrWhiteSpace(value)) return ("", port);
        string host = value.Trim();
        if (System.Net.IPAddress.TryParse(host, out var address)) return (address.ToString(), port);
        if (!Uri.TryCreate("tcp://" + host, UriKind.Absolute, out var uri) ||
            uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Port == 0)
            throw new ArgumentException("Invalid server address.");
        return (uri.IdnHost, uri.Port < 0 ? port : uri.Port);
    }

    private static IEnumerable<string> ReadArguments(JsonNode? arguments, GameOptions options)
    {
        if (arguments is not JsonArray items) yield break;
        foreach (var item in items)
        {
            if (item is JsonValue simple) yield return simple.ToString();
            else if (item is JsonObject conditional && Allowed(conditional["rules"], options))
            {
                if (conditional["value"] is JsonArray values)
                {
                    foreach (var value in values) yield return value!.ToString();
                }
                else if (conditional["value"] is { } value) yield return value.ToString();
            }
        }
    }

    // ProcessStartInfo.ArgumentList handles OS quoting. Split only the free-form settings and legacy templates.
    private static IEnumerable<string> SplitArguments(string text)
    {
        var token = new StringBuilder();
        char quote = '\0';
        bool started = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quote == '\0' && char.IsWhiteSpace(c))
            {
                if (started) yield return token.ToString();
                token.Clear();
                started = false;
                continue;
            }
            started = true;
            if (c == '\\' && i + 1 < text.Length && text[i + 1] == '"')
                token.Append(text[++i]);
            else if (quote == '\0' && c is '\'' or '"') quote = c;
            else if (c == quote) quote = '\0';
            else token.Append(c);
        }
        if (quote != '\0') throw new ArgumentException("Unclosed quote in launch arguments.");
        if (started) yield return token.ToString();
    }

    private static async Task FollowGameAsync(Process process, string logPath, string natives, string accessToken, LanWorld world)
    {
        using var gate = new SemaphoreSlim(1);
        StreamWriter? writer = null;
        try
        {
            try { writer = new StreamWriter(logPath, false, Encoding.UTF8) { AutoFlush = true }; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            async Task DrainAsync(StreamReader reader,bool standardError)
            {
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    world.Observe(line,standardError);
                    if (writer is null) continue;
                    if (!string.IsNullOrEmpty(accessToken) && accessToken != "0")
                        line = line.Replace(accessToken, "<redacted>", StringComparison.Ordinal);
                    await gate.WaitAsync().ConfigureAwait(false);
                    try { if (writer is not null) await writer.WriteLineAsync(line).ConfigureAwait(false); }
                    catch (IOException) { writer?.Dispose(); writer = null; }
                    finally { gate.Release(); }
                }
            }
            await Task.WhenAll(DrainAsync(process.StandardOutput,false), DrainAsync(process.StandardError,true),
                process.WaitForExitAsync()).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        finally
        {
            writer?.Dispose();
            CleanupNatives(natives);
        }
    }

    private static void CleanupNatives(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
