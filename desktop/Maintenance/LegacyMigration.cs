using System.Globalization;

namespace JimmCL.Desktop.Maintenance;

internal sealed class MaintenanceException(string zh, string en, string tw) : Exception(en)
{
    public string Zh { get; } = zh;
    public string En { get; } = en;
    public string Tw { get; } = tw;
    public string Resolve(DesktopContext context) => context.T(Zh, En, Tw);
}

internal sealed class CopyItem
{
    public string Source { get; init; } = "";
    public string Destination { get; init; } = "";
    public string Relative { get; init; } = "";
}

internal sealed class ImportedPreferences
{
    public string? Language { get; set; }
    public string? Region { get; set; }
    public string? Font { get; set; }
    public string? MotdFont { get; set; }
    public int? ThemeValue { get; set; }
    public bool? ShowStartupLogo { get; set; }
    public int? MemoryMb { get; set; }
    public int? IsolationMode { get; set; }
    public string? Root { get; set; }
    public string? Version { get; set; }
    public List<string> Folders { get; } = [];
    public string? JavaPath { get; set; }
    public string? Background { get; set; }
    public List<string> Notes { get; } = [];
}

internal sealed class ImportPlan
{
    public string Source { get; init; } = "";
    public string Data { get; init; } = "";
    public Dictionary<string, string> SafePreferences { get; } = new(StringComparer.Ordinal);
    public List<string> PreferenceKeys { get; } = [];
    public List<CopyItem> Copies { get; } = [];
    public int PlannedPreserved { get; set; }
    public int PlannedRejected { get; set; }
    public ImportedPreferences Preferences { get; init; } = new();
    internal string? JavaPathSource { get; set; }
}

internal sealed class PreferenceChanges
{
    public List<string> Applied { get; } = [];
    public List<string> Preserved { get; } = [];
    public bool SaveNeeded { get; set; }
}

internal sealed class CopyResult
{
    public int Copied { get; set; }
    public int Preserved { get; set; }
    public int Rejected { get; set; }
    public List<string> Errors { get; } = [];
}

internal static class LegacyMigration
{
    private static readonly StringComparison PathCompare = OperatingSystem.IsLinux()
        ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static readonly HashSet<string> AllowedPreferences = new(StringComparer.Ordinal)
    {
        "UiLauncherTheme", "UiPresentationLanguage", "UiPresentationRegion", "UiGlobalFont", "UiMotdFont",
        "UiLauncherTransparent", "UiLauncherLogo", "UiBackgroundColorful", "UiBackgroundOpacity",
        "UiBackgroundBlur", "UiBackgroundSuit", "UiLogoType", "UiLogoText", "UiLogoLeft",
        "UiMusicVolume", "UiMusicStop", "UiMusicStart", "UiMusicRandom", "UiMusicAuto",
        "WindowWidth", "WindowHeight",
        "LaunchRamType", "LaunchRamCustom",
        "LaunchArgumentIndie", "LaunchArgumentIndieV2",
        "LaunchArgumentWindowType", "LaunchArgumentWindowWidth", "LaunchArgumentWindowHeight",
        "LaunchArgumentTitle", "LaunchArgumentInfo",
        "UiHiddenPageDownload", "UiHiddenPageLink", "UiHiddenPageSetup", "UiHiddenPageOther",
        "UiHiddenFunctionSelect", "UiHiddenFunctionModUpdate", "UiHiddenFunctionInstanceModify",
        "UiHiddenFunctionHidden", "UiHiddenSetupLaunch", "UiHiddenSetupUi", "UiHiddenSetupLink",
        "UiHiddenSetupSystem", "UiHiddenOtherHelp", "UiHiddenOtherFeedback", "UiHiddenOtherVote",
        "UiHiddenOtherAbout", "UiHiddenOtherTest"
    };

