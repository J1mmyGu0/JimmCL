using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Social;

internal static class SocialServiceChecks
{
    public static void Run(Action<bool,string> require)
    {
        string pin = new('A',64);
        var code = new FriendCode(pin,"玩家_A-1",8,"26.1.2.3");
        require(code.Encode() == $"JCF5|{pin}|玩家_A-1|8|26.1.2.3" && FriendCode.Parse(code.Encode()) == code,
            "network member identity carries a Radmin address");
        foreach (var invalid in new[] { "", code.Encode() + "|extra", "wrong|" + code.Encode(),
            $"JCL1|127.0.0.1:49152|{pin}|玩家_A-1|8", $"JCR1|[::1]:49152|{pin}|玩家_A-1|8",
            (code with { Name = "a\u202eb" }).Encode(), (code with { Face = 9 }).Encode(),
            (code with { LanAddress = "" }).Encode(), (code with { LanAddress = "26.1.2.3:123" }).Encode(),
            (code with { LanAddress = "127.0.0.1" }).Encode(), (code with { LanAddress = "192.168.4.55" }).Encode(),
            (code with { LanAddress = "1.1.1.1" }).Encode(), (code with { LanAddress = "26.1.02.3" }).Encode(),
            (code with { Pin = pin[1..] }).Encode(), (code with { Pin = new string('Z',64) }).Encode() })
            require(FriendCode.Parse(invalid) == null, "invalid friend code accepted");
        var profile = new SocialProfile("Friend",0,false,[new Contact(code)]);
        require(!profile.Valid(pin) && !(profile with { Contacts = [new Contact(code),new Contact(code)] }).Valid(new string('B',64)),
            "self or duplicate contact accepted");

        // Keep identity and preferences from an older vault, but drop all former network routes.
        string legacy = JsonSerializer.Serialize(new
        {
            profile.Name, profile.Face, Port = 49152, Enabled = false, ShareGame = true, FollowProfile = true,
            Contacts = new[] { new { Code = new { code.Pin, code.Name, code.Face, Address = "127.0.0.1:49152",
                NodeId = 5, Port = 25001, PublicAddress = "1.1.1.1" }, Pinned = true } }
        });
        var restored = JsonSerializer.Deserialize<SocialProfile>(legacy)!;
        var savedCode = restored.Contacts.Single().Code;
        require(restored.Valid(new string('B',64)) && restored.ShareGame && restored.FollowProfile &&
            restored.Contacts.Single().Pinned && savedCode == (code with { LanAddress = "" }) && !restored.RadminEnabled,
            "a legacy contact keeps its identity without enabling a virtual network");
        string upgraded = JsonSerializer.Serialize(restored);
        require(!upgraded.Contains("\"Address\":",StringComparison.Ordinal) && !upgraded.Contains("49152") && !upgraded.Contains("127.0.0.1") &&
            !upgraded.Contains("PublicAddress") && !upgraded.Contains("25001"),
            "rewritten profile omits legacy direct connection details");
        var network = new NetworkInfo(Guid.NewGuid(),"树屋小队",pin);
        bool needsRoute = false;
        try { FriendInvitation.Create(savedCode,network,DateTimeOffset.UtcNow); }
        catch (ArgumentException) { needsRoute = true; }
        require(needsRoute,"a contact without a route cannot be issued as a new invitation");

        var member = new string('B',64);
        var joined = profile with { Network = network };
        require(joined.Valid(member) && !(restored with { Network = network }).Valid(member),
            "members of a Radmin network must have virtual addresses");
        require(!(joined with { Contacts = [] }).Valid(member) && !(joined with { Others = [new(network,[new(code)])] }).Valid(member),
            "each network has a known owner and a unique id");
        require(!(joined with { AwaitingInvite = true }).Valid(member) && !(profile with { AwaitingInvite = true }).Valid(member),
            "a guest waiting for an invite cannot already have a group or a roster");

        var savedGroups = Enumerable.Range(1,SocialProfile.MaxGroups-1)
            .Select(i => new SavedNetwork(new(Guid.NewGuid(),"Group " + i,member),[])).ToArray();
        require((joined with { Others = savedGroups }).Valid(member) &&
            !(joined with { Others = [..savedGroups,new(new(Guid.NewGuid(),"One too many",member),[])] }).Valid(member),
            "the 25 group limit includes the current group and all saved groups");
        require(NetworkInfo.ValidName("树屋 Team-01") && NetworkInfo.ValidName(new string('树',24)) &&
            new[] { "", " ", " 两个", "分隔|符", "a\nb", "a\u202eb", new string('树',25) }.All(s => !NetworkInfo.ValidName(s)),
            "group names allow internal spaces but reject blank, ambiguous, delimited and overlong input");

        // Windows stores the DPAPI vault in the isolated folder. Do not touch
        // the desktop user's system Keychain or Secret Service in CI.
        if (!OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("jimmcl-social-");
        MainWindow? owner = null;
        try
        {
            owner = new MainWindow(root.CreateSubdirectory("ui").FullName);
            using (var local = new TestFriendNetwork(loopback:true))
            using (var host = new DesktopContext(owner,root.CreateSubdirectory("host").FullName))
                CheckWorldMonitor(host,require);
            using (var networkOnly = new TestFriendNetwork())
            using (var observer = new DesktopContext(owner,root.CreateSubdirectory("presence").FullName))
            {
                CheckMemberPresence(observer,networkOnly,require);
                CheckDamagedArchive(observer,networkOnly,require);
            }
            using var links = new TestFriendNetwork();
            using var first = new DesktopContext(owner,root.CreateSubdirectory("alice").FullName);
            using var second = new DesktopContext(owner,root.CreateSubdirectory("bob").FullName);
            using var third = new DesktopContext(owner,root.CreateSubdirectory("carol").FullName);
            Exercise(first,second,third,links,require);
        }
        finally
        {
            owner?.Close();
            Dispatcher.UIThread.RunJobs();
            root.Delete(true);
        }
    }

    // Drive the real async poller against an ephemeral, loopback-only socket.
    // The in-memory adapter has no peers and never sends anything to the LAN.
    static void CheckWorldMonitor(DesktopContext context,Action<bool,string> require)
    {
        void Wait(Func<bool> ready,string message)
        {
            // Run the timer queue as well as posted jobs, just like the desktop.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var tick = DispatcherTimer.Run(() =>
            {
                if (!ready()) return true;
                timeout.Cancel();
                return false;
            },TimeSpan.FromMilliseconds(20));
            Dispatcher.UIThread.MainLoop(timeout.Token);
            require(ready(),message);
        }
        using var service = new SocialService(context);
        var setup = service.OpenAsync("Host",1,true,false,join:FriendJoin.Ask,groupName:"Test");
        Wait(() => setup.IsCompleted,"prepare the local host");
        setup.GetAwaiter().GetResult();
        using var process = Process.GetCurrentProcess();
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var world = new LanWorld(process);
        service.SetGame("Fabric 26.3",world);
        require(service.LocalAddress?.Equals(IPAddress.Loopback) == true && service.Game == "Fabric 26.3" &&
            service.Profile?.Join == FriendJoin.Ask && !service.CanHost,"a local port alone never enables sharing");
        world.Observe($"[12:00:00] [Render thread/INFO]: Started serving on {port}");
        Wait(() => service.CanHost,"the poller discovers a newly shared LAN world");
        var session = service.HostedWorld;
        var next = new LanWorld(process);
        service.SetGame("Fabric 26.3",next);
        require(!service.CanHost,"an identical game version cannot inherit the other world's session");
        next.Observe($"Local game hosted on port [{port}]");
        Wait(() => service.CanHost && session != service.HostedWorld,"monitor follows the new launch");
        listener.Stop();
        Wait(() => service.HostedWorld == Guid.Empty && !service.CanHost,"silently closing a port withdraws availability");
        require(service.Game == "Fabric 26.3","revoking the offer preserves playing status");
    }

