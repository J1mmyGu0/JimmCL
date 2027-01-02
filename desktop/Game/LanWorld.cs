using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Game;

// One instance per Java process. Only live server output is considered.
// Player names, login lines and remote endpoints are never stored here.
internal sealed partial class LanWorld(Process game)
{
    private sealed record LanSession(int Port,long Id);
    private readonly Lock gate = new();
    private volatile LanSession current = new(0,0);
    private readonly bool[] serverEvents = new bool[2];
    internal int Port => current.Port;
    internal long Session => current.Id;
    internal event Action<LanWorld,long,IPAddress>? PlayerJoined;

    internal void Observe(string line,bool standardError = false)
    {
        const string started = "Started serving on ";
        const string hosted = "Local game hosted on port ";
        const string login = " logged in with entity id ";
        // Each pipe has its own XML stream. Never attribute a chat line to a
        // server header from the other pipe, or to a preceding log event.
        ref bool pending = ref serverEvents[standardError ? 1 : 0];
        var text = line.AsSpan().Trim();
        if (text.StartsWith("<log4j:Event "))
        {
            pending = text.Contains(" thread=\"Server thread\"",StringComparison.Ordinal) &&
                text.Contains(" level=\"INFO\"",StringComparison.Ordinal);
            return;
        }
        bool server = pending;
        pending = false;
        if (!line.Contains(started,StringComparison.Ordinal) &&
            !line.Contains(hosted,StringComparison.Ordinal) &&
            !line.Contains("Stopping server",StringComparison.Ordinal) &&
            !line.Contains("Stopping singleplayer server",StringComparison.Ordinal) &&
            !line.Contains("Starting integrated minecraft server",StringComparison.Ordinal) &&
            !line.Contains(login,StringComparison.Ordinal)) return;

        // Vanilla Log4j XML and the plain-text console formats of Fabric/Forge.
        // Even a server-supplied system chat line can repeat a LAN announcement.
        if (text.Contains("[CHAT]",StringComparison.OrdinalIgnoreCase)) return;
        const string xmlStart = "<log4j:Message><![CDATA[";
        const string xmlEnd = "]]></log4j:Message>";
        if (text.StartsWith(xmlStart) && text.EndsWith(xmlEnd))
            text = text[xmlStart.Length..^xmlEnd.Length];
        else if (text.StartsWith("["))
        {
            int index = text.IndexOf("]: ");
            if (index < 0 || !text[..(index+1)].Contains("/INFO]",StringComparison.Ordinal)) return;
            server = text[..(index+1)].Contains("[Server thread/INFO]",StringComparison.Ordinal);
            text = text[(index + 3)..];
        }
        else server = false;

        if (text.SequenceEqual("Stopping server") || text.SequenceEqual("Stopping singleplayer server as player logged out") ||
            text.StartsWith("Starting integrated minecraft server "))
            SetPort(0);
        else if (text.StartsWith(started) || text.StartsWith(hosted))
        {
            var digits = text[(text.StartsWith(started) ? started.Length : hosted.Length)..];
            if (digits.StartsWith("[") && digits.EndsWith("]")) digits = digits[1..^1];
            if (digits.Length is >= 1 and <= 5 && !digits.ContainsAnyExceptInRange('0','9') &&
                ushort.TryParse(digits,NumberStyles.None,CultureInfo.InvariantCulture,out var value) && value != 0)
                SetPort(value);
        }
        else if (server && Port != 0 && PlayerJoined != null && text.Length <= 256 && text.Contains(login,StringComparison.Ordinal))
            CheckLogin(text);
    }

    // A lookup can finish after the next world has opened on the same port.
    // Never let that lookup revoke or approve the newer session.
    private void SetPort(int value,LanSession? expected = null)
    {
        lock (gate)
        {
            if (expected == null || current == expected)
                current = new(value,current.Id + 1);
        }
    }

    // Only accept PlayerList's full login record, not the similarly worded
    // chat message or a successful response to a join request.
    private const string Coordinate = @"-?[0-9]+(?:\.[0-9]+)?(?:[Ee][+-]?[0-9]+)?";
    [GeneratedRegex(@"\A[\p{L}\p{Nd}_]{1,16}\[/(?<endpoint>[0-9.]{7,15}:[0-9]{1,5})\] logged in with entity id -?[0-9]{1,10} at \(" +
        Coordinate + ", " + Coordinate + ", " + Coordinate + @"\)\z",RegexOptions.CultureInvariant)]
    private static partial Regex LoginLine();

    private void CheckLogin(ReadOnlySpan<char> text)
    {
        if (!OperatingSystem.IsWindows()) return;
        var match = LoginLine().Match(text.ToString());
        if (!match.Success || !IPEndPoint.TryParse(match.Groups["endpoint"].Value,out var peer) ||
            peer.Port == 0 || peer.ToString() != match.Groups["endpoint"].Value) return;
        var observed = current;
        try
        {
            if (observed.Port == 0 || game.HasExited ||
                FindSocket(game.Id,observed.Port,null,peer) != SocketMatch.Found ||
                game.HasExited || current != observed) return;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return; }
        PlayerJoined?.Invoke(this,observed.Id,peer.Address);
    }