    private static readonly HashSet<string> BooleanPreferences = new(StringComparer.Ordinal)
    {
        "UiLauncherLogo", "UiBackgroundColorful", "UiLogoLeft", "UiMusicStop", "UiMusicStart",
        "UiMusicRandom", "UiMusicAuto", "UiHiddenPageDownload", "UiHiddenPageLink", "UiHiddenPageSetup",
        "UiHiddenPageOther", "UiHiddenFunctionSelect", "UiHiddenFunctionModUpdate",
        "UiHiddenFunctionInstanceModify", "UiHiddenFunctionHidden", "UiHiddenSetupLaunch",
        "UiHiddenSetupUi", "UiHiddenSetupLink", "UiHiddenSetupSystem", "UiHiddenOtherHelp",
        "UiHiddenOtherFeedback", "UiHiddenOtherVote", "UiHiddenOtherAbout", "UiHiddenOtherTest"
    };

    private static readonly HashSet<string> IntegerPreferences = new(StringComparer.Ordinal)
    {
        "UiLauncherTheme", "UiLauncherTransparent", "UiBackgroundOpacity", "UiBackgroundBlur",
        "UiBackgroundSuit", "UiLogoType", "UiMusicVolume", "WindowWidth", "WindowHeight",
        "LaunchRamType", "LaunchRamCustom", "LaunchArgumentIndie", "LaunchArgumentIndieV2",
        "LaunchArgumentWindowType", "LaunchArgumentWindowWidth", "LaunchArgumentWindowHeight"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".ogg", ".flac"
    };

    private static readonly string[] RootImportFiles = ["Logo.png", "Custom.xaml", "hints.txt"];
    private const long MaxPreferenceFile = 8 * 1024 * 1024;
    private const long MaxMediaFile = 512L * 1024 * 1024;
    private const long MaxTotalImport = 4L * 1024 * 1024 * 1024;
    private const int MaxImportFiles = 20000;