    static void WaitFor(Action<bool,string> require,Func<bool> ready,string reason)
    {
        var watch = Stopwatch.StartNew();
        while (!ready() && watch.Elapsed < TimeSpan.FromSeconds(20))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        require(ready(),reason);
    }

    // Restore a known contact with no second launcher. Drive the link events
    // individually so a real peer cannot automatically send its initial status.
    static void CheckMemberPresence(DesktopContext context,TestFriendNetwork network,Action<bool,string> require)
    {
        var peer = new FriendCode(new string('A',64),"Oak",1,"26.1.2.2");
        using (var store = SocialStorage.OpenAsync(context).GetAwaiter().GetResult())
            store.Save(new SocialProfile("Observer",0,false,[new Contact(peer)])
                { Network = new(Guid.NewGuid(),"Presence",peer.Pin) });
        using var service = new SocialService(context);
        int notices = 0, games = 0;
        service.Notice += (pin,message) => { if (pin == peer.Pin && !message) notices++; };
        service.GameNotice += (_,_) => games++;
        var setup = service.OpenAsync("",0,false,true);
        WaitFor(require,() => setup.IsCompleted,"restore the isolated observer");
        setup.GetAwaiter().GetResult();
        var link = network.Device(service.Pin);
        var chat = service.Chats[peer.Pin];
        void Presence(string label) => link.Frame(peer.Pin,"presence",label);
        void Offline(int expected,string reason)
        {
            Dispatcher.UIThread.RunJobs();
            require(service.Online && !chat.Online && !chat.Joinable &&
                chat.Game == "" && notices == expected,reason);
        }
        Offline(0,"the virtual adapter alone does not sign in a saved contact");
        Presence("Fabric 26.3");
        Offline(0,"a presence frame without a peer connection is ignored");
        link.Peer(peer.Pin,true);
        Offline(0,"the transport handshake alone does not signal launcher presence");
        link.Frame(peer.Pin,"chat","hello",Guid.NewGuid());
        link.Frame(peer.Pin,"join-policy","1",Guid.NewGuid());
        Presence("Private profile name");
        link.Frame(peer.Pin,"presence","Fabric 26.3",Guid.NewGuid());
        link.Frame(peer.Pin,"presence","",members:[]);
        Offline(0,"ordinary frames and invalid presence cannot make a contact online");
        require(chat.Lines.Count == 0,"chat is not delivered before launcher presence");

        // Do not pump the dispatcher between the old status and the adapter
        // rebind. Neither a transient online toast nor a game notice may escape.
        Presence("Fabric 26.3");
        link.Rebind();
        Offline(0,"a queued status from the old adapter cannot signal a sign-in");
        require(games == 0,"an obsolete connection cannot announce a game");
        link.Peer(peer.Pin,true);
        Presence("");
        Dispatcher.UIThread.RunJobs();
        var first = chat.ConnectionId;
        require(service.SameConnection(peer.Pin,first) && chat.Game == "" && notices == 1,
            "empty game status confirms a launcher even when game sharing is off");
        int changes = 0;
        void Changed() => changes++;
        service.Changed += Changed;
        link.Frame(peer.Pin,"group","legacy broadcast",Guid.NewGuid());
        Dispatcher.UIThread.RunJobs();
        service.Changed -= Changed;
        require(changes == 0 && chat.Lines.Count == 0 && chat.Unread == 0,
            "a legacy group frame from an online member is ignored");
        // Legacy peers send a fallback just before their skin reference. A
        // failed lookup must not replace a previously resolved portrait.
        link.Frame(peer.Pin,"skin","1OakPlayer:aaaaaaaaaaaaaaaa");
        WaitFor(require,() => ProfileFace.Valid(chat.FacePixels),"a known skin resolves through the local fixture");
        var pixels = chat.FacePixels;
        link.Frame(peer.Pin,"avatar","1");
        link.Frame(peer.Pin,"skin","1MissingSkin:bbbbbbbbbbbbbbbb");
        WaitFor(require,() => network.Lookups.Contains("MissingSkin"),"a changed skin triggers a fresh lookup");
        Dispatcher.UIThread.RunJobs();
        require(chat.FacePixels == pixels,
            "a failed lookup keeps the last known pixels after a legacy fallback frame");
        chat.LastNotice = default; // A notification cooldown must not mask duplicate sign-ins.
        Presence("");
        Presence("Fabric 26.3");
        link.Frame(peer.Pin,"join-policy","1",Guid.NewGuid());
        Dispatcher.UIThread.RunJobs();
        require(service.SameConnection(peer.Pin,first) && chat.Joinable && notices == 1 && games == 1,
            "repeat presence and game updates preserve the confirmed connection");

        link.Rebind();
        Offline(1,"a rapid rebind without a peer disconnect clears confirmed presence and its game");
        require(!service.SameConnection(peer.Pin,first),"a rebound adapter cannot retain the old authorization");
        Presence("Fabric 26.3");
        Offline(1,"a delayed status cannot resurrect an old adapter connection");
        link.Peer(peer.Pin,true);
        Presence("Fabric 26.3");
        link.Peer(peer.Pin,false);
        Presence("Minecraft 1.21.4");
        link.Peer(peer.Pin,true);
        Offline(1,"reconnecting the same member cannot adopt a queued or delayed status from its old connection");
        Presence("Minecraft 1.21.4");
        Dispatcher.UIThread.RunJobs();
        require(chat.Online && chat.ConnectionId != first &&
            chat.Game == "Minecraft 1.21.4" && notices == 2 && games == 2,
            "fresh launcher presence signs in once on the new connection");
        link.Peer(peer.Pin,false);
        Presence("");
        Offline(2,"a late empty status cannot restore a disconnected launcher");
    }

