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
    internal ConfigStorageMode StorageMode { get; }
    internal bool StorageModeLocked { get; }
    internal ConfigStorageMode? PendingStorageMode { get; set; }
    internal PlayStatistics Statistics { get; }
    public CredentialVault Vault { get; }
    public HttpClient Http { get; }
    public string Root => Settings.Root;
    public string Version => Settings.Version;
    public string JavaPath => Settings.JavaPath;
    public string Language => Settings.LauncherLanguage;
    public string MotdFont => Settings.MotdFont;
    // Importing a pack can access the catalog before the download page has opened.
    static readonly (Lazy<string> CurseForge, Lazy<string> Builder) packaged =
        PackagedCatalogKeys(typeof(DesktopContext).Assembly.GetManifestResourceStream);
    string curseForgeOverride = Environment.GetEnvironmentVariable("JIMMCL_CURSEFORGE_API_KEY") ?? "";
    string builderOverride = Environment.GetEnvironmentVariable("JIMMCL_BUILDER_MOD_API_KEY") ?? "";
    public string CurseForgeKey => string.IsNullOrWhiteSpace(curseForgeOverride) ? packaged.CurseForge.Value : curseForgeOverride;
    internal string BuilderKey => string.IsNullOrWhiteSpace(builderOverride) ? packaged.Builder.Value : builderOverride;
    // Only the redistributable catalogue token is sent to Builder's public API.
    internal static string PublicBuilderKey => packaged.Builder.Value;
    internal static (Lazy<string> CurseForge, Lazy<string> Builder) PackagedCatalogKeys(Func<string, Stream?> open)
    {
        return (Key("JimmCL.CurseForge.zlib"), Key("JimmCL.Builder.zlib"));

        Lazy<string> Key(string name) => new(() =>
        {
            using var resource = open(name);
            if (resource == null) return "";
            using var stream = new System.IO.Compression.ZLibStream(resource, System.IO.Compression.CompressionMode.Decompress);
            using var reader = new StreamReader(stream, System.Text.Encoding.ASCII);
            return reader.ReadToEnd();
        });
    }
    internal async Task LoadCatalogKeysAsync()
    {
        if (string.IsNullOrWhiteSpace(curseForgeOverride) && File.Exists(Path.Combine(Data,"has-curseforge")))
            curseForgeOverride = await Vault.ReadAsync("catalog-curseforge") ?? "";
        if (string.IsNullOrWhiteSpace(builderOverride) && File.Exists(Path.Combine(Data,"has-builder")))
            builderOverride = await Vault.ReadAsync("catalog-builder") ?? "";
    }
    internal async Task StoreSourceAsync(bool builder, string value)
    {
        string name = builder ? "builder" : "curseforge";
        if (value.Length == 0) return;
        if (await Vault.SaveAsync("catalog-" + name, value))
            LocalState.Write(Path.Combine(Data, "has-" + name), [1]);
        else Status(T("系统钥匙串不可用，配置仅在本次启动有效。","Keyring unavailable. Using session settings.","系統鑰匙圈無法使用，設定僅在本次啟動有效。"));
        if (builder) builderOverride = value;
        else curseForgeOverride = value;
    }
    public string OfflineSkinPath
    {
        get => Settings.OfflineSkinPath;
        set
        {
            Settings.OfflineSkinPath = value;
            Save();
            if (!LaunchPolicy.OnlineOnly && Account.Type == "legacy") SkinChanged?.Invoke();
        }
    }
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
    static bool UsesIsolation(string root, string id, bool? local, int? mode, bool isolate) =>
        local ?? new GameEngine(root).UsesIsolation(id, mode, isolate);
    public string Instance => CaptureInstance().Resolve();
    public GameAccount Account => Accounts.Current;
    // The uploaded PNG is authoritative while the skin CDN/profile catches up.
    // Scope it to the selected account slot; never repaint another account.
    private (string Uuid, string Credential, string TextureUrl, byte[] Png, bool Slim, long UploadedAt)? appliedSkin;
    internal event Action? SkinChanged;
    internal byte[]? CurrentAppliedSkin => appliedSkin is { } skin &&
        Accounts.HasProfile && Account is { Type: "msa", AuthServer: null } &&
        Settings.ProfileCredential == skin.Credential && Settings.ProfileSkin == skin.TextureUrl &&
        string.Equals(Skins.MinecraftSkinClient.NormalizeUuid(Account.Uuid), skin.Uuid,
            StringComparison.OrdinalIgnoreCase) ? skin.Png : null;
    internal void ClearAppliedSkin() => appliedSkin = null;
    // A profile read immediately after a successful upload can still return the
    // previous texture. Never post that older PNG as a model-only change.
    internal (byte[] Png, bool Slim)? RecentSkinUpload => appliedSkin is { } skin &&
        Stopwatch.GetElapsedTime(skin.UploadedAt) < TimeSpan.FromSeconds(30) && CurrentAppliedSkin is { } png
        ? (png, skin.Slim) : null;
    internal async Task NotifySkinAppliedAsync(byte[] png, string uuid, string textureUrl, Func<bool> stillSelected, bool slim)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!stillSelected()) return;
            appliedSkin = (Skins.MinecraftSkinClient.NormalizeUuid(uuid), Settings.ProfileCredential, textureUrl, png.ToArray(),
                slim, Stopwatch.GetTimestamp());
            Settings.ProfileSkin = textureUrl;
            Save();
            SkinChanged?.Invoke();
        });
    }
    public Task<GameAccount> GetAccountAsync(CancellationToken ct) => Accounts.ResolveAsync(ct);
    public string Loader => Describe(Version).Loader;
    public DesktopContext(MainWindow window, string? dataDirectory = null, DesktopSettings? initial = null)
        : this(window, dataDirectory, initial, null, ConfigStorageMode.User) { }

    internal DesktopContext(MainWindow window, string? dataDirectory, DesktopSettings? initial, HttpMessageHandler? handler,
        ConfigStorageMode storageMode = ConfigStorageMode.User, bool storageModeLocked = false)
    {
        owner = window;
        StorageMode = storageMode;
        StorageModeLocked = storageModeLocked;
        Http = new(new WebPolicy.HttpsOnly(handler ?? new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(8), UseCookies = false
        })) { Timeout = TimeSpan.FromMinutes(10) };
        Data = dataDirectory == null ? LocalState.DataFolder() : Directory.CreateDirectory(dataDirectory).FullName;
        LocalState.ActiveDataDirectory = Data;
        Statistics = new(Data);
        Settings = initial ?? LocalState.Load(Data, StorageMode);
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
                var result = LocalState.Save(Data, Settings, StorageMode);
                saveFailed = false;
                if (result.UnsupportedSchema)
                {
                    Status(T("这份配置由更新版本的 JimmCL 写入；当前版本不会覆盖它，请升级 JimmCL 后再修改设置。",
                        "These settings were written by a newer JimmCL. This version will not overwrite them; update JimmCL before changing settings.",
                        "這份設定由更新版本的 JimmCL 寫入；目前版本不會覆寫它，請更新 JimmCL 後再修改設定。"), HintKind.Red);
                }
                else if (result.Conflicts.Count > 0)
                {
                    string fields = string.Join(", ", result.Conflicts);
                    Status(T($"检测到另一个 JimmCL 进程同时修改了配置；已保留本窗口的修改，并把磁盘上的版本另存为冲突备份。冲突项：{fields}",
                        $"Another JimmCL process changed the settings at the same time. This window's values were kept and the version on disk was archived as a conflict backup. Conflicting fields: {fields}",
                        $"偵測到另一個 JimmCL 處理程序同時修改了設定；已保留此視窗的修改，並將磁碟上的版本另存為衝突備份。衝突項目：{fields}"), HintKind.Red);
                }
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
        Accounts.IndependentClient = false;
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
    internal Task<bool> ConfirmAsync(string message, string title, string confirm, params (string Label,string Url)[] links) =>
        ShowConfirmationAsync(message,title,confirm,links,false);
    internal Task<bool> WarnAsync(string message,string title = "JimmCL",string? confirm = null) =>
        ShowConfirmationAsync(message,title,confirm ?? T("确定","OK","確定"),[],true);

    async Task<bool> ShowConfirmationAsync(string message,string title,string confirm,(string Label,string Url)[] links,bool warning)
    {
        if (!Dispatcher.UIThread.CheckAccess())
            return await Dispatcher.UIThread.InvokeAsync(() => ShowConfirmationAsync(message,title,confirm,links,warning));
        return await owner.PromptAsync(message,title,confirm,links,warning:warning);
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
            if (!reveal && Uri.TryCreate(value,UriKind.Absolute,out var uri) && WebPolicy.IsHttps(uri))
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
    public void Dispose()
    {
        Accounts.ClearProviderSession();
        Statistics.Dispose();
        Http.Dispose();
    }
}
