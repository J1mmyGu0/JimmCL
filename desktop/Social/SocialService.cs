using System.Collections.Concurrent;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;
using System.Net;
using System.Globalization;

namespace JimmCL.Desktop.Social;

internal enum Receipt { Incoming, Pending, Delivered, Unconfirmed }
internal enum FriendConnectionState { Disabled, Loading, Connecting, Disconnected, Paused, Ready }
internal sealed record ChatLine(Guid Id, string Text, DateTime Time, Receipt Receipt);

internal sealed class Conversation
{
    internal const int HistoryLimit = 100;
    internal bool HistoryUnavailable, ArchiveUnreadable;
    internal bool Online;
    internal string Game = "", Draft = "", Name = "";
    internal string FacePixels = "", RemoteSkin = "";
    internal bool PresetPending;
    internal int? FaceOverride;
    internal int Unread;
    internal FriendJoin RemoteJoin;
    // A room rename keeps the link. Reconnecting the same member invalidates
    // work in flight, even if the game and the virtual address are unchanged.
    internal Guid ConnectionId;
    internal Guid RemoteWorld;
    internal bool Joinable => Online && Game.Length > 0 && RemoteWorld != Guid.Empty &&
        RemoteJoin is FriendJoin.Ask or FriendJoin.Open;
    internal Guid JoinRequest, Joining, GameInvite, LastGameInvite;
    internal DateTimeOffset InviteExpires, InvitedUntil;
    internal bool Invited => GameInvite != Guid.Empty && InviteExpires > DateTimeOffset.UtcNow;
    internal DateTimeOffset JoinRequestExpiry, JoinExpiry;
    internal readonly List<ChatLine> Lines = [];
    internal DateTime LastNotice;
    internal long Window;
    internal int Frames;

    internal void Add(ChatLine line)
    {
        if (Lines.Count == HistoryLimit) Lines.RemoveAt(0);
        Lines.Add(line);
    }

    internal void Disconnect()
    {
        Online = false;
        Game = "";
        // A preset-only update supersedes a skin even if the peer immediately leaves.
        if (PresetPending) FacePixels = "";
        PresetPending = false;
        RemoteSkin = "";
        RemoteJoin = FriendJoin.Closed;
        ConnectionId = RemoteWorld = Guid.Empty;
        JoinRequest = Joining = GameInvite = LastGameInvite = Guid.Empty;
        JoinRequestExpiry = JoinExpiry = InviteExpires = InvitedUntil = default;
        for (var i = 0; i < Lines.Count; i++)
            if (Lines[i].Receipt == Receipt.Pending)
                Lines[i] = Lines[i] with { Receipt = Receipt.Unconfirmed };
    }
}

// Mutable application state stays on the UI dispatcher. Only the TLS transport
// works off-thread. No incoming data is logged, rendered as markup, or executed.
internal sealed partial class SocialService(DesktopContext ctx) : IDisposable
{
    internal event Action? Changed;
    internal event Action<string,bool>? Notice;
    internal event Action<string,string>? GameNotice;
    internal event Action<string,Guid>? DirectJoin;
    internal event Action<string>? IncomingJoin;
    internal event Action<string>? GameInvitation;
    IDisposable? gameInviteTimer;
    internal event Action<string,string,int>? JoinReady;
    internal event Action<string>? JoinDeclined;
    private FriendInvitation? invitation;
    internal SocialProfile? Profile { get; private set; }
    internal bool Online => wire?.Online == true;
    internal string Problem => wire?.Problem ?? "";
    internal IPAddress? LocalAddress => wire?.Address;
    internal NetworkInfo? ActiveNetwork => Profile?.Network;
    internal bool Connecting => Configured && !Online && Problem.Length == 0;
    internal FriendConnectionState ConnectionState => Busy ? FriendConnectionState.Loading :
        Paused ? FriendConnectionState.Paused : Online ? FriendConnectionState.Ready :
        Connecting ? FriendConnectionState.Connecting : Configured || Profile != null ?
        FriendConnectionState.Disconnected : FriendConnectionState.Disabled;
#if SOCIAL_HEADLESS_TESTS
    internal static Func<string,Guid,IFriendLink>? TestLinkFactory { get; set; }
#endif
    internal bool Paused { get; private set; }
    internal bool Configured => wire != null;
    internal bool Busy { get; private set; }
    internal string Pin => storage == null ? "" : DirectTransport.Fingerprint(storage.Identity);
    internal string Game => Profile?.ShareGame == true && Online ? game : "";
    internal string FacePixels { get; private set; } = "";
    internal event Action? FaceChanged;
    internal IReadOnlyDictionary<string,Conversation> Chats => chats;
    readonly Dictionary<string,Conversation> chats = [];
    SocialStorage? storage;
    IFriendLink? wire;
    volatile bool disposed;
    readonly FriendPortraits portraits = new(ctx);
    string game = "", skinReference = "";
    int queued;

