using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop;

internal enum ConfigStorageMode
{
    User = 0,
    Portable = 1,
    Machine = 2,
}

internal sealed record ConfigStorageLayout(
    ConfigStorageMode Mode,
    string DataDirectory,
    string SharedDirectory,
    string SharedSettingsPath,
    string BootstrapPath);

internal sealed record StorageModeChange(ConfigStorageLayout Layout, bool Copied, bool DestinationHadSettings);

// The choice of storage mode must live outside every selectable data root, otherwise
// switching directories would lose the pointer to the next desktop.json. Only this
// tiny per-user record is kept in the conventional user location.
internal static class ConfigStorage
{
    internal const int BootstrapVersion = 1;
    internal const string IsolationVariable = "JIMMCL_DATA_DIR";
    internal const string BootstrapFileName = "storage-mode.json";

    // Identity, sign-in mode, skin and private library selection are never shared
    // between operating-system users. The remaining preferences are non-secret UI,
    // download and launch policy settings and may be shared machine-wide.
    internal static readonly HashSet<string> UserFields = new(StringComparer.Ordinal)
    {
        nameof(DesktopSettings.PreferMicrosoft),
        nameof(DesktopSettings.ProfileSkin),
        nameof(DesktopSettings.OfflineNames),
        nameof(DesktopSettings.LinkPlayerName),
        nameof(DesktopSettings.OfflineName),
        nameof(DesktopSettings.OfflineSkinPath),
        nameof(DesktopSettings.Microsoft),
        nameof(DesktopSettings.ProfileIssuer),
        nameof(DesktopSettings.ProfileName),
        nameof(DesktopSettings.ProfileUuid),
        nameof(DesktopSettings.ProfileCredential),
        nameof(DesktopSettings.MicrosoftProfiles),
    };

