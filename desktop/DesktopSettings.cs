using System.Globalization;
using System.Text.Json;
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
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, IgnoreReadOnlyProperties = true };
    static string DefaultDataFolder()
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var parent = OperatingSystem.IsMacOS() ? Path.Combine(user, "Library", "Application Support")
            : OperatingSystem.IsLinux() ? (Environment.GetEnvironmentVariable("XDG_DATA_HOME") is string x && Path.IsPathFullyQualified(x)
                ? x : Path.Combine(user, ".local", "share"))
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(parent, "JimmCL", "Desktop");
    }

    internal static string DataFolder() => Directory.CreateDirectory(DefaultDataFolder()).FullName;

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

    internal static DesktopSettings Load(string data)
    {
        var path = Path.Combine(data, "desktop.json");
        // Earlier desktop builds only supported a manual heap. Missing AutoMemory
        // on an existing profile must keep that value, even when it was 4096.
        DesktopSettings settings = new() { AutoMemory = true };
        bool fresh = false;
        try
        {
            var bytes = File.ReadAllBytes(path);
            try { settings = JsonSerializer.Deserialize<DesktopSettings>(bytes, Options) ?? throw new JsonException(); }
            catch (JsonException) { File.Move(path, path + "." + DateTime.UtcNow.Ticks + ".invalid"); }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { fresh = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { settings.UnreadableProfile = true; }
        settings.RepairLoadedValues();
        if (!settings.UnreadableProfile && !settings.LegacyFoldersScanned && ProgramFolder(data) is { } program)
            Maintenance.LegacyGameFolders.Upgrade(settings, data, program, fresh);
        settings.Normalize(data);
        return settings;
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

    internal static void Save(string data, DesktopSettings settings)
    {
        if (settings.UnreadableProfile) throw new IOException("The existing settings could not be read.");
        settings.Normalize(data);
        Write(Path.Combine(data, "desktop.json"), JsonSerializer.SerializeToUtf8Bytes(settings, Options));
    }
}