    public static string DefaultSource(DesktopContext context)
    {
        var baseFolder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(
            string.IsNullOrWhiteSpace(context.Data) ? AppContext.BaseDirectory : context.Data)));
        var legacyParent = baseFolder is null ? null : Path.GetDirectoryName(baseFolder);
        foreach (var folder in new[]
        {
            Path.Combine(AppContext.BaseDirectory, "PCL"),
            legacyParent is null ? "" : Path.Combine(legacyParent, "PCL"),
            baseFolder is null ? "" : Path.Combine(baseFolder, "PCL"),
            baseFolder is null ? "" : Path.Combine(baseFolder, "JimmCL")
        })
        {
            if (folder.Length > 0 && Directory.Exists(folder)) return folder;
        }
        return baseFolder is null ? Path.Combine(AppContext.BaseDirectory, "PCL") : Path.Combine(baseFolder, "PCL");
    }

    public static ImportPlan Scan(string sourceText, DesktopContext context)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
            throw new MaintenanceException("请选择旧版 PCL 或 JimmCL 数据文件夹。",
                "Choose a legacy PCL or JimmCL data folder.", "請選擇舊版 PCL 或 JimmCL 資料夾。");
        string source, data;
        try
        {
            source = Path.GetFullPath(sourceText.Trim());
            data = Path.GetFullPath(context.Data);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new MaintenanceException("所选路径无效。", "The selected path is invalid.", "所選路徑無效。");
        }
        if (string.IsNullOrWhiteSpace(data))
            throw new MaintenanceException("无法读取 JimmCL 数据目录。", "The JimmCL data folder is unavailable.",
                "無法讀取 JimmCL 資料目錄。");
        if (!Directory.Exists(source) || IsReparsePoint(source))
            throw new MaintenanceException("请选择普通文件夹形式的旧版数据目录。",
                "Select a regular folder containing legacy launcher data.",
                "請選擇一般資料夾形式的舊版資料目錄。");
        data = Path.TrimEndingDirectorySeparator(data);
        source = Path.TrimEndingDirectorySeparator(source);
        if (IsSameOrInside(source, data) || IsSameOrInside(data, source))
            throw new MaintenanceException("源文件夹和目标数据文件夹不能相同或互相包含。",
                "The source folder and the JimmCL data folder must be separate.",
                "來源資料夾和目標資料夾不能相同或互相包含。");
        EnsureNoReparseWithin(data, data);

        var plan = new ImportPlan { Source = source, Data = data };
        ReadPreferences(source, plan);
        ReadMedia(source, data, plan);
        MapPreferences(source, plan);
        return plan;
    }

    private static void ReadPreferences(string source, ImportPlan plan)
    {
        string ini = Path.Combine(source, "Setup.ini");
        if (!File.Exists(ini)) return;
        if (IsReparsePoint(ini))
            throw new MaintenanceException("不支持符号链接形式的设置文件。",
                "Linked settings files are not supported.", "不支援符號連結形式的設定檔。");
        if (new FileInfo(ini).Length > MaxPreferenceFile)
            throw new MaintenanceException("旧版设置文件过大，已停止导入。",
                "The legacy settings file is too large to import.", "舊版設定檔過大，已停止匯入。");
        string? folderSelect = null, folderList = null, versionSelect = null;
        string? javaSelect = null;
        foreach (string line in File.ReadLines(ini))
        {
            int split = line.IndexOfAny([':', '=']);
            if (split < 1) continue;
            string key = line[..split].Trim();
            string value = line[(split + 1)..];
            if (key == "LaunchFolderSelect") folderSelect = value;
            else if (key == "LaunchFolders") folderList = value;
            else if (key == "LaunchVersionSelect") versionSelect = value.Trim();
            else if (key is "LaunchArgumentJavaSelect" or "JavaPath") javaSelect = value;
            if (!AllowedPreferences.Contains(key) || !IsSafePreferenceValue(key, value)) continue;
            if (key == "UiLauncherTheme" && int.TryParse(value.Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int theme) && theme is not (0 or 42))
                value = "42";
            plan.SafePreferences[key] = value;
        }
        plan.PreferenceKeys.AddRange(plan.SafePreferences.Keys.OrderBy(k => k, StringComparer.Ordinal));
        // Resolve game paths without copying the untrusted INI values into desktop settings.
        var program = Path.GetDirectoryName(source) ?? source;
        var appData = LegacyGameFolders.AppData(plan.Data);
        var prefs = plan.Preferences;
        prefs.IsolationMode = LegacyGameFolders.IsolationMode(plan.SafePreferences.GetValueOrDefault("LaunchArgumentIndieV2"),
            plan.SafePreferences.GetValueOrDefault("LaunchArgumentIndie"), versionSelect != null);
        if (LegacyGameFolders.Resolve(folderSelect, program, appData) is { } root)
        {
            prefs.Root = root;
            prefs.Version = LegacyGameFolders.SelectedVersion(root, versionSelect);
            plan.PreferenceKeys.Add("__RootCandidate");
        }
        foreach (var folder in LegacyGameFolders.Listed(folderList, program, appData))
            LegacyGameFolders.Add(prefs.Folders, folder);
        if (prefs.Folders.Count != 0) plan.PreferenceKeys.Add("__FolderCandidates");
        if (!string.IsNullOrWhiteSpace(javaSelect))
        {
            plan.JavaPathSource = javaSelect;
            plan.PreferenceKeys.Add("__JavaCandidate");
        }
    }

    private static bool IsSafePreferenceValue(string key, string value)
    {
        if (value.Length > 1024 || value.IndexOfAny(['\r', '\n', '\0']) >= 0) return false;
        string trimmed = value.Trim();
        if (BooleanPreferences.Contains(key)) return bool.TryParse(trimmed, out _);
        if (IntegerPreferences.Contains(key))
            return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
        if (key is "UiPresentationLanguage")
            return trimmed is "system" or "zh-CN" or "zh-TW" or "en-US";
        if (key is "UiPresentationRegion")
            return trimmed is "system" or "zh-CN" or "zh-TW" or "en-US" or "en-GB";
        if (key is "UiGlobalFont" or "UiMotdFont")
            return trimmed.Length <= 128 && !value.Any(char.IsControl);
        if (key is "UiLogoText" or "LaunchArgumentTitle" or "LaunchArgumentInfo")
            return value.Length <= 512 && !value.Any(char.IsControl);
        return value.Length <= 256 && !value.Any(char.IsControl);
    }

    private static void ReadMedia(string source, string data, ImportPlan plan)
    {
        long totalBytes = 0;
        var imageCandidates = new List<(string Relative, string Destination)>();
        var folders = new[] { "Pictures", "Musics" };
        foreach (string folderName in folders)
        {
            string root = Path.Combine(source, folderName);
            if (!Directory.Exists(root)) continue;
            if (IsReparsePoint(root))
            {
                plan.PlannedRejected++;
                continue;
            }
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                if (IsReparsePoint(current))
                {
                    plan.PlannedRejected++;
                    continue;
                }
                foreach (string child in Directory.EnumerateDirectories(current))
                {
                    if (IsReparsePoint(child)) plan.PlannedRejected++;
                    else pending.Push(child);
                }
                foreach (string file in Directory.EnumerateFiles(current))
                {
                    if (IsReparsePoint(file))
                    {
                        plan.PlannedRejected++;
                        continue;
                    }
                    string extension = Path.GetExtension(file);
                    bool image = folderName == "Pictures" && ImageExtensions.Contains(extension);
                    bool audio = folderName == "Musics" && AudioExtensions.Contains(extension);
                    if (!image && !audio)
                    {
                        plan.PlannedRejected++;
                        continue;
                    }
                    long length;
                    try { length = new FileInfo(file).Length; }
                    catch (IOException)
                    {
                        plan.PlannedRejected++;
                        continue;
                    }
                    if (length > MaxMediaFile || totalBytes > MaxTotalImport - length ||
                        plan.Copies.Count >= MaxImportFiles)
                    {
                        plan.PlannedRejected++;
                        continue;
                    }
                    totalBytes += length;
                    string relative = Path.GetRelativePath(source, file);
                    string destination = Path.Combine(data, relative);
                    if (File.Exists(destination) || Directory.Exists(destination))
                    {
                        plan.PlannedPreserved++;
                    }
                    else
                    {
                        plan.Copies.Add(new CopyItem { Source = file, Destination = destination, Relative = relative });
                    }
                    if (image) imageCandidates.Add((relative, destination));
                }
            }
        }

        foreach (string name in RootImportFiles)
        {
            string file = Path.Combine(source, name);
            if (!File.Exists(file)) continue;
            if (IsReparsePoint(file))
            {
                plan.PlannedRejected++;
                continue;
            }
            long limit = name == "Logo.png" ? 64L * 1024 * 1024 : 8L * 1024 * 1024;
            long length;
            try { length = new FileInfo(file).Length; }
            catch (IOException)
            {
                plan.PlannedRejected++;
                continue;
            }
            if (length > limit || totalBytes > MaxTotalImport - length || plan.Copies.Count >= MaxImportFiles)
            {
                plan.PlannedRejected++;
                continue;
            }
            totalBytes += length;
            string destination = Path.Combine(data, name);
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                plan.PlannedPreserved++;
            }
            else
            {
                plan.Copies.Add(new CopyItem { Source = file, Destination = destination, Relative = name });
            }
        }

        plan.Copies.Sort((a, b) => string.Compare(a.Relative, b.Relative, StringComparison.OrdinalIgnoreCase));
        if (imageCandidates.Count > 0)
        {
            var first = imageCandidates.OrderBy(x => x.Relative, StringComparer.OrdinalIgnoreCase).First();
            plan.Preferences.Background = first.Destination;
        }
    }

    private static void MapPreferences(string source, ImportPlan plan)
    {
        var prefs = plan.Preferences;
        string? Get(string key) => plan.SafePreferences.TryGetValue(key, out var value) ? value.Trim() : null;

        string? language = Get("UiPresentationLanguage");
        if (language is "zh-CN" or "zh-TW" or "en-US") prefs.Language = language;
        string? region = Get("UiPresentationRegion");
        if (region is "zh-CN" or "zh-TW" or "en-US" or "en-GB") prefs.Region = region;
        if (Get("UiGlobalFont") is { } font) prefs.Font = font;
        if (Get("UiMotdFont") is { } motdFont) prefs.MotdFont = motdFont;
        if (bool.TryParse(Get("UiLauncherLogo"), out bool showLogo)) prefs.ShowStartupLogo = showLogo;

        if (Get("UiLauncherTheme") is { } themeText &&
            int.TryParse(themeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int theme))
        {
            if (theme is 0 or 42) prefs.ThemeValue = theme;
            else
            {
                prefs.ThemeValue = 42;
                prefs.Notes.Add("themeFallback");
            }
        }

        if (Get("LaunchRamCustom") is { } ramText &&
            int.TryParse(ramText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ramSlider) &&
            !(Get("LaunchRamType") is "0"))
        {
            double gb = ramSlider switch
            {
                <= 12 => ramSlider * 0.1 + 0.3,
                <= 25 => (ramSlider - 12) * 0.5 + 1.5,
                <= 33 => (ramSlider - 25) + 8,
                _ => (ramSlider - 33) * 2 + 16
            };
            prefs.MemoryMb = Math.Clamp((int)Math.Round(gb * 1024), 512, 1048576);
        }

        string programFolder = Path.GetDirectoryName(source) ?? source;
        if (ResolveLegacyPath(plan.JavaPathSource, programFolder) is { } java &&
            (File.Exists(java) || Directory.Exists(java)))
            prefs.JavaPath = java;
    }

    private static string? ResolveLegacyPath(string? value, string programFolder)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string raw = value.Trim();
        if (raw.StartsWith('$')) raw = Path.Combine(programFolder, raw[1..].TrimStart('\\', '/'));
        else if (!Path.IsPathFullyQualified(raw)) return null;
        try
        {
            string full = Path.GetFullPath(raw);
            if (IsReparsePoint(full)) return null;
            return Path.TrimEndingDirectorySeparator(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return null;
        }
    }

    public static PreferenceChanges ApplyPreferences(DesktopContext context, ImportedPreferences imported,
        bool preserveExisting, bool apply)
    {
        var changes = new PreferenceChanges();
        var settings = context.Settings;

        void SetString(string name, string? value, string current, string defaultValue, Action<string> setter)
        {
            if (value is null) return;
            if (preserveExisting && !string.Equals(current, defaultValue, StringComparison.Ordinal))
            {
                changes.Preserved.Add(name);
                return;
            }
            if (apply && !string.Equals(current, value, StringComparison.Ordinal)) setter(value);
            changes.Applied.Add(name);
            if (apply && !string.Equals(current, value, StringComparison.Ordinal)) changes.SaveNeeded = true;
        }

        SetString("Language", imported.Language, settings.Language, "", v => settings.Language = v);
        SetString("Region", imported.Region, settings.Region, "", v => settings.Region = v);
        SetString("Font", imported.Font, settings.Font, "", v => settings.Font = v);
        SetString("MotdFont", imported.MotdFont, settings.MotdFont, "", v => settings.MotdFont = v);

        if (imported.ThemeValue is int theme)
        {
            if (preserveExisting && settings.Theme == 0)
            {
                changes.Preserved.Add("Theme");
            }
            else
            {
                int normalized = theme is 0 or 42 ? theme : 42;
                if (apply && settings.Theme != normalized)
                {
                    settings.Theme = normalized;
                    changes.SaveNeeded = true;
                }
                changes.Applied.Add("Theme");
            }
        }
        else if (apply && settings.Theme is not (0 or 42))
        {
            settings.Theme = 42;
            changes.SaveNeeded = true;
            changes.Applied.Add("Theme");
        }

        if (imported.ShowStartupLogo is bool showLogo)
        {
            const string key = nameof(DesktopSettings.ShowStartupLogo);
            if (preserveExisting && !settings.ShowStartupLogo)
                changes.Preserved.Add(key);
            else
            {
                if (apply && settings.ShowStartupLogo != showLogo)
                {
                    settings.ShowStartupLogo = showLogo;
                    changes.SaveNeeded = true;
                }
                changes.Applied.Add(key);
            }
        }

        if (imported.MemoryMb is int memory)
        {
            int normalized = Math.Clamp(memory, 512, 1048576);
            if (preserveExisting && settings.MemoryMb != 4096)
            {
                changes.Preserved.Add("MemoryMb");
            }
            else
            {
                if (apply && settings.MemoryMb != normalized)
                {
                    settings.MemoryMb = normalized;
                    changes.SaveNeeded = true;
                }
                changes.Applied.Add("MemoryMb");
            }
        }

        if (imported.IsolationMode is int mode)
        {
            if (preserveExisting && (settings.IsolationMode.HasValue || !settings.Isolate))
            {
                changes.Preserved.Add("Isolate");
            }
            else
            {
                if (apply && (settings.IsolationMode != mode || settings.Isolate != (mode == 4)))
                {
                    settings.IsolationMode = mode;
                    settings.Isolate = mode == 4;
                    changes.SaveNeeded = true;
                }
                changes.Applied.Add("Isolate");
            }
        }

        if (imported.JavaPath is { } javaPath)
        {
            bool isDefault = string.IsNullOrWhiteSpace(settings.JavaPath);
            if (preserveExisting && !isDefault)
            {
                changes.Preserved.Add("JavaPath");
            }
            else
            {
                if (apply && !string.Equals(settings.JavaPath, javaPath, StringComparison.Ordinal))
                {
                    settings.JavaPath = javaPath;
                    changes.SaveNeeded = true;
                }
                changes.Applied.Add("JavaPath");
            }
        }

        if (apply)
            foreach (string folder in imported.Folders)
                if (Directory.Exists(folder) && LegacyGameFolders.Add(settings.Folders, folder))
                    changes.SaveNeeded = true;

        if (imported.Root is { } root)
        {
            if (apply && LegacyGameFolders.Add(settings.Folders, root)) changes.SaveNeeded = true;
            bool isDefault = IsDefaultRoot(context) && string.IsNullOrEmpty(settings.Version);
            if (preserveExisting && !isDefault)
            {
                changes.Preserved.Add("Root");
            }
            else
            {
                string version = imported.Version ?? "";
                if (apply && (!string.Equals(settings.Root, root, PathCompare) || settings.Version != version))
                {
                    settings.Root = root;
                    settings.Version = version;
                    changes.SaveNeeded = true;
                }
                changes.Applied.Add("Root");
            }
        }

        if (imported.Background is { } background)
        {
            bool isDefault = string.IsNullOrWhiteSpace(settings.Background);
            if (preserveExisting && !isDefault)
            {
                changes.Preserved.Add("Background");
            }
            else
            {
                if (apply && !string.Equals(settings.Background, background, StringComparison.Ordinal))
                {
                    settings.Background = background;
                    changes.SaveNeeded = true;
                }
                changes.Applied.Add("Background");
            }
        }
        return changes;
    }

    private static bool IsDefaultRoot(DesktopContext context)
    {
        string current = context.Settings.Root;
        if (string.IsNullOrWhiteSpace(current)) return true;
        try
        {
            string fallback = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(context.Data, ".minecraft")));
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(current)), fallback, PathCompare);
        }
        catch
        {
            return false;
        }
    }

    public static CopyResult ApplyCopies(ImportPlan plan, bool preview)
    {
        var result = new CopyResult
        {
            Preserved = plan.PlannedPreserved,
            Rejected = plan.PlannedRejected
        };
        if (preview)
        {
            result.Copied = plan.Copies.Count;
            return result;
        }

        foreach (var item in plan.Copies)
        {
            if (!IsInside(item.Destination, plan.Data))
            {
                result.Rejected++;
                result.Errors.Add(item.Relative);
                continue;
            }
            if (File.Exists(item.Destination) || Directory.Exists(item.Destination))
            {
                result.Preserved++;
                continue;
            }
            if (!File.Exists(item.Source) || IsReparsePoint(item.Source))
            {
                result.Rejected++;
                continue;
            }
            try
            {
                EnsureNoReparseWithin(item.Destination, plan.Data);
                string? parent = Path.GetDirectoryName(item.Destination);
                if (parent is not null) Directory.CreateDirectory(parent);
                File.Copy(item.Source, item.Destination, false);
                result.Copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Rejected++;
                result.Errors.Add($"{item.Relative}: {ex.Message}");
            }
        }
        return result;
    }

    private static bool IsSameOrInside(string path, string parent)
    {
        string child = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        if (string.Equals(child, root, PathCompare)) return true;
        return IsInside(child, root);
    }

    private static bool IsInside(string path, string root)
    {
        string child = Path.GetFullPath(path);
        string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string prefix = parent.EndsWith(Path.DirectorySeparatorChar) ? parent : parent + Path.DirectorySeparatorChar;
        return child.StartsWith(prefix, PathCompare);
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
}
