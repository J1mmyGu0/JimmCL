using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.Clients;

internal sealed partial class HorizonStore
{
    private const string MojangRuntimeIndex =
        "https://piston-meta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";

    private sealed record PinnedInputs(string LibrariesDir, string AssetsDir, string ClientJar);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static string QuoteArgument(string? value)
    {
        value ??= "";
        var result = new StringBuilder();
        result.Append('"');
        int slashes = 0;
        foreach (char ch in value)
        {
            if (ch == '\\')
            {
                slashes++;
            }
            else if (ch == '"')
            {
                result.Append('\\', slashes * 2 + 1);
                result.Append('"');
                slashes = 0;
            }
            else
            {
                if (slashes > 0) result.Append('\\', slashes);
                result.Append(ch);
                slashes = 0;
            }
        }
        if (slashes > 0) result.Append('\\', slashes * 2);
        result.Append('"');
        return result.ToString();
    }

    public static string BuildLaunchArguments(string resourcesDir, string gameDir, string playerName)
    {
        string name = string.IsNullOrWhiteSpace(playerName) ? "Player" : playerName.Trim();
        return "--resources " + QuoteArgument(resourcesDir) +
            " --game-dir " + QuoteArgument(gameDir) +
            " --home " + QuoteArgument(gameDir) +
            " --name " + QuoteArgument(name);
    }

