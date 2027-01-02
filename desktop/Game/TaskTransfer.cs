using System.Diagnostics;

namespace JimmCL.Desktop.Game;

// A task can discover several consecutive batches. Counts describe only the
// current batch. The speed sample spans batches but never includes cache reads.
internal sealed class TaskTransfer(Action<string> post) : IProgress<string>
{
    private readonly IProgress<string> messages = new Progress<string>(post);
    private readonly object gate = new();
    private int total;
    private int remaining;
    private long received;
    private long sampledAt = Stopwatch.GetTimestamp();
    private double speed;
    private double? singleProgress;
    private bool waitForCommit;

    public void Report(string message) => messages.Report(message);

    // Zero means the next batch is not known yet (metadata, extraction, etc.).
    internal void BeginBatch(int count, bool waitForCommit = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        lock (gate)
        {
            total = remaining = count;
            this.waitForCommit = waitForCommit;
            singleProgress = null;
        }
    }

    internal void FileProgress(long bytes, long length)
    {
        lock (gate)
        {
            if (total == 1 && remaining == 1 && length > 0)
                singleProgress = Math.Clamp((double)bytes / length, 0, waitForCommit ? .99 : 1);
        }
    }

    internal void CompleteFile()
    {
        lock (gate)
        {
            if (remaining > 0) remaining--;
            singleProgress = null;
        }
    }

    internal void RecordDownload(int bytes)
    {
        if (bytes > 0) Interlocked.Add(ref received, bytes);
    }

    // The floating button must not consume the task manager's speed sample.
    internal double? Fraction
    {
        get { lock (gate) return CurrentFraction; }
    }
    private double? CurrentFraction => total == 0 ? null : singleProgress ?? (double)(total - remaining) / total;

    public (double? Fraction, double BytesPerSecond, int? Remaining) Snapshot()
    {
        lock (gate)
        {
            long now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(sampledAt, now);
            if (elapsed.TotalMilliseconds >= 250)
            {
                speed = Interlocked.Exchange(ref received, 0) / elapsed.TotalSeconds;
                sampledAt = now;
            }
            return (CurrentFraction, speed, total == 0 ? null : remaining);
        }
    }
}
