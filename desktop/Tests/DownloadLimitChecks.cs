using System.Diagnostics;
using JimmCL.Desktop.Game;

internal static class DownloadLimitChecks
{
    public static void Run(Action<bool,string> require)
    {
        foreach (var (tick,bytes) in new (int,long)[]
        {
            (-1,104858), (0,104858), (1,209715), (4,524288), (14,1572864),
            (15,2097152), (31,10485760), (32,11534336), (41,20971520), (42,-1), (99,-1)
        })
            require(GameEngine.SpeedLimitBytes(tick) == bytes,$"WPF speed tick {tick}");
        // Do not mutate the running launcher's pool, touch the network or depend on its UI clock.
        Task.Run(() => ExerciseAsync(require)).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
    }

    private static async Task ExerciseAsync(Action<bool,string> require)
    {
        var limits = new DownloadLimits();
        limits.Configure(0,42);
        var first = await limits.EnterAsync(default);
        using (var cancel = new CancellationTokenSource())
        {
            var pending = limits.EnterAsync(cancel.Token);
            require(!pending.IsCompleted,"thread minimum");
            cancel.Cancel();
            try { await pending; throw new InvalidOperationException("canceled download slot admitted"); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        }
        var next = limits.EnterAsync(default);
        limits.Configure(2,42);
        var second = await next;
        limits.Configure(1,42);
        var waiting = limits.EnterAsync(default);
        second.Dispose();
        require(!waiting.IsCompleted,"reduced thread limit must drain outstanding transfers");
        first.Dispose();
        (await waiting).Dispose();

        limits.Configure(1000,42);
        var slots = new DownloadLimits.Slot[256];
        for (int i = 0; i < slots.Length; i++) slots[i] = await limits.EnterAsync(default);
        var last = limits.EnterAsync(default);
        require(!last.IsCompleted,"thread cap");
        foreach (var held in slots) held.Dispose();
        (await last).Dispose();

        byte[] buffer = new byte[65536];
        using var stream = new MemoryStream(new byte[buffer.Length * 5]);
        using var timeout = new CancellationTokenSource();
        require(await limits.ReadAsync(stream,buffer,timeout) == buffer.Length,"unlimited reads");
        limits.Configure(64,0);
        require(await limits.ReadAsync(stream,buffer,timeout) == 10486,"low-speed window");
        using (var cancel = new CancellationTokenSource())
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token))
        {
            var pending = limits.ReadAsync(stream,buffer,deadline);
            require(!pending.IsCompleted,"second read must wait for fresh quota");
            cancel.Cancel();
            try { await pending; throw new InvalidOperationException("caller cancellation lost while throttled"); }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        }
        var faster = limits.ReadAsync(stream,buffer,timeout);
        limits.Configure(64,42);
        require(await faster == buffer.Length,"disabling throttle did not release queued read");

        limits.Configure(3,0);
        var clock = Stopwatch.StartNew();
        async Task<int> Receive()
        {
            using var slot = await limits.EnterAsync(default);
            using var source = new MemoryStream(new byte[20000]);
            using var deadline = new CancellationTokenSource();
            var data = new byte[65536];
            int total = 0;
            while (total < source.Length)
            {
                // A 100 ms budget wait must not consume the transport timeout.
                deadline.CancelAfter(50);
                int received = await limits.ReadAsync(source,data,deadline);
                if (received == 0) break;
                total += received;
            }
            return total;
        }
        int[] sizes = await Task.WhenAll(Receive(),Receive(),Receive());
        require(sizes.All(n => n == 20000) && clock.ElapsedMilliseconds >= 400,
            "three streams must share one 0.1 MiB/s budget");
    }
}
