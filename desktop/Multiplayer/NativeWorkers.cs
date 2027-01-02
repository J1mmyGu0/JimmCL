using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using JimmCL.Desktop.Multiplayer.Engine;

namespace JimmCL.Desktop.Multiplayer;

// Only the unmodified upstream workers are started. Their application data and
// control files belong to the launcher, never to a second Terracotta instance.
internal sealed class NativeWorkers(DesktopContext context)
{
    private Process? room;
    private static bool Arm => RuntimeInformation.OSArchitecture switch
    {
        Architecture.Arm64 => true,
        Architecture.X64 => false,
        _ => throw new PlatformNotSupportedException(RuntimeInformation.OSArchitecture.ToString())
    };

    public string InstallUnixRoom(IProgress<string>? progress, CancellationToken ct)
    {
        const string version = TerracottaIntegration.CoreVersion;
        string platform = OperatingSystem.IsMacOS() ? "macos" : "linux";
        string archive = $"terracotta-{version}-{platform}-{(Arm ? "arm64" : "x86_64")}";
        string digest = (platform, Arm) switch
        {
            ("macos", true) => "13de7f9ce8733971b23493fabbe7e16d480f1e0d16a6265b4861f5a01bbecb60",
            ("macos", false) => "16306157d89423ce79fa901cdb75a6386ec1a9b1bd43a5d47c2c47cf01a16b86",
            ("linux", true) => "845285ff264ac5fbc16db1a1605ad190e7fa64196516068cc309de5a1d2bf66d",
            _ => "675c4fd6c74d49ed8165151ba2be5b6582e0af20fb6d912074543c2484b1e10a"
        };
        progress?.Report(context.T("准备陶瓦联机组件", "Preparing Terracotta", "準備陶瓦連線元件"));
        return InstallAsync("Terracotta", archive,
            $"https://github.com/burningtnt/Terracotta/releases/download/v{version}/{archive}-pkg.tar.gz",
            digest, archive, ct).GetAwaiter().GetResult();
    }

