using System.Globalization;
using System.Text.Json;

namespace JimmCL.Desktop;

// Local-only launch time accounting. Nothing is uploaded; totals are stored beside
// desktop.json so they follow the same profile and portable data directory.
internal static class PlaytimeStore
{
    internal sealed class Data
    {
        public Dictionary<string, long> Days { get; set; } = new();
        public Dictionary<string, long> Versions { get; set; } = new();
        public long TotalSeconds { get; set; }
        public int Sessions { get; set; }
        public string LastVersion { get; set; } = "";
        public DateTime? LastPlayed { get; set; }
    }

    static readonly object Gate = new();
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    static string FilePath(string dataDir) => Path.Combine(dataDir, "playtime.json");

    internal static Data Load(string dataDir)
    {
        try
        {
            string path = FilePath(dataDir);
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<Data>(File.ReadAllBytes(path), Options);
                if (loaded is not null)
                {
                    loaded.Days ??= new();
                    loaded.Versions ??= new();
                    loaded.LastVersion ??= "";
                    loaded.TotalSeconds = Math.Max(0, loaded.TotalSeconds);
                    loaded.Sessions = Math.Max(0, loaded.Sessions);
                    return loaded;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { }
        return new();
    }

    internal static void AddSession(string dataDir, string version, DateTime startedLocal, DateTime endedLocal)
    {
        long seconds = (long)(endedLocal - startedLocal).TotalSeconds;
        if (seconds <= 0) return;
        lock (Gate)
        {
            var data = Load(dataDir);
            var cursor = startedLocal;
            long remaining = seconds;
            while (remaining > 0)
            {
                var next = cursor.Date.AddDays(1);
                long available = Math.Max(1, (long)(next - cursor).TotalSeconds);
                long chunk = Math.Min(remaining, available);
                string key = cursor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                data.Days[key] = data.Days.GetValueOrDefault(key) + chunk;
                remaining -= chunk;
                cursor = next;
            }
            data.TotalSeconds += seconds;
            data.Versions[version] = data.Versions.GetValueOrDefault(version) + seconds;
            data.Sessions++;
            data.LastVersion = version;
            data.LastPlayed = endedLocal;
            try
            {
                Directory.CreateDirectory(dataDir);
                LocalState.Write(FilePath(dataDir), JsonSerializer.SerializeToUtf8Bytes(data, Options));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static long DaySeconds(Data data, DateTime day) =>
        data.Days.GetValueOrDefault(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    internal static long WeekSeconds(Data data, DateTime day)
    {
        var monday = day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        long total = 0;
        for (int i = 0; i < 7; i++) total += DaySeconds(data, monday.AddDays(i));
        return total;
    }

    internal static long[] WeekBars(Data data, DateTime day)
    {
        var monday = day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        var values = new long[7];
        for (int i = 0; i < 7; i++) values[i] = DaySeconds(data, monday.AddDays(i));
        return values;
    }

    internal static string Hours(long seconds) =>
        (seconds / 3600d).ToString("0.0", CultureInfo.InvariantCulture);
}
