using System.Net;
using Avalonia.Threading;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.Social;

internal sealed partial class SocialService
{
    // Retain the public game label even in menus or single player. Only a
    // verified listener belonging to this launch may enable joining.
    LanWorld? currentWorld;
    IDisposable? worldTimer;
    bool checkingWorld;
    long sharedSession;
    int sharedPort;
    IPAddress? sharedAddress;
    internal Guid HostedWorld { get; private set; }
    bool SharingEnabled => Game.Length != 0 && Profile?.Join is FriendJoin.Ask or FriendJoin.Open &&
        LocalAddress != null && ActiveNetwork != null;
    internal bool CanHost => SharingEnabled && HostedWorld != Guid.Empty && Equals(sharedAddress,LocalAddress) &&
        (currentWorld == null || currentWorld.Session == sharedSession && currentWorld.Port == sharedPort);

    internal void SetGame(string label,LanWorld? world = null)
    {
        if (!GamePresence.IsValid(label) || disposed || label == game && currentWorld == world) return;
        worldTimer?.Dispose();
        worldTimer = null;
        ResetWorld();
        game = label;
        currentWorld = world;
        if (world != null)
        {
            worldTimer = DispatcherTimer.Run(() =>
            {
                if (disposed || currentWorld != world) return false;
                _ = CheckWorldAsync(world);
                return true;
            },TimeSpan.FromSeconds(1));
            _ = CheckWorldAsync(world);
        }
        if (Profile?.ShareGame == true && Online) Broadcast();
        // Starting a local game also affects the guest's join buttons.
        Changed?.Invoke();
    }

    async Task CheckWorldAsync(LanWorld world)
    {
        if (checkingWorld) return;
        if (!SharingEnabled || LocalAddress is not { } address || world.Port == 0)
        {
            PublishWorld(0,0);
            return;
        }
        var link = wire;
        long session = world.Session;
        checkingWorld = true;
        try
        {
            int port = await Task.Run(() => world.VerifiedPort(address));
            if (disposed || currentWorld != world || wire != link) return;
            if (!address.Equals(LocalAddress) || world.Session != session || world.Port != port)
                port = 0;
            PublishWorld(port,session);
        }
        finally { checkingWorld = false; }
    }

    void ResetWorld()
    {
        HostedWorld = Guid.Empty;
        sharedPort = 0;
        sharedAddress = null;
        foreach (var chat in chats.Values)
        {
            chat.JoinRequest = Guid.Empty;
            chat.JoinRequestExpiry = chat.InvitedUntil = default;
        }
    }

    void PublishWorld(int port,long session)
    {
        if (!SharingEnabled || port is < 1 or > 65535 || port == RadminNetwork.Port) port = 0;
        if (port == sharedPort && (port == 0 || session == sharedSession && Equals(sharedAddress,LocalAddress))) return;
        ResetWorld();
        if (port != 0)
        {
            sharedSession = session;
            sharedPort = port;
            sharedAddress = LocalAddress;
            HostedWorld = Guid.NewGuid();
        }
        Broadcast();
        Changed?.Invoke();
    }

#if SOCIAL_HEADLESS_TESTS
    internal void SimulateWorld(int port) => PublishWorld(port,sharedSession + 1);
#endif
}
