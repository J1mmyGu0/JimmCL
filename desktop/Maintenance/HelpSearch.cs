namespace JimmCL.Desktop.Maintenance;

// ModBase.Search and PageOtherHelp.SearchRun. Complete matches precede up to
// five fuzzy results. Equal scores retain the order of the original catalog.
internal static class HelpSearch
{
    internal static IEnumerable<HelpItem> Find(IEnumerable<HelpItem> items, string query)
    {
        string[] words = query.ToLowerInvariant().Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) yield break;
        string key = string.Concat(words);
        var ranked = new List<(HelpItem Item, bool Exact, double Score)>();
        foreach (var item in items)
        {
            if (!item.ShowInSearch) continue;
            string title = Normalize(item.Title), description = Normalize(item.Description), keywords = Normalize(item.Keywords);
            bool exact = words.All(w => title.Contains(w) || description.Contains(w) || keywords.Contains(w));
            double score = (Similarity(title,key) + .5 * Similarity(description,key) + 1.5 * Similarity(keywords,key)) / 3;
            if (exact || score >= .08) ranked.Add((item,exact,score));
        }
        int fuzzy = 0;
        foreach (var result in ranked.OrderByDescending(r => r.Exact).ThenByDescending(r => r.Score))
        {
            if (!result.Exact && ++fuzzy > 5) yield break;
            yield return result.Item;
        }
    }

    static string Normalize(string value) => value.ToLowerInvariant().Replace(" ","");

    internal static double Similarity(string text, string query)
    {
        int length = text.Length;
        double sum = 0;
        for (int q = 0; q < query.Length;)
        {
            int best = 0, position = 0;
            for (int i = 0; i < text.Length;)
            {
                int count = 0;
                while (q + count < query.Length && i + count < text.Length && text[i + count] == query[q + count])
                    count++;
                if (count > best)
                {
                    best = count;
                    position = i;
                    if (q + best == query.Length) break;
                }
                i += Math.Max(1,count);
            }
            if (best > 0)
            {
                if (q + best < query.Length) text = text.Remove(position,best);
                sum += (Math.Pow(1.4,3 + best) - 3.6) * (1 + .3 * Math.Max(0,3 - Math.Abs(q - position)));
            }
            q += Math.Max(1,best);
        }
        return sum / query.Length * (3 / Math.Sqrt(length + 15)) * (query.Length == 1 ? 2 : 1);
    }
}
