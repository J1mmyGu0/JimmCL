namespace JimmCL.Desktop.Social;

// Old encrypted profiles are read by property name. Their FRP port, node and
// public address are deliberately absent from the virtual LAN routing model.
internal sealed record FriendCode(string Pin,string Name,int Face,string LanAddress = "")
{
    public const int MaxFriends = 100;
    public const int MaxMembers = 32;
    public const int FaceCount = 9;
    public override string ToString() => nameof(FriendCode);
    public string CheckDigits => Check(Pin);
    public static string Check(string pin) => string.Join(" ",pin[..24].Chunk(4).Select(chars => new string(chars)));
    public static bool ValidName(string? name) => name is { Length: > 0 and <= 24 } &&
        name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.');

    public bool Valid => ValidName(Name) && Pin is { Length: 64 } && Pin.All(char.IsAsciiHexDigitUpper) &&
        Face is >= 0 and < FaceCount && (LanAddress == "" || RadminNetwork.Parse(LanAddress) != null);

    public string Encode() => FormattableString.Invariant($"JCF5|{Pin}|{Name}|{Face}|{LanAddress}");

    public static FriendCode? Parse(string? code)
    {
        if (code is not { Length: > 0 and <= 160 } ||
            code.Split('|') is not ["JCF5",var pin,var name,var face,var address] ||
            face.Length != 1) return null;
        var result = new FriendCode(pin,name,face[0]-'0',address);
        return result.Valid && address.Length > 0 && code == result.Encode() ? result : null;
    }
}

internal enum FriendJoin { Closed, Ask, Open }
internal sealed record Contact(FriendCode Code,bool Pinned = false);
internal sealed record NetworkInfo(Guid Id,string Name,string Owner)
{
    public static bool ValidName(string? name) => name is { Length: > 0 and <= 24 } && name.Trim() == name &&
        name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.');
    public bool Valid => Id != Guid.Empty && ValidName(Name) && Owner is { Length: 64 } &&
        Owner.All(char.IsAsciiHexDigitUpper);
}
internal sealed record SavedNetwork(NetworkInfo Info,Contact[] Members);

internal sealed record SocialProfile(string Name,int Face,bool ShareGame,Contact[] Contacts)
{
    public const int MaxGroups = 25;
    public bool FollowProfile { get; init; }
    public FriendJoin Join { get; init; }
    public NetworkInfo? Network { get; init; }
    // A guest can finish setup without ever creating a group. Legacy profiles
    // have neither this flag nor a current network and still require consent.
    public bool AwaitingInvite { get; init; }
    public SavedNetwork[] Others { get; init; } = [];
    public Contact[] Archived { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RadminEnabled => Network != null;
    public override string ToString() => nameof(SocialProfile);

    internal static bool ValidMembers(string self,NetworkInfo? info,Contact[]? members)
    {
        if (members == null || members.Length > FriendCode.MaxFriends ||
            info != null && (!info.Valid || members.Length >= FriendCode.MaxMembers)) return false;
        var pins = new HashSet<string>(StringComparer.Ordinal) { self };
        return members.All(m => m?.Code is { Valid:true } c && pins.Add(c.Pin) &&
            (info == null || c.LanAddress.Length > 0)) && (info == null || pins.Contains(info.Owner));
    }

    public bool Valid(string self) => FriendCode.ValidName(Name) && Face is >= 0 and < FriendCode.FaceCount &&
        Enum.IsDefined(Join) && ValidMembers(self,Network,Contacts) && ValidMembers(self,null,Archived) &&
        Others is { Length: < MaxGroups } && (Network == null ? Others.Length == 0 && (!AwaitingInvite || Contacts.Length == 0) : !AwaitingInvite) &&
        Others.All(n => n?.Info != null && n.Info.Id != Network?.Id &&
            ValidMembers(self,n.Info,n.Members)) && Others.Select(n => n.Info.Id).Distinct().Count() == Others.Length;
}
