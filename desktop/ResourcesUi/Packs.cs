using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop.ResourcesUi;

internal sealed record PackExport(string Name, string Version, string[] Folders, bool IncludeSettings, bool IncludeWorlds,
    bool Offline, IReadOnlySet<string>? Selection = null, bool IncludeLauncher = false, bool IncludeCustom = false,
    bool DiffOnly = false);

internal sealed class Packs(DesktopContext context, Catalog catalog)
{
    private static readonly string[] ExportFolders = ["mods", "resourcepacks", "shaderpacks", "datapacks"];
    private static readonly string[] PackFolders = ["mods", "resourcepacks", "shaderpacks", "datapacks", "config", "defaultconfigs",
        "kubejs", "scripts", "resources", "global_packs", "openloader", "patchouli_books", "globalresources", "texturepacks",
        "fancymenu", "fml", "journeymap", "backupsync", "paxi", "structures", "servers", "saves", "emotes", "vconfig"];
    private static readonly string[] PackFiles = ["options.txt", "optionsof.txt", "optionsshaders.txt", "servers.dat", "icon.png"];
    private const long MaxUnpacked = 12L * 1024 * 1024 * 1024;

    internal static string SafeName(string stem)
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
        // Keep a per-archive staging folder until the pack is installed so interrupted
        // parallel downloads can resume from their partial files on the next attempt.
        var archiveInfo = new FileInfo(archive);
        string stamp = $"{archiveInfo.FullName}|{archiveInfo.Length}|{archiveInfo.LastWriteTimeUtc.Ticks}";
        string stagingKey = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(stamp)))[..16];
        string staging = Resolve(versions, ".jimmcl-pack-" + stagingKey);
        Directory.CreateDirectory(staging);
        long declaredSize = 0;
            var downloads = items.Where(item => modrinth
                ? item["env"].Field("client") is not ("unsupported" or "optional")
                : !item.Field("required").Equals("false", IgnoreCase)).ToArray();
            var jobs = new List<(ResourceFile File, string Relative)>();
            foreach (var item in downloads)
            {
                string relative;
                ResourceFile file;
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
                if (file.Size > MaxUnpacked - declaredSize) throw new InvalidDataException(relative);
                declaredSize += file.Size;
                _ = PackPath(staging, relative); // validate the relative path before starting workers
                jobs.Add((file, relative));
            }
            var transfer = context.Window.TaskProgress();
            transfer.BeginBatch(jobs.Count);
            int completed = 0;
            long downloadSize = 0;
            await ForEachParallelAsync(jobs, ResourceParallelism, async (job, _, token) =>
            {
                token.ThrowIfCancellationRequested();
                string dest = PackPath(staging, job.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                await Fetch(context.Http, job.File, dest, token, transfer);
                long actual = new FileInfo(dest).Length;
                if (Interlocked.Add(ref downloadSize, actual) > MaxUnpacked) throw new InvalidDataException(job.Relative);
                if (job.Relative.StartsWith("mods/", IgnoreCase)) VerifyArchive(dest, Kind.Mod);
                int done = Interlocked.Increment(ref completed);
                transfer.Report($"{name} · {done}/{jobs.Count}");
                transfer.CompleteFile();
            }, ct);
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

    private static bool IsPackSource(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host is "cdn.modrinth.com" or "github.com" or "raw.githubusercontent.com" or "gitlab.com" or "edge.forgecdn.net" or "mediafilez.forgecdn.net";

    // Only the selected game resources are eligible. Even for local backups, keep
    // launcher account/configuration folders outside the export tree.
    public async Task Export(string destination, PackExport options, CancellationToken ct, string? filename = null)
    {
        var (game, loader, version) = Profile(context);
        string instance = context.Instance;
        string javaPath = context.UsesIsolation(context.Version) ? context.For(context.Version).JavaPath : "";
        var name = options.Name.Trim();
        if (options.IncludeLauncher && (filename == null || !filename.EndsWith(".zip", IgnoreCase) || !ExportLauncher.Available))
            throw new InvalidOperationException(context.T("打包启动器需要使用 JimmCL Windows 单文件版并保存为 .zip。可取消勾选启动器后继续。",
                "Bundling requires the single-file JimmCL Windows build and .zip. Uncheck the launcher to continue.",
                "打包啟動器需要使用 JimmCL Windows 單檔版並儲存為 .zip。可取消勾選啟動器後繼續。"));
        if (filename != null && Path.GetExtension(filename).ToLowerInvariant() is not (".zip" or ".mrpack"))
            throw new InvalidDataException(context.T("请保留文件扩展名", "Keep the file extension", "請保留檔案副檔名") + " .mrpack / .zip");
        string path = Resolve(destination, filename == null ? UnusedName(destination, name, ".mrpack") : Leaf(filename));
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException(context.T("文件已存在", "File exists", "檔案已存在") + " · " + path);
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
        var transfer = context.Window.TaskProgress();
        transfer.Report(context.T("正在检查导出内容", "Checking contents", "正在檢查匯出內容"));
        var files = new List<(string Entry, string Hash, long Size)>();
        var legacyFolders = ExportFolders.Intersect(options.Folders).ToHashSet();
        bool Selected(PackItem item) => options.Selection?.Contains(item.Key) ?? (item.Section switch
        {
            PackSection.Game or PackSection.OptiFine => options.IncludeSettings,
            PackSection.Worlds => options.IncludeWorlds,
            _ => item.Hosted && legacyFolders.Contains(item.Key.Split('/')[0])
        });
        // Re-enumerate at export time. Neither a preset nor stale UI state can supply
        // arbitrary paths. Large worlds must not stall the window's animation clock.
        var (items, digests) = await Task.Run(async () =>
        {
            var selection = PackItem.Scan(instance, javaPath).Where(Selected).ToArray();
            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var item in selection)
            {
                if (item.Section == PackSection.ShaderSettings && !selection.Any(p => p.Section == PackSection.Shaders && p.Key + ".txt" == item.Key))
                    continue;
                foreach (var entry in item.Paths(instance, ct))
                {
                    ct.ThrowIfCancellationRequested();
                    string source = Resolve(instance, entry);
                    long size = new FileInfo(source).Length;
                    if (!await ExportLauncher.SafeContent(source, item.Section, size, ct)) continue;
                    if (files.Count >= 99999 || size > MaxUnpacked - total || entry.EndsWith(".txt", IgnoreCase) && size > 4194304)
                        throw new InvalidDataException(context.T("导出内容过多。", "Pack is too large.", "匯出內容過多。"));
                    total += size;
                    string digest = await Sha1(source, ct);
                    hashes[entry] = digest;
                    string hash = !options.Offline && item.Hosted ? digest : "";
                    files.Add((entry, hash, size));
                }
            }
            return (selection, hashes);
        }, ct);
        var allFiles = files.ToList();
        string baselinePath = Path.Combine(context.Data, "export-baseline", SafeName(context.Version) + ".json");
        int skippedDiff = 0;
        if (options.DiffOnly)
        {
            var baseline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(baselinePath) && JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(baselinePath, ct)) is { } loaded)
                    foreach (var pair in loaded) baseline[pair.Key] = pair.Value;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            files = allFiles.Where(f => !baseline.TryGetValue(f.Entry, out string? old) ||
                old != $"{f.Size}:{digests.GetValueOrDefault(f.Entry, "")}").ToList();
            skippedDiff = allFiles.Count - files.Count;
        }
        Dictionary<string, string>? baselineSnapshot = allFiles.Count == 0 ? null :
            allFiles.ToDictionary(f => f.Entry, f => $"{f.Size}:{digests.GetValueOrDefault(f.Entry, "")}", StringComparer.OrdinalIgnoreCase);
        var links = options.Offline ? new Dictionary<string, string>() :
            await catalog.HostedFiles(files.Where(x => x.Hash.Length != 0).Select(x => x.Hash), ct);
        var downloads = new List<object>();
        var bundled = new List<(string Entry, long Size)>();
        foreach (var file in files)
        {
            if (links.TryGetValue(file.Hash, out string? url))
            {
                await using var source = File.OpenRead(Resolve(instance, file.Entry));
                string sha512 = Convert.ToHexString(await System.Security.Cryptography.SHA512.HashDataAsync(source, ct)).ToLowerInvariant();
                downloads.Add(new { path = file.Entry, hashes = new { sha1 = file.Hash, sha512 },
                    downloads = new[] { url }, fileSize = file.Size });
            }
            else bundled.Add((file.Entry, file.Size));
        }
        var message = context.T($"整合包内含 {bundled.Count} 个文件，另有 {downloads.Count} 项需下载。分享前请核对分发许可。",
            $"Bundle {bundled.Count} files and link {downloads.Count} downloads. Check redistribution rights before sharing.",
            $"整合包內含 {bundled.Count} 個檔案，另有 {downloads.Count} 項需下載。分享前請核對散佈許可。");
        if (options.DiffOnly)
            message += "\n" + context.T($"只导出差异文件：导出 {files.Count} 个，跳过 {skippedDiff} 个未变化文件。",
                $"Diff-only export: {files.Count} changed files, {skippedDiff} unchanged skipped.",
                $"只匯出差異檔案：匯出 {files.Count} 個，略過 {skippedDiff} 個未變更檔案。");
        if (items.Any(i => i.Section == PackSection.Worlds))
            message += "\n" + context.T("已选择世界存档，可能包含玩家数据。", "World saves may include player data.", "已選擇世界存檔，可能包含玩家資料。");
        if (options.IncludeCustom || items.Any(i => i.Section is PackSection.Screenshots or PackSection.Personal or PackSection.Servers or PackSection.Maps))
            message += "\n" + context.T("已选择个人内容，请在分享前检查隐私。","Review personal content before sharing.","已選擇個人內容，請於分享前檢查隱私。");
        if (!await context.ConfirmAsync($"{message}\n{path}")) return;
        string tmp = TempIn(destination);
        transfer.BeginBatch(bundled.Count);
        transfer.Report(context.T("生成压缩包", "Creating archive", "建立壓縮檔") + " · " + name);
        try
        {
            await Task.Run(async () =>
            {
                using var archive = ZipFile.Open(tmp, ZipArchiveMode.Create);
                var index = archive.CreateEntry("modrinth.index.json");
                await using (var stream = index.Open())
                    await JsonSerializer.SerializeAsync(stream, new
                    {
                        formatVersion = 1, game = "minecraft", versionId = options.Version.Trim(), name, files = downloads, dependencies
                    }, cancellationToken: ct);
                foreach (var file in bundled)
                {
                    ct.ThrowIfCancellationRequested();
                    var item = archive.CreateEntry("overrides/" + file.Entry, CompressionLevel.NoCompression);
                    await using var input = File.OpenRead(Resolve(instance, file.Entry));
                    if (input.Length != file.Size) throw new IOException(context.T("文件已更改", "File changed", "檔案已變更") + " · " + file.Entry);
                    await using var output = item.Open();
                    if (file.Entry is "options.txt" or "optionsof.txt" or "optionsshaders.txt" or "command_history.txt" ||
                        file.Entry.StartsWith("configureddefaults/", IgnoreCase) ||
                        file.Entry.StartsWith("shaderpacks/", IgnoreCase) && file.Entry.EndsWith(".txt", IgnoreCase))
                    {
                        using var reader = new StreamReader(input);
                        await using var writer = new StreamWriter(output);
                        while (await reader.ReadLineAsync(ct) is { } line)
                            if (!ExportLauncher.PrivateText(line) && (file.Entry != "command_history.txt" ||
                                Regex.IsMatch(line, @"^/(?:minecraft:)?(?:gamemode|difficulty|weather|time|gamerule|seed|help|spawnpoint|setworldspawn|tp)(?: [\w ~.^-]+)?$", RegexOptions.IgnoreCase)))
                                await writer.WriteLineAsync(line.AsMemory(), ct);
                    }
                    else await input.CopyToAsync(output, ct);
                    transfer.CompleteFile();
                }
            }, ct);
            ct.ThrowIfCancellationRequested();
            if (options.IncludeLauncher)
            {
                string outer = TempIn(destination);
                try
                {
                    await using var host = ExportLauncher.OpenCurrent();
                    await using var pack = File.OpenRead(tmp);
                    await ExportLauncher.Wrap(outer, host, pack, context, options.IncludeCustom, ct);
                    ct.ThrowIfCancellationRequested();
                    File.Move(outer, path);
                }
                finally { File.Delete(outer); }
            }
            else File.Move(tmp, path);
            if (baselineSnapshot != null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(baselinePath)!);
                    string tempBaseline = baselinePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    await File.WriteAllTextAsync(tempBaseline, JsonSerializer.Serialize(baselineSnapshot), ct);
                    File.Move(tempBaseline, baselinePath, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            context.Status(path, HintKind.Green);
        }
        finally { File.Delete(tmp); }
    }
}
