namespace JimmCL.Desktop.ResourcesUi;

// The bundled upstream WikiEntries table uses one MC百科 topic per line. An
// at-sign separates CurseForge and Modrinth slugs, with a trailing @ for shared slugs.
internal static class WikiAliases
{
    private sealed record Topic(int Number, string Chinese, string[] Aliases);
    private static readonly Lazy<Dictionary<(Source, string), Topic>> Index = new(Read);

    private static Dictionary<(Source, string), Topic> Read()
    {
        var index = new Dictionary<(Source, string), Topic>();
        using var stream = typeof(WikiAliases).Assembly.GetManifestResourceStream("JimmCL.Resources.WikiEntries.txt");
        if (stream is null) return index;
        using var text = new StreamReader(stream);
        int number = 0;
        while (text.ReadLine() is { } line)
        {
            number++;
            if (line.Length == 0 || line.Length > 32000) continue;
            foreach (var item in line.Split('¨'))
            {
                var parts = item.Split('|');
                var slugs = parts[0].Split('@', 2);
                string cn = parts.Length > 1 ? parts[^1].Split(" (", 2)[0].TrimEnd('*') : "";
                var topic = new Topic(number, cn, cn.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
                if (slugs[0].Length > 0) index.TryAdd((Source.CurseForge, slugs[0].ToLowerInvariant()), topic);
                if (slugs.Length > 1)
                {
                    string slug = slugs[1].Length > 0 ? slugs[1] : slugs[0];
                    if (slug.Length > 0) index.TryAdd((Source.Modrinth, slug.ToLowerInvariant()), topic);
                }
            }
        }
        return index;
    }

    public static string Search(Source source, Query q)
    {
        if (q.Kind is not (Kind.Mod or Kind.Datapack) || source == Source.Builder ||
            !q.Text.Any(c => c is >= '\u3400' and <= '\u9fff')) return q.Text;
        var candidate = Index.Value.Where(p => p.Key.Item1 == source)
            .SelectMany(p => p.Value.Aliases.Select(alias => (alias, slug: p.Key.Item2)))
            .Where(entry => entry.alias.Contains(q.Text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(entry => entry.alias.Length).ThenBy(entry => entry.slug.Length).FirstOrDefault();
        return candidate.slug?.Replace('-', ' ') ?? q.Text;
    }

    public static Project Identify(Project project, string slug, string language)
    {
        if (project.Source == Source.Builder || project.Kind is not (Kind.Mod or Kind.Datapack) ||
            !Index.Value.TryGetValue((project.Source, slug.ToLowerInvariant()), out var topic)) return project;
        string name = language.StartsWith("zh", StringComparison.Ordinal) && topic.Chinese.Length > 0
            ? topic.Chinese + " (" + project.Name + ")" : project.Name;
        return project with { Name = name, WikiId = topic.Number };
    }
}
