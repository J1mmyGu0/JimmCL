using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace JimmCL.Desktop.Social;

// The official client owns the virtual LAN. Rebind if the adapter disappears,
// reconnects, or is assigned another address. Never bind the wildcard address.
internal sealed class RadminFriendLink(DesktopContext ctx,X509Certificate2 identity,Guid networkId) : IFriendLink
{
    readonly CancellationTokenSource stop = new();
    Func<string,string,FriendCode,Task<bool>>? enrollment;
    readonly object events = new();
    DirectTransport? transport;
    FriendCode[] contacts = [];
    public IPAddress? Address { get; private set; }
    public bool Online => transport != null;
    public string Problem { get; private set; } = "";
    public event Action? AvailabilityChanged;
    public event Action<string,bool>? ConnectionChanged;
    public event Action<string,string>? Received;
    public void SetEnrollment(Func<string,string,FriendCode,Task<bool>> accept) => enrollment = accept;
    public void Start()
    {
        var platform = RadminPlatform.Current;
        if (!platform.Supported) Offline(platform.Unavailable(ctx));
        else _ = WatchAsync(stop.Token);
    }

    async Task WatchAsync(CancellationToken token)
    {
        try
        {
            bool triedStart = false;
            while (!token.IsCancellationRequested)
            {
                var ip = await Task.Run(RadminNetwork.Current,token);
                token.ThrowIfCancellationRequested();
                if (ip == null && !triedStart)
                {
                    triedStart = true;
                    if (RadminClient.IsInstalled) await RadminClient.OpenAsync(token,background:true);
                    token.ThrowIfCancellationRequested();
                }
                if (ip == null)
                    Offline(ctx.T("等待 Radmin LAN 连接。","Waiting for Radmin LAN.","正在等待 Radmin LAN 連線。"));
                else if (!ip.Equals(Address))
                {
                    Offline("");
                    try { Bind(ip); }
                    catch (Exception ex) when (ex is SocketException or IOException or CryptographicException)
                    {
                        Offline(ctx.T("无法使用 Radmin LAN 的网络端口 45457。请检查是否有其他启动器正在运行。",
                            "Radmin LAN port 45457 is unavailable. Check for another running launcher.",
                            "無法使用 Radmin LAN 的網路連接埠 45457。請檢查是否有其他啟動器正在執行。"));
                    }
                }
                await Task.Delay(Online ? 5000 : 2500,token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    void Bind(IPAddress ip)
    {
        var next = new DirectTransport(identity,RadminNetwork.Port,ip,networkId);
        if (enrollment != null) next.SetEnrollment(enrollment);
        next.ConnectionChanged += (pin,value) =>
        {
            lock (events) if (transport == next) ConnectionChanged?.Invoke(pin,value);
        };
        next.Received += (pin,body) =>
        {
            lock (events) if (transport == next) Received?.Invoke(pin,body);
        };
        Address = ip;
        lock (events) transport = next;
        Apply();
        next.Start();
        Problem = "";
        AvailabilityChanged?.Invoke();
    }

    void Offline(string message)
    {
        if (transport == null && message == Problem) return;
        var old = transport;
        // Finish queueing events from the retiring transport before its reset.
        lock (events) transport = null;
        Address = null;
        old?.Dispose();
        Problem = message;
        AvailabilityChanged?.Invoke();
    }

    public Task<bool> EnrollAsync(FriendCode peer,string action,FriendCode own,CancellationToken token)
    {
        if (transport is not { } active || RadminNetwork.Endpoint(Address,peer) is not { } endpoint ||
            Address?.ToString() != own.LanAddress) return Task.FromResult(false);
        return active.EnrollAsync(endpoint,peer.Pin,action,own,token);
    }

    void Apply()
    {
        if (transport == null) return;
        var routes = new Dictionary<string,IPEndPoint>(StringComparer.Ordinal);
        foreach (var peer in contacts)
            if (RadminNetwork.Endpoint(Address,peer) is { } endpoint) routes.Add(peer.Pin,endpoint);
        transport.SetPeers(routes);
    }

    public void SetPeers(IEnumerable<FriendCode> value)
    {
        contacts = value.ToArray();
        Apply();
    }

    public bool TrySend(string pin,string body) => transport?.TrySend(pin,body) == true;
    public void Dispose()
    {
        stop.Cancel();
        Offline("");
    }
}
