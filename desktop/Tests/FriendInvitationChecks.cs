using System.Net;
using JimmCL.Desktop.Social;

internal static class FriendInvitationChecks
{
    public static void Run(Action<bool,string> require)
    {
        var now = new DateTimeOffset(2026,12,28,8,30,0,TimeSpan.FromHours(8)).AddTicks(4321);
        var peer = new FriendCode(new string('A',64),new string('星',24),8,"26.1.2.3");
        var network = new NetworkInfo(Guid.NewGuid(),new string('蓝',24),peer.Pin);
        var invite = FriendInvitation.Create(peer,network,now);
        var another = FriendInvitation.Create(peer,network,now);
        require(invite.Code.StartsWith("JNET1-",StringComparison.Ordinal) && invite.Secret != another.Secret,
            "one opaque group code with a fresh bearer secret");
        require(FriendInvitation.Open(invite.Code,now) == invite && invite.Network == network && invite.Contact == peer,
            "round trip pinned device and maximum network and profile names");
        require(!invite.ToString().Contains(invite.Secret),"invitation redacted in diagnostics");
        require(FriendInvitation.Open(invite.Code,now.AddTicks(-1)) == null &&
            FriendInvitation.Open(invite.Code,invite.Expires.AddTicks(-1)) != null &&
            FriendInvitation.Open(invite.Code,invite.Expires) == null,"invitation validity boundaries");
        require(FriendInvitation.Open(invite.Code,invite.Expires,out bool expired) == null && expired &&
            FriendInvitation.Open("bad",now,out expired) == null && !expired,
            "explain expired and malformed invites separately");
        foreach (var bad in new[] {"",peer.Encode(),invite.Code+"=",invite.Code.Insert(10," "),
            "JCL3-"+invite.Code[5..],"JCL4-"+new string('A',5000),invite.Code[..^3]})
            require(FriendInvitation.Open(bad,now) == null,"reject invalid single code");
        foreach (var address in new[] { "", "10.1.2.3","192.168.1.5","127.0.0.1","26.0.0.0","26.255.255.255",
            "26.1", "example.org", "::ffff:26.1.2.3", "1.1.1.1" })
        {
            bool rejected = false;
            try { FriendInvitation.Create(peer with { LanAddress = address },network,now); }
            catch (ArgumentException) { rejected = true; }
            require(rejected,"only canonical virtual addresses may be used");
        }
        require(RadminNetwork.IsAdapter("Ethernet","Famatech Radmin LAN Ethernet Adapter") &&
            !RadminNetwork.IsAdapter("Ethernet","Wi-Fi") && RadminNetwork.Endpoint(IPAddress.Parse("26.1.2.3"),peer) == null,
            "use the virtual adapter and reject the local endpoint");
    }
}
