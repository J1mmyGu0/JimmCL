// Offline equivalent of PCL-CE's LocalCompPageSupport favorites and sharing.
// No account identifier, absolute file path or archive content leaves the machine.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.ResourcesUi;

internal sealed class DataPackLibrary(string data)
{
    private sealed record Entry(bool Favorite, string? Url, string? Author, string? Version, string? Project,
        long Size, long Modified);
    private static readonly object Gate = new();
    string FilePath => ResourceFiles.Resolve(data, "datapack-library.json");

    // Never turn a link embedded in a ZIP into an arbitrary external command,
    // signed download URL, private host or link containing account information.
    internal static string? ProjectUrl(string? raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || !WebPolicy.IsHttps(uri) ||
            !uri.IsDefaultPort || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "") return null;
        var prefix = uri.Host switch
        {
            "modrinth.com" => "/(?:datapack|mod)/",
            "www.curseforge.com" or "curseforge.com" => "/minecraft/(?:data-packs|mc-mods)/",
            "www.planetminecraft.com" or "planetminecraft.com" => "/data-pack/",
            "github.com" => "/[A-Za-z0-9-]+/",
            _ => null
        };
        return prefix != null && Regex.IsMatch(uri.AbsolutePath, @"\A" + prefix + @"[a-zA-Z0-9_-][a-zA-Z0-9._-]{0,149}/?\z")
            ? uri.AbsoluteUri : null;
    }

    static string Key(string folder, string activeName)
    {
        var path = Path.Combine(folder, activeName);
        if (OperatingSystem.IsWindows()) path = path.ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
    }

    Dictionary<string, Entry> Read()
    {
        if (!File.Exists(FilePath)) return [];
        if (new FileInfo(FilePath).Length > 8 * 1024 * 1024) throw new InvalidDataException();
        return JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllBytes(FilePath)) ?? [];
    }

    void Write(Dictionary<string, Entry> entries)
    {
        string temp = ResourceFiles.TempIn(data);
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(entries));
            File.Move(temp, FilePath, true);
        }
        finally { File.Delete(temp); }
    }

    internal void Attach(string folder, IEnumerable<LocalMod> files)
    {
        lock (Gate)
        {
            var entries = Read();
            foreach (var item in files)
            {
                if (!entries.TryGetValue(Key(folder, item.ActiveName), out var entry) || entry == null ||
                    item.PackSize != entry.Size || item.PackModified.Ticks != entry.Modified) continue;
                item.PackFavorite = entry.Favorite;
                item.PackUrl = ProjectUrl(entry.Url) ?? item.PackUrl;
                item.PackAuthor = entry.Author ?? item.PackAuthor;
                item.PackRelease = entry.Version ?? item.PackRelease;
                item.PackProject = entry.Project ?? item.PackProject;
            }
        }
    }

    internal void Favorites(string folder, LocalMod[] files, bool favorite)
    {
        lock (Gate)
        {
            var entries = Read();
            foreach (var item in files)
            {
                string key = Key(folder, item.ActiveName);
                if (!favorite && item.PackUrl == null) entries.Remove(key);
                else entries[key] = new(favorite, item.PackUrl, item.PackAuthor, item.PackRelease, item.PackProject,
                    item.PackSize, item.PackModified.Ticks);
            }
            Write(entries);
            foreach (var item in files) item.PackFavorite = favorite;
        }
    }

    internal void Remember(string folder, string name, Project project, ResourceFile file)
    {
        if (ProjectUrl(project.Url) is not { } url) return;
        lock (Gate)
        {
            var info = new FileInfo(ResourceFiles.Resolve(folder, ResourceFiles.Leaf(name)));
            var entries = Read();
            entries[Key(folder, name)] = new(false, url, project.Author, file.Version, project.Id, info.Length, info.LastWriteTimeUtc.Ticks);
            Write(entries);
        }
    }

    internal static string Links(IEnumerable<LocalMod> files) => string.Join(Environment.NewLine,
        files.Select(x => ProjectUrl(x.PackUrl)).OfType<string>().Distinct(StringComparer.Ordinal));
}
