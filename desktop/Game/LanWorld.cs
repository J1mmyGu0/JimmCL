using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace JimmCL.Desktop.Game;

// One instance per Java process. Only a port number is retained from the
// process stream. A previous world's log or another instance cannot be used.
internal sealed class LanWorld(Process game)
{
    private volatile int port;
    internal int Port => port;

    internal void Observe(string line)
    {
        const string started = "Started serving on ";
        if (!line.Contains(started,StringComparison.Ordinal) &&
            !line.Contains("Stopping server",StringComparison.Ordinal) &&
            !line.Contains("Starting integrated minecraft server",StringComparison.Ordinal)) return;

        // Vanilla Log4j XML and the plain-text console formats of Fabric/Forge.
        // Ignore embedded messages such as "<player> Started serving on ...".
        const string xmlStart = "<log4j:Message><![CDATA[";
        const string xmlEnd = "]]></log4j:Message>";
        var text = line.AsSpan().Trim();
        if (text.StartsWith(xmlStart) && text.EndsWith(xmlEnd))
            text = text[xmlStart.Length..^xmlEnd.Length];
        else if (text.StartsWith("["))
        {
            int index = text.IndexOf("]: ");
            if (index < 0) return;
            text = text[(index + 3)..];
        }

        if (text.SequenceEqual("Stopping server") || text.StartsWith("Starting integrated minecraft server "))
            port = 0;
        else if (text.StartsWith(started) &&
                 ushort.TryParse(text[started.Length..],NumberStyles.None,CultureInfo.InvariantCulture,out var value))
            port = value;
    }

    internal int VerifiedPort(IPAddress localAddress)
    {
        int candidate = port;
        if (candidate == 0 || !OperatingSystem.IsWindows() || game.HasExited) return 0;
        bool owned = Listening(AddressFamily.InterNetwork,game.Id,candidate,localAddress) ||
            Listening(AddressFamily.InterNetworkV6,game.Id,candidate,localAddress);
        return owned && !game.HasExited && candidate == port ? candidate : 0;
    }

    // TCP_TABLE_OWNER_PID_LISTENER returns only listeners. A Java dual-stack
    // socket can appear in the IPv6 table even for an IPv4 virtual interface.
    [DllImport("iphlpapi.dll",ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetExtendedTcpTable([Out] byte[]? table,ref int size,bool sorted,
        AddressFamily family,int tableClass,int reserved);

    private static bool Listening(AddressFamily family,int pid,int port,IPAddress localAddress)
    {
        const int listeners = 3, insufficientBuffer = 122;
        int size = 0;
        byte[]? buffer = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int result = GetExtendedTcpTable(buffer,ref size,false,family,listeners,0);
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
