using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Channels;

namespace JimmCL.Desktop.Social;

// A contact's certificate fingerprint is its identity. Endpoints are routing
// hints until TLS authenticates the peer. Bind both directions to the selected adapter.
internal sealed partial class DirectTransport : IDisposable
{
    const int MaxBytes = 16 * 1024;
    static readonly UTF8Encoding Utf8 = new(false, true);
    static readonly byte[] Ready = [1];
    readonly object gate = new();
    readonly Dictionary<string, Peer> peers = new(StringComparer.Ordinal);
    readonly TcpListener listener;
    readonly IPAddress localAddress;
    readonly Guid networkId;
    readonly DirectWire.Identity credentials;
    readonly string localPin;
    readonly CancellationTokenSource shutdown = new();
    readonly SemaphoreSlim inbound = new(12), outbound = new(8);
    Task notifications = Task.CompletedTask;
    bool started;
    volatile bool disposed;

    sealed class Peer(string pin, IPEndPoint endpoint)
    {
        public readonly string Pin = pin;
        public readonly IPEndPoint Endpoint = endpoint;
        public readonly CancellationTokenSource Removed = new();
        public Session? Active;
    }
    sealed class Session(TcpClient client)
    {
        public readonly TcpClient Client = client;
        public readonly Channel<byte[]> Outbox = Channel.CreateBounded<byte[]>(64);
    }

    public int Port { get; }
    public event Action<string, bool>? ConnectionChanged;
    public event Action<string, string>? Received;
    public static string Fingerprint(X509Certificate2 cert) => cert.GetCertHashString(HashAlgorithmName.SHA256);

