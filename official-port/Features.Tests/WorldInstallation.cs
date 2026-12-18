using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;

static class WorldInstallation
{
    public static void Run(Assembly asm, Action<bool, string> check)
    {
        var install = asm.GetType("PCL.PageDownloadWorld").GetMethod("InstallArchive", BindingFlags.Static | BindingFlags.NonPublic);
        var root = Path.GetFullPath(Path.Combine("evidence", "world-install-" + Guid.NewGuid().ToString("N")));
        var saves = Path.Combine(root, "saves");
        Directory.CreateDirectory(saves);

        string MakeArchive(string name, params string[] entries)
        {
            var path = Path.Combine(root, name + ".zip");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
                foreach (var entry in entries)
                    using (var writer = new StreamWriter(archive.CreateEntry(entry).Open()))
                        writer.Write(entry);
            return path;
        }

        string[] Install(string path, string name = "Oneblock", CancellationToken token = default) =>
            (string[])install.Invoke(null, new object[] { path, saves, name, token });

        bool Reject<T>(string path, CancellationToken token = default) where T : Exception
        {
            try { Install(path, token: token); return false; }
            catch (TargetInvocationException e) when (e.InnerException is T) { return true; }
        }

        var existing = Path.Combine(saves, "Oneblock");
        Directory.CreateDirectory(existing);
        File.WriteAllText(Path.Combine(existing, "level.dat"), "existing world");
        var wrapped = MakeArchive("wrapped", "outer/Oneblock/level.dat", "outer/Oneblock/region/r.0.0.mca", "outer/README.txt", "__MACOSX/noise/level.dat");
        var installed = Install(wrapped).Single();
        check(Path.GetFileName(installed) == "Oneblock (2)" && File.Exists(Path.Combine(installed, "region", "r.0.0.mca")) &&
              !File.Exists(Path.Combine(installed, "README.txt")) && File.ReadAllText(Path.Combine(existing, "level.dat")) == "existing world",
              "world install unwraps the archive, preserves region data and avoids overwriting the old world");

        installed = Install(MakeArchive("flat", "level.dat", "playerdata/player.dat"), "Flat World").Single();
        check(Path.GetFileName(installed) == "Flat World" && File.Exists(Path.Combine(installed, "playerdata", "player.dat")),
              "world install recognizes level.dat at the ZIP root");

        var worlds = Install(MakeArchive("multi", "collection/A/level.dat", "collection/B/level.dat"));
        check(worlds.Length == 2 && worlds.All(folder => File.Exists(Path.Combine(folder, "level.dat"))),
              "world install extracts both independently packaged worlds");
        var before = Directory.GetDirectories(saves).Length;
        check(Reject<InvalidDataException>(MakeArchive("missing", "README.txt")) &&
              Reject<InvalidDataException>(MakeArchive("outside", "legit/level.dat", "../outside.txt")) &&
              Reject<InvalidDataException>(MakeArchive("device", "legit/level.dat", "CON.txt")) &&
              Reject<OperationCanceledException>(wrapped, new CancellationToken(true)) &&
              Directory.GetDirectories(saves).Length == before && Directory.GetFiles(saves).Length == 0 &&
              !File.Exists(Path.Combine(root, "outside.txt")),
              "invalid or canceled installs leave saves unchanged, without archives or staging files");
    }
}
