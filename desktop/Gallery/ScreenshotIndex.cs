namespace JimmCL.Desktop.Gallery;

internal sealed record ScreenshotSource(string Id, string Label, string Folder, string? VersionId, bool Shared,
    int Count, DateTimeOffset? LatestUtc);

internal sealed record ScreenshotItem(string Path, string FileName, long Size, DateTimeOffset TakenUtc,
    string SourceId = "", string SourceLabel = "");

internal sealed record ScreenshotScan(IReadOnlyList<ScreenshotItem> Items, IReadOnlyList<string> Warnings);

internal sealed record ScreenshotCatalog(IReadOnlyList<ScreenshotSource> Sources, IReadOnlyList<ScreenshotItem> Items,
    IReadOnlyList<string> Warnings);

/// <summary>Read-only indexes for a single version's screenshots folder and for the global library.</summary>
internal static class ScreenshotIndex
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp"
    };

    internal static string SharedSourceId => "shared";
    internal static string VersionSourceId(string id) => "version:" + id;

    internal static ScreenshotCatalog ScanAll(string root, Func<string, string> displayName, string sharedLabel,
        CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var pending = new List<(ScreenshotSource Source, List<ScreenshotItem> Items)>();
        var seenFolders = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var seenFiles = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        void AddSource(string id, string label, string folder, string? versionId, bool shared)
        {
            string full;
            try { full = Path.GetFullPath(folder); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                warnings.Add(folder);
                return;
            }
            if (!Directory.Exists(full) || !seenFolders.Add(full)) return;
            pending.Add((new ScreenshotSource(id, label, full, versionId, shared, 0, null), []));
        }

        AddSource(SharedSourceId, sharedLabel, Path.Combine(root, "screenshots"), null, true);
        string versionsRoot = Path.Combine(root, "versions");
        var versionIds = new List<string>();
        try
        {
            if (Directory.Exists(versionsRoot))
                versionIds.AddRange(Directory.EnumerateDirectories(versionsRoot)
                    .Select(Path.GetFileName).Where(name => !string.IsNullOrWhiteSpace(name))!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            warnings.Add(versionsRoot);
        }

        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in versionIds)
        {
            string label = "";
            try { label = displayName(id).Trim(); } catch (Exception) { }
            labels[id] = label.Length == 0 ? id : label;
        }
        var duplicateLabels = labels.GroupBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string id in versionIds)
        {
            string label = labels[id];
            if (duplicateLabels.Contains(label) || label.Equals(sharedLabel, StringComparison.OrdinalIgnoreCase))
                label += $" ({id})";
            AddSource(VersionSourceId(id), label, Path.Combine(versionsRoot, id, "screenshots"), id, false);
        }

        var all = new List<ScreenshotItem>();
        var complete = new List<ScreenshotSource>();
        foreach (var entry in pending)
        {
            ct.ThrowIfCancellationRequested();
            var items = entry.Items;
            try
            {
                foreach (string path in Directory.EnumerateFiles(entry.Source.Folder, "*", SearchOption.TopDirectoryOnly))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!ImageExtensions.Contains(Path.GetExtension(path))) continue;
                    FileInfo info;
                    try { info = new FileInfo(path); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                    if (!info.Exists || info.Length <= 0) continue;
                    string full;
                    try { full = info.FullName; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                    if (!seenFiles.Add(full)) continue;
                    items.Add(new ScreenshotItem(full, info.Name, info.Length,
                        new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), entry.Source.Id, entry.Source.Label));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                warnings.Add(entry.Source.Label);
            }
            all.AddRange(items);
            DateTimeOffset? latest = items.Count == 0 ? null : items.Max(item => item.TakenUtc);
            complete.Add(entry.Source with { Count = items.Count, LatestUtc = latest });
        }

        complete.Sort((left, right) =>
        {
            if (left.Shared != right.Shared) return left.Shared ? -1 : 1;
            int byTime = Nullable.Compare(right.LatestUtc, left.LatestUtc);
            if (byTime != 0) return byTime;
            int byLabel = StringComparer.OrdinalIgnoreCase.Compare(left.Label, right.Label);
            return byLabel != 0 ? byLabel : StringComparer.Ordinal.Compare(left.Folder, right.Folder);
        });
        all.Sort(NewestFirst);
        return new ScreenshotCatalog(complete, all, warnings);
    }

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

        items.Sort(NewestFirst);
        return new ScreenshotScan(items, warnings);
    }

    private static int NewestFirst(ScreenshotItem left, ScreenshotItem right)
    {
        int byTime = right.TakenUtc.CompareTo(left.TakenUtc);
        if (byTime != 0) return byTime;
        int byName = StringComparer.OrdinalIgnoreCase.Compare(left.FileName, right.FileName);
        return byName != 0 ? byName : StringComparer.Ordinal.Compare(left.Path, right.Path);
    }

    internal static IReadOnlyList<ScreenshotItem> Filter(IEnumerable<ScreenshotItem> items, string? sourceId) =>
        sourceId is null ? items.ToList() : items.Where(item => item.SourceId == sourceId).ToList();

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
