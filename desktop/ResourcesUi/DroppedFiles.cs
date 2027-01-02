using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JimmCL.Desktop.Skins;

namespace JimmCL.Desktop.ResourcesUi;

internal enum DroppedFileKind { Mod, Pack, Skin, ResourcePack, ShaderPack, World, DataPack, MixedPack }
internal sealed record DroppedFile(string Path, DroppedFileKind Kind, string[] Loaders, string Minecraft = "",
    string Prefix = "", ResourcePackVersions? Versions = null);

internal static partial class DroppedFiles
{
    internal static DroppedFile Inspect(string path, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        path = System.IO.Path.GetFullPath(path);
        var file = new FileInfo(path);
        if (!file.Exists || file.Length <= 0)
            throw new InvalidDataException("The file is missing, empty or too large.");
        if (file.Length > 4L * 1024 * 1024 * 1024) throw ArchiveFailure(DroppedArchiveError.TooLarge);
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw ArchiveFailure(DroppedArchiveError.Unsafe);
        switch (file.Extension.ToLowerInvariant())
        {
            case ".png":
                if (file.Length > SkinImage.MaxFileBytes || !SkinImage.IsJavaSkin(SkinImage.Decode(File.ReadAllBytes(path))))
                    throw new InvalidDataException("Use a 64 × 64 or 64 × 32 Minecraft skin PNG.");
                return new(path, DroppedFileKind.Skin, []);
            case ".jar":
                return InspectMod(path);
            case ".zip":
            case ".mrpack":
                using (var zip = ZipFile.OpenRead(path)) return InspectArchive(path, zip, ct);
            default: throw new InvalidDataException("Only ZIP/MRPACK, mod JAR and skin PNG files are supported.");
        }
    }

    static bool Has(JsonNode? value) => !string.IsNullOrWhiteSpace(value?.ToString());

    static void InspectPack(ZipArchive zip, bool nested, CancellationToken ct)
    {
        if (zip.Entries.Count > 100000) throw new InvalidDataException("Too many archive entries.");
        var entry = Packs.FindManifest(zip);
        if (entry is null) throw new InvalidDataException("No supported modpack manifest was found.");
        if (entry.Name is "modpack.zip" or "modpack.mrpack")
        {
            if (nested || entry.Length > 4L * 1024 * 1024 * 1024) throw new InvalidDataException("Invalid nested modpack.");
            using var temporary = new FileStream(ResourceFiles.TempIn(Path.GetTempPath()), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            using (var source = entry.Open())
            {
                var buffer = new byte[81920];
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    if (temporary.Length + read > entry.Length) throw new InvalidDataException("Invalid nested modpack.");
                    temporary.Write(buffer, 0, read);
                }
            }
            if (temporary.Length != entry.Length) throw new InvalidDataException("Invalid nested modpack.");
            temporary.Position = 0;
            using var child = new ZipArchive(temporary, ZipArchiveMode.Read, leaveOpen: true);
            ValidateArchiveEntries(child, ct);
            InspectPack(child, true, ct);
            return;
        }
        var manifest = JsonNode.Parse(ResourceFiles.ReadText(entry, Packs.MaxManifestBytes));
        bool valid = entry.Name switch
        {
            "modrinth.index.json" => manifest?["game"]?.ToString() == "minecraft" &&
                manifest?["formatVersion"]?.ToString() == "1" && Has(manifest?["dependencies"]?["minecraft"]),
            "mmc-pack.json" => manifest?["components"] is JsonArray components && components.Any(c =>
                c?["uid"]?.ToString() == "net.minecraft" && Has(c?["version"])),
            "modpack.json" => Has(manifest?["gameVersion"]),
            _ => manifest?["manifestType"]?.ToString() == "minecraftModpack" && Has(manifest?["minecraft"]?["version"]) ||
                manifest?["addons"] is JsonArray addons && addons.Any(a => a?["id"]?.ToString() == "game" && Has(a?["version"]))
        };
        if (!valid) throw new InvalidDataException("No supported modpack manifest was found.");
    }

