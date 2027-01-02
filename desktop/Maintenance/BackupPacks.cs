using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Maintenance;

internal sealed class PackResult
{
    public string Path { get; init; } = "";
    public string Kind { get; init; } = "backup";
    public int Files { get; init; }
    public long Bytes { get; init; }
    public bool LauncherIncluded { get; init; }
}

internal sealed class RestoreEntry
{
    public string EntryName { get; init; } = "";
    public string Relative { get; init; } = "";
    public long Length { get; init; }
}

internal sealed class RestoreSettings
{
    public string? Language { get; set; }
    public string? Region { get; set; }
    public string? Font { get; set; }
    public string? MotdFont { get; set; }
    public string? JavaPath { get; set; }
    public string? Root { get; set; }
    public string? Background { get; set; }
    public int? Theme { get; set; }
    public bool? ShowStartupLogo { get; set; }
    public int? MemoryMb { get; set; }
    public bool? Isolate { get; set; }
}

internal sealed class RestorePlan
{
    public string Archive { get; init; } = "";
    public string Kind { get; init; } = "backup";
    public long TotalBytes { get; init; }
    public int IgnoredLauncherEntries { get; init; }
    public List<RestoreEntry> Entries { get; } = [];
    public RestoreSettings Settings { get; init; } = new();
}

internal sealed class RestoreResult
{
    public int Restored { get; init; }
    public long Bytes { get; init; }
    public bool SettingsRestored { get; init; }
}

