using JimmCL.Desktop.Maintenance;

namespace JimmCL.Desktop.ResourcesUi;

// ResourceProject.IsLike and ResourceSearcher scoring from PCL 2.100.
// IDs are scoped to their service. In particular Builder is independent
// even when it happens to use the same IDs as Modrinth.
internal static class CatalogRanking
{
    internal static bool Same(Project a, Project b)
    {
        if (a.Source == b.Source) return a.Id == b.Id;
        if (a.Source == Source.Builder || b.Source == Source.Builder || a.Kind != b.Kind) return false;
        // One MC百科 page can describe several independent forks.
        if ((a.Name.Length == 0 || a.Name != b.Name) && (a.RawName.Length == 0 || a.RawName != b.RawName) &&
            (a.Description.Length == 0 || a.Description != b.Description) &&
            (a.Slug.Length == 0 || b.Slug.Length == 0 || Slug(a.Slug) != Slug(b.Slug))) return false;
        if (!DateTimeOffset.TryParse(a.Updated, out var first) || !DateTimeOffset.TryParse(b.Updated, out var second) ||
            (first - second).Duration() > TimeSpan.FromDays(7)) return false;
        return a.Loaders.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b.Loaders) &&
            (a.Kind == Kind.Shader || a.Games.Select(Drop).ToHashSet().SetEquals(b.Games.Select(Drop)));

        static string Slug(string value) => new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        static string Drop(string value) => Version.TryParse(value, out var v) ? v.ToString(2) : value;
    }

    internal static List<Project> Labels(List<Project> projects, int offset, int count)
    {
        var names = projects.Where(p => p.Source is Source.Modrinth or Source.CurseForge)
            .ToLookup(p => p.Name.Trim(), p => p.Source, StringComparer.OrdinalIgnoreCase);
        return projects.Skip(offset).Take(count).Select(p => p.Source != Source.Builder &&
            names[p.Name.Trim()].Any(s => s != p.Source) ? p with { ShowSource = true } : p).ToList();
    }

    private static int Weight(Project p) => (p.Kind, p.Source) switch
    {
        (Kind.Modpack, Source.Modrinth) => 4,
        (Kind.Datapack, Source.CurseForge) => 7,
        (Kind.Mod or Kind.Resourcepack or Kind.Shader, Source.Modrinth) => 2,
        _ => 1
    };

    internal static List<Project> Sort(List<Project> projects, string text)
    {
        if (projects.Count <= 1) return projects;
        if (string.IsNullOrWhiteSpace(text))
            return projects.OrderByDescending(p => (double)p.Downloads * Weight(p)).ToList();

        var words = text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string key = string.Concat(words);
        bool chinese = key.Any(c => c is >= '\u3400' and <= '\u9fff');
        var hits = projects.Select(p =>
        {
            var names = (chinese ? p.Name : p.RawName).ToLowerInvariant().Replace(" ", "").Split('/');
            string description = p.Description.ToLowerInvariant().Replace(" ", "");
            bool exact = words.All(w => names.Any(n => n.Contains(w)) || description.Contains(w));
            double score = exact ? 0 : (names.Max(n => HelpSearch.Similarity(n, key)) +
                .05 * HelpSearch.Similarity(description, key)) / 1.05;
            return (Project: p, Exact: exact, Score: score);
        }).ToList();
        double best = hits.Any(h => h.Exact) ? 10 : hits.Max(h => h.Score);
        return hits.OrderByDescending(h =>
        {
            double relevance = h.Exact ? 1 : best > 0 ? h.Score / best : 0;
            double popularity = Math.Log10((double)Math.Max(h.Project.Downloads, 1) * Weight(h.Project)) / 9;
            return relevance + popularity + (h.Project.WikiId > 0 ? .2 : 0);
        }).Select(h => h.Project).ToList();
    }
}
