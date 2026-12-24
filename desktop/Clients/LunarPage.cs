using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace JimmCL.Desktop.Clients;

internal sealed class LunarPage
{
    private readonly DesktopContext context;
    private readonly LunarService service;
    private readonly ClientPreferences prefs;
    private CancellationTokenSource lifetime = new();
    private readonly OperationPanel operation;

    private Grid root = null!;
    private ScrollViewer profilesScroll = null!;
    private ScrollViewer detailScroll = null!;
    private TextBlock statusText = null!;
    private TextBlock launcherStatus = null!;
    private StackPanel selectedPanel = null!;
    private StackPanel favoritesPanel = null!;
    private StackPanel profilesPanel = null!;
    private TextBlock profileStatus = null!;
    private StackPanel detailPanel = null!;
    private bool profilesLoading;
    private List<LunarProfile> profiles = new();
    private CancellationTokenSource? operationCts;

    private LunarProfile? detailProfile;
    private int detailVersion;
    private int detailTab;
    private StackPanel detailHost = null!;
    private Button? overviewTabButton;
    private Button? modsTabButton;

    private LunarProfile? currentModsProfile;
    private string? currentModsFolder;
    private List<LunarModEntry> allMods = new();
    private List<LunarModEntry> filteredMods = new();
    private string modsQuery = "";
    private int modFilter;
    private readonly HashSet<string> selectedModKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CheckBox> modChecks = new(StringComparer.OrdinalIgnoreCase);
    private TextBox? modsSearchBox;
    private TextBlock? modsStatus;
    private StackPanel? modsListPanel;
    private Button? modsFilterAllButton;
    private Button? modsFilterEnabledButton;
    private Button? modsFilterDisabledButton;
    private Border? modsSelectionBar;
    private TextBlock? modsSelectLabel;
    private Button? modsEnableButton;
    private Button? modsDisableButton;
    private Button? modsDeleteButton;
    private bool modsBuilding;

    public LunarPage(DesktopContext context)
    {
        this.context = context;
        service = new LunarService(context);
        prefs = new ClientPreferences(context);
        operation = new OperationPanel(context);
    }

    public Control Build()
    {
        root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        Control header = BuildHeader();
        Grid.SetRow(header, 0);
        root.Children.Add(header);
        Grid.SetRow(operation.Root, 1);
        root.Children.Add(operation.Root);
        profilesScroll = UiKit.Scroll(BuildProfilesPanel());
        Grid.SetRow(profilesScroll, 2);
        root.Children.Add(profilesScroll);
        detailPanel = new StackPanel { Margin = new Thickness(16, 4, 16, 16), Spacing = 0 };
        detailScroll = UiKit.Scroll(detailPanel);
        detailScroll.IsVisible = false;
        Grid.SetRow(detailScroll, 2);
        root.Children.Add(detailScroll);
        operation.CancelRequested += () =>
        {
            operationCts?.Cancel();
            operation.ShowCancelling();
        };
        root.DetachedFromVisualTree += (_, _) =>
        {
            try { lifetime.Cancel(); operationCts?.Cancel(); } catch { }
        };
        root.AttachedToVisualTree += (_, _) =>
        {
            bool wasCanceled = lifetime.IsCancellationRequested;
            EnsureLifetime();
            if (wasCanceled) profilesLoading = false;
            UpdateLauncherStatus();
            _ = RunSafeAsync(() => LoadProfilesAsync());
            if (detailProfile is not null && detailHost is not null) SelectDetailTab(detailTab);
        };
        UpdateLauncherStatus();
        RenderProfiles(new List<LunarProfile>(), null);
        return root;
    }

    private Control BuildHeader()
    {
        var header = new StackPanel { Margin = new Thickness(16, 12, 16, 6), Spacing = 4 };
        header.Children.Add(new TextBlock
        {
            Text = "Lunar Client",
            FontSize = 20,
            FontWeight = FontWeight.SemiBold
        });
        header.Children.Add(UiKit.Muted(context.T(
            "Lunar Client 是面向 Minecraft Java 版的第三方客户端，内置游戏模组和个性化选项。",
            "Lunar Client is a third-party client for Minecraft Java with built-in mods and customization.",
            "Lunar Client 是面向 Minecraft Java 版的第三方用戶端，內建遊戲模組與個人化選項。")));
        header.Children.Add(UiKit.Muted(context.T(
            "安装后，在启动页的版本选择中打开 Lunar 版本；这里可以下载官方安装程序、启动已选档案并管理各档案的 Mod。",
            "After installation, choose Lunar versions on the launch page. Here you can download the official installer, launch a selected profile and manage Mods for each profile.",
            "安裝後，在啟動頁的版本選擇中開啟 Lunar 版本；這裡可以下載官方安裝程式、啟動已選設定檔並管理各設定檔的 Mod。")));
        if (!OperatingSystem.IsWindows())
        {
            header.Children.Add(UiKit.Muted(context.T(
                "前往 Lunar 官网选择适合此系统的版本，安装后可手动定位启动器。",
                "Choose your platform on Lunar’s download page, then locate the installed launcher.",
                "前往 Lunar 官網選擇適合此系統的版本，安裝後可手動選取啟動器。"), 11));
        }
        launcherStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        header.Children.Add(launcherStatus);
        var actions = UiKit.Wrap();
        Button download = UiKit.Button(context.T("下载官方安装程序", "Download official installer",
            "下載官方安裝程式"), primary: true);
        if (!OperatingSystem.IsWindows())
            download.Content = context.T("打开官方下载页","Official downloads","開啟官方下載頁");
        download.Click += AsyncClick(DownloadInstallerAsync);
        actions.Children.Add(download);
        Button refresh = UiKit.Button(context.T("刷新安装状态", "Refresh installation status",
            "重新整理安裝狀態"));
        refresh.Click += AsyncClick(() =>
        {
            UpdateLauncherStatus();
            return LoadProfilesAsync();
        });
        actions.Children.Add(refresh);
        Button locate = UiKit.Button(context.T("定位启动器", "Locate launcher", "定位啟動器"));
        locate.Click += AsyncClick(LocateLauncherAsync);
        actions.Children.Add(locate);
        header.Children.Add(actions);
        statusText = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        header.Children.Add(statusText);
        return header;
    }