    // The single-contact fixture has one encrypted portrait archive and an independent profile.
    static void CheckDamagedArchive(DesktopContext context,TestFriendNetwork network,Action<bool,string> require)
    {
        var path = Directory.GetFiles(context.Data,"social-archive-v1-*.bin").Single();
        var damaged = File.ReadAllBytes(path);
        damaged[^1] ^= 1;
        File.WriteAllBytes(path,damaged);
        using (var service = new SocialService(context))
        {
            var setup = service.OpenAsync("",0,false,true);
            WaitFor(require,() => setup.IsCompleted,"open the profile with a damaged conversation");
            setup.GetAwaiter().GetResult();
            var (pin,chat) = service.Chats.Single();
            require(service.Online && chat is { HistoryUnavailable:true, FacePixels:"", Lines.Count:0 },
                "unreadable history cannot supply pixels or block access to the profile");
            var link = network.Device(service.Pin);
            link.Peer(pin,true);
            link.Frame(pin,"presence","");
            link.Frame(pin,"chat","new message",Guid.NewGuid());
            Dispatcher.UIThread.RunJobs();
            require(chat.Lines.Single().Text == "new message","live chat still works with an unreadable archive");
        }
        require(File.ReadAllBytes(path).SequenceEqual(damaged),"do not overwrite an unreadable conversation");
    }

