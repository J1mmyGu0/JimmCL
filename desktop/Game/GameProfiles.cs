using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    private const string SkinPack = "JimmCL Offline Skin.zip";
    private const string SkinPackMarker = "jimmcl-offline-skin.txt";

#if !JIMMCL_ONLINE_ONLY
    // Only an explicitly selected third-party profile can configure its game-side service.
    // The service metadata request is public and never carries a player's credentials.
    private static async Task<string[]> AuthenticationArgumentsAsync(GameAccount account, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(account.AuthServer)) return [];
        if (account.Type != "mojang" || string.IsNullOrWhiteSpace(account.AccessToken) ||
            !Uri.TryCreate(account.AuthServer, UriKind.Absolute, out var service) ||
            service.Scheme != Uri.UriSchemeHttps || service.UserInfo.Length != 0 ||
            service.Query.Length != 0 || service.Fragment.Length != 0)
            throw new InvalidDataException("Select a valid third-party game service and account.");

        const string metadata = "https://authlib-injector.yushi.moe/artifact/latest.json";
        var manifest = await JsonFromAsync(metadata, ct).ConfigureAwait(false);
        string? checksum = manifest["checksums"]?["sha256"]?.ToString();
        string? url = manifest["download_url"]?.ToString();
        if (checksum is not { Length: 64 } || !checksum.All(Uri.IsHexDigit) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var jar) || jar.Scheme != Uri.UriSchemeHttps ||
            !jar.IsDefaultPort || jar.UserInfo.Length != 0 || jar.Host != "authlib-injector.yushi.moe")
            throw new InvalidDataException("Invalid authlib-injector release metadata.");
        string path = Path.Combine(LocalState.DataFolder(), "authlib", checksum, "authlib-injector.jar");
        await FetchAsync(new Artifact(path, jar.AbsoluteUri, Sha256: checksum), true, ct).ConfigureAwait(false);
        return ["-javaagent:" + path + "=" + service.AbsoluteUri, "-Dauthlibinjector.side=client"];
    }

#endif
    private static async Task ConfigureSkinAsync(Prepared game, string folder, string? skinPath, CancellationToken ct)
    {
        string pack = Path.Combine(folder, "resourcepacks", SkinPack);
        bool enable = !string.IsNullOrWhiteSpace(skinPath);
        bool exists = File.Exists(pack);
        if (!exists && !enable) return;
        if (exists)
        {
            using var previous = ZipFile.OpenRead(pack);
            if (previous.GetEntry(SkinPackMarker) is null)
            {
                if (!enable) return;
                throw new IOException("A custom resource pack already uses " + SkinPack);
            }
        }
        string settings = Path.Combine(folder, "options.txt");
        string[] options = File.Exists(settings)
            ? await File.ReadAllLinesAsync(settings, ct).ConfigureAwait(false) : [];
        const string key = "resourcePacks:";
        int at = Array.FindIndex(options, line => line.StartsWith(key, StringComparison.Ordinal));
        var packs = at < 0 ? new List<string>() :
            JsonSerializer.Deserialize<List<string>>(options[at][key.Length..]) ?? [];
        int removed = packs.RemoveAll(entry => entry == SkinPack || entry == "file/" + SkinPack);
        if (enable)
        {
            int format = await ReadPackFormatAsync(game, ct).ConfigureAwait(false);
            var file = new FileInfo(skinPath!);
            if (!file.Exists || file.Length is < 24 or > 4194304)
                throw new InvalidDataException("Select a Minecraft PNG skin under 4 MiB.");
            var png = await File.ReadAllBytesAsync(file.FullName, ct).ConfigureAwait(false);
            if (!png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
                BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)) != 64 ||
                BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)) is not (32 or 64))
                throw new InvalidDataException("Minecraft skins must be 64×32 or 64×64 PNG images.");

            Directory.CreateDirectory(Path.GetDirectoryName(pack)!);
            string temporary = pack + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                WriteSkinPack(temporary, png, format);
                ct.ThrowIfCancellationRequested();
                File.Move(temporary, pack, exists);
            }
            finally { File.Delete(temporary); }
            if (format >= 4 && packs.Count == 0) packs.Add("vanilla");
            packs.Add(format >= 4 ? "file/" + SkinPack : SkinPack);
        }
        if (removed > 0 || enable)
        {
            string line = key + JsonSerializer.Serialize(packs);
            if (at >= 0) options[at] = line;
            else options = [.. options, line];
            LocalState.Write(settings, Encoding.UTF8.GetBytes(string.Join(Environment.NewLine, options) + Environment.NewLine));
        }
        if (!enable && exists) File.Delete(pack);
    }

    private static async Task<int> ReadPackFormatAsync(Prepared game, CancellationToken ct)
    {
        using var client = ZipFile.OpenRead(game.Client);
        if (client.GetEntry("version.json") is { } metadata)
        {
            await using var stream = metadata.Open();
            var node = await JsonNode.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var format = node?["pack_version"];
            if (format is JsonObject) format = format["resource"];
            if (format is JsonObject) format = format["major"];
            if (format is JsonArray) format = format[0];
            if (int.TryParse(format?.ToString(), out int value) && value > 0) return value;
        }
        if (!Version.TryParse(game.Chain[0]["id"]?.ToString(), out var version)) return 4;
        return version.Minor switch
        {
            <= 8 => 1, <= 10 => 2, <= 12 => 3, <= 14 => 4, 15 => 5,
            16 => version.Build > 1 ? 6 : 5, 17 => 7, 18 => 8, _ => 9
        };
    }

    private static void WriteSkinPack(string path, byte[] png, int format)
    {
        using var output = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, byte[] bytes)
        {
            using var stream = output.CreateEntry(name, CompressionLevel.NoCompression).Open();
            stream.Write(bytes);
        }
        var metadata = new JsonObject { ["description"] = "JimmCL Offline Skin" };
        if (format >= 65)
        {
            metadata["min_format"] = format;
            metadata["max_format"] = format;
        }
        else metadata["pack_format"] = format;
        Add(SkinPackMarker, "JimmCL"u8.ToArray());
        Add("pack.mcmeta", JsonSerializer.SerializeToUtf8Bytes(new { pack = metadata }));
        const string entity = "assets/minecraft/textures/entity/";
        Add(entity + "steve.png", png);
        Add(entity + "alex.png", png);
        foreach (string player in new[] { "alex", "ari", "efe", "kai", "makena", "noor", "steve", "sunny", "zuri" })
        {
            Add(entity + "player/wide/" + player + ".png", png);
            Add(entity + "player/slim/" + player + ".png", png);
        }
    }
}
