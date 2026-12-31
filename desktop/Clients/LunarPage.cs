using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.Clients;

internal sealed class LunarPage
{
    private readonly DesktopContext context;
    private readonly LunarService service;
    private readonly ClientPreferences prefs;
    private CancellationTokenSource lifetime = new();
    private readonly OperationPanel operation;

    private readonly TextBlock statusText = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock launcherStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel detailHost = new() { Margin = new Thickness(25) };
    private CancellationTokenSource? operationCts;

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
    private ModSelection? modsSelectionBar;
    private Button? modsEnableButton;
    private Button? modsDisableButton;
    private Button? modsDeleteButton;
    private bool modsBuilding;

    public LunarPage(DesktopContext context)
    {
        this.context = context;
        service = new LunarService(context);
        prefs = ClientPreferences.For(context);
        operation = new OperationPanel(context);
    }

    public Control Build(LunarProfile? modProfile = null)
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        root.Children.Add(operation.Root);
        var scroll = UiKit.Scroll(detailHost);
        Grid.SetRow(scroll,1);
        root.Children.Add(scroll);
        operation.CancelRequested += () =>
        {
            operationCts?.Cancel();
            operation.ShowCancelling();
        };
        root.DetachedFromVisualTree += (_, _) => lifetime.Cancel();
        root.AttachedToVisualTree += (_, _) =>
        {
            EnsureLifetime();
            if (modProfile == null) _ = RefreshLauncherStatusAsync();
        };
        if (modProfile == null) BuildDownload();
        else BuildModsHost(modProfile, root);
        return root;
    }

    private void BuildDownload()
    {
        var intro = new Grid { ColumnDefinitions = new("48,*") };
        var image = context.Window.VersionIcon("Lunar",36);
        image.Margin = new Thickness(0,2,12,0);
        image.VerticalAlignment = VerticalAlignment.Top;
        intro.Children.Add(image);
        var description = new StackPanel { Spacing = 4 };
        description.Children.Add(UiKit.Body(context.T(
            "Lunar Client 是面向 Minecraft Java 版的第三方客户端，内置游戏模组和个性化选项。",
            "Lunar Client is a third-party client for Minecraft Java with built-in mods and customization.",
            "Lunar Client 是面向 Minecraft Java 版的第三方用戶端，內建遊戲模組與個人化選項。")));
        description.Children.Add(UiKit.Body(context.T(
            "安装后，在启动页的版本选择中打开 Lunar 版本。",
            "After installation, open Lunar versions in the version selector on the launch page.",
            "安裝後，在啟動頁的版本選擇中開啟 Lunar 版本。")));
        Grid.SetColumn(description,1);
        intro.Children.Add(description);
        var actions = UiKit.Wrap();
        var download = UiKit.Button(context.T("下载 Lunar Client", "Download Lunar Client","下載 Lunar Client"),primary:true);
        download.Width = 185;
        download.Height = 35;
        download.Click += AsyncClick(DownloadInstallerAsync);
        actions.Children.Add(download);
        var refresh = UiKit.Button(context.T("刷新安装状态","Refresh status","重新整理安裝狀態"));
        refresh.Width = 145;
        refresh.Height = 35;
        refresh.Click += AsyncClick(RefreshLauncherStatusAsync);
        actions.Children.Add(refresh);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        {
            var choose = UiKit.Button(context.T("选择 Lunar Client 目录", "Choose Lunar Client folder", "選擇 Lunar Client 資料夾"));
            choose.Click += AsyncClick(async () =>
            {
                if (await context.ChooseFolderAsync() is not { } folder) return;
                var path = LunarService.ResolveLauncherPath(folder, OperatingSystem.IsMacOS());
                if (path == null)
                {
                    Notify(context.T("所选目录中未找到 Lunar Client。", "Lunar Client was not found in the selected folder.",
                        "在所選資料夾中找不到 Lunar Client。"), true);
                    return;
                }
                prefs.LunarLauncherPath = folder;
                UpdateLauncherStatus();
            });
            var reset = UiKit.Button(context.T("恢复自动检测", "Restore automatic detection", "恢復自動偵測"));
            reset.Click += AsyncClick(async () =>
            {
                prefs.LunarLauncherPath = "";
                await RefreshLauncherStatusAsync();
            });
            actions.Children.Add(choose);
            actions.Children.Add(reset);
        }
        var header = new StackPanel { Spacing = 12, Children = { intro,launcherStatus,actions,statusText } };
        detailHost.Children.Add(UiKit.Card(header,"Lunar Client"));
        var tools = new StackPanel { Spacing = 6 };
        tools.Children.Add(UiKit.Body(context.T(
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
        viewTool.Width = 160;
        viewTool.Height = 35;
        viewTool.HorizontalAlignment = HorizontalAlignment.Center;
        tools.Spacing = 12;
        tools.Children.Add(viewTool);
        detailHost.Children.Add(UiKit.Card(tools,"NoMoreLunarPlus"));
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

    private async Task RefreshLauncherStatusAsync()
    {
        var token = lifetime.Token;
        try
        {
            await service.DiscoverLauncherAsync(prefs.LunarLauncherPath, token);
            if (!token.IsCancellationRequested) UpdateLauncherStatus();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void UpdateLauncherStatus()
    {
        string? exe = service.FindLauncher(prefs.LunarLauncherPath);
        launcherStatus.Text = exe == null
            ? context.T("未找到 Lunar Client。可以选择已有目录，或下载官方安装程序。",
                "Lunar Client was not found. Choose an existing folder or download the official installer.",
                "找不到 Lunar Client。可以選擇現有資料夾，或下載官方安裝程式。")
            : context.T("已安装 Lunar Client。","Lunar Client is installed.","已安裝 Lunar Client。");
        ToolTip.SetTip(launcherStatus,exe);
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

    // ---- Lunar profile local Mod manager --------------------------------

    private void BuildModsHost(LunarProfile profile, Grid root)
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
        detailHost.Margin = new Thickness(25, 25, 25, 25);
        detailHost.Spacing = 15;
        modsBuilding = true;
        modsSearchBox = new TextBox
        {
            PlaceholderText = context.T("搜索 Mod 名称、文件名、版本或作者",
                "Search Mod name, filename, version or author",
                "搜尋 Mod 名稱、檔案名稱、版本或作者"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Height = 35, MinHeight = 35,
            Background = Brushes.White
        };
        modsSearchBox.TextChanged += (_, _) =>
        {
            if (modsBuilding) return;
            modsQuery = modsSearchBox.Text?.Trim() ?? "";
            ApplyModFilter();
        };
        detailHost.Children.Add(modsSearchBox);
        Button ToolButton(string title, bool primary, double width = 110)
        {
            var button = new Button
            {
                Content = title, MinWidth = width, Height = 35, Padding = new Thickness(10, 0),
                Margin = new Thickness(0, 0, 15, 7)
            };
            if (primary) button.Classes.Add("primary");
            return button;
        }
        Button Pill(string title, Action click)
        {
            var button = new Button
            {
                Content = title, Margin = new Thickness(2, 0), Padding = new Thickness(11, 0)
            };
            button.Classes.Add("pill");
            button.Click += (_, _) => click();
            return button;
        }
        var toolbox = new WrapPanel { ItemSpacing = 0, LineSpacing = 0 };
        Button openFolder = ToolButton(context.T("打开 Mod 文件夹", "Open Mods folder", "開啟 Mod 資料夾"), true);
        openFolder.Click += (_, _) => OpenModsFolder(profile);
        toolbox.Children.Add(openFolder);
        Button install = ToolButton(context.T("从文件安装", "Install from file", "從檔案安裝"), false);
        install.Click += AsyncClick(() => InstallModsFromFileAsync(profile));
        toolbox.Children.Add(install);
        Button selectAll = ToolButton(context.T("全选", "Select all", "全選"), false);
        selectAll.Click += (_, _) => SelectAllVisibleMods();
        toolbox.Children.Add(selectAll);
        detailHost.Children.Add(D.Card(toolbox, new Thickness(15, 11, 15, 8)));
        var tabs = new WrapPanel { ItemSpacing = 0, LineSpacing = 4 };
        modsFilterAllButton = Pill(context.T("全部", "All", "全部"), () => SetModFilter(0));
        tabs.Children.Add(modsFilterAllButton);
        modsFilterEnabledButton = Pill(context.T("已启用", "Enabled", "已啟用"), () => SetModFilter(1));
        tabs.Children.Add(modsFilterEnabledButton);
        modsFilterDisabledButton = Pill(context.T("已禁用", "Disabled", "已停用"), () => SetModFilter(2));
        tabs.Children.Add(modsFilterDisabledButton);
        var reload = D.Surface(D.Glyph("M15,6 A7,7 0 1 0 15,11 M15,1 L15,6 10,6", 14, 14),
            () => RefreshModsList(profile));
        reload.Width = reload.Height = 28;
        reload.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(reload, context.T("刷新", "Refresh", "重新整理"));
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        header.Children.Add(tabs);
        Grid.SetColumn(reload, 1);
        header.Children.Add(reload);
        modsStatus = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false, Foreground = UiKit.Danger
        };
        modsListPanel = new StackPanel { Spacing = 2 };
        var listBody = new StackPanel { Spacing = 8 };
        listBody.Children.Add(header);
        listBody.Children.Add(modsStatus);
        listBody.Children.Add(modsListPanel);
        detailHost.Children.Add(D.Card(listBody));
        modsSelectionBar = new ModSelection();
        modsEnableButton = modsSelectionBar.Add(ModAction.Enable, context.T("启用", "Enable", "啟用"));
        modsEnableButton.Click += AsyncClick(() => SetSelectedModsEnabledAsync(true));
        modsDisableButton = modsSelectionBar.Add(ModAction.Disable, context.T("禁用", "Disable", "停用"));
        modsDisableButton.Click += AsyncClick(() => SetSelectedModsEnabledAsync(false));
        modsDeleteButton = modsSelectionBar.Add(ModAction.Remove, context.T("删除", "Delete", "刪除"));
        modsDeleteButton.Click += AsyncClick(DeleteSelectedModsAsync);
        var cancel = modsSelectionBar.Add(ModAction.Cancel, context.T("取消选择", "Clear selection", "取消選取"));
        cancel.Click += (_, _) => ClearModSelection();
        Grid.SetRow(modsSelectionBar.Card, 1);
        root.Children.Add(modsSelectionBar.Card);
        modsBuilding = false;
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
        {
            modsFilterAllButton.Content = string.Format(CultureInfo.InvariantCulture, context.T("全部 ({0})",
                "All ({0})", "全部 ({0})"), allMods.Count);
            modsFilterAllButton.Classes.Set("current", modFilter == 0);
        }
        if (modsFilterEnabledButton is not null)
        {
            modsFilterEnabledButton.Content = string.Format(CultureInfo.InvariantCulture, context.T("已启用 ({0})",
                "Enabled ({0})", "已啟用 ({0})"), enabledCount);
            modsFilterEnabledButton.Classes.Set("current", modFilter == 1);
        }
        if (modsFilterDisabledButton is not null)
        {
            modsFilterDisabledButton.Content = string.Format(CultureInfo.InvariantCulture, context.T("已禁用 ({0})",
                "Disabled ({0})", "已停用 ({0})"), allMods.Count - enabledCount);
            modsFilterDisabledButton.Classes.Set("current", modFilter == 2);
        }
        modsListPanel.Children.Clear();
        modChecks.Clear();
        modsStatus.IsVisible = false;
        modsStatus.Text = "";
        if (filteredMods.Count == 0)
        {
            modsListPanel.Children.Add(UiKit.Muted(allMods.Count == 0
                ? context.T("该档案的 Mod 文件夹中还没有 Mod。可以从文件安装，或在 Lunar Client 中管理。",
                    "This profile's Mod folder has no Mods yet. Install from a file or manage them in Lunar Client.",
                    "該檔案的 Mod 資料夾中還沒有 Mod。可以從檔案安裝，或在 Lunar Client 中管理。")
                : context.T("没有匹配当前筛选条件的 Mod。",
                    "No Mods match the current filter.", "沒有符合目前篩選條件的 Mod。")));
        }
        else
        {
            foreach (LunarModEntry mod in filteredMods) modsListPanel.Children.Add(CreateModRow(mod));
        }
        UpdateModsSelectionUi();
    }

    private Control CreateModRow(LunarModEntry mod)
    {
        string key = mod.FileName;
        var check = new CheckBox
        {
            IsChecked = selectedModKeys.Contains(key),
            VerticalAlignment = VerticalAlignment.Center
        };
        check.Margin = new Thickness(2, 0, 4, 0);
        modChecks[key] = check;
        var accent = Application.Current?.Resources["JimmBlue"] as IBrush ?? Brush.Parse("#2B4BAD");
        string status = mod.Enabled
            ? context.T("已启用", "Enabled", "已啟用")
            : context.T("已禁用", "Disabled", "已停用");
        var title = D.Caption(mod.Title, 14);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Foreground = mod.Enabled ? D.Ink : D.Grey;
        if (!mod.Enabled) title.TextDecorations = TextDecorations.Strikethrough;
        var state = D.Caption(status, 11);
        state.Foreground = mod.Enabled ? accent : D.Grey;
        state.FontWeight = FontWeight.SemiBold;
        var version = D.Caption(mod.Version, 12, true);
        version.IsVisible = !string.IsNullOrWhiteSpace(mod.Version);
        var titleLine = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 7
        };
        titleLine.Children.Add(title);
        Grid.SetColumn(state, 1);
        titleLine.Children.Add(state);
        Grid.SetColumn(version, 2);
        titleLine.Children.Add(version);
        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mod.Authors)) metaParts.Add(mod.Authors);
        metaParts.Add(mod.FileName);
        if (!string.IsNullOrWhiteSpace(mod.Description))
        {
            string description = mod.Description.Replace("\r\n", " ").Replace("\n", " ").Trim();
            if (description.Length > 220) description = description.Substring(0, 220) + "…";
            if (description.Length > 0) metaParts.Add(description);
        }
        var meta = D.Caption(string.Join("  ·  ", metaParts), 12, true);
        meta.TextTrimming = TextTrimming.CharacterEllipsis;
        var info = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(titleLine);
        info.Children.Add(meta);
        var iconBox = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(6), ClipToBounds = true,
            Background = Brush.Parse("#0E000000"), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Opacity = mod.Enabled ? 1 : .62,
            Child = D.Icon("Icons/NoIcon", 34)
        };
        iconBox.Margin = new Thickness(0, 0, 6, 0);
        Button IconButton(string tip, string path, EventHandler<RoutedEventArgs> click)
        {
            var button = D.Surface(D.Glyph(path, 14, 14), () => { });
            button.Width = button.Height = 25;
            ToolTip.SetTip(button, tip);
            button.Click += click;
            return button;
        }
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right
        };
        actions.Children.Add(IconButton(context.T("打开文件位置", "Open file location", "開啟檔案位置"),
            "M1,3 H6 L8,5 H15 V14 H1 Z", (_, _) => UiKit.OpenExplorer(mod.FullPath)));
        actions.Children.Add(IconButton(mod.Enabled ? context.T("禁用", "Disable", "停用") : context.T("启用", "Enable", "啟用"),
            mod.Enabled ? "M8,1 A7,7 0 1 0 8.01,1 M4,8 H12" : "M1,8 L6,13 15,3",
            AsyncClick(() => ToggleModAsync(mod))));
        actions.Children.Add(IconButton(context.T("删除", "Delete", "刪除"),
            "M1,4 H15 M6,1 H10 M3,4 L4,15 H12 L13,4 M6,7 V12 M10,7 V12",
            AsyncClick(() => DeleteModAsync(mod))));
        var entry = D.Line("29,40,*,Auto", check, iconBox, info, actions);
        entry.MinHeight = 48;
        var row = new Border
        {
            Child = entry, MinHeight = 48, CornerRadius = new CornerRadius(3),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(0, 0, 2, 0)
        };
        void PaintRow()
        {
            bool selected = selectedModKeys.Contains(key);
            row.Background = selected ? Brush.Parse("#EEF3FC")
                : entry.IsPointerOver ? Brush.Parse("#F3F5FA") : Brushes.Transparent;
            row.BorderBrush = selected ? accent : Brushes.Transparent;
        }
        void UpdateActions() => actions.Opacity = entry.IsPointerOver || entry.IsKeyboardFocusWithin ? 1 : 0;
        PaintRow();
        UpdateActions();
        check.IsCheckedChanged += (_, _) =>
        {
            if (check.IsChecked == true) selectedModKeys.Add(key);
            else selectedModKeys.Remove(key);
            UpdateModsSelectionUi();
            PaintRow();
        };
        entry.PointerEntered += (_, _) => { PaintRow(); UpdateActions(); };
        entry.PointerExited += (_, _) => { PaintRow(); UpdateActions(); };
        entry.GotFocus += (_, _) => { PaintRow(); UpdateActions(); };
        entry.LostFocus += (_, _) => { PaintRow(); UpdateActions(); };
        row.AttachedToVisualTree += (_, _) =>
        {
            if (row.TryFindResource("JimmMotion", out var motion) && motion is false) return;
            row.Transitions = new Transitions
            {
                new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
                new BrushTransition { Property = Border.BorderBrushProperty, Duration = TimeSpan.FromMilliseconds(120) }
            };
            actions.Transitions = new Transitions
            {
                new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(90) }
            };
        };
        return row;
    }

    private void UpdateModsSelectionUi()
    {
        if (modsSelectionBar is null) return;
        List<LunarModEntry> selected = allMods.Where(mod => selectedModKeys.Contains(mod.FileName)).ToList();
        detailHost.Margin = new Thickness(25, 25, 25, selected.Count > 0 ? 105 : 25);
        modsSelectionBar.Update(selected.Count, string.Format(CultureInfo.InvariantCulture, context.T("已选择 {0} 个 Mod",
            "{0} Mods selected", "已選取 {0} 個 Mod"), selected.Count));
        if (selected.Count == 0) return;
        if (modsEnableButton is not null) modsEnableButton.IsEnabled = selected.Any(mod => !mod.Enabled);
        if (modsDisableButton is not null) modsDisableButton.IsEnabled = selected.Any(mod => mod.Enabled);
        if (modsDeleteButton is not null) modsDeleteButton.IsEnabled = true;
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
        if (!await context.WarnAsync(message)) return;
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
        if (!await context.WarnAsync(message)) return;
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
                if (!await context.WarnAsync(string.Format(CultureInfo.InvariantCulture, context.T(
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
