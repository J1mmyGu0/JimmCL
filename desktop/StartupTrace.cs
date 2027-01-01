using System.Diagnostics;
using System.Runtime.InteropServices;

namespace JimmCL.Desktop;

// Finder has no terminal for stderr. Keep one small, local macOS startup trace.
// No exception messages, arguments, paths, configuration, or account values.
internal static class StartupTrace
{
    static string? path;
    static bool traceToStderr;
    static readonly List<double> windowFrameGaps = [];
    static long previousWindowFrame;
    static long startupStarted;

    internal static void Begin()
    {
        startupStarted = Stopwatch.GetTimestamp();
        previousWindowFrame = 0;
        windowFrameGaps.Clear();
        traceToStderr = Environment.GetEnvironmentVariable("JIMMCL_STARTUP_TRACE") == "1";
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!Path.IsPathFullyQualified(home)) return;
            var logs = Directory.CreateDirectory(Path.Combine(home, "Library", "Logs", "JimmCL"));
            var file = Path.Combine(logs.FullName, "startup.log");
            if (new FileInfo(file).LinkTarget != null) return;
            File.WriteAllText(file, $"{DateTime.UtcNow:O} JimmCL {Updates.UpdateReleaseParser.CurrentVersion()} {RuntimeInformation.ProcessArchitecture} {RuntimeInformation.FrameworkDescription}\n");
            path = file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static void Step(string stage)
    {
        if (traceToStderr) Console.Error.WriteLine("JimmCL startup: " + stage);
        if (path is not { } file) return;
        try { File.AppendAllText(file, stage + "\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { path = null; }
    }

    // Collect numbers only during entrance. Writing each frame to disk would
    // introduce precisely the UI-thread stall that this trace is meant to find.
    internal static void WindowFrame()
    {
        if (!traceToStderr && path == null) return;
        long now = Stopwatch.GetTimestamp();
        if (previousWindowFrame != 0 && windowFrameGaps.Count < 240)
            windowFrameGaps.Add(Stopwatch.GetElapsedTime(previousWindowFrame,now).TotalMilliseconds);
        previousWindowFrame = now;
    }

    internal static void FinishWindowFrames()
    {
        if ((!traceToStderr && path == null) || previousWindowFrame == 0) return;
        var gaps = windowFrameGaps.ToArray();
        previousWindowFrame = 0;
        windowFrameGaps.Clear();
        double elapsed = startupStarted == 0 ? 0 : Stopwatch.GetElapsedTime(startupStarted).TotalMilliseconds;
        // Preserve the existing exact phase lines consumed by check-startup.py.
        Step("entrance-complete");
        Step(FormattableString.Invariant($"entrance total-startup-ms={elapsed:F1} max-frame-ms={gaps.DefaultIfEmpty().Max():F1}"));
        Step("entrance frame-ms=" + string.Join(',',gaps.Select(gap => gap.ToString("F1",System.Globalization.CultureInfo.InvariantCulture))));
    }

    internal static string Describe(Exception error)
    {
        var cause = error.GetBaseException();
        var frames = new StackTrace(cause, false).GetFrames()
            .Select(frame => frame.GetMethod())
            .Where(method => method?.DeclaringType != null)
            .Take(8).Select(method => method!.DeclaringType!.FullName + "." + method.Name);
        return $"{cause.GetType().FullName} 0x{cause.HResult:X8}\n" + string.Join("\n", frames);
    }

    internal static void Failure(Exception? error)
    {
        if ((!traceToStderr && path == null) || error == null) return;
        try { Step(Describe(error)); }
        catch { /* Do not mask the original exception. */ }
    }
}