    static void Exercise(DesktopContext first,DesktopContext second,DesktopContext third,TestFriendNetwork links,
        Action<bool,string> require)
    {
        void Until(Func<bool> ready,string reason) => WaitFor(require,ready,reason);
        void Finish(Task task)
        {
            Until(() => task.IsCompleted,"social profile operation timed out");
            task.GetAwaiter().GetResult();
        }
        bool Enroll(SocialService guest,FriendInvitation offer)
        {
            var join = guest.EnrollAsync(offer,CancellationToken.None);
            Finish(join);
            return join.GetAwaiter().GetResult();
        }
        static FriendCode Code(SocialService peer) => FriendCode.Parse(peer.MyCode().Encode())!;
        static byte[] Saved(DesktopContext ctx) => File.ReadAllBytes(Path.Combine(ctx.Data,"social-v1.bin"));
        static bool ContainsPlaintext(DesktopContext ctx,params string[] markers) =>
            Directory.EnumerateFiles(ctx.Data,"*",SearchOption.AllDirectories)
                .Where(path => Path.GetFileName(path) != "social-v1.lock")
                .Select(File.ReadAllBytes)
                .Any(data => markers.Any(marker => data.AsSpan().IndexOf(Encoding.UTF8.GetBytes(marker)) >= 0 ||
                    data.AsSpan().IndexOf(Encoding.Unicode.GetBytes(marker)) >= 0));

        // Seed only the temporary profile's existing skin cache. No account or HTTP request.
        string key = new('a',64);
        first.Settings.Microsoft = true;
        first.Settings.ProfileIssuer = Accounts.Client;
        first.Settings.ProfileName = "AlexFixture";
        first.Settings.PreferMicrosoft = true;
        first.Settings.ProfileSkin = "https://textures.minecraft.net/texture/" + key;
        var avatars = Directory.CreateDirectory(Path.Combine(first.Data,"avatars"));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"Images","Skins","Alex.png"),Path.Combine(avatars.FullName,key+".png"));
        FriendCode a,b;
        string portrait;
        NetworkInfo original,personal,camp;
        const string chat = "private-chat-6ebaa1 你好", campText = "camp-chat-d287c1";
        ChatLine[] aliceHistory,bobHistory;
        Guid pending;
        using (var bob = new SocialService(second))
        using (var alice = new SocialService(first))
        {
            Finish(alice.OpenAsync("LocalAlice",2,true,false,groupName:"树屋小队"));
            Finish(bob.OpenAsync("LocalBob",1,false,false,groupName:"落日工坊"));
            bob.SetGame("Minecraft 1.21.4");
            Until(() => alice.Online && bob.Online,"both test links started");
            a = Code(alice);
            b = Code(bob);
            original = alice.ActiveNetwork!;
            personal = bob.ActiveNetwork!;
            require(a.Pin != b.Pin && a.LanAddress != b.LanAddress && SocialStorage.Exists(first.Data),"independent device identities");
            require(original.Name == "树屋小队" && original.Owner == a.Pin &&
                personal.Name == "落日工坊" && personal.Owner == b.Pin && personal.Id != original.Id &&
                alice.Profile is { AwaitingInvite:false, Others.Length:0 } && bob.Profile is { AwaitingInvite:false, Others.Length:0 } &&
                !bob.Send(a.Pin,"before joining"),"each creator starts in their own named group");
            using var duplicate = new SocialService(first);
            bool locked = false;
            try { Finish(duplicate.OpenAsync("",0,false,true)); }
            catch (IOException) { locked = true; }
            require(locked && !duplicate.Online,"an active profile must have a single owner");

            var notices = new List<(string Pin, bool Message)>();
            bob.Notice += (pin,message) => notices.Add((pin,message));
            alice.SetGame("Fabric 26.3");
            var stale = alice.Invitation()!;
            var offer = FriendInvitation.Open(alice.Invitation(renew:true)!.Code,DateTimeOffset.UtcNow)!;
            var packet = System.Buffers.Text.Base64Url.DecodeFromChars(offer.Code.AsSpan(6));
            // Keep the original random bytes while replacing the advertised network ID.
            System.Text.Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N")).CopyTo(packet,40);
            var edited = FriendInvitation.Open("JNET1-"+System.Buffers.Text.Base64Url.EncodeToString(packet),DateTimeOffset.UtcNow)!;
            require(edited.Network.Id != original.Id && !Enroll(bob,edited) && alice.Chats.Count == 0,
                "an invitation with a different group ID is not accepted");
            packet = System.Buffers.Text.Base64Url.DecodeFromChars(offer.Code.AsSpan(6));
            int label = packet.AsSpan().IndexOf("树屋小队"u8);
            require(label >= 0,"the invitation carries the selected group name");
            "树屋大队"u8.CopyTo(packet.AsSpan(label));
            var relabeled = FriendInvitation.Open("JNET1-"+System.Buffers.Text.Base64Url.EncodeToString(packet),DateTimeOffset.UtcNow)!;
            require(relabeled.Network == (original with { Name = "树屋大队" }) && !Enroll(bob,relabeled) &&
                bob.ActiveNetwork == personal && alice.Chats.Count == 0,"editing the group name cannot reuse an invitation");
            require(!Enroll(bob,stale) && !Enroll(bob,offer with { Contact = a with { LanAddress = "26.1.2.99" } }) &&
                bob.ActiveNetwork?.Owner == b.Pin && alice.Chats.Count == 0,"stale or misrouted invites do not change either network");
            require(Enroll(bob,offer) && bob.ActiveNetwork == original && bob.Invitation() == null,
                "a current owner invite admits a member without a reciprocal request");
            Until(() => alice.Chats.ContainsKey(b.Pin) && bob.Chats.ContainsKey(a.Pin),"joined peers see each other");
            alice.SetPinned(b.Pin,true);
            var toBob = alice.Chats[b.Pin];
            var toAlice = bob.Chats[a.Pin];
            Until(() => toBob.Online && toAlice.Online && toAlice.Game == "Fabric 26.3","exchange presence on pairing");
            require(notices.SequenceEqual([(a.Pin,false)]),"one online notice");
            alice.SetGame("Private world 26.3");
            require(alice.Game == "Fabric 26.3","custom game label suppressed");
            alice.UpdateProfile(a.Name,a.Face,false);
            Until(() => toAlice.Game == "","stop sharing game immediately");
            alice.UpdateProfile(a.Name,a.Face,true);
            Until(() => toAlice.Game == "Fabric 26.3","resume sharing active game");
            require(!bob.RequestJoin(a.Pin) && !alice.InviteToGame(b.Pin) && !bob.InviteToGame(a.Pin),
                "closed and unshared games cannot be joined or advertised by invitation");
            alice.UpdateProfile(a.Name,a.Face,true,join:FriendJoin.Ask);
            require(!alice.CanHost && !bob.RequestJoin(a.Pin) && !alice.InviteToGame(b.Pin),
                "playing without a shared world does not permit joining or inviting");
            alice.SimulateWorld(51735);
            Until(() => toAlice.Joinable && toAlice.RemoteJoin == FriendJoin.Ask,"ask policy sent with a world");
            var invitations = new List<string>();
            bob.GameInvitation += invitations.Add;
            require(alice.InviteToGame(b.Pin) && !alice.InviteToGame(b.Pin) && !alice.InviteToGame(a.Pin),
                "one invitation to the selected online peer, with no duplicate or self invitation");
            Until(() => toAlice.Invited,"member receives a game invitation");
            var gameInvite = toAlice.GameInvite;
            require(invitations.SequenceEqual([a.Pin]) && gameInvite != Guid.Empty && toAlice.Joining == Guid.Empty &&
                toBob.JoinRequest == Guid.Empty && toAlice.Lines.Count == 0 &&
                !bob.RespondToGameInvite(a.Pin,Guid.NewGuid(),true) && toAlice.Invited,
                "an invitation only prompts the recipient, without joining or adding chat text");
            require(bob.RespondToGameInvite(a.Pin,gameInvite,true) && !toAlice.Invited &&
                !bob.RespondToGameInvite(a.Pin,gameInvite,true),"acceptance sends exactly one normal join request");
            Until(() => toBob.JoinRequest != Guid.Empty,"the owner still has to approve the join");
            var request = toBob.JoinRequest;
            require(alice.TakeJoinRequest(b.Pin,request),"owner can consume the request");
            int offers = 0;
            bob.JoinReady += (pin,game,port) =>
            {
                if (pin == a.Pin && game == "Fabric 26.3" && port == 51735) offers++;
            };
            require(bob.GameEndpoint(a.Pin,51735)?.Equals(new IPEndPoint(alice.LocalAddress!,51735)) == true &&
                bob.GameEndpoint(a.Pin,RadminNetwork.Port) == null && bob.GameEndpoint(a.Pin,0) == null,
                "a game endpoint uses the authenticated member address and a distinct game port");
            alice.JoinReply(b.Pin,Guid.NewGuid(),51735);
            alice.JoinReply(b.Pin,request,51735);
            alice.JoinReply(b.Pin,request,51735);
            Until(() => offers == 1,"valid response accepted only once");

            Guid NextInvite()
            {
                // Advance only the in-memory deadlines instead of sleeping through a full minute.
                toBob.InvitedUntil = toAlice.InviteExpires = DateTimeOffset.UtcNow.AddSeconds(-1);
                var previous = toAlice.GameInvite;
                require(alice.InviteToGame(b.Pin),"a new invitation can be sent after expiry");
                Until(() => toAlice.Invited && toAlice.GameInvite != previous,"fresh game invitation received");
                return toAlice.GameInvite;
            }
            var ignored = NextInvite();
            require(bob.RespondToGameInvite(a.Pin,ignored,false) && !bob.RespondToGameInvite(a.Pin,ignored,true) &&
                !toAlice.Invited && toAlice.Joining == Guid.Empty,"ignoring does not join or leave a usable invitation");
            var expired = NextInvite();
            toAlice.InviteExpires = DateTimeOffset.UtcNow.AddSeconds(-1);
            require(!bob.RespondToGameInvite(a.Pin,expired,true) && !toAlice.Invited && toAlice.Joining == Guid.Empty,
                "an expired invitation is rejected even before the UI timer runs");
            var withdrawn = NextInvite();
            alice.UpdateProfile(a.Name,a.Face,true,join:FriendJoin.Closed);
            Until(() => toAlice.RemoteJoin == FriendJoin.Closed,"closing the game policy revokes the invitation");
            require(!bob.RespondToGameInvite(a.Pin,withdrawn,true) && !toAlice.Invited &&
                toBob.JoinRequest == Guid.Empty && offers == 1,"no join after the host revokes permission");
            // These independent scenarios run back-to-back in under a second.
            // Advance the fixture's rate-limit window instead of sleeping.
            toAlice.Window -= 1000;
            alice.UpdateProfile(a.Name,a.Face,true,join:FriendJoin.Ask);
            alice.SimulateWorld(51735);
            Until(() => toAlice.Joinable,"reopen world");
            var oldWorld = toAlice.RemoteWorld;
            require(bob.RequestJoin(a.Pin) && !bob.RequestJoin(a.Pin),"one outstanding request");
            Until(() => toBob.JoinRequest != Guid.Empty,"pending approval");
            var staleRequest = toBob.JoinRequest;
            alice.SimulateWorld(0);
            Until(() => !toAlice.Joinable && toAlice.Joining == Guid.Empty,"stop sharing while playing");
            require(toAlice.Game == "Fabric 26.3" && !alice.TakeJoinRequest(b.Pin,staleRequest) &&
                bob.GameEndpoint(a.Pin,51735) == null,"a closed world revokes pending approvals and its endpoint");
            alice.SimulateWorld(51735);
            Until(() => toAlice.Joinable && toAlice.RemoteWorld != oldWorld,"new session on same port");
            var declined = 0;
            bob.JoinDeclined += _ => declined++;
            require(bob.RequestJoin(a.Pin),"request again");
            Until(() => toBob.JoinRequest != Guid.Empty,"new request pending");
            var denied = toBob.JoinRequest;
            require(alice.TakeJoinRequest(b.Pin,denied),"deny current request");
            alice.JoinReply(b.Pin,denied,0);
            Until(() => declined == 1 && toAlice.Joining == Guid.Empty,"declined request released");
            alice.UpdateProfile(a.Name,a.Face,true,join:FriendJoin.Open);
            alice.SimulateWorld(51735);
            alice.DirectJoin += (pin,id) => { if (alice.TakeJoinRequest(pin,id)) alice.JoinReply(pin,id,51735); };
            Until(() => toAlice.RemoteJoin == FriendJoin.Open,"direct joining enabled");
            require(bob.RequestJoin(a.Pin),"direct join");
            Until(() => offers == 2 && toBob.JoinRequest == Guid.Empty,"direct access without a manual approval");
            alice.SetGame("");
            Until(() => toAlice.Game == "","stop game without disconnecting");
            require(bob.GameEndpoint(a.Pin,51735) == null,"the stopped game cannot be joined");

            toAlice.Window -= 1000;
            require(!alice.Profile!.FollowProfile && alice.FacePixels == "" && toAlice.FacePixels == "",
                "cached Microsoft portrait stays private by default");
            alice.UpdateProfile(a.Name,6,true,true);
            Until(() => alice.Profile!.FollowProfile && alice.FacePixels.Length == 256 && toAlice.FacePixels == alice.FacePixels,
                "opted-in portrait reaches paired peer");
            portrait = alice.FacePixels;
            require(toAlice.RemoteSkin == "6AlexFixture:aaaaaaaaaaaaaaaa" && toBob.RemoteSkin == "",
                "only the opted-in public Java name and short revision are sent");
            first.Accounts.UseOffline("OfflineFixture");
            alice.RefreshFace();
            Until(() => alice.FacePixels == "","offline account clears portrait");
            Until(() => toAlice.FacePixels == "","offline account clears the remote portrait");
            Until(() => toAlice.FaceOverride == 6,"offline account restores chosen face");
            first.Accounts.SelectMode(true);
            alice.RefreshFace();
            Until(() => alice.FacePixels == portrait && toAlice.FacePixels == portrait,"return to Microsoft profile restores portrait");
            alice.UpdateProfile(a.Name,a.Face,true,false);
            Until(() => !alice.Profile!.FollowProfile && alice.FacePixels == "" && toAlice.FacePixels == "" && toAlice.FaceOverride == a.Face,
                "disabling portrait sharing updates remote face");

            var profileA = Saved(first);
            var profileB = Saved(second);
            toBob.Draft = chat;
            require(!alice.Send(b.Pin,"   ") && !alice.Send(b.Pin,"x\u202ey") &&
                !alice.Send(b.Pin,new string('x',2001)) && toBob.Draft == chat,"reject invalid messages without losing draft");
            require(alice.Send(b.Pin,chat.Replace(" ","\r\n")) && toBob.Draft == "" && toBob.Lines.Single().Receipt == Receipt.Pending,
                "pending outgoing chat");
            Until(() => toBob.Lines.Single().Receipt == Receipt.Delivered,"message receipt");
            require(toAlice.Lines.Single() is { Text: chat, Receipt: Receipt.Incoming } received &&
                received.Id == toBob.Lines.Single().Id && toAlice.Unread == 1 && toBob.Unread == 0 &&
                notices.SequenceEqual([(a.Pin,false),(a.Pin,true)]),"one incoming message with matching receipt and unread count");
            require(bob.Send(a.Pin,"reply"),"send reply");
            Until(() => toAlice.Lines.Last().Receipt == Receipt.Delivered && toBob.Unread == 1,"reverse delivery");
            require(toBob.Game == "" && bob.Game == "","presence hidden by sender preference");
            aliceHistory = toBob.Lines.ToArray();
            bobHistory = toAlice.Lines.ToArray();
            require(Saved(first).SequenceEqual(profileA) && Saved(second).SequenceEqual(profileB) &&
                profileA.AsSpan().IndexOf(Encoding.UTF8.GetBytes(b.Pin)) < 0 && profileA.AsSpan().IndexOf("LocalAlice"u8) < 0,
                "private messages do not rewrite the encrypted identity and contact profile");

            using (var carol = new SocialService(third))
            {
                Finish(carol.OpenAsync("LocalCarol",3,true,false));
                var c = Code(carol);
                require(carol.Profile is { AwaitingInvite:true, Network:null, Others.Length:0, Contacts.Length:0 } &&
                    carol.Invitation() == null,
                    "a new guest waits for an invite without creating a group");
                require(Enroll(carol,offer) && carol.ActiveNetwork == original &&
                    carol.Profile is { AwaitingInvite:false, Others.Length:0 },
                    "the same invite admits a second member without saving a personal group");
                Until(() => bob.Chats.TryGetValue(c.Pin,out var bc) && bc.Online &&
                    carol.Chats.TryGetValue(b.Pin,out var cb) && cb.Online &&
                    alice.Chats.TryGetValue(c.Pin,out var ac) && ac.Online && carol.Chats[a.Pin].Online,
                    "the owner distributes the roster and members connect directly");
                require(alice.Chats.Count == 2 && bob.Chats.Count == 2 && carol.Chats.Count == 2 &&
                    carol.Chats.Values.All(thread => thread.Lines.Count == 0),
                    "joining a room exposes neither private chats nor a self contact");
                carol.UpdateProfile("CarolNew",4,true);
                Until(() => bob.Chats[c.Pin] is { Name:"CarolNew", FaceOverride:4 } &&
                    alice.Chats[c.Pin] is { Name:"CarolNew", FaceOverride:4 },"renames and avatars reach every member");

                bool renameRejected = false;
                try { bob.RenameNetwork("成员改名"); }
                catch (InvalidDataException) { renameRejected = true; }
                require(renameRejected && bob.ActiveNetwork == original && alice.Invitation() == offer,
                    "a member cannot rename the group or invalidate the owner's invite");
                bool invalidName = false;
                try { alice.RenameNetwork("   "); }
                catch (InvalidDataException) { invalidName = true; }
                require(invalidName && alice.ActiveNetwork == original && alice.Invitation() == offer,
                    "an invalid group name leaves the current name and invite intact");
                toAlice.Draft = "saved draft";
                toBob.Draft = "private draft";
                var previousConnection = toBob.ConnectionId;
                var renamed = original with { Name = "树屋 联机社" };
                alice.RenameNetwork(renamed.Name);
                Until(() => alice.ActiveNetwork == renamed && bob.ActiveNetwork == renamed && carol.ActiveNetwork == renamed,
                    "the owner's new group name reaches both online members with unchanged identity");
                require(new[] { alice,bob,carol }.All(peer => peer.Profile!.Contacts.Length == 2 &&
                        peer.Chats.Count == 2 && peer.Chats.Values.All(thread => thread.Online)) &&
                    alice.Profile!.Contacts.Contains(new Contact(b,true)) && toBob.Lines.SequenceEqual(aliceHistory) &&
                    toAlice.Lines.SequenceEqual(bobHistory) && alice.Chats[b.Pin].Draft == "private draft" &&
                    bob.Chats[a.Pin].Draft == "saved draft",
                    "renaming preserves membership, pins, online conversations and drafts");
                require(alice.SameConnection(b.Pin,previousConnection),"renaming does not invalidate an active game join");
                var revised = alice.Invitation()!;
                require(revised.Network == renamed && revised.Code != offer.Code &&
                    FriendInvitation.Open(revised.Code,DateTimeOffset.UtcNow) == revised &&
                    !Enroll(carol,offer) && carol.ActiveNetwork == renamed,
                    "renaming rotates the invite and rejects its previous name");
                alice.RenameNetwork(original.Name);
                Until(() => bob.ActiveNetwork == original && carol.ActiveNetwork == original,
                    "a second rename reaches every connected member");
                require(!Enroll(carol,offer) && carol.Profile!.Others.Length == 0,
                    "restoring the original name does not revive an old invite or create a duplicate group");

                carol.UpdateProfile("CarolNew",4,true,join:FriendJoin.Open);
                carol.SetGame("Minecraft 1.21.4");
                carol.SimulateWorld(51735);
                var fromCarol = bob.Chats[c.Pin];
                Until(() => fromCarol.RemoteJoin == FriendJoin.Open,"direct join policy visible");
                require(carol.InviteToGame(b.Pin),"a member can invite another member");
                Until(() => fromCarol.Invited,"invitation reaches a guest directly");
                var oldGroupInvite = fromCarol.GameInvite;
                require(!alice.Chats[c.Pin].Invited && fromCarol.Joining == Guid.Empty && invitations.Last() == c.Pin,
                    "a game invite is private and open access still requires a click");
                bob.CreateNetwork("篝火营地");
                require(fromCarol.GameInvite == Guid.Empty && !bob.RespondToGameInvite(c.Pin,oldGroupInvite,true),
                    "switching groups invalidates the previous room's game invitations");
                camp = bob.ActiveNetwork!;
                Until(() => !toBob.Online && !carol.Chats[b.Pin].Online,"changing rooms closes old member links");
                require(camp.Name == "篝火营地" && camp.Owner == b.Pin && camp.Id != personal.Id && camp.Id != original.Id &&
                    Code(bob) == b && bob.Chats.Count == 0 && !bob.Send(a.Pin,"wrong room"),
                    "a new group starts without the previous group's contacts");
                bob.SwitchNetwork(personal.Id);
                require(bob.ActiveNetwork == personal && bob.Invitation()?.Network == personal &&
                    bob.Chats.Count == 0 && bob.Profile!.Others.Length == 2 &&
                    bob.Profile.Others.Any(n => n.Info == camp && n.Members.Length == 0) &&
                    bob.Profile.Others.Any(n => n.Info == original && n.Members.Length == 2),
                    "only the selected group is active and the two inactive groups retain their own memberships");
                bob.SwitchNetwork(camp.Id);
                require(bob.ActiveNetwork == camp && bob.Invitation()?.Network == camp &&
                    !toBob.Online && !carol.Chats[b.Pin].Online,"a third group does not reconnect the first");
                require(Enroll(alice,bob.Invitation()!),"the same pair joins a second network");
                Until(() => alice.Chats[b.Pin].Online && bob.Chats[a.Pin].Online,"connect the pair in the second network");
                require(alice.Chats[b.Pin] is { Lines.Count:0, Draft:"" } && bob.Chats[a.Pin] is { Lines.Count:0, Draft:"" },
                    "the same peers share neither private messages nor drafts across groups");
                require(bob.Send(a.Pin,campText),"send in the second network");
                Until(() => bob.Chats[a.Pin].Lines.Single().Receipt == Receipt.Delivered,"second network delivery");
                // Leave before the dispatcher can deliver the next frame or its receipt.
                require(bob.Send(a.Pin,"leaving-camp"),"send while still connected");
                pending = bob.Chats[a.Pin].Lines.Last().Id;
                alice.SwitchNetwork(original.Id);
                bob.SwitchNetwork(original.Id);
                Until(() => toBob.Online && bob.Chats[a.Pin].Online && bob.Chats[c.Pin].Online &&
                    carol.Chats[b.Pin].Online,"switching back reconnects known members");
                require(!alice.SameConnection(b.Pin,previousConnection),"a reconnect invalidates prior game approvals");
                require(!bob.RespondToGameInvite(c.Pin,oldGroupInvite,true) && !bob.Chats[c.Pin].Invited,
                    "reconnecting to a room cannot restore a previous game invitation");
                require(bob.ActiveNetwork == original && bob.Invitation() == null &&
                    bob.Chats[a.Pin].Draft == "saved draft" && bob.Chats[a.Pin].Lines.SequenceEqual(bobHistory) &&
                    alice.Chats[b.Pin].Draft == "private draft" && alice.Chats[b.Pin].Lines.SequenceEqual(aliceHistory),
                    "switching back restores only the original private messages and drafts");
            }
            alice.UpdateProfile(a.Name,a.Face,true,true);
            Until(() => bob.Chats[a.Pin].FacePixels == portrait,"refresh the portrait before going offline");
            alice.SetGame("Fabric 26.3");
            alice.SimulateWorld(51735);
            Until(() => bob.Chats[a.Pin].Joinable,"the member is sharing a live game before disconnecting");
            require(alice.InviteToGame(b.Pin),"send a final live game invitation");
            Until(() => bob.Chats[a.Pin].Invited,"receive the invitation before disconnecting");
            alice.Pause();
            Until(() => bob.Chats.Values.All(thread => !thread.Online),"peer sees pause");
            require(!alice.Online && !toBob.Online && !bob.Send(a.Pin,chat) && alice.Invitation() == null &&
                bob.Chats[a.Pin] is { Game:"", Joinable:false, Invited:false } && bob.Chats[a.Pin].FacePixels == portrait,
                "disconnect retains the portrait but clears the live game and invitation");
        }
        require(new[] { first,second }.All(ctx => !ContainsPlaintext(ctx,"private-chat-6ebaa1",campText,"leaving-camp")),
            "neither profile nor history files expose plaintext messages");
        // A fresh observer can report a real sign-in without the previous session's notification cooldown.
        using var observer = new SocialService(second);
        var signIns = new List<string>();
        int messages = 0, invites = 0;
        observer.Notice += (pin,message) => { if (message) messages++; else signIns.Add(pin); };
        observer.GameInvitation += _ => invites++;
        Finish(observer.OpenAsync("",0,false,true));
        require(observer.ActiveNetwork == original && observer.Profile is { AwaitingInvite:false, Others.Length:2 } reopened &&
            reopened.Others.Any(n => n.Info == personal && n.Members.Length == 0) &&
            reopened.Others.Any(n => n.Info == camp && n.Members.Length == 1 && n.Members[0].Code.Pin == a.Pin) &&
            observer.Chats.Count == 2 && observer.Invitation() == null,
            "restart restores all three named groups and reconnects only the last selected group");
        var offline = observer.Chats[a.Pin];
        require(offline.Lines.SequenceEqual(bobHistory) && offline.FacePixels == portrait && offline.Draft == "" &&
            observer.Chats.Values.All(thread => !thread.Online && !thread.Joinable && thread.Game == "" &&
                thread.GameInvite == Guid.Empty && thread.ConnectionId == Guid.Empty && thread.RemoteWorld == Guid.Empty) &&
            !observer.Send(a.Pin,chat) && !observer.RequestJoin(a.Pin) && signIns.Count == 0 && messages == 0 && invites == 0,
            "restart restores private history and the offline portrait without replaying notices, presence or invitations");
        observer.SwitchNetwork(camp.Id);
        require(observer.Chats[a.Pin].Lines is [{ Text:campText, Receipt:Receipt.Delivered },
                { Text:"leaving-camp", Receipt:Receipt.Unconfirmed } last] && last.Id == pending &&
            !observer.Chats[a.Pin].Online && observer.Chats[a.Pin].FacePixels == "",
            "reopening another network keeps its own history, unresolved receipt and portrait state");
        observer.SwitchNetwork(original.Id);
        require(observer.Chats[a.Pin].Lines.SequenceEqual(bobHistory) && observer.Chats[a.Pin].FacePixels == portrait &&
            signIns.Count == 0 && messages == 0 && invites == 0,"switching back offline silently restores the original cache");
        var settings = LocalState.Load(first.Data);
        settings.UpdateMode = 2;
        settings.UpdateRelease = settings.UpdateSnapshot = false;
        settings.Language = "zh-CN";
        settings.Animations = false;
        File.WriteAllText(Path.Combine(first.Data,"launcher-consent.v1"),"1");
            File.WriteAllText(Path.Combine(first.Data,"launcher-consent.v2"),"1");
        var window = new MainWindow(first.Data,settings);
        try
        {
            window.Show(); // Avalonia.Headless. No navigation to Friends or manual connection.
            var resumed = window.Friends;
            Until(() => resumed.Online && resumed.Chats[b.Pin].Online && observer.Chats[a.Pin].Online &&
                observer.Chats[a.Pin].FacePixels == portrait,"startup reconnects on home after a temporary pause");
            links.Device(b.Pin).Frame(a.Pin,"chat",chat,bobHistory[0].Id);
            Dispatcher.UIThread.RunJobs();
            require(signIns.SequenceEqual([a.Pin]) && messages == 0 && invites == 0,
                "a replayed message after reconnect does not raise another notification");
            require(Code(resumed) == a && resumed.Profile!.FollowProfile && resumed.Profile.Face == a.Face &&
                resumed.ActiveNetwork == original && observer.ActiveNetwork == original && resumed.Profile.Contacts.Length == 2 &&
                resumed.Profile.Contacts.Single(member => member.Code.Pin == b.Pin) == new Contact(b,true) &&
                resumed.Chats[b.Pin].Lines.SequenceEqual(aliceHistory) && resumed.Chats[b.Pin].Draft == "" &&
                observer.Chats[a.Pin].Lines.SequenceEqual(bobHistory),
                "startup restores identity, pin and both sides of the conversation with original timestamps and receipts");
        }
        finally { window.Close(); }
        Until(() => !observer.Chats[a.Pin].Online,"peer sees launcher exit");
        require(observer.Chats[a.Pin].FacePixels == portrait,"closing the launcher retains the last remote portrait");
        using (var restarted = new SocialService(first))
        {
            Finish(restarted.OpenAsync("",0,false,true));
            Until(() => restarted.Chats[b.Pin].Online && observer.Chats[a.Pin].Online,"automatic presence on restart");
            observer.SwitchNetwork(camp.Id);
            restarted.SwitchNetwork(camp.Id);
            Until(() => restarted.Chats[b.Pin].Online && observer.Chats[a.Pin].Online,"reconnect in the second group");
            require(restarted.Chats[b.Pin].Lines is [{ Text:campText, Receipt:Receipt.Incoming }] &&
                observer.Chats[a.Pin].Lines.Last().Receipt == Receipt.Unconfirmed,
                "a pending message recovered from disk is never automatically sent again");
            restarted.CreateNetwork("Archive");
            Until(() => !observer.Chats[a.Pin].Online,"switching the owner disconnects the old room");
            require(!restarted.Chats.ContainsKey(b.Pin) && !restarted.Send(b.Pin,"old room") &&
                restarted.Invitation()?.Network.Name == "Archive","new room has an independent invitation and member list");
        }
        using (var storage = SocialStorage.OpenAsync(first).GetAwaiter().GetResult())
            require(storage.Read() is { Network.Name:"Archive", Contacts.Length:0 } state &&
                state.Others.Single(room => room.Info == original).Members.Contains(new Contact(b,true)),
                "saved active room and previous room membership survive exit");
        byte[] damaged = Saved(first);
        damaged[^1] ^= 1;
        File.WriteAllBytes(Path.Combine(first.Data,"social-v1.bin"),damaged);
        using var invalid = new SocialService(first);
        bool rejected = false;
        try { Finish(invalid.OpenAsync("",0,false,true)); }
        catch (CryptographicException) { rejected = true; }
        require(rejected && !invalid.Online && Saved(first).SequenceEqual(damaged),"do not replace an unreadable profile");
    }
}

