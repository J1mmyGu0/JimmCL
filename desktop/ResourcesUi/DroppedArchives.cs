using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.ResourcesUi;

internal enum DroppedArchiveError { Unsupported, Invalid, Unsafe, MultipleRoots, TooLarge }

internal static partial class DroppedFiles
{
    // Keep the InvalidDataException contract of the existing drop handler.
    // The UI can localize a reason without parsing exception text or paths.
    internal static DroppedArchiveError ArchiveError(Exception error) =>
        error.Data[nameof(DroppedArchiveError)] is DroppedArchiveError reason ? reason : DroppedArchiveError.Invalid;

    private static InvalidDataException ArchiveFailure(DroppedArchiveError reason)
    {
        var error = new InvalidDataException("Invalid archive: " + reason);
        error.Data[nameof(DroppedArchiveError)] = reason;
        return error;
    }

    internal static bool IgnoreArchiveEntry(string path) =>
        path.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("/__MACOSX/", StringComparison.OrdinalIgnoreCase) ||
        path[(path.LastIndexOf('/') + 1)..] is ".DS_Store" or "Thumbs.db" or "desktop.ini";

    private static bool ValidateArchiveEntries(ZipArchive zip, CancellationToken ct, bool classify = false)
    {
        const long maxUnpacked = 12L * 1024 * 1024 * 1024; // Same limit as Packs.Extract.
        if (zip.Entries.Count == 0) throw ArchiveFailure(DroppedArchiveError.Invalid);
        if (zip.Entries.Count > 100000) throw ArchiveFailure(DroppedArchiveError.TooLarge);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool zipOnly = false;
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.Length < 0 || entry.Length > maxUnpacked - total)
                throw ArchiveFailure(DroppedArchiveError.TooLarge);
            total += entry.Length;
            if (entry.IsEncrypted) throw ArchiveFailure(DroppedArchiveError.Invalid);
            string path = entry.FullName;
            if (!names.Add(path)) throw ArchiveFailure(DroppedArchiveError.Unsafe);
            int attributes = entry.ExternalAttributes;
            if ((attributes & (int)FileAttributes.ReparsePoint) != 0 ||
                (attributes >> 16 & 0xF000) is not (0 or 0x4000 or 0x8000) || path.Contains('\\'))
                throw ArchiveFailure(DroppedArchiveError.Unsafe);
            bool directory = path.EndsWith('/');
            if (directory) path = path[..^1];
            if (path.Length > 4096 || path.Count(c => c == '/') >= 80)
                throw ArchiveFailure(DroppedArchiveError.Unsafe);
            try
            {
                foreach (string segment in path.Split('/'))
                {
                    if (!ResourceFiles.ValidateSegmentAndCheckDeviceName(segment)) continue;
                    if (!classify || !(UnderAssets(path) || UnderAssets(path[(path.IndexOf('/') + 1)..])))
                        throw ArchiveFailure(DroppedArchiveError.Unsafe);
                    zipOnly = true;
                }
            }
            catch (InvalidDataException) { throw ArchiveFailure(DroppedArchiveError.Unsafe); }