    internal static DroppedFile InspectMod(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count is 0 or > 100000) throw new InvalidDataException("Invalid mod archive.");
        if (zip.Entries.Any(e => e.Length > 512L * 1024 * 1024) || zip.Entries.Sum(e => e.Length) > 2L * 1024 * 1024 * 1024)
            throw new InvalidDataException("The unpacked mod is too large.");
        var loaders = new List<string>();
        string minecraft = "";
        foreach (var (name, loader) in new[] { ("fabric.mod.json", "fabric"), ("quilt.mod.json", "quilt"),
                     ("mcmod.info", "forge"), ("META-INF/mods.toml", "forge"), ("META-INF/neoforge.mods.toml", "neoforge") })
        {
            if (zip.GetEntry(name) is not { } entry) continue;
            string text = ResourceFiles.ReadText(entry);
            if (name.EndsWith(".toml"))
            {
                if (!Regex.IsMatch(text, "(?m)^\\s*modId\\s*=\\s*['\"][A-Za-z0-9_.-]+['\"]")) continue;
            }
            else
            {
                var json = JsonNode.Parse(text, documentOptions: new() { AllowTrailingCommas = true,
                    CommentHandling = System.Text.Json.JsonCommentHandling.Skip });
                var body = json is JsonArray array ? array.FirstOrDefault() : json;
                body = body?["quilt_loader"] ?? body?["modList"]?.AsArray().FirstOrDefault() ?? body;
                if (!Has(body?["id"] ?? body?["modid"])) continue;
                if (loader == "fabric" && body?["depends"]?["minecraft"] is JsonValue version)
                    minecraft = version.ToString();
                else if (loader == "forge") minecraft = body?["mcversion"]?.ToString() ?? "";
            }
            loaders.Add(loader);
        }
        if (loaders.Count == 0) throw new InvalidDataException("This JAR has no recognized Minecraft mod metadata.");
        return new(path, DroppedFileKind.Mod, loaders.ToArray(), minecraft);
    }

    internal static bool Compatible(DroppedFile file, string loader, string game)
    {
        loader = loader.ToLowerInvariant();
        if (!file.Loaders.Contains(loader) && !(loader == "quilt" && file.Loaders.Contains("fabric"))) return false;
        // Exact requirements can be rejected reliably. Ranges remain the
        // loader's responsibility instead of guessing at version semantics.
        string required = file.Minecraft.Trim();
        return !Regex.IsMatch(required, @"\A[0-9]+(?:\.[0-9]+){1,2}\z") || required == game;
    }

    internal static async Task<bool> CopyModAsync(string source, string folder, Func<string, Task<bool>> overwrite, CancellationToken ct)
    {
        string target = ResourceFiles.Resolve(folder, ResourceFiles.Leaf(System.IO.Path.GetFileName(source)));
        if (System.IO.Path.GetFullPath(source).Equals(target, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return false;
        byte[]? previous = null;
        if (File.Exists(target))
        {
            await using (var old = File.OpenRead(target)) previous = await SHA256.HashDataAsync(old, ct).ConfigureAwait(false);
            if (!await overwrite(target).ConfigureAwait(false)) return false;
        }
        Directory.CreateDirectory(folder);
        string temp = ResourceFiles.TempIn(folder);
        try
        {
            await using (var input = File.OpenRead(source))
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(output, ct).ConfigureAwait(false);
            InspectMod(temp);
            ct.ThrowIfCancellationRequested();
            ResourceFiles.Resolve(folder, System.IO.Path.GetFileName(target));
            if (previous is not null)
            {
                await using (var existing = File.OpenRead(target))
                    if (!(await SHA256.HashDataAsync(existing, ct).ConfigureAwait(false)).SequenceEqual(previous))
                        throw new IOException("The destination changed while confirming replacement.");
                string backup = System.IO.Path.Combine(ResourceFiles.DirectoryFor(folder, ".jimmcl-backups"),
                    Guid.NewGuid().ToString("N") + "-" + System.IO.Path.GetFileName(target));
                File.Move(target, backup);
                try { File.Move(temp, target); }
                catch { if (!File.Exists(target)) File.Move(backup, target); throw; }
            }
            else File.Move(temp, target);
            return true;
        }
        finally { File.Delete(temp); }
    }
}