    public static string BuildSessionJson(HorizonLaunchSession? session)
    {
        if (session is null || !string.Equals(session.UserType, "msa", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The Rust edition does not support offline launch.");
        if (string.IsNullOrWhiteSpace(session.Name) || string.IsNullOrWhiteSpace(session.Uuid) ||
            string.IsNullOrWhiteSpace(session.AccessToken))
            throw new ArgumentException("A Horizon Microsoft session needs a name, UUID and access token.");
        var value = new JsonObject
        {
            ["name"] = session.Name.Trim(),
            ["uuid"] = session.Uuid.Replace("-", "", StringComparison.Ordinal).Trim(),
            ["access_token"] = session.AccessToken.Trim(),
            ["user_type"] = "msa"
        };
        if (!string.IsNullOrWhiteSpace(session.Xuid)) value["xuid"] = session.Xuid.Trim();
        return value.ToJsonString();
    }

    private async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(string executable,
        IEnumerable<string> arguments, string workingDirectory, int timeoutMilliseconds, CancellationToken ct)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using Process process = new() { StartInfo = info };
        if (!process.Start())
            throw new InvalidOperationException(context.T("启动 Horizon 进程失败：", "Could not start Horizon process: ",
                "無法啟動 Horizon 程序：") + Path.GetFileName(executable));
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMilliseconds);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(true); } catch { }
            throw new TimeoutException(context.T("Horizon 进程执行超时：", "Horizon process timed out: ",
                "Horizon 程序執行逾時：") + Path.GetFileName(executable));
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            throw;
        }
        int exitCode = process.ExitCode;
        string output = await outputTask.ConfigureAwait(false);
        string errors = await errorTask.ConfigureAwait(false);
        return (exitCode, output, errors);
    }

    private static string JavaBinary(string home) =>
        Path.Combine(home, "bin", OperatingSystem.IsWindows() ? "java.exe" : "java");

    // horizon-prepare expects the runtime root containing bin/java, not an
    // Apple bundle, a PATH symlink's prefix, or the macOS Java launcher stub.
    internal static string? UnixJavaHomeFromPath(string path, bool macOS)
    {
        if (Directory.Exists(path))
        {
            path = Path.TrimEndingDirectorySeparator(path);
            if (macOS && File.Exists(Path.Combine(path, "Contents", "Home", "bin", "java")))
                path = Path.Combine(path, "Contents", "Home");
            path = Path.GetFileName(path) == "bin" ? Path.Combine(path, "java") : Path.Combine(path, "bin", "java");
        }
        var java = new FileInfo(path);
        if (!java.Exists || java.Name != "java") return null;
        if (java.ResolveLinkTarget(true) is FileInfo target) java = target;
        if (!java.Exists || java.Name != "java" || java.Directory?.Name != "bin" ||
            (macOS && java.FullName == "/usr/bin/java")) return null;
        return java.Directory.Parent?.FullName;
    }

    private static string? JavaHomeFromPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return null;
        string expanded = Environment.ExpandEnvironmentVariables(rawPath.Trim().Trim('"'));
        if (!OperatingSystem.IsWindows()) return UnixJavaHomeFromPath(expanded, OperatingSystem.IsMacOS());
        if (Directory.Exists(expanded))
        {
            string full = Path.GetFullPath(expanded);
            if (File.Exists(JavaBinary(full))) return full;
            if (string.Equals(Path.GetFileName(full), "bin", StringComparison.OrdinalIgnoreCase))
            {
                DirectoryInfo? parent = Directory.GetParent(full);
                if (parent is not null && File.Exists(JavaBinary(parent.FullName))) return parent.FullName;
            }
            return null;
        }
        if (File.Exists(expanded))
        {
            string full = Path.GetFullPath(expanded);
            string fileName = Path.GetFileName(full);
            if (!string.Equals(fileName, "java.exe", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(fileName, "java", StringComparison.OrdinalIgnoreCase))
                return null;
            DirectoryInfo? directory = Directory.GetParent(full);
            if (directory is null) return null;
            if (string.Equals(directory.Name, "bin", StringComparison.OrdinalIgnoreCase))
                return directory.Parent?.FullName;
            return directory.FullName;
        }
        return null;
    }

    private async Task<int> JavaMajorAsync(string? home, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(home)) return -1;
        string binary = JavaBinary(home);
        if (!File.Exists(binary)) return -1;
        try
        {
            var result = await RunProcessAsync(binary, new[] { "-version" }, home, 15000, ct).ConfigureAwait(false);
            if (result.ExitCode != 0) return -1;
            Match match = Regex.Match(result.StdOut + "\n" + result.StdErr,
                "(?im)^(?:openjdk|java) version \"(\\d+)(?:\\.(\\d+))?");
            if (!match.Success) return -1;
            if (int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                out int first))
            {
                if (first == 1 && match.Groups[2].Success &&
                    int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int second))
                    return second;
                return first;
            }
            return -1;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return -1;
        }
    }

    public async Task<bool> JavaRunsAsync(string? home, int major, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(home)) return false;
        string binary = JavaBinary(home);
        if (!File.Exists(binary)) return false;
        try
        {
            var result = await RunProcessAsync(binary, new[] { "-version" }, home, 15000, ct).ConfigureAwait(false);
            string versionPrefix = major == 8 ? "(?:1\\.)?" : "";
            return result.ExitCode == 0 && Regex.IsMatch(result.StdOut + "\n" + result.StdErr,
                "(?im)^(?:openjdk|java) version \"" + versionPrefix +
                major.ToString(CultureInfo.InvariantCulture) + "(?:[.\\-+_\"]|$)");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    public async Task<string?> FindJavaHomeAsync(int requiredMajor, CancellationToken ct = default)
    {
        var candidates = new List<string>();
        try
        {
            string? fromContext = JavaHomeFromPath(context.JavaPath);
            if (!string.IsNullOrWhiteSpace(fromContext)) candidates.Add(fromContext);
        }
        catch
        {
        }
        try
        {
            string? fromEnvironment = JavaHomeFromPath(Environment.GetEnvironmentVariable("JAVA_HOME"));
            if (!string.IsNullOrWhiteSpace(fromEnvironment)) candidates.Add(fromEnvironment);
        }
        catch
        {
        }
        try
        {
            string? pathValue = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrWhiteSpace(pathValue))
            {
                foreach (string part in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    string binary = Path.Combine(part.Trim('"'),
                        OperatingSystem.IsWindows() ? "java.exe" : "java");
                    if (!File.Exists(binary)) continue;
                    string? home = JavaHomeFromPath(binary);
                    if (!string.IsNullOrWhiteSpace(home)) candidates.Add(home);
                }
            }
        }
        catch
        {
        }
        var seen = new HashSet<string>(PathComparer);
        foreach (string candidate in candidates)
        {
            string full;
            try { full = Path.GetFullPath(candidate); } catch { continue; }
            if (!seen.Add(full)) continue;
            int actual = await JavaMajorAsync(full, ct).ConfigureAwait(false);
            if (OperatingSystem.IsWindows() ? actual >= requiredMajor : actual == requiredMajor) return full;
        }
        return null;
    }

    private static string RuntimeFilePath(string root, string relative)
    {
        string normalized = relative.Replace('\\', '/');
        string[] segments = normalized.Split('/');
        if (segments.Length == 0) throw new InvalidDataException("Invalid Java runtime path: " + relative);
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == ".." ||
                segment.EndsWith('.') || segment.EndsWith(' ') ||
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || segment.Contains(':'))
                throw new InvalidDataException("Invalid Java runtime path: " + relative);
        }
        return Path.Combine(root, Path.Combine(segments));
    }

    private async Task EnsureMojangDownloadAsync(JsonObject info, string destination, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string sha = Text(info, "sha1");
        string url = Text(info, "url");
        long size = ToLong(info["size"]);
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ||
            address.Scheme != Uri.UriSchemeHttps ||
            (address.Host != "piston-data.mojang.com" &&
             address.Host != "piston-meta.mojang.com" &&
             address.Host != "launcher.mojang.com") ||
            sha.Length != 40 || !sha.All(Uri.IsHexDigit) || size < 0)
            throw new InvalidDataException("Invalid Mojang Java runtime download metadata.");
        await EnsurePinnedFileAsync(Array.Empty<string>(), Array.Empty<string>(), destination, sha, size,
            address.AbsoluteUri, ct).ConfigureAwait(false);
    }

    public async Task<string> EnsureManagedJavaAsync(int major, string? component, IProgress<string>? progress,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string runtime = Path.Combine(Root, "runtime", "java-" + major.ToString(CultureInfo.InvariantCulture));
        string ready = Path.Combine(runtime, ".jimmcl-ready");
        if (File.Exists(ready))
        {
            if (await JavaRunsAsync(runtime, major, ct).ConfigureAwait(false)) return runtime;
            try { File.Delete(ready); } catch { }
        }
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            // Share the game runtime cache, native architecture checks, executable
            // permissions and link handling. Resource preparation needs java, not javac.
            string executable = await new GameEngine(context.Root)
                .EnsureJavaAsync(major, progress ?? new Progress<string>(), ct, component).ConfigureAwait(false);
            string? home = JavaHomeFromPath(executable);
            if (home is null || !await JavaRunsAsync(home, major, ct).ConfigureAwait(false))
                throw new InvalidOperationException($"Java {major} could not start.");
            return home;
        }
        progress?.Report(context.T("正在下载 Horizon 所需的 Java 运行时……",
            "Downloading the Java runtime required by Horizon...",
            "正在下載 Horizon 所需的 Java 執行環境……"));
        string catalogText = await GetTextAsync(MojangRuntimeIndex, 1024 * 1024, ct).ConfigureAwait(false);
        JsonObject catalog = JsonNode.Parse(catalogText) as JsonObject ??
            throw new InvalidDataException("Invalid Mojang Java runtime index.");
        HorizonPlatform platform = HorizonPlatform.Current;
        JsonObject? platformEntries = null;
        foreach (string key in platform.MojangRuntimeKeys)
        {
            if (catalog[key] is JsonObject found)
            {
                platformEntries = found;
                break;
            }
        }
        if (platformEntries is null)
            throw new PlatformNotSupportedException("Mojang does not offer Java " + major + " for " +
                platform.DisplayKey + ".");
        var entries = new List<(string Component, JsonObject Entry)>();
        foreach (var property in platformEntries)
        {
            if (property.Key == "minecraft-java-exe") continue;
            if (property.Value is JsonArray array)
                foreach (JsonObject entry in array.OfType<JsonObject>()) entries.Add((property.Key, entry));
        }
        string versionPattern = "\\A" + major.ToString(CultureInfo.InvariantCulture) + "(?:[.\\-+_u]|\\z)";
        JsonObject? selected = null;
        foreach (var item in entries.OrderByDescending(item =>
            string.Equals(component ?? "", item.Component, StringComparison.Ordinal)))
        {
            JsonObject entry = item.Entry;
            string versionName = entry["version"]?["name"]?.ToString() ?? "";
            if (Regex.IsMatch(versionName, versionPattern))
            {
                selected = entry;
                break;
            }
        }
        if (selected is null)
            throw new InvalidOperationException("Mojang does not offer Java " + major + " for " +
                platform.DisplayKey + ".");
        if (selected["manifest"] is not JsonObject info)
            throw new InvalidDataException("Invalid Mojang Java runtime manifest metadata.");
        string manifestHash = Text(info, "sha1");
        if (manifestHash.Length != 40 || !manifestHash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Invalid Mojang Java runtime manifest checksum.");
        string manifest = Path.Combine(CacheDir, "java", manifestHash + ".json");
        await EnsureMojangDownloadAsync(info, manifest, ct).ConfigureAwait(false);
        string manifestText = await File.ReadAllTextAsync(manifest, ct).ConfigureAwait(false);
        JsonObject manifestRoot = JsonNode.Parse(manifestText) as JsonObject ??
            throw new InvalidDataException("Invalid Mojang Java runtime manifest.");
        if (manifestRoot["files"] is not JsonObject files)
            throw new InvalidDataException("Invalid Mojang Java runtime manifest files.");
        var downloads = new List<(string Destination, JsonObject Raw, bool Executable)>();
        var paths = new HashSet<string>(PathComparer);
        foreach (var entry in files)
        {
            string destination = RuntimeFilePath(runtime, entry.Key);
            if (!paths.Add(destination)) throw new InvalidDataException("Duplicate Java runtime path.");
            if (entry.Value is not JsonObject fileEntry) continue;
            string type = Text(fileEntry, "type");
            if (type == "directory")
            {
                Directory.CreateDirectory(ExtendedPath(destination));
            }
            else if (type == "file")
            {
                if (fileEntry["downloads"]?["raw"] is not JsonObject raw)
                    throw new InvalidDataException("Invalid Mojang Java runtime file metadata.");
                bool executable = fileEntry["executable"] is JsonValue flag &&
                    flag.TryGetValue<bool>(out bool isExecutable) && isExecutable;
                downloads.Add((destination, raw, executable));
            }
            else
            {
                throw new InvalidDataException("Unsupported entry in the Windows Java runtime manifest.");
            }
        }
        await Parallel.ForEachAsync(downloads,
            new ParallelOptions { MaxDegreeOfParallelism = 12, CancellationToken = ct },
            async (download, token) =>
            {
                await EnsureMojangDownloadAsync(download.Raw, download.Destination, token).ConfigureAwait(false);
                if (download.Executable && !OperatingSystem.IsWindows())
                {
                    try
                    {
                        UnixFileMode mode = File.GetUnixFileMode(download.Destination);
                        File.SetUnixFileMode(download.Destination, mode | UnixFileMode.UserExecute |
                            UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                    }
                    catch
                    {
                    }
                }
            }).ConfigureAwait(false);
        if (!await JavaRunsAsync(runtime, major, ct).ConfigureAwait(false))
        {
            try { if (File.Exists(ready)) File.Delete(ready); } catch { }
            throw new InvalidOperationException("Downloaded Java " + major + " could not start.");
        }
        WriteTextAtomic(ready, manifestHash);
        return runtime;
    }

    private async Task<string> EnsurePinnedFileAsync(IReadOnlyList<string> roots, IReadOnlyList<string> relativePaths,
        string target, string sha1, long size, string address, CancellationToken ct)
    {
        if (File.Exists(ExtendedPath(target)) && LengthMatches(target, size) &&
            string.Equals(await Sha1FileAsync(target, ct).ConfigureAwait(false), sha1, StringComparison.OrdinalIgnoreCase))
            return target;
        foreach (string baseFolder in roots)
        {
            foreach (string relative in relativePaths)
            {
                string source = Path.Combine(baseFolder, relative);
                try
                {
                    if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), PathComparison)) continue;
                    if (await PlaceVerifiedFileAsync(source, target, sha1, size, ct).ConfigureAwait(false))
                        return target;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                }
            }
        }
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DownloadVerifiedAsync(address, target, size, sha1, "SHA1", null, ct).ConfigureAwait(false);
                return target;
            }
            catch (Exception ex) when (attempt < 3 && !ct.IsCancellationRequested &&
                ex is HttpRequestException or IOException or TimeoutException or TaskCanceledException)
            {
                await Task.Delay(250 * attempt, ct).ConfigureAwait(false);
            }
        }
        throw new IOException("Download failed: " + Path.GetFileName(target));
    }

    private static bool LengthMatches(string path, long size)
    {
        if (size < 0) return true;
        try { return new FileInfo(ExtendedPath(path)).Length == size; }
        catch { return false; }
    }

    private async Task<bool> PlaceVerifiedFileAsync(string source, string target, string sha1, long size,
        CancellationToken ct)
    {
        try
        {
            if (File.Exists(ExtendedPath(target)) && LengthMatches(target, size) &&
                string.Equals(await Sha1FileAsync(target, ct).ConfigureAwait(false), sha1,
                    StringComparison.OrdinalIgnoreCase))
                return true;
            if (File.Exists(ExtendedPath(target))) File.Delete(ExtendedPath(target));
            if (!File.Exists(ExtendedPath(source)) || !LengthMatches(source, size)) return false;
            if (!string.Equals(await Sha1FileAsync(source, ct).ConfigureAwait(false), sha1,
                StringComparison.OrdinalIgnoreCase))
                return false;
            string? parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(ExtendedPath(parent));
            if (TryCreateHardLink(target, source)) return true;
            File.Copy(ExtendedPath(source), ExtendedPath(target), true);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    public string? FindMinecraftBase(string requiredVersion, IEnumerable<string>? extraCandidates = null,
        IEnumerable<string>? acceptedManifestSha1s = null)
    {
        var candidates = new List<string>();
        if (extraCandidates is not null) candidates.AddRange(extraCandidates.Where(value => !string.IsNullOrWhiteSpace(value)));
        candidates.Add(context.Root);
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            candidates.Add(Path.Combine(appData, ".minecraft"));
            candidates.Add(Path.Combine(appData, "horizon-launcher", "minecraft"));
        }
        catch
        {
        }
        try
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidates.Add(Path.Combine(profile, ".minecraft"));
        }
        catch
        {
        }
        try
        {
            if (!string.IsNullOrWhiteSpace(context.Data)) candidates.Add(Path.Combine(context.Data, "minecraft"));
        }
        catch
        {
        }
        var found = new List<(string Path, int Score)>();
        var seen = new HashSet<string>(PathComparer);
        var accepted = new HashSet<string>(acceptedManifestSha1s ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in candidates)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                string full = Path.GetFullPath(candidate);
                if (!seen.Add(full)) continue;
                string manifest = Path.Combine(full, "versions", requiredVersion, requiredVersion + ".json");
                if (!File.Exists(manifest)) continue;
                if (accepted.Count > 0 && !accepted.Contains(Sha1File(manifest))) continue;
                int score = 1;
                if (Directory.Exists(Path.Combine(full, "libraries"))) score += 2;
                if (Directory.Exists(Path.Combine(full, "assets"))) score += 2;
                if (File.Exists(Path.Combine(full, "versions", requiredVersion, requiredVersion + ".jar"))) score++;
                found.Add((full, score));
            }
            catch
            {
            }
        }
        return found.OrderByDescending(item => item.Score).Select(item => item.Path).FirstOrDefault();
    }

    private async Task<string> EnsurePinnedManifestAsync(string minecraftVersion, JsonObject lockMinecraft,
        bool onlyCandidate, CancellationToken ct)
    {
        string sha = Text(lockMinecraft, "manifest_sha1").ToLowerInvariant();
        if (sha.Length != 40 || !sha.All(Uri.IsHexDigit))
            throw new InvalidDataException("Horizon does not specify a valid Minecraft manifest checksum.");
        string folder = Path.Combine(CacheDir, "minecraft", minecraftVersion);
        string target = Path.Combine(folder, sha + ".json");
        if (File.Exists(ExtendedPath(target)) &&
            string.Equals(await Sha1FileAsync(target, ct).ConfigureAwait(false), sha, StringComparison.OrdinalIgnoreCase))
            return target;
        if (File.Exists(ExtendedPath(target))) File.Delete(ExtendedPath(target));
        if (!onlyCandidate)
        {
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string known = Path.Combine(minecraftVersion, minecraftVersion + ".json");
                string candidate = Path.Combine(appData, "horizon-launcher", "minecraft", "versions", known);
                if (File.Exists(candidate) &&
                    string.Equals(await Sha1FileAsync(candidate, ct).ConfigureAwait(false), sha,
                        StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(folder);
                    File.Copy(candidate, target, true);
                    return target;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
        }
        string address = "https://piston-meta.mojang.com/v1/packages/" + sha + "/" +
            minecraftVersion + ".json";
        await DownloadVerifiedAsync(address, target, -1, sha, "SHA1", null, ct).ConfigureAwait(false);
        return target;
    }

    private List<string> KnownMinecraftFolders(string? candidateBase, bool onlyCandidate)
    {
        if (onlyCandidate)
        {
            var only = new List<string>();
            if (!string.IsNullOrWhiteSpace(candidateBase)) only.Add(Path.GetFullPath(candidateBase));
            return only;
        }
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(candidateBase)) candidates.Add(candidateBase);
        candidates.Add(context.Root);
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            candidates.Add(Path.Combine(appData, ".minecraft"));
            candidates.Add(Path.Combine(appData, "horizon-launcher", "minecraft"));
        }
        catch
        {
        }
        try
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidates.Add(Path.Combine(profile, ".minecraft"));
        }
        catch
        {
        }
        try
        {
            if (!string.IsNullOrWhiteSpace(context.Data)) candidates.Add(Path.Combine(context.Data, "minecraft"));
        }
        catch
        {
        }
        var result = new List<string>();
        var seen = new HashSet<string>(PathComparer);
        foreach (string candidate in candidates)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                string full = Path.GetFullPath(candidate);
                if (seen.Add(full)) result.Add(full);
            }
            catch
            {
            }
        }
        return result;
    }

    private async Task<PinnedInputs> PreparePinnedInputsAsync(string minecraftVersion, string manifestPath,
        string candidateBase, IProgress<string>? progress, bool onlyCandidate, CancellationToken ct)
    {
        string manifestText = await File.ReadAllTextAsync(manifestPath, ct).ConfigureAwait(false);
        JsonObject manifest = JsonNode.Parse(manifestText) as JsonObject ??
            throw new InvalidDataException("Invalid Minecraft version manifest.");
        string baseInputs = Path.Combine(CacheDir, "minecraft", minecraftVersion);
        string libraries = Path.Combine(baseInputs, "libraries");
        string assets = Path.Combine(baseInputs, "assets");
        string clientJar = Path.Combine(baseInputs, "client.jar");
        Directory.CreateDirectory(ExtendedPath(libraries));
        Directory.CreateDirectory(ExtendedPath(Path.Combine(assets, "indexes")));
        Directory.CreateDirectory(ExtendedPath(Path.Combine(assets, "objects")));
        var roots = KnownMinecraftFolders(candidateBase, onlyCandidate);
        if (manifest["downloads"]?["client"] is not JsonObject client)
            throw new InvalidDataException("Minecraft " + minecraftVersion + " manifest has no client jar.");
        ct.ThrowIfCancellationRequested();
        progress?.Report(string.Format(CultureInfo.InvariantCulture,
            context.T("正在整理 Minecraft {0} 的客户端文件……",
                "Collecting the Minecraft {0} client files...",
                "正在整理 Minecraft {0} 的用戶端檔案……"), minecraftVersion));
        string[] clientPaths =
        [
            Path.Combine("versions", minecraftVersion, minecraftVersion + ".jar")
        ];
        await EnsurePinnedFileAsync(roots, clientPaths, clientJar, Text(client, "sha1").ToLowerInvariant(),
            ToLong(client["size"]), Text(client, "url"), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        progress?.Report(string.Format(CultureInfo.InvariantCulture,
            context.T("正在整理 Minecraft {0} 的游戏支持库（缺失项可能从 Mojang 下载）……",
                "Collecting Minecraft {0} libraries (missing files may be downloaded from Mojang)...",
                "正在整理 Minecraft {0} 的遊戲支援庫（缺少的檔案可能會從 Mojang 下載）……"), minecraftVersion));
        if (manifest["libraries"] is JsonArray libraryTokens)
        {
            var artifacts = libraryTokens.OfType<JsonObject>()
                .Select(library => library["downloads"]?["artifact"] as JsonObject)
                .Where(artifact => artifact is not null)
                .Select(artifact => artifact!)
                .GroupBy(artifact => Text(artifact, "path"), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).ToList();
            await Parallel.ForEachAsync(artifacts,
                new ParallelOptions { MaxDegreeOfParallelism = 12, CancellationToken = ct },
                async (artifact, token) =>
                {
                    string path = Text(artifact, "path");
                    string normalized = path.Replace('\\', '/');
                    string[] parts = normalized.Split('/');
                    if (string.IsNullOrWhiteSpace(path) || normalized.StartsWith("/", StringComparison.Ordinal) ||
                        Path.IsPathRooted(path) ||
                        parts.Any(part => part.Length == 0 || part == "." || part == ".." ||
                            part.IndexOfAny([':', '\0']) >= 0))
                        throw new InvalidDataException("Invalid Minecraft library path.");
                    string rel = string.Join(Path.DirectorySeparatorChar, parts);
                    string target = Path.Combine(libraries, rel);
                    string fullLibraries = Path.GetFullPath(libraries).TrimEnd(Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (!Path.GetFullPath(target).StartsWith(fullLibraries, PathComparison))
                        throw new InvalidDataException("Invalid Minecraft library path.");
                    string[] candidates = new[] { Path.Combine("libraries", rel) };
                    await EnsurePinnedFileAsync(roots, candidates, target, Text(artifact, "sha1").ToLowerInvariant(),
                        ToLong(artifact["size"]), Text(artifact, "url"), token).ConfigureAwait(false);
                }).ConfigureAwait(false);
        }
        if (manifest["assetIndex"] is not JsonObject assetIndex)
            throw new InvalidDataException("Minecraft " + minecraftVersion + " manifest has no asset index.");
        string assetId = Text(assetIndex, "id");
        if (string.IsNullOrWhiteSpace(assetId) || assetId == "." || assetId == ".." ||
            assetId.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            assetId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Invalid Minecraft asset index id.");
        string assetRel = assetId + ".json";
        string assetIndexPath = Path.Combine(assets, "indexes", assetRel);
        await EnsurePinnedFileAsync(roots, new[] { Path.Combine("assets", "indexes", assetRel) }, assetIndexPath,
            Text(assetIndex, "sha1").ToLowerInvariant(), ToLong(assetIndex["size"]), Text(assetIndex, "url"),
            ct).ConfigureAwait(false);
        string assetText = await File.ReadAllTextAsync(assetIndexPath, ct).ConfigureAwait(false);
        JsonObject assetDocument = JsonNode.Parse(assetText) as JsonObject ??
            throw new InvalidDataException("Invalid Minecraft asset index.");
        if (assetDocument["objects"] is JsonObject objects)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(context.T("正在整理 Minecraft 资源文件（首次会复用已有文件并下载缺失项）……",
                "Collecting Minecraft asset files (existing files are reused and missing ones downloaded)...",
                "正在整理 Minecraft 資源檔案（首次會重用既有檔案並下載缺少的項目）……"));
            var uniqueObjects = objects.Select(pair => pair.Value as JsonObject)
                .Where(value => value is not null)
                .Select(value => value!)
                .GroupBy(value => Text(value, "hash"), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).ToList();
            await Parallel.ForEachAsync(uniqueObjects,
                new ParallelOptions { MaxDegreeOfParallelism = 12, CancellationToken = ct },
                async (value, token) =>
                {
                    string hash = Text(value, "hash").ToLowerInvariant();
                    long size = ToLong(value["size"]);
                    if (hash.Length != 40 || !hash.All(Uri.IsHexDigit) || size < 0)
                        throw new InvalidDataException("Invalid Minecraft asset hash or size.");
                    string rel = Path.Combine(hash.Substring(0, 2), hash);
                    string target = Path.Combine(assets, "objects", rel);
                    string address = "https://resources.download.minecraft.net/" + hash.Substring(0, 2) + "/" + hash;
                    await EnsurePinnedFileAsync(roots, new[] { Path.Combine("assets", "objects", rel) }, target, hash, size,
                        address, token).ConfigureAwait(false);
                }).ConfigureAwait(false);
        }
        return new PinnedInputs(libraries, assets, clientJar);
    }

    private async Task<string> EnsureServerJarAsync(string minecraftBase, string minecraftVersion,
        string? manifestOverride, IProgress<string>? progress, bool onlyCandidate, CancellationToken ct)
    {
        string manifestPath = string.IsNullOrWhiteSpace(manifestOverride)
            ? Path.Combine(minecraftBase, "versions", minecraftVersion, minecraftVersion + ".json")
            : manifestOverride;
        string manifestText = await File.ReadAllTextAsync(manifestPath, ct).ConfigureAwait(false);
        JsonObject manifest = JsonNode.Parse(manifestText) as JsonObject ??
            throw new InvalidDataException("Invalid Minecraft version manifest.");
        if (manifest["downloads"]?["server"] is not JsonObject server)
            throw new InvalidDataException("Minecraft " + minecraftVersion + " does not provide a server jar.");
        string url = Text(server, "url");
        string sha1 = Text(server, "sha1").ToLowerInvariant();
        long size = ToLong(server["size"]);
        string folder = Path.Combine(CacheDir, "server-jars");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, minecraftVersion + ".jar");
        if (File.Exists(ExtendedPath(target)) &&
            string.Equals(await Sha1FileAsync(target, ct).ConfigureAwait(false), sha1, StringComparison.OrdinalIgnoreCase))
            return target;
        if (File.Exists(ExtendedPath(target))) File.Delete(ExtendedPath(target));
        if (!onlyCandidate)
        {
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string candidate = Path.Combine(appData, "horizon-launcher", "server-jars", minecraftVersion + ".jar");
                if (File.Exists(candidate) &&
                    string.Equals(await Sha1FileAsync(candidate, ct).ConfigureAwait(false), sha1,
                        StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(candidate, target, true);
                    return target;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
        }
        ct.ThrowIfCancellationRequested();
        progress?.Report(string.Format(CultureInfo.InvariantCulture,
            context.T("正在下载 Minecraft {0} 服务端文件……",
                "Downloading the Minecraft {0} server file...",
                "正在下載 Minecraft {0} 伺服器檔案……"), minecraftVersion));
        await DownloadVerifiedAsync(url, target, size, sha1, "SHA1", null, ct).ConfigureAwait(false);
        return target;
    }

    private async Task<(int ExitCode, string StdOut, string StdErr)> CheckResourcesAsync(string versionDir,
        string resourcesDir, CancellationToken ct)
    {
        string binary = Path.Combine(versionDir, HorizonPlatform.Current.PrepareBinary);
        if (!File.Exists(binary))
            throw new FileNotFoundException(context.T("Horizon 的 horizon-prepare 不存在。",
                "Horizon's horizon-prepare executable is missing.",
                "Horizon 的 horizon-prepare 不存在。"), binary);
        return await RunProcessAsync(binary,
            new[] { "--check", "--root", versionDir, "--output", resourcesDir },
            versionDir, 120000, ct).ConfigureAwait(false);
    }

    public async Task<string> PrepareResourcesAsync(HorizonBuild build, IProgress<string>? progress,
        CancellationToken ct, string? minecraftBaseOverride = null, string? javaHomeOverride = null,
        bool onlyCandidateBase = false)
    {
        if (build is null) throw new ArgumentNullException(nameof(build));
        HorizonBuild installed = GetInstalledBuild(build.Tag) ??
            throw new InvalidOperationException(context.T("Horizon 版本尚未安装：", "Horizon version is not installed: ",
                "Horizon 版本尚未安裝：") + build.Tag);
        string versionDir = installed.VersionDir;
        string resources = Path.Combine(ResourcesDir, installed.BuildTag);
        var check = await CheckResourcesAsync(versionDir, resources, ct).ConfigureAwait(false);
        if (check.ExitCode == 0) return resources;
        string minecraftVersion = installed.MinecraftVersion;
        if (string.IsNullOrWhiteSpace(minecraftVersion)) minecraftVersion = "26.3";
        string lockPath = Path.Combine(versionDir, "research-lock.json");
        if (!File.Exists(lockPath))
            throw new InvalidDataException("The Horizon build does not contain research-lock.json.");
        string lockText = await File.ReadAllTextAsync(lockPath, ct).ConfigureAwait(false);
        JsonObject lockRoot = JsonNode.Parse(lockText) as JsonObject ??
            throw new InvalidDataException("Invalid Horizon research lock.");
        var acceptedManifests = new List<string>();
        JsonObject? lockMinecraft = lockRoot["minecraft"] as JsonObject;
        if (lockMinecraft is not null)
        {
            string primary = Text(lockMinecraft, "manifest_sha1");
            if (!string.IsNullOrWhiteSpace(primary)) acceptedManifests.Add(primary);
            if (lockMinecraft["accepted_manifest_sha1"] is JsonArray acceptedTokens)
            {
                foreach (JsonNode? item in acceptedTokens)
                {
                    string value = item?.ToString() ?? "";
                    if (!string.IsNullOrWhiteSpace(value)) acceptedManifests.Add(value);
                }
            }
        }
        if (!ValidTag(minecraftVersion) || lockMinecraft is null)
            throw new InvalidDataException("The Horizon build does not identify its Minecraft dependencies.");
        string? minecraftBase = minecraftBaseOverride;
        if (string.IsNullOrWhiteSpace(minecraftBase) && !onlyCandidateBase)
            minecraftBase = FindMinecraftBase(minecraftVersion, null, acceptedManifests);
        if (string.IsNullOrWhiteSpace(minecraftBase) && !onlyCandidateBase)
            minecraftBase = FindMinecraftBase(minecraftVersion);
        if (string.IsNullOrWhiteSpace(minecraftBase))
            minecraftBase = Path.Combine(CacheDir, "minecraft", minecraftVersion);
        Directory.CreateDirectory(minecraftBase);
        string candidateManifest = Path.Combine(minecraftBase, "versions", minecraftVersion, minecraftVersion + ".json");
        string manifestPath;
        if (File.Exists(candidateManifest) &&
            acceptedManifests.Contains(Sha1File(candidateManifest), StringComparer.OrdinalIgnoreCase))
        {
            manifestPath = candidateManifest;
        }
        else
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(context.T("正在下载 Horizon 所需的 Minecraft 版本清单……",
                "Downloading the Minecraft version manifest required by Horizon...",
                "正在下載 Horizon 所需的 Minecraft 版本清單……"));
            manifestPath = await EnsurePinnedManifestAsync(minecraftVersion, lockMinecraft, onlyCandidateBase, ct)
                .ConfigureAwait(false);
        }
        string manifestText = await File.ReadAllTextAsync(manifestPath, ct).ConfigureAwait(false);
        JsonObject manifest = JsonNode.Parse(manifestText) as JsonObject ??
            throw new InvalidDataException("Invalid Minecraft version manifest.");
        int requiredJava = ToInt(lockMinecraft["java_major"]);
        if (requiredJava <= 0) requiredJava = ToInt(manifest["javaVersion"]?["majorVersion"]);
        if (requiredJava <= 0) requiredJava = 25;
        string? javaHome = javaHomeOverride;
        if (!OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(javaHome))
            javaHome = JavaHomeFromPath(javaHome) ?? throw new InvalidDataException("Invalid Horizon Java home.");
        if (string.IsNullOrWhiteSpace(javaHome) && !onlyCandidateBase)
        {
            string? existingJava = await FindJavaHomeAsync(requiredJava, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(existingJava) &&
                await JavaRunsAsync(existingJava, requiredJava, ct).ConfigureAwait(false))
                javaHome = existingJava;
        }
        if (string.IsNullOrWhiteSpace(javaHome))
        {
            string? component = manifest["javaVersion"]?["component"]?.ToString();
            if (!OperatingSystem.IsWindows() && ToInt(manifest["javaVersion"]?["majorVersion"]) != requiredJava)
                component = null;
            javaHome = await EnsureManagedJavaAsync(requiredJava, component, progress, ct).ConfigureAwait(false);
        }
        PinnedInputs pinned = await PreparePinnedInputsAsync(minecraftVersion, manifestPath, minecraftBase, progress,
            onlyCandidateBase, ct).ConfigureAwait(false);
        string jar = await EnsureServerJarAsync(minecraftBase, minecraftVersion, manifestPath, progress,
            onlyCandidateBase, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        progress?.Report(context.T("正在生成 Horizon 游戏资源……", "Generating Horizon game resources...",
            "正在產生 Horizon 遊戲資源……"));
        string binary = Path.Combine(versionDir, HorizonPlatform.Current.PrepareBinary);
        if (!File.Exists(binary))
            throw new FileNotFoundException(context.T("Horizon 的 horizon-prepare 不存在。",
                "Horizon's horizon-prepare executable is missing.",
                "Horizon 的 horizon-prepare 不存在。"), binary);
        string[] arguments =
        [
            "--prepare", "--complete",
            "--root", versionDir,
            "--output", resources,
            "--minecraft-dir", minecraftBase,
            "--server-jar", jar,
            "--version-json", manifestPath,
            "--client-jar", pinned.ClientJar,
            "--libraries-dir", pinned.LibrariesDir,
            "--assets-dir", pinned.AssetsDir,
            "--java-home", javaHome!,
            "--progress", "json"
        ];
        var prepare = await RunProcessAsync(binary, arguments, versionDir, 15 * 60 * 1000, ct).ConfigureAwait(false);
        if (prepare.ExitCode != 0)
        {
            string detail = (prepare.StdOut.Trim() + "\n" + prepare.StdErr.Trim()).Trim();
            if (detail.Length > 1800) detail = detail.Substring(detail.Length - 1800);
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,
                context.T("准备 Horizon 资源失败（退出码 {0}）：{1}",
                    "Failed to prepare Horizon resources (exit code {0}): {1}",
                    "準備 Horizon 資源失敗（結束碼 {0}）：{1}"), prepare.ExitCode, detail));
        }
        var verify = await CheckResourcesAsync(versionDir, resources, ct).ConfigureAwait(false);
        if (verify.ExitCode != 0)
            throw new InvalidOperationException(context.T("Horizon 资源准备后仍未通过检查：",
                "Horizon resources still failed validation after preparation: ",
                "Horizon 資源準備後仍未通過檢查：") + verify.StdOut.Trim());
        return resources;
    }

    public async Task<HorizonLaunchPlan> LaunchAsync(HorizonBuild? build, HorizonLaunchSession? session,
        string? preparedResources, CancellationToken ct, bool startProcess = true,
        string? minecraftBaseOverride = null, string? javaHomeOverride = null,
        IProgress<string>? progress = null)
    {
        string sessionJson = BuildSessionJson(session);
        HorizonBuild? installed = build is null ? null : GetInstalledBuild(build.Tag);
        if (installed is null)
            throw new InvalidOperationException(context.T("Horizon 版本尚未安装。", "Horizon version is not installed.",
                "Horizon 版本尚未安裝。"));
        string resources = string.IsNullOrWhiteSpace(preparedResources)
            ? await PrepareResourcesAsync(installed, progress, ct, minecraftBaseOverride, javaHomeOverride).ConfigureAwait(false)
            : preparedResources;
        string instanceGameDir = installed.GameDir;
        Directory.CreateDirectory(instanceGameDir);
        string playerName = session!.Name.Trim();
        if (playerName.Length == 0) playerName = "Player";
        string arguments = BuildLaunchArguments(resources, instanceGameDir, playerName) + " --session-stdin";
        string executable = Path.Combine(installed.VersionDir, HorizonPlatform.Current.ClientBinary);
        var plan = new HorizonLaunchPlan
        {
            Executable = executable,
            Arguments = arguments,
            WorkingDirectory = instanceGameDir,
            ResourcesDirectory = resources
        };
        if (!File.Exists(executable))
            throw new FileNotFoundException(context.T("Horizon 客户端不存在。", "Horizon client does not exist.",
                "Horizon 用戶端不存在。"), executable);
        if (startProcess)
        {
            ct.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(plan.Executable)
            {
                UseShellExecute = false,
                WorkingDirectory = instanceGameDir,
                CreateNoWindow = true,
                RedirectStandardInput = true
            };
            info.ArgumentList.Add("--resources");
            info.ArgumentList.Add(resources);
            info.ArgumentList.Add("--game-dir");
            info.ArgumentList.Add(instanceGameDir);
            info.ArgumentList.Add("--home");
            info.ArgumentList.Add(instanceGameDir);
            info.ArgumentList.Add("--name");
            info.ArgumentList.Add(playerName);
            info.ArgumentList.Add("--session-stdin");
            info.Environment["HORIZON_HOME"] = instanceGameDir;
            Process? process = Process.Start(info);
            if (process is null)
                throw new InvalidOperationException("Failed to start the Horizon client process.");
            plan.StartedProcess = process;
            try
            {
                await process.StandardInput.WriteAsync(sessionJson).ConfigureAwait(false);
                await process.StandardInput.FlushAsync().ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
                throw;
            }
        }
        return plan;
    }
}
