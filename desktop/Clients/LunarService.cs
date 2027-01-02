using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace JimmCL.Desktop.Clients;

internal sealed record LunarProfile(Guid Id, string Name, string GameVersion, string ModuleId, string ModsRoot);

internal sealed class LunarService
{
    private const string CatalogUrl =
        "https://api.lunarclientprod.com/launcher/metadata/versions/lunar?branch=master";
    private const string InstallerFeed = "https://launcherupdates.lunarclientcdn.com/latest-ow.yml";
    private const long MaxInstallerBytes = 256L * 1024 * 1024;
    private const int HkeyCurrentUser = unchecked((int)0x80000001);
    internal static readonly Regex VersionPattern =
        new(@"^\d+\.\d+[0-9A-Za-z._-]{0,45}$", RegexOptions.Compiled);
    private readonly DesktopContext context;
    private static string? spotlightLauncher;

    public LunarService(DesktopContext context)
    {
        this.context = context;
    }

    public string? FindLauncher(string? preferredPath = null)
    {
        if (ResolveLauncherPath(preferredPath, OperatingSystem.IsMacOS()) is { } preferred) return preferred;
        if (OperatingSystem.IsWindows())
        {
            string? registered = ReadRegisteredLauncher();
            if (registered is not null) return registered;
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string defaultPath = Path.Combine(local, "Programs", "Lunar Client", "Lunar Client.exe");
                if (File.Exists(defaultPath)) return defaultPath;
            }
            catch
            {
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (ResolveLauncherPath("/Applications", true) is { } system) return system;
                if (ResolveLauncherPath(Path.Combine(profile, "Applications"), true) is { } user) return user;
                if (spotlightLauncher is { } found && File.Exists(found)) return found;
            }
            catch
            {
            }
        }
        else
        {
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string[] candidates =
                [
                    Path.Combine(profile, ".local", "bin", "lunarclient"),
                    Path.Combine(profile, ".local", "share", "Lunar Client", "lunarclient"),
                    "/usr/bin/lunarclient",
                    "/opt/Lunar Client/lunarclient"
                ];
                foreach (string candidate in candidates)
                    if (File.Exists(candidate)) return candidate;
            }
            catch
            {
            }
        }
        return null;
    }

    internal static string? ResolveLauncherPath(string? selected, bool mac)
    {
        if (string.IsNullOrWhiteSpace(selected)) return null;
        try
        {
            string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(selected.Trim().Trim('"')));
            if (IsLunarLauncherFile(full)) return full;
            if (!Directory.Exists(full)) return null;
            if (!mac)
            {
                string executable = Path.Combine(full, "Lunar Client.exe");
                return File.Exists(executable) ? executable : null;
            }
            string bundle = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            {
                string standard = Path.Combine(bundle, "Lunar Client.app");
                bundle = Directory.Exists(standard) ? standard : Path.Combine(bundle, "LunarClient.app");
            }
            if (!Path.GetFileNameWithoutExtension(bundle).Equals("Lunar Client", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileNameWithoutExtension(bundle).Equals("LunarClient", StringComparison.OrdinalIgnoreCase)) return null;

            string contents = Path.Combine(bundle, "Contents");
            string executableName = "Lunar Client";
            var plist = Path.Combine(contents, "Info.plist");
            if (File.Exists(plist))
            {
                // The conventional executable name also works for binary plists.
                try
                {
                    using var reader = XmlReader.Create(plist, new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Ignore, MaxCharactersInDocument = 256 * 1024
                    });
                    var keys = XDocument.Load(reader).Root?.Element("dict")?.Elements();
                    var value = keys?.SkipWhile(element => element.Name != "key" ||
                        element.Value != "CFBundleExecutable").Skip(1).FirstOrDefault();
                    if (value?.Name == "string" && value.Value.Length > 0 &&
                        value.Value == Path.GetFileName(value.Value) && value.Value is not "." and not "..")
                        executableName = value.Value;
                }
                catch (XmlException) { }
            }
            string candidate = Path.Combine(contents, "MacOS", executableName);
            if (!File.Exists(candidate)) candidate = Path.Combine(contents, "MacOS", "lunarclient");
            return File.Exists(candidate) ? candidate : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal async Task<string?> DiscoverLauncherAsync(string? preferredPath, CancellationToken token)
    {
        var existing = FindLauncher(preferredPath);
        if (existing != null || !OperatingSystem.IsMacOS()) return existing;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var start = new ProcessStartInfo("/usr/bin/mdfind")
        {
            UseShellExecute = false, RedirectStandardOutput = true
        };
        start.ArgumentList.Add("kMDItemFSName == 'Lunar Client.app'c || kMDItemFSName == 'LunarClient.app'c");
        try
        {
            using var process = Process.Start(start);
            if (process == null) return null;
            try
            {
                string output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                if (process.ExitCode != 0) return null;
                return spotlightLauncher = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(path => ResolveLauncherPath(path.TrimEnd('\r'), true)).FirstOrDefault(path => path != null);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                token.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    private static string? ReadRegisteredLauncher()
    {
        if (!OperatingSystem.IsWindows()) return null;
        IntPtr key = IntPtr.Zero;
        try
        {
            if (RegOpenKeyExW(new IntPtr(HkeyCurrentUser),
                    @"Software\Classes\lunarclient\shell\open\command", 0, 0x20019, out key) != 0)
                return null;
            int size = 0;
            int status = RegQueryValueExW(key, null, IntPtr.Zero, out int type, null, ref size);
            if ((status != 0 && status != 234) || size <= 0 || size > 32768) return null;
            byte[] data = new byte[size + 2];
            int capacity = data.Length;
            if (RegQueryValueExW(key, null, IntPtr.Zero, out type, data, ref capacity) != 0) return null;
            if (type != 1 && type != 2) return null;
            string command = Encoding.Unicode.GetString(data, 0, Math.Min(capacity, data.Length)).TrimEnd('\0');
            Match match = Regex.Match(command, "^\\s*\"([^\"]+)\"");
            if (!match.Success) return null;
            string candidate = Environment.ExpandEnvironmentVariables(match.Groups[1].Value);
            if (Path.IsPathRooted(candidate) &&
                Path.GetFileName(candidate).Equals("Lunar Client.exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(candidate))
                return candidate;
        }
        catch
        {
        }
        finally
        {
            if (key != IntPtr.Zero)
            {
                try { RegCloseKey(key); } catch { }
            }
        }
        return null;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(IntPtr hKey, string lpSubKey, int ulOptions, int samDesired,
        out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryValueExW(IntPtr hKey, string? lpValueName, IntPtr lpReserved,
        out int lpType, [Out] byte[]? lpData, ref int lpcbData);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int RegCloseKey(IntPtr hKey);

    public static bool IsLunarLauncherFile(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            string name = Path.GetFileName(path);
            return name.Contains("Lunar Client", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("lunarclient", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("lunarclient", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public async Task<(string GroupName, string GroupDescription, string ModuleName, string ModuleDescription)>
        GetVersionDefinitionAsync(LunarProfile profile, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        string text = await GetTextAsync(CatalogUrl, 8 * 1024 * 1024, timeout.Token).ConfigureAwait(false);
        JsonObject catalog = JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        if (catalog["versions"] is not JsonArray versions) return ("", "", "", "");
        foreach (JsonObject group in versions.OfType<JsonObject>())
        {
            if (group["subversions"] is not JsonArray subversions) continue;
            JsonObject? version = subversions.OfType<JsonObject>().FirstOrDefault(entry =>
                string.Equals(entry["id"]?.ToString(), profile.GameVersion, StringComparison.Ordinal));
            if (version is null) continue;
            JsonObject? module = (version["modules"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(entry =>
                string.Equals(entry["id"]?.ToString(), profile.ModuleId, StringComparison.Ordinal));
            return (
                group["name"]?.ToString() ?? "",
                group["description"]?.ToString() ?? "",
                module?["name"]?.ToString() ?? "",
                module?["description"]?.ToString() ?? "");
        }
        return ("", "", "", "");
    }

    private async Task<string> GetTextAsync(string address, int maxBytes, CancellationToken ct)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Lunar requests must use HTTPS.");
        using HttpResponseMessage response = await context.Http
            .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength.GetValueOrDefault() > maxBytes)
            throw new InvalidDataException("The Lunar response is too large.");
        await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > maxBytes)
                throw new InvalidDataException("The Lunar response is too large.");
            memory.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(memory.ToArray());
    }

    public static (Uri Address, byte[] Sha512) ParseInstallerManifest(string manifest)
    {
        Match file = Regex.Match(manifest,
            "(?m)^path:[ \\t]+(Lunar Client v[0-9]+\\.[0-9]+\\.[0-9]+-ow\\.exe)[ \\t]*\\r?$");
        Match sha = Regex.Match(manifest, "(?m)^sha512:[ \\t]+([A-Za-z0-9+/]{86}==)[ \\t]*\\r?$");
        if (!file.Success || !sha.Success) throw new InvalidDataException("Unsupported Lunar installer manifest.");
        byte[] digest;
        try { digest = Convert.FromBase64String(sha.Groups[1].Value); }
        catch (FormatException ex) { throw new InvalidDataException("Invalid Lunar installer checksum.", ex); }
        if (digest.Length != 64) throw new InvalidDataException("Invalid Lunar installer checksum.");
        var address = new Uri(new Uri(InstallerFeed), Uri.EscapeDataString(file.Groups[1].Value));
        if (address.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(address.Host, "launcherupdates.lunarclientcdn.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unsupported Lunar installer manifest.");
        return (address, digest);
    }

    public async Task<string> DownloadInstallerAsync(IProgress<(long Done, long Total)>? progress,
        CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(context.T(
                "Lunar 官方安装清单只提供 Windows 安装程序，当前平台不会下载或运行其他平台的可执行文件。",
                "Lunar's official installer manifest only provides a Windows installer; this platform will not download or run a foreign executable.",
                "Lunar 官方安裝清單只提供 Windows 安裝程式，目前平台不會下載或執行其他平台的可執行檔。"));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        string manifest = await GetTextAsync(InstallerFeed, 512 * 1024, deadline.Token).ConfigureAwait(false);
        var info = ParseInstallerManifest(manifest);
        using HttpResponseMessage response = await context.Http
            .GetAsync(info.Address, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        Uri? finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is null || finalUri.Scheme != Uri.UriSchemeHttps ||
            (!string.Equals(finalUri.Host, "launcherupdates.lunarclientcdn.com", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(finalUri.Host, "launcher-releases.lunarclientprod.com", StringComparison.OrdinalIgnoreCase)) ||
            response.Content.Headers.ContentLength.GetValueOrDefault() > MaxInstallerBytes)
            throw new InvalidDataException("Invalid Lunar installer response.");
        string folder = Path.Combine(Path.GetTempPath(), "JimmCL-Lunar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, "Lunar Client Installer.exe");
        try
        {
            long total = 0;
            long? announced = response.Content.Headers.ContentLength;
            await using (Stream source = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false))
            await using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                byte[] buffer = new byte[65535];
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), deadline.Token)
                           .ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxInstallerBytes)
                        throw new InvalidDataException("Lunar installer is too large.");
                    await destination.WriteAsync(buffer.AsMemory(0, read), deadline.Token).ConfigureAwait(false);
                    progress?.Report((total, announced ?? 0));
                }
            }
            await using FileStream check = File.OpenRead(target);
            byte[] hash = await SHA512.HashDataAsync(check, deadline.Token).ConfigureAwait(false);
            if (!hash.SequenceEqual(info.Sha512))
                throw new InvalidDataException("Lunar installer SHA-512 mismatch.");
            return target;
        }
        catch
        {
            try { if (File.Exists(target)) File.Delete(target); } catch { }
            try { if (Directory.Exists(folder)) Directory.Delete(folder); } catch { }
            throw;
        }
    }

    public List<LunarProfile> ReadProfiles() => LunarSqlite.ReadProfiles(context: context);

    public string? ModsFolderFor(LunarProfile? profile)
    {
        if (profile is null) return null;
        string folder = profile.ModsRoot;
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try
        {
            if (!Path.IsPathFullyQualified(folder)) return null;
            string full = Path.GetFullPath(folder);
            if (string.IsNullOrEmpty(Path.GetPathRoot(full))) return null;
            if (!VersionPattern.IsMatch(profile.GameVersion)) return null;
            string loader = (profile.ModuleId ?? "").ToLowerInvariant();
            if (loader.StartsWith("vanilla-", StringComparison.Ordinal))
                loader = loader.Substring("vanilla-".Length);
            loader = loader switch
            {
                "fabric" => "fabric",
                "forge" => "forge",
                "neoforge" => "neoforge",
                "quilt" => "quilt",
                _ => "ichor"
            };
            return Path.Combine(full, loader + "-" + profile.GameVersion);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static string LaunchArguments(Guid id) => "--launch=" + id.ToString("D") + " --show-window";

    public void StartProfile(string exe, Guid id) =>
        StartLauncher(exe, "--launch=" + id.ToString("D"), "--show-window");

    public void OpenVersions(string exe) =>
        StartLauncher(exe, "--", "lunarclient://switch-route?route=%2Fversions%2Flunar");

    public void OpenProfileMods(string exe, Guid id) =>
        StartLauncher(exe, "--", "lunarclient://switch-route?route=" +
            Uri.EscapeDataString("/versions/lunar/" + id.ToString("D") + "/mods"));

    private void StartLauncher(string exe, params string[] arguments)
    {
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            throw new FileNotFoundException(context.T("Lunar Client 未安装。", "Lunar Client is not installed.",
                "Lunar Client 尚未安裝。"));
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? ""
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using Process? launched = Process.Start(info);
    }
}
