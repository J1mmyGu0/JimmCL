#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace JimmCL.Desktop.Utility;

// Cross-platform Avalonia 12.2.1 port of the original PCL-JimmCL ToolboxServices.
// Original author: 龙腾猫跃. Derivative maintenance: 叶满径 (JimmCL).
public sealed class UtilityPages
{
    private const long MaxHintFileBytes = 1024 * 1024;
    private const long MaxLogReadBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(500);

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

    private static readonly FontFamily MonoFont =
        new("Consolas, Cascadia Mono, Menlo, Monaco, DejaVu Sans Mono, monospace");

    private static readonly SolidColorBrush AccentBrush = Brush("#2E6FD1");
    private static readonly SolidColorBrush AccentSoftBrush = Brush("#EAF2FE");
    private static readonly SolidColorBrush AccentBorderBrush = Brush("#B8D2FA");
    private static readonly SolidColorBrush SurfaceBrush = Brush("#FFFFFF");
    private static readonly SolidColorBrush SubtleSurfaceBrush = Brush("#F4F7FC");
    private static readonly SolidColorBrush CardBorderBrush = Brush("#DCE5F2");
    private static readonly SolidColorBrush TextPrimaryBrush = Brush("#1B263B");
    private static readonly SolidColorBrush TextSecondaryBrush = Brush("#52627A");
    private static readonly SolidColorBrush SuccessTextBrush = Brush("#1E7E4E");
    private static readonly SolidColorBrush SuccessBgBrush = Brush("#EAF7F0");
    private static readonly SolidColorBrush WarningTextBrush = Brush("#9A5B00");
    private static readonly SolidColorBrush WarningBgBrush = Brush("#FFF6E6");
    private static readonly SolidColorBrush DangerTextBrush = Brush("#B42318");
    private static readonly SolidColorBrush DangerBgBrush = Brush("#FEF0EE");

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

    public sealed class CrashFinding
    {
        public string Severity { get; init; } = "info";
        public string Title { get; init; } = string.Empty;
        public string Evidence { get; init; } = string.Empty;
        public string Advice { get; init; } = string.Empty;
    }

    public sealed class CrashReportAnalysis
    {
        public string SourceLabel { get; init; } = string.Empty;
        public string ReportKind { get; init; } = string.Empty;
        public string? Timestamp { get; init; }
        public string? Description { get; init; }
        public string? MinecraftVersion { get; init; }
        public string? ModLoader { get; set; }
        public string? JavaInfo { get; init; }
        public string? OperatingSystemInfo { get; init; }
        public string? MemoryInfo { get; init; }
        public string? ExceptionHeader { get; set; }
        public string? ProblematicFrame { get; init; }
        public List<string> SuspectedMods { get; } = [];
        public List<CrashFinding> Findings { get; } = [];
        public string RedactedReport { get; set; } = string.Empty;
    }

    private string T(string zh, string en, string tw) => _context.T(zh, en, tw);

    private void Status(string message) => _context.Status(message);

    public static string[] GetCaveMessages()
    {
        return CaveResourceMessages.Length == 0
            ? []
            : (string[])CaveResourceMessages.Clone();
    }

    public string[] GetLocalizedCaveMessages()
    {
        if (CaveResourceMessages.Length > 0)
            return (string[])CaveResourceMessages.Clone();

        return
        [
            T("记得在安装大型整合包前备份 saves 文件夹。", "Back up your saves folder before installing a large modpack.", "記得在安裝大型整合包前備份 saves 資料夾。"),
            T("Minecraft 1.20.5 及更高版本通常需要 Java 21。", "Minecraft 1.20.5 and newer typically require Java 21.", "Minecraft 1.20.5 及更高版本通常需要 Java 21。"),
            T("崩溃日志中的最底部并不总是原因，请优先看第一个 Caused by。", "The bottom of a crash log is not always the root cause; check the first Caused by line.", "崩潰日誌最底部不一定是原因，請優先查看第一個 Caused by。"),
            T("分配过多内存反而可能加重 GC 卡顿，客户端一般建议 4 到 8 GB。", "Allocating too much memory can worsen GC pauses; 4 to 8 GB is usually plenty for a client.", "分配過多記憶體反而可能加重 GC 卡頓，用戶端一般建議 4 到 8 GB。"),
            T("排查模组冲突时，二分法禁用模组通常比逐个排查快得多。", "When isolating mod conflicts, binary searching by halves is far faster than testing one by one.", "排查模組衝突時，二分法停用模組通常比逐個排查快得多。"),
            T("出现 PKIX 证书错误时，优先检查系统时间与 Java 证书库是否过旧。", "For PKIX certificate errors, check your system clock and whether your Java truststore is outdated.", "出現 PKIX 憑證錯誤時，請先檢查系統時間與 Java 憑證庫是否過舊。"),
            T("使用 SHA-256 校验手动下载的模组或核心文件可以避免损坏。", "Verify manually downloaded mods or runtime files with SHA-256 to catch corruption.", "使用 SHA-256 校驗手動下載的模組或核心檔案可避免損壞。"),
            T("当画面异常但声音正常时，优先排查显卡驱动与光影模组兼容性。", "If visuals break while audio keeps playing, check GPU drivers and shader compatibility first.", "當畫面異常但聲音正常時，請優先排查顯示卡驅動與光影模組相容性。")
        ];
    }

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

        var stem = Path.GetFileNameWithoutExtension(raw);
        if (ReservedDeviceNames.Contains(stem))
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

        var stem = Path.GetFileNameWithoutExtension(trimmedName);
        if (ReservedDeviceNames.Contains(stem))
            return T("文件名使用了系统保留名称。", "File name uses a reserved device name.", "檔案名稱使用了系統保留名稱。");

        if (string.IsNullOrWhiteSpace(folder))
            return T("请选择保存文件夹。", "Please choose a destination folder.", "請選擇儲存資料夾。");