// Headless application tests run on the UI thread. Each test owns a separate
// directory of live identities. No listener, DNS request or external account
// is involved. SocialService queues the callbacks on its normal dispatcher.
internal sealed class TestFriendNetwork : IDisposable
{
    readonly Dictionary<string,Link> devices = new(StringComparer.Ordinal);
    readonly Dictionary<string,IPAddress> addresses = new(StringComparer.Ordinal);
    internal List<string> Lookups { get; } = [];

    public TestFriendNetwork(bool loopback = false)
    {
        if (SocialService.TestLinkFactory != null)
            throw new InvalidOperationException("A friend fixture is already active.");
        RadminPlatform.TestPlatform = new(System.Runtime.InteropServices.OSPlatform.Windows,
            System.Runtime.InteropServices.Architecture.X64);
        RadminNetwork.TestAdapter = () => IPAddress.Parse("26.1.2.1");
        SocialService.TestLinkFactory = (pin,networkId) =>
        {
            if (!addresses.TryGetValue(pin,out var address))
            {
                address = loopback ? IPAddress.Loopback : IPAddress.Parse($"26.1.2.{addresses.Count+1}");
                addresses.Add(pin,address);
            }
            return new Link(devices,pin,networkId,address);
        };
        FriendPortraits.TestLookup = (name,_) =>
        {
            Lookups.Add(name);
            string? skin = name switch { "AlexFixture" => "Alex.png", "OakPlayer" => "Kai.png", _ => null };
            return Task.FromResult(skin == null ? "" : ProfileFace.FromPng(File.ReadAllBytes(
                Path.Combine(AppContext.BaseDirectory,"Images","Skins",skin))));
        };
    }

