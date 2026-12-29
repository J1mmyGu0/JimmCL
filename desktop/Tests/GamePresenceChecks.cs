using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Social;

internal static class GamePresenceChecks
{
    public static void Run(Action<bool,string> require)
    {
        CheckLanWorld(require);
        var folder = Directory.CreateTempSubdirectory("jimmcl-presence-");
        try
        {
            void Write(string id, string metadata)
            {
                var directory = folder.CreateSubdirectory(Path.Combine("versions",id));
                File.WriteAllText(Path.Combine(directory.FullName,id + ".json"),metadata);
            }
            Write("base", """{"id":"26.3"}""");
            Write("client", """{"inheritsFrom":"base","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"}]}""");
            Write("private pack", """{"inheritsFrom":"client"}""");
            Write("other", """{"id":"my-custom-profile","clientVersion":"1.21.4"}""");
            var engine = new GameEngine(folder.FullName);
            LaunchRun RunFor(string id) => new() { StartedGame = engine.Describe(id) };
            var one = RunFor("private pack");
            var two = RunFor("other");
            var three = RunFor("other");
            var state = new GamePresence();
            require(state.Count == 0 && state.Current == "", "game presence before launch");
            require(state.Started(one) && state.Current == "Fabric 26.3", "inherited loader and game version");
            require(state.Started(two) && state.Current == "Minecraft 1.21.4", "clientVersion before custom ID");
            require(!state.Started(three) && state.Count == 3 && state.CurrentRun == three,
                "same version uses the latest process without repeating presence changes");
            require(!state.Exited(two) && state.Count == 2 && state.Current == "Minecraft 1.21.4",
                "exit of older process must not clear another game");
            require(state.Exited(three) && state.Current == "Fabric 26.3" && state.CurrentRun == one,
                "restore earlier game and its LAN listener after exit");
            require(state.Exited(one) && state.Count == 0 && state.Current == "" && state.CurrentRun == null,
                "clear presence and LAN world on last exit");

            var custom = RunFor("private pack 26.3");
            require(state.Started(custom) && state.Current == "Minecraft", "unknown profile must omit local name");
            foreach (var label in new[] { "", "Minecraft", "NeoForge 1.21.1", "Fabric 26.3-snapshot-5",
                "Quilt 24w03a", "OptiFine 1.20.1", "Forge 1.21-pre1", "Minecraft 26.3-rc-1" })
                require(GamePresence.IsValid(label), "game label rejected: " + label);
            foreach (var label in new[] { null, "Private 1.21", "Fabric 26.3\n", "Fabric 26.3 private",
                "Minecraft 127.0.0.1", @"Minecraft C:\private\26.3", "Minecraft server.example", "Fabric ２６.３" })
                require(!GamePresence.IsValid(label), "invalid game label was accepted");
        }
        finally { folder.Delete(true); }
    }

    private static void CheckLanWorld(Action<bool,string> require)
    {
        using var process = Process.GetCurrentProcess();
        var world = new LanWorld(process);
        foreach (string invalid in new[]
        {
            "[12:00:00] [Render thread/INFO]: [CHAT] <player> Started serving on 45678",
            "[12:00:00] [Render thread/INFO]: Started serving on 26000:8080",
            "<log4j:Message><![CDATA[Started serving on 65536]]></log4j:Message>",
            "Started serving on 127.0.0.1:1234", "Started serving on 0"
        })
        {
            world.Observe(invalid);
            require(world.Port == 0,"reject untrusted or invalid LAN port announcements");
        }
        world.Observe("[12:00:00] [Render thread/INFO] [minecraft/IntegratedServer]: Started serving on 25565");
        require(world.Port == 25565,"read a modded Java LAN announcement");
        world.Observe("[12:00:01] [Server thread/INFO]: Stopping server");
        require(world.Port == 0,"closing a world revokes its LAN port");
        world.Observe("  <log4j:Message><![CDATA[Started serving on 60001]]></log4j:Message>");
        require(world.Port == 60001,"read a vanilla XML LAN announcement");
        world.Observe("Starting integrated minecraft server version 26.3");
        require(world.Port == 0,"a new world cannot inherit an earlier LAN port");
        if (!OperatingSystem.IsWindows()) return;
        using var listener = new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        world.Observe($"[12:00:02] [Render thread/INFO]: Started serving on {port}");
        require(world.VerifiedPort(IPAddress.Loopback) == port,"a live listener belongs to the tracked process");
        require(world.VerifiedPort(IPAddress.Parse("26.1.2.3")) == 0,"a loopback listener is not a Radmin world");
        CheckLogin(require,world,listener,port);
        listener.Stop();
        require(world.VerifiedPort(IPAddress.Loopback) == 0,"a stale announcement cannot start a game");
    }

