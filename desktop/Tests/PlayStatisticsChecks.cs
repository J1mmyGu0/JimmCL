// SPDX-FileCopyrightText: 2026 叶满径
// SPDX-License-Identifier: LicenseRef-JimmCL-Source-1.0

using System.Diagnostics;
using System.Text.Json;
using JimmCL.Desktop;

internal static class PlayStatisticsChecks
{
    // Both clocks advance together without sleeping, timers or a real process.
    sealed class FakeClock(DateTimeOffset start, TimeZoneInfo? zone = null) : TimeProvider
    {
        long utcTicks = start.UtcTicks;
        long elapsedTicks;
        public override TimeZoneInfo LocalTimeZone => zone ?? TimeZoneInfo.Utc;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref utcTicks), TimeSpan.Zero);
        public override long GetTimestamp() => Interlocked.Read(ref elapsedTicks);
        // Cases invoke Snapshot/Checkpoint explicitly; never schedule wall-clock work.
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            new UnscheduledTimer();
        sealed class UnscheduledTimer : ITimer
        {
            int disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period) => Volatile.Read(ref disposed) == 0;
            public void Dispose() => Interlocked.Exchange(ref disposed, 1);
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
        internal void Advance(TimeSpan duration)
        {
            if (duration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
            Interlocked.Add(ref utcTicks, duration.Ticks);
            Interlocked.Add(ref elapsedTicks, duration.Ticks);
        }
    }

    internal static void Run(Action<bool, string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-play-statistics-");
        string Folder(string name) => Directory.CreateDirectory(Path.Combine(root.FullName, name)).FullName;
        try
        {
            CheckSessions(Folder("sessions"), require);
            CheckLocalDays(Folder("local-days"), require);
            CheckWeeks(Folder("weeks"), require);
            CheckDaylightSaving(Folder("spring"), Folder("autumn"), require);
            CheckConcurrent(Folder("concurrent"), require);
            CheckRunningShutdown(Folder("shutdown"), require);
            CheckLegacyMigration(Folder("legacy"), Folder("legacy-old"), require);
            CheckYears(Folder("years"), Folder("long-years"), require);
            CheckProcess(Folder("process"), require);
        }
        finally { root.Delete(true); }
    }

    static DateTimeOffset Utc(int year, int month, int day, int hour = 0, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    static void Days(PlaySnapshot snapshot, Action<bool, string> require, string message,
        params (int Day, int Minutes)[] expected)
    {
        var values = new TimeSpan[7];
        foreach (var (day, minutes) in expected) values[day] = TimeSpan.FromMinutes(minutes);
        require(snapshot.Days.Length == 7 && snapshot.Days.SequenceEqual(values), message +
            $" (actual minutes: {string.Join(",", snapshot.Days.Select(day => day.TotalMinutes))})");
    }

    static void CheckSessions(string data, Action<bool, string> require)
    {
        var clock = new FakeClock(Utc(2027, 1, 4, 10)); // Monday.
        using (var statistics = new PlayStatistics(data, clock))
        {
            var initial = statistics.Snapshot();
            require(initial.Monday == new DateOnly(2027, 1, 4) && initial.LauncherStarts == 0 &&
                initial.GameStarts == 0 && !initial.Playing, "fresh statistics have no fabricated launches or sessions");
            statistics.LauncherStarted();
            statistics.LauncherStarted();
            clock.Advance(TimeSpan.FromHours(1));
            statistics.Checkpoint();
            Days(statistics.Snapshot(), require, "launcher-only time is not game time");

            statistics.GameStarted(101);
            statistics.GameStarted(101);
            clock.Advance(TimeSpan.FromMinutes(20));
            Days(statistics.Snapshot(), require, "snapshot includes the running game's elapsed time", (0, 20));
            statistics.GameStarted(202);
            clock.Advance(TimeSpan.FromMinutes(20));
            statistics.GameExited(101);
            require(statistics.Snapshot().Playing, "exiting one overlapping game keeps the session active");
            clock.Advance(TimeSpan.FromMinutes(20));
            statistics.GameExited(202);
            statistics.GameExited(202);
            statistics.GameExited(999);
            clock.Advance(TimeSpan.FromHours(1));
            statistics.Checkpoint();
            var complete = statistics.Snapshot();
            Days(complete, require, "overlapping games count once and idle time after exit is excluded", (0, 60));
            require(complete.LauncherStarts == 1 && complete.GameStarts == 2 && !complete.Playing,
                "duplicate launcher calls, duplicate process starts and unmatched exits do not inflate counts");
            require(complete.TotalPlaytime == TimeSpan.FromHours(1) && complete.YearPlaytime == TimeSpan.FromHours(1),
                "lifetime and annual time also deduplicate overlapping games and exclude idle time");
        }
        require(File.Exists(Path.Combine(data, "play-statistics.json")), "statistics use their dedicated persistent file");
        clock.Advance(TimeSpan.FromHours(2));
        using var reopened = new PlayStatistics(data, clock);
        require(reopened.Snapshot().LauncherStarts == 1 && reopened.Snapshot().GameStarts == 2 &&
            !reopened.Snapshot().Playing, "restarting preserves cumulative launch counts without reviving exited games");
        Days(reopened.Snapshot(), require, "time while the launcher is closed is excluded", (0, 60));
        require(reopened.Snapshot().TotalPlaytime == TimeSpan.FromHours(1) && reopened.Snapshot().YearPlaytime == TimeSpan.FromHours(1),
            "lifetime and annual time survive restart without counting the closed interval");
        reopened.LauncherStarted();
        reopened.LauncherStarted();
        require(reopened.Snapshot().LauncherStarts == 2, "a new launcher instance counts once after restart");
    }

    static void CheckLocalDays(string data, Action<bool, string> require)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("JimmCL Test UTC+09", TimeSpan.FromHours(9), "Test +09", "Test +09");
        var clock = new FakeClock(Utc(2027, 1, 4, 14, 50), zone); // Local Monday 23:50.
        using var statistics = new PlayStatistics(data, clock);
        statistics.GameStarted(1);
        clock.Advance(TimeSpan.FromMinutes(30)); // Still Monday in UTC, Tuesday locally.
        statistics.Checkpoint();
        Days(statistics.Snapshot(), require, "a running session splits at local midnight, not UTC midnight", (0, 10), (1, 20));
        clock.Advance(TimeSpan.FromMinutes(24 * 60 + 10));
        statistics.GameExited(1);
        Days(statistics.Snapshot(), require, "one checkpoint can span a complete local day", (0, 10), (1, 1440), (2, 30));
        require(statistics.Snapshot().Monday == new DateOnly(2027, 1, 4), "weekday labels use the configured local time zone");
    }

    static void CheckWeeks(string data, Action<bool, string> require)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("JimmCL Test UTC+09 Week", TimeSpan.FromHours(9), "Test +09", "Test +09");
        var clock = new FakeClock(Utc(2027, 1, 3, 14, 50), zone); // Local Sunday 23:50.
        using var statistics = new PlayStatistics(data, clock);
        statistics.LauncherStarted();
        statistics.GameStarted(1);
        clock.Advance(TimeSpan.FromMinutes(5));
        Days(statistics.Snapshot(), require, "Sunday belongs to the preceding Monday's week", (6, 5));
        require(statistics.Snapshot().Monday == new DateOnly(2026, 12, 28), "week calculation crosses a calendar year");
        clock.Advance(TimeSpan.FromMinutes(25));
        statistics.Checkpoint();
        var next = statistics.Snapshot();
        require(next.Monday == new DateOnly(2027, 1, 4) && next.Playing && next.LauncherStarts == 1 && next.GameStarts == 1,
            "Monday resets the displayed week without stopping a game or clearing cumulative counts");
        Days(next, require, "a session crossing Sunday retains only the new week's portion", (0, 20));
        clock.Advance(TimeSpan.FromDays(7));
        statistics.GameExited(1);
        require(statistics.Snapshot().Monday == new DateOnly(2027, 1, 11), "long-running games advance to the current week");
        Days(statistics.Snapshot(), require, "multiple elapsed weeks do not leak old days into this week's chart", (0, 20));
        clock.Advance(TimeSpan.FromDays(7));
        Days(statistics.Snapshot(), require, "a new idle week displays zero play time");
        require(statistics.Snapshot().LauncherStarts == 1 && statistics.Snapshot().GameStarts == 1,
            "weekly chart reset preserves lifetime counts");
    }

    static void CheckDaylightSaving(string springData, string autumnData, Action<bool, string> require)
    {
        var starts = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday);
        var ends = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2000, 1, 1),
            new DateTime(2099, 12, 31), TimeSpan.FromHours(1), starts, ends);
        var zone = TimeZoneInfo.CreateCustomTimeZone("JimmCL Deterministic DST", TimeSpan.FromHours(-5),
            "Test DST", "Test Standard", "Test Daylight", [rule]);
        var spring = new FakeClock(Utc(2027, 3, 14, 6, 30), zone); // 01:30 -> 04:30 local.
        using (var statistics = new PlayStatistics(springData, spring))
        {
            statistics.GameStarted(1);
            spring.Advance(TimeSpan.FromHours(2));
            statistics.GameExited(1);
            require(statistics.Snapshot().Monday == new DateOnly(2027, 3, 8), "spring DST keeps the correct local week");
            Days(statistics.Snapshot(), require, "spring's missing hour does not inflate real play time", (6, 120));
            require(statistics.Snapshot().TotalPlaytime == TimeSpan.FromHours(2) && statistics.Snapshot().YearPlaytime == TimeSpan.FromHours(2),
                "lifetime and annual totals use actual elapsed time through spring DST");
        }
        var autumn = new FakeClock(Utc(2027, 11, 7, 4, 30), zone); // 00:30 -> 02:30 local (repeated hour).
        using var repeated = new PlayStatistics(autumnData, autumn);
        repeated.GameStarted(1);
        autumn.Advance(TimeSpan.FromHours(3));
        repeated.GameExited(1);
        require(repeated.Snapshot().Monday == new DateOnly(2027, 11, 1), "autumn DST keeps the correct local week");
        Days(repeated.Snapshot(), require, "autumn's repeated hour remains counted as real elapsed play time", (6, 180));
        require(repeated.Snapshot().TotalPlaytime == TimeSpan.FromHours(3) && repeated.Snapshot().YearPlaytime == TimeSpan.FromHours(3),
            "lifetime and annual totals include the repeated autumn hour");
    }

    static void CheckConcurrent(string data, Action<bool, string> require)
    {
        var clock = new FakeClock(Utc(2027, 1, 4, 10));
        using (var statistics = new PlayStatistics(data, clock))
        {
            Parallel.For(0, 64, i => { statistics.LauncherStarted(); statistics.GameStarted(i % 8 + 1); });
            require(statistics.Snapshot().LauncherStarts == 1 && statistics.Snapshot().GameStarts == 8,
                "concurrent duplicate events count each successful process and launcher only once");
            clock.Advance(TimeSpan.FromMinutes(45));
            Parallel.For(0, 32, i => { if (i % 2 == 0) statistics.Checkpoint(); else _ = statistics.Snapshot(); });
            Parallel.For(0, 64, i => statistics.GameExited(i % 8 + 1));
            Days(statistics.Snapshot(), require, "concurrent snapshots and checkpoints never double count elapsed time", (0, 45));
            require(!statistics.Snapshot().Playing, "concurrent duplicate exit notifications settle to idle");
        }
        using var reopened = new PlayStatistics(data, clock);
        require(reopened.Snapshot().LauncherStarts == 1 && reopened.Snapshot().GameStarts == 8,
            "concurrent checkpoint output remains readable with exact lifetime counts");
        Days(reopened.Snapshot(), require, "concurrent checkpoint output persists exact time", (0, 45));
        require(reopened.Snapshot().TotalPlaytime == TimeSpan.FromMinutes(45) && reopened.Snapshot().YearPlaytime == TimeSpan.FromMinutes(45),
            "concurrent checkpoints persist lifetime and annual totals exactly once");
    }

    static void CheckLegacyMigration(string data, string oldData, Action<bool,string> require)
    {
        static void OldFile(string folder, DateOnly monday) => File.WriteAllBytes(Path.Combine(folder,"play-statistics.json"),
            JsonSerializer.SerializeToUtf8Bytes(new { Monday = monday,
                Ticks = Enumerable.Range(1,7).Select(i => TimeSpan.FromMinutes(i*10).Ticks).ToArray(),
                LauncherStarts = 11L, GameStarts = 7L }));
        OldFile(data,new DateOnly(2026,12,28));
        var clock = new FakeClock(Utc(2027,1,3,18));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            using var statistics = new PlayStatistics(data,clock);
            var value = statistics.Snapshot();
            require(value.TotalPlaytime == TimeSpan.FromMinutes(280) && value.YearPlaytime == TimeSpan.FromMinutes(180),
                "weekly-only migration recovers known dates once, including a week spanning New Year");
            require(value.LauncherStarts == 11 && value.GameStarts == 7 &&
                value.Days.SequenceEqual(Enumerable.Range(1,7).Select(i => TimeSpan.FromMinutes(i*10))),
                "migration preserves the original weekly durations and cumulative counts");
            require(statistics.Snapshot().TotalPlaytime == value.TotalPlaytime,
                "repeated snapshots and repeated reopen never re-add migrated weekly time");
        }
        using (var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(data,"play-statistics.json"))))
            require(json.RootElement.GetProperty("TotalTicks").GetInt64() == TimeSpan.FromMinutes(280).Ticks,
                "a read-only statistics visit durably upgrades the old ledger");
        using (var statistics = new PlayStatistics(data,clock))
        {
            statistics.GameStarted(1);
            clock.Advance(TimeSpan.FromMinutes(5));
            statistics.GameExited(1);
        }
        clock.Advance(TimeSpan.FromDays(8));
        using (var reopened = new PlayStatistics(data,clock))
        {
            Days(reopened.Snapshot(),require,"weekly reset after migration clears only the chart");
            require(reopened.Snapshot().TotalPlaytime == TimeSpan.FromMinutes(285) &&
                reopened.Snapshot().YearPlaytime == TimeSpan.FromMinutes(185),
                "new time adds to migrated totals and survives later weekly resets");
        }
        OldFile(oldData,new DateOnly(2025,12,29));
        using var stale = new PlayStatistics(oldData,clock);
        Days(stale.Snapshot(),require,"an old ledger does not populate the current weekly chart");
        require(stale.Snapshot().TotalPlaytime == TimeSpan.FromMinutes(280) && stale.Snapshot().YearPlaytime == TimeSpan.Zero,
            "migration retains an old known week without inventing history or moving it into this year");
        var compatible = new PlaySnapshot(new DateOnly(2027,1,4),new TimeSpan[7],0,0,false);
        require(compatible.TotalPlaytime == TimeSpan.Zero && compatible.YearPlaytime == TimeSpan.Zero,
            "existing five-argument snapshot construction remains compatible");
    }

    static void CheckYears(string data, string longData, Action<bool,string> require)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("JimmCL New Year +09",TimeSpan.FromHours(9),"Test +09","Test +09");
        var clock = new FakeClock(Utc(2026,12,31,14,50),zone); // Local Thursday 23:50.
        using (var statistics = new PlayStatistics(data,clock))
        {
            statistics.GameStarted(1);
            clock.Advance(TimeSpan.FromMinutes(30));
            statistics.Checkpoint();
            Days(statistics.Snapshot(),require,"local New Year splits dates without resetting the same Monday's week",(3,10),(4,20));
            require(statistics.Snapshot().TotalPlaytime == TimeSpan.FromMinutes(30) && statistics.Snapshot().YearPlaytime == TimeSpan.FromMinutes(20),
                "only the portion after local January 1 belongs to this year's total");
            statistics.GameStarted(2);
            clock.Advance(TimeSpan.FromMinutes(10));
            statistics.GameExited(1);
            clock.Advance(TimeSpan.FromMinutes(10));
            statistics.GameExited(2);
            require(statistics.Snapshot().TotalPlaytime == TimeSpan.FromMinutes(50) && statistics.Snapshot().YearPlaytime == TimeSpan.FromMinutes(40),
                "overlapping games remain deduplicated across New Year");
            clock.Advance(TimeSpan.FromDays(365));
            require(statistics.Snapshot().TotalPlaytime == TimeSpan.FromMinutes(50) && statistics.Snapshot().YearPlaytime == TimeSpan.Zero,
                "idle New Year clears annual time without adding idle time or clearing lifetime time");
        }
        using (var reopened = new PlayStatistics(data,clock))
            require(reopened.Snapshot().TotalPlaytime == TimeSpan.FromMinutes(50) && reopened.Snapshot().YearPlaytime == TimeSpan.Zero,
                "idle annual reset remains correct after reopening a previous year's persisted ledger");

        var beginning = Utc(2026,12,31,23,50);
        var longClock = new FakeClock(beginning);
        var end = Utc(2029,1,1,1);
        using (var statistics = new PlayStatistics(longData,longClock))
        {
            statistics.GameStarted(1);
            longClock.Advance(Utc(2028,1,1,0,20)-longClock.GetUtcNow());
            statistics.Checkpoint();
            require(statistics.Snapshot().TotalPlaytime == longClock.GetUtcNow()-beginning &&
                statistics.Snapshot().YearPlaytime == TimeSpan.FromMinutes(20),
                "a long session crossing multiple New Years keeps all lifetime time and only the current annual portion");
            longClock.Advance(end-longClock.GetUtcNow());
            statistics.GameExited(1);
            require(statistics.Snapshot().TotalPlaytime == end-beginning && statistics.Snapshot().YearPlaytime == TimeSpan.FromHours(1),
                "a full leap year between checkpoints is included exactly once in lifetime time");
        }
        using var final = new PlayStatistics(longData,longClock);
        require(final.Snapshot().TotalPlaytime == end-beginning && final.Snapshot().YearPlaytime == TimeSpan.FromHours(1),
            "cross-year long-session totals persist after shutdown");
    }

    static void CheckProcess(string data, Action<bool,string> require)
    {
        var clock = new FakeClock(Utc(2027,1,4,13));
        using var statistics = new PlayStatistics(data,clock);
        // Use a short-lived copy of this test host, with no GUI or game data.
        using var process = Process.Start(new ProcessStartInfo("dotnet")
        {
            ArgumentList = { typeof(PlayStatisticsChecks).Assembly.Location, "--playtime-test-process" },
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
        })!;
        try
        {
            statistics.Track(process);
            clock.Advance(TimeSpan.FromMinutes(16));
            require(statistics.Snapshot().Playing && statistics.Snapshot().GameStarts == 1,"track owned process");
            process.StandardInput.Close();
            require(process.WaitForExit(8000) && process.ExitCode == 0 &&
                SpinWait.SpinUntil(() => !statistics.Snapshot().Playing,3000),"process exit ends session");
            clock.Advance(TimeSpan.FromHours(2));
            Days(statistics.Snapshot(),require,"process lifetime excludes idle time",(0,16));
        }
        finally { process.StandardInput.Close(); }
    }

    static void CheckRunningShutdown(string data, Action<bool, string> require)
    {
        var clock = new FakeClock(Utc(2027, 1, 4, 8));
        using (var statistics = new PlayStatistics(data, clock))
        {
            statistics.LauncherStarted();
            statistics.GameStarted(7);
            clock.Advance(TimeSpan.FromMinutes(10));
        }
        clock.Advance(TimeSpan.FromHours(10));
        using var reopened = new PlayStatistics(data, clock);
        Days(reopened.Snapshot(), require, "disposing checkpoints an active game but does not count the closed interval", (0, 10));
        require(!reopened.Snapshot().Playing && reopened.Snapshot().GameStarts == 1 && reopened.Snapshot().LauncherStarts == 1,
            "a new launcher does not assume old process IDs are still running");
    }
}
