using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;

namespace JimmCL.Desktop.Social;

internal sealed partial class SocialService
{
    // The active room owns its membership list. Chats and drafts only live for
    // this launcher session and are kept separate when switching networks.
    readonly Dictionary<Guid,(Conversation Group,Dictionary<string,Conversation> Private)> sessions = [];
    bool joiningNetwork;

    internal void CreateNetwork(string name)
    {
        if (!NetworkInfo.ValidName(name) || Profile == null || Profile.Network == null && !Profile.AwaitingInvite || Profile.Others.Length >= SocialProfile.MaxGroups-1)
            throw new InvalidDataException();
        Activate(new(Guid.NewGuid(),name,Pin),[]);
    }

    internal void RenameNetwork(string name)
    {
        if (!NetworkInfo.ValidName(name) || ActiveNetwork is not { } current || current.Owner != Pin)
            throw new InvalidDataException();
        if (current.Name == name) return;
        Save(Profile! with { Network = current with { Name = name } });
        invitation = null;
        foreach (var (pin,chat) in chats)
            if (chat.Online) SendRoster(pin);
        Changed?.Invoke();
    }

    internal void SwitchNetwork(Guid id)
    {
        var target = Profile?.Others.SingleOrDefault(n => n.Info.Id == id);
        if (target == null) throw new InvalidDataException();
        Activate(target.Info,target.Members);
    }

    void Activate(NetworkInfo target,Contact[] members)
    {
        var profile = Profile!;
        var current = profile.Network;
        var others = profile.Others.Where(n => n.Info.Id != target.Id).ToList();
        if (current != null && current.Id != target.Id) others.Add(new(current,profile.Contacts));
        Save(profile with { AwaitingInvite = false, Network = target, Contacts = members, Others = others.ToArray() });
        Stop();
        if (current != null) sessions[current.Id] = (Group,new(chats));
        chats.Clear();
        sessions.Remove(target.Id,out var previous);
        Group = previous.Group ?? new();
        foreach (var contact in members)
            chats.Add(contact.Code.Pin,previous.Private?.GetValueOrDefault(contact.Code.Pin) ?? new());
        if (!Paused) Connect();
        FaceChanged?.Invoke();
        Changed?.Invoke();
    }

    internal FriendInvitation? Invitation(bool renew = false)
    {
        if (!Online || LocalAddress == null || ActiveNetwork is not { } network || network.Owner != Pin)
            return null;
        var self = MyCode();
        if (renew || invitation == null || invitation.Expires <= DateTimeOffset.UtcNow ||
            invitation.Contact != self || invitation.Network != network)
            invitation = FriendInvitation.Create(self,network,DateTimeOffset.UtcNow);
        return invitation;
    }

