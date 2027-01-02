using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace JimmCL.Desktop.Platform;

/// <summary>A parsed JimmCL:// request. Invalid covers malformed and non-allowlisted links.</summary>
internal sealed record JimmProtocolRequest(bool Valid, bool OpenOnly, string? PageId, string? SearchQuery)
{
    internal static readonly JimmProtocolRequest Invalid = new(false, false, null, null);
    internal static readonly JimmProtocolRequest Open = new(true, true, null, null);
}

internal static class JimmProtocolParser
{
    internal const int MaxUriLength = 512;
    internal const int MaxSearchLength = 80;

    // Preserve internal page ids alongside the English menu labels. Aliases such as
    // "mods" and "launch" mean different pages inside different tabs.
    static readonly Dictionary<string, string> Routes = BuildRoutes();

    static Dictionary<string, string> BuildRoutes()
    {
        var routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Group(string[] names, string defaultPage, params (string page, string[] aliases)[] pages)
        {
            foreach (var name in names) routes.Add(name, defaultPage);
            foreach (var (page, aliases) in pages)
            {
                foreach (string label in aliases.Prepend(page))
                {
                    routes.TryAdd(label, page); // the top-level tab keeps its own meaning
                    foreach (var name in names) routes.Add(name + "/" + label, page);
                }
            }
        }

        Group(["play", "home", "launch"], "home",
            ("home", ["play"]), ("instances", ["select-version", "version", "versions"]),
            ("instance", ["version-settings", "version-setting"]), ("mods", ["mod-manager"]),
            ("accounts", ["account"]), ("activity", []), ("online-tasks", ["running-tasks", "tasks"]));
        Group(["download", "downloads", "resources", "resource"], "install",
            ("install", ["minecraft"]), ("horizon", []), ("lunar", []), ("browse", ["mod", "mods"]),
            ("horizon-mod", ["horizon-mods"]), ("pack", ["modpack", "modpacks", "packs"]),
            ("datapack", ["data-pack", "data-packs", "datapacks"]),
            ("resourcepack", ["resource-pack", "resource-packs", "resourcepacks"]),
            ("shader", ["shaders"]), ("world", ["worlds"]), ("plugin", ["plugins"]), ("skins", ["skin"]));
        Group(["social", "network", "networks", "link", "multiplayer"], "friends",
            ("friends", ["network", "networks", "friend"]), ("rooms", ["multiplayer", "room"]),
            ("servers", ["server"]));
        // Legacy room links must still land on the room screen, not the network list.
        routes["link"] = routes["multiplayer"] = "rooms";
        Group(["setting", "settings", "setup"], "settings",
            ("settings", ["launch"]), ("link-settings", ["multiplayer", "network", "networks"]),
            ("appearance", ["personalization", "personalisation"]), ("system", ["other"]),
            ("language", ["languages"]), ("updates", ["update", "software-update"]));
        Group(["more"], "about", ("about", ["about-and-credits", "credits"]), ("help", []),
            ("tools", ["toolbox"]), ("migration", ["data-migration"]));
        Group(["me", "profile"], "profile");
        Group(["wardrobe"], "wardrobe", ("wardrobe", ["skin", "skins"]), ("capes", ["cape"]));
        return routes;
    }

    static readonly HashSet<string> SearchPages = new(StringComparer.OrdinalIgnoreCase)
    {
        "browse", "pack", "datapack", "resourcepack", "shader", "world", "plugin"
    };

    internal static bool IsSearchPage(string pageId) => SearchPages.Contains(pageId);