    internal async Task OpenAsync(string name, int face, bool share, bool restore, bool followProfile = false,FriendJoin join = FriendJoin.Closed,
        string? groupName = null)
    {
        if (disposed || Busy || Configured) return;
        Busy = true;
        Changed?.Invoke();
        try
        {
            if (storage == null)
            {
                var store = await SocialStorage.OpenAsync(ctx);
                if (disposed) { store.Dispose(); return; }
                try
                {
                    var saved = store.Read();
                    if (saved != null && !saved.Valid(DirectTransport.Fingerprint(store.Identity))) throw new InvalidDataException();
                    if (saved?.Network is { } network)
                    {
                        var restored = await Task.Run(() => saved.Contacts.ToDictionary(
                            c => c.Code.Pin,c => ReadChat(store,network.Id,c.Code.Pin)));
                        if (disposed) { store.Dispose(); return; }
                        foreach (var (pin,chat) in restored) chats.Add(pin,chat);
                    }
                    Profile = saved;
                    storage = store;
                }
                catch { store.Dispose(); throw; }
            }
            if (Profile?.Network == null && Profile?.AwaitingInvite != true)
            {
                if (restore) return;
                Save(PrepareNetwork(new SocialProfile(name,face,share,Profile?.Contacts ?? [])
                    { FollowProfile = followProfile, Join = join },groupName));
            }
            Paused = false;
            RefreshFace(true);
            Connect();
        }
        finally { Busy = false; if (!disposed) Changed?.Invoke(); }
    }

    SocialProfile PrepareNetwork(SocialProfile profile,string? groupName) => profile with
    {
        Archived = profile.AwaitingInvite ? profile.Archived : profile.Contacts,
        Contacts = [],
        AwaitingInvite = groupName == null,
        Network = groupName == null ? null : new(Guid.NewGuid(),groupName,Pin)
    };

    void Connect()
    {
        if (ActiveNetwork == null && Profile?.AwaitingInvite != true) return;
        // A guest without a group has no peers and cannot issue invitations.
        // Only the outgoing enrollment handshake uses this temporary link.
        var networkId = ActiveNetwork?.Id ?? Guid.NewGuid();
        IFriendLink connection;
#if SOCIAL_HEADLESS_TESTS
        if (TestLinkFactory != null) connection = TestLinkFactory(Pin,networkId);
        else
#endif
        connection = new RadminFriendLink(ctx,storage!.Identity,networkId);
        try
        {
            // Transport events may arrive faster than the UI can process them.
            // In particular, a rebind can go offline and back online in one turn.
            var sessions = new ConcurrentDictionary<string,Guid>(StringComparer.Ordinal);
            connection.AvailabilityChanged += () =>
            {
                bool available = connection.Online;
                if (!available) sessions.Clear();
                Dispatch(connection,() =>
                {
                    if (!available)
                    {
                        ResetWorld();
                        foreach (var chat in chats.Values) chat.Disconnect();
                        invitation = null;
                        FaceChanged?.Invoke();
                    }
                    Changed?.Invoke();
                });
            };
            connection.ConnectionChanged += (pin,connected) =>
            {
                if (connected)
                {
                    var id = Guid.NewGuid();
                    if (!sessions.TryAdd(pin,id)) return;
                    Dispatch(connection,() =>
                    {
                        if (sessions.GetValueOrDefault(pin) == id) Connected(pin,id);
                    });
                }
                else if (sessions.TryRemove(pin,out var id))
                    Dispatch(connection,() =>
                    {
                        if (chats.TryGetValue(pin,out var chat) && chat.ConnectionId == id)
                        {
                            chat.Disconnect();
                            FaceChanged?.Invoke();
                            Changed?.Invoke();
                        }
                    });
            };
            connection.Received += (pin,data) =>
            {
                if (!sessions.TryGetValue(pin,out var id)) return;
                Dispatch(connection,() =>
                {
                    if (sessions.GetValueOrDefault(pin) == id) Receive(pin,id,data);
                },true);
            };
            wire = connection;
            connection.SetEnrollment((pin,secret,contact) => AcceptEnrollmentAsync(connection,pin,secret,contact));
            ApplyPeers();
            connection.Start();
        }
        catch
        {
            wire = null;
            connection.Dispose();
            throw;
        }
    }

