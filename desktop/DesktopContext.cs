using System.Diagnostics;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Platform;

namespace JimmCL.Desktop;

public sealed class DesktopContext : IDisposable
{
    readonly MainWindow owner;
    internal MainWindow Window => owner;
    public void Navigate(string id) => owner.OpenPage(id);
    public void ShowDetail(string title, Control body) => owner.ShowDetail(title,body);
    public void ReplaceDetail(string title, Control body) => owner.ReplaceDetail(title, body);
    public void Back() => owner.Back();
    internal Accounts Accounts { get; }
    public DesktopSettings Settings { get; }
    public string Data { get; }
    public CredentialVault Vault { get; }
    public HttpClient Http { get; }
    public string Root => Settings.Root;
    public string Version => Settings.Version;
    public string JavaPath => Settings.JavaPath;
    public string Language => Settings.LauncherLanguage;
    public string MotdFont => Settings.MotdFont;
    // Importing a pack can access the catalog before the download page has opened.
    static readonly Lazy<string> packagedKey = new(PackagedCurseForgeKey);
    string curseForgeOverride = Environment.GetEnvironmentVariable("JIMMCL_CURSEFORGE_API_KEY") ?? "";
    public string CurseForgeKey => string.IsNullOrWhiteSpace(curseForgeOverride) ? packagedKey.Value : curseForgeOverride;
    static string PackagedCurseForgeKey()
    {
        using var resource = typeof(DesktopContext).Assembly.GetManifestResourceStream("JimmCL.CurseForge.zlib");
        if (resource == null) return "";
        using var stream = new System.IO.Compression.ZLibStream(resource, System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(stream, System.Text.Encoding.ASCII);
        return reader.ReadToEnd();
    }
    // Builder catalog credentials are resolved per request in ResourcesUi/BuilderApi.cs.
    // They are intentionally not held in a long-lived field on this context.
    internal async Task LoadCatalogKeysAsync()
    {
        if (string.IsNullOrWhiteSpace(curseForgeOverride) && File.Exists(Path.Combine(Data,"has-curseforge")))
            curseForgeOverride = await Vault.ReadAsync("catalog-curseforge") ?? "";
    }
    internal async Task StoreSourceAsync(bool builder, string value)
    {
        string name = builder ? "builder" : "curseforge";
        if (value.Length == 0) return;
        if (await Vault.SaveAsync("catalog-" + name, value))
            LocalState.Write(Path.Combine(Data, "has-" + name), [1]);
        else Status(T("系统钥匙串不可用，配置仅在本次启动有效。","Keyring unavailable. Using session settings.","系統鑰匙圈無法使用，設定僅在本次啟動有效。"));
        if (!builder) curseForgeOverride = value;
    }
    public string OfflineSkinPath { get => Settings.OfflineSkinPath; set { Settings.OfflineSkinPath = value; Save(); } }
    // Snapshot mutable settings on the UI thread. Automatic isolation can
    // read several inherited profiles and is resolved on the scan thread.
    internal readonly record struct InstanceLocation(string Root, string Version, bool? Custom, int? Mode, bool Isolate)
    {
        internal string Resolve() => Version.Length == 0 || !UsesIsolation(Root, Version, Custom, Mode, Isolate)
            ? Root : Path.Combine(Root, "versions", Version);
    }
    internal InstanceLocation CaptureInstance() =>
        new(Root, Version, Version.Length == 0 ? null : For(Version).Isolate, Settings.IsolationMode, Settings.Isolate);
    internal bool UsesIsolation(string id) => UsesIsolation(Root, id, For(id).Isolate, Settings.IsolationMode, Settings.Isolate);
    static bool UsesIsolation(string root, string id, bool? local, int? mode, bool isolate)
    {
        if (local is bool custom) return custom;
        if (mode is not (1 or 2 or 3)) return isolate;
        var description = new GameEngine(root).Describe(id);
        bool modded = description.Loader.Length != 0;
        bool preview = false;
        if (mode != 1)
        {
            try
            {
                string file = Path.Combine(root,"versions",id,id + ".json");
                using var metadata = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file));
                preview = metadata.RootElement.TryGetProperty("type",out var type) && type.GetString() is "snapshot" or "old_alpha" or "old_beta";
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { }
        }
        return mode switch { 1 => modded, 2 => preview, _ => modded || preview };
    }
    public string Instance => CaptureInstance().Resolve();
    public GameAccount Account => Accounts.Current;
    public Task<GameAccount> GetAccountAsync(CancellationToken ct) => Accounts.ResolveAsync(ct);
    public string Loader => Describe(Version).Loader;
    public DesktopContext(MainWindow window, string? dataDirectory = null, DesktopSettings? initial = null)
        : this(window, dataDirectory, initial, null) { }

