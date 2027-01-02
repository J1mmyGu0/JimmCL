using System.Text.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop;

internal sealed class SettingsSaveResult
{
    internal bool Saved { get; init; }
    internal bool UnsupportedSchema { get; init; }
    internal IReadOnlyList<string> Conflicts { get; init; } = [];
    internal IReadOnlyList<string> ConflictBackups { get; init; } = [];
}

// Three-way merge of serialized settings. The process keeps the exact document it
// loaded as its base. On save it compares that base with its current model and the
// document currently on disk. Independent edits survive; incompatible edits are
// reported and the other writer's document is archived before our value is written.
internal static class ConfigDocument
{
    internal static bool IsNewerSchema(JsonObject document)
    {
        if (!document.TryGetPropertyValue("SchemaVersion", out var node) ||
            node is not JsonValue value || !value.TryGetValue<int>(out int version)) return false;
        return version > DesktopSettings.CurrentSchemaVersion;
    }

    internal static JsonObject Merge(JsonObject baseline, JsonObject ours, JsonObject theirs, List<string> conflicts)
    {
        var result = new JsonObject();
        MergeObject(baseline, ours, theirs, result, conflicts, "");
        return result;
    }

    static void MergeObject(JsonObject baseline, JsonObject ours, JsonObject theirs,
        JsonObject result, List<string> conflicts, string prefix)
    {
        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in ours) if (seen.Add(pair.Key)) keys.Add(pair.Key);
        foreach (var pair in theirs) if (seen.Add(pair.Key)) keys.Add(pair.Key);
        foreach (var pair in baseline) if (seen.Add(pair.Key)) keys.Add(pair.Key);

        foreach (string key in keys)
        {
            bool hasBase = baseline.TryGetPropertyValue(key, out var baseValue);
            bool hasOurs = ours.TryGetPropertyValue(key, out var ourValue);
            bool hasTheirs = theirs.TryGetPropertyValue(key, out var theirValue);

            bool oursEqualsBase = hasOurs == hasBase && Same(ourValue, baseValue);
            bool theirsEqualsBase = hasTheirs == hasBase && Same(theirValue, baseValue);

            if (oursEqualsBase)
            {
                if (hasTheirs) result[key] = theirValue?.DeepClone();
                else if (hasBase) result[key] = ourValue?.DeepClone();
                continue;
            }
            if (theirsEqualsBase)
            {
                // Our serializer omits some default/null properties. If that
                // omission is the only difference from the unchanged disk
                // document, the loaded normalization intentionally removed
                // it; do not resurrect the old value.
                if (hasOurs) result[key] = ourValue?.DeepClone();
                continue;
            }
            if (hasOurs == hasTheirs && Same(ourValue, theirValue))
            {
                if (hasOurs) result[key] = ourValue?.DeepClone();
                continue;
            }
            if (ourValue is JsonObject ourObject && theirValue is JsonObject theirObject)
            {
                var nested = new JsonObject();
                MergeObject(baseValue as JsonObject ?? new JsonObject(), ourObject, theirObject, nested,
                    conflicts, prefix + key + ".");
                result[key] = nested;
                continue;
            }

            conflicts.Add(prefix + key);
            result[key] = ourValue?.DeepClone();
        }
    }

    static bool Same(JsonNode? left, JsonNode? right) => JsonNode.DeepEquals(left, right);

    internal static JsonObject ParseObject(byte[] bytes)
    {
        return JsonNode.Parse(bytes) as JsonObject ?? throw new JsonException("The settings root is not an object.");
    }
}