    void Dispatch(IFriendLink source, Action action, bool data = false)
    {
        if (disposed) return;
        // Drop excess input before queueing further work on a busy UI.
        if (data && Interlocked.Increment(ref queued) > 256) { Interlocked.Decrement(ref queued); return; }
        Dispatcher.UIThread.Post(() =>
        {
            if (data) Interlocked.Decrement(ref queued);
            if (!disposed && source == wire) action();
        });
    }

    void Save(SocialProfile value)
    {
        if (storage == null || !value.Valid(Pin)) throw new InvalidDataException();
        storage.Save(value);
        Profile = value;
    }

    internal void Pause()
    {
        if (Profile == null || Busy) return;
        // Only this launcher session goes offline. On the next startup the
        // existing identity reconnects without requiring a visit to Friends.
        Paused = true;
        Stop();
        FaceChanged?.Invoke();
        Changed?.Invoke();
    }

    internal bool Reconnect()
    {
        if (disposed || Busy || Online || Connecting || storage == null ||
            Profile is not { RadminEnabled:true } and not { AwaitingInvite:true }) return false;
        Busy = true;
        Changed?.Invoke();
        try
        {
            // Retire only the link. The existing identity, group membership,
            // saved chats and drafts remain owned by this service.
            Stop();
            Paused = false;
            RefreshFace(true);
            Connect();
            return true;
        }
        finally { Busy = false; if (!disposed) Changed?.Invoke(); }
    }

    void Stop()
    {
        ResetWorld();
        invitation = null;
        gameInviteTimer?.Dispose();
        gameInviteTimer = null;
        var previous = wire;
        wire = null;
        previous?.Dispose();
        foreach (var chat in chats.Values) chat.Disconnect();
    }

    internal void UpdateProfile(string name,int face,bool share,bool? followProfile = null,FriendJoin? join = null,string? groupName = null)
    {
        var current = Profile!;
        var next = current with { Name = name, Face = face, ShareGame = share, FollowProfile = followProfile ?? current.FollowProfile,
            Join = join ?? current.Join };
        bool setup = current.Network == null && (!current.AwaitingInvite || groupName != null);
        Save(setup ? PrepareNetwork(next,groupName) : next);
        if (setup)
        {
            Stop();
            if (!Paused) Connect();
        }
        if (current.Name != name)
        {
            invitation = null;
            foreach (var (pin,chat) in chats)
                if (chat.Online) SendFrame(pin,new("name",Guid.Empty,name));
        }
        RefreshFace(current.Face != face || current.FollowProfile != Profile!.FollowProfile);
        if (share != current.ShareGame || current.Join != Profile!.Join)
        {
            ResetWorld();
            Broadcast();
        }
        Changed?.Invoke();
    }

    internal void RefreshFace(bool force = false)
    {
        if (disposed || Profile == null) return;
        var pixels = Profile.FollowProfile ? ProfileFace.Read(ctx) : "";
        var reference = Profile.FollowProfile ? ProfileFace.Reference(ctx) : "";
        if (!force && pixels == FacePixels && reference == skinReference) return;
        FacePixels = pixels;
        skinReference = reference;
        foreach (var (pin,chat) in chats)
            if (chat.Online) SendFace(pin);
        FaceChanged?.Invoke();
        Changed?.Invoke();
    }

