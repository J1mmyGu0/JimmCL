using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.Clients;

internal sealed class LunarModEntry
{
    public string FullPath { get; init; } = "";
    public string FileName { get; init; } = "";
    public string EnabledName { get; init; } = "";
    public bool Enabled { get; init; }
    public string Title { get; init; } = "";
    public string Version { get; init; } = "";
    public string Authors { get; init; } = "";
    public string Description { get; init; } = "";
}

// Local Mod folder management ported from the original PageInstanceMod:
// jar/litemod files, .disabled/.old switching, search metadata, install, and
// deletion.
internal static class LunarMods
{
    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string ActiveName(string fileName)
    {
        if (fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".old", StringComparison.OrdinalIgnoreCase))
            return Path.GetFileNameWithoutExtension(fileName);
        return fileName;
    }

    public static bool IsModFile(string fileName)
    {
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension is ".jar" or ".litemod";
    }

    public static List<LunarModEntry> Read(string folder, CancellationToken ct = default)
    {
        var result = new List<LunarModEntry>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return result;
        foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles())
        {
            ct.ThrowIfCancellationRequested();
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            string activeName = ActiveName(file.Name);
            if (!IsModFile(activeName)) continue;
            bool enabled = string.Equals(file.Name, activeName, StringComparison.OrdinalIgnoreCase);
            string title = Path.GetFileNameWithoutExtension(activeName);
            string version = "";
            string authors = "";
            string description = "";
            TryReadMetadata(file.FullName, ref title, ref version, ref authors, ref description);
            result.Add(new LunarModEntry
            {
                FullPath = file.FullName,
                FileName = file.Name,
                EnabledName = activeName,
                Enabled = enabled,
                Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(activeName) : title,
                Version = version,
                Authors = authors,
                Description = description
            });
        }
        return result.OrderBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void TryReadMetadata(string path, ref string title, ref string version, ref string authors,
        ref string description)
    {
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(path);
            ZipArchiveEntry? entry = archive.GetEntry("fabric.mod.json") ??
                archive.GetEntry("quilt.mod.json") ??
                archive.GetEntry("mcmod.info") ??
                archive.GetEntry("litemod.json");
            if (entry is null || entry.Length > 1024 * 1024) return;
            string text;
            using (var reader = new StreamReader(entry.Open(), System.Text.Encoding.UTF8, true))
                text = reader.ReadToEnd();
            JsonNode? root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            if (root is JsonArray array) root = array.OfType<JsonNode>().FirstOrDefault();
            if (root is JsonObject rootObject && rootObject["modList"] is JsonArray modList)
                root = modList.OfType<JsonNode>().FirstOrDefault();
            if (root is not JsonObject obj) return;
            if (obj["quilt_loader"] is JsonObject quilt)
            {
                if (quilt["metadata"] is JsonObject metadata)
                {
                    string? name = metadata["name"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(name)) title = name;
                    string? descriptionText = metadata["description"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(descriptionText)) description = descriptionText;
                }
                string? quiltVersion = quilt["version"]?.ToString();
                if (!string.IsNullOrWhiteSpace(quiltVersion)) version = quiltVersion;
                return;
            }
            string? nameValue = obj["name"]?.ToString();
            if (!string.IsNullOrWhiteSpace(nameValue)) title = nameValue;
            string? versionValue = obj["version"]?.ToString();
            if (!string.IsNullOrWhiteSpace(versionValue)) version = versionValue;
            string? descriptionValue = obj["description"]?.ToString();
            if (!string.IsNullOrWhiteSpace(descriptionValue)) description = descriptionValue;
            if (obj["authors"] is JsonArray authorArray)
            {
                authors = string.Join(", ", authorArray.Select(ReadAuthor).Where(author => author.Length > 0));
            }
            else if (obj["authorList"] is JsonArray authorList)
            {
                authors = string.Join(", ", authorList.Select(ReadAuthor).Where(author => author.Length > 0));
            }
            else if (!string.IsNullOrWhiteSpace(obj["author"]?.ToString()))
            {
                authors = obj["author"]!.ToString();
            }
        }
        catch
        {
            // Unreadable or non-standard archives remain manageable by filename.
        }
    }

    private static string ReadAuthor(JsonNode? value)
    {
        if (value is null) return "";
        if (value is JsonObject obj)
            return obj["name"]?.ToString() ?? obj["value"]?.ToString() ?? "";
        return value.ToString();
    }

    public static void SetEnabled(LunarModEntry mod, bool enabled)
    {
        if (mod.Enabled == enabled) return;
        string folder = Path.GetDirectoryName(mod.FullPath) ?? throw new IOException("Mod folder is missing.");
        if (enabled)
        {
            string target = Path.Combine(folder, mod.EnabledName);
            if (File.Exists(target))
                throw new IOException("Both enabled and disabled versions of this Mod exist: " + mod.EnabledName);
            if (!File.Exists(mod.FullPath))
                throw new FileNotFoundException("The Mod file no longer exists.", mod.FullPath);
            File.Move(mod.FullPath, target);
        }
        else
        {
            string target = File.Exists(mod.FullPath + ".old") ? mod.FullPath + ".old" : mod.FullPath + ".disabled";
            if (File.Exists(target))
                throw new IOException("Target file already exists: " + Path.GetFileName(target));
            if (!File.Exists(mod.FullPath))
                throw new FileNotFoundException("The Mod file no longer exists.", mod.FullPath);
            File.Move(mod.FullPath, target);
        }
    }

    public static void Delete(LunarModEntry mod)
    {
        string folder = Path.GetDirectoryName(mod.FullPath) ?? throw new IOException("Mod folder is missing.");
        var paths = new List<string>();
        if (mod.Enabled)
        {
            paths.Add(mod.FullPath);
            paths.Add(mod.FullPath + (File.Exists(mod.FullPath + ".old") ? ".old" : ".disabled"));
        }
        else
        {
            paths.Add(mod.FullPath);
            paths.Add(Path.Combine(folder, mod.EnabledName));
        }
        foreach (string path in paths.Distinct(
                     OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    public static string Install(string source, string folder)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("The Mod file no longer exists.", source);
        string leaf = Path.GetFileName(source);
        string activeName = ActiveName(leaf);
        if (!IsModFile(activeName)) throw new InvalidDataException("The selected file is not a Mod file.");
        if (activeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            activeName.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
            throw new InvalidDataException("Invalid Mod file name.");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, activeName);
        string fullSource = Path.GetFullPath(source);
        string fullTarget = Path.GetFullPath(target);
        if (string.Equals(fullSource, fullTarget, PathComparison)) return target;
        string temp = Path.Combine(folder, ".jimmcl-" + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            File.Copy(fullSource, temp, true);
            File.Move(temp, fullTarget, true);
            return fullTarget;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }
}
