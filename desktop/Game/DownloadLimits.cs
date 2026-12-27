namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    // One pool across asset batches, support libraries and standalone installers.
    private static readonly DownloadLimits Downloads = new();

    public static void ConfigureLimits(int threads, int speedTick) => Downloads.Configure(threads,speedTick);

    // ModNet.NetTaskSpeedLimitHigh. VB converts fractional byte counts to the
    // nearest Long. The last slider position means no bandwidth limit.
    public static long SpeedLimitBytes(int speedTick)
    {
        const long mib = 1024 * 1024;
        int tick = Math.Clamp(speedTick,0,42);
        return tick switch
        {
            <= 14 => (long)Math.Round((tick + 1) * mib / 10d),
            <= 31 => (tick - 11) * mib / 2,
            <= 41 => (tick - 21) * mib,
            _ => -1
        };
    }
}

internal sealed class DownloadLimits
{
    internal const int MaxThreads = 256;
    internal static readonly TimeSpan NetworkTimeout = TimeSpan.FromMinutes(10);
    private readonly object gate = new();
    private int threads = 64, active;
    private readonly Queue<TaskCompletionSource<Slot>> slots = new();
    private readonly Queue<(int Count, TaskCompletionSource<Grant> Ready)> reads = new();
    private int rate = -1, remaining;
    private long window, refillAt;
    private bool scheduled;
    private readonly record struct Grant(int Count,long Window);

    internal void Configure(int maxThreads, int speedTick)
    {
        int next = (int)GameEngine.SpeedLimitBytes(speedTick);
        lock (gate)
        {
            threads = Math.Clamp(maxThreads,1,MaxThreads);
            Admit();
            if (rate == next) return;
            Volatile.Write(ref rate,next);
            refillAt = 0;
            Distribute();
        }
    }

    internal readonly struct Slot(DownloadLimits owner) : IDisposable
    {
        public void Dispose()
        {
            lock (owner.gate)
            {
                owner.active--;
                owner.Admit();
            }
        }
    }

    internal ValueTask<Slot> EnterAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (active < threads)
            {
                active++;
                return new ValueTask<Slot>(new Slot(this));
            }
            var request = new TaskCompletionSource<Slot>(TaskCreationOptions.RunContinuationsAsynchronously);
            slots.Enqueue(request);
            return WaitAsync(request,token);
        }
    }

    private void Admit()
    {
        while (active < threads && slots.TryDequeue(out var ready))
            if (ready.TrySetResult(new Slot(this))) active++;
    }

    // Cancellation and admission race on a single completion source. A canceled
    // waiter cannot consume a slot or a share of the next bandwidth window.
    private static async ValueTask<T> WaitAsync<T>(TaskCompletionSource<T> ready, CancellationToken token)
    {
        using var registration = token.UnsafeRegister(static (state,ct) =>
            ((TaskCompletionSource<T>)state!).TrySetCanceled(ct),ready);
        return await ready.Task.ConfigureAwait(false);
    }

    internal ValueTask<int> ReadAsync(Stream input, Memory<byte> buffer, CancellationTokenSource deadline)
    {
        if (Volatile.Read(ref rate) < 0 || buffer.IsEmpty)
            return input.ReadAsync(buffer,deadline.Token);
        return ReadLimitedAsync(input,buffer,deadline);
    }

    private async ValueTask<int> ReadLimitedAsync(Stream input, Memory<byte> buffer, CancellationTokenSource deadline)
    {
        var token = deadline.Token;
        token.ThrowIfCancellationRequested();
        Grant grant;
        TaskCompletionSource<Grant>? pending = null;
        lock (gate)
        {
            if (rate < 0) grant = new Grant(buffer.Length,-1);
            else
            {
                Distribute();
                int count = Math.Min(remaining,buffer.Length);
                remaining -= count;
                grant = new Grant(count,window);
                if (count == 0)
                {
                    pending = new TaskCompletionSource<Grant>(TaskCreationOptions.RunContinuationsAsynchronously);
                    reads.Enqueue((buffer.Length,pending));
                    ScheduleRefill();
                }
            }
        }
        if (pending != null)
        {
            // Intentional throttle time is not a stalled connection. The linked
            // caller token stays live even for a very slow, multi-hour transfer.
            deadline.CancelAfter(Timeout.InfiniteTimeSpan);
            try { grant = await WaitAsync(pending,token).ConfigureAwait(false); }
            finally { deadline.CancelAfter(NetworkTimeout); }
        }
        int read = 0;
        try
        {
            read = await input.ReadAsync(buffer[..grant.Count],token).ConfigureAwait(false);
            return read;
        }
        finally
        {
            // Headers and short reads must not charge a full buffer to the pool.
            if (read < grant.Count)
                lock (gate)
                    if (grant.Window == window && rate > 0)
                    {
                        remaining += grant.Count - read;
                        Distribute();
                    }
        }
    }

    // ModNet distributes the aggregate budget in 100 ms intervals. Use one
    // wake-up for the whole queue, and never accumulate unused idle bandwidth.
    private void Distribute()
    {
        long now = Environment.TickCount64;
        if (rate > 0 && now >= refillAt)
        {
            window++;
            remaining = (int)Math.Round(rate / 10d);
            refillAt = (now - refillAt >= 100 ? now : refillAt) + 100;
        }
        while ((rate < 0 || remaining > 0) && reads.TryDequeue(out var request))
        {
            int count = rate < 0 ? request.Count : Math.Min(request.Count,remaining);
            if (request.Ready.TrySetResult(new Grant(count,window)) && rate > 0) remaining -= count;
        }
        if (reads.Count != 0) ScheduleRefill();
    }

    private void ScheduleRefill()
    {
        if (scheduled) return;
        scheduled = true;
        _ = RefillAsync((int)Math.Max(1,refillAt - Environment.TickCount64));
    }

    private async Task RefillAsync(int delay)
    {
        await Task.Delay(delay).ConfigureAwait(false);
        lock (gate)
        {
            scheduled = false;
            Distribute();
        }
    }
}