    void SendFace(string pin)
    {
        var face = ((char)('0' + Profile!.Face)).ToString();
        if (skinReference.Length == 0) SendFrame(pin,new("avatar",Guid.Empty,face));
        else SendFrame(pin,new("skin",Guid.Empty,face + skinReference));
    }

    internal FriendCode MyCode() => new(Pin,Profile!.Name,Profile.Face,LocalAddress?.ToString() ?? "");

    internal string NameOf(FriendCode contact) =>
        chats.TryGetValue(contact.Pin,out var chat) && chat.Name.Length > 0 ? chat.Name : contact.Name;

    internal void SetPinned(string pin, bool pinned)
    {
        Save(Profile! with { Contacts = Profile.Contacts.Select(x =>
            x.Code.Pin == pin ? x with { Pinned = pinned } : x).ToArray() });
        Changed?.Invoke();
    }

    void ApplyPeers() => wire?.SetPeers(Profile!.Contacts.Select(x => x.Code));

    void Connected(string pin,Guid id)
    {
        if (!Online || !chats.TryGetValue(pin,out var chat)) return;
        // An authenticated link can exchange initial state. Only a valid
        // presence from the remote launcher makes this member visible online.
        chat.ConnectionId = id;
        SendPresence(pin);
        if (ActiveNetwork?.Owner == Pin) SendRoster(pin);
        SendFace(pin);
        SendFrame(pin,new("name",Guid.Empty,Profile!.Name));
    }

    void Broadcast()
    {
        foreach (var (pin,chat) in chats)
            if (chat.Online) SendPresence(pin);
    }

    void SendPresence(string pin)
    {
        var label = Game;
        SendFrame(pin,new("presence",Guid.Empty,label));
        // A nonempty ID proves the host advertised a specific LAN session, not just its preferences.
        var world = CanHost ? HostedWorld : Guid.Empty;
        var rule = world != Guid.Empty ? Profile!.Join : FriendJoin.Closed;
        SendFrame(pin,new("join-policy",world,((int)rule).ToString(CultureInfo.InvariantCulture)));
    }

    // An invitation carries only the game label already shared over this link.
    // It grants no access. Accepting still requires the normal join handshake.
    internal bool InviteToGame(string pin)
    {
        if (!CanHost ||
            !chats.TryGetValue(pin,out var chat) || !chat.Online || chat.InvitedUntil > DateTimeOffset.UtcNow ||
            !SendFrame(pin,new("game-invite",Guid.NewGuid(),Game))) return false;
        chat.InvitedUntil = DateTimeOffset.UtcNow.AddMinutes(1);
        WatchGameInvites();
        Changed?.Invoke();
        return true;
    }

    internal bool RespondToGameInvite(string pin,Guid id,bool accept)
    {
        if (!chats.TryGetValue(pin,out var chat) || !chat.Online || !chat.Invited || chat.GameInvite != id)
            return false;
        if (accept) return RequestJoin(pin);
        chat.GameInvite = Guid.Empty;
        Changed?.Invoke();
        return true;
    }

    void WatchGameInvites()
    {
        gameInviteTimer ??= DispatcherTimer.Run(() =>
        {
            var now = DateTimeOffset.UtcNow;
            bool pending = false, changed = false;
            foreach (var chat in chats.Values)
            {
                if (chat.GameInvite != Guid.Empty && chat.InviteExpires <= now)
                {
                    chat.GameInvite = Guid.Empty;
                    changed = true;
                }
                if (chat.InvitedUntil != default && chat.InvitedUntil <= now)
                {
                    chat.InvitedUntil = default;
                    changed = true;
                }
                if (chat.Joining != Guid.Empty && chat.JoinExpiry <= now)
                {
                    chat.Joining = Guid.Empty;
                    changed = true;
                }
                if (chat.JoinRequest != Guid.Empty && chat.JoinRequestExpiry <= now)
                {
                    chat.JoinRequest = Guid.Empty;
                    changed = true;
                }
                pending |= chat.GameInvite != Guid.Empty || chat.InvitedUntil != default ||
                    chat.Joining != Guid.Empty || chat.JoinRequest != Guid.Empty;
            }
            if (!pending) gameInviteTimer = null;
            if (changed) Changed?.Invoke();
            return pending;
        },TimeSpan.FromSeconds(1));
    }

