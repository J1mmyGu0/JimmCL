using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    private static readonly SemaphoreSlim JavaGate = new(1);
    private const string RuntimeManifest =
        "https://piston-meta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";
    private static string JavaExecutable => OperatingSystem.IsWindows() ? "java.exe" : "java";
    private static string RuntimePlatform => Os switch
    {
        "windows" => Arch == Architecture.Arm64 ? "windows-arm64" : "windows-x64",
        "osx" => Arch == Architecture.Arm64 ? "mac-os-arm64" : "mac-os",
        _ => Arch == Architecture.Arm64 ? "linux-arm64" : "linux"
    };

    public static IEnumerable<string> JavaCandidates()
    {
        var paths = new List<string>();
        static void AddHome(List<string> result, string? folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return;
            result.Add(Path.Combine(folder, "bin", JavaExecutable));
            result.Add(Path.Combine(folder, "Contents", "Home", "bin", JavaExecutable));
        }
        AddHome(paths, Environment.GetEnvironmentVariable("JAVA_HOME"));
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator,
                     StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Path.IsPathFullyQualified(folder)) paths.Add(Path.Combine(folder, JavaExecutable));
        }

        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = new List<string> { Path.Combine(user, ".jdks"), Path.Combine(user, ".sdkman", "candidates", "java") };
        if (OperatingSystem.IsWindows())
        {
            foreach (string provider in new[] { "Java", "Eclipse Adoptium", "Microsoft", "Zulu", "BellSoft", "Amazon Corretto" })
                folders.Add(Path.Combine(programs, provider));
        }
        else if (OperatingSystem.IsMacOS())
        {
            folders.Add("/Library/Java/JavaVirtualMachines");
            folders.Add(Path.Combine(user, "Library", "Java", "JavaVirtualMachines"));
            foreach (string prefix in new[] { "/opt/homebrew/opt", "/usr/local/opt" })
                foreach (string version in new[] { "", "@8", "@11", "@17", "@21", "@25" })
                    AddHome(paths, Path.Combine(prefix, "openjdk" + version));
        }
        else folders.AddRange(["/usr/lib/jvm", "/usr/java", "/opt/java"]);
        foreach (string folder in folders.Where(Directory.Exists))
        {
            try
            {
                foreach (string entry in Directory.GetDirectories(folder)) AddHome(paths, entry);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return paths.Where(File.Exists).Distinct(OperatingSystem.IsWindows() ?
            StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    // Read installed metadata without launching an executable just to find its version.
    private static int ReadMajor(string candidate)
    {
        try
        {
            var executable = new FileInfo(candidate);
            string? baseDir = (executable.ResolveLinkTarget(true) as FileInfo ?? executable).Directory?.Parent?.FullName;
            if (baseDir is null) return 0;
            string release = Path.Combine(baseDir, "release");
            if (!File.Exists(release)) return 0;
            string? version = null;
            foreach (string line in File.ReadLines(release))
            {
                string[] pair = line.Split('=', 2);
                if (pair.Length != 2) continue;
                string value = pair[1].Trim('"');
                if (pair[0] == "JAVA_VERSION") version = value;
                if (pair[0] == "OS_ARCH" && !MatchesArchitecture(value)) return 0;
            }
            if (version is null) return 0;
            if (version.StartsWith("1.")) version = version[2..];
            return int.TryParse(version.Split('.', '-', '_')[0], out int major) ? major : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    public Task<string> EnsureJavaAsync(int major, IProgress<string> progress, CancellationToken ct,
        string? component = null) => SelectJavaAsync(major, component, progress, ct);

    private async Task<string> SelectJavaAsync(int major, string? component, IProgress<string> progress,
        CancellationToken ct, LaunchRun? run = null)
    {
        if (major is < 7 or > 99) throw new InvalidDataException("Invalid Java version.");
        var transfer = progress as TaskTransfer;
        transfer?.BeginBatch(0);
        major = Math.Max(8, major);
        string runtimes = Path.Combine(LocalState.DataFolder(), "runtime");
        string destination = Path.Combine(runtimes, $"JimmCL-{RuntimePlatform}-{major}");
        await JavaGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, MaxRecursionDepth = 7,
                AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true
            };
            if (Directory.Exists(runtimes))
                foreach (string folder in Directory.EnumerateDirectories(runtimes, Path.GetFileName(destination) + "*"))
                    foreach (string candidate in Directory.EnumerateFiles(folder, JavaExecutable, options))
                        if (ReadMajor(candidate) == major) return candidate;
            foreach (string candidate in JavaCandidates())
                if (ReadMajor(candidate) == major) return candidate;

            progress.Report($"Java {major} · {RuntimePlatform}");
            Directory.CreateDirectory(runtimes);
            string staging = Path.Combine(runtimes, ".staging-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                component ??= major switch
                {
                    8 => "jre-legacy", 16 => "java-runtime-alpha",
                    17 => "java-runtime-gamma", 21 => "java-runtime-delta", _ => null
                };
                bool available = false;
                if (!string.IsNullOrEmpty(component))
                {
                    try
                    {
                        run?.Report(LaunchStepId.Java, 0.02);
                        available = await DownloadMojangAsync(staging, component, progress, ct, run).ConfigureAwait(false);
                    }
                    catch (HttpRequestException) { /* Fall back to an architecture-matched Temurin release. */ }
                }
                if (!available) await DownloadTemurinAsync(staging, major, ct, run, transfer).ConfigureAwait(false);
                transfer?.BeginBatch(0);
                string java = Directory.EnumerateFiles(staging, JavaExecutable, options)
                    .FirstOrDefault(path => ReadMajor(path) == major)
                    ?? throw new FileNotFoundException($"Java {major} is unavailable for {RuntimePlatform}.");
                string relative = Path.GetRelativePath(staging, java);
                if (Directory.Exists(destination)) destination += "-" + Guid.NewGuid().ToString("N");
                Directory.Move(staging, destination);
                return Path.Combine(destination, relative);
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }
        finally { JavaGate.Release(); }
    }

    private static async Task<bool> DownloadMojangAsync(string staging, string component, IProgress<string> progress,
        CancellationToken ct, LaunchRun? run = null)
    {
        var index = await JsonFromAsync(RuntimeManifest, ct).ConfigureAwait(false);
        var manifest = (index[RuntimePlatform]?[component] as JsonArray)?.FirstOrDefault()?["manifest"];
        if (manifest is null) return false;
        string metadata = Path.Combine(staging, "runtime.json");
        await FetchAsync(Artifact.From(manifest, metadata), true, ct, run, progress as TaskTransfer).ConfigureAwait(false);
        var files = (await ReadAsync(metadata, ct).ConfigureAwait(false))["files"]!.AsObject();
        var downloads = new List<Artifact>();
        var executables = new List<string>();
        var links = new List<(string Location, string Target)>();
        foreach (var (name, node) in files)
        {
            string path = RelativeFile(staging, name);
            switch (node!["type"]?.ToString())
            {
                case "file":
                    downloads.Add(Artifact.From(node["downloads"]!["raw"], path));
                    if (node["executable"]?.GetValue<bool>() == true) executables.Add(path);
                    break;
                case "directory": Directory.CreateDirectory(path); break;
                case "link":
                    string target = node["target"]!.ToString();
                    string full = Path.GetFullPath(target, Path.GetDirectoryName(path)!);
                    if (!full.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        throw new InvalidDataException("Unexpected Java runtime link destination.");
                    links.Add((path, target));
                    break;
            }
        }
        run?.Report(LaunchStepId.Java, 0.05);
        await FetchAllAsync(downloads, true, "Java", progress, ct,
            (done, total) => run?.Report(LaunchStepId.Java, 0.05 + (total == 0 ? 0d : 0.9 * done / total)), run)
            .ConfigureAwait(false);
        if (!OperatingSystem.IsWindows())
            foreach (string path in executables)
                File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
        foreach (var (path, target) in links)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (Directory.Exists(Path.GetFullPath(target, Path.GetDirectoryName(path)!)))
                Directory.CreateSymbolicLink(path, target);
            else File.CreateSymbolicLink(path, target);
        }
        return true;
    }

    private static async Task DownloadTemurinAsync(string staging, int major, CancellationToken ct, LaunchRun? run,
        TaskTransfer? transfer)
    {
        transfer?.BeginBatch(0);
        string os = OperatingSystem.IsMacOS() ? "mac" : Os;
        string architecture = Arch == Architecture.Arm64 ? "aarch64" : "x64";
        string url = $"https://api.adoptium.net/v3/assets/latest/{major}/hotspot?architecture={architecture}&os={os}&image_type=";
        var versions = (await JsonFromAsync(url + "jre", ct).ConfigureAwait(false)).AsArray();
        if (versions.Count == 0) versions = (await JsonFromAsync(url + "jdk", ct).ConfigureAwait(false)).AsArray();
        var package = versions.FirstOrDefault()?["binary"]?["package"]
            ?? throw new FileNotFoundException($"No Temurin Java {major} for {RuntimePlatform}.");
        string archive = Path.Combine(staging, "temurin.archive");
        await FetchStandaloneAsync(new Artifact(archive, package["link"]!.ToString(), null, package["size"]!.GetValue<long>(),
            package["checksum"]!.ToString()), ct, transfer, run).ConfigureAwait(false);
        var destination = Directory.CreateDirectory(Path.Combine(staging, "temurin"));
        if (OperatingSystem.IsWindows()) ZipFile.ExtractToDirectory(archive, destination.FullName);
        else
        {
            await using var input = File.OpenRead(archive);
            await using var gzip = new GZipStream(input, CompressionMode.Decompress);
            await TarFile.ExtractToDirectoryAsync(gzip, destination.FullName, false, ct).ConfigureAwait(false);
        }
        File.Delete(archive);
    }
}
