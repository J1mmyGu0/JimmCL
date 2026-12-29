using System.Text.Json.Nodes;
using JimmCL.Desktop.Maintenance;

namespace JimmCL.Desktop.Clients;

// Only non-secret desktop preferences are stored here. Credentials and sessions never touch this file.
internal sealed class ClientPreferences
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DesktopContext, ClientPreferences> Settings = new();
    public static ClientPreferences For(DesktopContext context) => Settings.GetValue(context, static c => new(c));

    public void Select(string tag = "", Guid? profile = null)
    {
        lock (gate)
        {
            if (tag == horizonSelected && profile == lunarSelected) return;
            horizonSelected = tag;
            lunarSelected = profile;
            SaveLocked();
        }
    }
    private readonly object gate = new();
    private readonly string file;
    private readonly HashSet<string> horizonFavorites = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Guid> lunarFavorites = new();
    private string horizonSelected = "";
    private Guid? lunarSelected;
    private string lunarLauncher = "";

    public ClientPreferences(DesktopContext context) : this(context, LocalState.ProgramFolder(context.Data)) { }

    internal ClientPreferences(DesktopContext context, string? programFolder)
    {
        string data = string.IsNullOrWhiteSpace(context.Data) ? context.Root : context.Data;
        file = Path.Combine(data, "clients-settings.json");
        Load(data, programFolder, context.Version);
    }

    public string HorizonSelectedTag
    {
        get { lock (gate) return horizonSelected; }
        set
        {
            lock (gate)
            {
                horizonSelected = (value ?? "").Trim();
                SaveLocked();
            }
        }
    }

    public Guid? LunarSelectedProfileId
    {
        get { lock (gate) return lunarSelected; }
        set
        {
            lock (gate)
            {
                lunarSelected = value;
                SaveLocked();
            }
        }
    }

    public string LunarLauncherPath
    {
        get { lock (gate) return lunarLauncher; }
        set
        {
            lock (gate)
            {
                lunarLauncher = (value ?? "").Trim();
                SaveLocked();
            }
        }
    }

    public HashSet<string> HorizonFavorites()
    {
        lock (gate) return new HashSet<string>(horizonFavorites, StringComparer.OrdinalIgnoreCase);
    }

    public bool IsHorizonFavorite(string tag)
    {
        lock (gate) return horizonFavorites.Contains(tag);
    }

    public void SetHorizonFavorite(string tag, bool favorite)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        lock (gate)
        {
            if (favorite) horizonFavorites.Add(tag);
            else horizonFavorites.Remove(tag);
            SaveLocked();
        }
    }

    public HashSet<Guid> LunarFavoriteIds()
    {
        lock (gate) return new HashSet<Guid>(lunarFavorites);
    }

    public bool IsLunarFavorite(Guid id)
    {
        lock (gate) return lunarFavorites.Contains(id);
    }

    public void SetLunarFavorite(Guid id, bool favorite)
    {
        lock (gate)
        {
            if (favorite) lunarFavorites.Add(id);
            else lunarFavorites.Remove(id);
            SaveLocked();
        }
    }

    private void Load(string data, string? programFolder, string javaVersion)
    {
        try
        {
            if (!File.Exists(file))
            {
                if (programFolder is not null)
                    LoadLegacy(data, programFolder, javaVersion);
                return;
            }
            JsonNode? node = JsonNode.Parse(File.ReadAllText(file));
            if (node is not JsonObject root) return;
            horizonSelected = root["horizonSelected"]?.ToString() ?? "";
            if (Guid.TryParse(root["lunarSelected"]?.ToString(), out Guid selected)) lunarSelected = selected;
            lunarLauncher = root["lunarLauncher"]?.ToString() ?? "";
            if (root["horizonFavorites"] is JsonArray horizon)
            {
                foreach (JsonNode? item in horizon)
                {
                    string value = item?.ToString() ?? "";
                    if (value.Length != 0) horizonFavorites.Add(value);
                }
            }
            if (root["lunarFavorites"] is JsonArray lunar)
            {
                foreach (JsonNode? item in lunar)
                    if (Guid.TryParse(item?.ToString(), out Guid id)) lunarFavorites.Add(id);
            }
        }
        catch
        {
            // A damaged preference file falls back to clean defaults.
        }
    }

    private void LoadLegacy(string data, string programFolder, string javaVersion)
    {
        var settings = LegacyGameFolders.ReadSetup(programFolder, data, "SystemJimmHorizonVersion",
            "SystemJimmHorizonFavorites", "SystemJimmLunarProfile", "SystemJimmLunarFavorites");
        if (settings.Count == 0) return;
        // Existing Desktop profiles may have selected Java without ever having
        // written clients-settings.json. Preserve that selection.
        if (string.IsNullOrEmpty(javaVersion) || !File.Exists(Path.Combine(data, "desktop.json")))
        {
            if (settings.TryGetValue("SystemJimmHorizonVersion", out var tag) && HorizonStore.ValidTag(tag))
                horizonSelected = tag;
            else if (Guid.TryParseExact(settings.GetValueOrDefault("SystemJimmLunarProfile"), "D", out var selected))
                lunarSelected = selected;
        }
        if (settings.TryGetValue("SystemJimmHorizonFavorites", out var builds))
            foreach (string tag in builds.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (HorizonStore.ValidTag(tag)) horizonFavorites.Add(tag);
        if (settings.TryGetValue("SystemJimmLunarFavorites", out var profiles))
            foreach (string profile in profiles.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (Guid.TryParseExact(profile, "D", out var id)) lunarFavorites.Add(id);
        if (horizonSelected.Length > 0 || lunarSelected.HasValue || horizonFavorites.Count > 0 || lunarFavorites.Count > 0)
            SaveLocked(overwrite: false);
    }

    private void SaveLocked(bool overwrite = true)
    {
        try
        {
            string? folder = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            var horizonArray = new JsonArray();
            foreach (string tag in horizonFavorites.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                horizonArray.Add(JsonValue.Create(tag));
            var lunarArray = new JsonArray();
            foreach (Guid id in lunarFavorites.OrderBy(x => x.ToString("D"), StringComparer.Ordinal))
                lunarArray.Add(JsonValue.Create(id.ToString("D")));
            var root = new JsonObject
            {
                ["horizonSelected"] = horizonSelected,
                ["lunarSelected"] = lunarSelected?.ToString("D") ?? "",
                ["lunarLauncher"] = lunarLauncher,
                ["horizonFavorites"] = horizonArray,
                ["lunarFavorites"] = lunarArray
            };
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, root.ToJsonString());
                File.Move(temp, file, overwrite);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }
        catch
        {
            // Preferences are optional; failing to save them must not block a page.
        }
    }
}