    private static void CheckLogin(Action<bool,string> require,LanWorld world,TcpListener listener,int port)
    {
        var game = new LaunchRun { World = world };
        var presence = new GamePresence();
        presence.Started(game);
        int joined = 0;
        presence.PlayerJoined += (source,address) =>
        {
            require(Dispatcher.UIThread.CheckAccess() && source == world && address.Equals(IPAddress.Loopback),
                "actual login arrives on the UI thread with the peer address and process");
            joined++;
        };
        using var client = new TcpClient(AddressFamily.InterNetwork);
        client.Connect(IPAddress.Loopback,port);
        using var accepted = listener.AcceptTcpClient();
        var peer = (IPEndPoint)accepted.Client.RemoteEndPoint!;
        string login = $"Oak_8[/{peer}] logged in with entity id 123 at (0.5, 80.0, -1.25E-4)";
        const string server = "[12:00:03] [Server thread/INFO]: ";
        const string xml = "<log4j:Event logger=\"net.minecraft.server.players.PlayerList\" level=\"INFO\" thread=\"Server thread\">";
        string message = $"<log4j:Message><![CDATA[{login}]]></log4j:Message>";
        foreach (var invalid in new[]
        {
            login, server + "[CHAT] <Oak_8> " + login, server + login + " extra",
            "[12:00:00] [Render thread/INFO]: " + login,
            server + login.Replace(peer.ToString(),$"127.0.0.2:{peer.Port}"),
            server + login.Replace(peer.ToString(),"127.0.0.1:65536"),
            server + login.Replace(peer.ToString(),$"127.0.0.1:{port}")
        }) world.Observe(invalid);
        world.Observe(xml);
        world.Observe(message,true);
        world.Observe("</log4j:Event>");
        world.Observe(xml.Replace("Server thread","Render thread"));
        world.Observe(message);
        Dispatcher.UIThread.RunJobs();
        require(joined == 0,"a TCP connection, chat, malformed, cross-pipe or mismatched login cannot signal entry");

        Task.Run(() => world.Observe("[12:00:04] [Server thread/INFO] [minecraft/PlayerList]: " + login))
            .GetAwaiter().GetResult();
        require(joined == 0,"the Java log reader cannot synchronously deliver UI notifications");
        Dispatcher.UIThread.RunJobs();
        require(joined == 1,"an authenticated game endpoint and a matching modded login signal entry");
        world.Observe(xml,true);
        world.Observe(message,true);
        Dispatcher.UIThread.RunJobs();
        require(joined == 2,"vanilla XML login on stderr is recognized");

        long previous = world.Session;
        world.Observe(server + login);
        world.Observe(server + "Stopping server");
        world.Observe($"[12:00:05] [Render thread/INFO]: Started serving on {port}");
        Dispatcher.UIThread.RunJobs();
        require(previous != world.Session && joined == 2,"a new LAN world cannot inherit a queued login on the same port");
        world.Observe(server + login);
        presence.Exited(game);
        Dispatcher.UIThread.RunJobs();
        require(joined == 2,"queued login suppressed after process exit");
        presence.Started(game);
        world.Observe(server + login);
        presence.StopTracking();
        Dispatcher.UIThread.RunJobs();
        require(joined == 2,"closing the launcher unsubscribes the live game and queued login");
    }
}