            // Reject collisions regardless of entry order, including "a" beside "a/b".
            if (directory)
            {
                if (entry.Length != 0 || files.Contains(path)) throw ArchiveFailure(DroppedArchiveError.Unsafe);
                folders.Add(path);
            }
            else if (folders.Contains(path)) throw ArchiveFailure(DroppedArchiveError.Unsafe);
            else if (!files.Add(path))
            {
                if (!classify) throw ArchiveFailure(DroppedArchiveError.Unsafe);
                zipOnly = true;
            }
            for (int slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
            {
                string folder = path[..slash];
                if (files.Contains(folder)) throw ArchiveFailure(DroppedArchiveError.Unsafe);
                if (!folders.Add(folder)) break;
            }
        }
        return zipOnly;
    }

    // Inspect the same open archive again when installing. A changed source
    // must not be copied under a previously detected type or wrapper.
    internal static DroppedFile InspectArchive(string path, ZipArchive zip, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool zipOnly = ValidateArchiveEntries(zip, ct, classify: true);
        var file = ClassifyArchive(path, zip, ct);
        // Resource packs keep their ZIP entries, even when removing a wrapper.
        // Never allow case aliases or reserved device names on extraction.
        if (zipOnly && file.Kind is not (DroppedFileKind.ResourcePack or DroppedFileKind.MixedPack))
            throw ArchiveFailure(DroppedArchiveError.Unsafe);
        return file;
    }

    private static DroppedFile ClassifyArchive(string path, ZipArchive zip, CancellationToken ct)
    {
        try
        {
            var manifest = Packs.FindManifest(zip);
            if (manifest == null && path.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase))
                throw ArchiveFailure(DroppedArchiveError.Invalid);

            string? prefix = null, assetRoot = null;
            bool multipleAssetRoots = false;
            ZipArchiveEntry? metadata = null, world = null;
            bool shaders = false;
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                string key = entry.FullName;
                if (entry.Name == "" || IgnoreArchiveEntry(key)) continue;
                int slash = key.IndexOf('/');
                string outer = key[..(slash + 1)];
                string relative = key[(slash + 1)..];
                // Overrides belong to a recognized modpack, not another drop.
                if (manifest != null && manifest.FullName == manifest.Name &&
                    outer is "overrides/" or "client-overrides/" or "server-overrides/" or "minecraft/" or ".minecraft/") continue;

                // Look for actual files below assets/<namespace>/ even when the
                // metadata is missing. An arbitrary assets/logo.png is not enough.
                if (entry.Length > 0)
                {
                    string? candidate = UnderAssets(key) ? "" : UnderAssets(relative) ? outer : null;
                    if (candidate != null)
                    {
                        assetRoot ??= candidate;
                        multipleAssetRoots |= assetRoot != candidate;
                    }
                }

                string root;
                if (relative is "level.dat" or "pack.mcmeta" || Packs.IsManifestEntry(entry))
                {
                    root = outer;
                    if (relative == "level.dat") world = entry;
                    if (relative == "pack.mcmeta") metadata = entry;
                }
                else if (entry.Length > 0 && (outer == "shaders/" ||
                    (outer is not ("assets/" or "data/") && relative.StartsWith("shaders/", StringComparison.Ordinal))))
                {
                    shaders = true;
                    root = outer == "shaders/" ? "" : outer;
                }
                else continue;
                if (prefix != null && prefix != root) throw ArchiveFailure(DroppedArchiveError.MultipleRoots);
                prefix = root;
            }
            if (prefix == null && multipleAssetRoots) throw ArchiveFailure(DroppedArchiveError.MultipleRoots);
            prefix ??= assetRoot;
            if (prefix == null) throw ArchiveFailure(DroppedArchiveError.Unsupported);
            if (prefix.Length > 0)
            {
                // Removing a wrapper must never silently discard user files.
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.Name != "" && !entry.FullName.StartsWith(prefix, StringComparison.Ordinal) &&
                        !IgnoreArchiveEntry(entry.FullName)) throw ArchiveFailure(DroppedArchiveError.MultipleRoots);
                }
            }
            if (manifest != null)
            {
                try
                {
                    InspectPack(zip, false, ct);
                    return new(path, DroppedFileKind.Pack, [], Prefix: prefix);
                }
                catch (Exception ex) when (manifest.Name == "manifest.json" && assetRoot == prefix &&
                    path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase) &&
                    ex is InvalidDataException or InvalidOperationException or JsonException or ArgumentException)
                {
                    // Generic manifest.json files also occur in texture packs.
                }
            }
            if (world != null)
            {
                if (metadata != null || shaders) throw ArchiveFailure(DroppedArchiveError.MultipleRoots);
                // InstanceSaveStore.Import validates the NBT before publishing.
                if (world.Length is 0 or > 64 * 1024 * 1024) throw ArchiveFailure(DroppedArchiveError.Invalid);
                return new(path, DroppedFileKind.World, [], Prefix: prefix);
            }
            var rootMeta = ResourcePackVersions.ReadMetadata(metadata);
            var overlays = PackOverlays(rootMeta);
            bool assets = false, data = false;
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.Length == 0 || IgnoreArchiveEntry(entry.FullName) ||
                    !entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string file = entry.FullName[prefix.Length..];
                int slash = file.IndexOf('/');
                if (slash > 0 && overlays.Contains(file[..slash])) file = file[(slash + 1)..];
                assets |= file.StartsWith("assets/", StringComparison.OrdinalIgnoreCase);
                data |= file.StartsWith("data/", StringComparison.Ordinal);
            }
            var versions = assets || data ? new ResourcePackVersions(metadata == null, rootMeta) : null;
            // A missing or broken pack header cannot be used by the world's
            // data pack importer. Still offer the assets as a resource pack.
            if (data && versions?.Format == null)
            {
                if (!assets) throw ArchiveFailure(DroppedArchiveError.Invalid);
                data = false;
            }
            var kind = (assets, data, shaders) switch
            {
                (true, true, false) => DroppedFileKind.MixedPack,
                (true, false, false) => DroppedFileKind.ResourcePack,
                (false, true, false) => DroppedFileKind.DataPack,
                (false, false, true) => DroppedFileKind.ShaderPack,
                (false, false, false) => throw ArchiveFailure(DroppedArchiveError.Invalid),
                _ => throw ArchiveFailure(DroppedArchiveError.MultipleRoots)
            };
            return new(path, kind, [], Prefix: prefix, Versions: assets ? versions : null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException("Invalid archive metadata", ex);
        }
    }

    private static bool UnderAssets(string file) =>
        file.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) && file.IndexOf('/', 7) > 7;

    private static HashSet<string> PackOverlays(JsonObject? root)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (root?["overlays"] is JsonObject overlays && overlays["entries"] is JsonArray entries)
                foreach (var overlay in entries.OfType<JsonObject>())
                    if (overlay["directory"] is JsonValue value && value.TryGetValue<string>(out var directory))
                        result.Add(directory); // Only compared to a validated first path component.
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException)
        { /* Optional overlays can be malformed even when the base assets are fine. */ }
        return result;
    }
}
