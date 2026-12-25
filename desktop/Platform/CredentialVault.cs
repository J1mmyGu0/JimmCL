using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Platform;

// Keep platform secrets out of game directories, preference exports and command lines.
public sealed class CredentialVault(string data)
{
    const string Service = "JimmCL.Desktop";
    readonly SemaphoreSlim gate = new(1);
    readonly Dictionary<string,string> temporary = new();
    enum Operation { Read, Save, Delete }
    public async Task<string?> ReadAsync(string key) => await Operate(key, Operation.Read);
    public async Task<bool> SaveAsync(string key, string value) =>
        await Operate(key, Operation.Save, value) != null;
    public async Task DeleteAsync(string key) => _ = await Operate(key, Operation.Delete);

    async Task<string?> Operate(string key, Operation operation, string value = "")
    {
        if (!Regex.IsMatch(key, @"\A[a-zA-Z0-9_-]{1,160}\z")) throw new ArgumentException(nameof(key));
        await gate.WaitAsync();
        try
        {
            if (operation == Operation.Read && temporary.TryGetValue(key, out var cached)) return cached;
            if (operation == Operation.Delete) temporary.Remove(key);
            string? result;
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var path = Path.Combine(data, "vault-" + key + ".bin");
                    var entropy = Encoding.UTF8.GetBytes(Service + "/" + key);
                    switch (operation)
                    {
                        case Operation.Save:
                            LocalState.Write(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(value), entropy, DataProtectionScope.CurrentUser));
                            result = "";
                            break;
                        case Operation.Delete: File.Delete(path); return "";
                        default:
                            return File.Exists(path)
                                ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), entropy, DataProtectionScope.CurrentUser)) : null;
                    }
                }
                else if (OperatingSystem.IsMacOS())
                    result = await Task.Run(() => Keychain(key, operation, value));
                else result = await SecretService(key, operation, value);
            }
            catch (Exception e) when (e is IOException or CryptographicException or System.ComponentModel.Win32Exception
                or UnauthorizedAccessException or DllNotFoundException or OperationCanceledException)
            {
                if (operation == Operation.Delete) throw;
                result = null;
            }
            if (operation == Operation.Save) temporary[key] = value;
            return result;
        }
        finally { gate.Release(); }
    }

    static async Task<string?> SecretService(string key, Operation operation, string value)
    {
        var info = new ProcessStartInfo("secret-tool") { UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        info.ArgumentList.Add(operation switch { Operation.Save => "store", Operation.Delete => "clear", _ => "lookup" });
        if (operation == Operation.Save) info.ArgumentList.Add("--label=JimmCL");
        foreach (var arg in new[] { "application", Service, "account", key }) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var cancel = timeout.Token.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } });
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        if (operation == Operation.Save) await process.StandardInput.WriteAsync(value.AsMemory(), timeout.Token);
        process.StandardInput.Close();
        await process.WaitForExitAsync(timeout.Token);
        await error;
        var result = (await output).TrimEnd('\r','\n');
        if (operation == Operation.Delete && process.ExitCode != 0) throw new IOException("Secret Service could not clear the account.");
        return process.ExitCode == 0 ? result : null;
    }

    const string Security = "/System/Library/Frameworks/Security.framework/Security";
    [DllImport(Security)] static extern int SecKeychainFindGenericPassword(nint store, uint sl, string service,
        uint kl, string key, out uint length, out nint value, out nint item);
    [DllImport(Security)] static extern int SecKeychainAddGenericPassword(nint store, uint sl, string service,
        uint kl, string key, uint length, byte[] value, nint item);
    [DllImport(Security)] static extern int SecKeychainItemModifyAttributesAndData(nint item, nint attrs, uint length, byte[] value);
    [DllImport(Security)] static extern int SecKeychainItemDelete(nint item);
    [DllImport(Security)] static extern int SecKeychainItemFreeContent(nint attrs, nint data);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern void CFRelease(nint item);

    static string? Keychain(string key, Operation operation, string value)
    {
        var result = SecKeychainFindGenericPassword(0, (uint)Service.Length, Service, (uint)key.Length, key,
            out var count, out var bytes, out var item);
        try
        {
            if (operation == Operation.Read) return result == 0 ? Marshal.PtrToStringUTF8(bytes, (int)count) : null;
            if (operation == Operation.Delete)
            {
                if (result == -25300) return "";
                if (result != 0 || SecKeychainItemDelete(item) != 0) throw new IOException("Keychain could not clear the account.");
                return "";
            }
            var buffer = Encoding.UTF8.GetBytes(value);
            try
            {
                var rc = result == 0 ? SecKeychainItemModifyAttributesAndData(item, 0, (uint)buffer.Length, buffer)
                    : SecKeychainAddGenericPassword(0, (uint)Service.Length, Service, (uint)key.Length, key, (uint)buffer.Length, buffer, 0);
                return rc == 0 ? "" : null;
            }
            finally { CryptographicOperations.ZeroMemory(buffer); }
        }
        finally
        {
            if (bytes != 0) SecKeychainItemFreeContent(0, bytes);
            if (item != 0) CFRelease(item);
        }
    }
}
