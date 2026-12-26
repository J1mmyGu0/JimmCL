using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop.ResourcesUi;

internal sealed record PackExport(string Name, string Version, string[] Folders, bool IncludeSettings, bool IncludeWorlds, bool Offline);

internal sealed class Packs(DesktopContext context, Catalog catalog)
{
    private static readonly string[] ExportFolders = ["mods", "resourcepacks", "shaderpacks", "datapacks"];
    private static readonly string[] PackFolders = ["mods", "resourcepacks", "shaderpacks", "datapacks", "config", "defaultconfigs",
        "kubejs", "scripts", "resources", "global_packs", "openloader", "patchouli_books", "globalresources", "texturepacks",
        "fancymenu", "fml", "journeymap", "backupsync", "paxi", "structures", "servers", "saves", "emotes", "vconfig"];
    private static readonly string[] PackFiles = ["options.txt", "optionsof.txt", "optionsshaders.txt", "servers.dat", "icon.png"];
    private const long MaxUnpacked = 12L * 1024 * 1024 * 1024;

    private static string SafeName(string stem)
    {
        var cleaned = Regex.Replace(stem.Trim(), @"[^\p{L}\p{M}\p{N} ._+-]", "_").Trim(' ', '.');
        return Leaf((cleaned.Length == 0 ? "Minecraft" : cleaned[..Math.Min(80, cleaned.Length)]).TrimEnd(' ', '.'));
    }

    private static string UnusedName(string parent, string name, string suffix = "")
    {
        name = SafeName(name);
        for (int i = 1; i < 10000; i++)
        {
            string candidate = (i == 1 ? name : $"{name} ({i})") + suffix;
            string path = Resolve(parent, candidate);
            if (!Directory.Exists(path) && !File.Exists(path)) return candidate;
        }
        throw new IOException(parent);
    }

