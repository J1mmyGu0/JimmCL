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
    private volatile int port;
    private long session;
    private readonly bool[] serverEvents = new bool[2];
    internal int Port => port;
    internal long Session => Interlocked.Read(ref session);
    internal event Action<LanWorld,long,IPAddress>? PlayerJoined;

    internal void Observe(string line,bool standardError = false)
    {
        const string started = "Started serving on ";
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
            !line.Contains("Stopping server",StringComparison.Ordinal) &&
            !line.Contains("Starting integrated minecraft server",StringComparison.Ordinal) &&
            !line.Contains(login,StringComparison.Ordinal)) return;

        // Vanilla Log4j XML and the plain-text console formats of Fabric/Forge.
        // Ignore embedded messages such as "<player> Started serving on ...".
        const string xmlStart = "<log4j:Message><![CDATA[";
        const string xmlEnd = "]]></log4j:Message>";
        if (text.StartsWith(xmlStart) && text.EndsWith(xmlEnd))
            text = text[xmlStart.Length..^xmlEnd.Length];
        else if (text.StartsWith("["))
        {
            int index = text.IndexOf("]: ");
            if (index < 0) return;
            server = text[..(index+1)].Contains("[Server thread/INFO]",StringComparison.Ordinal);
            text = text[(index + 3)..];
        }
        else server = false;

        if (text.SequenceEqual("Stopping server") || text.StartsWith("Starting integrated minecraft server "))
            SetPort(0);
        else if (text.StartsWith(started) &&
                 ushort.TryParse(text[started.Length..],NumberStyles.None,CultureInfo.InvariantCulture,out var value))
            SetPort(value);
        else if (server && port != 0 && PlayerJoined != null && text.Length <= 256 && text.Contains(login,StringComparison.Ordinal))
            CheckLogin(text);
    }

    private void SetPort(int value)
    {
        port = value;
        Interlocked.Increment(ref session);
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
        long current = Session;
        int candidate = port;
        try
        {
            if (candidate == 0 || game.HasExited ||
                !(OwnsSocket(AddressFamily.InterNetwork,game.Id,candidate,null,peer) ||
                  OwnsSocket(AddressFamily.InterNetworkV6,game.Id,candidate,null,peer)) ||
                game.HasExited || current != Session) return;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return; }
        PlayerJoined?.Invoke(this,current,peer.Address);
    }

    internal int VerifiedPort(IPAddress localAddress)
    {
        int candidate = port;
        if (candidate == 0 || !OperatingSystem.IsWindows() || game.HasExited) return 0;
        bool owned = OwnsSocket(AddressFamily.InterNetwork,game.Id,candidate,localAddress,null) ||
            OwnsSocket(AddressFamily.InterNetworkV6,game.Id,candidate,localAddress,null);
        return owned && !game.HasExited && candidate == port ? candidate : 0;
    }

    // Check listeners for sharing, established connections for login. A Java dual-stack
    // socket can appear in the IPv6 table even for an IPv4 virtual interface.
    [DllImport("iphlpapi.dll",ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetExtendedTcpTable([Out] byte[]? table,ref int size,bool sorted,
        AddressFamily family,int tableClass,int reserved);

    private static bool OwnsSocket(AddressFamily family,int pid,int port,IPAddress? localAddress,IPEndPoint? peer)
    {
        const int listeners = 3, connections = 4, established = 5, insufficientBuffer = 122;
        int size = 0;
        byte[]? buffer = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int result = GetExtendedTcpTable(buffer,ref size,false,family,peer == null ? listeners : connections,0);
            if (result == insufficientBuffer && size > 0)
            {
                buffer = new byte[size];
                continue;
            }
            if (result != 0 || buffer == null || buffer.Length < sizeof(int)) return false;

            // MIB_TCPROW_OWNER_PID and MIB_TCP6ROW_OWNER_PID. The port uses
            // network byte order, while the count and owning PID are DWORDs.
            bool ipv4 = family == AddressFamily.InterNetwork;
            int stride = ipv4 ? 24 : 56;
            int count = BitConverter.ToInt32(buffer);
            if (count > (buffer.Length - sizeof(int)) / stride) return false;
            for (int i = 0; i < count; i++)
            {
                var row = buffer.AsSpan(sizeof(int) + i * stride,stride);
                if (BitConverter.ToInt32(row[^4..]) != pid ||
                    BinaryPrimitives.ReadUInt16BigEndian(row[(ipv4 ? 8 : 20)..]) != port) continue;
                if (peer != null)
                {
                    if (BitConverter.ToInt32(row[(ipv4 ? 0 : 48)..]) != established ||
                        BinaryPrimitives.ReadUInt16BigEndian(row[(ipv4 ? 16 : 44)..]) != peer.Port) continue;
                    var remote = new IPAddress(ipv4 ? row[12..16] : row[24..40]);
                    if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
                    if (remote.Equals(peer.Address)) return true;
                    continue;
                }
                var address = new IPAddress(ipv4 ? row[4..8] : row[..16]);
                if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
                if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
                    address.Equals(localAddress)) return true;
            }
            return false;
        }
        return false;
    }
}