    public static string LoliaDigest() => (OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), Arm) switch
    {
        (true, _, false) => "54f4fe38ff263771257d03bd46fec69a2f5cfd6ac76666d025236576b6205067",
        (true, _, true) => "82a68178d839afa2a08da0f836c130afcdda0c6552bafb43bdaf1f0342a2abbc",
        (_, true, false) => "46046af23749da7835ef53aa0a3039676dd4bf8d9d774ae13196a08581959908",
        (_, true, true) => "87ccde54d8d5ae497c48febf21d9e0ece9b76f0b2caa540c3476ecab975944b6",
        (_, _, true) => "e5ac56262b690d260b8260ebc2a3d8ff201c2d11aaa8f824f6e43c0a92c70b21",
        _ => "a1dd0be93a1b3f97a819dbdbac1d547d28e366f45124241a87eae6f9e4a46393"
    };

    public Task<string> InstallLoliaAsync(CancellationToken ct)
    {
        string platform = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string archive = $"LoliaFrp_{platform}_{(Arm ? "arm64" : "amd64")}";
        string extension = OperatingSystem.IsWindows() ? "zip" : "tar.gz";
        string digest = (platform, Arm) switch
        {
            ("windows", false) => "0e7beb3fcd05931b312ba27690859c13fca0d9743ebc242564a58229cb1819e5",
            ("windows", true) => "be8f7b3469f06385a6428f8444004d8779710e0cbb7174194c0211ce071622a6",
            ("darwin", false) => "bf9b21230c04502136de0a65574cf4d85e5e1be0101bbc821e90e0093b9ece08",
            ("darwin", true) => "201faa2d60c7857771255250d7a02363135fe5adeee5aaed3e0c6369786009a9",
            ("linux", true) => "20f5d1ec26d6df6691af7e92488524c93c3a3f795e52c62493325870e84cafcf",
            _ => "5cda0554d6507181a0bb40fdd4770dc213778610324246262c2630ae77ad8dff"
        };
        return InstallAsync("Lolia", "0.71.4-" + archive,
            $"https://github.com/Lolia-FRP/lolia-frp/releases/download/v0.71.4/{archive}.{extension}",
            digest, OperatingSystem.IsWindows() ? "frpc.exe" : "frpc", ct);
    }

    private static bool Verified(string file, string digest)
    {
        if (!File.Exists(file)) return false;
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(digest, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string> InstallAsync(string tool, string release, string url, string digest, string binary, CancellationToken ct)
    {
        var directory = Directory.CreateDirectory(Path.Combine(context.Data, tool, release));
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException(directory.Name);
        string cache = Path.Combine(directory.FullName, "archive");
        string executable = Path.Combine(directory.FullName, binary);
        string temp = Path.Combine(directory.FullName, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            if (!Verified(cache, digest))
            {
                using var client = new HttpClient(new WebPolicy.HttpsOnly(new HttpClientHandler { UseCookies = false }))
                    { MaxResponseContentBufferSize = 64 * 1024 * 1024 };
                byte[] package = await client.GetByteArrayAsync(url, ct).ConfigureAwait(false);
                if (!Convert.ToHexString(SHA256.HashData(package)).Equals(digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(tool + " SHA-256");
                await File.WriteAllBytesAsync(temp, package, ct).ConfigureAwait(false);
                File.Move(temp, cache, true);
            }
            // Always unpack the pinned member, even if a stale executable exists.
            using var input = File.OpenRead(cache);
            if (!Convert.ToHexString(SHA256.HashData(input)).Equals(digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(tool + " SHA-256");
            input.Position = 0;
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (url.EndsWith(".zip", StringComparison.Ordinal))
                {
                    using var zip = new ZipArchive(input, ZipArchiveMode.Read);
                    var entry = zip.Entries.Single(e => e.Name == binary);
                    await using var data = entry.Open();
                    await data.CopyToAsync(output, ct).ConfigureAwait(false);
                }
                else
                {
                    using var gzip = new GZipStream(input, CompressionMode.Decompress);
                    using var tar = new TarReader(gzip);
                    while (tar.GetNextEntry() is { } entry)
                    {
                        if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) ||
                            Path.GetFileName(entry.Name) != binary || entry.DataStream is null) continue;
                        await entry.DataStream.CopyToAsync(output, ct).ConfigureAwait(false);
                        break;
                    }
                }
                if (output.Length == 0) throw new InvalidDataException(binary);
            }
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.Move(temp, executable, true);
            return executable;
        }
        finally { File.Delete(temp); }
    }

    public void StartUnixRoom(ProcessStartInfo info, string folder, string rendezvous)
    {
        // v0.4.2 on Linux holds --hmcl open. The macOS helper places its lock
        // under HOME and only serves requests from --daemon. Run a private daemon.
        info.Environment["TMPDIR"] = folder;
        info.Arguments = "";
        if (OperatingSystem.IsMacOS())
        {
            info.Environment["HOME"] = folder;
            info.ArgumentList.Add("--daemon");
        }
        else
        {
            info.ArgumentList.Add("--hmcl");
            info.ArgumentList.Add(rendezvous);
        }
        room = Process.Start(info) ?? throw new IOException("Terracotta");
        string lockPath = Path.Combine(folder, "terracotta", "terracotta.lock");
        var clock = Stopwatch.StartNew();
        while (!room.HasExited && clock.Elapsed < TimeSpan.FromSeconds(12))
        {
            if (OperatingSystem.IsMacOS() && File.Exists(lockPath) && new FileInfo(lockPath).Length == 2)
            {
                // The Unix lock stores the API port in network byte order.
                var bytes = File.ReadAllBytes(lockPath);
                int port = (bytes[0] << 8) | bytes[1];
                File.WriteAllText(rendezvous, JsonSerializer.Serialize(new { port }));
            }
            if (File.Exists(rendezvous)) return;
            Thread.Sleep(65);
        }
        throw new TimeoutException(context.T("陶瓦启动超时", "Terracotta did not start", "陶瓦啟動逾時"));
    }

    public void StopUnixRoom()
    {
        using var process = Interlocked.Exchange(ref room, null);
        if (process == null) return;
        try { if (!process.WaitForExit(1500)) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }
}