    static readonly Lazy<HashSet<string>> KnownFields = new(() =>
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in typeof(DesktopSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is not null ||
                property.GetCustomAttribute<System.Text.Json.Serialization.JsonExtensionDataAttribute>() is not null) continue;
            names.Add(property.Name);
        }
        names.Add(nameof(DesktopSettings.SchemaVersion));
        return names;
    });
    static readonly Lazy<HashSet<string>> SharedFields = new(() =>
        KnownFields.Value.Where(name => !UserFields.Contains(name)).ToHashSet(StringComparer.Ordinal));

    internal static string ExecutableDirectory =>
        Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? AppContext.BaseDirectory;

    internal static string UserRoot
    {
        get
        {
            var desktop = Path.TrimEndingDirectorySeparator(LocalState.DefaultDataFolder());
            return Directory.GetParent(desktop)?.FullName
                ?? throw new InvalidOperationException("The JimmCL user data directory has no parent.");
        }
    }

    internal static string BootstrapPath => Path.Combine(UserRoot, BootstrapFileName);

    internal static string PortableDirectory(string? executableDirectory = null) =>
        Path.Combine(executableDirectory ?? ExecutableDirectory, "JimmCL", "Desktop");

    internal static string MachineDirectory
    {
        get
        {
            if (OperatingSystem.IsMacOS()) return "/Library/Application Support/JimmCL/Desktop";
            if (OperatingSystem.IsLinux()) return "/var/lib/jimmcl/desktop";
            var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (string.IsNullOrWhiteSpace(common)) throw new IOException("The common application data directory is unavailable.");
            return Path.Combine(common, "JimmCL", "Desktop");
        }
    }

    internal static ConfigStorageLayout Layout(
        ConfigStorageMode mode,
        string? userDataDirectory = null,
        string? executableDirectory = null,
        string? machineDirectory = null,
        string? bootstrapDirectory = null)
    {
        string user = userDataDirectory ?? LocalState.DefaultDataFolder();
        string bootstrap = Path.Combine(bootstrapDirectory ?? UserRoot, BootstrapFileName);
        if (mode == ConfigStorageMode.Machine)
        {
            string machine = machineDirectory ?? MachineDirectory;
            return new(mode, user, machine, Path.Combine(machine, "desktop.json"), bootstrap);
        }
        string data = mode == ConfigStorageMode.Portable
            ? PortableDirectory(executableDirectory)
            : user;
        return new(mode, data, data, Path.Combine(data, "desktop.json"), bootstrap);
    }

    internal static string ModeName(ConfigStorageMode mode) => mode switch
    {
        ConfigStorageMode.Portable => "portable",
        ConfigStorageMode.Machine => "machine",
        _ => "user",
    };

    internal static ConfigStorageMode ReadBootstrapMode(string bootstrapPath)
    {
        if (!File.Exists(bootstrapPath)) return ConfigStorageMode.User;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(bootstrapPath));
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("mode", out var value) || value.ValueKind != JsonValueKind.String)
                return ConfigStorageMode.User;
            return value.GetString() switch
            {
                "portable" => ConfigStorageMode.Portable,
                "machine" => ConfigStorageMode.Machine,
                _ => ConfigStorageMode.User,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return ConfigStorageMode.User;
        }
    }

    internal static ConfigStorageMode ReadBootstrap() => ReadBootstrapMode(BootstrapPath);

    internal static void WriteBootstrapMode(ConfigStorageMode mode, string? path = null)
    {
        string target = path ?? BootstrapPath;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var payload = new JsonObject
        {
            ["version"] = BootstrapVersion,
            ["mode"] = ModeName(mode),
        };
        LocalState.Write(target, JsonSerializer.SerializeToUtf8Bytes(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    internal static string? ExplicitIsolationDirectory()
    {
        string? value = Environment.GetEnvironmentVariable(IsolationVariable);
        return !string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value) ? Path.GetFullPath(value) : null;
    }

    static void EnsureWritableDirectory(string directory)
    {
        Directory.CreateDirectory(directory);
        string probe = Path.Combine(directory, ".jimmcl-write-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        }
        finally
        {
            try { File.Delete(probe); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    static bool CopyMissingVaults(string from, string to)
    {
        if (!Directory.Exists(from)) return false;
        bool copied = false;
        foreach (string credential in Directory.EnumerateFiles(from, "vault-*.bin", SearchOption.TopDirectoryOnly))
        {
            string destination = Path.Combine(to, Path.GetFileName(credential));
            if (File.Exists(destination)) continue;
            File.Copy(credential, destination, overwrite: false);
            copied = true;
        }
        return copied;
    }

    internal static StorageModeChange SwitchMode(ConfigStorageMode mode, string sourceDirectory,
        DesktopSettings settings, ConfigStorageLayout? targetLayout = null)
    {
        ConfigStorageLayout target = targetLayout ?? Layout(mode);
        bool destinationHad = mode == ConfigStorageMode.Machine
            ? File.Exists(target.SharedSettingsPath)
            : File.Exists(Path.Combine(target.DataDirectory, "desktop.json"));
        bool copied = false;
        if (mode == ConfigStorageMode.Machine)
        {
            EnsureWritableDirectory(target.SharedDirectory);
            EnsureWritableDirectory(target.DataDirectory);
            bool sameData = string.Equals(Path.GetFullPath(sourceDirectory), Path.GetFullPath(target.DataDirectory),
                OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            if (!sameData && CopyMissingVaults(sourceDirectory, target.DataDirectory)) copied = true;
            var full = JsonSerializer.SerializeToNode(settings, LocalState.Options) as JsonObject
                ?? throw new JsonException("The settings root is not an object.");
            if (!File.Exists(target.SharedSettingsPath))
            {
                var shared = SharedSettings(full);
                LocalState.Write(target.SharedSettingsPath, JsonSerializer.SerializeToUtf8Bytes(shared, LocalState.Options));
                copied = true;
            }
            string overlay = Path.Combine(target.DataDirectory, "desktop.user.json");
            if (!File.Exists(overlay))
            {
                LocalState.Write(overlay, JsonSerializer.SerializeToUtf8Bytes(UserSettings(full), LocalState.Options));
                copied = true;
            }
        }
        else
        {
            EnsureWritableDirectory(target.DataDirectory);
            if (!string.Equals(Path.GetFullPath(sourceDirectory), Path.GetFullPath(target.DataDirectory),
                    OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
            {
                string targetSettings = Path.Combine(target.DataDirectory, "desktop.json");
                // The in-memory settings include shared and private fields as last
                // loaded, so they are the authoritative current snapshot even when
                // switching away from machine mode (where desktop.json is not the
                // active full document). Never seed a directory that already has
                // its own settings.
                if (!File.Exists(targetSettings))
                {
                    LocalState.Write(targetSettings,
                        JsonSerializer.SerializeToUtf8Bytes(settings, LocalState.Options));
                    CopyMissingVaults(sourceDirectory, target.DataDirectory);
                    copied = true;
                }
            }
        }
        WriteBootstrapMode(mode, target.BootstrapPath);
        return new StorageModeChange(target, copied, destinationHad);
    }

    internal static bool IsSharedField(string name) => SharedFields.Value.Contains(name);
    internal static bool IsUserField(string name) => UserFields.Contains(name);

    internal static JsonObject SharedSettings(JsonObject full)
    {
        var shared = new JsonObject();
        foreach (var pair in full)
            if (IsSharedField(pair.Key)) shared[pair.Key] = pair.Value?.DeepClone();
        return shared;
    }

    internal static JsonObject UserSettings(JsonObject full)
    {
        var user = new JsonObject();
        if (full.TryGetPropertyValue(nameof(DesktopSettings.SchemaVersion), out var version) && version is not null)
            user[nameof(DesktopSettings.SchemaVersion)] = version.DeepClone();
        foreach (var pair in full)
            if (IsUserField(pair.Key) || !KnownFields.Value.Contains(pair.Key))
                user[pair.Key] = pair.Value?.DeepClone();
        return user;
    }
}
