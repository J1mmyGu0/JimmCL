using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Skins;

internal sealed class WardrobeSkin
{
    public required string File { get; init; }
    public required string Name { get; set; }
    public bool Slim { get; set; }
    public bool IsHd { get; init; }
    public bool IsBackup { get; init; }
    public required byte[] Bytes { get; init; }
    public required SkinTexture Texture { get; init; }
}

internal sealed class WardrobeStore(DesktopContext context)
{
    private const int MaxNameLength = 80;
    private static readonly object Sync = new();
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public string Folder { get; } = LegacyDirectories.Resolve(context.Data, "skins");

    public static async Task<byte[]> ReadPngAsync(string path, CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length <= 0 || info.Length > SkinImage.MaxFileBytes)
            throw new InvalidDataException("Invalid skin file.");
        byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        if (bytes.Length <= 0 || bytes.Length > SkinImage.MaxFileBytes)
            throw new InvalidDataException("Invalid skin file.");
        return bytes;
    }

    public string Save(byte[] bytes, string name, bool slim)
    {
        if (bytes is null || bytes.Length <= 0 || bytes.Length > SkinImage.MaxFileBytes)
            throw new InvalidDataException("Skin file is too large.");
        var texture = SkinImage.Decode(bytes);
        if (!SkinImage.IsWardrobeLayout(texture))
            throw new InvalidDataException("Unexpected skin layout.");

        string cleanName = CleanName(name);
        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        lock (Sync)
        {
            string folder = Folder;
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, hash + ".png");
            if (!File.Exists(path))
            {
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    WriteDurable(temp, bytes);
                    File.Move(temp, path, overwrite: false);
                }
                finally
                {
                    TryDelete(temp);
                }
            }
            if (!File.Exists(path + ".json"))
                WriteMetadata(path, cleanName, slim);
            return path;
        }
    }

    public void Rename(string path, string name, bool slim)
    {
        string full = Path.GetFullPath(path);
        EnsureInFolder(full);
        lock (Sync)
        {
            if (!File.Exists(full))
                throw new FileNotFoundException("Skin file not found.", full);
            WriteMetadata(full, CleanName(name), slim);
        }
    }

    public void Delete(WardrobeSkin item)
    {
        string full = Path.GetFullPath(item.File);
        EnsureInFolder(full);
        lock (Sync)
        {
            File.Delete(full);
            TryDelete(full + ".json");
            string? directory = Path.GetDirectoryName(full);
            if (directory is not null && !SamePath(directory, Folder) && item.IsBackup)
            {
                TryDelete(Path.Combine(directory, "restore.json"));
                try
                {
                    if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                        Directory.Delete(directory);
                }
                catch
                {
                    // A leftover backup folder must not block removing the wardrobe entry.
                }
            }
        }
    }

    public List<WardrobeSkin> List()
    {
        var result = new List<WardrobeSkin>();
        string folder = Folder;
        if (!Directory.Exists(folder))
            return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        CollectPngs(folder, files, depth: 0);
        foreach (string rawPath in files)
        {
            try
            {
                string path = Path.GetFullPath(rawPath);
                var info = new FileInfo(path);
                if (!info.Exists || info.Length <= 0 || info.Length > SkinImage.MaxFileBytes)
                    continue;
                byte[] bytes = File.ReadAllBytes(path);
                string digest = Convert.ToHexString(SHA256.HashData(bytes));
                if (!seen.Add(digest))
                    continue;
                var texture = SkinImage.Decode(bytes);
                if (!SkinImage.IsWardrobeLayout(texture))
                    continue;

                string name = Path.GetFileNameWithoutExtension(path);
                bool slim = false;
                bool isBackup = false;
                string metadataPath = path + ".json";
                if (File.Exists(metadataPath))
                {
                    try
                    {
                        if (JsonNode.Parse(File.ReadAllText(metadataPath, Utf8)) is JsonObject metadata)
                        {
                            string storedName = metadata["name"]?.ToString() ?? "";
                            if (!string.IsNullOrWhiteSpace(storedName))
                                name = storedName.Trim();
                            if (TryBool(metadata["slim"], out bool storedSlim))
                                slim = storedSlim;
                            else if (metadata["model"]?.ToString() is string storedModel)
                            {
                                if (storedModel.Equals("slim", StringComparison.OrdinalIgnoreCase) ||
                                    storedModel.Equals("alex", StringComparison.OrdinalIgnoreCase))
                                    slim = true;
                                else if (storedModel.Equals("classic", StringComparison.OrdinalIgnoreCase) ||
                                         storedModel.Equals("steve", StringComparison.OrdinalIgnoreCase))
                                    slim = false;
                            }
                        }
                    }
                    catch
                    {
                        // Keep the entry visible with its fallback name if metadata is damaged.
                    }
                }
                else if (string.Equals(Path.GetFileName(path), "previous.png", StringComparison.OrdinalIgnoreCase))
                {
                    string? directory = Path.GetDirectoryName(path);
                    string restorePath = Path.Combine(directory ?? folder, "restore.json");
                    if (File.Exists(restorePath))
                    {
                        try
                        {
                            if (JsonNode.Parse(File.ReadAllText(restorePath, Utf8)) is JsonObject restore)
                            {
                                string directoryName = Path.GetFileName(directory ?? "");
                                name = string.Format(context.T("皮肤备份 {0}", "Skin backup {0}", "皮膚備份 {0}"),
                                    directoryName);
                                string variant = restore["previousSkin"]?["variant"]?.ToString() ?? "";
                                slim = string.Equals(variant, "SLIM", StringComparison.OrdinalIgnoreCase);
                                isBackup = true;
                            }
                        }
                        catch
                        {
                            // Damaged restore metadata still leaves a viewable PNG.
                        }
                    }
                }

                result.Add(new WardrobeSkin
                {
                    File = path,
                    Name = name,
                    Slim = slim,
                    IsHd = texture.IsHd,
                    IsBackup = isBackup,
                    Bytes = bytes,
                    Texture = texture
                });
            }
            catch
            {
                // A damaged PNG or metadata file should not hide the rest of the wardrobe.
            }
        }
        result.Sort((a, b) =>
        {
            int byName = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            return byName != 0 ? byName : string.Compare(a.File, b.File, StringComparison.OrdinalIgnoreCase);
        });
        return result;
    }

    private string CleanName(string? name)
    {
        var chars = new char[(name ?? "").Length];
        int count = 0;
        foreach (char c in (name ?? "").Trim())
            chars[count++] = char.IsControl(c) ? ' ' : c;
        string cleaned = new string(chars, 0, count).Trim();
        if (cleaned.Length > MaxNameLength)
            cleaned = cleaned[..MaxNameLength].Trim();
        if (cleaned.Length == 0)
            cleaned = context.T("皮肤", "Skin", "皮膚");
        return cleaned;
    }

    private void WriteMetadata(string path, string name, bool slim)
    {
        string metadataPath = path + ".json";
        string json = new JsonObject
        {
            ["name"] = CleanName(name),
            ["slim"] = slim,
            ["model"] = slim ? "slim" : "classic"
        }.ToJsonString();
        string temp = metadataPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WriteDurable(temp, Utf8.GetBytes(json));
            File.Move(temp, metadataPath, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private void EnsureInFolder(string fullPath)
    {
        string folder = Folder;
        string prefix = folder.EndsWith(Path.DirectorySeparatorChar) ||
                        folder.EndsWith(Path.AltDirectorySeparatorChar)
            ? folder
            : folder + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!fullPath.StartsWith(prefix, comparison))
            throw new InvalidOperationException("The skin is outside the wardrobe.");
    }

    private static bool SamePath(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static void CollectPngs(string directory, List<string> files, int depth)
    {
        if (depth > 8)
            return;
        try
        {
            if (depth > 0 && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                return;
            foreach (string file in Directory.EnumerateFiles(directory)
                         .Where(path => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                        files.Add(Path.GetFullPath(file));
                }
                catch
                {
                    // Skip inaccessible entries.
                }
            }
            foreach (string child in Directory.EnumerateDirectories(directory)
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                CollectPngs(child, files, depth + 1);
            }
        }
        catch
        {
            // Skip unreadable directories.
        }
    }

    private static void WriteDurable(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes, 0, bytes.Length);
        file.Flush(flushToDisk: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup of temporary or removed files.
        }
    }

    private static bool TryBool(JsonNode? node, out bool value)
    {
        value = false;
        if (node is not JsonValue jsonValue)
            return false;
        if (jsonValue.TryGetValue<bool>(out value))
            return true;
        return bool.TryParse(jsonValue.ToString(), out value);
    }
}
