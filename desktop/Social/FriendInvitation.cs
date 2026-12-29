using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace JimmCL.Desktop.Social;

// A short-lived bearer code identifies a virtual adapter and the device key.
// The code is shared privately. Only the creator admits members.
internal sealed record FriendInvitation(string Code,string Secret,DateTimeOffset Expires,FriendCode Contact,NetworkInfo Network)
{
    private const string Prefix = "JNET1-";
    private const int SecretSize = 32, Header = 8 + SecretSize, MaxSize = 384;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20);
    private static readonly UTF8Encoding Utf8 = new(false,true);
    public override string ToString() => nameof(FriendInvitation);

    // The admission token covers the entire invitation, including its network
    // ID, label, endpoint and expiry. The creator compares it with the live invite.
    static string AdmissionToken(ReadOnlySpan<byte> packet) =>
        Base64Url.EncodeToString(SHA256.HashData(packet));

    internal static FriendInvitation Create(FriendCode contact,NetworkInfo network,DateTimeOffset now)
    {
        if (FriendCode.Parse(contact.Encode()) != contact || !network.Valid || network.Owner != contact.Pin)
            throw new ArgumentException(nameof(contact));
        var expires = now.Add(Lifetime);
        Span<byte> data = stackalloc byte[MaxSize];
        BinaryPrimitives.WriteInt64BigEndian(data,expires.UtcTicks);
        RandomNumberGenerator.Fill(data[8..Header]);
        int size = Utf8.GetBytes($"{network.Id:N}|{network.Name}|{contact.Encode()}",data[Header..]);
        return new(Prefix + Base64Url.EncodeToString(data[..(Header+size)]),
            AdmissionToken(data[..(Header+size)]),expires,contact,network);
    }

    internal static FriendInvitation? Open(string? code,DateTimeOffset now) => Open(code,now,out _);

    internal static FriendInvitation? Open(string? code,DateTimeOffset now,out bool expired)
    {
        expired = false;
        if (code == null || code.Length <= Prefix.Length || code.Length > Prefix.Length + Base64Url.GetEncodedLength(MaxSize)
            || !code.StartsWith(Prefix,StringComparison.Ordinal)) return null;
        Span<byte> packet = stackalloc byte[MaxSize];
        var text = code.AsSpan(Prefix.Length);
        if (!Base64Url.IsValid(text) || !Base64Url.TryDecodeFromChars(text,packet,out int count) || count <= Header ||
            Base64Url.EncodeToString(packet[..count]) != text.ToString()) return null;
        long ticks = BinaryPrimitives.ReadInt64BigEndian(packet);
        if (ticks < DateTimeOffset.MinValue.UtcTicks || ticks > DateTimeOffset.MaxValue.UtcTicks || ticks - now.UtcTicks > Lifetime.Ticks)
            return null;
        try
        {
            var fields = Utf8.GetString(packet[Header..count]).Split('|',3);
            if (fields.Length != 3 || !Guid.TryParseExact(fields[0],"N",out var id) ||
                FriendCode.Parse(fields[2]) is not { } contact) return null;
            var network = new NetworkInfo(id,fields[1],contact.Pin);
            if (!network.Valid) return null;
            if (ticks <= now.UtcTicks)
            {
                expired = true;
                return null;
            }
            return new(code,AdmissionToken(packet[..count]),new DateTimeOffset(ticks,TimeSpan.Zero),contact,network);
        }
        catch (DecoderFallbackException) { return null; }
    }
}
