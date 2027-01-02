// SPDX-FileCopyrightText: 2026 叶满径
// SPDX-License-Identifier: LicenseRef-JimmCL-Source-1.0

using System.Diagnostics;
using System.Text.Json;

namespace JimmCL.Desktop;

internal sealed record PlaySnapshot(DateOnly Monday, TimeSpan[] Days, long LauncherStarts, long GameStarts, bool Playing,
    TimeSpan TotalPlaytime = default, TimeSpan YearPlaytime = default);

// One ledger per local launcher profile. Neither accounts, instance names nor
// process ids are persisted. Overlapping games share the same elapsed interval.
internal sealed class PlayStatistics : IDisposable
{
    // Nullable duration fields distinguish the old weekly-only file from a
    // genuine zero. Persist the migrated result before any weekly reset.
    sealed record Stored(DateOnly Monday, long[] Ticks, long LauncherStarts, long GameStarts,
        long? TotalTicks = null, int Year = 0, long? YearTicks = null);
    readonly string path;
    readonly TimeProvider clock;
    readonly object gate = new();
    readonly HashSet<int> running = [];
    readonly CancellationTokenSource closing = new();
    Stored? state;
    DateTimeOffset cursor;
    ITimer? checkpoint;
    bool started, disposed, readOnly;
    internal event Action? Changed;

    internal PlayStatistics(string data, TimeProvider? clock = null)
    {
        path = Path.Combine(data,"play-statistics.json");
        this.clock = clock ?? TimeProvider.System;
    }

    Stored Read(DateOnly monday, int year)
    {
        try
        {
            if (File.Exists(path))
            {
                var saved = JsonSerializer.Deserialize<Stored>(File.ReadAllBytes(path));
                if (saved is { Ticks.Length: 7, LauncherStarts: >= 0, GameStarts: >= 0 } &&
                    saved.Monday.DayNumber <= DateOnly.MaxValue.DayNumber - 6 &&
                    saved.Ticks.All(t => t >= 0 && t <= TimeSpan.TicksPerDay * 2))
                {
                    if (saved.TotalTicks == null && saved.YearTicks == null && saved.Year == 0)
                    {
                        // The old ledger contains no history outside these seven
                        // dates. Recover exactly those known durations, once.
                        saved = saved with { TotalTicks = saved.Ticks.Sum(), Year = year,
                            YearTicks = saved.Ticks.Where((_, i) => saved.Monday.AddDays(i).Year == year).Sum() };
                        Save(saved);
                    }
                    if (saved is { TotalTicks: >= 0, YearTicks: >= 0, Year: >= 1 and <= 9999 } &&
                        saved.YearTicks <= saved.TotalTicks) return saved;
                }
                throw new JsonException();
            }
        }
        catch (JsonException)
        {
            try { File.Move(path, path + "." + Guid.NewGuid().ToString("N") + ".invalid"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { readOnly = true; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { readOnly = true; }
        return new(monday,new long[7],0,0,0,year,0);
    }

    void Save(Stored? value = null)
    {
        value ??= state;
        if (readOnly || value == null) return;
        try { LocalState.Write(path,JsonSerializer.SerializeToUtf8Bytes(value)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only or full disk must not prevent Minecraft from launching.
            Debug.WriteLine(ex.GetType().Name);
        }
    }

    static DateTimeOffset Midnight(DateOnly day, TimeZoneInfo zone)
    {
        var time = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(time)) time = time.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(time) ? zone.GetAmbiguousTimeOffsets(time).Max() : zone.GetUtcOffset(time);
        return new DateTimeOffset(time,offset);
    }

    Stored Advance()
    {
        var now = clock.GetUtcNow();
        var zone = clock.LocalTimeZone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).DateTime);
        int index = ((int)today.DayOfWeek + 6) % 7;
        var monday = today.AddDays(-index);
        state ??= Read(monday,today.Year);
        if (state.Monday != monday) state = state with { Monday = monday, Ticks = new long[7] };
        if (state.Year != today.Year) state = state with { Year = today.Year, YearTicks = 0 };
        if (running.Count > 0 && now > cursor)
        {
            // Lifetime duration includes the complete interval, even when no
            // checkpoint ran for several years. This year's portion starts at
            // the current local New Year, independently of the weekly chart.
            var newYear = Midnight(new DateOnly(today.Year,1,1),zone);
            var yearFrom = cursor > newYear ? cursor : newYear;
            state = state with { TotalTicks = AddTicks(state.TotalTicks!.Value,(now-cursor).Ticks),
                YearTicks = AddTicks(state.YearTicks!.Value,now > yearFrom ? (now-yearFrom).Ticks : 0) };
            // Use actual local day boundaries (including 23/25-hour DST days).
            // A suspended launcher may have skipped several checkpoints.
            var end = now;
            for (int i = index; i >= 0 && end > cursor; i--)
            {
                var midnight = Midnight(monday.AddDays(i),zone);
                var from = cursor > midnight ? cursor : midnight;
                if (end > from) state.Ticks[i] += (end - from).Ticks;
                end = midnight;
            }
        }
        cursor = now;
        return state;
    }

    static long AddTicks(long current,long elapsed) => elapsed > long.MaxValue-current ? long.MaxValue : current+elapsed;

    internal PlaySnapshot Snapshot()
    {
        lock (gate)
        {
            var data = Advance();
            return new(data.Monday,Array.ConvertAll(data.Ticks,TimeSpan.FromTicks),
                data.LauncherStarts,data.GameStarts,running.Count > 0,
                TimeSpan.FromTicks(data.TotalTicks!.Value),TimeSpan.FromTicks(data.YearTicks!.Value));
        }
    }

    internal void LauncherStarted()
    {
        lock (gate)
        {
            if (started || disposed) return;
            started = true;
            var data = Advance();
            state = data with { LauncherStarts = data.LauncherStarts + 1 };
            Save();
        }
        Changed?.Invoke();
    }

    internal void GameStarted(int id)
    {
        lock (gate)
        {
            if (disposed || running.Contains(id)) return;
            var data = Advance();
            running.Add(id);
            state = data with { GameStarts = data.GameStarts + 1 };
            Save();
            var minute = TimeSpan.FromMinutes(1);
            checkpoint ??= clock.CreateTimer(_ => Checkpoint(),null,minute,minute);
        }
        Changed?.Invoke();
    }

    internal void GameExited(int id)
    {
        lock (gate)
        {
            if (disposed || !running.Contains(id)) return;
            Advance();
            running.Remove(id);
            if (running.Count == 0) { checkpoint?.Dispose(); checkpoint = null; }
            Save();
        }
        Changed?.Invoke();
    }

    internal void Checkpoint()
    {
        lock (gate)
        {
            if (disposed || running.Count == 0) return;
            Advance();
            Save();
        }
        Changed?.Invoke();
    }

    internal void Track(Process process)
    {
        if (disposed) return;
        int id = process.Id;
        GameStarted(id);
        _ = WatchAsync(id,process,closing.Token);
    }

    async Task WatchAsync(int id,Process process,CancellationToken token)
    {
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally { GameExited(id); }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            checkpoint?.Dispose();
            if (running.Count > 0)
            {
                Advance();
                running.Clear();
                Save();
            }
            Changed = null;
        }
        closing.Cancel();
        closing.Dispose();
    }
}
