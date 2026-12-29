using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Channels;
using JimmCL.Desktop.Social;

internal static class DirectTransportChecks
{
    static X509Certificate2 Device()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=JimmCL test device", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        var now = DateTimeOffset.UtcNow;
        using var cert = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(1));
        byte[] bundle = cert.Export(X509ContentType.Pkcs12);
        try
        {
            return X509CertificateLoader.LoadPkcs12(bundle, null,
                (OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet)
                | X509KeyStorageFlags.Exportable);
        }
        finally { CryptographicOperations.ZeroMemory(bundle); }
    }

    // Inspect the actual listening socket without probing another network interface.
    static void CheckListener(DirectTransport transport, Action<bool,string> check)
    {
        var field = typeof(DirectTransport).GetField("listener",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var listener = field?.GetValue(transport) as TcpListener
            ?? throw new InvalidOperationException("Missing friend transport listener");
        check(listener.LocalEndpoint is IPEndPoint endpoint &&
              endpoint.Address.Equals(IPAddress.Loopback) && endpoint.Port > 0 && endpoint.Port == transport.Port,
              "friend transport must bind only 127.0.0.1 on the assigned port");
        using var contender = new TcpListener(IPAddress.Loopback, transport.Port);
        bool exclusive = false;
        try { contender.Start(); }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
        { exclusive = true; }
        check(exclusive,"a second service cannot claim the friend port");
    }

    static ChannelReader<(string Pin, string Data)> Observe(DirectTransport transport)
    {
        var events = Channel.CreateUnbounded<(string, string)>();
        transport.ConnectionChanged += (pin, online) => events.Writer.TryWrite((pin, online ? "+" : "-"));
        transport.Received += (pin, data) => events.Writer.TryWrite((pin, data));
        return events.Reader;
    }

    // A test-only loopback pipe copies opaque bytes. Waiting for an actual socket
    // close distinguishes a rejected handshake from a dial that never happened.
    static async Task<(byte[] Sent, byte[] Received)> Wire(TcpListener tap, int port, CancellationToken token)
    {
        using var left = await tap.AcceptTcpClientAsync(token);
        using var right = new TcpClient(AddressFamily.InterNetwork);
        await right.ConnectAsync(IPAddress.Loopback, port, token);
        using var done = CancellationTokenSource.CreateLinkedTokenSource(token);
        async Task<byte[]> Copy(NetworkStream from, NetworkStream to)
        {
            using var bytes = new MemoryStream();
            byte[] buffer = new byte[8192];
            try
            {
                int count;
                while ((count = await from.ReadAsync(buffer, done.Token)) > 0)
                {
                    bytes.Write(buffer, 0, count);
                    await to.WriteAsync(buffer.AsMemory(0, count), done.Token);
                }
            }
            catch (IOException) { } // A rejected peer may reset the socket.
            catch (OperationCanceledException) when (done.IsCancellationRequested) { }
            return bytes.ToArray();
        }
        var sent = Copy(left.GetStream(), right.GetStream());
        var received = Copy(right.GetStream(), left.GetStream());
        await Task.WhenAny(sent, received);
        done.Cancel();
        await Task.WhenAll(sent, received);
        token.ThrowIfCancellationRequested();
        return (await sent, await received);
    }

    static async Task CheckGroupAsync(Action<bool,string> check)
    {
        using var alice = Device();
        using var bob = Device();
        using var carol = Device();
        string a = DirectTransport.Fingerprint(alice), b = DirectTransport.Fingerprint(bob),
            c = DirectTransport.Fingerprint(carol);
        var groupId = Guid.NewGuid();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = deadline.Token;
        var passive = new IPEndPoint(IPAddress.Loopback,0);
        static TcpListener Tap()
        {
            var listener = new TcpListener(IPAddress.Loopback,0) { ExclusiveAddressUse = true };
            listener.Start();
            return listener;
        }
        async Task CheckOnline(ChannelReader<(string Pin,string Data)> events,string x,string y)
        {
            var first = await events.ReadAsync(token);
            var second = await events.ReadAsync(token);
            check(first == (x,"+") && second == (y,"+") || first == (y,"+") && second == (x,"+"),
                "each group device authenticates both other certificates regardless of dial order");
        }

        const string group = """{"Kind":"group","Id":"28c99336-eac9-48de-a3d7-985a8f62db93","Text":"group-4c16a7 大家好"}""";
        const string direct = """{"Kind":"chat","Id":"175d3f61-d275-4889-8394-2b8407634f44","Text":"private-fb890d"}""";
        const string reply = """{"Kind":"chat","Id":"a6cb25ab-c6b8-4a81-bd88-dceefe4e26a1","Text":"reply-27850b"}""";
        using (var first = new DirectTransport(alice,0,networkId:groupId))
        using (var second = new DirectTransport(bob,0,networkId:groupId))
        using (var third = new DirectTransport(carol,0,networkId:groupId))
        using (var ab = Tap())
        using (var ac = Tap())
        using (var bc = Tap())
        {
            var atA = Observe(first);
            var atB = Observe(second);
            var atC = Observe(third);
            var aToB = Wire(ab,second.Port,token);
            var aToC = Wire(ac,third.Port,token);
            var bToC = Wire(bc,third.Port,token);
            // Use one dialer per pair so every live socket traverses its own test pipe.
            third.SetPeers(new Dictionary<string,IPEndPoint> { [a] = passive, [b] = passive });
            second.SetPeers(new Dictionary<string,IPEndPoint> { [a] = passive, [c] = (IPEndPoint)bc.LocalEndpoint });
            first.SetPeers(new Dictionary<string,IPEndPoint> { [b] = (IPEndPoint)ab.LocalEndpoint, [c] = (IPEndPoint)ac.LocalEndpoint });
            third.Start();
            second.Start();
            first.Start();
            await CheckOnline(atA,b,c);
            await CheckOnline(atB,a,c);
            await CheckOnline(atC,a,b);
            check(first.TrySend(b,group) && first.TrySend(c,group) &&
                await atB.ReadAsync(token) == (a,group) && await atC.ReadAsync(token) == (a,group),
                "a group frame reaches both authenticated recipients");
            check(second.TrySend(c,direct) && third.TrySend(b,reply) &&
                await atC.ReadAsync(token) == (b,direct) && await atB.ReadAsync(token) == (c,reply) &&
                !atA.TryPeek(out _),"two group members exchange private frames directly");

            first.SetPeers(new Dictionary<string,IPEndPoint>());
            second.SetPeers(new Dictionary<string,IPEndPoint>());
            var captures = await Task.WhenAll(aToB,aToC,bToC).WaitAsync(TimeSpan.FromSeconds(15));
            foreach (var (sent,received) in captures)
            foreach (var bytes in new[] { sent,received })
                check(bytes.Length > 0 && bytes.AsSpan().IndexOf(groupId.ToByteArray()) < 0 &&
                    bytes.AsSpan().IndexOf("group-4c16a7"u8) < 0 && bytes.AsSpan().IndexOf("private-fb890d"u8) < 0 &&
                    bytes.AsSpan().IndexOf("reply-27850b"u8) < 0,"group scope and message text stay encrypted on every connection");
        }

        // Reuse the same trusted identities, changing only Bob's group. Wait for a
        // real handshake and socket close, not a delay or an unattempted dial.
        using var same = new DirectTransport(alice,0,networkId:groupId);
        using var different = new DirectTransport(bob,0,networkId:Guid.NewGuid());
        using var tap = Tap();
        var sender = Observe(same);
        var receiver = Observe(different);
        var attempt = Wire(tap,different.Port,token);
        different.SetPeers(new Dictionary<string,IPEndPoint> { [a] = passive });
        same.SetPeers(new Dictionary<string,IPEndPoint> { [b] = (IPEndPoint)tap.LocalEndpoint });
        different.Start();
        same.Start();
        var rejected = await attempt.WaitAsync(TimeSpan.FromSeconds(15));
        check(rejected.Sent.Length > 0 && rejected.Received.Length > 0 && !sender.TryPeek(out _) &&
            !receiver.TryPeek(out _) && !same.TrySend(b,group) && !different.TrySend(a,group),
            "mutually trusted devices in different groups cannot open a messaging session");
    }

    public static void Run(Action<bool,string> check) => Task.Run(async () =>
    {
        await CheckGroupAsync(check);
        using var alice = Device();
        using var bob = Device();
        using var other = Device();
        string a = DirectTransport.Fingerprint(alice), b = DirectTransport.Fingerprint(bob);
        string wrong = DirectTransport.Fingerprint(other);
        using var first = new DirectTransport(alice, 0);
        using var second = new DirectTransport(bob, 0);
        CheckListener(first, check);
        CheckListener(second, check);
        var atA = Observe(first);
        var atB = Observe(second);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = deadline.Token;
        first.Start();
        second.Start();
        var offer = FriendInvitation.Create(new(b,"Bob",1,"26.1.2.3"),new(Guid.NewGuid(),"Jim",b),DateTimeOffset.UtcNow);
        var own = new FriendCode(a,"Alice",0,"26.3.2.1");
        var endpoint = new IPEndPoint(IPAddress.Loopback,second.Port);
        int grants = 0;
        second.SetEnrollment((pin,secret,contact) =>
        {
            bool allowed = pin == a && contact == own && secret == offer.Secret;
            if (allowed) grants++;
            return Task.FromResult(allowed);
        });
        check(!await first.EnrollAsync(endpoint,b,new string('A',43),own,token),
            "wrong bearer never enrolls");
        check(await first.EnrollAsync(endpoint,b,offer.Secret,own,token) && grants == 1,
            "network enrollment carries the return address over pinned TLS");
        check(!atA.TryPeek(out _) && !atB.TryPeek(out _),"enrollment never activates chat by itself");
        static Dictionary<string, IPEndPoint> Peer(string pin, int port) => new() { [pin] = new(IPAddress.Loopback, port) };
        using var tap = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        tap.Start();
        int port = ((IPEndPoint)tap.LocalEndpoint).Port;
        async Task Rejected(string expected, string reason)
        {
            var attempt = Wire(tap, second.Port, token);
            first.SetPeers(Peer(expected, port));
            var bytes = await attempt.WaitAsync(TimeSpan.FromSeconds(15));
            check(bytes.Sent.Length > 0 && bytes.Received.Length > 0, "missing TLS handshake: " + reason);
            check(!atA.TryPeek(out _) && !atB.TryPeek(out _) && !first.TrySend(expected, "blocked"), reason);
            first.SetPeers(new Dictionary<string, IPEndPoint>());
        }

        await Rejected(b, "one-sided pairing must stay offline");
        second.SetPeers(Peer(a, 0)); // Bob can accept but cannot dial.
        await Rejected(wrong, "correct endpoint with a different pinned certificate must stay offline");
        var connection = Wire(tap, second.Port, token);
        first.SetPeers(Peer(b, port));
        check(await atA.ReadAsync(token) == (b, "+") && await atB.ReadAsync(token) == (a, "+"), "mutual TLS pair online");
        const string chat = "好友消息 direct-chat-4b314e\n第二行";
        string reply = "reply-87eb59".PadRight(16 * 1024, '!');
        check(!first.TrySend(b, new string('界', 6000)) && !first.TrySend(b, reply + "x") &&
            !first.TrySend(wrong, chat), "UTF-8 frame limit and recipient pin");
        check(first.TrySend(b, chat) && second.TrySend(a, reply), "enqueue both directions");
        check(await atB.ReadAsync(token) == (a, chat) && await atA.ReadAsync(token) == (b, reply), "intact UTF-8 and 16 KiB frames");
        second.SetPeers(new Dictionary<string, IPEndPoint>());
        check(!second.TrySend(a, chat), "revocation stops sending immediately");
        var wire = await connection.WaitAsync(TimeSpan.FromSeconds(15));
        check(wire.Sent.Length > Encoding.UTF8.GetByteCount(chat) && wire.Received.Length > reply.Length &&
            wire.Sent.AsSpan().IndexOf("direct-chat-4b314e"u8) < 0 && wire.Received.AsSpan().IndexOf("reply-87eb59"u8) < 0,
            "plaintext appeared on the wire");
        check(await atB.ReadAsync(token) == (a, "-") && await atA.ReadAsync(token) == (b, "-") &&
            !first.TrySend(b, chat), "revocation closes both ends");
        // Re-pair directly on fresh endpoints without the test pipe.
        first.SetPeers(Peer(b, 0));
        second.SetPeers(Peer(a, first.Port));
        check(await atA.ReadAsync(token) == (b, "+") && await atB.ReadAsync(token) == (a, "+") &&
            second.TrySend(a, chat) && await atA.ReadAsync(token) == (b, chat), "re-pair in the reverse direction");
    }).GetAwaiter().GetResult();
}