    private Control BuildProfilesPanel()
    {
        var panel = new StackPanel { Margin = new Thickness(16, 4, 16, 16), Spacing = 0 };
        selectedPanel = new StackPanel { Spacing = 4 };
        panel.Children.Add(UiKit.Card(selectedPanel, context.T("当前 Lunar 档案",
            "Selected Lunar profile", "目前 Lunar 檔案")));
        var profilesBody = new StackPanel { Spacing = 6 };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(new TextBlock
        {
            Text = context.T("Lunar 版本", "Lunar versions", "Lunar 版本"),
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        Button refresh = UiKit.Button(context.T("刷新版本", "Refresh versions", "重新整理版本"));
        refresh.Click += AsyncClick(LoadProfilesAsync);
        Grid.SetColumn(refresh, 1);
        top.Children.Add(refresh);
        profilesBody.Children.Add(top);
        profileStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
        profilesBody.Children.Add(profileStatus);
        favoritesPanel = new StackPanel { Spacing = 0 };
        profilesBody.Children.Add(favoritesPanel);
        profilesPanel = new StackPanel { Spacing = 0 };
        profilesBody.Children.Add(profilesPanel);
        panel.Children.Add(UiKit.Card(profilesBody, null));
        var tools = new StackPanel { Spacing = 6 };
        tools.Children.Add(UiKit.Muted(context.T(
            "NoMoreLunarPlus 可隐藏 Lunar 启动器内的广告和推广。",
            "NoMoreLunarPlus can hide advertisements and promotions in the Lunar Client launcher.",
            "NoMoreLunarPlus 可隱藏 Lunar 啟動器內的廣告與推廣。")));
        Button viewTool = UiKit.Button(context.T("查看作者项目", "View author project", "檢視作者專案"));
        viewTool.Click += AsyncClick(async () =>
        {
            string notice = context.T(
                "NoMoreLunarPlus 由第三方提供。它会修改本机 Lunar Client 启动器，使原程序签名失效。使用前请阅读作者说明，并了解恢复方法。",
                "NoMoreLunarPlus is provided by a third party. It modifies the local Lunar Client launcher and invalidates the original program's signature. Read the author's instructions and learn how to restore it before use.",
                "NoMoreLunarPlus 由第三方提供。它會修改本機 Lunar Client 啟動器，使原程式簽章失效。使用前請閱讀作者說明，並瞭解還原方法。");
            if (await context.ConfirmAsync(notice))
                UiKit.OpenUrl("https://github.com/Zyhloh/NoMoreLunarPlus");
        });
        tools.Children.Add(viewTool);
        panel.Children.Add(UiKit.Card(tools, "NoMoreLunarPlus"));
        return panel;
    }

    private EventHandler<RoutedEventArgs> AsyncClick(Func<Task> action)
    {
        return async (_, _) =>
        {
            try { await action(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Notify(ex.Message, true); }
        };
    }

    private async Task RunSafeAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Notify(ex.Message, true); }
    }

    private void Notify(string message, bool error = false)
    {
        statusText.IsVisible = !string.IsNullOrWhiteSpace(message);
        statusText.Text = message;
        statusText.Foreground = error ? UiKit.Danger : UiKit.Success;
        context.Status(message);
    }

    private CancellationTokenSource BeginOperation(string message)
    {
        if (operationCts is not null)
            throw new InvalidOperationException(context.T("已有操作正在进行，请稍候。",
                "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"));
        EnsureLifetime();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operationCts = cts;
        operation.Show(message);
        statusText.IsVisible = true;
        statusText.Text = message;
        statusText.Foreground = UiKit.Warning;
        return cts;
    }

    private void EndOperation(CancellationTokenSource cts)
    {
        if (ReferenceEquals(operationCts, cts))
        {
            operationCts = null;
            operation.Hide();
        }
        try { cts.Dispose(); } catch { }
    }

    private void EnsureLifetime()
    {
        if (!lifetime.IsCancellationRequested) return;
        lifetime = new CancellationTokenSource();
    }

    private IProgress<(long Done, long Total)> DownloadProgress(CancellationTokenSource cts, string prefix)
    {
        var watch = Stopwatch.StartNew();
        return new Progress<(long Done, long Total)>(value =>
        {
            if (!ReferenceEquals(operationCts, cts)) return;
            string text = prefix + " · " + UiKit.Size(value.Done);
            if (value.Total > 0)
            {
                double fraction = Math.Clamp((double)value.Done / value.Total, 0, 1);
                operation.SetPercent(fraction);
                text += " · " + (fraction * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
            }
            else
            {
                operation.SetIndeterminate(true);
            }
            if (watch.Elapsed.TotalSeconds >= 0.2)
                text += " · " + UiKit.Speed((long)(value.Done / watch.Elapsed.TotalSeconds));
            operation.SetMessage(text);
            statusText.IsVisible = true;
            statusText.Text = text;
            statusText.Foreground = UiKit.Warning;
        });
    }

    private void UpdateLauncherStatus()
    {
        string? exe = service.FindLauncher(prefs.LunarLauncherPath);
        if (exe is not null)
        {
            launcherStatus.Text = string.Format(CultureInfo.InvariantCulture, context.T(
                "已安装 Lunar Client：{0}", "Lunar Client installed: {0}", "已安裝 Lunar Client：{0}"), exe);
            launcherStatus.Foreground = UiKit.Success;
        }
        else
        {
            launcherStatus.Text = context.T(
                "未安装 Lunar Client。可以下载官方安装程序，或手动定位已有启动器。",
                "Lunar Client is not installed. Download the official installer or locate an existing launcher.",
                "尚未安裝 Lunar Client。可以下載官方安裝程式，或手動定位既有的啟動器。");
            launcherStatus.Foreground = UiKit.Warning;
        }
    }

    private async Task LocateLauncherAsync()
    {
        string? file = await context.ChooseFileAsync();
        if (string.IsNullOrWhiteSpace(file)) return;
        try
        {
            string full = Path.GetFullPath(file);
            if (!LunarService.IsLunarLauncherFile(full))
            {
                Notify(context.T("所选文件不是 Lunar Client 启动器。",
                    "The selected file is not a Lunar Client launcher.",
                    "所選檔案不是 Lunar Client 啟動器。"), true);
                return;
            }
            prefs.LunarLauncherPath = full;
            UpdateLauncherStatus();
            Notify(context.T("已保存 Lunar Client 启动器位置。",
                "Lunar Client launcher location saved.",
                "已儲存 Lunar Client 啟動器位置。"));
        }
        catch (Exception ex)
        {
            Notify(context.T("保存启动器位置失败：", "Could not save the launcher location: ",
                "儲存啟動器位置失敗：") + ex.Message, true);
        }
    }

    private async Task DownloadInstallerAsync()
    {
        if (operationCts is not null)
        {
            Notify(context.T("已有操作正在进行，请稍候。", "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"), true);
            return;
        }
        if (!OperatingSystem.IsWindows())
        {
            Notify(context.T(
                "Lunar 官方安装清单只提供 Windows 安装程序，已改为打开官方下载页面。",
                "Lunar's official installer manifest only provides a Windows installer; opening the official download page instead.",
                "Lunar 官方安裝清單只提供 Windows 安裝程式，已改為開啟官方下載頁面。"));
            UiKit.OpenUrl("https://www.lunarclient.com/download");
            return;
        }
        string? existing = service.FindLauncher(prefs.LunarLauncherPath);
        string question = existing is null
            ? context.T("未安装 Lunar Client。是否下载并打开官方安装程序？",
                "Lunar Client is not installed. Download and open the official installer?",
                "尚未安裝 Lunar Client。是否下載並開啟官方安裝程式？")
            : context.T("是否下载并打开 Lunar Client 官方安装程序？",
                "Download and open the official Lunar Client installer?",
                "是否下載並開啟 Lunar Client 官方安裝程式？");
        if (!await context.ConfirmAsync(question)) return;
        CancellationTokenSource cts = BeginOperation(context.T("正在下载 Lunar Client 安装程序……",
            "Downloading the Lunar Client installer...", "正在下載 Lunar Client 安裝程式……"));
        try
        {
            IProgress<(long Done, long Total)> progress = DownloadProgress(cts,
                context.T("Lunar Client 安装程序", "Lunar Client installer", "Lunar Client 安裝程式"));
            string installer = await service.DownloadInstallerAsync(progress, cts.Token);
            operation.SetIndeterminate(true);
            operation.SetMessage(context.T("正在打开官方安装程序……", "Opening the official installer...",
                "正在開啟官方安裝程式……"));
            using (Process? started = Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true }))
            {
            }
            Notify(context.T("已打开官方安装程序。安装完成后可刷新状态。",
                "The official installer has been opened. Refresh the status after installation completes.",
                "已開啟官方安裝程式。安裝完成後可重新整理狀態。"));
        }
        catch (OperationCanceledException)
        {
            Notify(context.T("已取消下载 Lunar Client 安装程序。",
                "Lunar Client installer download canceled.",
                "已取消下載 Lunar Client 安裝程式。"));
        }
        catch (Exception ex)
        {
            Notify(context.T("Lunar Client 安装程序下载或打开失败：",
                "Lunar Client installer download or launch failed: ",
                "Lunar Client 安裝程式下載或開啟失敗：") + ex.Message, true);
        }
        finally
        {
            EndOperation(cts);
        }
    }

