using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace JimmCL.Desktop;

// Keep startup phases in memory until this profile's preference is known.
// Only fixed stage names, timings and exception types/frames go to disk.
internal static class StartupTrace
{
    static Channel<string>? trace;
    static Task? writer;
    static readonly object gate = new();
    static bool traceToStderr;
    static readonly List<double> windowFrameGaps = [];
    static long previousWindowFrame;
    static long startupStarted;
    static DateTimeOffset opened;

    internal static string LogFolder(string data) => Path.Combine(data, "Logs", "Startup");

    internal static void Begin()
    {
        startupStarted = Stopwatch.GetTimestamp();
        opened = DateTimeOffset.Now;
        previousWindowFrame = 0;
        windowFrameGaps.Clear();
        traceToStderr = Environment.GetEnvironmentVariable("JIMMCL_STARTUP_TRACE") == "1";
        trace = Channel.CreateUnbounded<string>(new() { SingleReader = true });
    }

    internal static void Configure(string data, bool enabled)
    {
        lock (gate)
        {
            if (trace == null || writer != null) return;
            if (!enabled)
            {
                trace.Writer.TryComplete();
                trace = null;
                return;
            }
            var reader = trace.Reader;
            var started = opened;
            writer = Task.Run(async () =>
            {
                try
                {
                    var folder = Directory.CreateDirectory(LogFolder(data));
                    var name = $"JimmCL-{started:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..8]}.log";
                    using var file = new FileStream(Path.Combine(folder.FullName,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                    using var output = new StreamWriter(file) { AutoFlush = true };
                    output.WriteLine($"{started:O} JimmCL {Updates.UpdateReleaseParser.CurrentVersion()} {RuntimeInformation.ProcessArchitecture} {RuntimeInformation.FrameworkDescription}");
                    await foreach (var entry in reader.ReadAllAsync()) output.WriteLine(entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    // The optional trace must never block opening the launcher.
                    if (traceToStderr) Console.Error.WriteLine("JimmCL startup: log unavailable");
                }
            });
        }
    }

    internal static void Finish()
    {
        Task? pending;
        lock (gate)
        {
            trace?.Writer.TryComplete();
            trace = null;
            pending = writer;
            writer = null;
        }
        pending?.GetAwaiter().GetResult();
    }

    internal static void Step(string stage)
    {
        if (traceToStderr) Console.Error.WriteLine("JimmCL startup: " + stage);
        var sink = trace;
        if (sink == null) return;
        double ms = Stopwatch.GetElapsedTime(startupStarted).TotalMilliseconds;
        sink.Writer.TryWrite(FormattableString.Invariant($"+{ms:F1} ms  {stage}"));
    }

    // Collect numbers only during entrance. Writing each frame to disk would
    // introduce precisely the UI-thread stall that this trace is meant to find.
    internal static void WindowFrame()
    {
        if (!traceToStderr && trace == null) return;
        long now = Stopwatch.GetTimestamp();
        if (previousWindowFrame != 0 && windowFrameGaps.Count < 240)
            windowFrameGaps.Add(Stopwatch.GetElapsedTime(previousWindowFrame,now).TotalMilliseconds);
        previousWindowFrame = now;
    }

    internal static void FinishWindowFrames()
    {
        if ((!traceToStderr && trace == null) || previousWindowFrame == 0) return;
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
        if ((!traceToStderr && trace == null) || error == null) return;
        try { Step(Describe(error)); }
        catch { /* Do not mask the original exception. */ }
    }
}
