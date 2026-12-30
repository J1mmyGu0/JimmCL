using System.Net.Http;
using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.Updates;

public sealed class UpdateService(DesktopContext context)
{
    private readonly object gate = new();
    private int busy;
    private StagedUpdate? prepared;
    private bool exiting;
    private int detectedSource;
    private int preparedSource;
    private string? lastNotes;
    private string? lastVersion;
    private sealed record UpdateStatus(string Zh, string En, string Tw, string? Detail);
    private UpdateStatus? statusMessage;
    private string? lastReportedText;
    private event Action? StatusChanged;

    public string CurrentVersion => UpdateReleaseParser.CurrentVersion();
// Release feeds require numeric x.y.z, so the custom build label (e.g. 2.1.0D)
    // lives in InformationalVersion and is shown as-is when it differs from the feed version.
    internal string DisplayVersion
    {
        get
        {
            string? informational = typeof(UpdateService).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            string raw = (informational ?? "").Split('+')[0].Trim();
            if (raw.Length > 0 && raw != CurrentVersion) return raw;
            return CurrentVersion.EndsWith(".0", StringComparison.Ordinal)
                ? CurrentVersion[..^2] : CurrentVersion;
        }
    }

    private string T(string zh, string en, string tw) => context.T(zh, en, tw);

    // The service survives language changes. Translate when a panel or a hint reads the status.
    private string StatusText
    {
        get
        {
            var value = statusMessage;
            if (value == null) return T("尚未检查更新", "Not checked yet", "尚未檢查更新");
            // Keep the user-visible status fully localized. Raw exception text
            // is diagnostic-only and must not leak an English suffix into zh-*.
            return T(value.Zh, value.En, value.Tw);
        }
    }