    internal bool RequestJoin(string pin)
    {
        if (!chats.TryGetValue(pin,out var chat) || !chat.Joinable ||
            chat.Joining != Guid.Empty && chat.JoinExpiry > DateTimeOffset.UtcNow)
            return false;
        var id = Guid.NewGuid();
        if (!SendFrame(pin,new("join-request",id,chat.RemoteWorld.ToString("N")))) return false;
        WatchGameInvites();
        chat.Joining = id;
        chat.JoinExpiry = DateTimeOffset.UtcNow.AddSeconds(90);
        chat.GameInvite = Guid.Empty;
        Changed?.Invoke();
        return true;
    }

    internal bool TakeJoinRequest(string pin,Guid id)
    {
        if (!chats.TryGetValue(pin,out var chat) || !chat.Online || id == Guid.Empty || chat.JoinRequest != id)
            return false;
        bool active = chat.JoinRequestExpiry > DateTimeOffset.UtcNow && CanHost;
        chat.JoinRequest = Guid.Empty;
        chat.JoinRequestExpiry = default;
        Changed?.Invoke();
        return active;
    }

    internal bool SameConnection(string pin,Guid connection) => Online && connection != Guid.Empty &&
        chats.TryGetValue(pin,out var chat) && chat.Online && chat.ConnectionId == connection;

    internal IPEndPoint? GameEndpoint(string pin,int port)
    {
        if (!Online || !chats.TryGetValue(pin,out var chat) || !chat.Joinable ||
            port == RadminNetwork.Port || Profile?.Contacts.FirstOrDefault(m => m.Code.Pin == pin) is not { } member)
            return null;
        return RadminNetwork.Endpoint(LocalAddress,member.Code,port);
    }

    internal void JoinReply(string pin,Guid id,int port)
    {
        if (chats.TryGetValue(pin,out var chat) && chat.Online && id != Guid.Empty)
            SendFrame(pin,new("join-result",id,CanHost && port == sharedPort ? port.ToString(CultureInfo.InvariantCulture) : ""));
    }

