using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace JimmCL.Desktop.ResourcesUi;

// As in PCL's ResourceSearcher, MCIM only needs public project IDs. Never
// post a search string, local instance name, or an authenticated API request.
internal sealed class ResourceDescriptions
{
    private readonly Dictionary<(Source,string,string),string> cache = [];
    private static readonly HttpClient Client = new(new WebPolicy.HttpsOnly(new HttpClientHandler
    {
        UseCookies = false, AllowAutoRedirect = false
    })) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 2 * 1024 * 1024 };

    internal string? Get(Project p) => cache.GetValueOrDefault((p.Source,p.Id,p.Description));

    internal async Task Translate(IReadOnlyList<Project> projects, Action<Project,string> display,
        CancellationToken token,HttpClient? transport = null)
    {
        var batches = projects.Where(p => p.Source is Source.Modrinth or Source.CurseForge &&
            !string.IsNullOrWhiteSpace(p.Description) && Get(p) == null &&
            (p.Source != Source.CurseForge || int.TryParse(p.Id,out _))).GroupBy(p => p.Source);
        await Task.WhenAll(batches.Select(async batch =>
        {
            try
            {
                var entries = batch.DistinctBy(p => p.Id).ToDictionary(p => p.Id);
                bool cf = batch.Key == Source.CurseForge;
                string endpoint = "https://mod.mcimirror.top/translate/" + (cf ? "curseforge" : "modrinth");
                var post = cf ? JsonContent.Create(new { modids = entries.Keys.Select(int.Parse).ToArray() })
                    : JsonContent.Create(new { project_ids = entries.Keys.ToArray() });
                using var request = new HttpRequestMessage(HttpMethod.Post,endpoint) { Content = post };
                request.Headers.UserAgent.ParseAdd("J1mmyGu0/JimmCL (+https://github.com/J1mmyGu0/JimmCL)");
                using var response = await (transport ?? Client).SendAsync(request,token);
                if (!response.IsSuccessStatusCode) return;
                var results = await response.Content.ReadFromJsonAsync<JsonArray>(token);
                if (results == null) return;
                foreach (var row in results.OfType<JsonObject>())
                {
                    token.ThrowIfCancellationRequested();
                    if (!entries.TryGetValue(row.Field(cf ? "modid" : "project_id"),out var p) ||
                        row.Field("original") != p.Description) continue;
                    string translated = row.Field("translated").Trim();
                    if (translated.Length is 0 or > 4096 || translated == p.Description) continue;
                    if (cache.Count >= 2048) cache.Clear();
                    cache[(p.Source,p.Id,p.Description)] = translated;
                    display(p,translated);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or
                System.Text.Json.JsonException or IOException or InvalidDataException)
            {
                // A missing translation leaves the original description in place.
            }
        }));
    }
}