    async Task<bool> AcceptEnrollmentAsync(IFriendLink source,string pin,string secret,FriendCode contact) =>
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (disposed || source != wire || !Online || pin == Pin || pin != contact.Pin || !contact.Valid ||
                invitation is not { } allowed || allowed.Expires <= DateTimeOffset.UtcNow ||
                allowed.Network != ActiveNetwork || allowed.Network.Owner != Pin || allowed.Contact != MyCode() ||
                RadminNetwork.Endpoint(LocalAddress,contact) == null ||
                !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(secret),Encoding.ASCII.GetBytes(allowed.Secret)))
                return false;

            var members = Profile!.Contacts.ToList();
            var index = members.FindIndex(m => m.Code.Pin == pin);
            if (index < 0)
            {
                if (members.Count >= FriendCode.MaxMembers - 1) return false;
                members.Add(new(contact));
            }
            else members[index] = members[index] with { Code = contact };
            try { Save(Profile with { Contacts = members.ToArray() }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return false; }
            chats.TryAdd(pin,new());
            ApplyPeers();
            foreach (var (other,chat) in chats)
                if (chat.Online) SendRoster(other);
            Changed?.Invoke();
            return true;
        });

    internal async Task<bool> EnrollAsync(FriendInvitation offer,CancellationToken token)
    {
        var active = wire;
        var profile = Profile;
        if (token.IsCancellationRequested || joiningNetwork || active == null || !Online || profile == null ||
            profile.Network == null && !profile.AwaitingInvite ||
            FriendInvitation.Open(offer.Code,DateTimeOffset.UtcNow) != offer || offer.Contact.Pin == Pin ||
            offer.Network.Owner != offer.Contact.Pin || RadminNetwork.Endpoint(LocalAddress,offer.Contact) == null)
            return false;
        var saved = profile.Others.FirstOrDefault(n => n.Info.Id == offer.Network.Id);
        var current = offer.Network.Id == profile.Network?.Id;
        if (current && profile.Network!.Owner != offer.Contact.Pin ||
            saved != null && saved.Info.Owner != offer.Contact.Pin ||
            !current && saved == null && profile.Others.Length >= SocialProfile.MaxGroups-1) return false;
        joiningNetwork = true;
        try
        {
            var self = MyCode();
            if (!await active.EnrollAsync(offer.Contact,offer.Secret,self,token) ||
                token.IsCancellationRequested || active != wire || !Online || self.LanAddress != LocalAddress?.ToString()) return false;
            var known = current ? Profile!.Contacts : saved?.Members ?? [];
            var members = known.Where(c => c.Code.Pin != offer.Contact.Pin).ToList();
            members.Add(new(offer.Contact,known.Any(c => c.Code.Pin == offer.Contact.Pin && c.Pinned)));
            Activate(offer.Network,members.ToArray());
            return true;
        }
        finally { joiningNetwork = false; }
    }

    void SendRoster(string pin)
    {
        var roster = Profile!.Contacts.Select(m => m.Code.Encode()).ToArray();
        SendFrame(pin,new("roster",ActiveNetwork!.Id,ActiveNetwork.Name,roster));
    }

    // Only the pinned creator can introduce another device. Each client then
    // opens its own authenticated TLS channel to that member.
    void ReceiveRoster(string[]? roster,string name)
    {
        if (roster is not { Length: > 0 and < FriendCode.MaxMembers } || ActiveNetwork == null) return;
        // Earlier launchers sent an empty label. Only the authenticated owner
        // can change the title, without replacing the room or its history.
        if (name.Length == 0) name = ActiveNetwork.Name;
        if (!NetworkInfo.ValidName(name)) return;
        var profile = Profile!;
        var owner = profile.Contacts.Single(m => m.Code.Pin == ActiveNetwork.Owner);
        var members = new List<Contact> { owner };
        var pins = new HashSet<string>(StringComparer.Ordinal) { owner.Code.Pin };
        foreach (var encoded in roster)
        {
            if (FriendCode.Parse(encoded) is not { } code || !pins.Add(code.Pin)) return;
            if (code.Pin == Pin) continue;
            if (RadminNetwork.Endpoint(LocalAddress,code) == null) return;
            var previous = profile.Contacts.FirstOrDefault(m => m.Code.Pin == code.Pin);
            members.Add(new(code,previous?.Pinned ?? false));
        }
        if (!pins.Contains(Pin) || name == ActiveNetwork.Name && profile.Contacts.SequenceEqual(members)) return;
        try { Save(profile with { Network = ActiveNetwork with { Name = name }, Contacts = members.ToArray() }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return; }
        foreach (var former in chats.Keys.Where(pin => !pins.Contains(pin)).ToArray()) chats.Remove(former);
        foreach (var member in members) chats.TryAdd(member.Code.Pin,new());
        ApplyPeers();
        Group.Online = chats.Values.Any(c => c.Online);
        FaceChanged?.Invoke();
    }

    internal bool SendGroup(string text)
    {
        text = SingleLine(text).Trim();
        if (!Online || !ValidText(text)) return false;
        var id = Guid.NewGuid();
        int count = 0, sent = 0;
        foreach (var (pin,chat) in chats)
        {
            if (!chat.Online) continue;
            count++;
            if (SendFrame(pin,new("group",id,text))) sent++;
        }
        if (sent == 0) return false;
        Group.Draft = "";
        Group.Add(new(id,text,DateTime.Now,sent == count ? Receipt.Delivered : Receipt.Unconfirmed,Pin,Profile!.Name));
        Changed?.Invoke();
        return true;
    }
}
