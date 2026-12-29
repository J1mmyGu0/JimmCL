using System.Diagnostics;
using System.Runtime.InteropServices;

namespace JimmCL.Desktop;

// Finder has no terminal for stderr. Keep one small, local macOS startup trace.
// No exception messages, arguments, paths, configuration, or account values.
internal static class StartupTrace
{
    static string? path;
    static bool traceToStderr;

    internal static void Begin()
    {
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