    /// <summary>
    /// Accepts jimmcl://[alias-or-page][/subpage][?q=text]. Only documented page ids and q on
    /// resource search pages are accepted; fragments, other queries and other schemes are rejected.
    /// </summary>
    internal static JimmProtocolRequest Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || raw.Length > MaxUriLength) return JimmProtocolRequest.Invalid;
        if (raw.Any(char.IsControl)) return JimmProtocolRequest.Invalid;
        const string prefix = "jimmcl://";
        if (!raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return JimmProtocolRequest.Invalid;
        string rest = raw[prefix.Length..];
        if (rest.Contains('#')) return JimmProtocolRequest.Invalid;
        if (rest.Length == 0) return JimmProtocolRequest.Open;

        string query = "";
        int question = rest.IndexOf('?');
        if (question >= 0)
        {
            query = rest[(question + 1)..];
            rest = rest[..question];
            if (query.Length == 0) return JimmProtocolRequest.Invalid;
        }
        if (rest.EndsWith('/'))
        {
            rest = rest[..^1];
            if (rest.EndsWith('/')) return JimmProtocolRequest.Invalid;
        }
        if (rest.Length == 0) return JimmProtocolRequest.Invalid;
        string[] segments = rest.Split('/');
        if (segments.Length > 2) return JimmProtocolRequest.Invalid;
        string host = segments[0];
        if (host.Length == 0 || !host.All(IsRouteChar)) return JimmProtocolRequest.Invalid;
        string? path = segments.Length == 2 && segments[1].Length != 0 ? segments[1] : null;
        if (path is not null && !path.All(IsRouteChar)) return JimmProtocolRequest.Invalid;
        string hostLower = host.ToLowerInvariant();
        if (hostLower == "open" && path is null && question < 0) return JimmProtocolRequest.Open;

        if (!Routes.TryGetValue(rest, out string? page)) return JimmProtocolRequest.Invalid;

        string? search = null;
        if (question >= 0)
        {
            foreach (string pair in query.Split('&'))
            {
                int equal = pair.IndexOf('=');
                if (equal <= 0) return JimmProtocolRequest.Invalid;
                if (!pair[..equal].Equals("q", StringComparison.OrdinalIgnoreCase) || search is not null)
                    return JimmProtocolRequest.Invalid;
                string encoded = pair[(equal + 1)..];
                for (int i = 0; i < encoded.Length; i++)
                {
                    if (encoded[i] != '%') continue;
                    if (i + 2 >= encoded.Length || !Uri.IsHexDigit(encoded[i + 1]) || !Uri.IsHexDigit(encoded[i + 2]))
                        return JimmProtocolRequest.Invalid;
                    i += 2;
                }
                string value;
                try { value = Uri.UnescapeDataString(encoded.Replace('+', ' ')); }
                catch (UriFormatException) { return JimmProtocolRequest.Invalid; }
                if (string.IsNullOrWhiteSpace(value) || value.Length > MaxSearchLength || value.Any(char.IsControl))
                    return JimmProtocolRequest.Invalid;
                search = value.Trim();
            }
            if (search is null) return JimmProtocolRequest.Invalid;
            // The issue example JimmCL://download?q=... means "search downloads"; without q,
            // download opens the resources group as before.
            if (path is null && hostLower is "download" or "downloads" or "resource" or "resources") page = "browse";
            if (!SearchPages.Contains(page)) return JimmProtocolRequest.Invalid;
        }
        return new(true, false, page, search);
    }

    static bool IsRouteChar(char value) => char.IsAsciiLetterOrDigit(value) || value == '-';
}

