using System.Text.Json;

namespace JimmCL.Desktop.Clients;

// Presentation choices stay in JimmCL's data directory, even for a shared game folder.
internal sealed class InstancePresentation(DesktopContext context)
{
    internal sealed class Entry
    {
        public string Label { get; set; } = "";
        public string Description { get; set; } = "";
        public string Icon { get; set; } = "";
        public int Category { get; set; }
    }

    readonly string file = Path.Combine(context.Data, "instances-display.json");
    Dictionary<string,Entry>? entries;
    Dictionary<string,Entry> Entries
    {
        get
        {
            if (entries != null) return entries;
            try
            {
                if (File.Exists(file))
                    entries = JsonSerializer.Deserialize<Dictionary<string,Entry>>(File.ReadAllBytes(file));
            }
            catch (Exception ex) when (ex is IOException or JsonException) { context.Status(ex.Message); }
            return entries ??= [];
        }
    }

    public Entry Get(string path)
    {
        if (!Entries.TryGetValue(path, out Entry? item) || item == null) Entries[path] = item = new();
        return item;
    }

    public void Save() => LocalState.Write(file, JsonSerializer.SerializeToUtf8Bytes(Entries));
    public void Move(string source, string target)
    {
        foreach (var key in Entries.Keys.Where(k => k == source || k.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToArray())
        {
            var moved = Entries[key];
            Entries.Remove(key);
            Entries[target + key[source.Length..]] = moved;
        }
        Save();
    }
}