    private static string PackPath(string folder, string relative)
    {
        var normalized = relative.Replace('\\', '/');
        string top = normalized.Split('/')[0];
        if (!(normalized.Contains('/') ? PackFolders : PackFiles).Contains(top, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Unsupported pack path: " + relative);
        return Resolve(folder, normalized);
    }

    private static async Task Extract(ZipArchive zip, string prefix, string staging, bool world, bool replace, CancellationToken ct)
    {
        long total = 0;
        if (zip.Entries.Count > 100000) throw new InvalidDataException("Too many files");
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.Name.Length == 0 || !entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000) throw new InvalidDataException("Symlink in archive");
            var relative = entry.FullName[prefix.Length..];
            if (relative.StartsWith("__MACOSX/", StringComparison.Ordinal) || relative.EndsWith(".DS_Store", IgnoreCase)) continue;
            if (entry.Length > MaxUnpacked - total) throw new InvalidDataException(entry.FullName);
            total += entry.Length;
            string target = world ? Resolve(staging, relative) : PackPath(staging, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var input = entry.Open();
            await using var output = new FileStream(target, replace ? FileMode.Create : FileMode.CreateNew, FileAccess.Write);
            await input.CopyToAsync(output, ct).ConfigureAwait(false);
            if (output.Length != entry.Length) throw new InvalidDataException(entry.FullName);
        }
    }

    public static async Task<string> InstallWorld(string archive, string instance, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(archive);
        var roots = zip.Entries.Where(e => e.Name == "level.dat").OrderBy(e => e.FullName.Length).ToList();
        if (roots.Count == 0) throw new InvalidDataException("Missing level.dat");
        string prefix = roots[0].FullName[..^"level.dat".Length];
        if (roots.Skip(1).Any(e => !e.FullName.StartsWith(prefix, StringComparison.Ordinal)))
            throw new InvalidDataException("Multiple worlds in archive");
        string saves = DirectoryFor(instance, "saves");
        string stem = prefix.Length == 0 ? Path.GetFileNameWithoutExtension(archive) : Path.GetFileName(prefix.TrimEnd('/'));
        string name = UnusedName(saves, stem);
        var temp = TempIn(saves);
        Directory.CreateDirectory(temp);
        try
        {
            await Extract(zip, prefix, temp, true, false, ct);
            ct.ThrowIfCancellationRequested();
            string installed = Resolve(saves, name);
            Directory.Move(temp, installed);
            return installed;
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    public async Task Install(string archive, CancellationToken ct)
        => await Install(archive, false, ct);

    private async Task Install(string archive, bool nested, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(archive);
        string[] types = ["mcbbs.packmeta", "mmc-pack.json", "modrinth.index.json", "manifest.json",
            "modpack.json", "modpack.zip", "modpack.mrpack"];
        var manifest = zip.Entries.Where(e => e.FullName.Count(ch => ch == '/') <= 1 && types.Contains(e.Name))
            .OrderBy(e => e.FullName != e.Name).ThenBy(e => Array.IndexOf(types, e.Name)).FirstOrDefault()
            ?? throw new InvalidDataException(context.T("找不到整合包清单", "Missing pack manifest", "找不到整合包清單"));
        if (manifest.Name is "modpack.zip" or "modpack.mrpack")
        {
            if (nested || manifest.Length > MaxUnpacked) throw new InvalidDataException(manifest.Name);
            string temp = TempIn(Path.GetTempPath());
            try
            {
                await using (var input = manifest.Open())
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                    await input.CopyToAsync(output, ct);
                await Install(temp, true, ct);
            }
            finally { File.Delete(temp); }
            return;
        }
        var raw = JsonNode.Parse(ReadText(manifest, 32 * 1024 * 1024)) ?? throw new InvalidDataException(archive);
        var basePath = manifest.FullName[..^manifest.Name.Length];
        bool modrinth = manifest.Name == "modrinth.index.json";
        bool curse = manifest.Name == "manifest.json" && raw["addons"] == null;
        string mc = "", loader = "", version = "", overrides = "overrides";
        string title = raw.Field("name");
        if (manifest.Name == "mmc-pack.json")
        {
            if (zip.GetEntry(basePath + "instance.cfg") is { } cfg)
                title = Regex.Match(ReadText(cfg), @"(?m)^name=(.+)$").Groups[1].Value.Trim();
            overrides = zip.Entries.Any(entry => entry.FullName.StartsWith(basePath + "minecraft/", StringComparison.Ordinal))
                ? "minecraft" : ".minecraft";
            foreach (var component in raw["components"].Rows())
            {
                string uid = component.Field("uid");
                if (uid == "net.minecraft") { mc = component.Field("version"); continue; }
                string platform = uid switch
                {
                    "net.minecraftforge" => "forge", "net.neoforged" => "neoforge",
                    "net.fabricmc.fabric-loader" => "fabric", "org.quiltmc.quilt-loader" => "quilt", _ => ""
                };
                if (platform.Length == 0) continue;
                loader = platform;
                version = component.Field("version");
            }
        }
        else if (manifest.Name == "modpack.json")
        {
            overrides = "minecraft";
            mc = raw.Field("gameVersion");
        }
        else if (manifest.Name == "mcbbs.packmeta" || raw["addons"] != null)
        {
            foreach (var addon in raw["addons"].Rows())
            {
                var key = addon.Field("id");
                if (key == "game") mc = addon.Field("version");
                else if (key is "fabric" or "forge" or "neoforge" or "quilt")
                {
                    loader = key;
                    version = addon.Field("version");
                }
                else throw new InvalidDataException("Unsupported add-on: " + key);
            }
        }
        else if (modrinth)
        {
            if (raw.Field("game") != "minecraft" || raw.Number("formatVersion") != 1) throw new InvalidDataException(manifest.Name);
            mc = raw["dependencies"].Field("minecraft");
            foreach (var (key, value) in raw["dependencies"]!.AsObject())
            {
                if (key == "minecraft") continue;
                loader = key switch
                {
                    "fabric-loader" => "fabric", "quilt-loader" => "quilt", "forge" => "forge", "neoforge" => "neoforge",
                    _ => throw new InvalidDataException("Unsupported loader: " + key)
                };
                version = value?.ToString() ?? "";
            }
        }
        else
        {
            if (raw.Field("manifestType") != "minecraftModpack") throw new InvalidDataException(manifest.Name);
            if (raw.Field("overrides").Length > 0) overrides = Leaf(raw.Field("overrides"));
            mc = raw["minecraft"].Field("version");
            var loaders = raw["minecraft"]?["modLoaders"].Rows() ?? [];
            var requested = loaders.OrderByDescending(l => l.Field("primary").Equals("true", IgnoreCase)).FirstOrDefault().Field("id");
            if (requested.Length > 0)
            {
                var parts = requested.Split('-', 2);
                if (parts.Length != 2) throw new InvalidDataException(requested);
                loader = parts[0].ToLowerInvariant();
                version = parts[1];
            }
        }
        if (!Regex.IsMatch(mc, @"\A[A-Za-z0-9_. +\-]{1,96}\z") || (loader.Length != 0 &&
            (loader is not ("fabric" or "quilt" or "forge" or "neoforge") || !Regex.IsMatch(version, @"\A[A-Za-z0-9_.+\-]{1,96}\z"))))
            throw new InvalidDataException("Invalid Minecraft dependencies");
        string versions = DirectoryFor(context.Root, "versions");
        string name = UnusedName(versions, title.Length == 0 ? Path.GetFileNameWithoutExtension(archive) : title);
        JsonNode[] items = modrinth || curse ? raw["files"].Rows().ToArray() : [];
        if (items.Length > 10000) throw new InvalidDataException(manifest.Name);
        string description = context.T("仅安装可信来源的整合包。将创建独立实例", "Install packs from trusted sources only. Create isolated instance",
            "只安裝可信來源的整合包。將建立獨立實例");
        if (!await context.ConfirmAsync($"{description}\n{name} · Minecraft {mc}  {loader} {version}\n{items.Length} files")) return;
        var staging = TempIn(versions);
        Directory.CreateDirectory(staging);
        try
        {
            int i = 0;
            long downloadSize = 0;
            var downloads = items.Where(item => modrinth
                ? item["env"].Field("client") is not ("unsupported" or "optional")
                : !item.Field("required").Equals("false", IgnoreCase)).ToArray();
            var transfer = context.Window.TaskProgress();
            transfer.BeginBatch(downloads.Length);
            foreach (var item in downloads)
            {
                ct.ThrowIfCancellationRequested();
                transfer.Report($"{name} · {++i}/{downloads.Length}");
                ResourceFile file;
                string relative;
                if (modrinth)
                {
                    relative = item.Field("path");
                    string hash = item["hashes"].Field("sha512");
                    if (hash.Length == 0) hash = item["hashes"].Field("sha1");
                    string url = item["downloads"].Strings().FirstOrDefault(IsPackSource) ?? throw new InvalidDataException(relative);
                    file = new("", "", Path.GetFileName(relative), url, item.Number("fileSize"), hash, [], [], "", "", []);
                }
                else
                {
                    file = await catalog.CurseFileAsync(item.Field("projectID"), item.Field("fileID"), ct);
                    string assetFolder = IsMod(file.Name) && !file.Name.EndsWith(".zip", IgnoreCase) ? "mods" : "resourcepacks";
                    relative = assetFolder + "/" + Leaf(file.Name);
                }
                if (file.Size > MaxUnpacked - downloadSize) throw new InvalidDataException(relative);
                string dest = PackPath(staging, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                await Fetch(context.Http, file, dest, ct, transfer);
                downloadSize += new FileInfo(dest).Length;
                if (downloadSize > MaxUnpacked) throw new InvalidDataException(relative);
                if (relative.StartsWith("mods/", IgnoreCase)) VerifyArchive(dest, Kind.Mod);
                transfer.CompleteFile();
            }
            transfer.BeginBatch(0);
            await Extract(zip, basePath + overrides + "/", staging, false, true, ct);
            if (modrinth) await Extract(zip, basePath + "client-overrides/", staging, false, true, ct);

            string parent = mc;
            if (loader.Length == 0) await context.InstallAsync(mc, ct);
            else parent = await context.InstallLoaderAsync(mc, loader, version, ct);
            ct.ThrowIfCancellationRequested();
            await File.WriteAllTextAsync(Path.Combine(staging, name + ".json"),
                JsonSerializer.Serialize(new { id = name, inheritsFrom = parent, type = "release" }), ct);
            string destination = Resolve(versions, name);
            Directory.Move(staging, destination);
            context.SelectVersion(name, isolate: true);
            context.Status(destination, HintKind.Green);
            context.Refresh();
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    private static bool IsPackSource(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host is "cdn.modrinth.com" or "github.com" or "raw.githubusercontent.com" or "gitlab.com" or "edge.forgecdn.net" or "mediafilez.forgecdn.net";

    // Only the selected game resources are eligible. Even for local backups, keep
    // launcher account/configuration folders outside the export tree.
    public async Task Export(string destination, PackExport options, CancellationToken ct)
    {
        var (game, loader, version) = Profile(context);
        string instance = context.Instance;
        var name = SafeName(options.Name);
        if (game.Length == 0 || string.IsNullOrWhiteSpace(options.Version))
            throw new InvalidOperationException(context.T("请先选择游戏实例并填写整合包版本", "Choose an instance and enter a pack version", "請先選擇遊戲實例並填寫整合包版本"));
        var dependencies = new Dictionary<string, string> { ["minecraft"] = Leaf(game) };
        string key = loader.ToLowerInvariant() switch
        {
            "fabric" => "fabric-loader", "quilt" => "quilt-loader", "forge" => "forge", "neoforge" => "neoforge", _ => ""
        };
        if (key.Length > 0)
        {
            if (version.Length == 0) throw new InvalidDataException("Cannot identify installed loader version");
            dependencies[key] = version;
        }
        var files = new List<(string Source, string Entry, string Hash)>();
        foreach (var folder in ExportFolders.Intersect(options.Folders))
        {
            string directory = Resolve(instance, folder);
            if (!Directory.Exists(directory)) continue;
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles())
            {
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || !IsMod(file.Name)) continue;
                string hash = options.Offline ? "" : await Sha1(file.FullName, ct);
                files.Add((file.FullName, $"{folder}/{Leaf(file.Name)}", hash));
            }
        }
        if (options.IncludeSettings)
        {
            foreach (string option in new[] { "options.txt", "optionsof.txt", "optionsshaders.txt" })
            {
                string pathToOption = Resolve(instance, option);
                if (File.Exists(pathToOption)) files.Add((pathToOption, option, ""));
            }
        }
        if (options.IncludeWorlds && Directory.Exists(Resolve(instance, "saves")))
        {
            var enumeration = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 30
            };
            foreach (var world in new DirectoryInfo(Resolve(instance, "saves")).EnumerateDirectories())
            {
                if (world.Attributes.HasFlag(FileAttributes.ReparsePoint) || !File.Exists(Path.Combine(world.FullName, "level.dat"))) continue;
                foreach (var file in world.EnumerateFiles("*", enumeration))
                {
                    ct.ThrowIfCancellationRequested();
                    if (file.Name == "session.lock") continue;
                    string relative = Path.GetRelativePath(instance, file.FullName).Replace('\\', '/');
                    files.Add((Resolve(instance, relative), relative, ""));
                }
            }
        }
        var links = options.Offline ? new Dictionary<string, string>() :
            await catalog.HostedFiles(files.Where(x => x.Hash.Length != 0).Select(x => x.Hash), ct);
        var downloads = new List<object>();
        var bundled = new List<(string Source, string Entry)>();
        foreach (var file in files)
        {
            if (links.TryGetValue(file.Hash, out string? url))
            {
                downloads.Add(new { path = file.Entry, hashes = new { sha1 = file.Hash },
                    downloads = new[] { url }, fileSize = new FileInfo(file.Source).Length });
            }
            else bundled.Add((file.Source, "overrides/" + file.Entry));
        }
        string path = Resolve(destination, UnusedName(destination, name, ".mrpack"));
        var message = context.T($"整合包内含 {bundled.Count} 个文件，另有 {downloads.Count} 项需下载。分享前请核对分发许可。",
            $"Bundle {bundled.Count} files and link {downloads.Count} downloads. Check redistribution rights before sharing.",
            $"整合包內含 {bundled.Count} 個檔案，另有 {downloads.Count} 項需下載。分享前請核對散佈許可。");
        if (options.IncludeWorlds) message += "\n" + context.T("已选择世界存档，包含玩家数据。", "World saves include player data.", "已選擇世界存檔，包含玩家資料。");
        if (!await context.ConfirmAsync($"{message}\n{path}")) return;
        string tmp = TempIn(destination);
        try
        {
            using (var archive = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var index = archive.CreateEntry("modrinth.index.json");
                await using (var stream = index.Open())
                    await JsonSerializer.SerializeAsync(stream, new
                    {
                        formatVersion = 1, game = "minecraft", versionId = options.Version.Trim(), name, files = downloads, dependencies
                    }, cancellationToken: ct);
                foreach (var file in bundled)
                {
                    ct.ThrowIfCancellationRequested();
                    context.Status(file.Entry);
                    var item = archive.CreateEntry(file.Entry, CompressionLevel.NoCompression);
                    await using var input = File.OpenRead(file.Source);
                    await using var output = item.Open();
                    await input.CopyToAsync(output, ct);
                }
            }
            File.Move(tmp, path);
            context.Status(path, HintKind.Green);
        }
        finally { File.Delete(tmp); }
    }
}
