using System.IO.Compression;
using System.Text.Json;
using JimmCL.Desktop.Multiplayer;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

internal static class ServerWorldChecks
{
    static byte[] Level(string name)
    {
        using var data = new MemoryStream();
        using (var gzip = new GZipStream(data, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write([10, 0, 0, 10, 0, 4]);
            gzip.Write("Data"u8);
            gzip.Write([8, 0, 9]);
            gzip.Write("LevelName"u8);
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(name);
            gzip.Write([0, checked((byte)bytes.Length)]);
            gzip.Write(bytes);
            gzip.Write([0, 0]);
        }
        return data.ToArray();
    }

    static string World(string parent, string name, string marker)
    {
        var folder = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        File.WriteAllBytes(Path.Combine(folder, "level.dat"), Level(marker));
        return folder;
    }

    static void Zip(string file, params (string Name, byte[] Data)[] entries)
    {
        using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    internal static void Run(Action<bool, string> require)
    {
        var language = typeof(JimmServerStore).Assembly.GetType("JimmCL.Desktop.Multiplayer.Engine.DesktopAdapter", true)!
            .GetProperty("Language")!;
        var prior = language.GetValue(null);
        var sandbox = Directory.CreateTempSubdirectory("jimmcl-server-worlds-");
        try
        {
            language.SetValue(null, (Func<string>)(() => "zh-CN"));
            var store = new JimmServerStore(sandbox.CreateSubdirectory("Servers").FullName);
            Profile Server(string core, string name)
            {
                var profile = new Profile
                {
                    Id = Guid.NewGuid().ToString("N"), Name = core, Core = core, Version = "1.21.4", LevelName = name
                };
                string folder = Directory.CreateDirectory(store.Folder(profile)).FullName;
                File.WriteAllText(Path.Combine(folder, "jimmcl-server.json"), JsonSerializer.Serialize(profile));
                File.WriteAllText(Path.Combine(folder, "server.properties"), $"# retain comments\nlevel-name={name}\nonline-mode=false\n");
                return profile;
            }

            var paper = Server("Paper", "my-world");
            var vanilla = Server("Vanilla", "world");
            string root = store.Folder(paper);
            string outside = sandbox.CreateSubdirectory("saves").FullName;
            string Replace(string source, bool zip = false, CancellationToken ct = default) =>
                ServerWorlds.ReplaceAsync(store, paper, source, zip, ct).GetAwaiter().GetResult();
            string ForVanilla(string source, bool zip = false) =>
                ServerWorlds.ReplaceAsync(store, vanilla, source, zip, default).GetAwaiter().GetResult();
            string Target(string name) => ServerWorlds.PathFor(store, paper, name);
            bool Matches(string folder, string value) =>
                File.ReadAllBytes(Path.Combine(folder, "level.dat")).SequenceEqual(Level(value));
            bool Clean() => !Directory.EnumerateDirectories(root, ".jimmcl-*").Any();
            void Refuse(Action action, string reason)
            {
                bool refused = false;
                try { action(); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException)
                { refused = true; }
                require(refused, reason);
            }

            string properties = Path.Combine(root, "server.properties");
            string profilePath = Path.Combine(root, "jimmcl-server.json");
            byte[] settings = File.ReadAllBytes(properties), profileBytes = File.ReadAllBytes(profilePath);
            string backups = ServerWorlds.BackupFolder(store, paper);
            string active = Target(paper.LevelName);
            require(active == Path.Combine(root, paper.LevelName) && !Directory.Exists(active) && !Directory.Exists(backups),
                "Resolving the current save and backup location has no side effects");
            World(root, "my-world", "old");
            World(root, "my-world_nether", "old nether");
            World(root, "my-world_the_end", "old end");
            string unrelated = World(root, "other", "unrelated");
            Directory.CreateDirectory(Path.Combine(root, "not-a-save"));
            foreach (string value in new[] { "..", "../escape", "a/b", @"a\b", outside, "plugins", "my-world_nether", "not-a-save" })
                Refuse(() => Target(value), "Invalid world folder " + value);

            string source = World(outside, "青山", "new");
            string region = Directory.CreateDirectory(Path.Combine(source, "region")).FullName;
            var bytes = new byte[100000];
            bytes[^1] = 73;
            File.WriteAllBytes(Path.Combine(region, "r.0.0.mca"), bytes);
            File.WriteAllText(Path.Combine(source, "session.lock"), "source");
            Refuse(() => Replace(active), "Refuse replacing the active world with itself");
            Refuse(() => Replace(root), "Refuse server data as the source");
            Refuse(() => Replace(sandbox.FullName), "Refuse recursive copies");
            Refuse(() => Replace(Path.GetPathRoot(root)!), "Refuse filesystem roots");
            Refuse(() => Replace(outside), "Refuse a parent folder of multiple saves");
            using (store.LockForWorldChange(paper))
                Refuse(() => Replace(source), "The server lease blocks changes while running");
            File.AppendAllText(properties, "level-name=other\n");
            Refuse(() => Replace(source), "Stale in-memory level-name must not replace the wrong world");
            File.WriteAllBytes(properties, settings);
            using (File.Open(Path.Combine(region, "r.0.0.mca"), FileMode.Open, FileAccess.Read, FileShare.None))
                Refuse(() => Replace(source), "A locked source file aborts the entire operation");
            string held = Path.Combine(active, "session.lock");
            using (File.Open(held, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                Refuse(() => Replace(source), "Do not replace a world with an external session lock");
            File.Delete(held);
            string bad = World(outside, "invalid", "bad");
            byte[] invalid = Level("invalid");
            File.WriteAllBytes(Path.Combine(bad, "level.dat"), invalid[..^2]);
            Refuse(() => Replace(bad), "Truncated compressed metadata cannot be published");
            using (var gzip = new GZipStream(File.Create(Path.Combine(bad, "level.dat")), CompressionLevel.Fastest))
                gzip.Write([10, 0, 0, 0]);
            Refuse(() => Replace(bad), "A valid gzip without an NBT Data compound is not a world");
            require(Matches(active, "old") && !Directory.Exists(backups) && Clean(), "Failed staging leaves the active save alone");

            string fresh = ServerWorlds.PathFor(store, vanilla, "world");
            Directory.CreateDirectory(fresh);
            require(ForVanilla(source) == "" && Matches(fresh, "new") && !Directory.Exists(ServerWorlds.BackupFolder(store, vanilla)),
                "An empty, ungenerated level is replaced in place without an empty backup");
            string flat = Path.Combine(outside, "flat.zip");
            Zip(flat, ("level.dat", Level("flat")), ("region/r.0.0.mca", bytes));
            string priorWorld = ForVanilla(flat, true);
            require(Matches(fresh, "flat") && Matches(Path.Combine(priorWorld, "world"), "new"),
                "A bare ZIP with level.dat at the root replaces the Vanilla world");
            // Break the checksum of the last region entry, leaving level.dat intact.
            byte[] corrupt = File.ReadAllBytes(flat);
            int central = corrupt.AsSpan().LastIndexOf("PK\u0001\u0002"u8);
            corrupt[central + 16] ^= 1;
            File.WriteAllBytes(flat, corrupt);
            Refuse(() => ForVanilla(flat, true), "Reject damaged region payloads independently of level.dat");
            require(Matches(fresh, "flat") && Directory.EnumerateDirectories(ServerWorlds.BackupFolder(store, vanilla)).Count() == 1,
                "A corrupt archive does not touch the active world or create another backup");
            World(outside, "青山_nether", "nether");
            World(outside, "青山_the_end", "end");
            Refuse(() => ForVanilla(source), "Do not silently drop Paper dimensions on Vanilla");

            using (var cancellation = new CancellationTokenSource())
            {
                int moved = 0;
                ServerWorlds.AfterWorldMoveFixture = () => { if (++moved == 4) cancellation.Cancel(); };
                bool cancelled = false;
                try { Replace(source, ct: cancellation.Token); }
                catch (OperationCanceledException) { cancelled = true; }
                finally { ServerWorlds.AfterWorldMoveFixture = null; }
                require(cancelled && moved == 4 && Matches(active, "old") && Matches(active + "_nether", "old nether") &&
                    Matches(active + "_the_end", "old end") && !Directory.EnumerateFileSystemEntries(backups).Any() && Clean(),
                    "Cancellation after publishing one dimension restores all three original folders");
            }
            ServerWorlds.AfterWorldMoveFixture = () => throw new IOException("Simulated rename failure");
            try { Refuse(() => Replace(source), "A failed publication aborts"); }
            finally { ServerWorlds.AfterWorldMoveFixture = null; }
            require(Matches(active, "old") && Matches(active + "_nether", "old nether") && Clean(),
                "A failed move restores a dimension that was already archived");

            string first = Replace(source);
            require(Path.GetDirectoryName(first) == backups && Matches(Path.Combine(first, "my-world"), "old") &&
                Matches(Path.Combine(first, "my-world_nether"), "old nether") &&
                Matches(Path.Combine(first, "my-world_the_end"), "old end") &&
                Matches(active, "new") && Matches(active + "_nether", "nether") && Matches(active + "_the_end", "end") &&
                File.ReadAllBytes(Path.Combine(active, "region", "r.0.0.mca")).SequenceEqual(bytes) &&
                File.Exists(Path.Combine(source, "session.lock")) && !File.Exists(Path.Combine(active, "session.lock")),
                "Folder replacement backs up old Paper worlds together and skips source session locks");

            string zip = Path.Combine(outside, "海岛.zip");
            Zip(zip, ("海岛/level.dat", Level("island")), ("海岛/session.lock", [1]), ("海岛/region/r.1.1.mca", bytes));
            string second = Replace(zip, true);
            require(first != second && Matches(Path.Combine(second, "my-world"), "new") &&
                Matches(Path.Combine(second, "my-world_the_end"), "end") && Matches(active, "island") &&
                !Directory.Exists(active + "_nether") && !Directory.Exists(active + "_the_end") &&
                !File.Exists(Path.Combine(active, "session.lock")), "ZIP replacement leaves no stale dimensions");
            string paperZip = Path.Combine(outside, "paper.zip");
            Zip(paperZip, ("save/w/level.dat", Level("paper")), ("save/w_nether/level.dat", Level("paper nether")),
                ("save/w_the_end/level.dat", Level("paper end")));
            Refuse(() => ForVanilla(paperZip, true), "Reject split Paper archives on Vanilla");
            string third = Replace(paperZip, true);
            require(Matches(Path.Combine(third, "my-world"), "island") && Matches(active, "paper") &&
                Matches(active + "_nether", "paper nether") && Matches(active + "_the_end", "paper end"),
                "A wrapped Paper archive restores all three worlds using the configured basename");
            string fourth = Replace(Path.Combine(first, "my-world"));
            require(Matches(active, "old") && Matches(Path.Combine(fourth, "my-world"), "paper") &&
                Matches(Path.Combine(first, "my-world"), "old"), "An old backup may be copied back without consuming it");

            void BadZip(string name, string entry)
            {
                string file = Path.Combine(outside, name + ".zip");
                Zip(file, ("world/level.dat", Level("test")), (entry, Level("bad")));
                Refuse(() => Replace(file, true), name);
            }
            BadZip("traversal", "world/../../bad.dat");
            BadZip("absolute", "/bad.dat");
            BadZip("multiple", "second/level.dat");
            BadZip("duplicate", "world/level.dat");
            BadZip("incomplete", "world_nether/region/r.0.0.mca");
            string linked = Path.Combine(outside, "linked.zip");
            using (var archive = ZipFile.Open(linked, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("level.dat");
                entry.ExternalAttributes = unchecked((int)0xa0000000);
                using var body = entry.Open();
                body.Write(Level("invalid"));
            }
            Refuse(() => Replace(linked, true), "Reject symbolic links in archives");

            require(Matches(active, "old") && Matches(unrelated, "unrelated") && Clean() &&
                Directory.EnumerateDirectories(backups).Count() == 4 && File.ReadAllBytes(properties).SequenceEqual(settings) &&
                File.ReadAllBytes(profilePath).SequenceEqual(profileBytes) && store.ListServers().Single(p => p.Id == paper.Id).LevelName == "my-world",
                "Existing server configuration, unrelated saves and all previous backups are unchanged");

            string link = Path.Combine(source, "linked");
            try { Directory.CreateSymbolicLink(link, unrelated); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
            { return; }
            Refuse(() => Replace(source), "An input symlink aborts the complete replacement");
            require(Matches(active, "old") && Matches(unrelated, "unrelated") && Clean(),
                "A failed link check cannot delete the linked directory");
        }
        finally
        {
            language.SetValue(null, prior);
            sandbox.Delete(true);
        }
    }
}
