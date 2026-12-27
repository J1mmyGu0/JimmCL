using JimmCL.Desktop;

internal static class DeviceCodeChecks
{
    public static void Run(Action<bool, string> require) =>
        Task.Run(() => CheckAsync(require)).GetAwaiter().GetResult();

    private static async Task CheckAsync(Action<bool, string> require)
    {
        // None of these delegates uses a window, the clipboard, a URL or an
        // actual code. Complete async operations explicitly to test ordering.
        var events = new List<string>();
        int attempts = 0;
        bool live = true;
        Task Retry(int delay)
        {
            events.Add($"wait {delay}");
            return Task.CompletedTask;
        }
        void Feedback(bool ok) => events.Add(ok ? "copied" : "manual");
        void Open() => events.Add("opened");
        Task<bool> BusyThenFree()
        {
            events.Add("write");
            return ++attempts switch
            {
                1 => Task.FromException<bool>(new IOException()),
                2 => Task.FromResult(false),
                _ => Task.FromResult(true)
            };
        }
        var lolia = new DeviceCodeCopy(() => live, BusyThenFree, Feedback, Open, Retry);
        require(lolia.StartAsync().IsCompletedSuccessfully && events.SequenceEqual(
            new[] { "write", "wait 60", "write", "wait 120", "write", "copied", "opened" }),
            "Lolia opened before a temporarily busy clipboard was retried");
        require(lolia.StartAsync().IsCompletedSuccessfully && attempts == 3 && events.Count == 7,
            "a duplicate authorization notification reopened the browser");
        events.Clear();
        require(lolia.CopyAsync().IsCompletedSuccessfully && events.SequenceEqual(new[] { "write", "copied" }),
            "manual copy reopened the page");

        events.Clear();
        var due = new TaskCompletionSource();
        var microsoft = new DeviceCodeCopy(() => live, BusyThenFree, Feedback, Open, delay =>
        {
            require(delay == 2000, "Microsoft's original auto-open delay changed");
            return due.Task;
        });
        Task automatic = microsoft.StartAsync(2000);
        require(!automatic.IsCompleted && events.SequenceEqual(new[] { "write", "copied" }),
            "Microsoft must copy before the browser can take focus");
        require(microsoft.OpenAsync().IsCompletedSuccessfully && events.Last() == "opened",
            "explicit reopen did not work during the grace period");
        due.SetResult();
        await automatic;
        require(events.Count == 3, "auto-open duplicated an explicit open");

        events.Clear();
        var blocked = new TaskCompletionSource<bool>();
        var deferred = new DeviceCodeCopy(() => live, () => { events.Add("write"); return blocked.Task; }, Feedback, Open);
        Task pending = deferred.StartAsync();
        Task reopen = deferred.OpenAsync();
        Task duplicate = deferred.CopyAsync();
        require(!pending.IsCompleted && !reopen.IsCompleted && events.SequenceEqual(new[] { "write" }),
            "opening the page overtook a pending copy or triggered a simultaneous write");
        live = false;
        blocked.SetResult(true);
        await Task.WhenAll(pending, reopen, duplicate);
        require(events.SequenceEqual(new[] { "write" }), "a canceled authorization opened a page or claimed success");
        events.Clear();
        var stale = new DeviceCodeCopy(() => live, BusyThenFree, Feedback, Open, Retry);
        require(stale.StartAsync().IsCompletedSuccessfully && stale.CopyAsync().IsCompletedSuccessfully &&
            stale.OpenAsync().IsCompletedSuccessfully && events.Count == 0, "stale code produced side effects");

        live = true;
        var unavailable = new DeviceCodeCopy(() => live, () => Task.FromResult(false), Feedback, Open, Retry);
        require(unavailable.StartAsync().IsCompletedSuccessfully && events.SequenceEqual(
            new[] { "wait 60", "wait 120", "wait 240", "manual", "opened" }),
            "clipboard failure should offer manual entry without blocking authorization");
        events.Clear();
        var replaced = new DeviceCodeCopy(() => live, () => { events.Add("write"); return Task.FromResult(false); },
            Feedback, Open, _ => { live = false; return Task.CompletedTask; });
        require(replaced.StartAsync().IsCompletedSuccessfully && events.SequenceEqual(new[] { "write" }),
            "a replaced authorization retried an expired code");

        events.Clear();
        live = true;
        var oldWrite = new TaskCompletionSource<bool>();
        var oldCode = new DeviceCodeCopy(() => live, () => oldWrite.Task, Feedback, Open);
        var newCode = new DeviceCodeCopy(() => true, BusyThenFree, Feedback, Open);
        var previous = oldCode.StartAsync();
        live = false;
        var next = newCode.StartAsync();
        require(!next.IsCompleted && events.Count == 0, "a new clipboard write raced an old authorization");
        oldWrite.SetResult(true);
        await Task.WhenAll(previous, next);
        require(events.SequenceEqual(new[] { "write", "copied", "opened" }),
            "the expired authorization could overwrite the newer code");
    }
}