    public void Dispose()
    {
        SocialService.TestLinkFactory = null;
        RadminPlatform.TestPlatform = null;
        RadminNetwork.TestAdapter = null;
        FriendPortraits.TestLookup = null;
        foreach (var link in devices.Values.ToArray()) link.Dispose();
    }

    internal Link Device(string pin) => devices[pin];

    internal sealed class Link(Dictionary<string,Link> devices,string identity,Guid networkId,IPAddress address) : IFriendLink
    {
        readonly HashSet<string> active = new(StringComparer.Ordinal);
        FriendCode[] contacts = [];
        public bool Online { get; private set; }
        public IPAddress? Address => Online ? address : null;
        Guid NetworkId { get; } = networkId;
        bool Reaches(string pin,Link peer) => contacts.Any(contact => contact.Pin == pin &&
            RadminNetwork.Endpoint(address,contact) is { } target && target.Address.Equals(peer.Address));
        private Func<string,string,FriendCode,Task<bool>>? admission;
        public void SetEnrollment(Func<string,string,FriendCode,Task<bool>> accept) => admission = accept;
        public Task<bool> EnrollAsync(FriendCode peer,string action,FriendCode own,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // Enrollment can cross rooms. Normal frames require both membership lists and the same room.
            if (!Online || own.Pin != identity || own.LanAddress != address.ToString() ||
                !devices.TryGetValue(peer.Pin,out var remote) || !remote.Online || remote.admission == null ||
                RadminNetwork.Endpoint(address,peer) is not { } target || !target.Address.Equals(remote.Address))
                return Task.FromResult(false);
            return remote.admission(identity,action,own);
        }
        public event Action? AvailabilityChanged;
        public event Action<string,bool>? ConnectionChanged;
        public event Action<string,string>? Received;

