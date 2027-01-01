namespace JimmCL.Desktop.Gallery;

internal sealed record ScreenshotItem(string Path, string FileName, long Size, DateTimeOffset TakenUtc);

internal sealed record ScreenshotScan(IReadOnlyList<ScreenshotItem> Items, IReadOnlyList<string> Warnings);

/// <summary>Read-only index of the screenshots folder belonging to one game version/instance.</summary>
internal static class ScreenshotIndex
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp"
    };

    internal static ScreenshotScan ScanFolder(string folder, CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var items = new List<ScreenshotItem>();
        string full;
        try { full = Path.GetFullPath(folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            warnings.Add(folder);
            return new ScreenshotScan(items, warnings);
        }
        if (!Directory.Exists(full)) return new ScreenshotScan(items, warnings);

        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        try
        {
            foreach (string path in Directory.EnumerateFiles(full, "*", SearchOption.TopDirectoryOnly))
            {
                ct.ThrowIfCancellationRequested();
                if (!ImageExtensions.Contains(Path.GetExtension(path))) continue;
                FileInfo info;
                try { info = new FileInfo(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                if (!info.Exists || info.Length <= 0) continue;
                string name;
                try { name = info.FullName; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                if (!seen.Add(name)) continue;
                items.Add(new ScreenshotItem(name, info.Name, info.Length,
                    new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            warnings.Add(full);
        }

        items.Sort((left, right) =>
        {
            int byTime = right.TakenUtc.CompareTo(left.TakenUtc);
            if (byTime != 0) return byTime;
            int byName = StringComparer.OrdinalIgnoreCase.Compare(left.FileName, right.FileName);
            return byName != 0 ? byName : StringComparer.Ordinal.Compare(left.Path, right.Path);
        });
        return new ScreenshotScan(items, warnings);
    }

    internal static IReadOnlyList<ScreenshotItem> Sort(IEnumerable<ScreenshotItem> items, bool newestFirst)
    {
        var rows = items.ToList();
        rows.Sort((left, right) =>
        {
            int byTime = newestFirst ? right.TakenUtc.CompareTo(left.TakenUtc) : left.TakenUtc.CompareTo(right.TakenUtc);
            if (byTime != 0) return byTime;
            int byName = StringComparer.OrdinalIgnoreCase.Compare(left.FileName, right.FileName);
            return byName != 0 ? byName : StringComparer.Ordinal.Compare(left.Path, right.Path);
        });
        return rows;
    }
}
