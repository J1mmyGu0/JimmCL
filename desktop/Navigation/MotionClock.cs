using System.Diagnostics;
using Avalonia.Controls;

namespace JimmCL.Desktop.Navigation;

/// <summary>
/// Monotonic animation clock in milliseconds. Uses real high-resolution time and
/// Avalonia's render clock in production, and supports manual stepping in
/// headless layout tests so motion assertions never depend on CPU or rendering speed.
/// </summary>
public static class MotionClock
{
    private static bool manual;
    private static double nowMs;
    private static readonly List<Action<TimeSpan>> pending = [];

    public static double NowMs => Volatile.Read(ref manual)
        ? Volatile.Read(ref nowMs)
        : Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency;

    public static double ElapsedMs(double startMs) => Math.Max(0d, NowMs - startMs);

    public static void SetManual(bool enabled, double initialMs = 0)
    {
        pending.Clear();
        Volatile.Write(ref nowMs, initialMs);
        Volatile.Write(ref manual, enabled);
    }

    public static void Advance(double deltaMs)
    {
        if (!Volatile.Read(ref manual)) return;
        Volatile.Write(ref nowMs, Volatile.Read(ref nowMs) + Math.Max(0d, deltaMs));
    }

    public static void RequestFrame(TopLevel window, Action<TimeSpan> frame)
    {
        if (Volatile.Read(ref manual))
        {
            pending.Add(frame);
            return;
        }
        window.RequestAnimationFrame(frame);
    }

    public static void FlushFrames()
    {
        if (!Volatile.Read(ref manual) || pending.Count == 0) return;
        var batch = pending.ToArray();
        pending.Clear();
        var stamp = TimeSpan.FromMilliseconds(Volatile.Read(ref nowMs));
        foreach (var frame in batch) frame(stamp);
    }
}
