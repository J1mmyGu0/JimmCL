using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace JimmCL.Desktop;

public sealed record ExternalLogin(string Server)
{
    // The blank selection keeps the external tab active without implying a destination.
    internal static readonly ExternalLogin Unconfigured = new("");
    internal static readonly ExternalLogin LittleSkin = new("https://littleskin.cn/api/yggdrasil/");
}

// Legacy previews stored only the URL. A dropped service is a remembered
// choice, whereas a service pinned in version settings is mandatory.
public enum VersionLoginMode { Legacy, Fixed, External, Standard }

public sealed class InstanceSettings
{
    public string Name { get; set; } = "";
    public bool Favorite { get; set; }
    public bool? Isolate { get; set; }
    public string JavaPath { get; set; } = "";
    public int MemoryMb { get; set; }
    public string Jvm { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string Server { get; set; } = "";
    public ExternalLogin? LoginProvider { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public VersionLoginMode LoginMode { get; set; }
    internal bool SwitchableProvider => LoginProvider != null &&
        (LoginMode is VersionLoginMode.External or VersionLoginMode.Standard ||
         LoginMode == VersionLoginMode.Legacy && LoginProvider == ExternalLogin.LittleSkin);
    public int Width { get; set; } = 960;
    public int Height { get; set; } = 540;
    public int? WindowMode { get; set; }
    public bool FullScreen { get; set; }
}
public sealed record SavedMicrosoftProfile(string Issuer, string Credential, string Name)
{
    public override string ToString() => Name;
}

public sealed record WindowShapeOptions
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? RoundedLayout { get; set; }
    public int? CornerRadius { get; set; }
    public bool FloatingSidebar { get; set; }
}

public sealed partial class DesktopSettings
{
    public const int CurrentSchemaVersion = 2;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    // Forward compatibility: a config written by a newer build may contain fields
    // this build does not know yet. Keep them untouched when saving known fields.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
    public string Root { get; set; } = "";
    public string Version { get; set; } = "";
    public List<string> Folders { get; set; } = [];
    public bool LegacyFoldersScanned { get; set; }
    public Dictionary<string, InstanceSettings> Instances { get; set; } = [];
    public string Language { get; set; } = "";
    public string Region { get; set; } = "";
    public string Font { get; set; } = "";
    public string MotdFont { get; set; } = "";
    public int Theme { get; set; } = 42;
    public bool TwoColumnHome { get; set; }
    public bool RoundedLayout { get; set; }
    public int LayoutRadius { get; set; } = 18;
    public WindowShapeOptions WindowShape { get; set; } = new();
    public bool Animations { get; set; } = true;
    public bool ShowStartupLogo { get; set; } = true;
    public bool SaveStartupLog { get; set; }
    public bool Compact { get; set; }
    public HashSet<string> CollapsedSidebars { get; set; } = [];
    public string LinkPlayerName { get; set; } = "";
    public bool? PreferMicrosoft { get; set; }
    public bool PreferProvider { get; set; }
    public ExternalLogin? LastProvider { get; set; }
    public string ProfileSkin { get; set; } = "";
    public List<string> OfflineNames { get; set; } = [];
    public string CacheDownloadFolder { get; set; } = "";
    public bool HideRooms { get; set; }
    public bool HideServers { get; set; }
    public bool DesktopFriendNotifications { get; set; } = true;
    public string Background { get; set; } = "";
    public string JavaPath { get; set; } = "";
    public int? IsolationMode { get; set; }
    public int? VisibilityMode { get; set; }
    public string Jvm { get; set; } = "";
    public string Arguments { get; set; } = "";
    public int WindowMode { get; set; }
    public int DownloadThreads { get; set; } = 64;
    public int DownloadSpeed { get; set; } = 42;
    public int DownloadSource { get; set; } = 1;
    public int VersionSource { get; set; } = 1;
    // WPF Settings.vb:107-108 defaults a fresh game window to 854x480.
    public int LaunchWidth { get; set; } = 854;
    public int LaunchHeight { get; set; } = 480;
    public bool Isolate { get; set; } = true;
    public int MemoryMb { get; set; } = 4096;
    public string OfflineName { get; set; } = "Player";
    public string OfflineSkinPath { get; set; } = "";
    public bool Microsoft { get; set; }
    public string ProfileIssuer { get; set; } = "";
    public string ProfileName { get; set; } = "";
    public string ProfileUuid { get; set; } = "";
    public string ProfileCredential { get; set; } = "";
    public List<SavedMicrosoftProfile> MicrosoftProfiles { get; set; } = [];
    public int UpdateSource { get; set; }
    public int UpdateMode { get; set; }
    public bool HideDuringPlay { get; set; }
    // Never replace an unreadable profile with the defaults used for this session.
    internal bool UnreadableProfile { get; set; }
    [JsonIgnore] internal string? LoadedSettingsJson { get; set; }
    [JsonIgnore] internal string? LoadedSharedJson { get; set; }
    [JsonIgnore] internal string? LoadedUserJson { get; set; }
    static readonly CultureInfo SystemUiCulture = CultureInfo.CurrentUICulture;
    public string LauncherLanguage => Language is "en-US" or "zh-CN" or "zh-TW" ? Language :
        ResolveSystemLanguage(SystemUiCulture);
    static string ResolveSystemLanguage(CultureInfo culture)
    {
        string name = culture.Name;
        if (!name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "en-US";
        return name.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name is "zh-TW" or "zh-HK" or "zh-MO" or "zh-CHT" ? "zh-TW" : "zh-CN";
    }
    internal void RepairLoadedValues()
    {
        if (SchemaVersion <= 0) SchemaVersion = CurrentSchemaVersion;
        // JSON nulls can override non-nullable property initializers. Only
        // inspect collections when loading, not on every debounced save.
        Folders ??= [];
        Folders.RemoveAll(folder => string.IsNullOrWhiteSpace(folder) || folder.Contains('\0'));
        OfflineNames ??= [];
        OfflineNames.RemoveAll(string.IsNullOrEmpty);
        HiddenPages ??= [];
        HiddenPages.RemoveWhere(string.IsNullOrEmpty);
        Instances ??= [];
        foreach (var (key, instance) in Instances)
        {
            if (instance == null) { Instances[key] = new(); continue; }
            instance.Name ??= "";
            instance.JavaPath ??= "";
            instance.Jvm ??= "";
            instance.Arguments ??= "";
            instance.Server ??= "";
        }
        Language ??= "";
        Region ??= "";
        Font ??= "";
        MotdFont ??= "";
        LinkPlayerName ??= "";
        ProfileSkin ??= "";
        CacheDownloadFolder ??= "";
        Background ??= "";
        JavaPath ??= "";
        Jvm ??= "";
        Arguments ??= "";
        OfflineName ??= "Player";
        OfflineSkinPath ??= "";
        ProfileName ??= "";
        ProfileIssuer ??= "";
        ProfileUuid ??= "";
        ProfileCredential ??= "";
        if (ProfileCredential.Length != 0)
        {
            if (Guid.TryParseExact(ProfileCredential, "N", out var credential))
                ProfileCredential = credential.ToString("N");
            else Microsoft = false;
        }
        MicrosoftProfiles ??= [];
        MicrosoftProfiles.RemoveAll(profile => profile is null || string.IsNullOrWhiteSpace(profile.Name) ||
            string.IsNullOrWhiteSpace(profile.Issuer) ||
            (profile.Credential != "" && !Guid.TryParseExact(profile.Credential, "N", out _)));
        LogoText ??= "";
        LogoImage ??= "";
        HomeUrl ??= "";
        RepairHomeCards();
        LastRelease ??= "";
        LastSnapshot ??= "";
    }

    internal void CopyFrom(DesktopSettings source)
    {
        foreach (var property in typeof(DesktopSettings).GetProperties(
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0) continue;
            property.SetValue(this, property.GetValue(source));
        }
    }

    public void Normalize(string data)
    {
        CollapsedSidebars ??= [];
        Theme = Theme == 0 ? 0 : 42;
        LayoutRadius = Math.Clamp(LayoutRadius,0,32);
        WindowShape ??= new();
        if (WindowShape.CornerRadius is < 0 or > 32) WindowShape.CornerRadius = null;
        DownloadThreads = Math.Clamp(DownloadThreads, 1, 256);
        DownloadSpeed = Math.Clamp(DownloadSpeed, 0, 42);
        if (DownloadSource is < 0 or > 2) DownloadSource = 1;
        if (VersionSource is < 0 or > 2) VersionSource = 1;
        if (WindowMode is < 0 or > 3) WindowMode = 0;
        if (GamePriority is < 0 or > 2) GamePriority = 1;
        GameTitle ??= "";
        GameInfo ??= "JimmCL";
        if (UpdateSource is < 0 or > 2) UpdateSource = 0;
        if (UpdateMode is < 0 or > 2) UpdateMode = 0;
        // A syntactically valid path can be on an unmounted external volume.
        // Keep its identity even when Directory.Exists returns false.
        try
        {
            Root = !string.IsNullOrWhiteSpace(Root) && Path.IsPathFullyQualified(Root)
                ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(Root))
                : Path.Combine(data, ".minecraft");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Root = Path.Combine(data, ".minecraft");
        }
        Folders ??= [];
        if (!Folders.Contains(Root)) Folders.Add(Root);
        Version ??= "";
        if (Version is "." or ".." || Version.IndexOfAny(['/', '\\', ':', '\0']) >= 0) Version = "";
        MemoryMb = Math.Clamp(MemoryMb, 512, 1048576);
    }
}
internal static class LocalState
{
    internal static readonly JsonSerializerOptions Options = new() { WriteIndented = true, IgnoreReadOnlyProperties = true };
    internal static string DefaultDataFolder()
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var parent = OperatingSystem.IsMacOS() ? Path.Combine(user, "Library", "Application Support")
            : OperatingSystem.IsLinux() ? (Environment.GetEnvironmentVariable("XDG_DATA_HOME") is string x && Path.IsPathFullyQualified(x)
                ? x : Path.Combine(user, ".local", "share"))
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(parent, "JimmCL", "Desktop");
    }