        string fullFolder;
        try
        {
            fullFolder = Path.GetFullPath(folder.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return T("保存文件夹路径无效。", "Destination folder path is invalid.", "儲存資料夾路徑無效。");
        }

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

    private (long Bytes, int Count, string? Folder) ExecuteCleanupToQuarantine(IEnumerable<CleanupFile> plan)
    {
        var batch = Path.Combine(QuarantineRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture));
        var gameRoot = _context.Root;
        var count = 0;
        var bytes = ExecuteCleanup(plan, source =>
        {
            var root = IsSafeChild(gameRoot, source) ? gameRoot : _context.Data;
            if (!IsSafeChild(root, source)) throw new IOException(source);
            var category = root == gameRoot ? "game" : "launcher";
            var target = Path.Combine(batch, category, Path.GetRelativePath(root, source));
            if (!IsSafeChild(_context.Data, target)) throw new IOException(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target, overwrite: false);
            count++;
        });
        return (bytes, count, count == 0 ? null : batch);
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

    private static (long BeforeManagedBytes, long AfterManagedBytes, long BeforeWorkingSet, long AfterWorkingSet) OptimizeManagedMemory()
    {
        using var process = Process.GetCurrentProcess();
        long beforeManaged = GC.GetTotalMemory(false);
        long beforeWorkingSet = process.WorkingSet64;
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        process.Refresh();
        return (beforeManaged, GC.GetTotalMemory(false), beforeWorkingSet, process.WorkingSet64);
    }

    private static MyCard ToolboxCard(string title, Control content, Thickness inset, Control? menu = null)
    {
        var header = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 13.5,
            Margin = new Thickness(15, 10, 15, 0), VerticalAlignment = VerticalAlignment.Top };
        content.Margin = inset;
        var layout = new Grid { Children = { header, content } };
        if (menu != null)
        {
            menu.HorizontalAlignment = HorizontalAlignment.Right;
            menu.VerticalAlignment = VerticalAlignment.Top;
            menu.Margin = new Thickness(0, 7, 13, 0);
            layout.Children.Add(menu);
        }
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
        surprise.Foreground = Brush("#C83336");
        ToolTip.SetTip(surprise, T("原版风格的界面彩蛋，几秒后自动恢复；再次点击可立即恢复。",
            "Click again to restore the interface, or wait four seconds.", "原版風格的介面彩蛋，幾秒後自動恢復。再次點擊可立即恢復。"));
        ToolTip.SetTip(memory, T("回收启动器中暂时不再使用的内存。", "Reclaim unused launcher memory.", "回收啟動器中暫時不再使用的記憶體。"));
        ToolTip.SetTip(cleanup, T("预览后将游戏日志、崩溃报告和临时下载缓存移入隔离区。",
            "Preview and archive game logs, crash reports and temporary downloads.", "預覽後將遊戲日誌、當機報告和暫存下載移至隔離區。"));
        var actions = new WrapPanel { ItemSpacing = 15, LineSpacing = 12, Children = { fortune, memory, cleanup, surprise } };
        var more = new Button { Content = "•••", Width = 30, Height = 23, Classes = { "flat" } };
        ToolTip.SetTip(more, T("更多工具", "More tools", "更多工具"));
        var toolbox = ToolboxCard(T("百宝箱", "Toolbox", "百寶箱"), actions, new Thickness(25, 42, 21, 22), more);
        var cave = new TextBlock
        {
            Text = T("点击这里查看原版 PCL 作者与网友们的回声洞留言。", "Click here for messages from the original PCL author and community.",
                "點擊這裡查看原版 PCL 作者與網友們的回聲洞留言。"),
            TextWrapping = TextWrapping.Wrap, FontSize = 13.5
        };
        var caveCard = ToolboxCard(T("回声洞", "Echo cave", "回聲洞"), cave, new Thickness(25, 39, 25, 16));
        caveCard.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        caveCard.Focusable = true;
        var page = ToolPage(toolbox, caveCard, BuildDownloadAndHashSection());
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
        var copyCave = new MenuItem { Header = T("复制", "Copy", "複製") };
        copyCave.Click += async (_, _) => await CopyTextAsync(caveCard, cave.Text ?? "");
        caveCard.ContextMenu = new ContextMenu { Items = { copyCave } };

        fortune.Click += async (_, _) =>
        {
            var today = DateTime.Today;
            var score = Fortune(today, _context.Settings.OfflineName);
            var message = score == 100 ? T("满分！", "Perfect score!", "滿分！")
                : score >= 80 ? T("今天运气不错！", "It's your lucky day!", "今天運氣不錯！")
                : score >= 40 ? T("平常心就好。", "Take it easy.", "平常心就好。")
                : T("只是个娱乐小游戏，明天再试试！", "Just for fun. Try again tomorrow!", "只是個娛樂小遊戲，明天再試試！");
            if (TopLevel.GetTopLevel(page) is not Window owner) return;
            var acknowledge = ToolButton(T("我知道了", "OK", "我知道了"));
            acknowledge.IsDefault = acknowledge.IsCancel = true;
            acknowledge.HorizontalAlignment = HorizontalAlignment.Right;
            acknowledge.Classes.Add("primary");
            var dialog = new Window
            {
                Title = $"{fortune.Content} · {today:yyyy-MM-dd}", Width = 370, SizeToContent = SizeToContent.Height,
                CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(22), Spacing = 20,
                    Children = { new TextBlock { Text = T("你今天的人品值是：", "Your score today is ", "你今天的人品值是：") +
                        $"{score} / 100\n{message}", TextWrapping = TextWrapping.Wrap, LineHeight = 23 }, acknowledge } }
            };
            acknowledge.Click += (_, _) => dialog.Close();
            await dialog.ShowDialog(owner);
        };
        cleanup.Click += (_, _) => _context.ShowDetail(cleanup.Content!.ToString()!, ToolPage(BuildCleanupSection()));
        memory.Click += async (_, _) =>
        {
            memory.IsEnabled = false;
            try
            {
                Status(T("正在进行内存优化……", "Optimizing memory…", "正在進行記憶體最佳化……"));
                var result = await Task.Run(OptimizeManagedMemory);
                var delta = FormatSignedBytes(result.AfterManagedBytes - result.BeforeManagedBytes);
                Status(T($"内存优化完成，启动器托管内存变化 {delta}", $"Done. Managed memory change {delta}", $"記憶體最佳化完成，啟動器受控記憶體變化 {delta}"));
            }
            catch (Exception ex) { Status(ex.Message); }
            finally { memory.IsEnabled = true; }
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

        // The extra cross-platform tools stay accessible without replacing the original three cards.
        var choices = new MenuFlyout();
        void Extra(string title, Func<Control> make)
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) =>
            {
                try { _context.ShowDetail(title, ToolPage(make())); }
                catch (Exception ex) { Status(ex.Message); }
            };
            choices.Items.Add(item);
        }
        Extra(T("环境与 Java", "Environment and Java", "環境與 Java"), BuildEnvironmentSection);
        Extra(T("崩溃诊断", "Crash diagnosis", "當機診斷"), BuildCrashDiagnosisSection);
        Extra(T("启动器内存", "Launcher memory", "啟動器記憶體"), BuildMemorySection);
        Extra(T("彩蛋与自定义提示", "Extras and custom hints", "彩蛋與自訂提示"), () =>
        {
            var holder = new ContentControl();
            holder.Content = BuildExtrasSection(holder);
            return holder;
        });
        Extra(T("读取服务器 MOTD", "Read server MOTD", "讀取伺服器 MOTD"), BuildMotd);
        more.Flyout = choices;
        return page;
    }

    private Control BuildMotd()
    {
        var endpoint = new TextBox { Text = "127.0.0.1:25565" };
        var display = new TextBlock { Foreground = Brushes.White, FontSize = 15, TextWrapping = TextWrapping.Wrap };
        if (!string.IsNullOrWhiteSpace(_context.MotdFont)) display.FontFamily = new FontFamily(_context.MotdFont);
        var query = ToolButton(T("读取 MOTD", "Read MOTD", "讀取 MOTD"));
        query.Click += async (_, _) =>
        {
            query.IsEnabled = false;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                Multiplayer.Motd.Render(display, await Multiplayer.Motd.QueryAsync(endpoint.Text ?? "", timeout.Token));
            }
            catch (Exception ex) { Status(ex.Message); }
            finally { query.IsEnabled = true; }
        };
        return ToolboxCard("Minecraft Java · MOTD", new StackPanel { Spacing = 12,
            Children = { endpoint, query, Multiplayer.Motd.Frame(display) } }, new Thickness(25, 40, 25, 22));
    }

    private string ResolveInstanceDirectory() => _context.Instance;

    private Control BuildEnvironmentSection()
    {
        var (card, body) = CreateSectionCard(
            T("环境与 Java 快速检查", "Environment & Java Quick Check", "環境與 Java 快速檢查"),
            T("查看当前工作区路径、磁盘空间、系统信息并探测 Java 可执行文件。", "Inspect workspace paths, disk space, system metadata, and probe the configured Java binary.", "檢視目前工作區路徑、磁碟空間、系統資訊並探測 Java 執行檔。"));

        var infoBox = CreateReadOnlyMonoBox(minHeight: 110, maxHeight: 240);
        infoBox.Text = BuildEnvironmentSummary();

        var javaOutput = CreateReadOnlyMonoBox(minHeight: 68, maxHeight: 180);
        javaOutput.Text = T("点击“探测 Java”以运行 -version 检查。", "Click \"Probe Java\" to run a -version check.", "點擊「探測 Java」以執行 -version 檢查。");

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        var refreshBtn = CreateButton(T("刷新信息", "Refresh Info", "重新整理資訊"));
        var probeBtn = CreateButton(T("探测 Java", "Probe Java", "探測 Java"), primary: true);
        var copyBtn = CreateButton(T("复制摘要", "Copy Summary", "複製摘要"));

        refreshBtn.Click += (_, _) =>
        {
            infoBox.Text = BuildEnvironmentSummary();
            Status(T("环境信息已刷新。", "Environment info refreshed.", "環境資訊已重新整理。"));
        };

        probeBtn.Click += async (_, _) =>
        {
            probeBtn.IsEnabled = false;
            try
            {
                javaOutput.Text = await ProbeJavaAsync(_context.JavaPath);
                Status(T("Java 探测完成。", "Java probe complete.", "Java 探測完成。"));
            }
            finally
            {
                probeBtn.IsEnabled = true;
            }
        };

        copyBtn.Click += async (_, _) =>
        {
            await CopyTextAsync(card, infoBox.Text + Environment.NewLine + Environment.NewLine + javaOutput.Text);
        };

        actions.Children.Add(refreshBtn);
        actions.Children.Add(probeBtn);
        actions.Children.Add(copyBtn);

        body.Children.Add(actions);
        body.Children.Add(infoBox);
        body.Children.Add(CreateFieldLabel(T("Java 输出", "Java Output", "Java 輸出")));
        body.Children.Add(javaOutput);
        return card;
    }

    private string BuildEnvironmentSummary()
    {
        var sb = new StringBuilder();
        var instanceDir = ResolveInstanceDirectory();

        void AppendPath(string label, string? path)
        {
            var status = string.IsNullOrWhiteSpace(path)
                ? T("未设置", "not set", "未設定")
                : Directory.Exists(path) || File.Exists(path)
                    ? T("存在", "exists", "存在")
                    : T("不存在", "missing", "不存在");
            sb.AppendLine($"{label}: {(string.IsNullOrWhiteSpace(path) ? "-" : path)} [{status}]");
        }

        AppendPath("Root", _context.Root);
        AppendPath("Instance", string.IsNullOrWhiteSpace(instanceDir) ? _context.Instance : instanceDir);
        sb.AppendLine($"Version: {(string.IsNullOrWhiteSpace(_context.Version) ? "-" : _context.Version)}");
        AppendPath("Data", _context.Data);
        AppendPath("JavaPath", _context.JavaPath);
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription} | CPUs: {Environment.ProcessorCount}");
        sb.AppendLine($"Privileged: {(IsAdministrator() ? "yes" : "no")}");

        foreach (var path in new[] { _context.Root, _context.Data }.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(PathComparison == StringComparison.Ordinal ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var full = Path.GetFullPath(path);
                var driveRoot = Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(driveRoot))
                {
                    var drive = new DriveInfo(driveRoot);
                    if (drive.IsReady)
                        sb.AppendLine($"Disk ({drive.Name}): {FormatBytes(drive.AvailableFreeSpace)} free / {FormatBytes(drive.TotalSize)} total");
                }
            }
            catch
            {
            }
        }

        return sb.ToString().TrimEnd();
    }

    private async Task<string> ProbeJavaAsync(string? javaPath)
    {
        if (string.IsNullOrWhiteSpace(javaPath))
            return T("未配置 JavaPath。", "JavaPath is not configured.", "未設定 JavaPath。");

        if (!File.Exists(javaPath))
            return T("Java 可执行文件不存在：", "Java executable not found: ", "Java 執行檔不存在：") + javaPath;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-version");

            using var process = Process.Start(psi);
            if (process is null)
                return T("无法启动 Java 进程。", "Failed to start Java process.", "無法啟動 Java 處理程序。");

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
            try { await process.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                throw;
            }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            var combined = (stdout + Environment.NewLine + stderr).Trim();
            return $"Exit code: {process.ExitCode}{Environment.NewLine}{(string.IsNullOrEmpty(combined) ? "(empty output)" : combined)}";
        }
        catch (OperationCanceledException)
        {
            return T("Java 版本检查超时（8 秒）。", "Java version check timed out (8s).", "Java 版本檢查逾時（8 秒）。");
        }
        catch (Exception ex)
        {
            return T("探测失败：", "Probe failed: ", "探測失敗：") + ex.Message;
        }
    }

    private Control BuildCrashDiagnosisSection()
    {
        var (card, body) = CreateSectionCard(
            T("本地崩溃日志解析与诊断", "Local Crash Log Parser & Diagnostics", "本機崩潰日誌解析與診斷"),
            T("自动扫描实例的 crash-reports、logs 与 hs_err_pid*.log，也支持选择 .log/.txt/.gz 或直接粘贴文本；复制报告时自动脱敏常见令牌与主目录路径。",
              "Scans instance crash-reports, logs, and hs_err_pid*.log files, supports .log/.txt/.gz selection or pasted text, and redacts common tokens and home paths when copying reports.",
              "自動掃描執行個體的 crash-reports、logs 與 hs_err_pid*.log，亦支援選擇 .log/.txt/.gz 或直接貼上文字；複製報告時自動遮罩常見權杖與家目錄路徑。"));

        var logPaths = new List<string>();
        var picker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 280
        };

        var controlsRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var scanBtn = CreateButton(T("扫描日志", "Scan Logs", "掃描日誌"));
        var analyzeSelectedBtn = CreateButton(T("分析选中", "Analyze Selected", "分析選取項"), primary: true);
        var chooseBtn = CreateButton(T("选择日志文件", "Choose Log File", "選擇日誌檔案"));
        var analyzePastedBtn = CreateButton(T("分析粘贴文本", "Analyze Pasted Text", "分析貼上文字"));
        var copyReportBtn = CreateButton(T("复制脱敏报告", "Copy Redacted Report", "複製遮罩報告"));
        var clearBtn = CreateButton(T("清空", "Clear", "清空"));

        controlsRow.Children.Add(scanBtn);
        controlsRow.Children.Add(analyzeSelectedBtn);
        controlsRow.Children.Add(chooseBtn);
        controlsRow.Children.Add(analyzePastedBtn);
        controlsRow.Children.Add(copyReportBtn);
        controlsRow.Children.Add(clearBtn);

        var inputBox = new TextBox
        {
            MaxLength = (int)MaxLogReadBytes,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 110,
            MaxHeight = 220,
            FontFamily = MonoFont,
            FontSize = 12
        };

        var summaryPanel = new StackPanel { Spacing = 8 };
        var reportBox = CreateReadOnlyMonoBox(minHeight: 150, maxHeight: 360);
        string latestRedacted = string.Empty;

        void RefreshLogList()
        {
            logPaths.Clear();
            picker.Items.Clear();
            var discovered = DiscoverLocalLogs();
            foreach (var path in discovered)
            {
                logPaths.Add(path);
                var label = Path.GetFileName(path);
                try
                {
                    var fi = new FileInfo(path);
                    var dirName = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
                    label = $"{dirName}/{fi.Name}  ({FormatBytes(fi.Length)}, {fi.LastWriteTime:yyyy-MM-dd HH:mm})";
                }
                catch
                {
                }
                picker.Items.Add(label);
            }
            if (picker.Items.Count > 0)
                picker.SelectedIndex = 0;
        }

        void RenderAnalysis(CrashReportAnalysis analysis)
        {
            summaryPanel.Children.Clear();
            latestRedacted = analysis.RedactedReport;
            reportBox.Text = analysis.RedactedReport;

            var metaCard = CreateCard(SubtleSurfaceBrush, CardBorderBrush);
            var metaWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            metaWrap.Children.Add(CreatePill(analysis.ReportKind, AccentSoftBrush, AccentTextBrush()));
            if (!string.IsNullOrWhiteSpace(analysis.MinecraftVersion))
                metaWrap.Children.Add(CreatePill("MC " + analysis.MinecraftVersion, SurfaceBrush, TextPrimaryBrush));
            if (!string.IsNullOrWhiteSpace(analysis.ModLoader))
                metaWrap.Children.Add(CreatePill(analysis.ModLoader, SurfaceBrush, TextPrimaryBrush));
            if (!string.IsNullOrWhiteSpace(analysis.JavaInfo))
                metaWrap.Children.Add(CreatePill("Java " + Truncate(analysis.JavaInfo, 42), SurfaceBrush, TextPrimaryBrush));
            metaCard.Child = metaWrap;
            summaryPanel.Children.Add(metaCard);

            if (analysis.SuspectedMods.Count > 0)
            {
                var susCard = CreateCard(WarningBgBrush, Brush("#F0D399"));
                susCard.Child = new TextBlock
                {
                    Text = T("疑似相关模组：", "Suspected mods: ", "疑似相關模組：") + string.Join(", ", analysis.SuspectedMods),
                    Foreground = WarningTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                    FontWeight = FontWeight.SemiBold
                };
                summaryPanel.Children.Add(susCard);
            }

            if (analysis.Findings.Count == 0)
            {
                var okCard = CreateCard(SuccessBgBrush, Brush("#B7E1C8"));
                okCard.Child = new TextBlock
                {
                    Text = T("未识别出已知崩溃原因，请查看下方摘要。", "No known cause matched. Review the summary below.", "未辨識出已知當機原因，請查看下方摘要。"),
                    Foreground = SuccessTextBrush,
                    TextWrapping = TextWrapping.Wrap
                };
                summaryPanel.Children.Add(okCard);
            }
            else
            {
                foreach (var finding in analysis.Findings)
                {
                    var (bg, fg, border) = finding.Severity switch
                    {
                        "error" => (DangerBgBrush, DangerTextBrush, Brush("#F3C3BE")),
                        "warning" => (WarningBgBrush, WarningTextBrush, Brush("#F0D399")),
                        _ => (AccentSoftBrush, AccentTextBrush(), AccentBorderBrush)
                    };

                    var fc = CreateCard(bg, border);
                    var fs = new StackPanel { Spacing = 4 };
                    fs.Children.Add(new TextBlock
                    {
                        Text = finding.Title,
                        Foreground = fg,
                        FontWeight = FontWeight.Bold,
                        TextWrapping = TextWrapping.Wrap
                    });
                    if (!string.IsNullOrWhiteSpace(finding.Evidence))
                    {
                        fs.Children.Add(new SelectableTextBlock
                        {
                            Text = finding.Evidence,
                            Foreground = TextPrimaryBrush,
                            FontFamily = MonoFont,
                            FontSize = 12,
                            TextWrapping = TextWrapping.Wrap
                        });
                    }
                    fs.Children.Add(new TextBlock
                    {
                        Text = T("建议：", "Advice: ", "建議：") + finding.Advice,
                        Foreground = TextPrimaryBrush,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12.5
                    });
                    fc.Child = fs;
                    summaryPanel.Children.Add(fc);
                }
            }
        }

        scanBtn.Click += (_, _) =>
        {
            RefreshLogList();
            Status(T($"已扫描到 {logPaths.Count} 个本地日志文件。", $"Found {logPaths.Count} local log file(s).", $"已掃描到 {logPaths.Count} 個本機日誌檔案。"));
        };

        analyzeSelectedBtn.Click += async (_, _) =>
        {
            if (picker.SelectedIndex < 0 || picker.SelectedIndex >= logPaths.Count)
            {
                Status(T("请先扫描或选择一个日志文件。", "Scan or choose a log file first.", "請先掃描或選擇一個日誌檔案。"));
                return;
            }
            var path = logPaths[picker.SelectedIndex];
            analyzeSelectedBtn.IsEnabled = false;
            try
            {
                var (text, truncated) = await Task.Run(() => ReadLogFileSafely(path));
                var analysis = await Task.Run(() => AnalyzeCrashText(text, path, truncated));
                RenderAnalysis(analysis);
                Status(T("日志分析完成：", "Log analyzed: ", "日誌分析完成：") + Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                reportBox.Text = T("读取日志失败：", "Failed to read log: ", "讀取日誌失敗：") + ex.Message;
                Status(T("读取日志失败。", "Failed to read log.", "讀取日誌失敗。"));
            }
            finally
            {
                analyzeSelectedBtn.IsEnabled = true;
            }
        };

        chooseBtn.Click += async (_, _) =>
        {
            var file = await _context.ChooseFileAsync();
            if (string.IsNullOrWhiteSpace(file))
                return;

            try
            {
                var (text, truncated) = await Task.Run(() => ReadLogFileSafely(file));
                var analysis = await Task.Run(() => AnalyzeCrashText(text, file, truncated));
                RenderAnalysis(analysis);
                Status(T("已分析所选日志：", "Analyzed selected log: ", "已分析所選日誌：") + Path.GetFileName(file));
            }
            catch (Exception ex)
            {
                reportBox.Text = T("读取日志失败：", "Failed to read log: ", "讀取日誌失敗：") + ex.Message;
            }
        };

        analyzePastedBtn.Click += async (_, _) =>
        {
            var raw = inputBox.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
            {
                Status(T("请先粘贴崩溃日志文本。", "Paste crash log text first.", "請先貼上崩潰日誌文字。"));
                return;
            }
            var analysis = await Task.Run(() => AnalyzeCrashText(raw, T("粘贴的文本", "Pasted text", "貼上的文字"), truncated: false));
            RenderAnalysis(analysis);
            Status(T("粘贴文本分析完成。", "Pasted text analyzed.", "貼上文字分析完成。"));
        };

        copyReportBtn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(latestRedacted))
            {
                Status(T("当前没有可复制的分析报告。", "No analysis report to copy yet.", "目前沒有可複製的分析報告。"));
                return;
            }
            await CopyTextAsync(card, latestRedacted);
        };

        clearBtn.Click += (_, _) =>
        {
            inputBox.Text = string.Empty;
            reportBox.Text = string.Empty;
            latestRedacted = string.Empty;
            summaryPanel.Children.Clear();
            Status(T("已清空日志诊断面板。", "Crash log view cleared.", "已清空日誌診斷面板。"));
        };

        body.Children.Add(CreateFieldLabel(T("自动发现的本地日志", "Discovered Local Logs", "自動發現的本機日誌")));
        body.Children.Add(picker);
        body.Children.Add(controlsRow);
        body.Children.Add(CreateFieldLabel(T("或直接粘贴崩溃日志片段", "Or Paste a Crash Log Excerpt", "或直接貼上崩潰日誌片段")));
        body.Children.Add(inputBox);
        body.Children.Add(summaryPanel);
        body.Children.Add(CreateFieldLabel(T("脱敏诊断报告", "Redacted Diagnostic Report", "遮罩診斷報告")));
        body.Children.Add(reportBox);
        return card;
    }

    private List<string> DiscoverLocalLogs()
    {
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var found = new HashSet<string>(comparer);
        var roots = new[] { ResolveInstanceDirectory(), _context.Root }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(comparer);

        foreach (var root in roots)
        {
            string fullRoot;
            try
            {
                fullRoot = Path.GetFullPath(root);
            }
            catch
            {
                continue;
            }
            if (!Directory.Exists(fullRoot))
                continue;

            var candidateDirs = new List<string> { fullRoot };
            var versions = Path.Combine(fullRoot, "versions");
            if (IsSafeChild(fullRoot, versions) && Directory.Exists(versions))
            {
                try
                {
                    candidateDirs.AddRange(Directory.EnumerateDirectories(versions).Where(d => IsSafeChild(fullRoot, d)).Take(40));
                }
                catch
                {
                }
            }

            foreach (var dir in candidateDirs)
            {
                foreach (var sub in new[] { "crash-reports", "logs" })
                {
                    var subPath = Path.Combine(dir, sub);
                    if (!Directory.Exists(subPath) || !IsSafeChild(fullRoot, subPath))
                        continue;
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(subPath))
                        {
                            var ext = Path.GetExtension(file);
                            if (ext.Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
                                ext.Equals(".log", StringComparison.OrdinalIgnoreCase) ||
                                ext.Equals(".gz", StringComparison.OrdinalIgnoreCase))
                            {
                                if (IsSafeChild(fullRoot, file)) found.Add(file);
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                try
                {
                    foreach (var file in Directory.EnumerateFiles(dir))
                    {
                        var name = Path.GetFileName(file);
                        if (name.StartsWith("hs_err_pid", StringComparison.OrdinalIgnoreCase) &&
                            name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                        {
                            if (IsSafeChild(fullRoot, file)) found.Add(file);
                        }
                    }
                }
                catch
                {
                }
            }
        }

        return found
            .Select(path =>
            {
                DateTime mtime = DateTime.MinValue;
                try { mtime = File.GetLastWriteTimeUtc(path); } catch { }
                return (path, mtime);
            })
            .OrderByDescending(x => x.mtime)
            .Take(80)
            .Select(x => x.path)
            .ToList();
    }

    private static (string Text, bool Truncated) ReadLogFileSafely(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Stream source = fs;
        GZipStream? gzip = null;
        try
        {
            if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                gzip = new GZipStream(fs, CompressionMode.Decompress, leaveOpen: true);
                source = gzip;
            }

            using var ms = new MemoryStream();
            var buffer = new byte[65536];
            long total = 0;
            bool truncated = false;
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                var remaining = MaxLogReadBytes - total;
                if (remaining <= 0)
                {
                    truncated = true;
                    break;
                }
                var toCopy = (int)Math.Min(read, remaining);
                ms.Write(buffer, 0, toCopy);
                total += toCopy;
                if (toCopy < read)
                {
                    truncated = true;
                    break;
                }
            }
            return (Encoding.UTF8.GetString(ms.ToArray()), truncated);
        }
        finally
        {
            gzip?.Dispose();
        }
    }

    private CrashReportAnalysis AnalyzeCrashText(string text, string sourceLabel, bool truncated)
    {
        var analysis = new CrashReportAnalysis
        {
            SourceLabel = sourceLabel,
            ReportKind = DetectReportKind(text),
            Timestamp = MatchGroup(text, @"(?m)^Time:\s*(.+)$"),
            Description = MatchGroup(text, @"(?m)^Description:\s*(.+)$"),
            MinecraftVersion = MatchGroup(text, @"(?m)^\s*Minecraft Version:\s*(.+)$")
                               ?? MatchGroup(text, @"Loading Minecraft\s+([^\s]+)"),
            JavaInfo = MatchGroup(text, @"(?m)^\s*Java Version:\s*(.+)$")
                       ?? MatchGroup(text, @"(?m)^#\s*JRE version:\s*(.+)$")
                       ?? MatchGroup(text, @"Java\s+version\s+([^\r\n]+)"),
            OperatingSystemInfo = MatchGroup(text, @"(?m)^\s*Operating System:\s*(.+)$"),
            MemoryInfo = MatchGroup(text, @"(?m)^\s*Memory:\s*(.+)$"),
            ProblematicFrame = MatchGroup(text, @"(?m)^#\s*Problematic frame:\s*(.+)$")
        };

        analysis.ModLoader = DetectModLoader(text);
        analysis.ExceptionHeader = ExtractExceptionHeader(text);

        var suspectedLine = MatchGroup(text, @"(?m)^\s*Suspected Mods?:\s*(.+)$");
        if (!string.IsNullOrWhiteSpace(suspectedLine))
        {
            foreach (var part in suspectedLine.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (!string.Equals(part, "None", StringComparison.OrdinalIgnoreCase) && !string.Equals(part, "Unknown", StringComparison.OrdinalIgnoreCase))
                    analysis.SuspectedMods.Add(part);
        }

        RunDiagnosticRules(text, analysis);

        var sb = new StringBuilder();
        sb.AppendLine($"=== JimmCL Crash Report Summary ===");
        sb.AppendLine($"Source: {RedactSensitiveData(sourceLabel)}");
        sb.AppendLine($"Kind: {analysis.ReportKind}");
        if (!string.IsNullOrWhiteSpace(analysis.Timestamp)) sb.AppendLine($"Time: {analysis.Timestamp}");
        if (!string.IsNullOrWhiteSpace(analysis.Description)) sb.AppendLine($"Description: {analysis.Description}");
        if (!string.IsNullOrWhiteSpace(analysis.MinecraftVersion)) sb.AppendLine($"Minecraft: {analysis.MinecraftVersion}");
        if (!string.IsNullOrWhiteSpace(analysis.ModLoader)) sb.AppendLine($"Loader: {analysis.ModLoader}");
        if (!string.IsNullOrWhiteSpace(analysis.JavaInfo)) sb.AppendLine($"Java: {analysis.JavaInfo}");
        if (!string.IsNullOrWhiteSpace(analysis.OperatingSystemInfo)) sb.AppendLine($"OS: {analysis.OperatingSystemInfo}");
        if (!string.IsNullOrWhiteSpace(analysis.MemoryInfo)) sb.AppendLine($"Memory: {analysis.MemoryInfo}");
        if (!string.IsNullOrWhiteSpace(analysis.ExceptionHeader)) sb.AppendLine($"Exception: {RedactSensitiveData(analysis.ExceptionHeader)}");
        if (!string.IsNullOrWhiteSpace(analysis.ProblematicFrame)) sb.AppendLine($"Problematic Frame: {analysis.ProblematicFrame}");
        if (analysis.SuspectedMods.Count > 0) sb.AppendLine($"Suspected Mods: {string.Join(", ", analysis.SuspectedMods)}");
        if (truncated) sb.AppendLine("(Note: Input log exceeded 8 MiB and was truncated.)");

        if (analysis.Findings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("--- Findings ---");
            foreach (var f in analysis.Findings)
            {
                sb.AppendLine($"[{f.Severity.ToUpperInvariant()}] {f.Title}");
                if (!string.IsNullOrWhiteSpace(f.Evidence)) sb.AppendLine("  " + RedactSensitiveData(f.Evidence));
                sb.AppendLine("  Advice: " + f.Advice);
            }
        }

        sb.AppendLine();
        analysis.RedactedReport = RedactSensitiveData(sb.ToString());
        return analysis;
    }

    private string DetectReportKind(string text)
    {
        if (text.Contains("A fatal error has been detected by the Java Runtime Environment", StringComparison.OrdinalIgnoreCase))
            return T("JVM 原生崩溃 (hs_err)", "JVM Native Crash (hs_err)", "JVM 原生崩潰 (hs_err)");
        if (text.Contains("---- Minecraft Crash Report ----", StringComparison.OrdinalIgnoreCase))
            return T("Minecraft 崩溃报告", "Minecraft Crash Report", "Minecraft 崩潰報告");
        return T("游戏运行日志", "Game Log", "遊戲執行日誌");
    }

    private static string? DetectModLoader(string text)
    {
        if (text.Contains("NeoForge", StringComparison.OrdinalIgnoreCase) || text.Contains("net.neoforged", StringComparison.OrdinalIgnoreCase))
            return "NeoForge";
        if (text.Contains("Fabric Loader", StringComparison.OrdinalIgnoreCase) || text.Contains("net.fabricmc", StringComparison.OrdinalIgnoreCase))
            return "Fabric";
        if (text.Contains("Quilt Loader", StringComparison.OrdinalIgnoreCase) || text.Contains("org.quiltmc", StringComparison.OrdinalIgnoreCase))
            return "Quilt";
        if (text.Contains("MinecraftForge", StringComparison.OrdinalIgnoreCase) || text.Contains("fml", StringComparison.OrdinalIgnoreCase))
            return "Forge";
        return null;
    }

    private static string? ExtractExceptionHeader(string text)
    {
        var causedBy = MatchGroup(text, @"(?m)^Caused by:\s*(.+)$");
        if (!string.IsNullOrWhiteSpace(causedBy))
            return causedBy.Trim();

        var exLine = MatchGroup(text, @"(?m)^([a-zA-Z0-9_.$]*(?:Exception|Error)(?::\s*.+)?)$");
        if (!string.IsNullOrWhiteSpace(exLine))
            return exLine.Trim();

        return MatchGroup(text, @"(?m)^#\s*(SIG[A-Z]+|EXCEPTION_[A-Z_]+.*)$");
    }

    private void RunDiagnosticRules(string text, CrashReportAnalysis analysis)
    {
        // 1. OutOfMemoryError
        if (text.Contains("java.lang.OutOfMemoryError", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Out of Memory Error", StringComparison.OrdinalIgnoreCase))
        {
            var evidence = MatchGroup(text, @"(?mi)(java\.lang\.OutOfMemoryError[^\r\n]*)")
                           ?? MatchGroup(text, @"(?mi)(#\s*Out of Memory Error[^\r\n]*)");
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "error",
                Title = T("内存不足 (OutOfMemoryError)", "Out of Memory (OutOfMemoryError)", "記憶體不足 (OutOfMemoryError)"),
                Evidence = evidence ?? string.Empty,
                Advice = T(
                    "适当提高最大堆内存（例如大型整合包 6 到 8 GB），关闭占用内存过高的后台程序；若是 Metaspace 或 Direct buffer 溢出，检查渲染或光影模组。",
                    "Increase max heap slightly (e.g., 6 to 8 GB for large modpacks) and close heavy background apps. For Metaspace or direct buffer errors, inspect rendering or shader mods.",
                    "適當提高最大堆積記憶體（例如大型整合包 6 到 8 GB），關閉佔用過高的背景程式；若為 Metaspace 或 Direct buffer 溢位，請檢查算繪或光影模組。")
            });
        }

        // 2. Java version mismatch (UnsupportedClassVersionError)
        var classVer = MatchGroup(text, @"compiled by a more recent version of the Java Runtime \(class file version (\d+)");
        if (classVer is not null && int.TryParse(classVer, out var major))
        {
            var requiredJava = Math.Max(8, major - 44);
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "error",
                Title = T($"Java 版本过低（需要 Java {requiredJava}+）", $"Java Version Too Old (Requires Java {requiredJava}+)", $"Java 版本過舊（需要 Java {requiredJava}+）"),
                Evidence = $"class file version {major} -> Java {requiredJava}",
                Advice = T(
                    $"请切换至 Java {requiredJava} 或更高版本运行此实例（可在工具箱“环境与 Java”中探测当前 Java）。",
                    $"Switch this instance to Java {requiredJava} or newer. Use Environment & Java above to probe the configured binary.",
                    $"請切換至 Java {requiredJava} 或更高版本執行此執行個體（可在工具箱「環境與 Java」中探測目前 Java）。")
            });
        }

        // 3. Mod dependencies / incompatibility
        if (text.Contains("Incompatible mods found", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("ModResolutionException", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Missing or unsupported mandatory dependencies", StringComparison.OrdinalIgnoreCase))
        {
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "error",
                Title = T("模组依赖缺失或版本不兼容", "Missing or Incompatible Mod Dependencies", "模組相依性缺失或版本不相容"),
                Evidence = MatchGroup(text, @"(?mi)(Incompatible mods found.*|Missing or unsupported mandatory dependencies.*|ModResolutionException[^\r\n]*)") ?? string.Empty,
                Advice = T(
                    "查看日志中列出的模组 ID 与版本范围，补齐前置模组（如 Fabric API、Architectury 等）或替换对应 Minecraft 版本的模组。",
                    "Read the listed mod IDs and version ranges, install missing library mods (e.g., Fabric API, Architectury), or match mod builds to your Minecraft version.",
                    "檢視日誌中列出的模組 ID 與版本範圍，補齊前置模組（如 Fabric API、Architectury 等）或替換對應 Minecraft 版本的模組。")
            });
        }

        // 4. Mixin failure
        if (text.Contains("MixinApplyError", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("MixinTransformerError", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Critical injection failure", StringComparison.OrdinalIgnoreCase))
        {
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "error",
                Title = T("Mixin 注入冲突或失败", "Mixin Injection Conflict or Failure", "Mixin 注入衝突或失敗"),
                Evidence = MatchGroup(text, @"(?mi)(.*Mixin(?:Apply|Transformer)Error[^\r\n]*|Critical injection failure[^\r\n]*)") ?? string.Empty,
                Advice = T(
                    "通常是两个模组修改了同一方法或模组与当前游戏/加载器版本不匹配。优先更新或排查错误行中提到的 .mixins.json 所属模组。",
                    "Usually caused by two mods patching the same method or a version mismatch. Update or disable the mod owning the .mixins.json file mentioned in the error.",
                    "通常是兩個模組修改了同一方法或模組與目前遊戲/載入器版本不相符。優先更新或排查錯誤行中提到的 .mixins.json 所屬模組。")
            });
        }

        // 5. GPU / OpenGL / GLFW driver errors
        if (text.Contains("GLFW error", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Pixel format not accelerated", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("nvoglv", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("ig9icd", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("atio6axx", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("libGL", StringComparison.OrdinalIgnoreCase))
        {
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "error",
                Title = T("显卡驱动或 OpenGL/GLFW 异常", "Graphics Driver or OpenGL/GLFW Failure", "顯示卡驅動或 OpenGL/GLFW 異常"),
                Evidence = MatchGroup(text, @"(?mi)(GLFW error[^\r\n]*|Pixel format not accelerated[^\r\n]*|.*(?:nvoglv|ig9icd|atio6axx|libGL)[^\r\n]*)") ?? string.Empty,
                Advice = T(
                    "更新显卡驱动，确认独立显卡已为 Java 启用；Linux 上检查 Mesa/OpenGL 驱动及 DISPLAY/Wayland 会话；若装有光影或渲染模组可先禁用测试。",
                    "Update GPU drivers and ensure Java uses the discrete GPU. On Linux, check Mesa/OpenGL and your DISPLAY/Wayland session. Temporarily disable shader or rendering mods to test.",
                    "更新顯示卡驅動，確認獨立顯示卡已為 Java 啟用；Linux 上請檢查 Mesa/OpenGL 驅動與 DISPLAY/Wayland 工作階段；若裝有光影或算繪模組可先停用測試。")
            });
        }

        // 6. Native JVM crash
        if (text.Contains("SIGSEGV", StringComparison.Ordinal) ||
            text.Contains("SIGABRT", StringComparison.Ordinal) ||
            text.Contains("EXCEPTION_ACCESS_VIOLATION", StringComparison.Ordinal))
        {
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "error",
                Title = T("JVM 原生段错误 / 访问冲突", "Native JVM Crash (SIGSEGV / Access Violation)", "JVM 原生區段錯誤 / 存取衝突"),
                Evidence = analysis.ProblematicFrame ?? MatchGroup(text, @"(?m)^#\s*(SIG[A-Z]+|EXCEPTION_[A-Z_]+.*)$") ?? string.Empty,
                Advice = T(
                    "根据 Problematic frame 判断来源：显卡驱动库请更新驱动，LWJGL/JNI 库请排查对应原生模组，纯 JVM 帧可尝试更换 Java 发行版（如 Temurin/Zulu）。",
                    "Check the Problematic frame: GPU driver libraries point to driver updates, JNI/LWJGL libraries point to native mods, and pure JVM frames may benefit from a different JDK build.",
                    "根據 Problematic frame 判斷來源：顯示卡驅動程式庫請更新驅動，JNI/LWJGL 程式庫請排查對應原生模組，純 JVM 框架可嘗試更換 Java 發行版。")
            });
        }

        // 7. Ticking entity / block entity / screen
        if (text.Contains("Ticking entity", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Ticking block entity", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Ticking screen", StringComparison.OrdinalIgnoreCase))
        {
            var tickEvidence = MatchGroup(text, @"(?mi)(Entity Type:[^\r\n]*|Block location:[^\r\n]*|Ticking (?:block )?entity|Ticking screen)") ?? string.Empty;
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "warning",
                Title = T("实体/方块实体或界面 Tick 异常", "Ticking Entity, Block Entity, or Screen Error", "實體/方塊實體或介面 Tick 異常"),
                Evidence = tickEvidence,
                Advice = T(
                    "先备份存档！检查相关坐标与实体所属模组，更新该模组或使用对应修复工具移除异常实体。",
                    "Back up your world first! Inspect the reported entity/coordinates and update the owning mod or remove the offending entity safely.",
                    "請先備份存檔！檢查相關座標與實體所屬模組，更新該模組或使用對應修復工具移除異常實體。")
            });
        }

        // 8. Class / method binary mismatch
        if (text.Contains("NoClassDefFoundError", StringComparison.Ordinal) ||
            text.Contains("NoSuchMethodError", StringComparison.Ordinal) ||
            text.Contains("NoSuchFieldError", StringComparison.Ordinal))
        {
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "error",
                Title = T("类/方法签名缺失（常见于 API 版本不匹配）", "Missing Class or Method (API Version Mismatch)", "類別/方法簽章缺失（常見於 API 版本不相符）"),
                Evidence = MatchGroup(text, @"(?m)(java\.lang\.(?:NoClassDefFound|NoSuchMethod|NoSuchField)Error[^\r\n]*)") ?? string.Empty,
                Advice = T(
                    "某个模组调用了其他模组或前置库中不存在的类/方法，请核对前置库与附属模组的版本是否同步更新。",
                    "A mod called a class or method missing from a dependency or loader. Ensure the library and dependent mods are updated to compatible versions.",
                    "某個模組呼叫了其他模組或前置庫中不存在的類別/方法，請核對前置庫與附屬模組的版本是否同步更新。")
            });
        }

        // 9. Corrupt config / JSON / TOML / ZIP
        if (text.Contains("JsonSyntaxException", StringComparison.Ordinal) ||
            text.Contains("ParsingException", StringComparison.Ordinal) ||
            text.Contains("MalformedInputException", StringComparison.Ordinal) ||
            text.Contains("ZipException", StringComparison.Ordinal))
        {
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "warning",
                Title = T("配置文件或压缩包损坏", "Corrupt Config File or Archive", "設定檔或壓縮檔損壞"),
                Evidence = MatchGroup(text, @"(?m)(.*(?:JsonSyntax|Parsing|MalformedInput|Zip)Exception[^\r\n]*)") ?? string.Empty,
                Advice = T(
                    "检查日志中点名的 config 配置文件或 .jar/.zip 模组文件；配置文件可备份后删除让游戏重新生成，损坏的 jar 请重新下载。",
                    "Check the config file or .jar/.zip archive named in the stack trace. Back up and regenerate broken configs, or re-download corrupt JAR files.",
                    "檢查日誌中點名的 config 設定檔或 .jar/.zip 模組檔案；設定檔可備份後刪除讓遊戲重新產生，損壞的 jar 請重新下載。")
            });
        }

        // 10. TLS / SSL / PKIX
        if (text.Contains("SSLHandshakeException", StringComparison.Ordinal) ||
            text.Contains("PKIX path building failed", StringComparison.OrdinalIgnoreCase))
        {
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "warning",
                Title = T("TLS 证书验证失败", "TLS Certificate Validation Failed", "TLS 憑證驗證失敗"),
                Evidence = MatchGroup(text, @"(?mi)(.*(?:SSLHandshakeException|PKIX path building failed)[^\r\n]*)") ?? string.Empty,
                Advice = T(
                    "确认系统日期时间准确，检查是否处于代理/抓包环境，或将 Java 升级至较新的发行版以更新根证书。",
                    "Verify your system date and time, check for intercepting proxies, or update your Java build so its root CA truststore is current.",
                    "確認系統日期時間準確，檢查是否處於代理/攔截環境，或將 Java 升級至較新的發行版以更新根憑證。")
            });
        }

        // 11. Port already in use
        if (text.Contains("Address already in use", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("BindException", StringComparison.OrdinalIgnoreCase))
        {
            analysis.Findings.Add(new CrashFinding
            {
                Severity = "warning",
                Title = T("网络端口已被占用", "Network Port Already in Use", "網路埠已被佔用"),
                Evidence = MatchGroup(text, @"(?mi)(.*BindException[^\r\n]*)") ?? string.Empty,
                Advice = T(
                    "局域网联机或服务端端口被其他进程占用，关闭残留 Java 进程或更换监听端口后重试。",
                    "Another process is already bound to that port. Stop any leftover Java process or configure a different port.",
                    "區網連線或伺服器埠已被其他處理程序佔用，關閉殘留 Java 處理程序或更換監聽埠後重試。")
            });
        }
    }

    private static string? MatchGroup(string input, string pattern)
    {
        try
        {
            var match = Regex.Match(input, pattern, RegexOptions.CultureInvariant, RegexTimeout);
            return match.Success && match.Groups.Count > 1 ? match.Groups[1].Value.Trim() : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static string RedactSensitiveData(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var result = text;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home) && home.Length > 2)
            result = result.Replace(home, "~", OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

        try
        {
            result = Regex.Replace(result, @"(--(?:accessToken|clientId|xuid|uuid|userProperties|session|password)(?:\s+|=))\S+", "$1<redacted>", RegexOptions.IgnoreCase, RegexTimeout);
            result = Regex.Replace(result, @"(""(?:access_?token|refresh_?token|password|client_?token|authorization)""\s*:\s*"")[^""]+("")", "$1<redacted>$2", RegexOptions.IgnoreCase, RegexTimeout);
            result = Regex.Replace(result, @"(Bearer\s+)[A-Za-z0-9\-._~+/=]+", "$1<redacted>", RegexOptions.IgnoreCase, RegexTimeout);
            result = Regex.Replace(result, @"token:[A-Za-z0-9\-._~+/=]+:[A-Za-z0-9]+", "<redacted>", RegexOptions.IgnoreCase, RegexTimeout);
        }
        catch (RegexMatchTimeoutException)
        {
            return "[redacted]";
        }

        return result;
    }

    private Control BuildCleanupSection()
    {
        var (card, body) = CreateSectionCard(
            T("安全清理与隔离回收", "Safe Cleanup & Quarantine", "安全清理與隔離回收"),
            T("扫描超过一天的游戏日志、崩溃报告、调试文件和缓存。隔离区按原目录结构保存文件，可打开后手动移回。",
              "Review logs, crash reports, debug files and caches older than a day. Open the archive to move files back using their original folder structure.",
              "掃描超過一天的遊戲日誌、當機報告、偵錯檔案和快取。隔離區按原目錄結構儲存檔案，可開啟後手動移回。"));

        var currentPlan = new List<CleanupFile>();

        var preview = CreateReadOnlyMonoBox(minHeight: 130, maxHeight: 280);
        preview.Text = T("点击“扫描可清理文件”预览计划（不会删除任何文件）。", "Click \"Scan\" to preview candidates without removing anything.", "點擊「掃描可清理檔案」預覽計畫（不會刪除任何檔案）。");

        var summaryLabel = new TextBlock
        {
            Foreground = TextSecondaryBrush,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5
        };

        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        var scanBtn = CreateButton(T("扫描可清理文件", "Scan", "掃描可清理檔案"), primary: true);
        var executeBtn = CreateButton(T("移入隔离区", "Move to Quarantine", "移入隔離區"));
        executeBtn.IsEnabled = false;
        var restoreBtn = CreateButton(T("打开隔离区", "Open archive", "開啟隔離區"));

        row.Children.Add(scanBtn);
        row.Children.Add(executeBtn);
        row.Children.Add(restoreBtn);

        void RenderPlan()
        {
            if (currentPlan.Count == 0)
            {
                summaryLabel.Text = T("未发现可安全清理的文件。", "No eligible files found.", "未發現可安全清理的檔案。");
                preview.Text = string.Empty;
                executeBtn.IsEnabled = false;
                return;
            }
            long total = currentPlan.Sum(f => f.Length);
            summaryLabel.Text = T(
                $"共 {currentPlan.Count} 个文件，总计 {FormatBytes(total)}。执行时会二次校验文件未变化、未被占用且路径安全。",
                $"{currentPlan.Count} file(s), {FormatBytes(total)} total. Each file is revalidated for safety, modification time, and lock status before moving.",
                $"共 {currentPlan.Count} 個檔案，總計 {FormatBytes(total)}。執行時會二次校驗檔案未變更、未被佔用且路徑安全。");
            var lines = currentPlan.Take(120).Select(f => $"[{f.Category}] {FormatBytes(f.Length),9}  {f.Path}").ToList();
            if (currentPlan.Count > 120)
                lines.Add(T($"... 另有 {currentPlan.Count - 120} 个文件", $"... and {currentPlan.Count - 120} more file(s)", $"... 另有 {currentPlan.Count - 120} 個檔案"));
            preview.Text = string.Join(Environment.NewLine, lines);
            executeBtn.IsEnabled = true;
        }

        async Task ScanAsync()
        {
            if (!scanBtn.IsEnabled) return;
            scanBtn.IsEnabled = false;
            executeBtn.IsEnabled = false;
            preview.Text = T("正在扫描可清理文件……", "Looking for files to clean…", "正在掃描可清理檔案……");
            try
            {
                var gameFolders = new List<string>();
                if (!string.IsNullOrWhiteSpace(_context.Root)) gameFolders.Add(_context.Root);
                var instance = ResolveInstanceDirectory();
                if (!string.IsNullOrWhiteSpace(instance) && IsSafeChild(_context.Root, instance)) gameFolders.Add(instance);

                var cache = _context.Data;
                currentPlan = await Task.Run(() => BuildCleanupPlan(gameFolders, cache));
                RenderPlan();
                Status(T($"扫描完成：{currentPlan.Count} 个候选文件。", $"Scan complete: {currentPlan.Count} candidate(s).", $"掃描完成：{currentPlan.Count} 個候選檔案。"));
            }
            catch (Exception ex) { preview.Text = ex.Message; }
            finally
            {
                scanBtn.IsEnabled = true;
            }
        }
        scanBtn.Click += async (_, _) => await ScanAsync();
        _ = ScanAsync();

        executeBtn.Click += async (_, _) =>
        {
            if (currentPlan.Count == 0)
                return;
            long total = currentPlan.Sum(f => f.Length);
            bool ok = await _context.ConfirmAsync(T(
                $"确定将 {currentPlan.Count} 个文件（{FormatBytes(total)}）移入隔离区？\n隔离区位置：{QuarantineRoot}",
                $"Move {currentPlan.Count} file(s) ({FormatBytes(total)}) to quarantine?\nLocation: {QuarantineRoot}",
                $"確定將 {currentPlan.Count} 個檔案（{FormatBytes(total)}）移入隔離區？\n隔離區位置：{QuarantineRoot}"));
            if (!ok)
                return;

            executeBtn.IsEnabled = false;
            scanBtn.IsEnabled = false;
            var snapshot = currentPlan.ToList();
            try
            {
                var (reclaimed, moved, batchFolder) = await Task.Run(() => ExecuteCleanupToQuarantine(snapshot));
                currentPlan.Clear();
                summaryLabel.Text = batchFolder is null
                    ? T("没有文件被移动（可能已变化或正被占用）。", "No files were moved (they may have changed or been locked).", "沒有檔案被移動（可能已變更或正被佔用）。")
                    : T($"已将 {moved} 个文件（{FormatBytes(reclaimed)}）移入：{batchFolder}", $"Moved {moved} file(s) ({FormatBytes(reclaimed)}) to: {batchFolder}", $"已將 {moved} 個檔案（{FormatBytes(reclaimed)}）移入：{batchFolder}");
                preview.Text = string.Empty;
                Status(T($"隔离清理完成，处理 {moved} 个文件。", $"Quarantine complete: {moved} file(s) moved.", $"隔離清理完成，處理 {moved} 個檔案。"));
            }
            catch (Exception ex) { Status(ex.Message); }
            finally { scanBtn.IsEnabled = true; }
        };

        restoreBtn.Click += (_, _) =>
        {
            try
            {
                if (!Directory.Exists(QuarantineRoot) || !IsSafeChild(_context.Data, QuarantineRoot))
                    throw new IOException(T("隔离区为空。", "The archive is empty.", "隔離區為空。"));
                _context.Open(QuarantineRoot);
            }
            catch (Exception ex) { Status(ex.Message); }
        };

        body.Children.Add(row);
        body.Children.Add(summaryLabel);
        body.Children.Add(preview);
        return card;
    }

    private Control BuildDownloadAndHashSection()
    {
        var body = new StackPanel { Spacing = 9 };
        var title = T("下载自定义文件", "Download a custom file", "下載自訂檔案");
        var advanced = new Button { Content = "•••", Width = 30, Height = 23, Classes = { "flat" } };
        ToolTip.SetTip(advanced, T("文件校验", "Verify files", "檔案驗證"));
        var card = ToolboxCard(title, body, new Thickness(25, 38, 25, 21), advanced);
        var urlBox = new TextBox { Height = 28 };
        var fileNameBox = new TextBox { Height = 28 };
        var folderBox = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(_context.Settings.CacheDownloadFolder)
                ? Path.Combine(_context.Data, "MyDownload") : _context.Settings.CacheDownloadFolder,
            Height = 28
        };
        var expectedShaBox = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch };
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

        var progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 5, Foreground = AccentBrush, IsVisible = false };
        var dlStatus = new TextBlock { IsVisible = false, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var dlButtons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 16, LineSpacing = 8,
            Margin = new Thickness(0, 6, 0, 0) };
        var startDlBtn = ToolButton(T("开始下载", "Start download", "開始下載"));
        startDlBtn.Classes.Add("primary");
        var cancelDlBtn = ToolButton(T("取消", "Cancel", "取消"));
        var openBtn = ToolButton(T("打开文件夹", "Open folder", "開啟資料夾"));
        openBtn.Width = startDlBtn.Width = 135;
        cancelDlBtn.IsVisible = false;
        dlButtons.Children.Add(startDlBtn);
        dlButtons.Children.Add(openBtn);
        dlButtons.Children.Add(cancelDlBtn);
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
            if (dlCts != null) return;
            RememberFolder();
            dlStatus.IsVisible = true;
            var error = ValidateDownloadInputs(urlBox.Text, fileNameBox.Text, folderBox.Text, out var uri, out var targetPath);
            if (error is not null || uri is null)
            {
                dlStatus.Text = error ?? T("参数无效。", "Invalid parameters.", "參數無效。");
                Status(dlStatus.Text);
                return;
            }

            var pending = dlCts = new CancellationTokenSource();
            urlBox.IsEnabled = fileNameBox.IsEnabled = folderRow.IsEnabled = expectedShaBox.IsEnabled = false;
            startDlBtn.IsEnabled = false;
            progressBar.IsVisible = cancelDlBtn.IsVisible = true;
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
                var result = await DownloadFileAsync(uri, targetPath, expectedShaBox.Text, reporter, dlCts.Token);
                progressBar.IsIndeterminate = false;
                progressBar.Value = 100;
                dlStatus.Text = T(
                    $"下载完成：{result.FilePath}\n大小：{FormatBytes(result.BytesWritten)} | 用时：{result.Elapsed.TotalSeconds:F1}s\nSHA-256：{result.Sha256}",
                    $"Saved: {result.FilePath}\nSize: {FormatBytes(result.BytesWritten)} | Time: {result.Elapsed.TotalSeconds:F1}s\nSHA-256: {result.Sha256}",
                    $"下載完成：{result.FilePath}\n大小：{FormatBytes(result.BytesWritten)} | 用時：{result.Elapsed.TotalSeconds:F1}s\nSHA-256：{result.Sha256}");
                Status(T("文件下载完成。", "Download complete.", "檔案下載完成。"));
            }
            catch (OperationCanceledException)
            {
                progressBar.IsIndeterminate = false;
                progressBar.Value = 0;
                dlStatus.Text = T("下载已取消，临时文件已清理。", "Download cancelled; temp file cleaned up.", "下載已取消，暫存檔已清理。");
                Status(dlStatus.Text);
            }
            catch (Exception ex)
            {
                progressBar.IsIndeterminate = false;
                progressBar.Value = 0;
                dlStatus.Text = T("下载失败：", "Download failed: ", "下載失敗：") + ex.Message;
                Status(T("下载失败。", "Download failed.", "下載失敗。"));
            }
            finally
            {
                progressBar.IsVisible = cancelDlBtn.IsVisible = false;
                pending.Dispose();
                dlCts = null;
                urlBox.IsEnabled = fileNameBox.IsEnabled = folderRow.IsEnabled = expectedShaBox.IsEnabled = true;
                Validate();
            }
        }

        cancelDlBtn.Click += (_, _) => dlCts?.Cancel();

        // File hash tool
        var hashOutput = CreateReadOnlyMonoBox(minHeight: 74, maxHeight: 160);
        var hashExpectedBox = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var hashRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var hashPickBtn = CreateButton(T("选择文件计算哈希", "Compute File Hashes", "選擇檔案計算雜湊"));
        var hashCopyBtn = CreateButton(T("复制哈希", "Copy Hashes", "複製雜湊"));
        hashRow.Children.Add(hashPickBtn);
        hashRow.Children.Add(hashCopyBtn);

        hashPickBtn.Click += async (_, _) =>
        {
            var file = await _context.ChooseFileAsync();
            if (string.IsNullOrWhiteSpace(file))
                return;
            hashPickBtn.IsEnabled = false;
            hashOutput.Text = T("正在计算 SHA-256 / SHA-1 / MD5...", "Computing SHA-256 / SHA-1 / MD5...", "正在計算 SHA-256 / SHA-1 / MD5...");
            try
            {
                var (sha256, sha1, md5, length) = await Task.Run(() => ComputeFileHashes(file));
                var sb = new StringBuilder();
                sb.AppendLine($"File: {file} ({FormatBytes(length)})");
                sb.AppendLine($"SHA-256: {sha256}");
                sb.AppendLine($"SHA-1:   {sha1}");
                sb.AppendLine($"MD5:     {md5}");
                var expected = NormalizeHexHash(hashExpectedBox.Text);
                if (!string.IsNullOrEmpty(expected))
                {
                    bool matched = expected == sha256 || expected == sha1 || expected == md5;
                    sb.AppendLine(matched
                        ? T("校验结果：匹配成功", "Match: VERIFIED", "校驗結果：符合")
                        : T("校验结果：不匹配！", "Match: MISMATCH!", "校驗結果：不相符！"));
                }
                hashOutput.Text = sb.ToString().TrimEnd();
                Status(T("文件哈希计算完成。", "File hashes computed.", "檔案雜湊計算完成。"));
            }
            catch (Exception ex)
            {
                hashOutput.Text = T("计算失败：", "Failed: ", "計算失敗：") + ex.Message;
            }
            finally
            {
                hashPickBtn.IsEnabled = true;
            }
        };
        hashCopyBtn.Click += async (_, _) => await CopyTextAsync(card, hashOutput.Text ?? string.Empty);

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
        var hashes = new StackPanel { Spacing = 8, IsVisible = false, Children =
        {
            CreateFieldLabel(T("下载文件的 SHA-256（选填）", "Expected SHA-256 for downloads (optional)", "下載檔案的 SHA-256（選填）")),
            expectedShaBox, new Separator { Margin = new Thickness(0, 6) },
            CreateFieldLabel(T("本地文件校验（SHA-256 / SHA-1 / MD5）", "Local file verification (SHA-256 / SHA-1 / MD5)", "本機檔案驗證（SHA-256 / SHA-1 / MD5）")),
            hashExpectedBox, hashRow, hashOutput
        } };
        advanced.Click += (_, _) => hashes.IsVisible = !hashes.IsVisible;
        body.Children.Add(hashes);
        return card;
    }

    private static (string Sha256, string Sha1, string Md5, long Length) ComputeFileHashes(string path)
    {
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[81920];
        long length = 0;
        int read;
        while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
        {
            sha256.AppendData(buffer, 0, read);
            sha1.AppendData(buffer, 0, read);
            md5.AppendData(buffer, 0, read);
            length += read;
        }
        return (
            Convert.ToHexStringLower(sha256.GetHashAndReset()),
            Convert.ToHexStringLower(sha1.GetHashAndReset()),
            Convert.ToHexStringLower(md5.GetHashAndReset()),
            length);
    }

    private Control BuildMemorySection()
    {
        var (card, body) = CreateSectionCard(
            T("启动器内存", "Launcher memory", "啟動器記憶體"),
            T("查看启动器的内存占用或手动回收空闲内存。", "View memory use or reclaim unused managed memory.", "查看啟動器的記憶體用量或手動回收閒置記憶體。"));
        var statsBox = CreateReadOnlyMonoBox(minHeight: 92, maxHeight: 200);
        string BuildStats()
        {
            using var proc = Process.GetCurrentProcess();
            var gcInfo = GC.GetGCMemoryInfo();
            var sb = new StringBuilder();
            sb.AppendLine($"Working Set: {FormatBytes(proc.WorkingSet64)} | Private: {FormatBytes(proc.PrivateMemorySize64)}");
            sb.AppendLine($"Managed Heap: {FormatBytes(GC.GetTotalMemory(false))} | Heap Size: {FormatBytes(gcInfo.HeapSizeBytes)}");
            sb.AppendLine($"Total Available: {FormatBytes(gcInfo.TotalAvailableMemoryBytes)} | High Threshold: {FormatBytes(gcInfo.HighMemoryLoadThresholdBytes)}");
            sb.AppendLine($"GC Collections -> Gen0: {GC.CollectionCount(0)}, Gen1: {GC.CollectionCount(1)}, Gen2: {GC.CollectionCount(2)}");
            sb.AppendLine($"Privileged Process: {(IsAdministrator() ? "yes" : "no")}");
            return sb.ToString().TrimEnd();
        }
        statsBox.Text = BuildStats();

        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        var refreshBtn = CreateButton(T("刷新统计", "Refresh Stats", "重新整理統計"));
        var compactBtn = CreateButton(T("压缩托管堆", "Compact Managed Heap", "壓縮受控堆積"), primary: true);
        row.Children.Add(refreshBtn);
        row.Children.Add(compactBtn);

        var deltaLabel = new TextBlock
        {
            Foreground = TextSecondaryBrush,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5
        };

        refreshBtn.Click += (_, _) =>
        {
            statsBox.Text = BuildStats();
            Status(T("内存统计已更新。", "Memory stats updated.", "記憶體統計已更新。"));
        };

        compactBtn.Click += async (_, _) =>
        {
            var (bm, am, bw, aw) = await Task.Run(OptimizeManagedMemory);
            statsBox.Text = BuildStats();
            deltaLabel.Text = T(
                $"托管堆：{FormatBytes(bm)} -> {FormatBytes(am)}（变化 {FormatSignedBytes(am - bm)}）；工作集：{FormatBytes(bw)} -> {FormatBytes(aw)}（变化 {FormatSignedBytes(aw - bw)}）。",
                $"Managed heap: {FormatBytes(bm)} -> {FormatBytes(am)} ({FormatSignedBytes(am - bm)}); Working set: {FormatBytes(bw)} -> {FormatBytes(aw)} ({FormatSignedBytes(aw - bw)}).",
                $"受控堆積：{FormatBytes(bm)} -> {FormatBytes(am)}（變化 {FormatSignedBytes(am - bm)}）；工作集：{FormatBytes(bw)} -> {FormatBytes(aw)}（變化 {FormatSignedBytes(aw - bw)}）。");
            Status(T("托管堆整理完成。", "Managed heap compaction complete.", "受控堆積整理完成。"));
        };

        body.Children.Add(row);
        body.Children.Add(statsBox);
        body.Children.Add(deltaLabel);
        return card;
    }

    private Control BuildExtrasSection(Control surpriseTarget)
    {
        var (card, body) = CreateSectionCard(
            T("彩蛋与运势", "Extras and fortune", "彩蛋與運勢"),
            T("查看回声洞消息、计算每日运势，或从自己的文本文件中随机抽取一行。", "Browse cave messages, see your daily fortune, or draw a random line from a text file.", "查看回聲洞訊息、計算每日運勢，或從自己的文字檔中隨機抽取一行。"));

        // 1. Cave messages
        var caves = GetLocalizedCaveMessages();
        int caveIndex = Random.Shared.Next(caves.Length);
        var caveText = new SelectableTextBlock
        {
            Text = caves[caveIndex],
            TextWrapping = TextWrapping.Wrap,
            Foreground = TextPrimaryBrush,
            FontSize = 13.5
        };
        var caveCard = CreateCard(SubtleSurfaceBrush, CardBorderBrush);
        caveCard.Child = caveText;

        var caveRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var randomCaveBtn = CreateButton(T("随机一条", "Random Tip", "隨機一則"), primary: true);
        var nextCaveBtn = CreateButton(T("下一条", "Next", "下一則"));
        var copyCaveBtn = CreateButton(T("复制", "Copy", "複製"));
        randomCaveBtn.Click += (_, _) =>
        {
            caveIndex = Random.Shared.Next(caves.Length);
            caveText.Text = caves[caveIndex];
        };
        nextCaveBtn.Click += (_, _) =>
        {
            caveIndex = (caveIndex + 1) % caves.Length;
            caveText.Text = caves[caveIndex];
        };
        copyCaveBtn.Click += async (_, _) => await CopyTextAsync(card, caveText.Text ?? string.Empty);
        caveRow.Children.Add(randomCaveBtn);
        caveRow.Children.Add(nextCaveBtn);
        caveRow.Children.Add(copyCaveBtn);

        // 2. Daily Fortune
        var fortuneDateBox = new TextBox
        {
            Text = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            MinWidth = 140
        };
        var fortuneIdBox = new TextBox
        {
            Text = !string.IsNullOrWhiteSpace(_context.Settings.OfflineName) ? _context.Settings.OfflineName : "JimmCL",
            MinWidth = 180
        };
        var fortuneBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 10, Foreground = AccentBrush };
        var fortuneResult = new TextBlock
        {
            Foreground = TextPrimaryBrush,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };

        void UpdateFortune()
        {
            if (!DateTime.TryParseExact(fortuneDateBox.Text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                day = DateTime.Today;
            var id = fortuneIdBox.Text ?? string.Empty;
            var score = Fortune(day, id);
            fortuneBar.Value = score;
            var tier = score switch
            {
                >= 90 => T("大吉", "Great luck", "大吉"),
                >= 70 => T("中吉", "Good luck", "中吉"),
                >= 45 => T("平", "Steady", "平"),
                >= 20 => T("小凶", "Caution", "小凶"),
                _ => T("记得备份存档", "Back up your saves", "記得備份存檔")
            };
            fortuneResult.Text = $"{day:yyyy-MM-dd}  |  {score} / 100  —  {tier}";
        }
        UpdateFortune();

        var fortuneRow = new WrapPanel { Orientation = Orientation.Horizontal };
        fortuneRow.Children.Add(fortuneDateBox);
        fortuneRow.Children.Add(new Control { Width = 8 });
        fortuneRow.Children.Add(fortuneIdBox);
        fortuneRow.Children.Add(new Control { Width = 8 });
        var calcFortuneBtn = CreateButton(T("计算今日运势", "Roll Fortune", "計算今日運勢"), primary: true);
        var todayBtn = CreateButton(T("今天", "Today", "今天"));
        calcFortuneBtn.Click += (_, _) => UpdateFortune();
        todayBtn.Click += (_, _) =>
        {
            fortuneDateBox.Text = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            UpdateFortune();
        };
        fortuneRow.Children.Add(calcFortuneBtn);
        fortuneRow.Children.Add(todayBtn);

        // 3. Hint from file
        string? selectedHintFile = null;
        var hintLabel = new SelectableTextBlock
        {
            Text = T("尚未选择提示文件（上限 1 MiB）。", "No hint file selected (1 MiB max).", "尚未選擇提示檔案（上限 1 MiB）。"),
            Foreground = TextSecondaryBrush,
            TextWrapping = TextWrapping.Wrap
        };
        var hintRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var pickHintBtn = CreateButton(T("选择提示文件", "Choose Hint File", "選擇提示檔案"));
        var drawHintBtn = CreateButton(T("再抽一条", "Draw Again", "再抽一則"));
        drawHintBtn.IsEnabled = false;
        pickHintBtn.Click += async (_, _) =>
        {
            var file = await _context.ChooseFileAsync();
            if (string.IsNullOrWhiteSpace(file))
                return;
            selectedHintFile = file;
            var hint = GetHintFromFile(file);
            if (hint is null)
            {
                hintLabel.Text = T("无法读取非空提示行（检查文件大小 <= 1 MiB）。", "Could not read a non-empty hint line (ensure file <= 1 MiB).", "無法讀取非空提示行（確認檔案大小 <= 1 MiB）。");
                drawHintBtn.IsEnabled = false;
            }
            else
            {
                hintLabel.Text = hint;
                drawHintBtn.IsEnabled = true;
            }
        };
        drawHintBtn.Click += (_, _) =>
        {
            var hint = GetHintFromFile(selectedHintFile);
            if (hint is not null)
                hintLabel.Text = hint;
        };
        hintRow.Children.Add(pickHintBtn);
        hintRow.Children.Add(drawHintBtn);

        // 4. Visual Surprise
        Action? restoreSurprise = null;
        CancellationTokenSource? surpriseCts = null;
        int surpriseKind = 0;

        var surpriseRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var triggerBtn = CreateButton(T("触发视觉惊喜（5 秒自动恢复）", "Trigger Surprise (auto-restores in 5s)", "觸發視覺驚喜（5 秒自動還原）"));
        var restoreBtn = CreateButton(T("立即恢复", "Restore Now", "立即還原"));
        restoreBtn.IsEnabled = false;

        triggerBtn.Click += async (_, _) =>
        {
            surpriseCts?.Cancel();
            surpriseCts?.Dispose();
            restoreSurprise?.Invoke();

            var kind = surpriseKind++ % 5;
            restoreSurprise = ApplySurprise(surpriseTarget, kind);
            restoreBtn.IsEnabled = true;
            Status(T($"已应用界面变换 #{kind}，5 秒后自动恢复。", $"Applied transform #{kind}; auto-restoring in 5s.", $"已套用介面變換 #{kind}，5 秒後自動還原。"));

            var cts = new CancellationTokenSource();
            surpriseCts = cts;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
                restoreSurprise?.Invoke();
                restoreSurprise = null;
                restoreBtn.IsEnabled = false;
                Status(T("界面已恢复。", "Layout restored.", "介面已還原。"));
            }
            catch (OperationCanceledException)
            {
            }
        };

        restoreBtn.Click += (_, _) =>
        {
            surpriseCts?.Cancel();
            restoreSurprise?.Invoke();
            restoreSurprise = null;
            restoreBtn.IsEnabled = false;
            Status(T("界面已恢复。", "Layout restored.", "介面已還原。"));
        };
        surpriseRow.Children.Add(triggerBtn);
        surpriseRow.Children.Add(restoreBtn);

        body.Children.Add(CreateFieldLabel(T($"洞穴消息 / 小贴士（共 {caves.Length} 条）", $"Cave Messages / Tips ({caves.Length})", $"洞穴訊息 / 小提示（共 {caves.Length} 則）")));
        body.Children.Add(caveCard);
        body.Children.Add(caveRow);
        body.Children.Add(new Separator { Margin = new Thickness(0, 6) });
        body.Children.Add(CreateFieldLabel(T("每日运势（SHA-256 确定性算法）", "Daily Fortune (deterministic SHA-256)", "每日運勢（SHA-256 確定性演算法）")));
        body.Children.Add(fortuneRow);
        body.Children.Add(fortuneBar);
        body.Children.Add(fortuneResult);
        body.Children.Add(new Separator { Margin = new Thickness(0, 6) });
        body.Children.Add(CreateFieldLabel(T("自定义提示文件", "Custom Hint File", "自訂提示檔案")));
        body.Children.Add(hintRow);
        body.Children.Add(hintLabel);
        body.Children.Add(new Separator { Margin = new Thickness(0, 6) });
        body.Children.Add(CreateFieldLabel(T("视觉惊喜（作用于顶部标题栏）", "Visual Surprise (applies to header card)", "視覺驚喜（作用於頂部標題列）")));
        body.Children.Add(surpriseRow);
        return card;
    }

    private async Task CopyTextAsync(Control anchor, string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        try
        {
            var clipboard = TopLevel.GetTopLevel(anchor)?.Clipboard;
            if (clipboard is null)
            {
                Status(T("当前环境不支持剪贴板访问。", "Clipboard is unavailable in this host.", "目前環境不支援剪貼簿存取。"));
                return;
            }
            await clipboard.SetTextAsync(text);
            Status(T("已复制到剪贴板。", "Copied to clipboard.", "已複製到剪貼簿。"));
        }
        catch (Exception ex)
        {
            Status(T("复制失败：", "Copy failed: ", "複製失敗：") + ex.Message);
        }
    }

    private static (MyCard Card, StackPanel Body) CreateSectionCard(string title, string subtitle)
    {
        var body = new StackPanel { Spacing = 10, Children =
        {
            new TextBlock { Text = subtitle, FontSize = 13, Opacity = .75, TextWrapping = TextWrapping.Wrap }
        } };
        return (ToolboxCard(title, body, new Thickness(25, 40, 25, 22)), body);
    }

    private static Border CreateCard(IBrush background, IBrush border) => new()
    {
        Background = background,
        BorderBrush = border,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(14)
    };

    private static Border CreatePill(string text, IBrush background, IBrush foreground) => new()
    {
        Background = background,
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(8, 3),
        Margin = new Thickness(0, 0, 6, 4),
        Child = new TextBlock
        {
            Text = text,
            Foreground = foreground,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold
        }
    };

    private static Button CreateButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Content = text, Height = 35, Margin = new Thickness(0, 0, 12, 6), Padding = new Thickness(13, 0)
        };
        if (primary) button.Classes.Add("primary");
        return button;
    }

    private static TextBlock CreateFieldLabel(string text) => new()
    {
        Text = text,
        FontSize = 12.5,
        FontWeight = FontWeight.SemiBold,
        Foreground = TextPrimaryBrush,
        Margin = new Thickness(0, 2, 0, 0)
    };

    private static TextBox CreateReadOnlyMonoBox(double minHeight, double maxHeight) => new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        FontFamily = MonoFont,
        FontSize = 12,
        MinHeight = minHeight,
        MaxHeight = maxHeight,
        Background = SubtleSurfaceBrush,
        Foreground = TextPrimaryBrush,
        BorderBrush = CardBorderBrush,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6)
    };

    private static SolidColorBrush AccentTextBrush() => Brush("#1E54AD");

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    private static string NormalizeHexHash(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;
        return input.Trim().Replace(" ", string.Empty).Replace("-", string.Empty).ToLowerInvariant();
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";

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
