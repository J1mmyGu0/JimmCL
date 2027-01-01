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
            bool startFailed = false;
            bool wasOnline = false;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var ip = await Task.Run(RadminNetwork.Current,token);
                    token.ThrowIfCancellationRequested();
                    bool installed = ip != null || RadminClient.IsInstalled;
                    if (ip == null && !triedStart && installed)
                    {
                        triedStart = true;
                        startFailed = !await RadminClient.OpenAsync(token,background:true);
                        token.ThrowIfCancellationRequested();
                    }
                    if (ip == null)
                        Offline(RadminConnectionText.Message(ctx,!installed ? RadminLinkProblem.MissingClient :
                            startFailed ? RadminLinkProblem.ClientUnavailable :
                            wasOnline ? RadminLinkProblem.ConnectionLost : RadminLinkProblem.WaitingForAdapter));
                    else if (!ip.Equals(Address))
                    {
                        Offline("");
                        try { Bind(ip); wasOnline = true; startFailed = false; }
                        catch (Exception ex) when (ex is SocketException or IOException or CryptographicException)
                        {
                            Offline(RadminConnectionText.Message(ctx,RadminLinkProblem.PortUnavailable));
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                    System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // A temporarily unavailable client/adapter must not kill the
                    // monitor. Keep details generic; exception text may contain paths.
                    Offline(RadminConnectionText.Message(ctx,RadminLinkProblem.ClientUnavailable));
                }
                await Task.Delay(Online ? 1000 : 2500,token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    void Bind(IPAddress ip)
    {
        lock (events)
        {
            // Dispose can race a completed adapter probe. Never open or publish
            // another listener after the retiring link has been cancelled.
            if (stop.IsCancellationRequested) return;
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
            transport = next;
            Apply();
            next.Start();
            Problem = "";
            AvailabilityChanged?.Invoke();
        }
    }

    void Offline(string message)
    {
        lock (events)
        {
            if (transport == null && message == Problem) return;
            var old = transport;
            // Finish queueing events from the retiring transport before its reset.
            transport = null;
            Address = null;
            old?.Dispose();
            Problem = message;
            AvailabilityChanged?.Invoke();
        }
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
        lock (events)
        {
            contacts = value.ToArray();
            Apply();
        }
    }

    public bool TrySend(string pin,string body) => transport?.TrySend(pin,body) == true;
    public void Dispose()
    {
        stop.Cancel();
        Offline("");
    }
}