internal static class BackupPacks
{
    private static readonly StringComparison PathCompare = OperatingSystem.IsLinux()
        ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"
    };
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".ogg", ".flac"
    };
    private static readonly HashSet<string> HelpExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".xaml", ".helpignore"
    };
    private static readonly string[] RootFiles = ["Logo.png", "Custom.xaml", "hints.txt"];
    private static readonly string[] NoticeFiles =
        ["JimmCL-TERMS.txt", "THIRD-PARTY-NOTICES.txt", "LICENCE", "docs/licenses/PCL-LICENSE", "JIMMCL-TERMS.md",
         "JimmCL.Terms.en.txt", "JimmCL.Terms.zh-CN.txt"];
    private const string ManifestEntry = "JimmCL-backup.json";
    private const string RuntimeDirectory = "Launcher/";
    private const string RuntimeInventory = "JimmCL.portable.json";
    private const string ManifestFormat = "jimmcl-desktop-maintenance";
    private const long MaxArchiveBytes = 8L * 1024 * 1024 * 1024;
    private const long MaxMediaFile = 512L * 1024 * 1024;
    private const long MaxTextFile = 8L * 1024 * 1024;

    private sealed class PackFile
    {
        public string Relative { get; init; } = "";
        public string Source { get; init; } = "";
        public long Length { get; init; }
    }

    public static string BackupFileName() =>
        $"JimmCL-backup-{DateTime.Now:yyyyMMdd-HHmmss}";

    public static string PortableFileName() =>
        $"JimmCL-portable-{DateTime.Now:yyyyMMdd-HHmmss}";

    public static PackResult CreateBackup(DesktopContext context, string folder)
        => Create(context, folder, BackupFileName(), portable: false);

    public static PackResult CreatePortablePack(DesktopContext context, string folder)
        => Create(context, folder, PortableFileName(), portable: true);

    private static PackResult Create(DesktopContext context, string folder, string prefix, bool portable)
    {
        if (string.IsNullOrWhiteSpace(folder))
            throw new MaintenanceException("请选择保存位置。", "Choose a destination folder.", "請選擇儲存位置。");
        string outputFolder = Path.GetFullPath(folder);
        if (!Directory.Exists(outputFolder))
            throw new MaintenanceException("保存位置不存在。", "The destination folder does not exist.",
                "儲存位置不存在。");
        string data = Path.GetFullPath(context.Data);
        var files = CollectDataFiles(data, portable);
        long totalBytes = files.Sum(f => f.Length);
        if (totalBytes > MaxArchiveBytes)
            throw new MaintenanceException("需要备份的文件过大。", "The selected data is too large to archive.",
                "需要備份的檔案過大。");

        string finalName = UniqueArchivePath(outputFolder, prefix);
        string temp = Path.Combine(outputFolder, ".jimmcl-" + Guid.NewGuid().ToString("N") + ".tmp");
        var entryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        try
        {
            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                if (portable)
                    count += AddRuntime(archive, entryNames);

                var manifest = BuildManifest(context, portable ? "portable" : "backup");
                AddText(archive, ManifestEntry, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                AddText(archive, "JimmCL/Setup.ini", BuildSetupIni(context));

                foreach (var file in files)
                {
                    string entry = "JimmCL/" + file.Relative.Replace('\\', '/');
                    AddFile(archive, entry, file.Source, entryNames);
                    count++;
                }
            }
            File.Move(temp, finalName, false);
            return new PackResult
            {
                Path = finalName,
                Kind = portable ? "portable" : "backup",
                Files = count,
                Bytes = new FileInfo(finalName).Length,
                LauncherIncluded = portable
            };
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static List<PackFile> CollectDataFiles(string data, bool portable)
    {
        var files = new List<PackFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(data) && !IsReparsePoint(data))
        {
            foreach (string folderName in new[] { "Pictures", "Musics", "Help" })
            {
                if (portable && folderName == "Help") continue;
                string root = Path.Combine(data, folderName);
                if (!Directory.Exists(root) || IsReparsePoint(root)) continue;
                var pending = new Stack<string>();
                pending.Push(root);
                while (pending.Count > 0)
                {
                    string current = pending.Pop();
                    if (IsReparsePoint(current)) continue;
                    foreach (string child in Directory.EnumerateDirectories(current))
                    {
                        if (Path.GetFileName(child).StartsWith('.') || IsReparsePoint(child)) continue;
                        pending.Push(child);
                    }
                    foreach (string path in Directory.EnumerateFiles(current))
                    {
                        if (IsReparsePoint(path) || Path.GetFileName(path).StartsWith('.')) continue;
                        string extension = Path.GetExtension(path);
                        bool allowed = folderName switch
                        {
                            "Pictures" => ImageExtensions.Contains(extension),
                            "Musics" => AudioExtensions.Contains(extension),
                            _ => HelpExtensions.Contains(extension)
                        };
                        if (!allowed) continue;
                        long length = new FileInfo(path).Length;
                        long limit = folderName == "Help" ? MaxTextFile : MaxMediaFile;
                        if (length > limit) continue;
                        string relative = Path.GetRelativePath(data, path).Replace('\\', '/');
                        if (!seen.Add(relative) || !SafeRelativePath(relative))
                            throw new MaintenanceException("数据目录中存在无效的文件路径。",
                                "A data file has an unsafe path.", "資料目錄中存在無效的檔案路徑。");
                        files.Add(new PackFile { Relative = relative, Source = path, Length = length });
                    }
                }
            }
            foreach (string name in RootFiles)
            {
                if (portable && name != "Logo.png") continue;
                string path = Path.Combine(data, name);
                if (!File.Exists(path) || IsReparsePoint(path)) continue;
                long length = new FileInfo(path).Length;
                long limit = name == "Logo.png" ? 64L * 1024 * 1024 : MaxTextFile;
                if (length > limit) continue;
                string relative = name;
                if (seen.Add(relative)) files.Add(new PackFile { Relative = relative, Source = path, Length = length });
            }
        }
        files.Sort((a, b) => string.Compare(a.Relative, b.Relative, StringComparison.OrdinalIgnoreCase));
        return files;
    }

    private static JsonObject BuildManifest(DesktopContext context, string kind)
    {
        var settings = context.Settings;
        var manifest = new JsonObject
        {
            ["format"] = ManifestFormat,
            ["version"] = 1,
            ["kind"] = kind,
            ["createdUtc"] = DateTime.UtcNow.ToString("O"),
            ["settings"] = new JsonObject
            {
                ["Language"] = settings.Language is "zh-CN" or "zh-TW" or "en-US" ? settings.Language : "",
                ["Region"] = settings.Region is "zh-CN" or "zh-TW" or "en-US" or "en-GB" ? settings.Region : "system",
                ["Font"] = CleanIni(settings.Font, 128),
                ["MotdFont"] = CleanIni(settings.MotdFont, 128),
                ["Theme"] = settings.Theme == 0 ? 0 : 42,
                ["ShowStartupLogo"] = settings.ShowStartupLogo,
                ["MemoryMb"] = Math.Clamp(settings.MemoryMb, 512, 1048576),
                ["Isolate"] = settings.Isolate
            }
        };
        if (kind == "backup")
        {
            var preferences = manifest["settings"]!.AsObject();
            preferences["JavaPath"] = CleanPath(settings.JavaPath);
            preferences["Root"] = CleanPath(settings.Root);
            preferences["Background"] = CleanPath(settings.Background);
        }
        return manifest;
    }

    private static string BuildSetupIni(DesktopContext context)
    {
        var settings = context.Settings;
        string language = settings.Language is "zh-CN" or "zh-TW" or "en-US" ? settings.Language : "system";
        string region = settings.Region is "zh-CN" or "zh-TW" or "en-US" or "en-GB" ? settings.Region : "system";
        string font = CleanIni(settings.Font, 128);
        string motdFont = CleanIni(settings.MotdFont, 128);
        int memory = Math.Clamp(settings.MemoryMb, 512, 1048576);
        double gb = memory / 1024d;
        int slider = gb switch
        {
            <= 1.5 => (int)Math.Round((gb - 0.3) / 0.1),
            <= 8.0 => (int)Math.Round((gb - 1.5) / 0.5) + 12,
            <= 16.0 => (int)Math.Round(gb - 8) + 25,
            _ => (int)Math.Round((gb - 16) / 2) + 33
        };
        slider = Math.Clamp(slider, 0, 10000);
        var builder = new StringBuilder();
        builder.Append("UiPresentationLanguage:").Append(language).Append('\n');
        builder.Append("UiPresentationRegion:").Append(region).Append('\n');
        builder.Append("UiGlobalFont:").Append(font).Append('\n');
        builder.Append("UiMotdFont:").Append(motdFont).Append('\n');
        builder.Append("UiLauncherTheme:").Append(settings.Theme == 0 ? 0 : 42).Append('\n');
        builder.Append("UiLauncherLogo:").Append(settings.ShowStartupLogo).Append('\n');
        builder.Append("LaunchRamType:1\n");
        builder.Append("LaunchRamCustom:").Append(slider).Append('\n');
        builder.Append("LaunchArgumentIndieV2:").Append(settings.Isolate ? 4 : 0).Append('\n');
        return builder.ToString();
    }

    private static string CleanIni(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var builder = new StringBuilder(Math.Min(value.Length, max));
        foreach (char c in value)
        {
            if (builder.Length >= max) break;
            if (c is '\r' or '\n' or '\0') continue;
            builder.Append(c);
        }
        return builder.ToString();
    }

    private static void AddText(ZipArchive archive, string name, string text)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(text);
    }

    private static void AddFile(ZipArchive archive, string entryName, string source, HashSet<string> names)
    {
        if (!names.Add(entryName))
            throw new MaintenanceException("备份文件中存在重复路径。", "The archive contains duplicate paths.",
                "備份檔案中存在重複路徑。");
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var input = File.OpenRead(source);
        using var output = entry.Open();
        input.CopyTo(output);
    }

    private static string UniqueArchivePath(string folder, string prefix)
    {
        for (int i = 1; i <= 1000; i++)
        {
            string name = i == 1 ? prefix + ".zip" : $"{prefix}-{i}.zip";
            string path = Path.Combine(folder, name);
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
        }
        throw new MaintenanceException("无法在目标文件夹中创建唯一的备份文件。",
            "Could not create a unique archive name in the destination folder.",
            "無法在目標資料夾中建立唯一的備份檔案。");
    }

    private static MaintenanceException RuntimeError() => new(
        "未找到完整的 JimmCL 平台包，或程序文件已更改。请从完整解压的桌面包运行后重试。",
        "Some JimmCL application files are missing or changed. Start the launcher from a complete extracted desktop package and try again.",
        "找不到完整的 JimmCL 平台包，或程式檔案已變更。請從完整解壓縮的桌面包執行後重試。");

    // Only package files included in the original self-contained build. User files,
    // previous builds and updates stored alongside the running app never enter the ZIP.
    private static int AddRuntime(ZipArchive archive, HashSet<string> names)
    {
        bool mac = OperatingSystem.IsMacOS();
        string platform = mac ? "osx" : OperatingSystem.IsWindows() ? "win" : "linux";
        string rid = platform + "-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        const string macPrefix = "JimmCL.app/Contents/MacOS/";
        const string signature = "JimmCL.app/Contents/_CodeSignature/CodeResources";
        string prefix = mac ? macPrefix : "";
        string host = OperatingSystem.IsWindows() ? "JimmCL.exe" : "JimmCL";
        string baseDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        string root = mac ? Path.GetFullPath(Path.Combine(baseDir, "..", "..")) : baseDir;
        if (Environment.ProcessPath is not { } process ||
            !Path.GetFullPath(process).Equals(Path.Combine(baseDir, host), PathCompare) ||
            mac && !Path.Combine(root, "Contents", "MacOS").Equals(baseDir, StringComparison.Ordinal))
            throw RuntimeError();

        var inventory = new FileInfo(Path.Combine(baseDir, RuntimeInventory));
        if (!inventory.Exists || inventory.Length is < 16 or > 4 * 1024 * 1024 || IsReparsePoint(inventory.FullName))
            throw RuntimeError();
        EnsureNoReparseWithin(baseDir, root);
        var manifestBytes = File.ReadAllBytes(inventory.FullName);
        using var manifest = JsonDocument.Parse(manifestBytes);
        var meta = manifest.RootElement;
        if (meta.GetProperty("format").GetInt32() != 1 || meta.GetProperty("rid").GetString() != rid)
            throw RuntimeError();
        bool signed = meta.GetProperty("signed").GetBoolean();
        var files = meta.GetProperty("files");
        if (files.GetArrayLength() is < 4 or > 10000 || signed && !mac) throw RuntimeError();
        long total = 0;
        foreach (var item in files.EnumerateArray())
        {
            string name = item.GetProperty("path").GetString() ?? "";
            if (!SafeRelativePath(name) || !AllowedRuntimeFile(name, prefix, host, signed)) throw RuntimeError();
            string relative = mac ? name["JimmCL.app/".Length..] : name;
            string path = Path.GetFullPath(Path.Combine(root, relative));
            if (!IsInside(path, root) || !File.Exists(path) || IsReparsePoint(path)) throw RuntimeError();
            EnsureNoReparseWithin(path, root);

            using var input = File.OpenRead(path);
            total += input.Length;
            if (total > 2L * 1024 * 1024 * 1024 || !names.Add(RuntimeDirectory + name))
                throw RuntimeError();
            // codesign writes these two files after the inventory has been sealed.
            bool sealedByMac = signed && (name == signature || name == prefix + host);
            if (!sealedByMac)
            {
                string? expected = item.GetProperty("sha256").GetString();
                if (!Convert.ToHexString(SHA256.HashData(input)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw RuntimeError();
                input.Position = 0;
            }
            bool executable = item.GetProperty("executable").GetBoolean();
            var entry = archive.CreateEntry(RuntimeDirectory + name, CompressionLevel.Optimal);
            entry.ExternalAttributes = (executable ? 0x81ED : 0x81A4) << 16;
            using var output = entry.Open();
            input.CopyTo(output);
        }
        foreach (string required in new[] { host, "JimmCL.dll", "JimmCL.deps.json", "JimmCL.runtimeconfig.json",
                     platform switch { "win" => "coreclr.dll", "osx" => "libcoreclr.dylib", _ => "libcoreclr.so" } })
            if (!names.Contains(RuntimeDirectory + prefix + required)) throw RuntimeError();
        if (mac && !names.Contains(RuntimeDirectory + "JimmCL.app/Contents/Info.plist") ||
            signed && !names.Contains(RuntimeDirectory + signature)) throw RuntimeError();
        var copy = archive.CreateEntry(RuntimeDirectory + prefix + RuntimeInventory, CompressionLevel.Optimal);
        copy.ExternalAttributes = 0x81A4 << 16;
        using (var output = copy.Open()) output.Write(manifestBytes);
        return files.GetArrayLength() + 1;
    }

    private static bool AllowedRuntimeFile(string name, string prefix, string host, bool signed)
    {
        if (prefix.Length > 0)
        {
            if (name is "JimmCL.app/Contents/Info.plist" or "JimmCL.app/Contents/Resources/JimmCL.icns") return true;
            if (name == "JimmCL.app/Contents/_CodeSignature/CodeResources") return signed;
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) return false;
            name = name[prefix.Length..];
        }
        if (name == host || name is "JimmCL.deps.json" or "JimmCL.runtimeconfig.json" or "JimmCL.ico" or
            "JimmCL.desktop" or "JimmCL.png" or "install-desktop.sh" or "createdump" or "createdump.exe" or "LICENSE.txt" or
            "LICENSE.md" or "LICENSING.md" or "LICENSES/MITNC-1.0.txt" or "LICENSES/LicenseRef-JimmCL-Source-1.0.txt" or
            "ThirdParty/Community/LICENSE" or "ThirdParty/Community/NOTICE.md" or "ThirdParty/Lucide/LICENSE" or
            "ThirdParty/BouncyCastle/LICENSE.md" || NoticeFiles.Contains(name)) return true;
        if (name.StartsWith("Resources/", StringComparison.Ordinal))
            return name[10..] is "Help.en.json" or "Help.Links.json" or "Help.Pages.en.json" or "Presentation.en.json" or
                "Toolbox.Cave.json" or "JimmCL.Terms.en.txt" or "JimmCL.Terms.zh-CN.txt";
        return Regex.IsMatch(name, @"\A(?:[\w.-]+/)*[\w.+-]+\.(?:dll|dylib|so(?:\.\d+)*)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static RestorePlan Inspect(DesktopContext context, string archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
            throw new MaintenanceException("请选择 JimmCL 备份文件。", "Choose a JimmCL backup archive.",
                "請選擇 JimmCL 備份檔案。");
        string archive = Path.GetFullPath(archivePath);
        if (IsReparsePoint(archive))
            throw new MaintenanceException("不支持符号链接形式的备份文件。",
                "Linked backup archives are not supported.", "不支援符號連結形式的備份檔案。");
        string data = Path.GetFullPath(context.Data);
        RestoreSettings? settings = null;
        string? kind = null;
        var entries = new List<RestoreEntry>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int ignoredLauncher = 0;
        long total = 0;
        try
        {
            using var zip = ZipFile.OpenRead(archive);
            if (zip.Entries.Count == 0 || zip.Entries.Count > 40000)
                throw new MaintenanceException("备份文件为空或包含过多条目。", "The archive is empty or has too many entries.",
                    "備份檔案為空或包含過多項目。");
            foreach (var entry in zip.Entries)
            {
                if (entry.Name.Length == 0) continue;
                if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                    throw new MaintenanceException("备份文件中包含符号链接，已拒绝恢复。",
                        "The archive contains a symbolic link and was rejected.",
                        "備份檔案中包含符號連結，已拒絕還原。");
                string fullName = entry.FullName;
                if (!SafeRelativePath(fullName) || !names.Add(fullName))
                    throw new MaintenanceException("备份文件中包含不安全的路径或重复路径。",
                        "The archive contains an unsafe or duplicate path.", "備份檔案中包含不安全或重複的路徑。");
                // Never extract runtime payloads, including the former standalone layout.
                if (fullName == "JimmCL.exe" || fullName.StartsWith(RuntimeDirectory, StringComparison.Ordinal))
                {
                    ignoredLauncher++;
                    continue;
                }
                if (entry.Length > MaxArchiveBytes - total)
                    throw new MaintenanceException("备份文件解压后过大。", "The archive expands beyond the safe size limit.",
                        "備份檔案解壓後過大。");
                total += entry.Length;

                if (fullName == ManifestEntry)
                {
                    if (entry.Length > 2 * 1024 * 1024)
                        throw new MaintenanceException("备份清单过大。", "The archive manifest is too large.",
                            "備份清單過大。");
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8, true);
                    string raw = reader.ReadToEnd();
                    ParseManifest(raw, out kind, out settings);
                    continue;
                }
                if (NoticeFiles.Contains(fullName, StringComparer.OrdinalIgnoreCase))
                    continue;
                if (!fullName.StartsWith("JimmCL/", StringComparison.Ordinal))
                    throw new MaintenanceException("备份文件中包含不受支持的文件。",
                        "The archive contains an unsupported file.", "備份檔案中包含不支援的檔案。");
                string relative = fullName["JimmCL/".Length..];
                if (!IsAllowedRestorePath(relative))
                    throw new MaintenanceException("备份文件中包含不受支持或可能包含隐私的文件。",
                        "The archive contains an unsupported or potentially private file.",
                        "備份檔案中包含不支援或可能包含隱私的檔案。");
                // Preferences are restored from the validated manifest, not from a raw INI file.
                if (relative == "Setup.ini") continue;
                if (entry.Length > (relative.StartsWith("Help/", StringComparison.Ordinal) ||
                    relative is "hints.txt" or "Custom.xaml" ? MaxTextFile : MaxMediaFile)) throw new InvalidDataException();
                entries.Add(new RestoreEntry { EntryName = fullName, Relative = relative, Length = entry.Length });
            }
        }
        catch (MaintenanceException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new MaintenanceException("无法读取备份文件，文件可能已损坏。",
                "Could not read the backup archive. It may be damaged.", "無法讀取備份檔案，檔案可能已損壞。");
        }
        if (kind is null || settings is null)
            throw new MaintenanceException("这不是由 JimmCL 桌面版生成的备份文件。",
                "This is not a backup created by JimmCL Desktop.", "這不是由 JimmCL 桌面版產生的備份檔案。");
        if (kind == "backup" && ignoredLauncher > 0)
            throw new MaintenanceException("备份文件中出现了意外的程序文件。",
                "The backup archive contains an unexpected executable.",
                "備份檔案中出現了意外的程式檔案。");
        if (kind == "portable")
        {
            // Old packs may contain custom help, raw paths and launcher-specific files.
            // Only allow transferable preferences and user-selected media across hosts.
            entries.RemoveAll(e => !IsPortableMedia(e.Relative));
            settings.JavaPath = settings.Root = settings.Background = null;
        }
        var plan = new RestorePlan
        {
            Archive = archive,
            Kind = kind,
            TotalBytes = entries.Sum(e => e.Length),
            IgnoredLauncherEntries = ignoredLauncher,
            Settings = settings
        };
        plan.Entries.AddRange(entries);
        return plan;
    }

    private static void ParseManifest(string raw, out string kind, out RestoreSettings settings)
    {
        try
        {
            var root = JsonNode.Parse(raw) as JsonObject
                ?? throw new JsonException("manifest root");
            if (root["format"]?.GetValue<string>() != ManifestFormat || root["version"]?.GetValue<int>() != 1)
                throw new JsonException("manifest identity");
            kind = root["kind"]?.GetValue<string>() switch
            {
                "portable" => "portable",
                "backup" => "backup",
                _ => throw new JsonException("manifest kind")
            };
            var node = root["settings"] as JsonObject;
            settings = node is null ? new RestoreSettings() : ReadSettings(node);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new MaintenanceException("备份清单格式无效。", "The backup manifest is invalid.",
                "備份清單格式無效。");
        }
    }

    private static RestoreSettings ReadSettings(JsonObject node)
    {
        var result = new RestoreSettings();
        string? Text(string name, int max)
        {
            if (node[name] is not JsonValue value || !value.TryGetValue<string>(out string? text)) return null;
            if (text.Length > max || text.IndexOf('\0') >= 0) return null;
            return text;
        }
        string? language = Text("Language", 16);
        if (language is "" or "zh-CN" or "zh-TW" or "en-US") result.Language = language;
        string? region = Text("Region", 16);
        if (region is "" or "system" or "zh-CN" or "zh-TW" or "en-US" or "en-GB") result.Region = region;
        result.Font = CleanValue(Text("Font", 128), allowNewLine: false);
        result.MotdFont = CleanValue(Text("MotdFont", 128), allowNewLine: false);
        result.JavaPath = CleanPath(Text("JavaPath", 2048));
        result.Root = CleanPath(Text("Root", 2048));
        result.Background = CleanPath(Text("Background", 2048));
        if (node["Theme"] is JsonValue theme && theme.TryGetValue<int>(out int themeValue))
            result.Theme = themeValue is 0 or 42 ? themeValue : 42;
        if (node["ShowStartupLogo"] is JsonValue logo && logo.TryGetValue<bool>(out bool showLogo))
            result.ShowStartupLogo = showLogo;
        if (node["MemoryMb"] is JsonValue memory && memory.TryGetValue<int>(out int memoryValue))
            result.MemoryMb = Math.Clamp(memoryValue, 512, 1048576);
        if (node["Isolate"] is JsonValue isolate && isolate.TryGetValue<bool>(out bool isolateValue))
            result.Isolate = isolateValue;
        return result;
    }

    private static string? CleanValue(string? value, bool allowNewLine)
    {
        if (value is null) return null;
        if (!allowNewLine && value.IndexOfAny(['\r', '\n']) >= 0) return null;
        return value;
    }

    private static string? CleanPath(string? value)
    {
        if (value is null) return null;
        if (value.Length == 0) return "";
        if (value.Length > 2048 || value.IndexOfAny(['\r', '\n', '\0']) >= 0) return null;
        if (!Path.IsPathFullyQualified(value)) return null;
        try
        {
            return Path.GetFullPath(value);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool IsAllowedRestorePath(string relative)
    {
        if (!SafeRelativePath(relative)) return false;
        if (relative is "Setup.ini" or "Logo.png" or "Custom.xaml" or "hints.txt") return true;
        string[] parts = relative.Split('/');
        if (parts.Length < 2) return false;
        string extension = Path.GetExtension(relative);
        return parts[0] switch
        {
            "Pictures" => ImageExtensions.Contains(extension),
            "Musics" => AudioExtensions.Contains(extension),
            "Help" => HelpExtensions.Contains(extension),
            _ => false
        };
    }

    private static bool IsPortableMedia(string relative) =>
        relative == "Logo.png" ||
        relative.StartsWith("Pictures/", StringComparison.Ordinal) && ImageExtensions.Contains(Path.GetExtension(relative)) ||
        relative.StartsWith("Musics/", StringComparison.Ordinal) && AudioExtensions.Contains(Path.GetExtension(relative));

    public static RestoreResult Restore(DesktopContext context, RestorePlan plan)
    {
        string data = Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.Data));
        EnsureNoReparseWithin(data, data);
        Directory.CreateDirectory(data);
        int restored = 0;
        long bytes = 0;
        try
        {
            using var zip = ZipFile.OpenRead(plan.Archive);
            foreach (var item in plan.Entries)
            {
                if (item.EntryName != "JimmCL/" + item.Relative || !IsAllowedRestorePath(item.Relative) ||
                    item.Relative == "Setup.ini" || plan.Kind == "portable" && !IsPortableMedia(item.Relative))
                    throw new InvalidDataException();
                var entry = zip.Entries.FirstOrDefault(e =>
                    string.Equals(e.FullName, item.EntryName, StringComparison.Ordinal))
                    ?? throw new MaintenanceException("备份文件在恢复前发生了变化。",
                        "The archive changed before it could be restored.", "備份檔案在還原前發生了變化。");
                if (entry.Length != item.Length || (entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                    throw new MaintenanceException("备份文件在恢复前发生了变化。",
                        "The archive changed before it could be restored.", "備份檔案在還原前發生了變化。");
                string destination = Path.Combine(data, Path.Combine(item.Relative.Split('/')));
                if (!IsInside(destination, data))
                    throw new MaintenanceException("备份文件包含不安全的路径。",
                        "The archive contains an unsafe path.", "備份檔案包含不安全的路徑。");
                EnsureNoReparseWithin(destination, data);
                string? parent = Path.GetDirectoryName(destination);
                if (parent is not null) Directory.CreateDirectory(parent);
                string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var input = entry.Open())
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        byte[] buffer = new byte[81920];
                        long written = 0;
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            written += read;
                            if (written > item.Length) throw new InvalidDataException(item.EntryName);
                            output.Write(buffer, 0, read);
                        }
                        if (written != item.Length) throw new InvalidDataException(item.EntryName);
                    }
                    File.Move(temp, destination, true);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                restored++;
                bytes += item.Length;
            }
        }
        catch (MaintenanceException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new MaintenanceException("恢复备份时发生错误，部分文件可能未恢复。",
                "An error occurred while restoring the backup; some files may not have been restored.",
                "還原備份時發生錯誤，部分檔案可能未還原。");
        }

        var settings = context.Settings;
        bool settingsRestored = false;
        void SetString(string? value, string current, Action<string> setter)
        {
            if (value is null) return;
            settingsRestored = true;
            if (!string.Equals(value, current, StringComparison.Ordinal)) setter(value);
        }
        var restoredSettings = plan.Settings;
        SetString(restoredSettings.Language, settings.Language, v => settings.Language = v);
        SetString(restoredSettings.Region, settings.Region, v => settings.Region = v);
        SetString(restoredSettings.Font, settings.Font, v => settings.Font = v);
        SetString(restoredSettings.MotdFont, settings.MotdFont, v => settings.MotdFont = v);
        SetString(restoredSettings.JavaPath, settings.JavaPath, v => settings.JavaPath = v);
        SetString(restoredSettings.Root, settings.Root, v => settings.Root = v);
        SetString(restoredSettings.Background, settings.Background, v => settings.Background = v);
        if (restoredSettings.Theme is int theme)
        {
            settingsRestored = true;
            int normalized = theme is 0 or 42 ? theme : 42;
            if (settings.Theme != normalized) settings.Theme = normalized;
        }
        else if (settings.Theme is not (0 or 42))
        {
            settings.Theme = 42;
            settingsRestored = true;
        }
        if (restoredSettings.ShowStartupLogo is bool showLogo)
        {
            settingsRestored = true;
            settings.ShowStartupLogo = showLogo;
        }
        if (restoredSettings.MemoryMb is int memory)
        {
            settingsRestored = true;
            int normalized = Math.Clamp(memory, 512, 1048576);
            if (settings.MemoryMb != normalized) settings.MemoryMb = normalized;
        }
        if (restoredSettings.Isolate is bool isolate)
        {
            settingsRestored = true;
            if (settings.Isolate != isolate) settings.Isolate = isolate;
        }
        if (settingsRestored) context.Save();
        return new RestoreResult { Restored = restored, Bytes = bytes, SettingsRestored = settingsRestored };
    }

    private static bool SafeRelativePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 512 || path.StartsWith('/') || path.Contains('\\') ||
            path.IndexOf(':') >= 0 || path.IndexOf('\0') >= 0)
            return false;
        string[] parts = path.Split('/');
        foreach (string part in parts)
        {
            if (part.Length == 0 || part.Length > 240 || part is "." or ".." ||
                part.EndsWith(' ') || part.EndsWith('.') || part.Any(char.IsControl) ||
                part.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0 ||
                Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase))
                return false;
        }
        return true;
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static void EnsureNoReparseWithin(string path, string root)
    {
        string? current = Path.GetFullPath(path);
        string normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        while (!string.IsNullOrEmpty(current))
        {
            if (Directory.Exists(current) && IsReparsePoint(current))
                throw new MaintenanceException("不支持符号链接或目录联接形式的目标路径。",
                    "Linked destination folders are not supported.", "不支援符號連結或目錄聯結形式的目標路徑。");
            if (string.Equals(Path.TrimEndingDirectorySeparator(current), normalizedRoot, PathCompare)) break;
            string? parent = Path.GetDirectoryName(current);
            if (parent == current) break;
            current = parent;
        }
    }

    private static bool IsInside(string path, string root)
    {
        string child = Path.GetFullPath(path);
        string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string prefix = parent.EndsWith(Path.DirectorySeparatorChar) ? parent : parent + Path.DirectorySeparatorChar;
        return child.StartsWith(prefix, PathCompare);
    }
}
