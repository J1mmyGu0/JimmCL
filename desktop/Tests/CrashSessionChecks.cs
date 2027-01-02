using JimmCL.Desktop.Game;

internal static class CrashSessionChecks
{
    internal static void Run(Action<bool, string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-crash-session-");
        try { Check(root.FullName, require); }
        finally { root.Delete(true); }
    }

    private static void Check(string root, Action<bool, string> require)
    {
        const int pid = 24680;
        const string header = "---- Minecraft Crash Report ----\n";
        const string fatal = "# A fatal error has been detected by the Java Runtime Environment:\n";
        const string sensitive = "PrivatePlayer C:\\Users\\PrivateAccount\\server authToken=PrivateToken --uuid PrivateID";
        var started = DateTime.UtcNow.AddHours(-1);
        var fresh = started.AddMinutes(5);
        var stale = started.AddMinutes(-5);
        var future = DateTime.UtcNow.AddDays(1);
        var padding = new string(' ', 300 * 1024) + "\n";

        CrashSession Session(string name)
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            return new(folder, started, pid, Path.Combine(folder, "PrivateOutput.log"), Task.CompletedTask, "1.21.1", "Fabric");
        }
        string Write(CrashSession session, string relative, string text, DateTime stamp)
        {
            var path = Path.Combine(session.Folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, stamp);
            return path;
        }
        CrashReport? Inspect(CrashSession session, int code, bool startup = false, CancellationToken token = default) =>
            session.InspectAsync(code, startup, session.Folder, "en-US", token).GetAwaiter().GetResult();
        void Private(CrashReport report)
        {
            require(!report.Text.Contains("private", StringComparison.OrdinalIgnoreCase) &&
                !report.Text.Contains("authToken") && !report.Text.Contains("--uuid") && !report.Text.Contains(root) &&
                !report.Text.Contains("Users") && !report.Text.Contains("24680"), "saved diagnostics must omit private input and process identifiers");
        }

        var old = Session("old");
        Write(old, "crash-reports/crash-old-client.txt", header + "OutOfMemoryError", stale);
        Write(old, "crash-reports/crash-future-client.txt", header + "Found duplicate mods", future);
        Write(old, "crash-reports/crash-current-server.txt", header + "No space left on device", fresh);
        Write(old, "logs/latest.log", "GLFW error 65542", stale);
        Write(old, "hs_err_pid24681.log", fatal + "SIGSEGV", fresh);
        Write(old, $"hs_err_pid{pid}.log", fatal + "SIGSEGV", stale);
        Write(old, "PrivateOutput.log", "Invalid maximum heap size", stale);
        require(Inspect(old, 0) == null && !Directory.Exists(Path.Combine(old.Folder, "CrashReports")),
            "old, future, server and unrelated process files do not turn a clean exit into a crash");
        var unknown = Inspect(old, 1)!;
        require(!unknown.Finding.Specific && unknown.Text.Contains("No log for this session"),
            "nonzero exit without fresh evidence remains undiagnosed");

        var incidental = Session("incidental");
        Write(incidental, "crash-reports/crash-placeholder.txt", "partial report", fresh);
        Write(incidental, "logs/latest.log", "[main/INFO]: " + header, fresh);
        require(Inspect(incidental, 0) == null, "a quoted heading in normal output cannot validate a partial crash report");

        var tail = Session("tail");
        string latest = Write(tail, "logs/latest.log", "No space left on device\n" + padding + sensitive +
            "\nCaused by: java.lang.OutOfMemoryError: Java heap space", fresh);
        tail = tail with { StartedUtc = File.GetLastWriteTimeUtc(latest), Game = "PrivateInstance", Loader = "PrivateLoader" };
        require(Inspect(tail, 0) == null, "ordinary game output alone is insufficient on exit zero");
        var result = Inspect(tail, -1, startup: true)!;
        require(result.Finding.Evidence == "OutOfMemoryError" && result.Text.Contains("latest.log") &&
            result.Context.Contains("Startup") && result.Context.Contains("Exit code -1"), "session boundary included and only the log tail read");
        require(result.FilePath != null && Path.GetDirectoryName(result.FilePath) == Path.Combine(tail.Folder, "CrashReports") &&
            File.ReadAllText(result.FilePath) == result.Text, "saved crash report matches the displayed diagnosis");
        Private(result);