/// <summary>Per-user protocol registration. On Windows these are HKCU values, never HKLM.</summary>
internal static class JimmProtocolRegistration
{
    internal const string DefaultSchemeKey = @"Software\Classes\JimmCL";
    const int HkeyCurrentUser = unchecked((int)0x80000001);
    const uint KeyRead = 0x20019;
    const uint KeyWrite = 0x20006;
    const uint RegOptionNonVolatile = 0;
    const uint RegSz = 1;
    const int ErrorSuccess = 0;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int RegCreateKeyExW(IntPtr key, string subKey, uint reserved, string? className,
        uint options, uint desired, IntPtr security, out IntPtr result, out uint disposition);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int RegOpenKeyExW(IntPtr key, string subKey, uint options, uint desired, out IntPtr result);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int RegSetValueExW(IntPtr key, string? name, uint reserved, uint type, byte[] data, uint size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int RegQueryValueExW(IntPtr key, string? name, IntPtr reserved, out uint type, byte[]? data, ref uint size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int RegDeleteTreeW(IntPtr key, string subKey);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern int RegCloseKey(IntPtr key);

    internal static string BuildCommand(string exePath) => $"\"{Path.GetFullPath(exePath)}\" \"%1\"";
    internal static string BuildIcon(string exePath) => $"\"{Path.GetFullPath(exePath)}\",0";

    /// <summary>Register JimmCL:// for the current user, pointing at this portable EXE.</summary>
    internal static bool EnsureRegistered(string? exePath = null, string? schemeKey = null)
    {
        if (!OperatingSystem.IsWindows()) return false;
        bool processPath = exePath is null;
        exePath ??= Environment.ProcessPath;
        schemeKey ??= DefaultSchemeKey;
        if (string.IsNullOrWhiteSpace(exePath) || string.IsNullOrWhiteSpace(schemeKey)) return false;
        // A framework-dependent source run uses dotnet.exe. Register only an
        // actual apphost; packaged/renamed single-file EXEs retain ProcessPath.
        if (processPath && (Path.GetFileName(exePath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
            !Path.GetExtension(exePath).Equals(".exe", StringComparison.OrdinalIgnoreCase))) return false;
        if (exePath.Contains('"') || exePath.Any(char.IsControl)) return false;
        string fullPath;
        try { fullPath = Path.GetFullPath(exePath); } catch { return false; }
        IntPtr root = IntPtr.Zero;
        try
        {
            int create = RegCreateKeyExW(HkeyCurrentUser, schemeKey, 0, null, RegOptionNonVolatile,
                    KeyRead | KeyWrite, IntPtr.Zero, out root, out _);
            if (create != ErrorSuccess || root == IntPtr.Zero)
                return false;
            if (!SetString(root, null, "URL:JimmCL Protocol")) return false;
            if (!SetString(root, "URL Protocol", "")) return false;
            if (!SetSubValue(root, "DefaultIcon", BuildIcon(fullPath))) return false;
            if (!SetSubValue(root, @"shell\open\command", BuildCommand(fullPath))) return false;
            return true;
        }
        catch { return false; }
        finally { if (root != IntPtr.Zero) RegCloseKey(root); }
    }

    /// <summary>Remove only our own registration (command must still point at this EXE).</summary>
    internal static bool Unregister(string? exePath = null, string? schemeKey = null)
    {
        if (!OperatingSystem.IsWindows()) return false;
        exePath ??= Environment.ProcessPath;
        schemeKey ??= DefaultSchemeKey;
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        string? command = ReadValue(schemeKey, @"shell\open\command", null);
        string expected;
        try { expected = BuildCommand(exePath); } catch { return false; }
        if (command is null || !string.Equals(command, expected, StringComparison.OrdinalIgnoreCase)) return false;
        return RegDeleteTreeW(new IntPtr(HkeyCurrentUser), schemeKey) == ErrorSuccess;
    }

    internal static string? RegisteredCommand(string? schemeKey = null) =>
        OperatingSystem.IsWindows() ? ReadValue(schemeKey ?? DefaultSchemeKey, @"shell\open\command", null) : null;

    internal static string? ReadValue(string schemeKey, string? subKey, string? name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        IntPtr root = IntPtr.Zero;
        IntPtr opened = IntPtr.Zero;
        try
        {
            if (RegOpenKeyExW(new IntPtr(HkeyCurrentUser), schemeKey, 0, KeyRead, out root) != ErrorSuccess) return null;
            IntPtr key = root;
            if (subKey is not null)
            {
                if (RegOpenKeyExW(root, subKey, 0, KeyRead, out opened) != ErrorSuccess) return null;
                key = opened;
            }
            uint type = 0;
            uint size = 0;
            if (RegQueryValueExW(key, name, IntPtr.Zero, out type, null, ref size) != ErrorSuccess ||
                type != RegSz || size < 2 || size > 64 * 1024) return null;
            byte[] data = new byte[size];
            if (RegQueryValueExW(key, name, IntPtr.Zero, out type, data, ref size) != ErrorSuccess) return null;
            return Encoding.Unicode.GetString(data, 0, (int)size).TrimEnd('\0');
        }
        catch { return null; }
        finally
        {
            if (opened != IntPtr.Zero) RegCloseKey(opened);
            if (root != IntPtr.Zero) RegCloseKey(root);
        }
    }

    static bool SetSubValue(IntPtr parent, string subKey, string value)
    {
        IntPtr key = IntPtr.Zero;
        try
        {
            if (RegCreateKeyExW(parent, subKey, 0, null, RegOptionNonVolatile, KeyRead | KeyWrite,
                    IntPtr.Zero, out key, out _) != ErrorSuccess || key == IntPtr.Zero) return false;
            return SetString(key, null, value);
        }
        finally { if (key != IntPtr.Zero) RegCloseKey(key); }
    }

    static bool SetString(IntPtr key, string? name, string value)
    {
        byte[] data = Encoding.Unicode.GetBytes(value + "\0");
        return RegSetValueExW(key, name, 0, RegSz, data, (uint)data.Length) == ErrorSuccess;
    }
}

/// <summary>
/// Local only IPC: 4-byte little-endian length + UTF-8 text + a one-byte accept acknowledgement.
/// The pipe name is per Windows user and session; no TCP ports or shell commands are involved.
/// </summary>
internal sealed class JimmProtocolChannel : IDisposable
{
    internal const int MaxMessageBytes = 2048;
    readonly string name;
    readonly Func<string, bool>? onMessage;
    readonly CancellationTokenSource stopping = new();
    Task? loop;

    internal JimmProtocolChannel(string name, Func<string, bool>? onMessage = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(nameof(name));
        this.name = name;
        this.onMessage = onMessage;
    }

    internal void Start() => loop ??= Task.Run(RunAsync);

    async Task RunAsync()
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                PipeOptions options = PipeOptions.Asynchronous;
                if (OperatingSystem.IsWindows()) options |= PipeOptions.CurrentUserOnly;
                await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, options);
                await server.WaitForConnectionAsync(stopping.Token).ConfigureAwait(false);
                using var messageGate = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                messageGate.CancelAfter(TimeSpan.FromSeconds(2));
                byte[] header = new byte[4];
                await server.ReadExactlyAsync(header, messageGate.Token).ConfigureAwait(false);
                int length = BitConverter.ToInt32(header);
                bool accepted = false;
                if (length > 0 && length <= MaxMessageBytes)
                {
                    byte[] data = new byte[length];
                    await server.ReadExactlyAsync(data, messageGate.Token).ConfigureAwait(false);
                    string? message = null;
                    try { message = new UTF8Encoding(false, true).GetString(data); }
                    catch (DecoderFallbackException) { }
                    if (message is not null && onMessage is not null)
                    {
                        try { accepted = onMessage(message); } catch { }
                    }
                }
                await server.WriteAsync(new[] { accepted ? (byte)1 : (byte)0 }, messageGate.Token).ConfigureAwait(false);
                await server.FlushAsync(messageGate.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { break; }
            catch (OperationCanceledException) { }
            catch (IOException) { if (stopping.IsCancellationRequested) break; }
            catch (ObjectDisposedException) { if (stopping.IsCancellationRequested) break; }
            catch (Exception) { if (stopping.IsCancellationRequested) break; }
            if (stopping.IsCancellationRequested) break;
            try { await Task.Delay(100, stopping.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    internal bool Send(string message, int timeoutMs)
        => SendAsync(message, timeoutMs).GetAwaiter().GetResult();

    async Task<bool> SendAsync(string message, int timeoutMs)
    {
        if (string.IsNullOrEmpty(message)) return false;
        byte[] data = Encoding.UTF8.GetBytes(message);
        if (data.Length > MaxMessageBytes) return false;
        using var deadline = new CancellationTokenSource(Math.Max(1, timeoutMs));
        try
        {
            await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(deadline.Token).ConfigureAwait(false);
            byte[] header = BitConverter.GetBytes(data.Length);
            await client.WriteAsync(header, deadline.Token).ConfigureAwait(false);
            await client.WriteAsync(data, deadline.Token).ConfigureAwait(false);
            await client.FlushAsync(deadline.Token).ConfigureAwait(false);
            byte[] ack = new byte[1];
            int count = await client.ReadAsync(ack, deadline.Token).ConfigureAwait(false);
            return count == 1 && ack[0] == 1;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        try { stopping.Cancel(); } catch { }
        if (loop is null) stopping.Dispose();
        else _ = loop.ContinueWith(_ => stopping.Dispose(), TaskScheduler.Default);
    }
}

/// <summary>Coordinates startup arguments, the single-instance listener and UI-thread delivery.</summary>
internal static class JimmProtocolRuntime
{
    static readonly ConcurrentQueue<string> pending = new();
    static readonly SemaphoreSlim dispatch = new(1, 1);
    static JimmProtocolChannel? channel;
    static int hosting;
    static int pendingCount;
    const int MaxPending = 32;

    internal static string PipeName
    {
        get
        {
            string user = Environment.UserDomainName + "\\" + Environment.UserName;
            int session = 0;
            try { session = Process.GetCurrentProcess().SessionId; } catch { }
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(user + "|" + session));
            return "JimmCL.Protocol.v1." + Convert.ToHexString(hash, 0, 8);
        }
    }

    internal static void StartHosting(string[] args)
    {
        if (!OperatingSystem.IsWindows() || Interlocked.Exchange(ref hosting, 1) == 1) return;
        try { JimmProtocolRegistration.EnsureRegistered(); } catch { }
        channel = new JimmProtocolChannel(PipeName, OnIncoming);
        channel.Start();
        if (TryGetUriArgument(args, out string raw)) Enqueue(raw);
    }

    internal static void StopHosting()
    {
        channel?.Dispose();
        channel = null;
        Interlocked.Exchange(ref hosting, 0);
        while (pending.TryDequeue(out _)) Interlocked.Decrement(ref pendingCount);
    }

    internal static bool TryForward(string[] args, int timeoutMs = 1500)
    {
        if (!OperatingSystem.IsWindows() || !TryGetUriArgument(args, out string raw)) return false;
        try
        {
            using var sender = new JimmProtocolChannel(PipeName);
            return sender.Send(raw, timeoutMs);
        }
        catch { return false; }
    }

    static bool TryGetUriArgument(string[] args, out string raw)
    {
        raw = "";
        if (args.Length != 1) return false;
        string value = args[0];
        if (!value.StartsWith("jimmcl:", StringComparison.OrdinalIgnoreCase)) return false;
        raw = value;
        return true;
    }

    static bool Enqueue(string raw)
    {
        if (raw.Length > JimmProtocolParser.MaxUriLength ||
            !raw.StartsWith("jimmcl:", StringComparison.OrdinalIgnoreCase)) return false;
        if (Interlocked.Increment(ref pendingCount) > MaxPending)
        {
            Interlocked.Decrement(ref pendingCount);
            return false;
        }
        pending.Enqueue(raw);
        return true;
    }

    static bool OnIncoming(string raw)
    {
        if (!Enqueue(raw)) return false;
        Dispatcher.UIThread.Post(() =>
        {
            if (CurrentWindow() is { } window) _ = FlushPendingAsync(window);
        });
        return true;
    }

    static MainWindow? CurrentWindow() =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow;

    internal static async Task FlushPendingAsync(MainWindow window)
    {
        if (window is null || !await dispatch.WaitAsync(0)) return;
        try
        {
            while (pending.TryPeek(out string? raw))
            {
                if (!window.CanApplyProtocol)
                {
                    // Keep the request while consent/confirmation is open; a
                    // ten-second timeout would silently strand an accepted URI.
                    await Task.Delay(100, window.ProtocolClosing);
                    continue;
                }
                if (!pending.TryDequeue(out raw)) continue;
                Interlocked.Decrement(ref pendingCount);
                await window.ApplyProtocolAsync(JimmProtocolParser.Parse(raw));
            }
        }
        catch (OperationCanceledException) when (window.ProtocolClosing.IsCancellationRequested) { }
        finally
        {
            dispatch.Release();
            if (!pending.IsEmpty && window.CanApplyProtocol)
                Dispatcher.UIThread.Post(() => _ = FlushPendingAsync(window));
        }
    }
}