    internal static string? ActiveDataDirectory { get; set; }
    internal static string DataFolder() => Directory.CreateDirectory(ActiveDataDirectory ?? DefaultDataFolder()).FullName;

    // The single-file Windows host points AppContext.BaseDirectory at its extraction cache.
    // Never discover a user's launcher or game folders from a test host or isolated profile.
    internal static string? ProgramFolder(string data)
    {
        if (System.Reflection.Assembly.GetEntryAssembly() != typeof(LocalState).Assembly ||
            Environment.ProcessPath is not { } process ||
            Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ||
            !Path.TrimEndingDirectorySeparator(data).Equals(DefaultDataFolder(),
                OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
            return null;
        return Path.GetDirectoryName(process);
    }

    internal static DesktopSettings Load(string data) => Load(data, ConfigStorageMode.User);

    internal static DesktopSettings Load(string data, ConfigStorageMode mode, string? sharedDirectory = null) =>
        mode == ConfigStorageMode.Machine ? LoadMachine(data, sharedDirectory) : LoadFull(data);

    static bool TryReadSettings(string path, bool archiveInvalid, out DesktopSettings settings, out bool fresh,
        out string? loadedJson)
    {
        // Earlier desktop builds only supported a manual heap. Missing AutoMemory
        // on an existing profile must keep that value, even when it was 4096.
        settings = new() { AutoMemory = true };
        fresh = false;
        loadedJson = null;
        if (Directory.Exists(path))
        {
            settings.UnreadableProfile = true;
            return false;
        }
        if (!File.Exists(path)) { fresh = true; return true; }
        byte[] raw;
        try { raw = File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            fresh = true;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            settings.UnreadableProfile = true;
            return false;
        }
        try
        {
            settings = JsonSerializer.Deserialize<DesktopSettings>(raw, Options) ?? throw new JsonException();
            using var parsed = JsonDocument.Parse(raw);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("The settings root is not an object.");
            if (parsed.RootElement.TryGetProperty("SchemaVersion", out var version) &&
                version.TryGetInt32(out int number) && number > DesktopSettings.CurrentSchemaVersion)
                settings.UnreadableProfile = true;
            loadedJson = ConfigDocument.ParseObject(raw).ToJsonString();
            return true;
        }
        catch (JsonException)
        {
            if (!archiveInvalid)
            {
                settings = new() { AutoMemory = true, UnreadableProfile = true };
                return false;
            }
            try { File.Move(path, path + "." + DateTime.UtcNow.Ticks + ".invalid"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                settings = new() { AutoMemory = true, UnreadableProfile = true };
                return false;
            }
            settings = new() { AutoMemory = true };
            fresh = true;
            return true;
        }
    }

    static DesktopSettings LoadFull(string data)
    {
        string path = Path.Combine(data, "desktop.json");
        TryReadSettings(path, archiveInvalid: true, out var settings, out bool fresh, out string? loadedJson);
        settings.RepairLoadedValues();
        if (!settings.UnreadableProfile && !settings.LegacyFoldersScanned && ProgramFolder(data) is { } program)
            Maintenance.LegacyGameFolders.Upgrade(settings, data, program, fresh);
        settings.Normalize(data);
        settings.LoadedSettingsJson = loadedJson ?? Snapshot(settings);
        settings.LoadedSharedJson = null;
        settings.LoadedUserJson = null;
        return settings;
    }

    // Machine-wide mode keeps non-sensitive preferences in the shared document
    // and identity/credential indexes in a per-user overlay. The private full
    // desktop.json is only a backwards-compatible source for the first entry
    // into this mode; it is not consulted for shared values once the machine
    // document exists.
    static DesktopSettings LoadMachine(string data, string? sharedDirectory)
    {
        string sharedPath = ConfigStorage.Layout(ConfigStorageMode.Machine, data, machineDirectory: sharedDirectory)
            .SharedSettingsPath;
        string overlayPath = Path.Combine(data, "desktop.user.json");
        string privatePath = Path.Combine(data, "desktop.json");
        DesktopSettings settings = new() { AutoMemory = true };
        bool fresh = false;
        bool baseFromShared = false;
        bool sharedLoaded = false;
        if (File.Exists(sharedPath))
        {
            TryReadSettings(sharedPath, archiveInvalid: false, out settings, out _, out string? sharedRaw);
            baseFromShared = !settings.UnreadableProfile;
            sharedLoaded = baseFromShared;
            if (sharedLoaded) settings.LoadedSharedJson = sharedRaw;
        }
        else if (File.Exists(privatePath))
        {
            TryReadSettings(privatePath, archiveInvalid: false, out settings, out fresh, out _);
        }
        else fresh = true;
        bool userLoaded = false;
        if (!settings.UnreadableProfile)
        {
            if (File.Exists(overlayPath))
            {
                if (TryReadSettings(overlayPath, archiveInvalid: false, out var overlay, out _, out string? overlayRaw) &&
                    !overlay.UnreadableProfile)
                {
                    CopyFields(settings, overlay, ConfigStorage.IsUserField);
                    MergeAdditionalData(settings, overlay);
                    userLoaded = true;
                    settings.LoadedUserJson = overlayRaw;
                }
                else settings.UnreadableProfile = true;
            }
            else if (baseFromShared && File.Exists(privatePath) &&
                     TryReadSettings(privatePath, archiveInvalid: false, out var legacyProfile, out _, out _) &&
                     !legacyProfile.UnreadableProfile)
            {
                // First entry into machine mode: migrate only this user's
                // identity fields from the previous full private document.
                CopyFields(settings, legacyProfile, ConfigStorage.IsUserField);
                MergeAdditionalData(settings, legacyProfile);
            }
        }
        settings.RepairLoadedValues();
        if (!settings.UnreadableProfile && !settings.LegacyFoldersScanned && ProgramFolder(data) is { } program)
            Maintenance.LegacyGameFolders.Upgrade(settings, data, program, fresh);
        settings.Normalize(data);
        settings.LoadedSettingsJson = null;
        if (!sharedLoaded) settings.LoadedSharedJson = null;
        if (!userLoaded) settings.LoadedUserJson = null;
        return settings;
    }

    static void CopyFields(DesktopSettings target, DesktopSettings source, Func<string, bool> include)
    {
        foreach (var property in typeof(DesktopSettings).GetProperties(
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0 ||
                !include(property.Name)) continue;
            property.SetValue(target, property.GetValue(source));
        }
    }

    static void MergeAdditionalData(DesktopSettings target, DesktopSettings source)
    {
        if (source.AdditionalData is null) return;
        target.AdditionalData ??= new(StringComparer.Ordinal);
        foreach (var pair in source.AdditionalData) target.AdditionalData[pair.Key] = pair.Value.Clone();
    }

    internal static void Write(string path, byte[] contents)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(contents, 0, contents.Length);
            }
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, path, true);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    internal static SettingsSaveResult Save(string data, DesktopSettings settings) =>
        Save(data, settings, ConfigStorageMode.User, null);

    internal static SettingsSaveResult Save(string data, DesktopSettings settings,
        ConfigStorageMode mode, string? sharedDirectory = null)
    {
        if (settings.UnreadableProfile) throw new IOException("The existing settings could not be read.");
        settings.Normalize(data);
        string userPath = Path.Combine(data, "desktop.json");
        string? userOverlayPath = mode == ConfigStorageMode.Machine ? Path.Combine(data, "desktop.user.json") : null;
        ConfigStorageLayout? layout = mode == ConfigStorageMode.Machine
            ? ConfigStorage.Layout(mode, data, machineDirectory: sharedDirectory)
            : null;
        string[] files = layout is null ? [userPath] : [layout.SharedSettingsPath, userOverlayPath!];
        using var locks = LockSet.Acquire(files);
        var conflicts = new List<string>();
        var backups = new List<string>();
        bool unsupported = false;
        if (layout is not null)
        {
            SaveShared(layout.SharedSettingsPath, data, settings, conflicts, backups, ref unsupported);
            if (unsupported)
                return new SettingsSaveResult { UnsupportedSchema = true, Conflicts = conflicts, ConflictBackups = backups };
            SaveUserOverlay(userOverlayPath!, data, settings, conflicts, backups, ref unsupported);
            if (unsupported)
                return new SettingsSaveResult { UnsupportedSchema = true, Conflicts = conflicts, ConflictBackups = backups };
        }
        else
        {
            SaveFull(userPath, data, settings, conflicts, backups, ref unsupported);
            if (unsupported)
                return new SettingsSaveResult { UnsupportedSchema = true };
        }
        return new SettingsSaveResult
        {
            Saved = !unsupported,
            UnsupportedSchema = unsupported,
            Conflicts = conflicts,
            ConflictBackups = backups,
        };
    }

    static void SaveFull(string path, string data, DesktopSettings settings,
        List<string> conflicts, List<string> backups, ref bool unsupported)
    {
        settings.Normalize(data);
        var ours = SettingsNode(settings);
        if (!MergeFile(path, settings.LoadedSettingsJson, ours, out var merged, conflicts, backups, ref unsupported))
            return;
        if (!JsonNode.DeepEquals(merged, ours))
        {
            var next = JsonSerializer.Deserialize<DesktopSettings>(SerializeNode(merged), Options) ?? new DesktopSettings();
            next.Normalize(data);
            settings.CopyFrom(next);
        }
        settings.Normalize(data);
        byte[] bytesToWrite = JsonSerializer.SerializeToUtf8Bytes(settings, Options);
        Write(path, bytesToWrite);
        settings.LoadedSettingsJson = Encoding.UTF8.GetString(bytesToWrite);
    }

    static void SaveShared(string path, string data, DesktopSettings settings,
        List<string> conflicts, List<string> backups, ref bool unsupported)
    {
        settings.Normalize(data);
        var ours = ConfigStorage.SharedSettings(SettingsNode(settings));
        if (!MergeFile(path, settings.LoadedSharedJson, ours, out var merged, conflicts, backups, ref unsupported))
            return;
        if (!JsonNode.DeepEquals(merged, ours))
        {
            // The merged shared document lacks user fields; apply it onto a full
            // serialization of the private settings so account state stays intact.
            var full = SettingsNode(settings);
            foreach (var pair in merged) full[pair.Key] = pair.Value?.DeepClone();
            var next = JsonSerializer.Deserialize<DesktopSettings>(SerializeNode(full), Options) ?? new DesktopSettings();
            next.Normalize(data);
            settings.CopyFrom(next);
        }
        settings.Normalize(data);
        var finalShared = ConfigStorage.SharedSettings(SettingsNode(settings));
        byte[] bytesToWrite = SerializeNode(finalShared);
        Write(path, bytesToWrite);
        settings.LoadedSharedJson = Encoding.UTF8.GetString(bytesToWrite);
    }

    static void SaveUserOverlay(string path, string data, DesktopSettings settings,
        List<string> conflicts, List<string> backups, ref bool unsupported)
    {
        settings.Normalize(data);
        var ours = ConfigStorage.UserSettings(SettingsNode(settings));
        if (!MergeFile(path, settings.LoadedUserJson, ours, out var merged, conflicts, backups, ref unsupported))
            return;
        if (!JsonNode.DeepEquals(merged, ours))
        {
            var full = SettingsNode(settings);
            foreach (var pair in merged) full[pair.Key] = pair.Value?.DeepClone();
            var next = JsonSerializer.Deserialize<DesktopSettings>(SerializeNode(full), Options) ?? new DesktopSettings();
            next.Normalize(data);
            settings.CopyFrom(next);
        }
        settings.Normalize(data);
        var finalUser = ConfigStorage.UserSettings(SettingsNode(settings));
        byte[] bytesToWrite = SerializeNode(finalUser);
        Write(path, bytesToWrite);
        settings.LoadedUserJson = Encoding.UTF8.GetString(bytesToWrite);
    }

    static bool MergeFile(string path, string? baselineJson, JsonObject ours, out JsonObject merged,
        List<string> conflicts, List<string> backups, ref bool unsupported)
    {
        merged = ours;
        byte[]? disk = File.Exists(path) ? File.ReadAllBytes(path) : null;
        JsonObject? theirs = null;
        bool invalid = false;
        if (disk is not null)
        {
            try
            {
                theirs = ConfigDocument.ParseObject(disk);
                if (ConfigDocument.IsNewerSchema(theirs))
                {
                    unsupported = true;
                    return false;
                }
            }
            catch (JsonException)
            {
                invalid = true;
            }
        }
        // A caller that constructed a fresh settings object without loading
        // this document has no base to merge with. Preserve the established
        // API semantics (the newly supplied settings replace the document)
        // rather than treating old values as concurrent additions.
        if (baselineJson is null && disk is not null && !invalid)
        {
            merged = ours;
            return true;
        }
        JsonObject baseline = string.IsNullOrEmpty(baselineJson)
            ? new JsonObject() : ConfigDocument.ParseObject(Encoding.UTF8.GetBytes(baselineJson));
        if (theirs is null)
        {
            if (invalid)
                theirs = baselineJson is null ? new JsonObject() : (JsonObject)baseline.DeepClone();
            else if (disk is not null)
                theirs = new JsonObject();
            else if (baselineJson is null)
                theirs = new JsonObject();
            else
                theirs = (JsonObject)baseline.DeepClone();
        }
        int before = conflicts.Count;
        merged = ConfigDocument.Merge(baseline, ours, theirs, conflicts);
        if (disk is not null && (invalid || conflicts.Count != before))
        {
            string backup = path + ".conflict-" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) +
                "-" + Guid.NewGuid().ToString("N")[..6] + ".json";
            File.WriteAllBytes(backup, disk);
            backups.Add(backup);
        }
        return true;
    }