    private async Task LoadProfilesAsync()
    {
        if (profilesLoading) return;
        profilesLoading = true;
        profileStatus.IsVisible = true;
        profileStatus.Foreground = Brushes.Gray;
        profileStatus.Text = context.T("正在读取 Lunar 版本……", "Reading Lunar profiles...",
            "正在讀取 Lunar 版本……");
        List<LunarProfile>? loaded = null;
        string? error = null;
        try
        {
            loaded = await Task.Run(() => service.ReadProfiles(), lifetime.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            profilesLoading = false;
        }
        if (loaded is not null)
        {
            profiles = loaded;
            RenderProfiles(loaded, null);
        }
        else if (error is not null)
        {
            RenderProfiles(new List<LunarProfile>(), error);
        }
    }

    private void RenderProfiles(List<LunarProfile> versions, string? error)
    {
        if (selectedPanel is null) return;
        selectedPanel.Children.Clear();
        favoritesPanel.Children.Clear();
        profilesPanel.Children.Clear();
        profileStatus.IsVisible = true;
        profileStatus.Foreground = error is null ? Brushes.Gray : UiKit.Danger;
        if (error is not null)
        {
            profileStatus.Text = context.T("无法读取 Lunar 版本，请重新打开或刷新：",
                "Could not read Lunar profiles. Reopen or refresh: ",
                "無法讀取 Lunar 版本，請重新開啟或重新整理：") + error;
            return;
        }
        if (versions.Count == 0)
        {
            profileStatus.Text = context.T("请先打开 Lunar Client 以初始化版本列表。",
                "Open Lunar Client once to initialize the profile list.",
                "請先開啟 Lunar Client 以初始化版本清單。");
            selectedPanel.Children.Add(UiKit.Muted(context.T("尚未选择 Lunar 档案。",
                "No Lunar profile is selected.", "尚未選擇 Lunar 檔案。")));
            return;
        }
        profileStatus.IsVisible = false;
        Guid? selectedId = prefs.LunarSelectedProfileId;
        LunarProfile? selected = selectedId.HasValue
            ? versions.FirstOrDefault(profile => profile.Id == selectedId.Value)
            : null;
        if (selectedId.HasValue && selected is null) prefs.LunarSelectedProfileId = null;
        if (selected is not null)
        {
            selectedPanel.Children.Add(UiKit.Body(string.Format(CultureInfo.InvariantCulture, context.T(
                "已选择：{0}（Minecraft {1}）", "Selected: {0} (Minecraft {1})",
                "已選取：{0}（Minecraft {1}）"), selected.Name, selected.GameVersion), true, 14));
            var actions = UiKit.Wrap();
            Button launch = UiKit.Button(context.T("启动 Lunar Client", "Launch Lunar Client",
                "啟動 Lunar Client"), primary: true);
            launch.Click += (_, _) => LaunchProfile(selected);
            actions.Children.Add(launch);
            Button manage = UiKit.Button(context.T("管理此档案", "Manage this profile", "管理此檔案"));
            manage.Click += (_, _) => ShowProfileDetail(selected);
            actions.Children.Add(manage);
            selectedPanel.Children.Add(actions);
        }
        else
        {
            selectedPanel.Children.Add(UiKit.Muted(context.T(
                "尚未选择 Lunar 档案。请在下方选择一个档案。",
                "No Lunar profile is selected. Choose a profile below.",
                "尚未選擇 Lunar 檔案。請在下方選擇一個檔案。")));
        }
        HashSet<Guid> favorites = prefs.LunarFavoriteIds();
        List<LunarProfile> starred = versions.Where(profile => favorites.Contains(profile.Id)).ToList();
        if (starred.Count > 0)
        {
            favoritesPanel.Children.Add(new TextBlock
            {
                Text = context.T("收藏夹", "Favorites", "收藏夾"),
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 4, 0, 4)
            });
            foreach (LunarProfile profile in starred)
                AddProfileRow(favoritesPanel, profile, true, selectedId == profile.Id);
        }
        profilesPanel.Children.Add(new TextBlock
        {
            Text = context.T("全部档案", "All profiles", "全部設定檔"),
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 4, 0, 4)
        });
        foreach (LunarProfile profile in versions)
            AddProfileRow(profilesPanel, profile, favorites.Contains(profile.Id), selectedId == profile.Id);
    }

    private void AddProfileRow(StackPanel host, LunarProfile profile, bool favorite, bool selected)
    {
        var left = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(UiKit.Body(profile.Name, true, 14));
        string info = "Minecraft " + profile.GameVersion;
        if (!string.IsNullOrWhiteSpace(profile.ModuleId)) info += " · " + profile.ModuleId;
        if (selected) info += " · " + context.T("已选择", "Selected", "已選取");
        left.Children.Add(UiKit.Muted(info));
        var actions = UiKit.Wrap();
        if (selected)
        {
            Button current = UiKit.Button(context.T("已选择", "Selected", "已選取"));
            current.IsEnabled = false;
            actions.Children.Add(current);
        }
        else
        {
            Button choose = UiKit.Button(context.T("选择", "Select", "選擇"));
            choose.Click += (_, _) =>
            {
                prefs.LunarSelectedProfileId = profile.Id;
                prefs.HorizonSelectedTag = "";
                RenderProfiles(profiles, null);
                Notify(string.Format(CultureInfo.InvariantCulture, context.T("已选择 {0}。",
                    "Selected {0}.", "已選取 {0}。"), profile.Name));
            };
            actions.Children.Add(choose);
        }
        Button launch = UiKit.Button(context.T("启动", "Launch", "啟動"), primary: true);
        launch.Click += (_, _) => LaunchProfile(profile);
        actions.Children.Add(launch);
        Button manage = UiKit.Button(context.T("管理", "Manage", "管理"));
        manage.Click += (_, _) => ShowProfileDetail(profile);
        actions.Children.Add(manage);
        Button star = UiKit.Button(favorite
            ? context.T("取消收藏", "Remove favorite", "取消收藏")
            : context.T("收藏", "Favorite", "收藏"));
        star.Click += (_, _) =>
        {
            prefs.SetLunarFavorite(profile.Id, !favorite);
            RenderProfiles(profiles, null);
        };
        actions.Children.Add(star);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(left);
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 1);
        row.Children.Add(actions);
        host.Children.Add(UiKit.RowCard(row));
    }

    public async Task LaunchSelectedAsync()
    {
        EnsureLifetime();
        var available = await Task.Run(service.ReadProfiles, lifetime.Token);
        lifetime.Token.ThrowIfCancellationRequested();
        var selected = available.FirstOrDefault(p => p.Id == prefs.LunarSelectedProfileId);
        if (selected != null) LaunchProfile(selected);
    }

    private void LaunchProfile(LunarProfile profile)
    {
        string? exe = service.FindLauncher(prefs.LunarLauncherPath);
        if (exe is null)
        {
            Notify(context.T(
                "无法启动 Lunar Client：未找到 Lunar Client。请下载官方安装程序或手动定位启动器。",
                "Could not launch Lunar Client: Lunar Client was not found. Download the official installer or locate the launcher.",
                "無法啟動 Lunar Client：找不到 Lunar Client。請下載官方安裝程式或手動定位啟動器。"), true);
            return;
        }
        try
        {
            service.StartProfile(exe, profile.Id);
            prefs.LunarSelectedProfileId = profile.Id;
            prefs.HorizonSelectedTag = "";
            if (profiles.Count > 0) RenderProfiles(profiles, null);
            Notify(string.Format(CultureInfo.InvariantCulture, context.T("{0} 启动成功！",
                "{0} launched successfully!", "{0} 啟動成功！"), profile.Name));
        }
        catch (Exception ex)
        {
            Notify(context.T("无法打开 Lunar Client：", "Could not open Lunar Client: ",
                "無法開啟 Lunar Client：") + ex.Message, true);
        }
    }

    private void ShowProfileDetail(LunarProfile profile)
    {
        detailProfile = profile;
        detailVersion++;
        detailTab = 0;
        profilesScroll.IsVisible = false;
        detailScroll.IsVisible = true;
        detailPanel.Children.Clear();
        Button back = UiKit.Button("← " + context.T("返回 Lunar 版本列表", "Back to Lunar profiles",
            "返回 Lunar 版本清單"));
        back.Click += (_, _) =>
        {
            detailProfile = null;
            detailVersion++;
            detailScroll.IsVisible = false;
            profilesScroll.IsVisible = true;
            detailPanel.Children.Clear();
        };
        detailPanel.Children.Add(back);
        var headerBody = new StackPanel { Spacing = 6 };
        headerBody.Children.Add(new TextBlock
        {
            Text = profile.Name, FontSize = 18, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        headerBody.Children.Add(UiKit.Muted("Minecraft " + profile.GameVersion +
            (string.IsNullOrWhiteSpace(profile.ModuleId) ? "" : " · " + profile.ModuleId)));
        string? exe = service.FindLauncher(prefs.LunarLauncherPath);
        string? modsFolder = service.ModsFolderFor(profile);
        var actions = UiKit.Wrap();
        Button launch = UiKit.Button(context.T("启动", "Launch", "啟動"), primary: true);
        launch.Click += (_, _) => LaunchProfile(profile);
        actions.Children.Add(launch);
        Button settings = UiKit.Button(context.T("打开 Lunar 版本设置", "Open Lunar version settings",
            "開啟 Lunar 版本設定"));
        settings.IsEnabled = exe is not null;
        if (exe is not null)
        {
            settings.Click += (_, _) =>
            {
                try { service.OpenVersions(exe); }
                catch (Exception error) { Notify(context.T("无法打开 Lunar Client：",
                    "Could not open Lunar Client: ", "無法開啟 Lunar Client：") + error.Message, true); }
            };
        }
        actions.Children.Add(settings);
        Button lunarMods = UiKit.Button(context.T("在 Lunar 中管理 Mod", "Manage Mods in Lunar",
            "在 Lunar 中管理 Mod"));
        lunarMods.IsEnabled = exe is not null;
        if (exe is not null)
        {
            lunarMods.Click += (_, _) =>
            {
                try { service.OpenProfileMods(exe, profile.Id); }
                catch (Exception error) { Notify(context.T("无法打开 Lunar Client：",
                    "Could not open Lunar Client: ", "無法開啟 Lunar Client：") + error.Message, true); }
            };
        }
        actions.Children.Add(lunarMods);
        Button localFolder = UiKit.Button(context.T("打开本地 Mod 文件夹", "Open local Mods folder",
            "開啟本機 Mod 資料夾"));
        localFolder.IsEnabled = modsFolder is not null;
        localFolder.Click += (_, _) =>
        {
            if (modsFolder is null) return;
            Directory.CreateDirectory(modsFolder);
            UiKit.OpenExplorer(modsFolder);
        };
        actions.Children.Add(localFolder);
        headerBody.Children.Add(actions);
        detailPanel.Children.Add(UiKit.Card(headerBody, context.T("概览", "Overview", "概覽")));
        var tabs = UiKit.Wrap();
        overviewTabButton = UiKit.Button(context.T("概览", "Overview", "概覽"), primary: true);
        overviewTabButton.Click += (_, _) => SelectDetailTab(0);
        tabs.Children.Add(overviewTabButton);
        modsTabButton = UiKit.Button(context.T("Mod 管理", "Mod management", "Mod 管理"));
        modsTabButton.Click += (_, _) => SelectDetailTab(1);
        tabs.Children.Add(modsTabButton);
        detailPanel.Children.Add(tabs);
        detailHost = new StackPanel { Spacing = 0 };
        detailPanel.Children.Add(detailHost);
        SelectDetailTab(0);
        detailScroll.Offset = new Vector(0, 0);
    }

    private void SelectDetailTab(int tab)
    {
        LunarProfile? profile = detailProfile;
        if (profile is null) return;
        detailTab = tab;
        if (overviewTabButton is not null)
        {
            overviewTabButton.FontWeight = tab == 0 ? FontWeight.SemiBold : FontWeight.Normal;
            overviewTabButton.Opacity = tab == 0 ? 1 : 0.72;
        }
        if (modsTabButton is not null)
        {
            modsTabButton.FontWeight = tab == 1 ? FontWeight.SemiBold : FontWeight.Normal;
            modsTabButton.Opacity = tab == 1 ? 1 : 0.72;
        }
        detailHost.Children.Clear();
        if (tab == 0) BuildOverviewHost(profile);
        else BuildModsHost(profile);
    }

    private void BuildOverviewHost(LunarProfile profile)
    {
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(UiKit.Muted(context.T("正在读取 Lunar 官方说明……",
            "Loading official Lunar version notes...", "正在讀取 Lunar 官方說明……")));
        detailHost.Children.Add(UiKit.Card(body, context.T("Lunar 官方版本说明",
            "Official Lunar version notes", "Lunar 官方版本說明")));
        int token = detailVersion;
        string profileId = profile.Id.ToString("D");
        _ = RunSafeAsync(async () =>
        {
            try
            {
                var definition = await service.GetVersionDefinitionAsync(profile, lifetime.Token);
                if (token != detailVersion || detailProfile is null ||
                    !string.Equals(detailProfile.Id.ToString("D"), profileId, StringComparison.Ordinal))
                    return;
                body.Children.Clear();
                if (string.IsNullOrWhiteSpace(definition.GroupDescription) &&
                    string.IsNullOrWhiteSpace(definition.ModuleDescription))
                {
                    body.Children.Add(UiKit.Muted(context.T("暂无该版本的 Lunar 官方说明。",
                        "No official Lunar version notes are available for this profile.",
                        "暫無該版本的 Lunar 官方說明。")));
                    return;
                }
                if (!string.IsNullOrWhiteSpace(definition.GroupName))
                    body.Children.Add(new TextBlock
                    {
                        Text = definition.GroupName, FontWeight = FontWeight.SemiBold,
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
                    });
                if (!string.IsNullOrWhiteSpace(definition.GroupDescription))
                    body.Children.Add(UiKit.Body(definition.GroupDescription));
                if (!string.IsNullOrWhiteSpace(definition.ModuleName))
                    body.Children.Add(new TextBlock
                    {
                        Text = definition.ModuleName, FontWeight = FontWeight.SemiBold,
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4)
                    });
                if (!string.IsNullOrWhiteSpace(definition.ModuleDescription))
                    body.Children.Add(UiKit.Body(definition.ModuleDescription));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (token != detailVersion || detailProfile is null ||
                    !string.Equals(detailProfile.Id.ToString("D"), profileId, StringComparison.Ordinal))
                    return;
                body.Children.Clear();
                body.Children.Add(UiKit.Muted(context.T("无法读取 Lunar 官方说明：",
                    "Could not load official Lunar version notes: ",
                    "無法讀取 Lunar 官方說明：") + ex.Message));
            }
        });
    }

    // ---- Lunar profile local Mod manager --------------------------------

    private void BuildModsHost(LunarProfile profile)
    {
        currentModsProfile = profile;
        currentModsFolder = service.ModsFolderFor(profile);
        allMods = new List<LunarModEntry>();
        filteredMods = new List<LunarModEntry>();
        selectedModKeys.Clear();
        modChecks.Clear();
        modsQuery = "";
        modFilter = 0;
        if (currentModsFolder is null)
        {
            detailHost.Children.Add(UiKit.Card(UiKit.Muted(context.T(
                "此 Lunar 档案尚未配置 Mod 文件夹。请先在 Lunar Client 中启动一次。",
                "This Lunar profile has not configured a Mod folder. Start it once in Lunar Client first.",
                "此 Lunar 檔案尚未設定 Mod 資料夾。請先在 Lunar Client 中啟動一次。")),
                context.T("Mod 管理", "Mod management", "Mod 管理")));
            return;
        }
        var panel = new StackPanel { Spacing = 0 };
        detailHost.Children.Add(panel);
        panel.Children.Add(UiKit.Card(UiKit.Muted(context.T(
            "在这里启用、禁用、删除或从文件安装该 Lunar 档案的本地 Mod。更改只作用于这个档案的 Mod 文件夹。",
            "Enable, disable, delete or install local Mods for this Lunar profile. Changes only affect this profile's Mod folder.",
            "在這裡啟用、停用、刪除或從檔案安裝該 Lunar 檔案的本機 Mod。變更只作用於這個檔案的 Mod 資料夾。"))));
        var toolbar = new StackPanel { Spacing = 6 };
        modsBuilding = true;
        modsSearchBox = new TextBox
        {
            PlaceholderText = context.T("搜索 Mod 名称、文件名、版本或作者",
                "Search Mod name, filename, version or author",
                "搜尋 Mod 名稱、檔案名稱、版本或作者")
        };
        modsSearchBox.TextChanged += (_, _) =>
        {
            if (modsBuilding) return;
            modsQuery = modsSearchBox.Text?.Trim() ?? "";
            ApplyModFilter();
        };
        toolbar.Children.Add(modsSearchBox);
        var actions = UiKit.Wrap();
        modsFilterAllButton = UiKit.Button(context.T("全部", "All", "全部"));
        modsFilterAllButton.Click += (_, _) => SetModFilter(0);
        actions.Children.Add(modsFilterAllButton);
        modsFilterEnabledButton = UiKit.Button(context.T("已启用", "Enabled", "已啟用"));
        modsFilterEnabledButton.Click += (_, _) => SetModFilter(1);
        actions.Children.Add(modsFilterEnabledButton);
        modsFilterDisabledButton = UiKit.Button(context.T("已禁用", "Disabled", "已停用"));
        modsFilterDisabledButton.Click += (_, _) => SetModFilter(2);
        actions.Children.Add(modsFilterDisabledButton);
        Button refresh = UiKit.Button(context.T("刷新", "Refresh", "重新整理"));
        refresh.Click += (_, _) => RefreshModsList(profile);
        actions.Children.Add(refresh);
        Button install = UiKit.Button(context.T("从文件安装", "Install from file", "從檔案安裝"), primary: true);
        install.Click += AsyncClick(() => InstallModsFromFileAsync(profile));
        actions.Children.Add(install);
        Button openFolder = UiKit.Button(context.T("打开 Mod 文件夹", "Open Mods folder", "開啟 Mod 資料夾"));
        openFolder.Click += (_, _) => OpenModsFolder(profile);
        actions.Children.Add(openFolder);
        Button selectAll = UiKit.Button(context.T("全选", "Select all", "全選"));
        selectAll.Click += (_, _) => SelectAllVisibleMods();
        actions.Children.Add(selectAll);
        toolbar.Children.Add(actions);
        modsBuilding = false;
        panel.Children.Add(UiKit.Card(toolbar, context.T("搜索与操作", "Search and actions", "搜尋與操作")));
        modsStatus = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(2, 0, 2, 8)
        };
        panel.Children.Add(modsStatus);
        modsListPanel = new StackPanel { Spacing = 0 };
        panel.Children.Add(modsListPanel);
        var barBody = new StackPanel { Spacing = 6 };
        modsSelectLabel = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        barBody.Children.Add(modsSelectLabel);
        var barActions = UiKit.Wrap();
        modsEnableButton = UiKit.Button(context.T("启用", "Enable", "啟用"));
        modsEnableButton.Click += AsyncClick(() => SetSelectedModsEnabledAsync(true));
        barActions.Children.Add(modsEnableButton);
        modsDisableButton = UiKit.Button(context.T("禁用", "Disable", "停用"));
        modsDisableButton.Click += AsyncClick(() => SetSelectedModsEnabledAsync(false));
        barActions.Children.Add(modsDisableButton);
        modsDeleteButton = UiKit.Button(context.T("删除", "Delete", "刪除"), danger: true);
        modsDeleteButton.Click += AsyncClick(DeleteSelectedModsAsync);
        barActions.Children.Add(modsDeleteButton);
        Button cancel = UiKit.Button(context.T("取消选择", "Clear selection", "取消選取"));
        cancel.Click += (_, _) => ClearModSelection();
        barActions.Children.Add(cancel);
        barBody.Children.Add(barActions);
        modsSelectionBar = new Border
        {
            Child = barBody,
            IsVisible = false,
            Padding = new Thickness(14),
            Margin = new Thickness(0, 4, 0, 0),
            CornerRadius = new CornerRadius(8),
            BorderBrush = UiKit.CardBorder,
            BorderThickness = new Thickness(1),
            Background = UiKit.CardFill
        };
        panel.Children.Add(modsSelectionBar);
        RefreshModsList(profile);
    }

    private void RefreshModsList(LunarProfile profile)
    {
        if (currentModsFolder is null) return;
        try
        {
            allMods = LunarMods.Read(currentModsFolder, lifetime.Token);
        }
        catch (Exception ex)
        {
            allMods = new List<LunarModEntry>();
            filteredMods = new List<LunarModEntry>();
            selectedModKeys.Clear();
            modChecks.Clear();
            modsListPanel?.Children.Clear();
            if (modsStatus is not null)
            {
                modsStatus.IsVisible = true;
                modsStatus.Foreground = UiKit.Danger;
                modsStatus.Text = context.T("读取 Mod 列表失败：", "Could not read the Mod list: ",
                    "讀取 Mod 清單失敗：") + ex.Message;
            }
            UpdateModsSelectionUi();
            return;
        }
        ApplyModFilter();
    }

    private void SetModFilter(int filter)
    {
        modFilter = filter;
        ApplyModFilter();
    }

    private bool MatchesModFilter(LunarModEntry mod)
    {
        if (modFilter == 1 && !mod.Enabled) return false;
        if (modFilter == 2 && mod.Enabled) return false;
        if (string.IsNullOrWhiteSpace(modsQuery)) return true;
        string haystack = string.Join(" ", new[]
        {
            mod.Title, mod.FileName, mod.EnabledName, mod.Version, mod.Authors, mod.Description
        }).ToLowerInvariant();
        return modsQuery.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .All(part => haystack.Contains(part.ToLowerInvariant(), StringComparison.Ordinal));
    }

    private void ApplyModFilter()
    {
        if (modsListPanel is null || modsStatus is null) return;
        filteredMods = allMods.Where(MatchesModFilter).ToList();
        foreach (string key in selectedModKeys
                     .Where(key => !filteredMods.Any(mod =>
                         string.Equals(mod.FileName, key, StringComparison.OrdinalIgnoreCase))).ToList())
            selectedModKeys.Remove(key);
        int enabledCount = allMods.Count(mod => mod.Enabled);
        if (modsFilterAllButton is not null)
            modsFilterAllButton.Content = string.Format(CultureInfo.InvariantCulture, context.T("全部 ({0})",
                "All ({0})", "全部 ({0})"), allMods.Count);
        if (modsFilterEnabledButton is not null)
            modsFilterEnabledButton.Content = string.Format(CultureInfo.InvariantCulture, context.T("已启用 ({0})",
                "Enabled ({0})", "已啟用 ({0})"), enabledCount);
        if (modsFilterDisabledButton is not null)
            modsFilterDisabledButton.Content = string.Format(CultureInfo.InvariantCulture, context.T("已禁用 ({0})",
                "Disabled ({0})", "已停用 ({0})"), allMods.Count - enabledCount);
        if (modsFilterAllButton is not null)
        {
            modsFilterAllButton.FontWeight = modFilter == 0 ? FontWeight.SemiBold : FontWeight.Normal;
            modsFilterAllButton.Opacity = modFilter == 0 ? 1 : 0.72;
        }
        if (modsFilterEnabledButton is not null)
        {
            modsFilterEnabledButton.FontWeight = modFilter == 1 ? FontWeight.SemiBold : FontWeight.Normal;
            modsFilterEnabledButton.Opacity = modFilter == 1 ? 1 : 0.72;
        }
        if (modsFilterDisabledButton is not null)
        {
            modsFilterDisabledButton.FontWeight = modFilter == 2 ? FontWeight.SemiBold : FontWeight.Normal;
            modsFilterDisabledButton.Opacity = modFilter == 2 ? 1 : 0.72;
        }
        modsListPanel.Children.Clear();
        modChecks.Clear();
        modsStatus.IsVisible = true;
        modsStatus.Foreground = Brushes.Gray;
        modsStatus.Text = string.Format(CultureInfo.InvariantCulture, context.T(
            "{0} 个 Mod（显示 {1} 个）· 文件夹：{2}",
            "{0} Mods ({1} shown) · Folder: {2}",
            "{0} 個 Mod（顯示 {1} 個）· 資料夾：{2}"),
            allMods.Count, filteredMods.Count, currentModsFolder ?? "");
        if (filteredMods.Count == 0)
        {
            modsListPanel.Children.Add(UiKit.Card(UiKit.Muted(allMods.Count == 0
                ? context.T("该档案的 Mod 文件夹中还没有 Mod。可以从文件安装，或在 Lunar Client 中管理。",
                    "This profile's Mod folder has no Mods yet. Install from a file or manage them in Lunar Client.",
                    "該檔案的 Mod 資料夾中還沒有 Mod。可以從檔案安裝，或在 Lunar Client 中管理。")
                : context.T("没有匹配当前筛选条件的 Mod。",
                    "No Mods match the current filter.", "沒有符合目前篩選條件的 Mod。"))));
        }
        else
        {
            foreach (LunarModEntry mod in filteredMods) modsListPanel.Children.Add(CreateModRow(mod));
        }
        UpdateModsSelectionUi();
    }

    private Control CreateModRow(LunarModEntry mod)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        string key = mod.FileName;
        var check = new CheckBox
        {
            IsChecked = selectedModKeys.Contains(key),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        check.IsCheckedChanged += (_, _) =>
        {
            if (check.IsChecked == true) selectedModKeys.Add(key);
            else selectedModKeys.Remove(key);
            UpdateModsSelectionUi();
        };
        modChecks[key] = check;
        row.Children.Add(check);
        var info = new StackPanel { Spacing = 2 };
        info.Children.Add(UiKit.Body(mod.Title, true, 13));
        string subtitle = mod.FileName;
        if (!string.IsNullOrWhiteSpace(mod.Version)) subtitle += " · " + mod.Version;
        if (!string.IsNullOrWhiteSpace(mod.Authors)) subtitle += " · " + mod.Authors;
        info.Children.Add(UiKit.Muted(subtitle));
        if (!string.IsNullOrWhiteSpace(mod.Description))
        {
            string description = mod.Description.Replace("\r\n", " ").Replace("\n", " ").Trim();
            if (description.Length > 220) description = description.Substring(0, 220) + "…";
            info.Children.Add(UiKit.Muted(description, 11));
        }
        info.Children.Add(UiKit.Muted(mod.Enabled
            ? context.T("已启用", "Enabled", "已啟用")
            : context.T("已禁用", "Disabled", "已停用"), 11));
        Grid.SetColumn(info, 1);
        row.Children.Add(info);
        var actions = UiKit.Wrap();
        actions.VerticalAlignment = VerticalAlignment.Center;
        Button toggle = UiKit.Button(mod.Enabled
            ? context.T("禁用", "Disable", "停用")
            : context.T("启用", "Enable", "啟用"));
        toggle.Click += AsyncClick(() => ToggleModAsync(mod));
        actions.Children.Add(toggle);
        Button open = UiKit.Button(context.T("打开文件位置", "Open file location", "開啟檔案位置"));
        open.Click += (_, _) => UiKit.OpenExplorer(mod.FullPath);
        actions.Children.Add(open);
        Button delete = UiKit.Button(context.T("删除", "Delete", "刪除"), danger: true);
        delete.Click += AsyncClick(() => DeleteModAsync(mod));
        actions.Children.Add(delete);
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);
        return UiKit.RowCard(row);
    }

    private void UpdateModsSelectionUi()
    {
        if (modsSelectionBar is null || modsSelectLabel is null) return;
        List<LunarModEntry> selected = allMods.Where(mod => selectedModKeys.Contains(mod.FileName)).ToList();
        if (selected.Count == 0)
        {
            modsSelectionBar.IsVisible = false;
            return;
        }
        modsSelectLabel.Text = string.Format(CultureInfo.InvariantCulture, context.T("已选择 {0} 个 Mod",
            "{0} Mods selected", "已選取 {0} 個 Mod"), selected.Count);
        if (modsEnableButton is not null) modsEnableButton.IsEnabled = selected.Any(mod => !mod.Enabled);
        if (modsDisableButton is not null) modsDisableButton.IsEnabled = selected.Any(mod => mod.Enabled);
        if (modsDeleteButton is not null) modsDeleteButton.IsEnabled = true;
        modsSelectionBar.IsVisible = true;
    }

    private void SelectAllVisibleMods()
    {
        foreach (LunarModEntry mod in filteredMods) selectedModKeys.Add(mod.FileName);
        foreach (var pair in modChecks) pair.Value.IsChecked = selectedModKeys.Contains(pair.Key);
        UpdateModsSelectionUi();
    }

    private void ClearModSelection()
    {
        foreach (CheckBox check in modChecks.Values) check.IsChecked = false;
        selectedModKeys.Clear();
        UpdateModsSelectionUi();
    }

    private async Task ToggleModAsync(LunarModEntry mod)
    {
        LunarProfile? profile = currentModsProfile;
        if (profile is null) return;
        try
        {
            await Task.Run(() => LunarMods.SetEnabled(mod, !mod.Enabled), lifetime.Token);
            RefreshModsList(profile);
            Notify(mod.Enabled
                ? string.Format(CultureInfo.InvariantCulture, context.T("已禁用 {0}。", "Disabled {0}.",
                    "已停用 {0}。"), mod.Title)
                : string.Format(CultureInfo.InvariantCulture, context.T("已启用 {0}。", "Enabled {0}.",
                    "已啟用 {0}。"), mod.Title));
        }
        catch (Exception ex)
        {
            RefreshModsList(profile);
            Notify(context.T("切换 Mod 状态失败：", "Could not change Mod state: ",
                "切換 Mod 狀態失敗：") + ex.Message, true);
        }
    }

    private async Task DeleteModAsync(LunarModEntry mod)
    {
        LunarProfile? profile = currentModsProfile;
        if (profile is null) return;
        string message = string.Format(CultureInfo.InvariantCulture, context.T(
            "确定要删除 {0} 吗？\nMod 文件会被移除；存档和其他 Mod 不受影响。",
            "Delete {0}?\nMod files are removed; saves and other Mods are unaffected.",
            "確定要刪除 {0} 嗎？\nMod 檔案會被移除；存檔和其他 Mod 不受影響。"), mod.Title);
        if (!await context.ConfirmAsync(message)) return;
        try
        {
            await Task.Run(() => LunarMods.Delete(mod), lifetime.Token);
            selectedModKeys.Remove(mod.FileName);
            RefreshModsList(profile);
            Notify(context.T("Mod 已删除。", "Mod deleted.", "Mod 已刪除。"));
        }
        catch (Exception ex)
        {
            RefreshModsList(profile);
            Notify(context.T("删除 Mod 失败：", "Could not delete Mod: ", "刪除 Mod 失敗：") + ex.Message, true);
        }
    }

    private async Task SetSelectedModsEnabledAsync(bool enabled)
    {
        LunarProfile? profile = currentModsProfile;
        if (profile is null) return;
        List<LunarModEntry> selected = allMods.Where(mod => selectedModKeys.Contains(mod.FileName)).ToList();
        if (selected.Count == 0) return;
        string? error = null;
        foreach (LunarModEntry mod in selected.Where(mod => mod.Enabled != enabled))
        {
            try
            {
                LunarModEntry entry = mod;
                await Task.Run(() => LunarMods.SetEnabled(entry, enabled), lifetime.Token);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }
        selectedModKeys.Clear();
        RefreshModsList(profile);
        if (error is null)
        {
            Notify(enabled
                ? context.T("已启用选中的 Mod。", "Selected Mods enabled.", "已啟用選取的 Mod。")
                : context.T("已禁用选中的 Mod。", "Selected Mods disabled.", "已停用選取的 Mod。"));
        }
        else
        {
            Notify(context.T("更新 Mod 状态失败：", "Could not update Mod state: ",
                "更新 Mod 狀態失敗：") + error, true);
        }
    }

    private async Task DeleteSelectedModsAsync()
    {
        LunarProfile? profile = currentModsProfile;
        if (profile is null) return;
        List<LunarModEntry> selected = allMods.Where(mod => selectedModKeys.Contains(mod.FileName)).ToList();
        if (selected.Count == 0) return;
        string message = string.Format(CultureInfo.InvariantCulture, context.T(
            "确定要删除选中的 {0} 个 Mod 吗？\nMod 文件会被移除；存档和其他 Mod 不受影响。",
            "Delete the selected {0} Mods?\nMod files are removed; saves and other Mods are unaffected.",
            "確定要刪除選取的 {0} 個 Mod 嗎？\nMod 檔案會被移除；存檔和其他 Mod 不受影響。"), selected.Count);
        if (!await context.ConfirmAsync(message)) return;
        string? error = null;
        int removed = 0;
        foreach (LunarModEntry mod in selected)
        {
            try
            {
                LunarModEntry entry = mod;
                await Task.Run(() => LunarMods.Delete(entry), lifetime.Token);
                removed++;
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }
        selectedModKeys.Clear();
        RefreshModsList(profile);
        if (removed > 0)
            Notify(string.Format(CultureInfo.InvariantCulture, context.T("已删除 {0} 个 Mod。",
                "Deleted {0} Mods.", "已刪除 {0} 個 Mod。"), removed));
        if (error is not null)
            Notify(context.T("删除 Mod 失败：", "Could not delete Mod: ", "刪除 Mod 失敗：") + error, true);
    }

    private async Task InstallModsFromFileAsync(LunarProfile profile)
    {
        if (currentModsFolder is null) return;
        string? source = await context.ChooseFileAsync();
        if (string.IsNullOrWhiteSpace(source)) return;
        try
        {
            string leaf = Path.GetFileName(source);
            string activeName = LunarMods.ActiveName(leaf);
            if (!LunarMods.IsModFile(activeName))
            {
                Notify(context.T("所选文件不是 Mod 文件（需要 .jar 或 .litemod）。",
                    "The selected file is not a Mod file (.jar or .litemod required).",
                    "所選檔案不是 Mod 檔案（需要 .jar 或 .litemod）。"), true);
                return;
            }
            string target = Path.Combine(currentModsFolder, activeName);
            string comparison = Path.GetFullPath(source);
            if (File.Exists(target) &&
                !string.Equals(Path.GetFullPath(target), comparison,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                if (!await context.ConfirmAsync(string.Format(CultureInfo.InvariantCulture, context.T(
                    "目标文件夹中已经存在 {0}。要覆盖它吗？",
                    "{0} already exists in the target folder. Overwrite it?",
                    "目標資料夾中已經存在 {0}。要覆蓋它嗎？"), activeName)))
                    return;
            }
            string installed = await Task.Run(() => LunarMods.Install(source, currentModsFolder), lifetime.Token);
            RefreshModsList(profile);
            Notify(string.Format(CultureInfo.InvariantCulture, context.T("已安装 {0}。", "Installed {0}.",
                "已安裝 {0}。"), Path.GetFileName(installed)));
        }
        catch (Exception ex)
        {
            Notify(context.T("安装 Mod 失败：", "Could not install Mod: ", "安裝 Mod 失敗：") + ex.Message, true);
        }
    }

    private void OpenModsFolder(LunarProfile profile)
    {
        string? folder = service.ModsFolderFor(profile);
        if (folder is null)
        {
            Notify(context.T("此 Lunar 档案尚未配置 Mod 文件夹。",
                "This Lunar profile has not configured a Mod folder.",
                "此 Lunar 檔案尚未設定 Mod 資料夾。"), true);
            return;
        }
        try
        {
            Directory.CreateDirectory(folder);
            UiKit.OpenExplorer(folder);
        }
        catch (Exception ex)
        {
            Notify(context.T("打开 Mod 文件夹失败：", "Could not open the Mods folder: ",
                "開啟 Mod 資料夾失敗：") + ex.Message, true);
        }
    }
}