        internal void Peer(string pin,bool connected) => ConnectionChanged?.Invoke(pin,connected);
        internal void Frame(string pin,string kind,string text,Guid id = default,string[]? members = null) =>
            Received?.Invoke(pin,JsonSerializer.Serialize(new { Kind = kind, Id = id, Text = text, Members = members }));
        internal void Rebind()
        {
            // A replaced Radmin transport drops its per-peer disconnect callbacks.
            Online = false;
            AvailabilityChanged?.Invoke();
            Online = true;
            AvailabilityChanged?.Invoke();
        }

        public void Start()
        {
            if (Online) return;
            devices.Add(identity,this);
            Online = true;
            AvailabilityChanged?.Invoke();
            Refresh();
        }

        public void SetPeers(IEnumerable<FriendCode> peers)
        {
            contacts = peers.ToArray();
            if (Online) Refresh();
        }

        void Refresh()
        {
            foreach (var (pin,other) in devices)
            {
                if (pin == identity) continue;
                bool paired = Online && other.Online && other.NetworkId == NetworkId &&
                    Reaches(pin,other) && other.Reaches(identity,this);
                if (paired == active.Contains(pin)) continue;
                if (paired)
                {
                    active.Add(pin);
                    other.active.Add(identity);
                }
                else
                {
                    active.Remove(pin);
                    other.active.Remove(identity);
                }
                ConnectionChanged?.Invoke(pin,paired);
                other.ConnectionChanged?.Invoke(identity,paired);
            }
        }

        public bool TrySend(string pin,string data)
        {
            if (!Online || !active.Contains(pin) || !devices.TryGetValue(pin,out var other) ||
                !other.Online || other.NetworkId != NetworkId || !other.active.Contains(identity)) return false;
            other.Received?.Invoke(identity,data);
            return true;
        }

        public void Dispose()
        {
            if (!Online) return;
            Online = false;
            devices.Remove(identity);
            Refresh();
            AvailabilityChanged?.Invoke();
        }
    }
}
