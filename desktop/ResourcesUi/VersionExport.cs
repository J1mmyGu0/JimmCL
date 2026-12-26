using JimmCL.Desktop.ResourcesUi;

namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    // The original download menu saves only the version JSON and matching JAR.
    // Keep this isolated from the managed game root and never merge into a live folder.
    internal static async Task<string> SaveVersionAsync(string destination, string id, bool server,
        string unavailable, CancellationToken token)
    {
        var folder = ResourceFiles.Resolve(destination, ResourceFiles.Leaf(id));
        if (Directory.Exists(folder) || File.Exists(folder)) throw new IOException("File exists: " + folder);
        var stage = ResourceFiles.TempIn(destination);
        Directory.CreateDirectory(stage);
        try
        {
            var manifest = await JsonFromAsync(ManifestUrl, token).ConfigureAwait(false);
            var entry = manifest["versions"]!.AsArray().FirstOrDefault(v => v?["id"]?.ToString() == id)
                ?? throw new InvalidDataException(unavailable);
            var meta = Artifact.From(entry, Path.Combine(stage, id + ".json"));
            if (meta.Sha1?.Length != 40) throw new InvalidDataException(unavailable);
            await FetchAsync(meta, true, token).ConfigureAwait(false);
            var version = await ReadAsync(meta.Path, token).ConfigureAwait(false);
            var jar = id + (server ? "-server.jar" : ".jar");
            var download = Artifact.From(version["downloads"]?[server ? "server" : "client"], Path.Combine(stage, jar));
            if (download.Sha1?.Length != 40 || download.Size < 1024) throw new InvalidDataException(unavailable);
            await FetchAsync(download, true, token).ConfigureAwait(false);
            if (server)
            {
                // Restrict interpolated filenames to plain version characters and
                // start the verified JAR even if more files are added later.
                if (jar.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '_' or '-' or '+' or ' ')))
                    throw new InvalidDataException(unavailable);
                if (OperatingSystem.IsWindows())
                    await File.WriteAllTextAsync(Path.Combine(stage, "start.bat"),
                        $"@echo off\r\ncd /d \"%~dp0\" || exit /b 1\r\njava -Xms1G -Xmx6G -jar \"{jar}\" nogui\r\npause\r\n", token);
                else
                {
                    var script = Path.Combine(stage, OperatingSystem.IsMacOS() ? "start.command" : "start.sh");
                    await File.WriteAllTextAsync(script, $"#!/bin/sh\ncd \"$(dirname \"$0\")\" || exit 1\nexec java -Xms1G -Xmx6G -jar \"{jar}\" nogui\n", token);
                    File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, folder);
            return folder;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
}
