using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace JimmCL.Desktop.Social;

internal static class RadminNetwork
{
    internal const int Port = 45457;

    internal static IPAddress? Parse(string? value)
    {
        if (value is not { Length: >= 8 and <= 15 } || !IPAddress.TryParse(value,out var ip) ||
            ip.ToString() != value || ip.AddressFamily != AddressFamily.InterNetwork) return null;
        var bytes = ip.GetAddressBytes();
        return bytes[0] == 26 && bytes is not [26,0,0,0] and not [26,255,255,255] ? ip : null;
    }

    internal static IPEndPoint? Endpoint(IPAddress? local,FriendCode peer,int port = Port)
    {
        if (local == null || Parse(local.ToString()) == null || port is < 1 or > 65535 ||
            Parse(peer.LanAddress) is not { } ip || local.Equals(ip)) return null;
        return new IPEndPoint(ip,port);
    }

    internal static bool IsAdapter(string name,string description) =>
        name.Contains("Radmin LAN",StringComparison.OrdinalIgnoreCase) ||
        description.Contains("Radmin LAN",StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Radmin VPN",StringComparison.OrdinalIgnoreCase) ||
        description.Contains("Radmin VPN",StringComparison.OrdinalIgnoreCase);

#if SOCIAL_HEADLESS_TESTS
    internal static Func<IPAddress?>? TestAdapter { get; set; }
#endif

    static bool HasUplinkAddress(NetworkInterface adapter)
    {
        if (adapter.OperationalStatus != OperationalStatus.Up ||
            adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel ||
            IsAdapter(adapter.Name, adapter.Description)) return false;
        var properties = adapter.GetIPProperties();
        // Host-only adapters can remain up after the last routed connection is gone.
        return properties.GatewayAddresses.Any(entry => IsUplinkAddress(entry.Address) ||
                   entry.Address.IsIPv6LinkLocal) &&
            properties.UnicastAddresses.Any(entry => IsUplinkAddress(entry.Address));
    }

    internal static bool IsUplinkAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return false;
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return address.GetAddressBytes() is [> 0 and < 224, _, _, _] and not [169, 254, _, _];
        return address.AddressFamily == AddressFamily.InterNetworkV6 &&
            !address.IsIPv6LinkLocal && !address.IsIPv6Multicast && !address.Equals(IPAddress.IPv6Any);
    }

    internal static IPAddress? Current()
    {
        if (!RadminPlatform.Current.Supported) return null;
#if SOCIAL_HEADLESS_TESTS
        if (TestAdapter != null) return TestAdapter();
#endif
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces();
            // The virtual adapter can retain its address when Wi-Fi or Ethernet goes down.
            if (!adapters.Any(HasUplinkAddress)) return null;
            foreach (var adapter in adapters)
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    !IsAdapter(adapter.Name,adapter.Description)) continue;
                foreach (var entry in adapter.GetIPProperties().UnicastAddresses)
                    if (entry.Address.AddressFamily == AddressFamily.InterNetwork &&
                        Parse(entry.Address.ToString()) is { } ip) return ip;
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or SocketException or UnauthorizedAccessException) { }
        return null;
    }
}

internal interface IFriendLink : IDisposable
{
    bool Online { get; }
    IPAddress? Address { get; }
    string Problem => "";
    event Action? AvailabilityChanged;
    event Action<string,bool>? ConnectionChanged;
    event Action<string,string>? Received;
    void Start();
    void SetPeers(IEnumerable<FriendCode> contacts);
    bool TrySend(string pin,string data);
    void SetEnrollment(Func<string,string,FriendCode,Task<bool>> accept);
    Task<bool> EnrollAsync(FriendCode peer,string action,FriendCode own,CancellationToken token);
}
