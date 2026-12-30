using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.Updates;

internal sealed class StagedUpdate
{
    public string Directory { get; init; } = "";
    public string ArchivePath { get; init; } = "";
    public string ArchiveName { get; init; } = "";
    public string PayloadRoot { get; init; } = "";
    public string LauncherRelative { get; init; } = "";
    public string TargetPath { get; init; } = "";
    public string TargetRoot { get; init; } = "";
    public string OldAssemblyHash { get; init; } = "";
    public string PlanHash { get; init; } = "";
    public long OldTargetSize { get; init; }
    public string OldTargetHash { get; init; } = "";
    public long NewTargetSize { get; init; }
    public string NewTargetHash { get; init; } = "";
    public string ArchiveSha256 { get; init; } = "";
    public long ArchiveSize { get; init; }
    public string Tag { get; init; } = "";
    public string Version { get; init; } = "";
    public string ReleasePage { get; init; } = "";
    public bool UserApproved { get; init; }
}

internal static class UpdateInstaller
{
    private const string UpdatesDisabled = "Launcher updates are disabled in the online sign-in edition.";
    private const long MaxPayloadSize = 2L * 1024 * 1024 * 1024;
    private const int MaxMetadataBytes = 4096;
    private static readonly Regex ReservedName = new(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static async Task<StagedUpdate> StageAsync(DesktopContext context, UpdateReleaseInfo release,
        UpdateCandidate candidate, bool userApproved, CancellationToken ct)
    {
        if (LaunchPolicy.OnlineOnly) throw new InvalidOperationException(UpdatesDisabled);
        if (candidate.Platform != UpdatePlatform.Current()?.Id ||
            candidate.IsWindowsExe != OperatingSystem.IsWindows() ||
            (candidate.IsWindowsExe && candidate.Sha256.Length != 64))
            throw new InvalidDataException("The update is not for this launcher platform.");
        string updates = Path.Combine(context.Data, "Updates");
        Directory.CreateDirectory(updates);
        string directory = Path.Combine(updates, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string archivePath = Path.Combine(directory, candidate.Archive.Name);
        string payloadDirectory = Path.Combine(directory, "payload");
        try
        {
            string targetPath = ResolveTargetPath();
            if (!File.Exists(targetPath)) throw new FileNotFoundException("Launcher executable was not found");
            string targetRoot = TargetRoot(targetPath);
            if (candidate.IsWindowsExe)
            {
                // WindowsHost loads its own private dependencies from a cache. Install the
                // verified EXE under the actual local name, even when the user renamed it.
                if (!targetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Expected a Windows executable.");
                Directory.CreateDirectory(payloadDirectory);
                archivePath = Path.Combine(payloadDirectory, Path.GetFileName(targetPath));
            }
            string oldAssembly = Path.Combine(Path.GetDirectoryName(targetPath)!, "JimmCL.dll");
            string oldAssemblyHash = !candidate.IsWindowsExe && File.Exists(oldAssembly)
                ? await HashFileAsync(oldAssembly, ct).ConfigureAwait(false) : "-";
            string oldHash = await HashFileAsync(targetPath, ct).ConfigureAwait(false);
            long oldSize = new FileInfo(targetPath).Length;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            var token = timeout.Token;
            string expectedHash = await DownloadChecksumAsync(context, candidate, token).ConfigureAwait(false);
            if (candidate.Sha256.Length > 0 &&
                !candidate.Sha256.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update SHA-256 metadata does not match the checksum file");
            await DownloadArchiveAsync(context, candidate, archivePath, expectedHash, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            (string PayloadRoot, string LauncherRelative) extracted;
            if (candidate.IsWindowsExe)
            {
                ValidateWindowsExecutable(archivePath, candidate.Platform);
                extracted = (payloadDirectory, Path.GetFileName(targetPath));
            }
            else
            {
                extracted = await ExtractAsync(archivePath, payloadDirectory, targetPath, token).ConfigureAwait(false);
            }
            string launcherPath = Path.Combine(extracted.PayloadRoot,
                extracted.LauncherRelative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(launcherPath)) throw new InvalidDataException("Update archive has no launcher payload");
            long newSize = new FileInfo(launcherPath).Length;
            if (newSize <= 0) throw new InvalidDataException("Update launcher is empty");
            string newHash = await HashFileAsync(launcherPath, token).ConfigureAwait(false);
            if (candidate.IsWindowsExe && (newSize != candidate.Archive.Size || newHash != expectedHash))
                throw new InvalidDataException("The downloaded executable changed during staging.");

            string planHash = await WritePlanAsync(directory, extracted.PayloadRoot, extracted.LauncherRelative,
                targetRoot, targetPath, oldAssemblyHash, oldHash, token).ConfigureAwait(false);
            var staged = new StagedUpdate
            {
                Directory = directory,
                ArchivePath = archivePath,
                ArchiveName = candidate.Archive.Name,
                PayloadRoot = extracted.PayloadRoot,
                LauncherRelative = extracted.LauncherRelative,
                TargetPath = targetPath,
                TargetRoot = targetRoot,
                OldAssemblyHash = oldAssemblyHash,
                PlanHash = planHash,
                OldTargetSize = oldSize,
                OldTargetHash = oldHash,
                NewTargetSize = newSize,
                NewTargetHash = newHash,
                ArchiveSha256 = expectedHash,
                ArchiveSize = candidate.Archive.Size,
                Tag = release.Tag,
                Version = release.Version,
                ReleasePage = release.PageUrl,
                UserApproved = userApproved
            };
            await WriteManifestAsync(staged, token).ConfigureAwait(false);
            return staged;
        }
        catch
        {
            TryDeleteDirectory(directory);
            throw;
        }
    }

    internal static void ValidateWindowsExecutable(string path, string platform)
    {
        var expected = platform switch
        {
            "win-x64" => Machine.Amd64,
            "win-arm64" => Machine.Arm64,
            "win-x86" => Machine.I386,
            _ => throw new InvalidDataException("Unsupported Windows update architecture.")
        };
        try
        {
            using var input = File.OpenRead(path);
            using var reader = new PEReader(input);
            var headers = reader.PEHeaders;
            var flags = headers.CoffHeader.Characteristics;
            if (headers.CoffHeader.Machine != expected || (flags & Characteristics.Dll) != 0 ||
                (flags & Characteristics.ExecutableImage) == 0 ||
                headers.PEHeader is not { Subsystem: Subsystem.WindowsGui, AddressOfEntryPoint: > 0 })
                throw new InvalidDataException("The update is not a matching Windows launcher executable.");
        }
        catch (BadImageFormatException error)
        {
            throw new InvalidDataException("Invalid Windows update executable.", error);
        }
    }

    private static string TargetRoot(string executable)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(executable)!);
        string host = OperatingSystem.IsWindows() ? "JimmCL.exe" : "JimmCL";
        if (!string.Equals(Path.GetFileName(executable), host, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return directory.FullName;
        if (!OperatingSystem.IsMacOS()) return directory.FullName;
        if (directory.Name == "MacOS" && directory.Parent?.Name == "Contents" &&
            directory.Parent.Parent is { } bundle && bundle.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(Path.Combine(bundle.FullName, "Contents", "Info.plist")))
            return bundle.FullName;
        return directory.FullName;
    }

    private static bool IsPackagedTarget(string executable)
    {
        string directory = Path.GetDirectoryName(executable)!;
        string host = OperatingSystem.IsWindows() ? "JimmCL.exe" : "JimmCL";
        if (!string.Equals(Path.GetFileName(executable), host,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return false;
        if (!OperatingSystem.IsMacOS()) return true;
        var info = new DirectoryInfo(directory);
        return info.Name == "MacOS" && info.Parent?.Name == "Contents" &&
            info.Parent.Parent is { } bundle && bundle.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(Path.Combine(bundle.FullName, "Contents", "Info.plist"));
    }

    // The native apphost often has the same SHA across releases. Record the managed assembly
    // and every destination too, so another update during download or shutdown is detected.
    private static async Task<string> WritePlanAsync(string directory, string payloadRoot, string launcher,
        string targetRoot, string targetPath, string oldAssembly, string oldHost, CancellationToken ct)
    {
        var lines = new StringBuilder();
        string assembly = OperatingSystem.IsMacOS() ? "Contents/MacOS/JimmCL.dll" : "JimmCL.dll";
        string fullTarget = Path.GetFullPath(targetPath);
        IEnumerable<string> files = OperatingSystem.IsWindows() ? [launcher] :
            Directory.EnumerateFiles(payloadRoot, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(payloadRoot, file).Replace('\\', '/'))
            .OrderBy(relative => relative == launcher ? 2 : relative == assembly ? 1 : 0);
        foreach (string relative in files)
        {
            ct.ThrowIfCancellationRequested();
            string local = targetRoot;
            foreach (string part in relative.Split('/'))
            {
                local = Path.Combine(local, part);
                if (File.Exists(local) || Directory.Exists(local))
                {
                    FileSystemInfo info = Directory.Exists(local)
                        ? new DirectoryInfo(local) : new FileInfo(local);
                    if (info.LinkTarget is not null)
                        throw new InvalidDataException($"Cannot update a linked file or directory: {relative}");
                }
            }
            if (Directory.Exists(local)) throw new InvalidDataException($"Expected a file at {relative}");
            string previous = File.Exists(local) ? await HashFileAsync(local, ct).ConfigureAwait(false) : "-";
            bool isTarget = string.Equals(Path.GetFullPath(local), fullTarget,
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if ((isTarget && previous != oldHost) ||
                (relative == assembly && previous != oldAssembly))
                throw new InvalidDataException("Launcher changed during update download.");
            string source = Path.Combine(payloadRoot, relative);
            string incoming = await HashFileAsync(source, ct).ConfigureAwait(false);
            bool executable = !OperatingSystem.IsWindows() &&
                File.GetUnixFileMode(source).HasFlag(UnixFileMode.UserExecute);
            lines.Append(incoming).Append('|').Append(previous).Append('|')
                .Append(executable ? "755" : "644").Append('|').Append(relative).Append('\n');
        }
        byte[] plan = Encoding.UTF8.GetBytes(lines.ToString());
        await File.WriteAllBytesAsync(Path.Combine(directory, "files.txt"), plan, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(SHA256.HashData(plan));
    }

    private static string ResolveTargetPath()
    {
        string? process = Environment.ProcessPath;
        string candidate = !string.IsNullOrWhiteSpace(process) ? process :
            Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "JimmCL.exe" : "JimmCL");
        try
        {
            var info = new FileInfo(candidate);
            if (info.Exists && info.LinkTarget is not null &&
                info.ResolveLinkTarget(true) is FileInfo resolved)
                candidate = resolved.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        candidate = Path.GetFullPath(candidate);
        return OperatingSystem.IsWindows() ? candidate : UnixTargetPath(candidate);
    }

    // The lite launcher execs the SDK apphost. Always install and verify updates
    // against the public entry point shared with self-contained packages.
    internal static string UnixTargetPath(string process)
    {
        if (Path.GetFileName(process) != "JimmCL.native") return process;
        string launcher = Path.Combine(Path.GetDirectoryName(process)!, "JimmCL");
        if (OperatingSystem.IsMacOS() && !IsPackagedTarget(launcher))
            throw new IOException("The JimmCL app bundle is incomplete.");
        foreach (string path in new[] { process, launcher, launcher + ".dll", launcher + ".portable.json" })
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.LinkTarget is not null || file.Length == 0)
                throw new IOException("The JimmCL lite package is incomplete or contains a link.");
        }
        return launcher;
    }

    private static async Task<string> DownloadChecksumAsync(DesktopContext context, UpdateCandidate candidate,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, candidate.Checksum.Url);
        AddHeaders(request);
        using var response = await context.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long declared && declared > MaxMetadataBytes)
            throw new InvalidDataException("SHA-256 file is too large");
        byte[] bytes = await ReadLimitedAsync(response, MaxMetadataBytes, ct).ConfigureAwait(false);
        if (candidate.Checksum.Size > 0 && bytes.LongLength != candidate.Checksum.Size)
            throw new InvalidDataException("SHA-256 file size mismatch");
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { throw new InvalidDataException("Invalid SHA-256 file encoding"); }
        return UpdateReleaseParser.ParseChecksum(text, candidate.Archive.Name);
    }

    private static async Task DownloadArchiveAsync(DesktopContext context, UpdateCandidate candidate,
        string destination, string expectedHash, CancellationToken ct)
    {
        bool created = false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, candidate.Archive.Url);
            AddHeaders(request);
            using var response = await context.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long declared && declared != candidate.Archive.Size)
                throw new InvalidDataException("Update size mismatch");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 81920, true))
            {
                created = true;
                byte[] buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > candidate.Archive.Size)
                        throw new InvalidDataException("Update is larger than advertised");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }
                if (total != candidate.Archive.Size)
                    throw new InvalidDataException("Update is incomplete");
            }
            if (new FileInfo(destination).Length != candidate.Archive.Size)
                throw new InvalidDataException("Update size mismatch");
            string actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update SHA-256 mismatch");
        }
        catch
        {
            if (created && File.Exists(destination))
            {
                try { File.Delete(destination); } catch { }
            }
            throw;
        }
    }

    private static void AddHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("User-Agent",
            "JimmCL-Desktop-Updater/" + UpdateReleaseParser.CurrentVersion());
        request.Headers.TryAddWithoutValidation("Accept", "application/octet-stream");
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int maximum,
        CancellationToken ct)
    {
        using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[4096];
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > maximum) throw new InvalidDataException("Response is too large");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    internal static async Task<(string PayloadRoot, string LauncherRelative)> ExtractAsync(string archivePath,
        string payloadDirectory, string targetPath, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
            throw new InvalidDataException("Windows updates require an EXE, not an archive.");
        Directory.CreateDirectory(payloadDirectory);
        string rootFull = Path.GetFullPath(payloadDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var files = new List<string>();
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count is 0 or > 100000)
            throw new InvalidDataException("Invalid update archive");
        long declaredTotal = 0;
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string normalized = SafeEntryPath(entry.FullName, out bool isDirectory);
            if (entry.Length < 0 || entry.Length > MaxPayloadSize)
                throw new InvalidDataException("Invalid update archive entry size");
            declaredTotal = checked(declaredTotal + entry.Length);
            if (declaredTotal > MaxPayloadSize)
                throw new InvalidDataException("Update archive is too large");
            int fileType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (fileType == 0xA000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Update archive contains a link");
            string relativeOs = normalized.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar);
            string destination = Path.GetFullPath(Path.Combine(payloadDirectory, relativeOs));
            if (!destination.StartsWith(rootFull, StringComparison.Ordinal))
                throw new InvalidDataException("Invalid update archive path");
            if (isDirectory)
            {
                Directory.CreateDirectory(destination);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (File.Exists(destination) || Directory.Exists(destination))
                throw new InvalidDataException("Duplicate update archive entry");
            await using (var input = entry.Open())
            await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[81920];
                long written = 0;
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    written += read;
                    if (written > entry.Length || written > MaxPayloadSize)
                        throw new InvalidDataException("Invalid update archive entry");
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }
                if (written != entry.Length)
                    throw new InvalidDataException("Update archive entry is incomplete");
            }
            int permissions = (entry.ExternalAttributes >> 16) & 0x1FF;
            if (!OperatingSystem.IsWindows() && permissions != 0)
                File.SetUnixFileMode(destination, (UnixFileMode)permissions);
            files.Add(normalized);
        }
        if (files.Count == 0) throw new InvalidDataException("Update archive contains no files");

        bool packaged = IsPackagedTarget(targetPath);
        string fullLauncher = FindLauncher(files, Path.GetFileName(targetPath));
        string prefix = "";
        if (packaged && OperatingSystem.IsMacOS())
        {
            if (!files.All(file => file.StartsWith("JimmCL.app/", StringComparison.Ordinal)))
                throw new InvalidDataException("Unexpected macOS bundle directory.");
            prefix = "JimmCL.app/";
        }
        else if (PathEndsWithRelative(targetPath, fullLauncher))
        {
            prefix = "";
        }
        else
        {
            bool matched = false;
            for (int slash = fullLauncher.IndexOf('/'); slash >= 0;
                 slash = fullLauncher.IndexOf('/', slash + 1))
            {
                string candidate = fullLauncher[(slash + 1)..];
                if (candidate.Length == 0 || !PathEndsWithRelative(targetPath, candidate)) continue;
                prefix = fullLauncher[..(slash + 1)];
                matched = true;
                break;
            }
            if (!matched)
            {
                var firstSegments = files.Select(file =>
                {
                    int slash = file.IndexOf('/');
                    return slash > 0 ? file[..slash] : null;
                }).ToArray();
                if (firstSegments.All(segment => segment is not null) &&
                    firstSegments.Distinct(StringComparer.Ordinal).Count() == 1 &&
                    !firstSegments[0]!.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                {
                    string candidateRoot = Path.Combine(payloadDirectory,
                        firstSegments[0]!.Replace('/', Path.DirectorySeparatorChar));
                    if (Directory.Exists(candidateRoot)) prefix = firstSegments[0]! + "/";
                }
            }
        }
        string payloadRoot = prefix.Length == 0 ? payloadDirectory :
            Path.Combine(payloadDirectory, prefix.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
        var relativeFiles = files
            .Where(file => prefix.Length == 0 || file.StartsWith(prefix, StringComparison.Ordinal))
            .Select(file => prefix.Length == 0 ? file : file[prefix.Length..])
            .Where(file => file.Length > 0)
            .ToList();
        if (relativeFiles.Count == 0) throw new InvalidDataException("Update archive contains no launcher payload");
        string launcher = fullLauncher.StartsWith(prefix, StringComparison.Ordinal)
            ? fullLauncher[prefix.Length..] : fullLauncher;
        if (packaged)
        {
            string expectedLauncher = OperatingSystem.IsMacOS() ? "Contents/MacOS/JimmCL" :
                OperatingSystem.IsWindows() ? "JimmCL.exe" : "JimmCL";
            string assembly = OperatingSystem.IsMacOS() ? "Contents/MacOS/JimmCL.dll" : "JimmCL.dll";
            if (!string.Equals(launcher, expectedLauncher, StringComparison.Ordinal) ||
                !relativeFiles.Contains(launcher) || !relativeFiles.Contains(assembly) ||
                (OperatingSystem.IsMacOS() && !relativeFiles.Contains("Contents/Info.plist")))
                throw new InvalidDataException("The update is missing the expected JimmCL package layout.");
        }
        if (!OperatingSystem.IsWindows())
        {
            string launcherPath = Path.Combine(payloadRoot,
                launcher.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(launcherPath)) MakeExecutable(launcherPath);
            if (packaged && relativeFiles.Contains(launcher + ".native"))
            {
                string native = launcherPath + ".native";
                UnixTargetPath(native);
                MakeExecutable(native);
            }

            static void MakeExecutable(string path)
            {
                var mode = File.GetUnixFileMode(path);
                File.SetUnixFileMode(path,
                    mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }
        }
        return (payloadRoot, launcher);
    }

    private static string FindLauncher(List<string> files, string targetFileName)
    {
        var ordered = files
            .OrderBy(file => file.Count(character => character == '/'))
            .ThenBy(file => file, StringComparer.Ordinal)
            .ToList();
        string? exact = ordered.FirstOrDefault(file =>
            string.Equals(Path.GetFileName(file), targetFileName, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        string[] known = ["JimmCL.exe", "JimmCL", "JimmCL.Desktop.exe", "JimmCL.Desktop"];
        foreach (string name in known)
        {
            string? match = ordered.FirstOrDefault(file =>
                string.Equals(Path.GetFileName(file), name, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        string? prefixed = ordered.FirstOrDefault(file =>
            Path.GetFileName(file).StartsWith("JimmCL", StringComparison.OrdinalIgnoreCase));
        if (prefixed is not null) return prefixed;
        if (OperatingSystem.IsWindows())
        {
            string? executable = ordered.FirstOrDefault(file =>
                file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (executable is not null) return executable;
        }
        return ordered[0];
    }

    private static bool PathEndsWithRelative(string targetPath, string relative)
    {
        if (string.IsNullOrEmpty(relative)) return false;
        string target = Path.GetFullPath(targetPath);
        string suffix = relative.Replace('/', Path.DirectorySeparatorChar);
        if (!target.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;
        int start = target.Length - suffix.Length;
        return start == 0 || target[start - 1] == Path.DirectorySeparatorChar ||
            target[start - 1] == Path.AltDirectorySeparatorChar;
    }

    private static string SafeEntryPath(string raw, out bool isDirectory)
    {
        if (string.IsNullOrEmpty(raw)) throw new InvalidDataException("Invalid update archive path");
        string normalized = raw.Replace('\\', '/');
        if (normalized.IndexOf('\0') >= 0) throw new InvalidDataException("Invalid update archive path");
        isDirectory = normalized.EndsWith('/');
        normalized = normalized.TrimEnd('/');
        if (normalized.Length == 0 || normalized.StartsWith('/')) throw new InvalidDataException("Invalid update archive path");
        foreach (string part in normalized.Split('/'))
        {
            if (part.Length == 0 || part is "." or ".." ||
                part != part.TrimEnd(' ', '.') ||
                part.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0 ||
                part.Any(char.IsControl) || ReservedName.IsMatch(part))
                throw new InvalidDataException("Invalid update archive path");
        }
        return normalized + (isDirectory ? "/" : "");
    }

    private static async Task WriteManifestAsync(StagedUpdate update, CancellationToken ct)
    {
        var manifest = new JsonObject
        {
            ["version"] = update.Version,
            ["tag"] = update.Tag,
            ["archive"] = update.ArchiveName,
            ["sha256"] = update.ArchiveSha256,
            ["size"] = update.ArchiveSize,
            ["target"] = update.TargetPath,
            ["targetRoot"] = update.TargetRoot,
            ["planHash"] = update.PlanHash,
            ["oldAssemblyHash"] = update.OldAssemblyHash,
            ["oldTargetHash"] = update.OldTargetHash,
            ["oldTargetSize"] = update.OldTargetSize,
            ["newTargetHash"] = update.NewTargetHash,
            ["newTargetSize"] = update.NewTargetSize,
            ["launcher"] = update.LauncherRelative,
            ["releasePage"] = update.ReleasePage
        };
        await File.WriteAllTextAsync(Path.Combine(update.Directory, "update.json"),
            manifest.ToJsonString(), ct).ConfigureAwait(false);
    }

    public static bool VerifyStaged(StagedUpdate update, out string reason)
    {
        if (LaunchPolicy.OnlineOnly)
        {
            reason = UpdatesDisabled;
            return false;
        }
        try
        {
            string target = ResolveTargetPath();
            string plan = Path.Combine(update.Directory, "files.txt");
            if (OperatingSystem.IsWindows())
            {
                // Never apply a file list from a multi-file package to a Windows install.
                if (target != update.TargetPath || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    !update.ArchiveName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    update.LauncherRelative != Path.GetFileName(target) ||
                    update.PayloadRoot != Path.Combine(update.Directory, "payload") ||
                    update.ArchivePath != LauncherSourcePath(update) ||
                    update.NewTargetSize != update.ArchiveSize || update.NewTargetHash != update.ArchiveSha256 ||
                    File.GetAttributes(update.PayloadRoot).HasFlag(FileAttributes.ReparsePoint) ||
                    File.GetAttributes(update.ArchivePath).HasFlag(FileAttributes.ReparsePoint) ||
                    Directory.EnumerateFileSystemEntries(update.PayloadRoot).Count() != 1 ||
                    File.ReadAllText(plan) != $"{update.NewTargetHash}|{update.OldTargetHash}|644|{update.LauncherRelative}\n")
                {
                    reason = "Unexpected Windows update layout.";
                    return false;
                }
            }
            else
            {
                string currentAssembly = Path.Combine(Path.GetDirectoryName(update.TargetPath)!, "JimmCL.dll");
                bool assemblyMatches = update.OldAssemblyHash == "-"
                    ? !File.Exists(currentAssembly)
                    : File.Exists(currentAssembly) && HashFile(currentAssembly) == update.OldAssemblyHash;
                if (!assemblyMatches)
                {
                    reason = "Launcher assembly changed.";
                    return false;
                }
            }
            if (TargetRoot(target) != update.TargetRoot || HashFile(plan) != update.PlanHash)
            {
                reason = "Launcher or update file list changed.";
                return false;
            }
            if (!File.Exists(update.ArchivePath))
            {
                reason = "Staged update is missing";
                return false;
            }
            if (new FileInfo(update.ArchivePath).Length != update.ArchiveSize)
            {
                reason = "Staged update size changed";
                return false;
            }
            if (!HashFile(update.ArchivePath).Equals(update.ArchiveSha256, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Staged update hash changed";
                return false;
            }
            string launcher = LauncherSourcePath(update);
            if (!File.Exists(launcher))
            {
                reason = "Staged launcher is missing";
                return false;
            }
            if (new FileInfo(launcher).Length != update.NewTargetSize ||
                !HashFile(launcher).Equals(update.NewTargetHash, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Staged launcher hash changed";
                return false;
            }
            string payloadFull = Path.GetFullPath(update.PayloadRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (string line in File.ReadAllLines(Path.Combine(update.Directory, "files.txt"), Encoding.UTF8))
            {
                string[] parts = line.Split('|');
                if (parts.Length != 4 || parts[0].Length != 64 || parts[3].Length == 0)
                {
                    reason = "Staged file list is invalid";
                    return false;
                }
                string source = Path.GetFullPath(Path.Combine(update.PayloadRoot,
                    parts[3].Replace('/', Path.DirectorySeparatorChar)));
                if (!source.StartsWith(payloadFull, StringComparison.Ordinal) ||
                    !File.Exists(source) || !HashFile(source).Equals(parts[0], StringComparison.OrdinalIgnoreCase))
                {
                    reason = "Staged payload changed";
                    return false;
                }
            }
            if (!File.Exists(update.TargetPath))
            {
                reason = "Target launcher is missing";
                return false;
            }
            if (new FileInfo(update.TargetPath).Length != update.OldTargetSize ||
                !HashFile(update.TargetPath).Equals(update.OldTargetHash, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Launcher changed while waiting; refusing replacement";
                return false;
            }
            reason = "";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            reason = ex.Message;
            return false;
        }
    }

    public static string LauncherSourcePath(StagedUpdate update) =>
        Path.Combine(update.PayloadRoot, update.LauncherRelative.Replace('/', Path.DirectorySeparatorChar));

    public static bool LaunchInstaller(StagedUpdate update, out string? error)
    {
        if (LaunchPolicy.OnlineOnly)
        {
            error = UpdatesDisabled;
            return false;
        }
        try
        {
            ProcessStartInfo info;
            if (OperatingSystem.IsWindows())
            {
                if (!VerifyStaged(update, out string reason))
                {
                    error = reason;
                    return false;
                }
                string helper = Path.Combine(update.Directory, "install-after-exit.ps1");
                using var owner = Process.GetCurrentProcess();
                string script = BuildPowerShellInstaller(update, owner.Id,
                    owner.StartTime.ToUniversalTime().Ticks, helper);
                File.WriteAllText(helper, script, new UTF8Encoding(true));
                string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
                string powershell = Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe");
                if (!File.Exists(powershell)) throw new FileNotFoundException("Windows PowerShell was not found.");
                info = new ProcessStartInfo
                {
                    FileName = powershell,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = update.Directory
                };
                info.ArgumentList.Add("-NoProfile");
                info.ArgumentList.Add("-NonInteractive");
                info.ArgumentList.Add("-WindowStyle");
                info.ArgumentList.Add("Hidden");
                info.ArgumentList.Add("-ExecutionPolicy");
                info.ArgumentList.Add("Bypass");
                info.ArgumentList.Add("-File");
                info.ArgumentList.Add(helper);
            }
            else
            {
                string helper = Path.Combine(update.Directory, "install-after-exit.sh");
                string script = BuildPosixInstaller(update, Environment.ProcessId, helper);
                File.WriteAllText(helper, script.Replace("\r\n", "\n"), new UTF8Encoding(false));
                File.SetUnixFileMode(helper,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                info = new ProcessStartInfo
                {
                    FileName = "/bin/sh",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = update.Directory
                };
                info.ArgumentList.Add(helper);
            }
            using var child = Process.Start(info);
            if (child is null)
            {
                error = "The installer process could not be started";
                return false;
            }
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string BuildPowerShellInstaller(StagedUpdate update, int ownerId, long ownerTicks, string helper)
    {
        // Encode file names as data. Even smart quotes are PowerShell string delimiters.
        string Q(string value) => $"[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{Convert.ToBase64String(Encoding.UTF8.GetBytes(value))}'))";
        string backupExecutable = Path.Combine(update.Directory, "previous-" + Path.GetFileName(update.TargetPath));
        return $$"""
$ErrorActionPreference='Stop'
function Digest([string]$file) {
    $stream=[IO.File]::OpenRead($file)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose(); $stream.Dispose() }
}
function Assert-JimmFile([string]$file, [long]$length, [string]$hash) {
    $info = [IO.FileInfo]::new($file)
    if (!$info.Exists -or ($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $info.Length -ne $length -or (Digest $file) -ne $hash) { throw 'Update file changed.' }
}
$staged = {{Q(update.ArchivePath)}}
$stagedDir = {{Q(update.Directory)}}
$target = {{Q(update.TargetPath)}}
$targetDir = [IO.Path]::GetDirectoryName($target)
$backupExe = {{Q(backupExecutable)}}
$oldHash = {{Q(update.OldTargetHash)}}
$newHash = {{Q(update.NewTargetHash)}}
$oldSize = {{update.OldTargetSize.ToString(CultureInfo.InvariantCulture)}}
$newSize = {{update.NewTargetSize.ToString(CultureInfo.InvariantCulture)}}
$ownerId = {{ownerId.ToString(CultureInfo.InvariantCulture)}}
$ownerTicks = {{ownerTicks.ToString(CultureInfo.InvariantCulture)}}
$helper = {{Q(helper)}}
$planHash = {{Q(update.PlanHash)}}
$updateLock = $null
$temp = $null
$replaced = $false
try {
    $owner = Get-Process -Id $ownerId -ErrorAction SilentlyContinue
    if ($owner -and $owner.StartTime.ToUniversalTime().Ticks -eq $ownerTicks) { $owner.WaitForExit() }
    $lockPath = [IO.Path]::Combine($targetDir,'.jimmcl-exe-update.lock')
    $updateLock = [IO.FileStream]::new($lockPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,
        [IO.FileShare]::None,4096,[IO.FileOptions]::DeleteOnClose)
    if ((Digest ([IO.Path]::Combine($stagedDir,'files.txt'))) -ne $planHash) { throw 'Staged file list changed.' }
    Assert-JimmFile $staged $newSize $newHash
    Assert-JimmFile $target $oldSize $oldHash
    [IO.File]::Copy($target,$backupExe,$false)
    Assert-JimmFile $backupExe $oldSize $oldHash

    # File.Replace must use the target volume, even if the staging area is on another drive.
    $temp = [IO.Path]::Combine($targetDir,'.jimmcl-' + [Guid]::NewGuid().ToString('N'))
    $previous = $temp + '.previous'
    [IO.File]::Copy($staged,$temp,$false)
    Assert-JimmFile $temp $newSize $newHash
    Assert-JimmFile $target $oldSize $oldHash
    [IO.File]::Replace($temp,$target,$previous,$true)
    $replaced = $true
    Assert-JimmFile $previous $oldSize $oldHash
    Assert-JimmFile $target $newSize $newHash
    $replaced = $false
    Remove-Item -LiteralPath $previous -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $staged -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $helper -Force -ErrorAction SilentlyContinue
} catch {
    $message = $_.Exception.Message
    if ($replaced) {
        try {
            # Do not overwrite a subsequent writer's version. Keep the displaced file on any conflict.
            Assert-JimmFile $target $newSize $newHash
            [IO.File]::Replace($previous,$target,$temp,$true)
        } catch { $message += " Rollback failed for " + $target }
    }
    [IO.File]::WriteAllText([IO.Path]::Combine($stagedDir,'update-error.txt'),$message,[Text.Encoding]::UTF8)
    exit 1
} finally {
    if ($temp) { Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue }
    if ($updateLock) { $updateLock.Dispose() }
}
exit 0
""";
    }

    private static string BuildPosixInstaller(StagedUpdate update, int ownerId, string helper)
    {
        string Q(string value) => "'" + value.Replace("'", "'\\''") + "'";
        string backupDirectory = Path.Combine(update.Directory, "backup");
        string launcherSource = LauncherSourcePath(update);
        string backupExecutable = Path.Combine(update.Directory, "previous-" + Path.GetFileName(update.TargetPath));
        string targetDirectory = update.TargetRoot;
        return $$"""
#!/bin/sh
staged={{Q(update.ArchivePath)}}
stagedDir={{Q(update.Directory)}}
payloadRoot={{Q(update.PayloadRoot)}}
launcherSource={{Q(launcherSource)}}
target={{Q(update.TargetPath)}}
targetDir={{Q(targetDirectory)}}
backupExe={{Q(backupExecutable)}}
backupDir={{Q(backupDirectory)}}
oldHash={{Q(update.OldTargetHash)}}
newHash={{Q(update.NewTargetHash)}}
oldSize={{Q(update.OldTargetSize.ToString(CultureInfo.InvariantCulture))}}
newSize={{Q(update.NewTargetSize.ToString(CultureInfo.InvariantCulture))}}
archiveHash={{Q(update.ArchiveSha256)}}
archiveSize={{Q(update.ArchiveSize.ToString(CultureInfo.InvariantCulture))}}
ownerId={{Q(ownerId.ToString(CultureInfo.InvariantCulture))}}
helper={{Q(helper)}}
currentTemp=''
hash_file() {
    if command -v sha256sum >/dev/null 2>&1; then
        sha256sum "$1" | awk '{print $1}'
    elif command -v shasum >/dev/null 2>&1; then
        shasum -a 256 "$1" | awk '{print $1}'
    elif command -v openssl >/dev/null 2>&1; then
        openssl dgst -sha256 "$1" | awk '{print $NF}'
    else
        return 1
    fi
}
size_file() {
    wc -c < "$1" | tr -d '[:space:]'
}
plan="$stagedDir/files.txt"
planHash={{Q(update.PlanHash)}}
macBundle={{(OperatingSystem.IsMacOS() ? "yes" : "no")}}
lock="$targetDir.jimmcl-update-lock"
if [ "$macBundle" = no ]; then lock="$targetDir/.jimmcl-update-lock"; fi
locked=no
journal="$stagedDir/installed.txt"
newBundle=''
oldBundle=''
bundleMoved=no
matches() {
    if [ "$2" = - ]; then
        [ ! -e "$1" ] && [ ! -L "$1" ]
    else
        [ -f "$1" ] && [ ! -L "$1" ] && [ "$(hash_file "$1")" = "$2" ]
    fi
}
rollback() {
    if [ "$macBundle" = yes ]; then
        if [ "$bundleMoved" = yes ] && [ -d "$oldBundle" ]; then
            if [ -d "$targetDir" ] && matches "$target" "$newHash"; then
                mv "$targetDir" "$newBundle" || return
            fi
            if [ ! -e "$targetDir" ]; then mv "$oldBundle" "$targetDir"; fi
        fi
    elif [ -f "$journal" ]; then
        while IFS='|' read -r incoming previous mode rel; do
            dest="$targetDir/$rel"
            backup="$backupDir/$rel"
            matches "$dest" "$incoming" || continue
            if [ "$previous" = - ]; then
                rm -f "$dest"
            elif matches "$backup" "$previous"; then
                cp -p "$backup" "$dest"
            fi
        done < "$journal"
    fi
}
cleanup() {
    if [ -n "$currentTemp" ]; then rm -f "$currentTemp"; fi
    if [ "$locked" = yes ]; then rmdir "$lock" 2>/dev/null || true; fi
}
fail() {
    message=$1
    trap '' HUP INT TERM
    if [ "$locked" = yes ]; then rollback; fi
    cleanup
    printf '%s\n' "$message" > "$stagedDir/update-error.txt"
    exit 1
}
trap 'fail "Update interrupted"' HUP INT TERM
n=0
while kill -0 "$ownerId" 2>/dev/null; do
    [ "$n" -lt 3600 ] || fail 'Owner process remained active'
    n=$((n + 1))
    sleep 1
done
mkdir "$lock" || fail 'Another update is active or the installation is read-only'
locked=yes
matches "$plan" "$planHash" || fail 'Staged file list changed'
matches "$staged" "$archiveHash" && [ "$(size_file "$staged")" = "$archiveSize" ] || fail 'Staged update changed'
matches "$target" "$oldHash" && [ "$(size_file "$target")" = "$oldSize" ] || fail 'Launcher changed while waiting'
matches "$launcherSource" "$newHash" && [ "$(size_file "$launcherSource")" = "$newSize" ] || fail 'Staged launcher changed'
while IFS='|' read -r incoming previous mode rel; do
    matches "$targetDir/$rel" "$previous" || fail 'An update target changed after staging'
    matches "$payloadRoot/$rel" "$incoming" || fail 'Update payload changed'
done < "$plan"
cp -p "$target" "$backupExe" && matches "$backupExe" "$oldHash" || fail 'Cannot preserve rollback launcher'
if [ "$macBundle" = yes ]; then
    # Construct a complete signed bundle on the destination volume before swapping.
    work=$(mktemp -d "$targetDir.jimmcl-update.XXXXXX") || fail 'Cannot prepare bundle'
    newBundle="$work/next.app"
    oldBundle="$work/previous.app"
    mkdir "$newBundle" || fail 'Cannot prepare new bundle'
    while IFS='|' read -r incoming previous mode rel; do
        dest="$newBundle/$rel"
        mkdir -p "$(dirname "$dest")" || fail 'Cannot create bundle directory'
        cp -p "$payloadRoot/$rel" "$dest" && chmod "$mode" "$dest" || fail 'Cannot copy bundle file'
        matches "$dest" "$incoming" || fail 'Replacement copy hash mismatch'
    done < "$plan"
    while IFS='|' read -r incoming previous mode rel; do
        matches "$targetDir/$rel" "$previous" || fail 'App bundle changed during update'
    done < "$plan"
    printf '%s\n' "$oldBundle" > "$stagedDir/previous-bundle.txt" || fail 'Cannot record rollback path'
    bundleMoved=yes
    mv "$targetDir" "$oldBundle" || fail 'Cannot preserve prior app bundle'
    mv "$newBundle" "$targetDir" || fail 'Cannot install app bundle'
else
    mkdir "$backupDir" || fail 'Cannot create backup directory'
    : > "$journal" || fail 'Cannot create rollback list'
    while IFS='|' read -r incoming previous mode rel; do
        dest="$targetDir/$rel"
        backup="$backupDir/$rel"
        matches "$dest" "$previous" || fail 'An update target changed during installation'
        mkdir -p "$(dirname "$dest")" || fail 'Cannot create target directory'
        if [ "$previous" != - ]; then
            mkdir -p "$(dirname "$backup")" || fail 'Cannot create backup directory'
            cp -p "$dest" "$backup" && matches "$backup" "$previous" || fail 'Cannot back up existing file'
        fi
        currentTemp=$(mktemp "$dest.jimmcl-update.XXXXXX") || fail 'Cannot prepare replacement file'
        cp -p "$payloadRoot/$rel" "$currentTemp" && chmod "$mode" "$currentTemp" || fail 'Cannot copy replacement'
        matches "$currentTemp" "$incoming" || fail 'Replacement copy hash mismatch'
        matches "$dest" "$previous" || fail 'Target changed before replacement'
        printf '%s|%s|%s|%s\n' "$incoming" "$previous" "$mode" "$rel" >> "$journal" || fail 'Cannot write rollback list'
        mv -f "$currentTemp" "$dest" || fail 'Cannot replace target file'
        currentTemp=''
    done < "$plan"
fi
matches "$target" "$newHash" && [ "$(size_file "$target")" = "$newSize" ] && [ -x "$target" ] || fail 'Installed launcher verification failed'
trap '' HUP INT TERM
cleanup
rm -rf "$payloadRoot"
rm -f "$staged" "$helper"
exit 0
""";
    }

    internal static async Task<string> HashFileAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, true);
        byte[] hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    internal static void TryDeleteDirectory(string path)
    {
        if (LaunchPolicy.OnlineOnly) return;
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch { }
    }
}
