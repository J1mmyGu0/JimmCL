using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Maintenance;

internal sealed class HelpItem
{
    public string Id { get; init; } = "";
    public string RelativePath { get; init; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Keywords { get; set; } = "";
    public List<string> Types { get; } = [];
    public string Xaml { get; set; } = "";
    public bool IsEvent { get; set; }
    public string EventType { get; set; } = "";
    public string EventData { get; set; } = "";
    public bool BuiltIn { get; init; }
    public bool ShowInSearch { get; set; } = true;
    public bool IsReference { get; init; }
}

internal sealed class HelpCatalog
{
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private readonly Dictionary<string, string> english = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> links = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> referenceXaml = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> referenceTitles = new(StringComparer.Ordinal);
    private static readonly Dictionary<char, char> TraditionalMap = BuildTraditionalMap();
    private const long MaxMetadataFile = 1024 * 1024;
    private const long MaxXamlFile = 4 * 1024 * 1024;
    private const long MaxBundledText = 128L * 1024 * 1024;

    public string Language { get; }
    public List<HelpItem> Items { get; } = [];
    public int Warnings { get; private set; }
    public int BuiltInCount { get; private set; }
    public int UserCount { get; private set; }
    public bool BundledArchiveAvailable { get; private set; }

    private HelpCatalog(string language)
    {
        Language = language;
    }

    // Home fragments use the safe visual renderer without loading local
    // help files, user references or link rewrites.
    public static HelpCatalog ForHome(string language) => new(ResolveLanguage(language));

    public static HelpCatalog Load(DesktopContext context)
    {
        var catalog = new HelpCatalog(ResolveLanguage(context.Language));
        try { catalog.LoadResourceCatalogs(); } catch (Exception) { catalog.Warnings++; }
        var ignores = new List<string>();
        try { catalog.LoadUserHelp(context, ignores); } catch (Exception) { catalog.Warnings++; }
        try { catalog.LoadBundledHelp(ignores); } catch (Exception) { catalog.Warnings++; }
        if (catalog.BuiltInCount == 0 && !catalog.BundledArchiveAvailable)
        {
            try { catalog.AddFallbackHelp(context); } catch (Exception) { catalog.Warnings++; }
        }
        return catalog;
    }

    private static string ResolveLanguage(string? language)
    {
        if (language is "zh-CN" or "zh-TW" or "en-US") return language;
        if (!string.IsNullOrWhiteSpace(language))
        {
            string name = language.Trim();
            if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                return name.Contains("Hant", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("TW", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("HK", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("MO", StringComparison.OrdinalIgnoreCase)
                    ? "zh-TW" : "zh-CN";
            if (name.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return "en-US";
        }
        return "en-US";
    }

    private static string? FindResource(string name)
    {
        string resources = Path.Combine(AppContext.BaseDirectory, "Resources", name);
        if (File.Exists(resources)) return resources;
        string root = Path.Combine(AppContext.BaseDirectory, name);
        return File.Exists(root) ? root : null;
    }

    private void LoadResourceCatalogs()
    {
        LoadEnglishCatalog(FindResource("Presentation.en.json"));
        LoadEnglishCatalog(FindResource("Help.en.json"));
        LoadLinks(FindResource("Help.Links.json"));
        LoadReferences(FindResource("Help.Pages.en.json"));
    }

    private void LoadEnglishCatalog(string? path)
    {
        if (path is null) return;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 16 * 1024 * 1024) return;
            using var document = JsonDocument.Parse(File.ReadAllText(path), ReadOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String) continue;
                string? value = property.Value.GetString();
                if (value is null) continue;
                english[Normalize(property.Name)] = value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Warnings++;
        }
    }

    private void LoadLinks(string? path)
    {
        if (path is null) return;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 4 * 1024 * 1024) return;
            using var document = JsonDocument.Parse(File.ReadAllText(path), ReadOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String) continue;
                string? value = property.Value.GetString();
                if (value is null) continue;
                links[property.Name] = value;
                string decoded = WebUtility.UrlDecode(property.Name);
                if (!links.ContainsKey(decoded)) links[decoded] = value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Warnings++;
        }
    }