    public DirectTransport(X509Certificate2 identity,int port,IPAddress? address = null,Guid networkId = default)
    {
        localPin = Fingerprint(identity);
        credentials = new(identity);
        localAddress = address ?? IPAddress.Loopback;
        this.networkId = networkId;
        listener = new TcpListener(localAddress, port) { ExclusiveAddressUse = true };
        try { listener.Start(32); }
        catch { listener.Stop(); throw; }
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public void Start()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (started) return;
            started = true;
            _ = Task.Run(Accept);
            foreach (var peer in peers.Values) StartDial(peer);
        }
    }

    public void SetPeers(IReadOnlyDictionary<string, IPEndPoint> endpoints)
    {
        Peer[] removed;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            removed = peers.Values.Where(p => !endpoints.TryGetValue(p.Pin, out var ep) || !p.Endpoint.Equals(ep)).ToArray();
            foreach (var peer in removed)
            {
                peers.Remove(peer.Pin);
                if (peer.Active != null) Notify(() => ConnectionChanged?.Invoke(peer.Pin, false));
                peer.Active = null;
            }
            foreach (var (pin, ep) in endpoints)
            {
                if (pin == localPin || peers.ContainsKey(pin)) continue;
                var peer = new Peer(pin, new IPEndPoint(ep.Address, ep.Port));
                peers.Add(pin, peer);
                if (started) StartDial(peer);
            }
        }
        foreach (var peer in removed) peer.Removed.Cancel();
    }

    public bool TrySend(string pin, string payload)
    {
        if (payload.Length is 0 or > MaxBytes) return false;
        try
        {
            int length = Utf8.GetByteCount(payload);
            if (length > MaxBytes) return false;
            byte[] frame = new byte[length + 2];
            BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)length);
            Utf8.GetBytes(payload, frame.AsSpan(2));
            lock (gate)
                return peers.TryGetValue(pin, out var peer) && peer.Active?.Outbox.Writer.TryWrite(frame) == true;
        }
        catch (EncoderFallbackException) { return false; }
    }

    // Queue events in state transition order, outside the transport lock.
    // Readers wait for their own callback, bounding pending payloads per peer.
    Task Notify(Action action, Peer? current = null) => notifications = notifications.ContinueWith(_ =>
    {
        if (!disposed && current?.Removed.IsCancellationRequested != true) action();
    }, TaskScheduler.Default);

    async Task Accept()
    {
        var token = shutdown.Token;
        while (!token.IsCancellationRequested)
        {
            try { await inbound.WaitAsync(token); }
            catch (OperationCanceledException) { return; }
            try
            {
                var client = await listener.AcceptTcpClientAsync(token);
                _ = Task.Run(() => Connect(client, null, inbound));
            }
            catch (Exception) when (token.IsCancellationRequested) { return; }
            catch (SocketException)
            {
                inbound.Release();
                await Task.Delay(500);
            }
        }
    }

    void StartDial(Peer peer)
    {
        if (peer.Endpoint.Port != 0) _ = Task.Run(() => Dial(peer));
    }

    async Task Dial(Peer peer)
    {
        var token = peer.Removed.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await outbound.WaitAsync(token);
                bool needed;
                lock (gate) needed = !token.IsCancellationRequested && peer.Active == null;
                if (needed)
                {
                    TcpClient? client = null;
                    try { client = new TcpClient(peer.Endpoint.AddressFamily); }
                    catch (SocketException) { outbound.Release(); }
                    if (client != null) await Connect(client, peer, outbound);
                }
                else outbound.Release();
                await Task.Delay(Random.Shared.Next(12000, 17000), token);
            }
        }
        catch (OperationCanceledException) { }
    }

    async Task Connect(TcpClient client, Peer? expected, SemaphoreSlim slots)
    {
        Peer? peer = null;
        Session? session = null;
        bool negotiating = true;
        using var open = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token, expected?.Removed.Token ?? default);
        open.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            client.NoDelay = true;
            if (expected != null)
            {
                client.Client.Bind(new IPEndPoint(localAddress,0));
                await client.ConnectAsync(expected.Endpoint,open.Token);
            }
            if (client.Client.RemoteEndPoint is not IPEndPoint remote ||
                !IPAddress.IsLoopback(localAddress) && RadminNetwork.Parse(remote.Address.ToString()) == null) return;
            // Trust only the exact, currently paired certificate. These are
            // self-signed device identities, with no CA or DNS trust fallback.
            bool Verify(string pin)
            {
                lock (gate)
                    return peers.TryGetValue(pin,out peer) && (expected == null || expected == peer) &&
                        peer.Endpoint.Address.Equals(remote.Address);
            }
            if (expected == null && await IsEnrollmentAsync(client,open.Token))
            {
                await AcceptEnrollmentAsync(client,open.Token);
                return;
            }
            var tls = new DirectWire(client.GetStream(), credentials, Verify);
            await tls.Authenticate(expected != null, open.Token);
            if (peer == null) return;
            // The same two devices might belong to several different groups.
            var scope = networkId.ToByteArray();
            await tls.WriteAsync(scope,open.Token);
            await tls.ReadExactlyAsync(scope,open.Token);
            if (new Guid(scope) != networkId) return;
            // Only the lower pin selects a socket, regardless of who could
            // dial. An encrypted acknowledgement also confirms that *both*
            // TLS callbacks accepted the pair before we report it online.
            bool select = string.CompareOrdinal(localPin, peer.Pin) < 0;
            if (!select) await tls.WriteAsync(Ready, open.Token);
            byte[] ack = new byte[1];
            await tls.ReadExactlyAsync(ack, open.Token);
            if (ack[0] != Ready[0]) return;
            Session? previous;
            lock (gate)
            {
                if (peers.GetValueOrDefault(peer.Pin) != peer || select && peer.Active != null) return;
                previous = peer.Active;
                peer.Active = session = new Session(client);
                // A fresh authenticated session may supersede a stale socket
                // after a remote restart. Resend presence on the new session.
                if (previous != null) _ = Notify(() => ConnectionChanged?.Invoke(peer.Pin, false));
                _ = Notify(() => ConnectionChanged?.Invoke(peer.Pin, true), peer);
            }
            previous?.Client.Dispose();
            if (select) await tls.WriteAsync(Ready, open.Token);
            negotiating = false;
            slots.Release();
            using var live = CancellationTokenSource.CreateLinkedTokenSource(peer.Removed.Token);
            var read = Read(tls, peer, session, live.Token);
            var write = Write(tls, session, live.Token);
            await Task.WhenAny(read, write);
            live.Cancel();
            await Task.WhenAll(read, write);
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or
            InvalidOperationException or CryptographicException or ArgumentException) { }
        finally
        {
            if (negotiating) slots.Release();
            client.Dispose();
            if (session != null && peer != null)
            {
                lock (gate)
                {
                    if (peer.Active == session)
                    {
                        peer.Active = null;
                        _ = Notify(() => ConnectionChanged?.Invoke(peer.Pin, false));
                    }
                }
            }
        }
    }

    async Task Read(DirectWire tls, Peer peer, Session session, CancellationToken token)
    {
        byte[] header = new byte[2];
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        int burst = 0;
        long since = Environment.TickCount64;
        while (!token.IsCancellationRequested)
        {
            // Bound stale presence after a silent drop. Older launchers still
            // send an idle heartbeat every 12 seconds.
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            await tls.ReadExactlyAsync(header, deadline.Token);
            int length = BinaryPrimitives.ReadUInt16BigEndian(header);
            if (Environment.TickCount64 - since >= 1000) { burst = 0; since = Environment.TickCount64; }
            if (length > MaxBytes || ++burst > 100) return;
            if (length == 0) continue;
            byte[] body = new byte[length];
            await tls.ReadExactlyAsync(body, deadline.Token);
            string text = Utf8.GetString(body);
            Task delivered;
            lock (gate)
            {
                if (peer.Active != session) return;
                delivered = Notify(() => Received?.Invoke(peer.Pin, text), peer);
            }
            await delivered;
        }
    }

    static async Task Write(DirectWire tls, Session session, CancellationToken token)
    {
        byte[] heartbeat = [0, 0];
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        while (!token.IsCancellationRequested)
        {
            byte[] frame;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                idle.CancelAfter(TimeSpan.FromSeconds(6));
                try { frame = await session.Outbox.Reader.ReadAsync(idle.Token); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { frame = heartbeat; }
            }
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            await tls.WriteAsync(frame, deadline.Token);
            deadline.CancelAfter(Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        Peer[] removed;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            removed = peers.Values.ToArray();
            peers.Clear();
        }
        shutdown.Cancel();
        listener.Stop();
        foreach (var peer in removed) peer.Removed.Cancel();
    }
}