    private void SetStatus(string zh, string en, string tw, string? detail = null, bool notify = true, HintKind kind = HintKind.Blue)
    {
        var value = statusMessage = new UpdateStatus(zh, en, tw, detail);
        if (notify)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(value, statusMessage)) return;
                lastReportedText = StatusText;
                context.Window.Report(lastReportedText, detail == null ? kind : HintKind.Red);
            });
        }
        NotifyStatusChanged();
    }

    internal void RefreshReportedStatus()
    {
        void Apply()
        {
            if (statusMessage is null || lastReportedText is null) return;
            string previous = lastReportedText;
            string current = StatusText;
            if (string.Equals(previous, current, StringComparison.Ordinal)) return;
            lastReportedText = current;
            context.Window.ReplaceReportedStatus(previous, current);
        }
        if (Dispatcher.UIThread.CheckAccess()) Apply();
        else Dispatcher.UIThread.Post(Apply);
    }

    private void NotifyStatusChanged()
    {
        try { StatusChanged?.Invoke(); } catch { }
    }

    public Control Panel()
    {
        var title = Label(T("更新设置", "Update settings", "更新設定"), 13.5, true);
        title.VerticalAlignment = VerticalAlignment.Top;
        title.Margin = new Thickness(15, 10, 15, 0);

        var version = Label($"JimmCL {DisplayVersion}", 19, true);
        version.Classes.Add("versionHeading");
        var status = Label(LaunchPolicy.OnlineOnly
            ? T("正版登录版（r）", "Microsoft sign-in only (r)", "正版登入版（r）")
            : StatusText, 13);
        status.Opacity = .74;
        var details = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { version, status } };
        var icon = new Image { Width = 48, Height = 48, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.AttachedToVisualTree += (_, _) =>
        {
            try { icon.Source = new Avalonia.Media.Imaging.Bitmap(Path.Combine(AppContext.BaseDirectory, "Images", "Branding", "JimmCL.png")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { icon.IsVisible = false; }
        };
        icon.DetachedFromVisualTree += (_, _) =>
        {
            var previous = icon.Source as IDisposable;
            icon.Source = null;
            previous?.Dispose();
        };
        Grid.SetColumn(details, 1);
        var header = new Grid { ColumnDefinitions = new("Auto,*"), Children = { icon, details } };
        // Both editions share a profile. Never bind controls that could change the standard edition's preferences.
        if (LaunchPolicy.OnlineOnly)
        {
            var notice = Label(T(
                "此版本仅支持微软正版登录，独立发布，不接收普通版更新。",
                "This edition requires Microsoft sign-in and does not receive standard edition updates.",
                "此版本僅支援微軟正版登入，獨立發佈，不接收普通版更新。"), 13);
            notice.Name = "OnlineOnlyUpdateNotice";
            notice.Margin = new Thickness(21, 38, 21, 18);
            header.Margin = new Thickness(21, 18, 21, 16);
            return Layout(Card(new Grid { Children = { title, notice } }), Card(header));
        }

        var source = Selector(context.Settings.UpdateSource, T("智能检测", "Automatic", "智慧偵測"), "GitHub", "GitCode");
        var mode = Selector(context.Settings.UpdateMode,
            T("后台下载并在退出后自动更新", "Download in background and install after exit", "背景下載並在結束後自動更新"),
            T("自动检查，仅提醒我", "Automatically check and notify me", "自動檢查，僅提醒我"),
            T("关闭自动更新检查", "Disable automatic update checks", "關閉自動更新檢查"));
        var options = new StackPanel
        {
            Margin = new Thickness(21, 38, 21, 14),
            Children =
            {
                Setting(T("更新来源", "Update source", "更新來源"), source),
                Setting(T("自动更新设置", "Automatic updates", "自動更新設定"), mode)
            }
        };
        var settings = Card(new Grid { Children = { title, options } });
        var check = new Button
        {
            Content = T("检查更新", "Check for updates", "檢查更新"), Width = 145, Height = 34,
            Padding = new Thickness(5, 0), Classes = { "primary" }
        };
        var notes = new Button
        {
            Content = T("查看更新日志", "View release notes", "查看更新日誌"),
            Width = 145, Height = 34, Padding = new Thickness(5, 0)
        };
        check.Click += async (_, _) => await RunCheckAsync(true, CancellationToken.None);
        notes.Click += (_, _) => OpenReleasePage();
        var actions = new WrapPanel
        {
            Margin = new Thickness(0, 13, 0, 6), ItemSpacing = 8, LineSpacing = 6,
            Children = { check, notes }
        };
        var info = Card(new StackPanel { Margin = new Thickness(21, 18, 21, 16), Children = { header, actions } });
        void Refresh()
        {
            void Apply()
            {
                status.Text = StatusText;
                ToolTip.SetTip(status, PreparedText());
                ToolTip.SetTip(notes, NotesText());
                ToolTip.SetTip(mode, ModeDescription(mode.SelectedIndex));
                ToolTip.SetTip(source, source.SelectedIndex == 0
                    ? T("根据地区选择更新源，首选来源不可用时尝试另一个来源。",
                        "Prefer the source for your region and try the other one if unavailable.",
                        "根據地區選擇更新來源，首選來源無法使用時嘗試另一個來源。")
                    : T("仅从所选来源检查和下载。", "Only check and download from the selected source.", "僅從所選來源檢查和下載。"));
                check.IsEnabled = source.IsEnabled = Volatile.Read(ref busy) == 0;
            }
            if (Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        }
        void Change(bool switchingSource)
        {
            int next = switchingSource ? source.SelectedIndex : mode.SelectedIndex;
            int previous = switchingSource ? context.Settings.UpdateSource : context.Settings.UpdateMode;
            if (next is < 0 or > 2 || next == previous) return;
            try
            {
                if (switchingSource) context.Settings.UpdateSource = next;
                else context.Settings.UpdateMode = next;
                context.Save();
            }
            catch (Exception ex)
            {
                // Restore the model before resetting the selector, which may synchronously raise SelectionChanged.
                if (switchingSource)
                {
                    context.Settings.UpdateSource = previous;
                    source.SelectedIndex = previous;
                }
                else
                {
                    context.Settings.UpdateMode = previous;
                    mode.SelectedIndex = previous;
                }
                SetStatus("保存更新设置失败", "Could not save update settings", "儲存更新設定失敗", detail: ex.Message);
                return;
            }
            StagedUpdate? cancelled = null;
            lock (gate)
            {
                if (switchingSource)
                {
                    detectedSource = 0;
                    lastVersion = lastNotes = null;
                    if (prepared == null) statusMessage = null;
                }
                if ((switchingSource || next != 0) && prepared is { UserApproved: false })
                {
                    cancelled = prepared;
                    prepared = null;
                }
            }
            if (cancelled != null)
            {
                _ = Task.Run(() => UpdateInstaller.TryDeleteDirectory(cancelled.Directory));
                SetStatus("已取消退出后安装更新。", "The scheduled update was canceled.", "已取消結束後安裝更新。");
            }
            Refresh();
        }
        mode.SelectionChanged += (_, _) => Change(false);
        source.SelectionChanged += (_, _) => Change(true);
        status.AttachedToVisualTree += (_, _) => { StatusChanged += Refresh; Refresh(); };
        status.DetachedFromVisualTree += (_, _) => StatusChanged -= Refresh;
        return Layout(settings, info);
    }

    private static ScrollViewer Layout(Control settings, Control info) => new()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        Content = new StackPanel { Margin = new Thickness(25, 25, 25, 10), Spacing = 14, Children = { settings, info } }
    };

    private static ComboBox Selector(int selected, params string[] choices) => new()
    {
        ItemsSource = choices, SelectedIndex = selected is >= 0 and <= 2 ? selected : 0,
        HorizontalAlignment = HorizontalAlignment.Stretch, Height = 30
    };

    private static Grid Setting(string caption, ComboBox editor)
    {
        var label = Label(caption, 13);
        label.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(editor, 1);
        return new Grid { Margin = new Thickness(0, 0, 0, 8), ColumnDefinitions = new("143,*"), Children = { label, editor } };
    }

    private string ModeDescription(int mode) => mode switch
    {
        0 => T("启动后在后台检查并下载更新；退出程序后自动安装并保留回滚副本。",
            "Checks and downloads updates in the background after startup; installs after exit and keeps a rollback copy.",
            "啟動後在背景下載更新；結束程式後自動安裝並保留回復副本。"),
        1 => T("启动后只提醒新版本，手动检查时可选择下载安装。",
            "Shows a notification at startup. Check manually to download and install.",
            "啟動後只提醒新版本，手動檢查時可選擇下載安裝。"),
        _ => T("不自动检查更新，仍可手动检查并打开发布页。",
            "Automatic update checks are disabled; manual checks and the release page remain available.",
            "關閉自動檢查更新，仍可手動檢查並開啟發佈頁。")
    };

    private string PreparedText()
    {
        StagedUpdate? update;
        string? latest;
        lock (gate)
        {
            update = prepared;
            latest = lastVersion;
        }
        if (update is not null)
            return T($"待安装版本：{update.Tag}（退出后自动更新）",
                $"Ready to install: {update.Tag} (installs after exit)",
                $"待安裝版本：{update.Tag}（結束後自動更新）");
        return latest is null ? "" :
            T($"已发现版本：{latest}", $"Latest release: {latest}", $"已發現版本：{latest}");
    }

    private string NotesText()
    {
        string? body;
        lock (gate) body = lastNotes;
        if (body is null)
            return T("检查更新后将在此显示发布说明。", "Release notes appear here after checking for updates.",
                "檢查更新後將在此顯示發佈說明。");
        string notes = UpdateReleaseParser.SelectReleaseNotes(body, context.Language) ?? "";
        return notes.Length > 0 ? notes : T("暂无更新内容。", "No release notes.", "暫無更新內容。");
    }

    private string BuildPrompt(UpdateReleaseInfo release)
    {
        string message = T($"JimmCL {release.Tag} 可用。要下载并在退出后安装吗？",
            $"JimmCL {release.Tag} is available. Download it and install after exit?",
            $"JimmCL {release.Tag} 可用。要下載並在結束後安裝嗎？");
        string notes = UpdateReleaseParser.SelectReleaseNotes(release.Notes, context.Language) ?? "";
        message += "\n\n" + T("更新内容", "Release notes", "更新內容") + "\n" +
            (notes.Length > 0 ? notes : T("暂无更新内容。", "No release notes.", "暫無更新內容。"));
        return message;
    }

    public Task CheckOnStartupAsync(CancellationToken ct)
    {
        if (LaunchPolicy.OnlineOnly || ct.IsCancellationRequested) return Task.CompletedTask;
        int mode = context.Settings.UpdateMode;
        if (mode is not (0 or 1)) return Task.CompletedTask;
        return RunCheckAsync(false, ct);
    }

    private async Task RunCheckAsync(bool manual, CancellationToken ct)
    {
        if (LaunchPolicy.OnlineOnly) return;
        if (Interlocked.Exchange(ref busy, 1) != 0)
        {
            if (manual)
                SetStatus("正在检查或下载更新，请稍候。",
                    "An update check or download is already in progress.",
                    "正在檢查或下載更新，請稍候。");
            return;
        }
        NotifyStatusChanged();
        try
        {
            await RunCheckCoreAsync(manual, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            SetStatus("文件下载已取消", "The update download was canceled", "檔案下載已取消", notify: manual);
        }
        catch (Exception ex)
        {
            SetStatus("检查更新失败", "Update check failed", "檢查更新失敗", detail: ex.Message, notify: manual);
        }
        finally
        {
            Interlocked.Exchange(ref busy, 0);
            NotifyStatusChanged();
        }
    }

    private int PreferredSource()
    {
        if (context.Settings.UpdateSource is 1 or 2) return context.Settings.UpdateSource;
        // Prefer the user's selected region. No external IP geolocation request is needed.
        try
        {
            var region = string.IsNullOrWhiteSpace(context.Settings.Region)
                ? System.Globalization.RegionInfo.CurrentRegion
                : new System.Globalization.RegionInfo(context.Settings.Region);
            return region.TwoLetterISORegionName == "CN" ? 2 : 1;
        }
        catch (ArgumentException) { return 1; }
    }

    private async Task<UpdateReleaseInfo?> ReadReleaseAsync(int source, CancellationToken ct)
    {
        bool gitCode = source == 2;
        string api = gitCode ? UpdateReleaseParser.GitCodeLatestUrl : UpdateReleaseParser.LatestReleaseUrl;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, api);
        request.Headers.TryAddWithoutValidation("User-Agent", "JimmCL-Desktop-Updater/" + CurrentVersion);
        request.Headers.TryAddWithoutValidation("Accept", gitCode ? "application/json" : "application/vnd.github+json");
        using var response = await context.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (gitCode && response.RequestMessage?.RequestUri?.AbsoluteUri != api)
            throw new InvalidDataException("Unexpected GitCode metadata redirect");
        if (response.Content.Headers.ContentLength is long length && length > 4 * 1024 * 1024)
            throw new InvalidDataException("Release metadata is too large");
        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), timeout.Token)) > 0)
        {
            if (memory.Length + read > 4 * 1024 * 1024)
                throw new InvalidDataException("Release metadata is too large");
            memory.Write(buffer, 0, read);
        }
        string json = new UTF8Encoding(false, true).GetString(memory.ToArray());
        return gitCode ? UpdateReleaseParser.ParseGitCodeLatest(json, CurrentVersion) :
            UpdateReleaseParser.ParseLatest(json, CurrentVersion);
    }

    private async Task<(int Source, UpdateReleaseInfo? Release, UpdateCandidate? Candidate)> FindUpdateAsync(
        int selection, CancellationToken ct)
    {
        var platform = UpdatePlatform.Current();
        int preferred = PreferredSource();
        int[] order = selection is 1 or 2 ? [selection] : [preferred, 3 - preferred];
        UpdateReleaseInfo? missing = null;
        int reachable = 0;
        foreach (var source in order)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var release = await ReadReleaseAsync(source, ct);
                if (release == null)
                {
                    if (reachable == 0) reachable = source;
                    continue;
                }
                var candidate = platform == null ? null : UpdateReleaseParser.MatchCandidate(release, platform);
                if (candidate != null) return (source, release, candidate);
                // A mirror may still be publishing the package for this platform.
                if (missing == null || UpdateReleaseParser.IsNewerVersion(release.Version, missing.Version))
                    missing = release;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or IOException or InvalidDataException
                or System.Text.Json.JsonException or ArgumentException or FormatException or InvalidOperationException)
            {
                if (order.Length == 1) throw;
            }
        }
        if (missing != null) return (missing.FromGitCode ? 2 : 1, missing, null);
        if (reachable != 0) return (reachable, null, null);
        throw new IOException(T("GitHub 和 GitCode 暂无可用的更新信息。", "No usable update metadata from GitHub or GitCode.",
            "GitHub 和 GitCode 暫無可用的更新資訊。"));
    }

    private async Task RunCheckCoreAsync(bool manual, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int currentMode = context.Settings.UpdateMode;
        int selection = context.Settings.UpdateSource;
        if (!manual && currentMode is not (0 or 1)) return;
        SetStatus("正在检查更新……", "Checking for updates...", "正在檢查更新……", notify: false);
        var (source, release, candidate) = await FindUpdateAsync(selection, ct);
        ct.ThrowIfCancellationRequested();
        if (selection != context.Settings.UpdateSource || (!manual && context.Settings.UpdateMode == 2)) return;
        lock (gate)
        {
            detectedSource = source;
            lastNotes = release?.Notes;
            lastVersion = release?.Tag;
        }
        if (release is null)
        {
            SetStatus("当前已是本仓库的最新发布版本。",
                "JimmCL is up to date with the latest stable release.",
                "目前已是本儲存庫的最新發佈版本。", notify: manual, kind: HintKind.Green);
            return;
        }
        if (candidate is null)
        {
            string channel = source == 2 ? "GitCode" : "GitHub";
            string platform = UpdatePlatform.Current()?.Id ?? System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
            SetStatus(
                $"{channel} 暂未提供适合这台电脑的 JimmCL {release.Tag} 更新包（{platform}），已保留当前版本。",
                $"{channel} has no JimmCL {release.Tag} update for this computer ({platform}). Your current version is unchanged.",
                $"{channel} 暫未提供適合這台電腦的 JimmCL {release.Tag} 更新套件（{platform}），已保留目前版本。", notify: manual);
            return;
        }

        SetStatus($"发现新版本 · {release.Tag}",
            $"Update available · {release.Tag}",
            $"發現新版本 · {release.Tag}", notify: false);
        StagedUpdate? existing;
        lock (gate) existing = prepared;
        if (!manual && (currentMode != 0 || context.Settings.UpdateMode != 0))
        {
            string notice = T(
                $"JimmCL {release.Tag} 可用。当前更新设置为仅提醒；可在更新页面手动检查并安装更新。",
                $"JimmCL {release.Tag} is available. Update checks are set to notify only; open the Updates page to download and install it manually.",
                $"JimmCL {release.Tag} 可用。目前更新設定為僅提醒；可在更新頁面手動檢查並安裝更新。");
            string notes = UpdateReleaseParser.SelectReleaseNotes(release.Notes, context.Language) ?? "";
            notice += "\n\n" + T("更新内容", "Release notes", "更新內容") + "\n" +
                (notes.Length > 0 ? notes : T("暂无更新内容。", "No release notes.", "暫無更新內容。"));
            await context.ConfirmAsync(notice);
            SetStatus($"发现新版本 · {release.Tag}",
                $"Update available · {release.Tag}",
                $"發現新版本 · {release.Tag}", notify: false);
            return;
        }
        if (existing is not null && preparedSource == source && string.Equals(existing.Tag, release.Tag, StringComparison.Ordinal) &&
            existing.ArchiveName == candidate.Archive.Name &&
            existing.ArchiveSize == candidate.Archive.Size &&
            (candidate.Sha256.Length == 0 || existing.ArchiveSha256 == candidate.Sha256) &&
            await Task.Run(() => UpdateInstaller.VerifyStaged(existing!, out _), ct))
        {
            SetStatus(
                $"JimmCL {release.Tag} 已下载并校验，关闭后重新打开即可完成更新。",
                $"JimmCL {release.Tag} has been downloaded and verified. Exit and reopen JimmCL to finish updating.",
                $"JimmCL {release.Tag} 已下載並校驗，關閉後重新開啟即可完成更新。", kind: HintKind.Green);
            return;
        }

        if (manual)
        {
            bool accepted = await context.ConfirmAsync(BuildPrompt(release));
            if (!accepted)
            {
                SetStatus($"JimmCL {release.Tag} 可用，已暂不下载。",
                    $"JimmCL {release.Tag} is available; download skipped.",
                    $"JimmCL {release.Tag} 可用，已暫不下載。");
                return;
            }
        }

        if (selection != context.Settings.UpdateSource || (!manual && context.Settings.UpdateMode != 0)) return;
        SetStatus($"正在后台下载 JimmCL {release.Tag} 更新……",
            $"Downloading JimmCL {release.Tag} in the background...",
            $"正在背景下載 JimmCL {release.Tag} 更新……");
        var staged = await UpdateInstaller.StageAsync(context, release, candidate, manual, ct);
        StagedUpdate? previous;
        bool canceled;
        lock (gate)
        {
            canceled = exiting || ct.IsCancellationRequested || selection != context.Settings.UpdateSource ||
                (!manual && context.Settings.UpdateMode != 0);
            previous = prepared;
            if (!canceled) { prepared = staged; preparedSource = source; }
        }
        if (canceled)
        {
            UpdateInstaller.TryDeleteDirectory(staged.Directory);
            SetStatus("已取消退出后安装更新。",
                "The scheduled update was canceled.",
                "已取消結束後安裝更新。");
            return;
        }
        if (previous is not null &&
            !string.Equals(previous.Directory, staged.Directory, StringComparison.Ordinal))
            UpdateInstaller.TryDeleteDirectory(previous.Directory);
        SetStatus(
            $"JimmCL {release.Tag} 已下载并校验，关闭后重新打开即可完成更新。",
            $"JimmCL {release.Tag} has been downloaded and verified. Exit and reopen JimmCL to finish updating.",
            $"JimmCL {release.Tag} 已下載並校驗，關閉後重新開啟即可完成更新。", kind: HintKind.Green);
    }

    private void OpenReleasePage()
    {
        int source = context.Settings.UpdateSource;
        if (source is not (1 or 2)) source = detectedSource != 0 ? detectedSource : PreferredSource();
        string url = source == 2 ? UpdateReleaseParser.GitCodeReleasesUrl : UpdateReleaseParser.DefaultReleasesUrl;
        try { context.Open(url); }
        catch (Exception ex)
        {
            SetStatus("无法打开发布页", "Could not open the release page", "無法開啟發佈頁", detail: ex.Message);
        }
    }

    public void OnExit()
    {
        if (LaunchPolicy.OnlineOnly) return;
        StagedUpdate? update;
        lock (gate)
        {
            if (exiting) return;
            exiting = true;
            update = prepared;
            prepared = null;
        }
        if (update is null) return;
        try
        {
            if (!update.UserApproved && context.Settings.UpdateMode != 0)
            {
                UpdateInstaller.TryDeleteDirectory(update.Directory);
                SetStatus("已取消退出后安装更新。", "The scheduled update was canceled.",
                    "已取消結束後安裝更新。");
                return;
            }
            if (!UpdateInstaller.VerifyStaged(update, out string reason))
            {
                SetStatus("更新文件已变化，已取消替换。",
                    "The staged update changed; replacement was canceled.",
                    "更新檔案已變更，已取消取代。", detail: reason);
                return;
            }
            if (!IsLauncherProcess(update.TargetPath))
            {
                SetStatus("当前宿主不是 JimmCL，已跳过自动替换。",
                    "The current process is not JimmCL; automatic replacement was skipped.",
                    "目前宿主不是 JimmCL，已略過自動取代。");
                return;
            }
            if (!UpdateInstaller.LaunchInstaller(update, out string? error))
            {
                SetStatus("无法启动更新安装程序，当前版本保持不变。",
                    "Could not start the update installer; the current version was kept.",
                    "無法啟動更新安裝程式，目前版本保持不變。", detail: error);
                return;
            }
            SetStatus("退出后将自动安装更新。", "The update will be installed after exit.",
                "結束後將自動安裝更新。");
        }
        catch (Exception ex)
        {
            SetStatus("更新安装准备失败，当前版本保持不变。",
                "Could not prepare the update installation; the current version was kept.",
                "更新安裝準備失敗，目前版本保持不變。", detail: ex.Message);
        }
    }

    private static bool IsLauncherProcess(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Only the standalone Windows host sets the desktop entry assembly and
            // identifies itself as WindowsHost, even if the user renamed the file.
            return System.Reflection.Assembly.GetEntryAssembly() == typeof(UpdateService).Assembly &&
                string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(System.Diagnostics.FileVersionInfo.GetVersionInfo(path).OriginalFilename,
                    "JimmCL.WindowsHost.dll", StringComparison.OrdinalIgnoreCase);
        }
        string stem = Path.GetFileNameWithoutExtension(path);
        if (!stem.StartsWith("JimmCL", StringComparison.OrdinalIgnoreCase)) return false;
        string lower = stem.ToLowerInvariant();
        foreach (string marker in new[] { "test", "host", "probe", "harness", "runner", "xunit", "nunit", "mstest" })
            if (lower.Contains(marker, StringComparison.Ordinal)) return false;
        return true;
    }

    private static TextBlock Label(string text, double size = 14, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static MyCard Card(Control content) => new() { Child = content };
}
