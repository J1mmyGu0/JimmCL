using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.ResourcesUi;

// Only numeric declarations in pack.mcmeta determine compatibility. The name,
// description and README can refer to the author's own release numbering.
internal sealed class ResourcePackVersions
{
    internal enum Fit { Unknown, Within, Outside }
    internal string? Inferred { get; }
    internal string? Format { get; }
    internal bool MissingMetadata { get; }
    readonly Bounds? formats;

    // Java release resource formats (not data pack versions). Do not extrapolate
    // an unknown snapshot or a future release from the last entry.
    // https://minecraft.wiki/w/Pack_format
    // https://www.minecraft.net/en-us/article/minecraft-java-edition-1-20-2
    // https://www.minecraft.net/en-us/article/minecraft-java-edition-1-21-9
    static readonly (Version First,Version Last,Version Format)[] Releases =
    [
        (new(1,6,1),new(1,8,9),new(1,0)), (new(1,9,0),new(1,10,2),new(2,0)),
        (new(1,11,0),new(1,12,2),new(3,0)), (new(1,13,0),new(1,14,4),new(4,0)),
        (new(1,15,0),new(1,16,1),new(5,0)), (new(1,16,2),new(1,16,5),new(6,0)),
        (new(1,17,0),new(1,17,1),new(7,0)), (new(1,18,0),new(1,18,2),new(8,0)),
        (new(1,19,0),new(1,19,2),new(9,0)), (new(1,19,3),new(1,19,3),new(12,0)),
        (new(1,19,4),new(1,19,4),new(13,0)), (new(1,20,0),new(1,20,1),new(15,0)),
        (new(1,20,2),new(1,20,2),new(18,0)), (new(1,20,3),new(1,20,4),new(22,0)),
        (new(1,20,5),new(1,20,6),new(32,0)), (new(1,21,0),new(1,21,1),new(34,0)),
        (new(1,21,2),new(1,21,3),new(42,0)), (new(1,21,4),new(1,21,4),new(46,0)),
        (new(1,21,5),new(1,21,5),new(55,0)), (new(1,21,6),new(1,21,6),new(63,0)),
        (new(1,21,7),new(1,21,8),new(64,0)), (new(1,21,9),new(1,21,10),new(69,0)),
        (new(1,21,11),new(1,21,11),new(75,0)), (new(26,1,0),new(26,1,2),new(84,0)),
        (new(26,2,0),new(26,2,0),new(88,0)), (new(26,3,0),new(26,3,0),new(97,1)),
        (new(26,4,0),new(26,4,1),new(104,0))
    ];

    static string Range(string first,string last) => first == last ? first : $"{first} – {last}";
    static string GameName(Version v) => v.Build == 0 ? v.ToString(2) : v.ToString();
    static string FormatName(Version v) => v.Minor == int.MaxValue || (v.Minor == 0 && v.Major < 65)
        ? v.Major.ToString() : v.ToString();

    readonly record struct Bounds(Version Min,Version Max)
    {
        internal bool Contains(Version value) => value >= Min && value <= Max;
    }

    static Version? GameFormat(string game)
    {
        if (!Version.TryParse(game,out var v) || v.Revision != -1) return null;
        var target = new Version(v.Major,v.Minor,Math.Max(0,v.Build));
        return Releases.FirstOrDefault(r => target >= r.First && target <= r.Last).Format;
    }

    internal Fit Compare(string game)
    {
        if (formats == null || GameFormat(game) is not { } actual) return Fit.Unknown;
        return formats.Value.Contains(actual) ? Fit.Within : Fit.Outside;
    }

    internal static string? TargetFormat(string game) =>
        GameFormat(game) is { } actual ? FormatName(actual) : null;

    // A bare major on the upper end includes all minors, while [major,0]
    // ends at minor zero. supported_formats also has an object representation.
    static Bounds? ReadFormats(JsonObject pack)
    {
        static int? Number(JsonNode? node) =>
            node is JsonValue n && n.TryGetValue<int>(out int v) && v >= 0 ? v : null;
        static Version? Endpoint(JsonNode? value, bool upper)
        {
            int minor = upper ? int.MaxValue : 0;
            if (value is JsonArray pair)
            {
                if (pair.Count is < 1 or > 2) return null;
                if (pair.Count == 2) minor = Number(pair[1]) ?? -1;
                value = pair[0];
            }
            return Number(value) is int major && minor >= 0 ? new Version(major,minor) : null;
        }
        JsonNode? left, right;
        bool modern = pack["min_format"] != null || pack["max_format"] != null;
        if (modern)
            (left,right) = (pack["min_format"],pack["max_format"]);
        else (left,right) = pack["supported_formats"] switch
        {
            null => (pack["pack_format"],pack["pack_format"]),
            JsonObject o => (o["min_inclusive"],o["max_inclusive"]),
            JsonArray { Count: 2 } a => (a[0],a[1]),
            JsonValue n => (n,n),
            _ => (null,null)
        };
        if (Endpoint(left,false) is not { } min || Endpoint(right,true) is not { } max || min > max)
            return null;
        var bounds = new Bounds(min,max);
        if (!modern && pack["pack_format"] != null &&
            (Number(pack["pack_format"]) is not int legacy || !bounds.Contains(new Version(legacy,0))))
            return null;
        return bounds;
    }

    static string ReadLimited(ZipArchiveEntry? entry, int limit)
    {
        if (entry == null || entry.Length is 0 || entry.Length > limit) return "";
        try
        {
            using var stream = entry.Open();
            using var reader = new StreamReader(stream,Encoding.UTF8,true);
            var buffer = new char[(int)entry.Length];
            return new string(buffer,0,reader.ReadBlock(buffer,0,buffer.Length));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException) { return ""; }
    }

    internal static JsonObject? ReadMetadata(ZipArchiveEntry? metadata)
    {
        if (metadata == null) return null;
        try
        {
            return JsonNode.Parse(ReadLimited(metadata,1<<20),documentOptions:new()
                { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject;
        }
        catch (JsonException) { return null; }
    }

    internal ResourcePackVersions(bool missing, JsonObject? metadata)
    {
        MissingMetadata = missing;
        try
        {
            if (metadata?["pack"] is JsonObject pack) formats = ReadFormats(pack);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or JsonException)
        { /* Optional metadata errors must not invalidate a recognizable texture pack. */ }
        if (formats is not { } range) return;
        Format = range.Min.Major == range.Max.Major && range.Min.Minor == 0 && range.Max.Minor == int.MaxValue
            ? range.Min.Major.ToString() : Range(FormatName(range.Min),FormatName(range.Max));
        var releases = Releases.Where(r => range.Contains(r.Format)).ToArray();
        if (releases.Length > 0) Inferred = Range(GameName(releases[0].First),GameName(releases[^1].Last));
    }
}
