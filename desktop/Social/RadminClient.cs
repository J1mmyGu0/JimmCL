using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace JimmCL.Desktop.Social;

internal static class RadminClient
{
    internal const string DownloadPage = "https://www.radmin-lan.cn/";
    internal const string TermsPage = "https://www.radmin-lan.cn/eula/";
    private const string InstallerUrl = "https://download.radmin-lan.cn/download/files/Radmin_LAN_2.1.4952.2.exe";
    private const string InstallerHash = "717A87141FD703BB58BB730D3282E31055BF4EA9C319177ADE9B793974A7D5A4";
    private const int InstallerSize = 55_371_080;
    private static readonly SemaphoreSlim Installing = new(1,1);

    internal static string? InstallerFor(RadminPlatform platform) => platform.Supported ? InstallerUrl : null;
    internal static bool IsInstalled => Candidates().Any();

    private static IEnumerable<string> Candidates()
    {
        if (!OperatingSystem.IsWindows() || !RadminPlatform.Current.Supported) yield break;
        var roots = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles };
        foreach (var root in roots.Select(Environment.GetFolderPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Path.IsPathFullyQualified(root)) continue;
            foreach (var folder in new[] { "Radmin LAN", "Radmin VPN" })
            {
                var directory = Path.Combine(root,folder);
                foreach (var file in new[] { "RvRvpnGui.exe", "RvRlanGui.exe" })
                {
                    var path = Path.Combine(directory,file);
                    if (File.Exists(path)) yield return path;
                }
            }
        }
    }

    internal static Task<bool> OpenAsync(CancellationToken token,bool background = false) => Task.Run(() =>
    {
        foreach (var path in Candidates())
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (File.GetAttributes(Path.GetDirectoryName(path)!).HasFlag(FileAttributes.ReparsePoint) ||
                    File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
                using var file = File.OpenRead(path);
                if (!TrustedPublisher(file)) continue;
                if (background && AlreadyRunning(path)) return true;
                token.ThrowIfCancellationRequested();
                using var client = Process.Start(new ProcessStartInfo(path)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(path)!,
                    WindowStyle = background ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
                });
                return client != null;
            }
            catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or CryptographicException
                or InvalidOperationException)
            {
                // A second supported installation may still be available.
            }
        }
        return false;
    },token);

    private static bool AlreadyRunning(string path)
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        try
        {
            return processes.Any(p => string.Equals(p.MainModule?.FileName,path,StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return false; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    // Called only by the installation button. The official installer presents its own
    // agreement and setup wizard. Windows handles any necessary confirmation.
    internal static async Task<bool> InstallAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindows() || InstallerFor(RadminPlatform.Current) is not { } url || !Installing.Wait(0)) return false;
        DirectoryInfo? directory = null;
        try
        {
            using var http = new HttpClient(new WebPolicy.HttpsOnly(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
            {
                MaxResponseContentBufferSize = InstallerSize, Timeout = TimeSpan.FromMinutes(5)
            };
            var bytes = await http.GetByteArrayAsync(url,token).ConfigureAwait(false);
            if (bytes.Length != InstallerSize || Convert.ToHexString(SHA256.HashData(bytes)) != InstallerHash) return false;
            directory = Directory.CreateTempSubdirectory("JimmCL-Radmin-");
            var installer = Path.Combine(directory.FullName,"Radmin_LAN.exe");
            await using (var output = new FileStream(installer,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                await output.WriteAsync(bytes,token).ConfigureAwait(false);
            // Keep the verified file open without write/delete sharing through process creation.
            using var file = File.OpenRead(installer);
            if (Convert.ToHexString(await SHA256.HashDataAsync(file,token).ConfigureAwait(false)) != InstallerHash ||
                !TrustedPublisher(file)) return false;
            token.ThrowIfCancellationRequested();
            using var setup = Process.Start(new ProcessStartInfo(installer)
            {
                UseShellExecute = true, WorkingDirectory = directory.FullName
            });
            if (setup == null) return false;
            await setup.WaitForExitAsync().ConfigureAwait(false);
            return IsInstalled;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or Win32Exception or
            IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException)
        {
            return false;
        }
        finally
        {
            Installing.Release();
            if (directory != null)
            {
                try
                {
                    File.Delete(Path.Combine(directory.FullName,"Radmin_LAN.exe"));
                    directory.Delete();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    // Read the signer from the chain Windows actually verified. A publisher string
    // in the executable's version information is not proof of authorship.
    private static bool TrustedPublisher(FileStream file)
    {
        file.Position = 0;
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var info = new WinTrustFile
        {
            Size = Marshal.SizeOf<WinTrustFile>(), Path = Marshal.StringToCoTaskMemUni(file.Name),
            Handle = file.SafeFileHandle.DangerousGetHandle()
        };
        var data = new WinTrustData
        {
            Size = Marshal.SizeOf<WinTrustData>(), UiChoice = 2, UnionChoice = 1, StateAction = 1,
            File = Marshal.AllocHGlobal(info.Size)
        };
        try
        {
            Marshal.StructureToPtr(info,data.File,false);
            if (WinVerifyTrust(-1,ref action,ref data) != 0 || data.State == 0) return false;
            var provider = WTHelperProvDataFromStateData(data.State);
            if (provider == 0) return false;
            var signer = WTHelperGetProvSignerFromChain(provider,0,false,0);
            if (signer == 0) return false;
            var leaf = WTHelperGetProvCertFromChain(signer,0);
            if (leaf == 0) return false;
            // CRYPT_PROVIDER_CERT starts with a DWORD size and an aligned PCCERT_CONTEXT.
            using var certificate = new X509Certificate2(Marshal.ReadIntPtr(leaf,IntPtr.Size));
            return certificate.GetNameInfo(X509NameType.SimpleName,false) == "Famatech Corp.";
        }
        finally
        {
            data.StateAction = 2; // WTD_STATEACTION_CLOSE
            WinVerifyTrust(-1,ref action,ref data);
            Marshal.FreeHGlobal(data.File);
            Marshal.FreeCoTaskMem(info.Path);
            GC.KeepAlive(file);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFile
    {
        internal int Size;
        internal nint Path, Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        internal int Size;
        internal nint Policy, Client;
        internal int UiChoice, RevocationChecks, UnionChoice;
        internal nint File;
        internal int StateAction;
        internal nint State, Url;
        internal int Flags, Context;
        internal nint SignatureSettings;
    }

    [DllImport("wintrust.dll",ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint window,ref Guid action,ref WinTrustData data);
    [DllImport("wintrust.dll",ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint state);
    [DllImport("wintrust.dll",ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(nint provider,int index,bool counterSigner,int counterIndex);
    [DllImport("wintrust.dll",ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint signer,int index);
}
