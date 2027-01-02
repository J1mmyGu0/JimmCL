using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JimmCL.Desktop.Platform;

namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    private sealed record Library(Artifact File, bool Extract, string[] Excludes, string Coordinate);

    // Mojang evaluates rules in order. An unmatched rule list defaults to disallow.
    private static bool Allowed(JsonNode? rules, GameOptions? options = null)
    {
        if (rules is not JsonArray list) return true;
        bool allowed = false;
        foreach (var rule in list.OfType<JsonObject>())
        {
            if (rule["os"] is JsonObject os)
            {
                if (os["name"] is { } platform && platform.ToString() != Os &&
                    !(OperatingSystem.IsMacOS() && platform.ToString() == "macos")) continue;
                if (os["arch"] is { } architecture && !MatchesArchitecture(architecture.ToString())) continue;
                if (os["version"] is { } pattern && !Regex.IsMatch(Environment.OSVersion.Version.ToString(),
                    pattern.ToString(), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(300))) continue;
            }
            if (rule["features"] is JsonObject features &&
                features.Any(pair => pair.Value?.GetValue<bool>() != (pair.Key switch
                {
                    "has_custom_resolution" => options is { Width: > 0, Height: > 0 },
                    "is_quick_play_singleplayer" => options?.World is { Length: > 0 },
                    "is_quick_play_multiplayer" => !string.IsNullOrWhiteSpace(options?.Server),
                    _ => false
                }))) continue;
            allowed = rule["action"]?.ToString() == "allow";
        }
        return allowed;
    }

    private static bool MatchesArchitecture(string value) => value.ToLowerInvariant() switch
    {
        "i386" or "i686" or "x86" => Arch == Architecture.X86,
        "amd64" or "x86_64" or "x64" => Arch == Architecture.X64,
        "arm64" or "aarch64" => Arch == Architecture.Arm64,
        "arm" or "arm32" => Arch == Architecture.Arm,
        _ => false
    };

    private static string MavenPath(string coordinate)
    {
        string[] info = coordinate.Split('@', 2);
        string[] part = info[0].Split(':');
        if (part.Length is < 3 or > 4) throw new InvalidDataException($"Invalid library name: {coordinate}");
        string suffix = part.Length == 4 ? "-" + part[3] : "";
        string extension = info.Length == 2 ? info[1] : "jar";
        return $"{part[0].Replace('.', '/')}/{part[1]}/{part[2]}/{part[1]}-{part[2]}{suffix}.{extension}";
    }

    private List<Library> SelectLibraries(List<JsonObject> chain)
    {
        var result = new Dictionary<string, Library>(StringComparer.Ordinal);
        var classifiers = NativeRules.Classifiers(Arch);
        var nativeRanks = new Dictionary<string, int>();
        // Child versions take precedence over equivalent vanilla libraries.
        foreach (var profile in chain.AsEnumerable().Reverse())
        {
            if (profile["libraries"] is not JsonArray entries) continue;
            foreach (var item in entries.OfType<JsonObject>())
            {
                if (!Allowed(item["rules"])) continue;
                string name = item["name"]!.ToString();
                string[] parts = name.Split(':');
                if (parts.Length < 3) throw new InvalidDataException($"Invalid library name: {name}");
                string key = parts[0] + ":" + parts[1];
                string? classifier = parts.Length > 3 ? parts[3] : null;
                string repository = item["url"]?.ToString() ?? "https://libraries.minecraft.net/";
                if (repository.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    repository = "https://" + repository[7..];
                var downloads = item["downloads"];
                void Add(string coordinate, string identity, JsonNode? meta, bool extract = false)
                {
                    string relative = meta?["path"]?.ToString() ?? MavenPath(coordinate);
                    var file = Artifact.From(meta, RelativeFile(Libraries, relative),
                        repository.TrimEnd('/') + "/" + relative);
                    string[] excludes = item["extract"]?["exclude"]?.AsArray()
                        .Select(n => n!.ToString()).ToArray() ?? [];
                    result.TryAdd(identity, new Library(file, extract, excludes, coordinate));
                }

                if (item["natives"] is JsonObject platforms)
                {
                    if (downloads?["artifact"] is { } standard) Add(name, key, standard);
                    string? native = platforms[Os]?.ToString()?.Replace("${arch}", Environment.Is64BitProcess ? "64" : "32");
                    if (native is null) continue;
                    var variants = downloads?["classifiers"];
                    string chosen = classifiers.FirstOrDefault(c => variants?[c] is not null) ?? native;
                    Add(name + ":" + chosen, key + ":extract", variants?[chosen], true);
                }
                else if (classifier?.StartsWith("natives-", StringComparison.Ordinal) == true)
                {
                    // Modern LWJGL loads natives from the classpath. Match a single classifier per artifact.
                    int rank = -1;
                    for (int i = 0; i < classifiers.Count; i++)
                        if (classifier == classifiers[i]) { rank = i; break; }
                    if (rank < 0) continue;
                    string identity = key + ":native";
                    if (nativeRanks.TryGetValue(identity, out int previous) && rank >= previous) continue;
                    nativeRanks[identity] = rank;
                    result.Remove(identity);
                    Add(name, identity, downloads?["artifact"]);
                }
                else
                {
                    Add(name, classifier is null ? key : key + ":" + classifier, downloads?["artifact"]);
                }
            }
        }
        // Cleanroom ships a modern ICU4J; the legacy Forge 1.12.2 ICU overlay clashes with it.
        if (result.Values.Any(library => library.Coordinate.StartsWith("com.ibm.icu:icu4j:", StringComparison.OrdinalIgnoreCase)) ||
            result.ContainsKey("com.ibm.icu:icu4j"))
            foreach (string key in result.Keys.Where(key => key.StartsWith("com.ibm.icu:icu4j-core-mojang", StringComparison.OrdinalIgnoreCase)).ToList())
                result.Remove(key);
        return result.Values.ToList();
    }

    private static async Task ExtractNativesAsync(IEnumerable<Library> libraries, string directory, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        foreach (var library in libraries.Where(library => library.Extract))
        {
            using var zip = ZipFile.OpenRead(library.File.Path);
            foreach (var entry in zip.Entries)
            {
                if (entry.Name.Length == 0 || entry.FullName.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)
                    || library.Excludes.Any(prefix => entry.FullName.StartsWith(prefix, StringComparison.Ordinal))) continue;
                string target = RelativeFile(directory, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using var input = entry.Open();
                await using var output = File.Create(target);
                await input.CopyToAsync(output, ct).ConfigureAwait(false);
            }
        }
    }
}