    sealed record Frame(string Kind,Guid Id,string Text,string[]? Members = null);
    static readonly JsonSerializerOptions Options = new() { MaxDepth = 3 };
    bool SendFrame(string pin, Frame frame) => wire?.TrySend(pin,JsonSerializer.Serialize(frame,Options)) == true;
    internal static string SingleLine(string value) => value.ReplaceLineEndings(" ").Replace('\v',' ');
    static bool ValidText(string? value) => value is { Length: > 0 and <= 2000 } && !string.IsNullOrWhiteSpace(value)
        && !value.Any(c => (char.IsControl(c) && c is not ('\n' or '\r' or '\t')) || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

    internal bool Send(string pin,string text)
    {
        text = SingleLine(text).Trim();
        if (!chats.TryGetValue(pin,out var chat) || !chat.Online || !ValidText(text)) return false;
        var id = Guid.NewGuid();
        if (!SendFrame(pin,new("chat",id,text))) return false;
        chat.Draft = "";
        chat.Add(new(id,text,DateTime.Now,Receipt.Pending));
        Remember(pin,chat);
        Changed?.Invoke();
        return true;
    }

    void Receive(string pin,Guid connectionId,string payload)
    {
        if (!Online || !chats.TryGetValue(pin,out var chat) || chat.ConnectionId != connectionId) return;
        var now = Environment.TickCount64;
        if (now-chat.Window >= 1000) { chat.Window = now; chat.Frames = 0; }
        if (++chat.Frames > 40) return;
        Frame? message;
        try { message = JsonSerializer.Deserialize<Frame>(payload,Options); }
        catch (JsonException) { return; }
        if (message?.Text == null) return;
        // Older hosts send their authenticated membership list before presence.
        if (!chat.Online && message.Kind is not ("presence" or "roster")) return;
        if (message.Kind == "chat")
        {
            if (message.Text.Length > 2000) return;
            message = message with { Text = SingleLine(message.Text).Trim() };
        }
        switch (message.Kind)
        {
            case "avatar" when message.Id == Guid.Empty && message.Text.Length is 1 or 257 &&
                message.Text[0] is >= '0' and <= '8':
                var pixels = message.Text[1..];
                int face = message.Text[0]-'0';
                if (pixels.Length != 0 && !ProfileFace.Valid(pixels)) return;
                if (!chat.PresetPending && chat.RemoteSkin.Length == 0 && chat.FacePixels == pixels && chat.FaceOverride == face) return;
                chat.RemoteSkin = "";
                chat.FaceOverride = face;
                UpdateRemoteIdentity(pin,c => c.Face == face ? c : c with { Face = face });
                chat.PresetPending = pixels.Length == 0 && chat.FacePixels.Length != 0;
                if (chat.PresetPending)
                {
                    Remember(pin,chat);
                    _ = ApplyPresetAsync(pin,chat,connectionId,face);
                    break;
                }
                chat.FacePixels = pixels;
                Remember(pin,chat);
                FaceChanged?.Invoke();
                break;
            case "skin" when message.Id == Guid.Empty && message.Text.Length is >= 5 and <= 34 &&
                message.Text[0] is >= '0' and <= '8':
                var reference = message.Text[1..].Split(':',2);
                if (reference.Length != 2 || !ProfileFace.ValidName(reference[0]) ||
                    !ProfileFace.ValidRevision(reference[1])) return;
                int preset = message.Text[0]-'0';
                if (chat.PresetPending || chat.FaceOverride != preset)
                {
                    chat.PresetPending = false;
                    chat.FaceOverride = preset;
                    UpdateRemoteIdentity(pin,c => c.Face == preset ? c : c with { Face = preset });
                    Remember(pin,chat);
                    FaceChanged?.Invoke();
                }
                chat.RemoteSkin = message.Text;
                _ = UpdateRemoteSkinAsync(pin,chat,message.Text,reference[0],reference[1]);
                break;
            case "name" when message.Id == Guid.Empty && FriendCode.ValidName(message.Text):
                if (chat.Name == message.Text) return;
                chat.Name = message.Text;
                UpdateRemoteIdentity(pin,c => c.Name == message.Text ? c : c with { Name = message.Text });
                break;
            case "presence" when message.Id == Guid.Empty && message.Members == null && GamePresence.IsValid(message.Text):
                if (chat.Online && chat.Game == message.Text) return;
                bool arrived = !chat.Online;
                chat.Online = true;
                chat.GameInvite = chat.Joining = Guid.Empty;
                chat.RemoteJoin = FriendJoin.Closed;
                chat.RemoteWorld = Guid.Empty;
                chat.Game = message.Text;
                if (arrived)
                {
                    FaceChanged?.Invoke();
                    if ((DateTime.UtcNow-chat.LastNotice).TotalSeconds > 30)
                    {
                        chat.LastNotice = DateTime.UtcNow;
                        Notice?.Invoke(pin,false);
                    }
                }
                if (chat.Game.Length > 0) GameNotice?.Invoke(pin,chat.Game);
                break;
            case "join-policy" when message.Text is "0" or "1" or "2":
                // Older peers sent a preference even when no world was open.
                var rule = chat.Game.Length > 0 && message.Id != Guid.Empty
                    ? (FriendJoin)(message.Text[0]-'0') : FriendJoin.Closed;
                var world = rule == FriendJoin.Closed ? Guid.Empty : message.Id;
                if (world != chat.RemoteWorld || rule != chat.RemoteJoin)
                {
                    chat.GameInvite = chat.Joining = Guid.Empty;
                    chat.InviteExpires = chat.JoinExpiry = default;
                }
                chat.RemoteWorld = world;
                chat.RemoteJoin = rule;
                break;
            case "game-invite" when message.Id != Guid.Empty && message.Members == null &&
                chat.Joinable && message.Text == chat.Game:
                if (message.Id == chat.LastGameInvite || chat.InviteExpires > DateTimeOffset.UtcNow ||
                    chat.Joining != Guid.Empty && chat.JoinExpiry > DateTimeOffset.UtcNow) return;
                chat.GameInvite = chat.LastGameInvite = message.Id;
                chat.InviteExpires = DateTimeOffset.UtcNow.AddMinutes(1);
                WatchGameInvites();
                GameInvitation?.Invoke(pin);
                break;
            case "join-request" when message.Id != Guid.Empty:
                if (!CanHost || !Guid.TryParseExact(message.Text,"N",out var requested) || requested != HostedWorld)
                {
                    JoinReply(pin,message.Id,0);
                    return;
                }
                if (chat.JoinRequestExpiry > DateTimeOffset.UtcNow) return;
                chat.JoinRequest = message.Id;
                chat.JoinRequestExpiry = DateTimeOffset.UtcNow.AddSeconds(60);
                WatchGameInvites();
                if (Profile!.Join == FriendJoin.Open) DirectJoin?.Invoke(pin,message.Id);
                else IncomingJoin?.Invoke(pin);
                break;
            case "join-result" when message.Id != Guid.Empty && message.Id == chat.Joining && chat.Joinable:
                chat.Joining = Guid.Empty;
                if (chat.JoinExpiry <= DateTimeOffset.UtcNow) break;
                if (message.Text.Length == 0) JoinDeclined?.Invoke(pin);
                else if (ushort.TryParse(message.Text,NumberStyles.None,CultureInfo.InvariantCulture,out var port) &&
                         GameEndpoint(pin,port) != null)
                    JoinReady?.Invoke(pin,chat.Game,port);
                break;
            case "roster" when message.Id == ActiveNetwork?.Id && pin == ActiveNetwork.Owner:
                ReceiveRoster(message.Members,message.Text);
                break;
            case "chat" when message.Id != Guid.Empty && ValidText(message.Text):
                SendFrame(pin,new("ack",message.Id,""));
                if (chat.Lines.Any(line => line.Id == message.Id)) return;
                chat.Add(new(message.Id,message.Text,DateTime.Now,Receipt.Incoming));
                Remember(pin,chat);
                chat.Unread = Math.Min(Conversation.HistoryLimit,chat.Unread+1);
                Notice?.Invoke(pin,true);
                break;
            case "ack" when message.Text == "":
                var i = chat.Lines.FindIndex(x => x.Id == message.Id && x.Receipt == Receipt.Pending);
                if (i < 0) return;
                chat.Lines[i] = chat.Lines[i] with { Receipt = Receipt.Delivered };
                Remember(pin,chat);
                break;
            default: return;
        }
        Changed?.Invoke();
    }

    private void UpdateRemoteIdentity(string pin,Func<FriendCode,FriendCode> change)
    {
        var profile = Profile!;
        var entry = profile.Contacts.FirstOrDefault(x => x.Code.Pin == pin);
        if (entry == null) return;
        var code = change(entry.Code);
        if (code == entry.Code) return;
        try
        {
            Save(profile with { Contacts = profile.Contacts.Select(c => c == entry ? c with { Code = code } : c).ToArray() });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { }
    }

    // Earlier clients sent the preset immediately before every skin reference.
    // Let that pair settle without erasing a good cached portrait in between.
    async Task ApplyPresetAsync(string pin,Conversation chat,Guid connection,int face)
    {
        await Task.Delay(300);
        if (disposed || !chat.PresetPending || chat.ConnectionId != connection || chat.RemoteSkin.Length != 0 ||
            chat.FaceOverride != face || chats.GetValueOrDefault(pin) != chat || chat.FacePixels.Length == 0) return;
        chat.PresetPending = false;
        chat.FacePixels = "";
        FaceChanged?.Invoke();
        Changed?.Invoke();
    }

    async Task UpdateRemoteSkinAsync(string pin,Conversation chat,string selection,string name,string revision)
    {
        var pixels = await portraits.GetAsync(name,revision);
        if (disposed || !ProfileFace.Valid(pixels) || !chat.Online || chat.RemoteSkin != selection ||
            !chats.TryGetValue(pin,out var current) || current != chat || chat.FacePixels == pixels) return;
        chat.FacePixels = pixels;
        Remember(pin,chat);
        FaceChanged?.Invoke();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        disposed = true;
        worldTimer?.Dispose();
        portraits.Dispose();
        Stop();
        FinishHistoryWrites();
        chats.Clear();
        storage?.Dispose();
        storage = null;
    }
}