    internal DesktopContext(MainWindow window, string? dataDirectory, DesktopSettings? initial, HttpMessageHandler? handler)
    {
        owner = window;
        Http = new(handler ?? new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(8), UseCookies = false
        }) { Timeout = TimeSpan.FromMinutes(10) };
        Data = dataDirectory == null ? LocalState.DataFolder() : Directory.CreateDirectory(dataDirectory).FullName;
        Settings = initial ?? LocalState.Load(Data);
        Vault = new(Data);
        Accounts = new(this);
        // A configured volume may be offline. Only provision our own default
        // directory; an unavailable game folder must not prevent opening settings.
        if (Root == Path.Combine(Data, ".minecraft"))
        {
            try { Directory.CreateDirectory(Root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"JimmCL/{Updates.UpdateReleaseParser.CurrentVersion()} (+https://github.com/J1mmyGu0/JimmCL)");
    }

    public InstanceSettings For(string id)
    {
        string path = Path.Combine(Root,"versions",id);
        if (!Settings.Instances.TryGetValue(path, out var result)) Settings.Instances[path] = result = new();
        return result;
    }

    public (string Minecraft, string Loader) Describe(string id) => new GameEngine(Root).Describe(id);

    public string T(string zh, string en, string tw) => Language switch { "en-US" => en, "zh-TW" => tw, _ => zh };
    readonly object saveGate = new();
    bool saveFailed;
    public void Save()
    {
        // Keep the edit in memory. A later save (including close) retries the full snapshot.
        lock (saveGate)
        {
            try
            {
                LocalState.Save(Data, Settings);
                saveFailed = false;
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (saveFailed) return;
                saveFailed = true;
            }
        }
        Status(T("设置未保存，请检查 JimmCL 数据目录的写入权限和剩余空间。",
            "Settings were not saved. Check write access and free space in the JimmCL data folder.",
            "設定未儲存，請檢查 JimmCL 資料夾的寫入權限和剩餘空間。"), HintKind.Red);
    }
    public void Status(string message) => Status(message, HintKind.Blue);
    internal void Status(string message, HintKind kind)
    {
        if (Dispatcher.UIThread.CheckAccess()) owner.Report(message, kind);
        else Dispatcher.UIThread.Post(() => owner.Report(message, kind));
    }
    public void Refresh() => Dispatcher.UIThread.Post(owner.RefreshPage);
    public void SelectVersion(string id, bool? isolate = null)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => SelectVersion(id, isolate)); return; }
        if (id is "." or ".." || id.IndexOfAny(['/','\\',':','\0']) >= 0) throw new ArgumentException(nameof(id));
        Clients.ClientPreferences.For(this).Select();
        Settings.Version = id;
        if (isolate.HasValue) For(id).Isolate = isolate;
        Save();
    }
    public Task InstallAsync(string version, CancellationToken ct) =>
        new GameEngine(Root).InstallAsync(version,owner.TaskProgress(),ct);
    public Task<string> InstallLoaderAsync(string mcId, string loader, string loaderVersion, CancellationToken ct) =>
        new GameEngine(Root).InstallLoaderAsync(mcId,loader,loaderVersion,owner.TaskProgress(),ct);

    public async Task<string?> ChooseFileAsync() =>
        (await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false })).FirstOrDefault()?.TryGetLocalPath();
    public async Task<string?> ChooseFolderAsync() =>
        (await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false })).FirstOrDefault()?.TryGetLocalPath();

    public Task<bool> ConfirmAsync(string message) => ConfirmAsync(message, "JimmCL",T("确定","OK","確定"));
    internal async Task<bool> ConfirmAsync(string message, string title, string confirm, params (string Label,string Url)[] links)
    {
        if (!Dispatcher.UIThread.CheckAccess())
            return await Dispatcher.UIThread.InvokeAsync(() => ConfirmAsync(message,title,confirm,links));
        return await owner.PromptAsync(message,title,confirm,links);
    }
    public void Open(string value) => OpenTarget(value, false);
    public void RevealFile(string path) => OpenTarget(path, true);

    internal static ProcessStartInfo FolderCommand(string path, bool reveal)
    {
        string target = Path.GetFullPath(path);
        var start = new ProcessStartInfo { UseShellExecute = false };
        if (OperatingSystem.IsWindows())
        {
            start.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (reveal) start.ArgumentList.Add("/select,");
        }
        else if (OperatingSystem.IsMacOS())
        {
            start.FileName = "/usr/bin/open";
            if (reveal) start.ArgumentList.Add("-R");
        }
        else
        {
            start.FileName = "xdg-open";
            if (reveal) target = Path.GetDirectoryName(target)!;
        }
        start.ArgumentList.Add(target);
        return start;
    }

    void OpenTarget(string value, bool reveal)
    {
        try
        {
            if (Path.IsPathFullyQualified(value) && (reveal ? File.Exists(value) : Directory.Exists(value)))
            {
                using var folder = Process.Start(FolderCommand(value, reveal));
                return;
            }
            if (!reveal && Uri.TryCreate(value,UriKind.Absolute,out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps ||
                 (uri.Scheme == Uri.UriSchemeHttp && uri.Host.Equals("www.ddmine.qd.je", StringComparison.OrdinalIgnoreCase) &&
                  uri.IsDefaultPort && uri.UserInfo.Length == 0)))
            {
                using var browser = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return;
            }
            Status(T("请检查地址或文件夹。","Check the address or folder.","請檢查網址或資料夾。"), HintKind.Red);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Status(T("无法打开，请检查访问权限和默认应用。","Could not open this location. Check permissions and default apps.",
                "無法開啟，請檢查存取權限和預設應用程式。"), HintKind.Red);
        }
    }
    public void Dispose() => Http.Dispose();
}