        var report = Session("report");
        Write(report, "crash-reports/crash-older-client.txt", header + "OutOfMemoryError", fresh);
        Write(report, "crash-reports/crash-PrivatePlayer-client.txt", header + "Found duplicate mods\n" + padding + sensitive, fresh.AddMinutes(1));
        var game = Inspect(report, 0)!;
        require(game.Finding.Evidence == "Duplicate mod ID" && game.Text.Contains("crash-reports") &&
            game.Context.Contains("1.21.1") && game.Context.Contains("Fabric") && game.Context.Contains("In game"),
            "most recent dedicated report retains its header even on clean process exit");
        Private(game);
        foreach (int stopped in new[] { 130, 143, unchecked((int)0xC000013A) })
            require(Inspect(report, stopped) == null, "intentional game stop suppressed");

        var native = Session("native");
        native = native with { Drain = Task.FromCanceled(new CancellationToken(true)) };
        Write(native, "hs_err_pid12345.log", fatal + "No space left on device", fresh.AddMinutes(1));
        Write(native, $"hs_err_pid{pid}.log", fatal + "# EXCEPTION_ACCESS_VIOLATION\n" + padding +
            "# C  [nvoglv64.dll+0xabc]\n" + sensitive, fresh);
        var driver = Inspect(native, 0)!;
        require(driver.Finding.Evidence == "OpenGL driver frame" && driver.Text.Contains("hs_err_pid.log"),
            "only the matching native PID is read, retaining the beginning and end");
        Private(driver);

        var output = Session("output");
        var delayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output = output with { Drain = delayed.Task };
        // A regular file at this path simulates an unwritable destination on all
        // platforms without changing ACLs or depending on elevated permissions.
        var blocked = Write(output, "CrashReports", "untouched", fresh);
        var pending = output.InspectAsync(1, true, output.Folder, "zh-TW", default);
        require(!pending.IsCompleted, "wait for the final launcher output");
        Write(output, "PrivateOutput.log", "OutOfMemoryError\n" + padding + sensitive + "\nGLFW error 65542", fresh);
        delayed.SetResult();
        var unsaved = pending.GetAwaiter().GetResult()!;
        require(unsaved.FilePath == null && File.ReadAllText(blocked) == "untouched" &&
            unsaved.Finding.Evidence == "GLFW / OpenGL" && unsaved.Text.Contains("JimmCL.log") && unsaved.Context.Contains("啟動時"),
            "launcher output tail still produces an in-memory report when saving fails");
        Private(unsaved);

        var shared = Session("shared").Track();
        var other = (shared with { Pid = 1234, Output = null }).Track();
        Write(shared, "crash-reports/crash-new-client.txt", header + "No space left on device", fresh);
        Write(shared, "logs/latest.log", "No space left on device", fresh);
        Write(shared, "PrivateOutput.log", "java.lang.OutOfMemoryError: Java heap space", fresh);
        require(Inspect(other,0) == null && Inspect(shared,1)!.Finding.Evidence == "OutOfMemoryError",
            "overlapping games use only their own logs");
        var next = Session("shared").Track();
        require(Inspect(next,1)!.Finding.Evidence == "Disk full", "new session no longer shared");
        var canceled = Session("canceled") with { Drain = new TaskCompletionSource().Task };
        using var cancel = new CancellationTokenSource();
        var wait = canceled.InspectAsync(-1, true, canceled.Folder, "zh-CN", cancel.Token);
        cancel.Cancel();
        bool interrupted = false;
        try { wait.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { interrupted = true; }
        require(interrupted && !Directory.Exists(Path.Combine(canceled.Folder, "CrashReports")),
            "cancellation during output draining must not create a report");
    }
}