    static JsonObject SettingsNode(DesktopSettings settings) =>
        JsonSerializer.SerializeToNode(settings, Options) as JsonObject
        ?? throw new JsonException("The settings root is not an object.");

    static byte[] SerializeNode(JsonNode node) => JsonSerializer.SerializeToUtf8Bytes(node, Options);
    static string Snapshot(DesktopSettings settings) => Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(settings, Options));
    static string SnapshotShared(DesktopSettings settings) =>
        Encoding.UTF8.GetString(SerializeNode(ConfigStorage.SharedSettings(SettingsNode(settings))));
    static string SnapshotUser(DesktopSettings settings) =>
        Encoding.UTF8.GetString(SerializeNode(ConfigStorage.UserSettings(SettingsNode(settings))));

    sealed class LockSet : IDisposable
    {
        readonly List<FileStream> locks = [];

        internal static LockSet Acquire(IEnumerable<string> files)
        {
            var set = new LockSet();
            try
            {
                foreach (string file in files.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    string lockPath = file + ".lock";
                    FileStream? stream = null;
                    for (int attempt = 0; attempt < 80 && stream is null; attempt++)
                    {
                        try { stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                        catch (IOException) when (attempt < 79) { Thread.Sleep(25); }
                    }
                    if (stream is null) throw new IOException("Settings are being saved by another JimmCL process.");
                    set.locks.Add(stream);
                }
                return set;
            }
            catch
            {
                set.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            for (int i = locks.Count - 1; i >= 0; i--)
            {
                try { locks[i].Dispose(); } catch (IOException) { }
            }
            locks.Clear();
        }
    }
}