    internal int VerifiedPort(IPAddress localAddress)
    {
        var observed = current;
        if (observed.Port == 0 || !OperatingSystem.IsWindows()) return 0;
        try
        {
            if (localAddress.IsIPv4MappedToIPv6) localAddress = localAddress.MapToIPv4();
            var result = game.HasExited ? SocketMatch.Missing : FindSocket(game.Id,observed.Port,localAddress,null);
            if (result == SocketMatch.Missing || game.HasExited)
                SetPort(0,observed);
            else if (result == SocketMatch.Found && current == observed)
                return observed.Port;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return 0;
    }

    // Check listeners for sharing, established connections for login. A Java dual-stack
    // socket can appear in the IPv6 table even for an IPv4 virtual interface.
    internal enum SocketMatch { Missing, OtherInterface, Unavailable, Found }

    private static SocketMatch FindSocket(int pid,int port,IPAddress? localAddress,IPEndPoint? peer)
    {
        var v4 = ReadSockets(AddressFamily.InterNetwork,pid,port,localAddress,peer);
        if (v4 == SocketMatch.Found) return v4;
        var v6 = ReadSockets(AddressFamily.InterNetworkV6,pid,port,localAddress,peer);
        // Only forget an announcement if both tables confirm the listener is gone.
        return v6 == SocketMatch.Missing ? v4 : v6;
    }

    [DllImport("iphlpapi.dll",ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetExtendedTcpTable([Out] byte[] table,ref int size,bool sorted,
        AddressFamily family,int tableClass,int reserved);

    private static SocketMatch ReadSockets(AddressFamily family,int pid,int port,IPAddress? localAddress,IPEndPoint? peer)
    {
        const int listeners = 3, connections = 4, insufficientBuffer = 122;
        // Most listener tables fit in a single call. Connections are only read for a login.
        byte[] buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int size = buffer.Length;
                int result = GetExtendedTcpTable(buffer,ref size,false,family,peer == null ? listeners : connections,0);
                if (result == insufficientBuffer && size > buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(size);
                    ArrayPool<byte>.Shared.Return(buffer,clearArray:true);
                    buffer = larger;
                    continue;
                }
                if (result != 0 || size < 0 || size > buffer.Length) return SocketMatch.Unavailable;
                return MatchSocket(buffer.AsSpan(0,size),family,pid,port,localAddress,peer);
            }
            return SocketMatch.Unavailable;
        }
        finally { ArrayPool<byte>.Shared.Return(buffer,clearArray:true); }
    }

    // MIB_TCPROW_OWNER_PID and MIB_TCP6ROW_OWNER_PID. Ports and IPv6 scope IDs
    // use network byte order, while the count, state and owning PID are DWORDs.
    internal static SocketMatch MatchSocket(ReadOnlySpan<byte> table,AddressFamily family,int pid,int port,
        IPAddress? localAddress,IPEndPoint? peer)
    {
        const int listening = 2, established = 5;
        bool ipv4 = family == AddressFamily.InterNetwork;
        int stride = ipv4 ? 24 : 56;
        if (table.Length < sizeof(int)) return SocketMatch.Unavailable;
        int count = BitConverter.ToInt32(table);
        if (count < 0 || count > (table.Length - sizeof(int)) / stride) return SocketMatch.Unavailable;
        var result = SocketMatch.Missing;
        for (int i = 0; i < count; i++)
        {
            var row = table.Slice(sizeof(int) + i * stride,stride);
            if (BitConverter.ToInt32(row[^4..]) != pid ||
                BinaryPrimitives.ReadUInt16BigEndian(row[(ipv4 ? 8 : 20)..]) != port ||
                BitConverter.ToInt32(row[(ipv4 ? 0 : 48)..]) != (peer == null ? listening : established)) continue;
            if (peer != null)
            {
                if (BinaryPrimitives.ReadUInt16BigEndian(row[(ipv4 ? 16 : 44)..]) != peer.Port) continue;
                var remote = new IPAddress(ipv4 ? row[12..16] : row[24..40]);
                if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
                if (remote.Equals(peer.Address)) return SocketMatch.Found;
                continue;
            }
            var address = ipv4 ? new IPAddress(row[4..8]) :
                new IPAddress(row[..16],BinaryPrimitives.ReadUInt32BigEndian(row[16..]));
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            if (address.Equals(localAddress) || address.Equals(IPAddress.IPv6Any) ||
                (address.Equals(IPAddress.Any) && localAddress?.AddressFamily == AddressFamily.InterNetwork))
                return SocketMatch.Found;
            result = SocketMatch.OtherInterface;
        }
        return result;
    }
}
