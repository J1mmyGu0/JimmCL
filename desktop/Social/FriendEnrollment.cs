using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace JimmCL.Desktop.Social;

internal sealed partial class DirectTransport
{
    private const byte Enroll = 0x4a;
    private Func<string, string, FriendCode, Task<bool>>? enroll;
    internal void SetEnrollment(Func<string,string,FriendCode,Task<bool>> accept) => Volatile.Write(ref enroll,accept);

    private static async Task<bool> IsEnrollmentAsync(TcpClient client,CancellationToken token)
    {
        byte[] first = new byte[1];
        return await client.Client.ReceiveAsync(first,SocketFlags.Peek,token) == 1 && first[0] == Enroll;
    }

    private async Task AcceptEnrollmentAsync(TcpClient client,CancellationToken token)
    {
        var accept = Volatile.Read(ref enroll);
        if (accept == null) return;
        var stream = client.GetStream();
        byte[] header = new byte[2];
        await stream.ReadExactlyAsync(header.AsMemory(0,1),token);
        if (header[0] != Enroll) return;
        string pin = "";
        var tls = new DirectWire(stream,credentials,peer =>
        {
            pin = peer;
            return peer != localPin;
        },enrollment:true);
        await tls.Authenticate(false,token);

        await tls.ReadExactlyAsync(header,token);
        int count = BinaryPrimitives.ReadUInt16BigEndian(header);
        if (count is <= 44 or > 512) return;
        byte[] bytes = new byte[count];
        await tls.ReadExactlyAsync(bytes,token);
        try
        {
            string body = Utf8.GetString(bytes);
            if (body.Length <= 44 || body[43] != '\n' || FriendCode.Parse(body[44..]) is not { } contact || contact.Pin != pin) return;
            if (!IPAddress.IsLoopback(localAddress) &&
                (client.Client.RemoteEndPoint is not IPEndPoint remote ||
                 !remote.Address.Equals(RadminNetwork.Parse(contact.LanAddress)))) return;
            bool accepted = await accept(pin,body[..43],contact).WaitAsync(token);
            await tls.WriteAsync(accepted ? Ready : new byte[1],token);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal async Task<bool> EnrollAsync(IPEndPoint endpoint,string ownerPin,string secret,FriendCode own,CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token,shutdown.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        token = deadline.Token;
        using var client = new TcpClient(endpoint.AddressFamily);
        client.Client.Bind(new IPEndPoint(localAddress,0));
        await client.ConnectAsync(endpoint,token);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[]{Enroll},token);
        var tls = new DirectWire(stream,credentials,pin => pin == ownerPin,enrollment:true);
        await tls.Authenticate(true,token);
        byte[] body = Utf8.GetBytes(secret + "\n" + own.Encode());
        byte[] packet = new byte[2+body.Length];
        try
        {
            BinaryPrimitives.WriteUInt16BigEndian(packet,(ushort)body.Length);
            body.CopyTo(packet,2);
            await tls.WriteAsync(packet,token);
            var answer = new byte[1];
            await tls.ReadExactlyAsync(answer,token);
            return answer[0] == Ready[0];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(body);
            CryptographicOperations.ZeroMemory(packet);
        }
    }
}
