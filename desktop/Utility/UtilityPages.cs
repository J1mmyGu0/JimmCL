#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace JimmCL.Desktop.Utility;

// Cross-platform Avalonia 12.2.1 port of the original PCL-JimmCL ToolboxServices.
// Original author: 龙腾猫跃. Derivative maintenance: 叶满径 (JimmCL).
public sealed class UtilityPages
{
    private const long MaxHintFileBytes = 1024 * 1024;
    private static int activeDownloads;
    private static int cleaning;
    private static int optimizing;

    private static readonly string[] ProtectedSegments =
    [
        "saves",
        "mods",
        "config",
        "screenshots",
        "resourcepacks",
        "shaderpacks",
        "PCL",
        "JimmCL",
        "Setup.ini",
        "accounts.json",
        "launcher_accounts.json"
    ];

    private static readonly HashSet<string> CleanableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".log", ".gz", ".txt", ".zip", ".class", ".java", ".json", ".html", ".csv"
    };

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly string[] CaveResourceMessages = LoadEmbeddedCaveMessages();

    private readonly DesktopContext _context;

    public UtilityPages(DesktopContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public sealed class CleanupFile
    {
        public string Root { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public long Length { get; set; }
        public DateTime Modified { get; set; }
        public string Category { get; set; } = string.Empty;
    }

    public sealed class DownloadResult
    {
        public string FilePath { get; init; } = string.Empty;
        public long BytesWritten { get; init; }
        public string Sha256 { get; init; } = string.Empty;
        public TimeSpan Elapsed { get; init; }
    }

    private string T(string zh, string en, string tw) => _context.T(zh, en, tw);

    private void Status(string message) => _context.Status(message);

    public static string[] GetCaveMessages()
    {
        return CaveResourceMessages.Length == 0
            ? []
            : (string[])CaveResourceMessages.Clone();
    }

    public string[] GetLocalizedCaveMessages() => CaveResourceMessages.Length > 0
        ? GetCaveMessages()
        : [T("没有找到回声洞留言。", "No Echo Cave messages were found.", "沒有找到回聲洞留言。")];

    private static string[] LoadEmbeddedCaveMessages()
    {
        try
        {
            var assembly = typeof(UtilityPages).Assembly;
            var name = assembly.GetManifestResourceNames()
                .FirstOrDefault(n =>
                    string.Equals(n, "JimmCL.Toolbox.Cave.json", StringComparison.OrdinalIgnoreCase) ||
                    n.EndsWith("Cave.json", StringComparison.OrdinalIgnoreCase));
            if (name is null)
                return [];

            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null)
                return [];

            using var doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
                return [];

            var list = new List<string>();
            foreach (var item in messages.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var text = item.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                        list.Add(text);
                }
            }
            return list.ToArray();
        }
        catch
        {
            return [];
        }
    }

    public static int Fortune(DateTime day, string identity)
    {
        // Date-only, culture-independent, stable across restarts and architectures.
        var payload = "JimmCL/Fortune/" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "/" + (identity ?? string.Empty);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return (int)(BinaryPrimitives.ReadUInt32LittleEndian(hash) % 101u);
    }

    public static string? GetHintFromFile(string? file)
    {
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            return null;

        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > MaxHintFileBytes)
                return null;

            var lines = File.ReadAllLines(file, Encoding.UTF8)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.Trim())
                .ToArray();

            return lines.Length == 0 ? null : lines[Random.Shared.Next(lines.Length)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }

    public static string SuggestedFileName(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return string.Empty;

        string raw;
        try
        {
            var last = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
            raw = Uri.UnescapeDataString(last);
        }
        catch (UriFormatException)
        {
            return string.Empty;
        }

        foreach (var ch in Path.GetInvalidFileNameChars())
            raw = raw.Replace(ch, '_');
        raw = raw.Replace('/', '_').Replace('\\', '_').Trim().TrimEnd('.', ' ');

        if (string.IsNullOrWhiteSpace(raw) || raw is "." or "..")
            return string.Empty;

        if (IsReservedFileName(raw))
            raw = "_" + raw;

        return raw;
    }

    public string? ValidateDownloadInputs(string? url, string? fileName, string? folder, out Uri? parsedUri, out string targetPath)
    {
        parsedUri = null;
        targetPath = string.Empty;

        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host) || uri.UserInfo.Length > 0)
        {
            return T("下载地址必须是有效的 HTTP 或 HTTPS 链接。", "Download URL must be a valid HTTP or HTTPS link.", "下載位址必須是有效的 HTTP 或 HTTPS 連結。");
        }

        if (string.IsNullOrWhiteSpace(fileName))
            return T("文件名不能为空。", "File name cannot be empty.", "檔案名稱不能為空。");

        var trimmedName = fileName.Trim();
        if (trimmedName is "." or ".." ||
            trimmedName != Path.GetFileName(trimmedName) ||
            trimmedName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            trimmedName.Contains('/') ||
            trimmedName.Contains('\\') ||
            trimmedName.EndsWith('.') ||
            trimmedName.EndsWith(' '))
        {
            return T("文件名包含无效字符或路径分隔符。", "File name contains invalid characters or path separators.", "檔案名稱包含無效字元或路徑分隔符號。");
        }

        if (IsReservedFileName(trimmedName))
            return T("文件名使用了系统保留名称。", "File name uses a reserved device name.", "檔案名稱使用了系統保留名稱。");

        if (string.IsNullOrWhiteSpace(folder))
            return T("请选择保存文件夹。", "Please choose a destination folder.", "請選擇儲存資料夾。");

        var trimmedFolder = folder.Trim();
        if (!Path.IsPathFullyQualified(trimmedFolder))
            return T("请选择完整的保存文件夹路径。", "Please choose a fully qualified destination folder.", "請選擇完整的儲存資料夾路徑。");

        string fullFolder;
        try
        {
            fullFolder = Path.GetFullPath(trimmedFolder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return T("保存文件夹路径无效。", "Destination folder path is invalid.", "儲存資料夾路徑無效。");
        }
        if (File.Exists(fullFolder))
            return T("保存路径不是文件夹。", "Destination path is not a folder.", "儲存路徑不是資料夾。");

        var target = Path.Combine(fullFolder, trimmedName);
        if (File.Exists(target) || Directory.Exists(target))
            return T("目标文件已存在，请换一个文件名或保存位置。", "Target file already exists; choose another name or folder.", "目標檔案已存在，請換一個檔案名稱或儲存位置。");

        parsedUri = uri;
        targetPath = target;
        return null;
    }

    public async Task<DownloadResult> DownloadFileAsync(
        Uri uri,
        string targetPath,
        string? expectedSha256,
        IProgress<(long Received, long? Total, double BytesPerSecond)>? progress,
        CancellationToken cancellationToken)
    {
        var fullTarget = Path.GetFullPath(targetPath);
        var folder = Path.GetDirectoryName(fullTarget)
            ?? throw new ArgumentException(T("目标路径无效。", "Target path is invalid.", "目標路徑無效。"));

        if (File.Exists(fullTarget))
            throw new IOException(T("目标文件已存在。", "Target file already exists.", "目標檔案已存在。"));

        var normalizedExpected = NormalizeHexHash(expectedSha256);
        if (!string.IsNullOrEmpty(normalizedExpected) && (normalizedExpected.Length != 64 || !normalizedExpected.All(Uri.IsHexDigit)))
            throw new ArgumentException(T("期望的 SHA-256 必须是 64 位十六进制字符串。", "Expected SHA-256 must be a 64-character hexadecimal string.", "預期的 SHA-256 必須是 64 位十六進位字串。"));

        Directory.CreateDirectory(folder);
        var partPath = fullTarget + "." + Guid.NewGuid().ToString("N") + ".jimmcl.part";
        if (File.Exists(partPath))
            throw new IOException(T("检测到未完成的临时文件，请先移除或更换文件名：", "An incomplete temp file already exists; remove it or pick another name: ", "偵測到未完成的暫存檔，請先移除或更換檔名：") + Path.GetFileName(partPath));

        var sw = Stopwatch.StartNew();
        long received = 0;
        string actualSha256;
        bool moved = false, created = false;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("Accept", "*/*");

            using var response = await _context.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength;
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var fileStream = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                created = true;
                var buffer = new byte[81920];
                var lastReport = Stopwatch.GetTimestamp();
                int read;
                while ((read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    hasher.AppendData(buffer, 0, read);
                    received += read;

                    if (Stopwatch.GetElapsedTime(lastReport).TotalMilliseconds >= 80)
                    {
                        lastReport = Stopwatch.GetTimestamp();
                        var elapsedSec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                        progress?.Report((received, total, received / elapsedSec));
                    }
                }
                await fileStream.FlushAsync(cancellationToken);
            }

            actualSha256 = Convert.ToHexStringLower(hasher.GetHashAndReset());
            if (!string.IsNullOrEmpty(normalizedExpected) &&
                !CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(actualSha256),
                    Encoding.ASCII.GetBytes(normalizedExpected)))
            {
                throw new InvalidDataException(
                    T("SHA-256 校验失败，已删除临时文件。\n期望：", "SHA-256 verification failed; temp file removed.\nExpected: ", "SHA-256 校驗失敗，已刪除暫存檔。\n預期：")
                    + normalizedExpected + "\n"
                    + T("实际：", "Actual: ", "實際：") + actualSha256);
            }

            File.Move(partPath, fullTarget, overwrite: false);
            moved = true;
            sw.Stop();
            progress?.Report((received, received, received / Math.Max(0.05, sw.Elapsed.TotalSeconds)));

            return new DownloadResult
            {
                FilePath = fullTarget,
                BytesWritten = received,
                Sha256 = actualSha256,
                Elapsed = sw.Elapsed
            };
        }
        finally
        {
            if (created && !moved)
            {
                try
                {
                    if (File.Exists(partPath))
                        File.Delete(partPath);
                }
                catch
                {
                    // Best-effort cleanup of incomplete temp file.
                }
            }
        }
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static bool IsFilesystemRoot(string fullPath)
    {
        var trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = (Path.GetPathRoot(fullPath) ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(trimmed, root, PathComparison);
    }

    private static bool IsReparsePointOrSymlink(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                return (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null;
            }
            if (Directory.Exists(path))
            {
                var info = new DirectoryInfo(path);
                return (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }

    public static bool IsProtected(string root, string file)
    {
        try
        {
            var fullRoot = Path.GetFullPath(root);
            var fullFile = Path.GetFullPath(file);
            var relative = Path.GetRelativePath(fullRoot, fullFile);
            if (relative.StartsWith("..", PathComparison))
                return true;

            var parts = relative.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            return parts.Any(part => ProtectedSegments.Contains(part, StringComparer.OrdinalIgnoreCase));
        }
        catch
        {
            return true;
        }
    }

    public static bool IsSafeChild(string root, string child)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(child))
            return false;

        try
        {
            var basePath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var targetPath = Path.GetFullPath(child);

            if (string.IsNullOrEmpty(basePath) || IsFilesystemRoot(basePath))
                return false;

            var prefix = basePath + Path.DirectorySeparatorChar;
            if (!targetPath.StartsWith(prefix, PathComparison))
                return false;

            // Walk descendants strictly inside root to reject symlinks/junctions without
            // failing on legitimate OS mount symlinks above root (such as /var on macOS).
            var current = targetPath;
            while (!string.IsNullOrEmpty(current) && current.StartsWith(prefix, PathComparison))
            {
                if (IsReparsePointOrSymlink(current))
                    return false;
                var parent = Path.GetDirectoryName(current);
                if (parent is null || parent.Length >= current.Length)
                    break;
                current = parent;
            }

            if (IsReparsePointOrSymlink(basePath)) return false;

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static List<string> SafeFiles(string root, string directory)
    {
        var result = new List<string>();
        if (!IsSafeChild(root, directory) || !Directory.Exists(directory))
            return result;

        var pending = new Stack<string>();
        pending.Push(directory);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!IsSafeChild(root, current))
                continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    if (IsSafeChild(root, file))
                        result.Add(file);
                }
                foreach (var subdir in Directory.EnumerateDirectories(current))
                {
                    if (IsSafeChild(root, subdir))
                        pending.Push(subdir);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }
        }

        return result;
    }

    public static List<CleanupFile> BuildCleanupPlan(IEnumerable<string> gameFolders, string? cacheFolder)
    {
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var result = new Dictionary<string, CleanupFile>(comparer);

        void AddFile(string root, string file, string category)
        {
            if (!IsSafeChild(root, file) || IsProtected(root, file))
                return;
            try
            {
                var info = new FileInfo(file);
                if (info.Exists && info.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-24))
                {
                    result[info.FullName] = new CleanupFile
                    {
                        Root = root,
                        Path = info.FullName,
                        Length = info.Length,
                        Modified = info.LastWriteTimeUtc,
                        Category = category
                    };
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        foreach (var entry in gameFolders.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(comparer))
        {
            string root;
            try
            {
                root = Path.GetFullPath(entry);
            }
            catch
            {
                continue;
            }

            if (!Directory.Exists(root))
                continue;

            var instances = new List<string> { root };
            var versionsDir = Path.Combine(root, "versions");
            if (IsSafeChild(root, versionsDir) && Directory.Exists(versionsDir))
            {
                try
                {
                    instances.AddRange(Directory.EnumerateDirectories(versionsDir).Where(dir => IsSafeChild(root, dir)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            foreach (var instance in instances)
            {
                foreach (var folderName in new[] { "logs", "crash-reports", "debug", ".mixin.out" })
                {
                    var sub = Path.Combine(instance, folderName);
                    foreach (var file in SafeFiles(root, sub))
                    {
                        var ext = Path.GetExtension(file);
                        if (!Path.GetFileName(file).Equals("latest.log", StringComparison.OrdinalIgnoreCase) && CleanableExtensions.Contains(ext))
                            AddFile(root, file, folderName);
                    }
                }

                try
                {
                    foreach (var file in Directory.EnumerateFiles(instance))
                    {
                        var name = Path.GetFileName(file);
                        if ((name.StartsWith("hs_err_pid", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) ||
                            string.Equals(name, "WailaErrorOutput.txt", StringComparison.OrdinalIgnoreCase))
                        {
                            AddFile(root, file, "root-log");
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(cacheFolder))
        {
            try
            {
                var cacheRoot = Path.GetFullPath(cacheFolder);
                if (Directory.Exists(cacheRoot))
                {
                    var cutoff = DateTime.UtcNow.AddDays(-1);
                    var subPaths = new[]
                    {
                        Path.Combine(cacheRoot, "Download"),
                        Path.Combine(cacheRoot, "Cache", "Images"),
                        Path.Combine(cacheRoot, "Cache", "Background")
                    };
                    foreach (var sub in subPaths)
                    {
                        foreach (var file in SafeFiles(cacheRoot, sub))
                        {
                            try
                            {
                                if (File.GetLastWriteTimeUtc(file) < cutoff)
                                    AddFile(cacheRoot, file, "cache");
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        return result.Values.OrderBy(file => file.Path, comparer).ToList();
    }

    public static long ExecuteCleanup(IEnumerable<CleanupFile> plan, Action<string> recycle)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(recycle);

        long bytes = 0;
        foreach (var entry in plan)
        {
            // Revalidate at execution time, including changes made after the preview was shown.
            if (!IsSafeChild(entry.Root, entry.Path) || IsProtected(entry.Root, entry.Path))
                continue;

            try
            {
                var current = new FileInfo(entry.Path);
                if (!current.Exists || current.Length != entry.Length || current.LastWriteTimeUtc != entry.Modified)
                    continue;

                using (File.Open(entry.Path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                }

                recycle(entry.Path);
                bytes += entry.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return bytes;
    }

    private string QuarantineRoot => Path.Combine(_context.Data, "Trash");

    private (long Bytes, string Folder) ExecuteCleanupToQuarantine(List<CleanupFile> plan)
    {
        var batch = Path.Combine(QuarantineRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture));
        // Keep each game's relative paths separate, even if different game folders use identical version names.
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var roots = plan.Select(file => file.Root).Distinct(comparer).ToArray();
        var byFile = plan.ToDictionary(file => file.Path, comparer);
        var bytes = ExecuteCleanup(plan, source =>
        {
            var entry = byFile[source];
            var root = entry.Root;
            if (!IsSafeChild(root, source)) throw new IOException(source);
            var category = entry.Category == "cache" ? "launcher" : $"game-{Array.FindIndex(roots, r => comparer.Equals(r, root)) + 1}";
            var target = Path.Combine(batch, category, Path.GetRelativePath(root, source));
            if (!IsSafeChild(_context.Data, target)) throw new IOException(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target, overwrite: false);
        });
        return (bytes, batch);
    }

    public static bool IsAdministrator() => Environment.IsPrivilegedProcess;

    public static Action ApplySurprise(Control target, int kind)
    {
        ArgumentNullException.ThrowIfNull(target);
        var oldTransform = target.RenderTransform;
        var oldOrigin = target.RenderTransformOrigin;
        target.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        target.RenderTransform = kind switch
        {
            0 => new ScaleTransform(-1, 1),
            1 => new ScaleTransform(1, -1),
            2 => new ScaleTransform(-1, -1),
            3 => new RotateTransform(8),
            _ => new ScaleTransform(0.82, 0.82)
        };

        bool restored = false;
        return () =>
        {
            if (restored)
                return;
            restored = true;
            target.RenderTransform = oldTransform;
            target.RenderTransformOrigin = oldOrigin;
        };
    }

    internal static (long BeforeManagedBytes, long AfterManagedBytes, long BeforeWorkingSet, long AfterWorkingSet) OptimizeManagedMemory()
    {
        using var process = Process.GetCurrentProcess();
        long beforeManaged = GC.GetTotalMemory(false);
        long beforeWorkingSet = process.WorkingSet64;
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        process.Refresh();
        return (beforeManaged, GC.GetTotalMemory(false), beforeWorkingSet, process.WorkingSet64);
    }

    private static MyCard ToolboxCard(string title, Control content, Thickness inset)
    {
        var header = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 13.5,
            Margin = new Thickness(15, 10, 15, 0), VerticalAlignment = VerticalAlignment.Top };
        content.Margin = inset;
        var layout = new Grid { Children = { header, content } };
        return new MyCard { Child = layout };
    }

    private static ScrollViewer ToolPage(params Control[] cards)
    {
        var body = new StackPanel { Margin = new Thickness(25), Spacing = 15 };
        foreach (var card in cards) body.Children.Add(card);
        return new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body };
    }

    private static Button ToolButton(string caption)
        => new() { Content = caption, Width = 140, Height = 35, Padding = new Thickness(5, 0) };

    public Control Tools()
    {
        var fortune = ToolButton(T("今日人品", "Daily fortune", "今日人品"));
        var memory = ToolButton(T("内存优化", "Optimize memory", "記憶體最佳化"));
        var cleanup = ToolButton(T("清理游戏垃圾", "Clean game files", "清理遊戲垃圾"));
        var surprise = ToolButton(T("千万别点", "Don't click", "千萬別點"));
        surprise.Foreground = new SolidColorBrush(Color.Parse("#C83336"));
        ToolTip.SetTip(surprise, T("原版风格的界面彩蛋，几秒后自动恢复；再次点击可立即恢复。",
            "Click again to restore the interface, or wait four seconds.", "原版風格的介面彩蛋，幾秒後自動恢復。再次點擊可立即恢復。"));
        ToolTip.SetTip(memory, T("回收启动器中暂时不再使用的内存。", "Reclaim unused launcher memory.", "回收啟動器中暫時不再使用的記憶體。"));
        ToolTip.SetTip(cleanup, T("预览后将游戏日志、崩溃报告和临时下载缓存移入隔离区。",
            "Preview and archive game logs, crash reports and temporary downloads.", "預覽後將遊戲日誌、當機報告和暫存下載移至隔離區。"));
        var actions = new WrapPanel { ItemSpacing = 15, LineSpacing = 12, Children = { fortune, memory, cleanup, surprise } };
        var toolbox = ToolboxCard(T("百宝箱", "Toolbox", "百寶箱"), actions, new Thickness(25, 42, 21, 22));
        var cave = new TextBlock
        {
            Text = T("点击这里查看原版 PCL 作者与网友们的回声洞留言。", "Click here for messages from the original PCL author and community.",
                "點擊這裡查看原版 PCL 作者與網友們的回聲洞留言。"),
            TextWrapping = TextWrapping.Wrap, FontSize = 13.5
        };
        var caveCard = ToolboxCard(T("回声洞", "Echo cave", "回聲洞"), cave, new Thickness(25, 39, 25, 16));
        caveCard.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        caveCard.Focusable = true;
        var page = ToolPage(toolbox, caveCard, BuildDownloadSection());
        var messages = GetLocalizedCaveMessages();
        bool animating = false;
        async Task NextMessage()
        {
            if (animating) return;
            var text = messages[Random.Shared.Next(messages.Length)].Replace("\\n", Environment.NewLine);
            animating = true;
            try
            {
                if (_context.Settings.Animations)
                {
                    int[] delays = [30, 40, 15, 40, 20, 20, 30, 15, 25, 15, 150];
                    double[] opacity = [0, 1, 0, .9, 0, .8, 0, .7, 0, .5, 0];
                    for (int i = 0; i < delays.Length; i++)
                    {
                        cave.Opacity = opacity[i];
                        await Task.Delay(delays[i]);
                        if (TopLevel.GetTopLevel(cave) == null) return;
                    }
                    cave.Opacity = 1;
                    var indices = StringInfo.ParseCombiningCharacters(text);
                    int step = Math.Max(1, (indices.Length + 44) / 45);
                    for (int i = step; i < indices.Length; i += step)
                    {
                        cave.Text = text[..indices[i]];
                        await Task.Delay(60);
                        if (TopLevel.GetTopLevel(cave) == null) return;
                    }
                }
            }
            finally { cave.Opacity = 1; cave.Text = text; animating = false; }
        }
        caveCard.PointerReleased += async (_, e) =>
        {
            if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) await NextMessage();
        };
        caveCard.KeyDown += async (_, e) =>
        {
            if (e.Key is not (Avalonia.Input.Key.Space or Avalonia.Input.Key.Enter)) return;
            e.Handled = true;
            await NextMessage();
        };
        fortune.Click += async (_, _) =>
        {
            var today = DateTime.Today;
            var score = Fortune(today, _context.Settings.OfflineName);
            var message = score == 100 ? T("满分！", "Perfect score!", "滿分！")
                : score >= 80 ? T("今天运气不错！", "It's your lucky day!", "今天運氣不錯！")
                : score >= 40 ? T("平常心就好。", "Take it easy.", "平常心就好。")
                : T("只是个娱乐小游戏，明天再试试！", "Just for fun. Try again tomorrow!", "只是個娛樂小遊戲，明天再試試！");
            await _context.Window.PromptAsync(
                T("你今天的人品值是：", "Your score today is ", "你今天的人品值是：") + $"{score} / 100\n{message}",
                $"{fortune.Content} · {today:yyyy-MM-dd}", T("我知道了", "OK", "我知道了"), [], singleButton: true);
        };
        cleanup.Click += async (_, _) =>
        {
            if (Interlocked.CompareExchange(ref cleaning, 1, 0) != 0)
            {
                Status(T("清理任务尚未结束", "Cleanup is still in progress.", "清理工作尚未結束"));
                return;
            }
            try { await CleanAsync(); }
            catch (Exception ex) { Status(T("清理未完成：", "Cleanup failed. ", "清理未完成：") + ex.Message); }
            finally { Interlocked.Exchange(ref cleaning, 0); }
        };
        memory.Click += async (_, _) =>
        {
            if (Interlocked.CompareExchange(ref optimizing, 1, 0) != 0)
            {
                Status(T("内存优化尚未结束，请稍等", "Memory optimization is still running.", "記憶體最佳化尚未結束，請稍等"));
                return;
            }
            try
            {
                Status(T("正在进行内存优化……", "Optimizing memory…", "正在進行記憶體最佳化……"));
                var result = await Task.Run(OptimizeManagedMemory);
                var delta = FormatSignedBytes(result.AfterManagedBytes - result.BeforeManagedBytes);
                Status(T($"内存优化完成，启动器托管内存变化 {delta}", $"Done. Managed memory change {delta}", $"記憶體最佳化完成，啟動器受控記憶體變化 {delta}"));
            }
            catch (Exception ex) { Status(ex.Message); }
            finally { Interlocked.Exchange(ref optimizing, 0); }
        };
        var restoreTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        Action? restore = null;
        void Reset()
        {
            restoreTimer.Stop();
            restore?.Invoke();
            restore = null;
            surprise.Content = T("千万别点", "Don't click", "千萬別點");
        }
        restoreTimer.Tick += (_, _) => Reset();
        surprise.Click += (_, _) =>
        {
            if (restore != null) { Reset(); return; }
            var target = (TopLevel.GetTopLevel(page) as Window)?.Content as Control ?? page;
            restore = ApplySurprise(target, Random.Shared.Next(5));
            surprise.Content = T("恢复界面", "Restore", "恢復介面");
            restoreTimer.Start();
        };
        page.DetachedFromVisualTree += (_, _) => Reset();
        page.KeyDown += (_, e) =>
        {
            if (restore == null || e.Key != Avalonia.Input.Key.Escape) return;
            Reset();
            e.Handled = true;
        };

        return page;
    }

    // Embedded directly below the two font selectors on the Personalization page.
    public Control MotdPreview()
    {
        var display = new TextBlock
        {
            Text = T("MOTD preview: A Minecraft Server · 欢迎加入", "MOTD preview: A Minecraft Server · Welcome", "MOTD preview: A Minecraft Server · 歡迎加入"),
            Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap
        };
        if (!string.IsNullOrWhiteSpace(_context.MotdFont)) display.FontFamily = new FontFamily(_context.MotdFont);
        var endpoint = new TextBox { Text = "localhost:25565", Height = 28, MinWidth = 200, Margin = new Thickness(0, 12, 0, 8) };
        var query = ToolButton(T("读取服务器 MOTD", "Read server MOTD", "讀取伺服器 MOTD"));
        query.Width = 190;
        query.HorizontalAlignment = HorizontalAlignment.Left;
        query.Click += async (_, _) =>
        {
            query.IsEnabled = false;
            try
            {
                string message = await Multiplayer.Motd.QueryAsync(endpoint.Text ?? "");
                // Match the WPF font sample: show the plain text on the same background as the settings.
                display.Text = System.Text.RegularExpressions.Regex.Replace(message, "§[0-9a-fklmnorA-FKLMNOR]", "");
            }
            catch (OperationCanceledException) { display.Text = T("连接服务器超时。", "The server connection timed out.", "連線至伺服器逾時。"); }
            catch (ArgumentException) { display.Text = T("服务器地址无效。", "Invalid server address.", "伺服器位址無效。"); }
            catch (Exception) { display.Text = T("读取服务器 MOTD 失败。", "Could not read the server MOTD.", "讀取伺服器 MOTD 失敗。"); }
            finally { query.IsEnabled = true; }
        };
        return new StackPanel { Children = { display, endpoint, query } };
    }

    private async Task CleanAsync()
    {
        bool Busy() => _context.Window.IsGameOrDownloadBusy || Volatile.Read(ref activeDownloads) > 0;
        if (Busy())
        {
            Status(T("请先关闭游戏并等待下载任务完成，再清理游戏垃圾", "Close the game and wait for downloads to finish before cleaning up.",
                "請先關閉遊戲並等待下載工作完成，再清理遊戲垃圾"));
            return;
        }
        string[] Roots() => _context.Settings.Folders.Append(_context.Root).Where(Path.IsPathFullyQualified).ToArray();
        var roots = Roots();
        var plan = await Task.Run(() => BuildCleanupPlan(roots, _context.Data));
        if (plan.Count == 0)
        {
            Status(T("没有找到需要清理的游戏日志或临时下载缓存", "There are no old game logs or temporary downloads to clean up.",
                "沒有找到需要清理的遊戲日誌或暫存下載快取"));
            return;
        }
        var total = FormatBytes(plan.Sum(file => file.Length));
        var question = T($"将把 {plan.Count} 个日志 / 缓存文件移到 JimmCL 回收目录，共约 {total}。",
            $"Move {plan.Count} log and cache files ({total}) to the JimmCL trash folder?",
            $"將把 {plan.Count} 個日誌 / 快取檔案移到 JimmCL 回收目錄，共約 {total}。")
            + "\n\n" + string.Join("\n", plan.Take(6).Select(file => file.Path)) + (plan.Count > 6 ? "\n…" : "")
            + "\n\n" + T("不处理存档、Mod、配置、截图或账号文件。是否继续？",
                "Saves, mods, settings, screenshots and account files will be left untouched.",
                "不處理存檔、Mod、設定、螢幕截圖或帳號檔案。是否繼續？");
        if (!await _context.ConfirmAsync(question, T("清理游戏垃圾", "Clean game files", "清理遊戲垃圾"),
            T("移到回收目录", "Move to trash", "移到回收目錄"))) return;
        if (Busy() || !roots.SequenceEqual(Roots()))
        {
            Status(T("游戏、目录或下载状态已变化，已取消本次清理", "The game, folders or downloads changed. Cleanup was canceled.",
                "遊戲、目錄或下載狀態已變化，已取消本次清理"));
            return;
        }
        var result = await Task.Run(() => ExecuteCleanupToQuarantine(plan));
        var size = FormatBytes(result.Bytes);
        Status(T($"清理完成，已移到回收目录约 {size}。被占用或已变化的文件会跳过。",
            $"Moved {size} to the trash folder. Changed or locked files were skipped.",
            $"清理完成，已移到回收目錄約 {size}。使用中或已變更的檔案會略過。")
            + (result.Bytes > 0 ? "\n" + result.Folder : ""));
    }

    private Control BuildDownloadSection()
    {
        var body = new StackPanel { Spacing = 9 };
        var title = T("下载自定义文件", "Download a custom file", "下載自訂檔案");
        var card = ToolboxCard(title, body, new Thickness(25, 38, 25, 21));
        var urlBox = new TextBox { Height = 28 };
        var fileNameBox = new TextBox { Height = 28 };
        var folderBox = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(_context.Settings.CacheDownloadFolder)
                ? Path.Combine(_context.Data, "MyDownload") : _context.Settings.CacheDownloadFolder,
            Height = 28
        };
        bool userEditedName = false;
        fileNameBox.TextChanged += (_, _) =>
        {
            if (fileNameBox.IsFocused) userEditedName = !string.IsNullOrWhiteSpace(fileNameBox.Text);
        };
        urlBox.TextChanged += (_, _) =>
        {
            if (!userEditedName) fileNameBox.Text = SuggestedFileName(urlBox.Text);
        };

        var folderRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var chooseFolderBtn = new Button { Content = T("选择", "Browse", "選擇"), Classes = { "flat" },
            Padding = new Thickness(4), Height = 28, Margin = new Thickness(6, 0, 0, 0) };
        Grid.SetColumn(chooseFolderBtn, 1);
        folderRow.Children.Add(folderBox);
        folderRow.Children.Add(chooseFolderBtn);
        chooseFolderBtn.Click += async (_, _) =>
        {
            try
            {
                if (await _context.ChooseFolderAsync() is { } picked) folderBox.Text = picked;
            }
            catch (Exception ex) { Status(ex.Message); }
        };

        var progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 5, IsVisible = false };
        var dlStatus = new TextBlock { IsVisible = false, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var dlButtons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 16, LineSpacing = 8,
            Margin = new Thickness(0, 6, 0, 0) };
        var startDlBtn = ToolButton(T("开始下载", "Start download", "開始下載"));
        startDlBtn.Classes.Add("primary");
        var openBtn = ToolButton(T("打开文件夹", "Open folder", "開啟資料夾"));
        openBtn.Width = startDlBtn.Width = 135;
        dlButtons.Children.Add(startDlBtn);
        dlButtons.Children.Add(openBtn);
        CancellationTokenSource? dlCts = null;
        void Validate()
        {
            var reason = ValidateDownloadInputs(urlBox.Text, fileNameBox.Text, folderBox.Text, out _, out _);
            bool absolute = Path.IsPathFullyQualified(folderBox.Text?.Trim() ?? "");
            startDlBtn.IsEnabled = dlCts == null && reason == null && absolute;
            ToolTip.SetTip(startDlBtn, reason);
            openBtn.IsEnabled = absolute && !File.Exists(folderBox.Text);
        }
        Validate();
        urlBox.TextChanged += (_, _) => Validate();
        fileNameBox.TextChanged += (_, _) => Validate();
        folderBox.TextChanged += (_, _) => Validate();
        void RememberFolder()
        {
            string path = folderBox.Text?.Trim() ?? "";
            if (Path.IsPathFullyQualified(path) && path != _context.Settings.CacheDownloadFolder)
            {
                _context.Settings.CacheDownloadFolder = path;
                try { _context.Save(); } catch (Exception ex) { Status(ex.Message); }
            }
        }
        folderBox.LostFocus += (_, _) => RememberFolder();
        openBtn.Click += (_, _) =>
        {
            try
            {
                RememberFolder();
                _context.Open(Directory.CreateDirectory(folderBox.Text!.Trim()).FullName);
                Validate();
            }
            catch (Exception ex) { Status(ex.Message); }
        };
        urlBox.KeyDown += async (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter || !startDlBtn.IsEnabled) return;
            e.Handled = true;
            await Download();
        };
        startDlBtn.Click += async (_, _) => await Download();
        async Task Download()
        {
            if (dlCts != null) { dlCts.Cancel(); return; }
            RememberFolder();
            var error = ValidateDownloadInputs(urlBox.Text, fileNameBox.Text, folderBox.Text, out var uri, out var targetPath);
            if (error is not null || uri is null)
            {
                dlStatus.Text = error ?? T("参数无效。", "Invalid parameters.", "參數無效。");
                Status(dlStatus.Text);
                return;
            }

            var pending = dlCts = new CancellationTokenSource();
            urlBox.IsEnabled = fileNameBox.IsEnabled = folderRow.IsEnabled = false;
            Interlocked.Increment(ref activeDownloads);
            startDlBtn.Content = T("取消下载", "Cancel download", "取消下載");
            progressBar.IsVisible = dlStatus.IsVisible = true;
            dlStatus.Text = "";
            progressBar.IsIndeterminate = true;
            progressBar.Value = 0;

            var reporter = new Progress<(long Received, long? Total, double Bps)>(p =>
            {
                if (pending != dlCts) return;
                if (p.Total.HasValue && p.Total.Value > 0)
                {
                    progressBar.IsIndeterminate = false;
                    progressBar.Value = Math.Clamp((double)p.Received / p.Total.Value * 100.0, 0, 100);
                    dlStatus.Text = $"{FormatBytes(p.Received)} / {FormatBytes(p.Total.Value)}  ({FormatBytes((long)p.Bps)}/s)";
                }
                else
                {
                    progressBar.IsIndeterminate = true;
                    dlStatus.Text = $"{FormatBytes(p.Received)}  ({FormatBytes((long)p.Bps)}/s)";
                }
            });

            try
            {
                await DownloadFileAsync(uri, targetPath, null, reporter, pending.Token);
                Status(T("文件下载完成。", "Download complete.", "檔案下載完成。"));
            }
            catch (OperationCanceledException)
            {
                Status(T("下载已取消。", "Download canceled.", "下載已取消。"));
            }
            catch (Exception ex)
            {
                Status(T("下载失败：", "Download failed. ", "下載失敗：") + ex.Message);
            }
            finally
            {
                Interlocked.Decrement(ref activeDownloads);
                startDlBtn.Content = T("开始下载", "Start download", "開始下載");
                progressBar.IsVisible = dlStatus.IsVisible = false;
                pending.Dispose();
                dlCts = null;
                urlBox.IsEnabled = fileNameBox.IsEnabled = folderRow.IsEnabled = true;
                Validate();
            }
        }

        void Field(string label, Control input)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(_context.Language == "en-US" ? "103,*" : "77,*") };
            grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(input, 1);
            grid.Children.Add(input);
            body.Children.Add(grid);
        }
        body.Children.Add(new TextBlock
        {
            Text = T("使用 JimmCL 下载任意文件。请注意，部分网站（例如百度网盘）可能会报错 (403) 已禁止，无法正常下载。",
                "Download a file using JimmCL. Some websites may reject the request with (403) Forbidden.",
                "使用 JimmCL 下載任意檔案。請注意，部分網站（例如百度網盤）可能會報錯 (403) 已禁止，無法正常下載。"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2)
        });
        Field(T("下载地址", "Download URL", "下載位址"), urlBox);
        Field(T("保存到", "Save to", "儲存至"), folderRow);
        Field(T("文件名", "File name", "檔名"), fileNameBox);
        body.Children.Add(dlButtons);
        body.Children.Add(progressBar);
        body.Children.Add(dlStatus);
        return card;
    }

    private static string NormalizeHexHash(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;
        return input.Trim().Replace(" ", string.Empty).Replace("-", string.Empty).ToLowerInvariant();
    }

    private static bool IsReservedFileName(string name)
    {
        var stem = name.Split('.')[0].TrimEnd(' ');
        return ReservedDeviceNames.Contains(stem);
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }
        return idx == 0
            ? $"{bytes} B"
            : $"{value.ToString("F2", CultureInfo.InvariantCulture)} {units[idx]}";
    }

    private static string FormatSignedBytes(long delta)
    {
        if (delta == 0)
            return "0 B";
        var prefix = delta > 0 ? "+" : "-";
        return prefix + FormatBytes(Math.Abs(delta));
    }
}