    private void LoadReferences(string? path)
    {
        if (path is null) return;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 16 * 1024 * 1024) return;
            using var document = JsonDocument.Parse(File.ReadAllText(path), ReadOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Object) continue;
                string? title = null, xaml = null;
                if (property.Value.TryGetProperty("title", out var titleNode) &&
                    titleNode.ValueKind == JsonValueKind.String)
                    title = titleNode.GetString();
                if (property.Value.TryGetProperty("xaml", out var xamlNode) &&
                    xamlNode.ValueKind == JsonValueKind.String)
                    xaml = xamlNode.GetString();
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(xaml) ||
                    xaml.Length > MaxXamlFile) continue;
                referenceTitles[property.Name] = title;
                referenceXaml[property.Name] = xaml;
                string decoded = WebUtility.UrlDecode(property.Name);
                if (!referenceXaml.ContainsKey(decoded))
                {
                    referenceTitles[decoded] = title;
                    referenceXaml[decoded] = xaml;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Warnings++;
        }
    }

    private static string Normalize(string text)
    {
        if (text.IndexOf('&') >= 0) text = WebUtility.HtmlDecode(text);
        if (text.Contains('\r')) text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return text;
    }

    public string LocalizeText(string? text, bool builtIn)
    {
        if (string.IsNullOrEmpty(text) || !builtIn) return text ?? "";
        if (Language == "zh-CN") return text;
        if (Language == "zh-TW") return ToTraditional(text);
        return LocalizeEnglish(text);
    }

    private string LocalizeEnglish(string text)
    {
        string normalized = Normalize(text);
        if (english.TryGetValue(normalized, out string? exact) && exact is not null) return exact;
        string trimmed = normalized.Trim();
        if (trimmed.Length != normalized.Length &&
            english.TryGetValue(trimmed, out string? trimmedValue) && trimmedValue is not null)
            return trimmedValue;
        if (normalized.StartsWith('{')) return text;
        if (normalized.Contains('\n'))
            return string.Join('\n', normalized.Split('\n').Select(LocalizeEnglish));
        var bullet = Regex.Match(text, @"^(\s*[•·]\s*)(.+)$");
        if (bullet.Success) return bullet.Groups[1].Value + LocalizeEnglish(bullet.Groups[2].Value);
        if (normalized.IndexOfAny(['。', '！', '？']) >= 0)
        {
            string[] sentences = Regex.Split(normalized, "(?<=[。！？])(?=.)");
            if (sentences.Length > 1)
                return string.Concat(sentences.Select(LocalizeEnglish));
        }
        return text;
    }

    private static string ToTraditional(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text) builder.Append(TraditionalMap.TryGetValue(c, out char mapped) ? mapped : c);
        return builder.ToString();
    }

    public string PrepareBuiltInXaml(string content)
    {
        // Keep JimmCL's reviewed corrections and independent registry paths.
        content = content
            .Replace("如果你是 Microsoft 家庭中的一员，请进入 Microsoft 家庭设置查看家庭管理者，并用家庭管理者的账号更改年龄。",
                "如果账号属于 Microsoft 家庭，请让家庭组织者在 Xbox 隐私与在线安全设置中检查并管理多人游戏权限。")
            .Replace("解决方法：点击下方按钮进入 Microsoft 账户信息设置，并更改个人资料中的年龄，使其大于 18 周岁。再进入 Xbox 隐私和在线安全，选择 Xbox 与 Windows 10 设备在线安全，把 ““您可以加入多人游戏”” 设置为 ““允许””。",
                "请保持账号出生日期准确。在 Xbox 隐私与在线安全设置中检查““您可以加入多人游戏””；儿童账号的此项权限需要由家庭组织者管理。")
            .Replace(@"HKEY_CURRENT_USER\Software\PCL", @"HKEY_CURRENT_USER\Software\JimmCL")
            .Replace("PCLRegBackup.reg", "JimmCLRegBackup.reg");
        return content;
    }

    public string ResolveUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        const string originalSuffix = "#jimmcl-original";
        if (url.EndsWith(originalSuffix, StringComparison.Ordinal))
            url = url[..^originalSuffix.Length];
        if (Language != "en-US") return url;
        string decoded = WebUtility.UrlDecode(url);
        if (links.TryGetValue(decoded, out var value) && value is not null) return value;
        if (links.TryGetValue(url, out value) && value is not null) return value;
        return url;
    }

    public bool TryGetReference(string url, out HelpItem item)
    {
        item = null!;
        if (Language != "en-US" || string.IsNullOrWhiteSpace(url) ||
            url.EndsWith("#jimmcl-original", StringComparison.Ordinal)) return false;
        string decoded = WebUtility.UrlDecode(url);
        if (!referenceXaml.TryGetValue(decoded, out var xaml) ||
            !referenceTitles.TryGetValue(decoded, out var title))
        {
            if (!referenceXaml.TryGetValue(url, out xaml) ||
                !referenceTitles.TryGetValue(url, out title)) return false;
        }
        item = new HelpItem
        {
            Id = "reference:" + url,
            RelativePath = url,
            Title = title ?? url,
            Xaml = xaml ?? "",
            BuiltIn = false,
            IsReference = true,
            ShowInSearch = false
        };
        item.Types.Add(Language == "zh-CN" ? "参考" : Language == "zh-TW" ? "參考" : "Reference");
        return true;
    }

    public HelpItem? FindByPath(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        string normalized = target.Trim().Replace('\\', '/');
        if (normalized.StartsWith('/') || normalized.Contains(':') || normalized.Contains('\0') ||
            normalized.Split('/').Any(part => part is "" or "." or "..")) return null;
        string extension = Path.GetExtension(normalized);
        if (extension.Length > 0 && !extension.Equals(".json",StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".xaml",StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var item in Items)
        {
            if (string.Equals(item.RelativePath.Replace('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase))
                return item;
            if (!item.IsEvent &&
                string.Equals(Path.ChangeExtension(item.RelativePath.Replace('\\', '/'), ".json"),
                    Path.ChangeExtension(normalized, ".json"), StringComparison.OrdinalIgnoreCase))
                return item;
        }
        return null;
    }

    private sealed class ParsedMetadata
    {
        public string Title { get; init; } = "";
        public string Description { get; init; } = "";
        public string Keywords { get; init; } = "";
        public List<string> Types { get; } = [];
        public bool ShowInSearch { get; init; } = true;
        public bool ShowInPublic { get; init; } = true;
        public bool IsEvent { get; init; }
        public string EventType { get; init; } = "";
        public string EventData { get; init; } = "";
    }

    private static bool TryParseMetadata(string raw, out ParsedMetadata metadata)
    {
        metadata = new ParsedMetadata();
        try
        {
            using var document = JsonDocument.Parse(raw, ReadOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            string? title = StringProperty(root, "Title");
            if (string.IsNullOrWhiteSpace(title)) return false;
            var types = new List<string>();
            if (root.TryGetProperty("Types", out var typesNode))
            {
                if (typesNode.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in typesNode.EnumerateArray())
                    {
                        if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } type)
                            types.Add(type);
                    }
                }
                else if (typesNode.ValueKind == JsonValueKind.String && typesNode.GetString() is { Length: > 0 } single)
                    types.Add(single);
            }
            metadata = new ParsedMetadata
            {
                Title = title,
                Description = StringProperty(root, "Description") ?? "",
                Keywords = StringProperty(root, "Keywords") ?? "",
                ShowInSearch = BoolProperty(root, "ShowInSearch", true),
                ShowInPublic = BoolProperty(root, "ShowInPublic", true),
                IsEvent = BoolProperty(root, "IsEvent", false),
                EventType = StringProperty(root, "EventType") ?? "",
                EventData = StringProperty(root, "EventData") ?? ""
            };
            metadata.Types.AddRange(types);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? StringProperty(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var node) || node.ValueKind != JsonValueKind.String) return null;
        return node.GetString();
    }

    private static bool BoolProperty(JsonElement root, string name, bool fallback)
    {
        if (!root.TryGetProperty(name, out var node)) return fallback;
        return node.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback
        };
    }

    private void LoadUserHelp(DesktopContext context, List<string> ignores)
    {
        string root;
        try { root = LegacyDirectories.Resolve(context.Data, "Help"); }
        catch (ArgumentException) { return; }
        if (!Directory.Exists(root) || IsReparsePoint(root)) return;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            if (IsReparsePoint(current)) continue;
            foreach (string child in Directory.EnumerateDirectories(current))
            {
                if (Path.GetFileName(child).StartsWith('.') || IsReparsePoint(child)) continue;
                pending.Push(child);
            }
            foreach (string file in Directory.EnumerateFiles(current))
            {
                if (IsReparsePoint(file)) continue;
                string extension = Path.GetExtension(file);
                if (extension.Equals(".helpignore", StringComparison.OrdinalIgnoreCase))
                {
                    ReadIgnoreFile(file, ignores);
                    continue;
                }
                if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase)) continue;
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (Path.GetFileNameWithoutExtension(file).Length == 0) continue;
                string? xamlPath = Path.ChangeExtension(file, ".xaml");
                string? xaml = null;
                try
                {
                    var info = new FileInfo(file);
                    if (info.Length > MaxMetadataFile) { Warnings++; continue; }
                    string raw = File.ReadAllText(file);
                    if (!TryParseMetadata(raw, out var metadata))
                    {
                        Warnings++;
                        continue;
                    }
                    if (!metadata.ShowInPublic) continue;
                    if (!metadata.IsEvent)
                    {
                        if (!File.Exists(xamlPath) || IsReparsePoint(xamlPath))
                        {
                            Warnings++;
                            continue;
                        }
                        if (new FileInfo(xamlPath).Length > MaxXamlFile)
                        {
                            Warnings++;
                            continue;
                        }
                        xaml = File.ReadAllText(xamlPath);
                    }
                    var item = new HelpItem
                    {
                        Id = "user:" + relative,
                        RelativePath = relative,
                        Title = metadata.Title,
                        Description = metadata.Description,
                        Keywords = metadata.Keywords,
                        Xaml = xaml ?? "",
                        IsEvent = metadata.IsEvent,
                        EventType = metadata.EventType,
                        EventData = metadata.EventData,
                        BuiltIn = false,
                        ShowInSearch = metadata.ShowInSearch
                    };
                    item.Types.AddRange(metadata.Types);
                    if (item.Types.Count == 0)
                        item.Types.Add(Language == "zh-TW" ? "我的說明" : Language == "zh-CN" ? "我的帮助" : "My help");
                    Items.Add(item);
                    UserCount++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Warnings++;
                }
            }
        }
    }

    private static void ReadIgnoreFile(string path, List<string> ignores)
    {
        try
        {
            if (new FileInfo(path).Length > MaxMetadataFile) return;
            foreach (string line in File.ReadLines(path))
            {
                int comment = line.IndexOf('#');
                string value = (comment >= 0 ? line[..comment] : line).Trim();
                if (value.Length > 0) ignores.Add(value);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsIgnored(string relative, List<string> ignores)
    {
        if (ignores.Count == 0) return false;
        string slash = relative.Replace('\\', '/');
        string backslash = slash.Replace('/', '\\');
        foreach (string pattern in ignores)
        {
            try
            {
                var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(150));
                if (regex.IsMatch(slash) || regex.IsMatch(backslash)) return true;
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException) { }
        }
        return false;
    }

    private void LoadBundledHelp(List<string> ignores)
    {
        string? zipPath = FindResource("Help.zip");
        if (zipPath is null) return;
        try
        {
            var info = new FileInfo(zipPath);
            if (info.Length > 512L * 1024 * 1024) return;
            var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                if (archive.Entries.Count > 50000) return;
                foreach (var entry in archive.Entries)
                {
                    if (entry.Name.Length == 0) continue;
                    if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000) continue;
                    string name = entry.FullName.Replace('\\', '/');
                    if (!SafeArchivePath(name) || name.Contains("/.") || name.StartsWith('.')) continue;
                    string extension = Path.GetExtension(name);
                    bool json = extension.Equals(".json", StringComparison.OrdinalIgnoreCase);
                    bool xaml = extension.Equals(".xaml", StringComparison.OrdinalIgnoreCase);
                    if (!json && !xaml) continue;
                    long limit = json ? MaxMetadataFile : MaxXamlFile;
                    if (entry.Length > limit || total > MaxBundledText - entry.Length) continue;
                    total += entry.Length;
                    using var stream = entry.Open();
                    using var reader = new StreamReader(stream, Encoding.UTF8, true);
                    texts[name] = reader.ReadToEnd();
                }
            }
            BundledArchiveAvailable = texts.Count > 0;
            foreach (string jsonPath in texts.Keys
                         .Where(k => k.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                if (IsIgnored(jsonPath, ignores)) continue;
                if (Game.LaunchPolicy.OnlineOnly && jsonPath is
                    "启动器/LittleSkin 外置登录使用教程.json" or "启动器/指定登录方式.json") continue;
                try
                {
                    if (!TryParseMetadata(texts[jsonPath], out var metadata))
                    {
                        Warnings++;
                        continue;
                    }
                    if (!metadata.ShowInPublic) continue;
                    string? xaml = null;
                    string xamlPath = Path.ChangeExtension(jsonPath, ".xaml");
                    if (!metadata.IsEvent && !texts.TryGetValue(xamlPath, out xaml))
                    {
                        Warnings++;
                        continue;
                    }
                    var item = new HelpItem
                    {
                        Id = "builtin:" + jsonPath,
                        RelativePath = jsonPath,
                        Title = LocalizeText(metadata.Title, true),
                        Description = LocalizeText(metadata.Description, true),
                        Keywords = LocalizeText(metadata.Keywords, true),
                        Xaml = metadata.IsEvent ? "" : PrepareBuiltInXaml(xaml ?? ""),
                        IsEvent = metadata.IsEvent,
                        EventType = metadata.EventType,
                        EventData = metadata.EventData,
                        BuiltIn = true,
                        ShowInSearch = metadata.ShowInSearch
                    };
                    foreach (string type in metadata.Types)
                    {
                        string localized = LocalizeText(type, true);
                        if (localized.Length > 0) item.Types.Add(localized);
                    }
                    if (item.Types.Count == 0)
                        item.Types.Add(Language == "zh-TW" ? "其他" : Language == "zh-CN" ? "其他" : "Other");
                    Items.Add(item);
                    BuiltInCount++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Warnings++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Warnings++;
        }
    }

    private static bool SafeArchivePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 512 || path.StartsWith('/') ||
            path.IndexOf(':') >= 0 || path.IndexOf('\0') >= 0) return false;
        foreach (string part in path.Split('/'))
        {
            if (part.Length == 0 || part.Length > 240 || part is "." or ".." ||
                part.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0 ||
                part.Any(char.IsControl)) return false;
        }
        return true;
    }

    private void AddFallbackHelp(DesktopContext context)
    {
        string category = context.T("指南", "Guides", "指南");
        AddFallback(context, category, "快速开始",
            "选择实例、调整设置并启动 Minecraft，了解主界面的主要入口。",
            "启动 实例 Java 内存 隔离 设置 下载 资源",
            [
                ("选择与启动", new[]
                {
                    context.T("在启动页选择已安装的 Minecraft 版本，然后点击启动。若列表为空，请先在资源页下载或安装一个游戏版本。",
                        "Choose an installed Minecraft version on the launch page, then start it. If the list is empty, install a version from the resources page first.",
                        "在啟動頁選擇已安裝的 Minecraft 版本，然後點擊啟動。若清單為空，請先在資源頁下載或安裝一個遊戲版本。"),
                    context.T("游戏设置中可以调整内存、版本隔离、Java 路径和额外启动参数。更改会保存到当前配置中。",
                        "Game settings include memory, instance isolation, Java path and extra launch arguments. Changes are saved to the current configuration.",
                        "遊戲設定中可以調整記憶體、版本隔離、Java 路徑和額外啟動參數。變更會儲存到目前設定中。")
                }),
                ("资源与实例", new[]
                {
                    context.T("资源页可以搜索 Mod、整合包、资源包、光影、世界和服务端插件；安装前请确认游戏版本和加载器。",
                        "Use the resources page to search mods, modpacks, resource packs, shaders, worlds and server plugins. Check the game version and loader before installing.",
                        "資源頁可以搜尋 Mod、整合包、資源包、光影、世界和伺服器外掛；安裝前請確認遊戲版本和載入器。"),
                    context.T("版本隔离可以把不同实例的存档、Mod 和配置分开存放。",
                        "Instance isolation keeps saves, mods and configuration separate for each instance.",
                        "版本隔離可以把不同實例的存檔、Mod 和設定分開存放。")
                })
            ]);
        AddFallback(context, category, "数据迁移、备份与便携包",
            "安全导入旧版偏好与媒体，创建备份，并生成只包含当前 JimmCL 程序的便携包。",
            "迁移 导入 备份 恢复 便携 导出 数据 PCL",
            [
                ("从旧版导入", new[]
                {
                    context.T("在“更多 → 数据迁移”选择旧版 PCL 或 JimmCL 数据文件夹，先预览再导入。只会读取白名单中的界面偏好、字体、主题、内存和媒体文件。",
                        "Open More → Data migration, choose a legacy PCL or JimmCL data folder, preview, then import. Only allowlisted interface preferences, fonts, theme, memory and media files are read.",
                        "在「更多 → 資料遷移」選擇舊版 PCL 或 JimmCL 資料夾，先預覽再匯入。只會讀取白名單中的介面偏好、字型、主題、記憶體和媒體檔案。"),
                    context.T("账号、令牌、密码、同意记录、命令和任意路径不会被导入；旧启动器目录保持原样，不会移动或删除任何文件。已有文件默认保留。",
                        "Accounts, tokens, passwords, consent records, commands and arbitrary paths are never imported. The old launcher folder is left unchanged and nothing is moved or deleted. Existing files are kept by default.",
                        "帳號、權杖、密碼、同意記錄、命令和任意路徑不會被匯入；舊啟動器目錄保持原樣，不會移動或刪除任何檔案。既有檔案預設保留。")
                }),
                ("备份、恢复与便携包", new[]
                {
                    context.T("备份会把安全的用户偏好、图片、音乐和自定义帮助保存为 ZIP。恢复前会检查路径、扩展名和清单，不会恢复程序文件，也不会覆盖当前 JimmCL.exe。",
                        "Backups store safe user preferences, pictures, music and custom help as a ZIP. Restore validates paths, extensions and the manifest first; it never restores executables or overwrites the running JimmCL.exe.",
                        "備份會把安全的用戶偏好、圖片、音樂和自訂說明儲存為 ZIP。還原前會檢查路徑、副檔名和清單，不會還原程式檔案，也不會覆蓋目前的 JimmCL.exe。"),
                    context.T("便携包只打包当前正在运行的 JimmCL 程序和数据，不会下载或替换为原版 PCL。解压后可作为独立启动器文件夹使用。",
                        "A portable pack bundles the running JimmCL executable and user data. It never downloads or substitutes an original PCL build.",
                        "可攜包只打包目前正在執行的 JimmCL 程式和資料，不會下載或替換為原版 PCL。解壓後可作為獨立啟動器資料夾使用。")
                })
            ]);
        AddFallback(context, category, "账号、隐私与安全",
            "了解登录信息、同意记录与导出的边界。",
            "账号 登录 密码 令牌 隐私 安全 同意 导出",
            [
                ("登录信息", new[]
                {
                    context.T("请只在官方登录页面输入 Microsoft 账号和密码。JimmCL 不会在迁移、备份或便携包中导出账号令牌、密码或本地凭据缓存。",
                        "Enter Microsoft credentials only on the official sign-in page. JimmCL never exports account tokens, passwords or local credential caches in migration, backups or portable packs.",
                        "請只在官方登入頁面輸入 Microsoft 帳號和密碼。JimmCL 不會在遷移、備份或可攜包中匯出帳號權杖、密碼或本機憑證快取。"),
                    context.T("如果更换电脑或重新安装，请重新登录。不要把自己账号的令牌或包含隐私的日志发给他人。",
                        "Sign in again after moving to another computer or reinstalling. Do not share account tokens or logs containing private information.",
                        "如果更換電腦或重新安裝，請重新登入。不要把自己帳號的權杖或包含隱私的記錄檔傳給他人。")
                })
            ]);
        AddFallback(context, category, "自定义帮助与安全渲染",
            "在数据目录的 Help 文件夹中添加自己的教程，并了解可安全显示的帮助控件。",
            "帮助 自定义 教程 Help JSON XAML 渲染 安全 helpignore",
            [
                ("创建自定义帮助", new[]
                {
                    context.T("在 JimmCL 数据目录下创建 Help 文件夹。每个帮助条目使用一个 JSON 文件保存 Title、Description、Keywords、Types 等字段；普通页面还需要同名的 XAML 文件。",
                        "Create a Help folder in the JimmCL data folder. Each entry uses a JSON file with Title, Description, Keywords and Types; a regular page also needs an XAML file with the same base name.",
                        "在 JimmCL 資料目錄下建立 Help 資料夾。每個說明項目使用一個 JSON 檔案儲存 Title、Description、Keywords、Types 等欄位；一般頁面還需要同名的 XAML 檔案。"),
                    context.T("可以用 .helpignore 文件中的正则表达式隐藏内置条目，每行一条规则，# 后面的内容视为注释。",
                        "Hide built-in entries with regular expressions in a .helpignore file, one rule per line; text after # is a comment.",
                        "可以用 .helpignore 檔案中的正規表示式隱藏內建項目，每行一條規則，# 後面的內容視為註解。"),
                    context.T("桌面版帮助使用安全的受限渲染器：支持卡片、提示、文本和按钮；不会加载任意 .NET 类型，也不会执行打开文件、执行命令、修改设置或启动游戏等事件。网页按钮只打开 http 或 https 地址。",
                        "Desktop help uses a restricted safe renderer for cards, hints, text and buttons. It never loads arbitrary .NET types or runs file, command, settings or game-launch events. Web buttons open only http or https URLs.",
                        "桌面版說明使用安全受限的渲染器：支援卡片、提示、文字和按鈕；不會載入任意 .NET 類型，也不會執行開啟檔案、執行命令、修改設定或啟動遊戲等事件。網頁按鈕只開啟 http 或 https 網址。")
                })
            ]);
        AddFallback(context, category, "多人与服务器",
            "使用陶瓦房间或 Lolia 公网映射与好友联机，并在独立目录中管理服务器。",
            "联机 多人 服务器 陶瓦 房间 端口 Lolia 插件",
            [
                ("联机与服务器", new[]
                {
                    context.T("联机页可以创建或加入陶瓦房间；房主需要先在单人世界中对局域网开放。仅把房间码分享给信任的好友。",
                        "Use the multiplayer page to host or join a Terracotta room. The host should open a singleplayer world to LAN first. Share room codes only with trusted friends.",
                        "聯機頁可以建立或加入陶瓦房間；房主需要先在單人世界開啟區域網路。只把房間碼分享給信任的好友。"),
                    context.T("服务器保存在独立目录中，默认监听回环地址并开启正版验证。开启公网映射前请设置白名单并确认端口。",
                        "Servers are kept in separate folders and listen on loopback with authentication enabled by default. Review the allowlist and port before enabling a public tunnel.",
                        "伺服器儲存在獨立目錄中，預設監聽迴路位址並開啟正版驗證。開啟公網映射前請設定白名單並確認連接埠。")
                })
            ]);
    }

    private void AddFallback(DesktopContext context, string category, string zhTitle, string zhDescription,
        string keywords, (string Title, string[] Body)[] cards)
    {
        string title = context.T(zhTitle, FallbackEnglishTitle(zhTitle), FallbackTraditionalTitle(zhTitle));
        string description = context.T(zhDescription, FallbackEnglishDescription(zhTitle), FallbackTraditionalDescription(zhTitle));
        string keywordsLocalized = context.T(keywords, FallbackEnglishKeywords(zhTitle), FallbackTraditionalKeywords(zhTitle));
        string xaml = BuildFallbackXaml(context, cards);
        var item = new HelpItem
        {
            Id = "fallback:" + zhTitle,
            RelativePath = "fallback/" + zhTitle + ".json",
            Title = title,
            Description = description,
            Keywords = keywordsLocalized,
            Xaml = xaml,
            BuiltIn = false,
            ShowInSearch = true
        };
        item.Types.Add(FallbackLocalizedType(context, category));
        Items.Add(item);
        BuiltInCount++;
    }

    private static string FallbackLocalizedType(DesktopContext context, string category) => category;

    private static string BuildFallbackXaml(DesktopContext context, (string Title, string[] Body)[] cards)
    {
        var builder = new StringBuilder();
        foreach (var card in cards)
        {
            string cardTitle = context.T(card.Title, FallbackEnglishTitle(card.Title), FallbackTraditionalTitle(card.Title));
            builder.Append("<local:MyCard Title=\"").Append(EscapeXml(cardTitle))
                .Append("\" Margin=\"0,0,0,12\"><StackPanel Margin=\"16\">");
            foreach (string paragraph in card.Body)
            {
                builder.Append("<TextBlock TextWrapping=\"Wrap\" Margin=\"0,0,0,8\" Text=\"")
                    .Append(EscapeXml(paragraph)).Append("\"/>");
            }
            builder.Append("</StackPanel></local:MyCard>");
        }
        return builder.ToString();
    }

    private static string EscapeXml(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            builder.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&apos;",
                _ => c.ToString()
            });
        }
        return builder.ToString();
    }

    private static string FallbackEnglishTitle(string zh) => zh switch
    {
        "快速开始" => "Quick start",
        "数据迁移、备份与便携包" => "Migration, backups and portable packs",
        "账号、隐私与安全" => "Accounts, privacy and safety",
        "自定义帮助与安全渲染" => "Custom help and safe rendering",
        "多人与服务器" => "Multiplayer and servers",
        "选择与启动" => "Choose and launch",
        "资源与实例" => "Resources and instances",
        "从旧版导入" => "Import from an older launcher",
        "备份、恢复与便携包" => "Backups, restore and portable packs",
        "登录信息" => "Sign-in information",
        "创建自定义帮助" => "Create custom help",
        "联机与服务器" => "Multiplayer and servers",
        _ => zh
    };

    private static string FallbackTraditionalTitle(string zh) => zh switch
    {
        "快速开始" => "快速開始",
        "数据迁移、备份与便携包" => "資料遷移、備份與可攜包",
        "账号、隐私与安全" => "帳號、隱私與安全",
        "自定义帮助与安全渲染" => "自訂說明與安全渲染",
        "多人与服务器" => "多人與伺服器",
        "选择与启动" => "選擇與啟動",
        "资源与实例" => "資源與實例",
        "从旧版导入" => "從舊版匯入",
        "备份、恢复与便携包" => "備份、還原與可攜包",
        "登录信息" => "登入資訊",
        "创建自定义帮助" => "建立自訂說明",
        "联机与服务器" => "聯機與伺服器",
        _ => zh
    };

    private static string FallbackEnglishDescription(string zh) => zh switch
    {
        "快速开始" => "Choose an instance, adjust settings and launch Minecraft.",
        "数据迁移、备份与便携包" => "Safely import legacy preferences and media, create backups and build a portable pack with the current JimmCL executable.",
        "账号、隐私与安全" => "Learn what login data, consent records and exports are never shared.",
        "自定义帮助与安全渲染" => "Add your own tutorials in the Help folder and review the safe renderer limits.",
        "多人与服务器" => "Play with friends through Terracotta or Lolia and manage servers in separate folders.",
        _ => ""
    };

    private static string FallbackTraditionalDescription(string zh) => FallbackEnglishDescription(zh) switch
    {
        "Choose an instance, adjust settings and launch Minecraft." => "選擇實例、調整設定並啟動 Minecraft。",
        "Safely import legacy preferences and media, create backups and build a portable pack with the current JimmCL executable." =>
            "安全匯入舊版偏好與媒體，建立備份並產生只包含目前 JimmCL 程式的可攜包。",
        "Learn what login data, consent records and exports are never shared." => "瞭解登入資料、同意記錄與匯出邊界。",
        "Add your own tutorials in the Help folder and review the safe renderer limits." =>
            "在 Help 資料夾加入自己的教學，並瞭解安全渲染器的限制。",
        "Play with friends through Terracotta or Lolia and manage servers in separate folders." =>
            "透過陶瓦或 Lolia 與好友遊玩，並在獨立資料夾中管理伺服器。",
        _ => ""
    };

    private static string FallbackEnglishKeywords(string zh) => zh switch
    {
        "快速开始" => "launch instance Java memory isolation settings download resources",
        "数据迁移、备份与便携包" => "migration import backup restore portable data PCL",
        "账号、隐私与安全" => "account login password token privacy safety consent export",
        "自定义帮助与安全渲染" => "help custom tutorial JSON XAML renderer safe helpignore",
        "多人与服务器" => "multiplayer server Terracotta room port Lolia plugins",
        _ => zh
    };

    private static string FallbackTraditionalKeywords(string zh) => zh switch
    {
        "快速开始" => "啟動 實例 Java 記憶體 隔離 設定 下載 資源",
        "数据迁移、备份与便携包" => "遷移 匯入 備份 還原 可攜 匯出 資料 PCL",
        "账号、隐私与安全" => "帳號 登入 密碼 權杖 隱私 安全 同意 匯出",
        "自定义帮助与安全渲染" => "說明 自訂 教學 Help JSON XAML 渲染 安全 helpignore",
        "多人与服务器" => "聯機 多人 伺服器 陶瓦 房間 連接埠 Lolia 外掛",
        _ => zh
    };

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static Dictionary<char, char> BuildTraditionalMap()
    {
        var map = new Dictionary<char, char>();
        foreach (string token in TraditionalPairs.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length == 2) map[token[0]] = token[1];
        }
        return map;
    }

    private const string TraditionalPairs =
        "这 這 个 個 为 為 设 設 语 語 简 簡 体 體 启 啟 动 動 游 遊 戏 戲 资 資 源 源 安 安 装 裝 " +
        "载 載 下 下 帮 幫 助 助 页 頁 面 面 图 圖 片 片 音 音 乐 樂 字 字 幕 幕 窗 窗 口 口 " +
        "版 版 本 本 选 選 择 擇 文 文 件 件 夹 夾 录 錄 路 路 径 徑 连 連 接 接 服 服 务 務 " +
        "器 器 插 插 世 世 界 界 存 存 档 檔 备 備 份 份 恢 恢 复 復 迁 遷 移 移 隐 隱 藏 藏 " +
        "显 顯 示 示 开 開 关 關 闭 閉 更 更 新 新 检 檢 查 查 网 網 链 鏈 按 按 钮 鈕 键 鍵 " +
        "盘 盤 鼠 鼠 标 標 击 擊 双 雙 单 單 拖 拖 输 輸 入 入 框 框 菜 菜 单 單 对 對 话 話 " +
        "错 錯 误 誤 问 問 题 題 解 解 决 決 方 方 法 法 注 注 意 意 事 事 项 項 须 須 需 需 " +
        "要 要 请 請 勿 勿 使 使 用 用 您 您 你 你 我 我 们 們 它 它 他 他 她 她 那 那 里 裡 " +
        "吗 嗎 呢 呢 吧 吧 啊 啊 啦 啦 喵 喵 没 沒 有 有 无 無 成 成 功 功 失 失 败 敗 已 已 " +
        "经 經 正 正 在 在 将 將 会 會 可 可 以 以 能 能 不 不 是 是 的 的 了 了 和 和 与 與 " +
        "及 及 或 或 者 者 但 但 如 如 果 果 因 因 所 所 由 由 于 於 从 從 到 到 把 把 被 被 " +
        "让 讓 给 給 向 向 跟 跟 比 比 较 較 最 最 第 第 一 一 二 二 三 三 四 四 五 五 六 六 " +
        "七 七 八 八 九 九 十 十 百 百 千 千 万 萬 亿 億 米 米 分 分 秒 秒 时 時 间 間 天 天 " +
        "日 日 月 月 年 年 号 號 点 點 钟 鐘 内 內 外 外 前 前 后 後 左 左 右 右 上 上 中 中 " +
        "始 始 结 結 束 束 完 完 全 全 部 部 些 些 每 每 各 各 自 自 己 己 其 其 另 另 很 很 " +
        "多 多 少 少 大 大 小 小 高 高 低 低 长 長 短 短 宽 寬 窄 窄 厚 厚 薄 薄 重 重 轻 輕 " +
        "快 快 慢 慢 早 早 晚 晚 旧 舊 老 老 好 好 坏 壞 真 真 假 假 制 製 作 作 整 整 合 合 " +
        "包 包 导 導 出 出 加 加 密 密 码 碼 账 帳 登 登 离 離 线 線 微 微 软 軟 络 絡 防 防 " +
        "火 火 墙 牆 系 系 统 統 记 記 忆 憶 处 處 理 理 缓 緩 冲 衝 清 清 删 刪 除 除 粘 粘 " +
        "贴 貼 剪 剪 切 切 板 板 截 截 屏 屏 卡 卡 驱 驅 硬 硬 固 固 模 模 组 組 光 光 影 影 " +
        "材 材 质 質 数 數 据 據 端 端 联 聯 机 機 房 房 调 調 试 試 志 誌 崩 崩 溃 潰 修 修 " +
        "启 啟 退 退 进 進 回 回 返 返 继 繼 续 續 暂 暫 停 停 等 等 待 待 度 度 速 速 率 率 " +
        "常 常 见 見 原 原 因 因 步 步 骤 驟 操 操 说 說 明 明 提 提 警 警 告 告 默 默 认 認 " +
        "保 保 应 應 确 確 定 定 取 取 消 消 打 打 浏 瀏 览 覽 搜 搜 索 索 找 找 列 列 表 表 " +
        "详 詳 情 情 类 類 别 別 指 指 南 南 科 科 工 工 具 具 箱 箱 性 性 化 化 主 主 背 背 " +
        "景 景 言 言 区 區 域 域 格 格 式 式 名 名 称 稱 描 描 述 述 句 句 子 子 者 者 标 標 " +
        "签 籤 屏 螢 台 臺 湾 灣 湾 灣 后 後 台 臺 里 裡 历 歷 史 史 云 雲 端 端 网 網 盘 盤 " +
        "硬 硬 件 件 系 系 统 統 字 字 体 體 语 語 言 語 頁 頁 面 面 帮 幫 助 助 新 新 闻 聞 " +
        "讯 訊 息 息 更 更 新 新 版 版 本 本 下 下 载 載 安 安 装 裝 卸 卸 载 載 启 啟 动 動 " +
        "退 退 出 出 关 關 闭 閉 重 重 启 啟 登 登 录 錄 登 登 出 出 账 帳 号 號 密 密 码 碼 " +
        "邮 郵 箱 箱 验 驗 证 證 权 權 限 限 隐 隱 私 私 安 安 全 全 保 保 护 護 备 備 份 份 " +
        "还 還 原 原 迁 遷 移 移 导 導 入 入 导 導 出 出 备 備 份 份 便 便 携 攜 包 包 文 文 " +
        "件 件 夹 夾 路 路 径 徑 磁 磁 盘 盤 目 目 录 錄 资 資 料 料 图 圖 片 片 音 音 乐 樂 " +
        "视 視 频 頻 屏 屏 幕 幕 截 截 图 圖 鼠 鼠 标 標 键 鍵 盘 盤 窗 窗 口 口 界 界 面 面 " +
        "按 按 钮 鈕 菜 菜 单 單 对 對 话 話 框 框 提 提 示 示 警 警 告 告 错 錯 误 誤 成 成 " +
        "功 功 失 失 败 敗 请 請 稍 稍 候 候 正 正 在 在 加 加 载 載 等 等 待 待 完 完 成 成 " +
        "取 取 消 消 确 確 认 認 是 是 否 否 继 繼 续 續 暂 暫 停 停 开 開 始 始 结 結 束 束 " +
        "刷 刷 新 新 查 查 找 找 搜 搜 索 索 显 顯 示 示 隐 隱 藏 藏 排 排 序 序 筛 篩 选 選 ";
}
