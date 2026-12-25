using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.Clients;

internal sealed class HorizonPage
{
    private const int ModPageSize = 40;
    private readonly DesktopContext context;
    private readonly HorizonStore store;
    private readonly ClientPreferences prefs;
    private CancellationTokenSource lifetime = new();
    private readonly OperationPanel operation;
    private readonly InputOverlay inputOverlay;

    private Grid root = null!;
    private ScrollViewer versionsScroll = null!;
    private Grid modsView = null!;
    private ScrollViewer installedModsScroll = null!;
    private TextBlock statusText = new();
    private int tabIndex;
    private CancellationTokenSource? operationCts;

    private StackPanel releasesPanel = null!;
    private TextBlock releasesStatus = null!;
    private MyLoading releaseLoading = null!;
    private MyCard releaseLoadingCard = null!;
    private Border installCard = null!;
    private TextBox installNameBox = null!;
    private HorizonRelease? selectedRelease;
    private List<HorizonRelease> releases = new();
    private bool releasesLoading;

    private ScrollViewer modListScroll = null!;
    private ScrollViewer modDetailScroll = null!;
    private StackPanel modDetailPanel = null!;
    private TextBox modSearchBox = null!;
    private ComboBox modCategoryBox = null!;
    private readonly List<string> modCategoryKeys = new();
    private StackPanel modRowsPanel = null!;
    private TextBlock modStatus = null!;
    private MyCard modSearchCard = null!;
    private MyCard modProjectsCard = null!;
    private MyLoading modLoading = null!;
    private MyCard modLoadingCard = null!;
    private MyCard paginationBar = null!;
    private TextBlock modPageLabel = null!;
    private Button modFirstButton = null!;
    private Button modPrevButton = null!;
    private Button modNextButton = null!;
    private List<HorizonModProject> modProjects = new();
    private List<HorizonModProject> filteredProjects = new();
    private int modPageIndex;
    private string modQuery = "";
    private string modCategory = "";
    private bool modsLoaded;
    private bool modsLoading;
    private HorizonModProject? modDetailProject;
    private HorizonBuild? modTarget;
    private List<HorizonBuild> currentModBuilds = new();
    private readonly List<string> modTargetTags = new();
    private StackPanel modVersionsPanel = null!;
    private TextBlock modTargetLabel = null!;
    private bool updatingModDetail;

    private ComboBox installedModBuildBox = null!;
    private readonly List<string> installedModBuildTags = new();
    private string installedModBuildTag = "";
    private bool updatingInstalledModBuild;
    private StackPanel installedModsPanel = null!;
    private TextBlock installedModsStatus = null!;
    private Border modSelectionBar = null!;
    private TextBlock modSelectLabel = null!;
    private Button modEnableButton = null!;
    private Button modDisableButton = null!;
    private Button modDeleteButton = null!;
    private readonly HashSet<string> selectedInstalledMods = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> installedModEnabled = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CheckBox> installedModChecks = new(StringComparer.OrdinalIgnoreCase);
    private HorizonBuild? installedModsBuild;
    private Button? installedModsOpenButton;

    public HorizonPage(DesktopContext context)
    {
        this.context = context;
        store = new HorizonStore(context);
        prefs = ClientPreferences.For(context);
        operation = new OperationPanel(context);
        inputOverlay = new InputOverlay(context);
    }

    public Control Build(int initialTab = 0)
    {
        root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        root.Children.Add(operation.Root);
        versionsScroll = UiKit.Scroll(BuildVersionsPanel());
        Grid.SetRow(versionsScroll, 1);
        root.Children.Add(versionsScroll);
        modsView = BuildModsView();
        Grid.SetRow(modsView, 1);
        root.Children.Add(modsView);
        installedModsScroll = UiKit.Scroll(BuildInstalledModsView());
        Grid.SetRow(installedModsScroll, 1);
        root.Children.Add(installedModsScroll);
        Grid.SetRowSpan(inputOverlay.Panel, 2);
        root.Children.Add(inputOverlay.Panel);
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
            if (wasCanceled)
            {
                releasesLoading = false;
                modsLoading = false;
            }
            RefreshInstalled();
            if (tabIndex == 0) _ = RunSafeAsync(() => LoadReleasesAsync(false));
            if (tabIndex == 1 && !modsLoaded) _ = RunSafeAsync(() => LoadModCatalogAsync(false));
        };
        tabIndex = initialTab;
        versionsScroll.IsVisible = initialTab == 0;
        modsView.IsVisible = initialTab == 1;
        installedModsScroll.IsVisible = initialTab == 2;
        return root;
    }

    private EventHandler<RoutedEventArgs> AsyncClick(Func<Task> action)
    {
        return async (_, _) =>
        {
            try
            {
                await action();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Notify(ex.Message, true);
            }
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

    private IProgress<string> ReportProgress(CancellationTokenSource cts)
    {
        return new Progress<string>(message =>
        {
            if (!ReferenceEquals(operationCts, cts) || string.IsNullOrWhiteSpace(message)) return;
            operation.SetMessage(message);
            if (root is null) context.Status(message);
            statusText.IsVisible = true;
            statusText.Text = message;
            statusText.Foreground = UiKit.Warning;
        });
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

    private Control BuildVersionsPanel()
    {
        var panel = D.Sheet();
        panel.Margin = new Thickness(25);
        installNameBox = new TextBox();
        installCard = BuildInstallCard();
        panel.Children.Add(installCard);
        releaseLoading = new MyLoading
        {
            Text = context.T("正在获取 Horizon 版本列表", "Loading Horizon versions", "正在取得 Horizon 版本清單"),
            Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!
        };
        releaseLoading.Running = false;
        releaseLoadingCard = new MyCard
        {
            Child = releaseLoading, Padding = new Thickness(20, 20, 20, 17),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(40), IsVisible = false
        };
        releaseLoadingCard.PointerReleased += (_, e) =>
        {
            if (releaseLoading.IsError && e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left)
                _ = RunSafeAsync(() => LoadReleasesAsync(true));
        };
        panel.Children.Add(releaseLoadingCard);
        releasesStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, IsVisible = false };
        var refresh = UiKit.Button(context.T("刷新","Refresh","重新整理"));
        refresh.Click += AsyncClick(() => LoadReleasesAsync(true));
        var status = D.Line("*,Auto",releasesStatus,refresh);
        status.Bind(Control.IsVisibleProperty,releasesStatus.GetObservable(Control.IsVisibleProperty));
        panel.Children.Add(status);
        releasesPanel = new StackPanel { Spacing = 15 };
        panel.Children.Add(releasesPanel);
        return panel;
    }

    private Border BuildInstallCard()
    {
        return new Border
        {
            IsVisible = false,
            Background = Brushes.Transparent,
            Margin = new Thickness(0, 0, 0, 12)
        };
    }

    // Mirrors PageDownloadInstall's Horizon branch: CardSelectName followed by the
    // two switchable "Minecraft" and "Horizon" cards and the bottom download button.
    private void ShowInstallSelection(HorizonRelease release)
    {
        var stack = new StackPanel { Spacing = 15 };
        var top = new StackPanel { Spacing = 6 };
        var back = D.Surface(D.Glyph("M8,1 L1,8 8,15", 14, 16), () =>
        {
            selectedRelease = null;
            installCard.IsVisible = false;
            releasesPanel.IsVisible = true;
            versionsScroll.Offset = default;
        });
        back.Width = back.Height = 30;
        back.Margin = new Thickness(2, 0, 6, 0);
        var logo = D.Icon("Icons/Horizon", 32);
        logo.Margin = new Thickness(0, 0, 6, 0);
        installNameBox = new TextBox
        {
            FontSize = 15, MinHeight = 30, HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0)
        };
        installNameBox.Text = store.SuggestInstanceName(release);
        top.Children.Add(D.Line("Auto,Auto,*", back, logo, installNameBox));
        var hint = new TextBlock { Foreground = UiKit.Danger, FontSize = 12.5, IsVisible = false };
        top.Children.Add(hint);
        stack.Children.Add(D.Card(top, new Thickness(14, 11, 16, 11)));

        var minecraft = new D.Fold("Minecraft", body =>
        {
            body.Children.Clear();
            foreach (var group in releases.Where(x => x.CanInstall).OrderBy(x => x.Archived)
                         .GroupBy(x => x.MinecraftVersion))
            {
                HorizonRelease target = group.Key == release.MinecraftVersion ? release : group.First();
                var item = D.Item("Icons/Horizon", group.Key, target.Title, () => SelectRelease(target));
                item.Height = 46;
                body.Children.Add(item);
            }
        });
        minecraft.Detail.Text = release.MinecraftVersion;
        stack.Children.Add(minecraft.View);

        var horizon = new D.Fold("Horizon", body =>
        {
            body.Children.Clear();
            foreach (var itemRelease in releases.Where(x => x.CanInstall && x.MinecraftVersion == release.MinecraftVersion)
                         .OrderBy(x => x.Archived).ThenByDescending(x => x.Title))
            {
                var captured = itemRelease;
                var item = D.Item("Icons/Horizon", captured.Title, captured.Archived
                    ? context.T("可从本地缓存安装", "Can install from local cache", "可從本機快取安裝")
                    : "Minecraft " + captured.MinecraftVersion + " · " +
                      (captured.Size / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
                    () => SelectRelease(captured));
                item.Height = 46;
                body.Children.Add(item);
            }
        }, "Icons/Horizon");
        horizon.Detail.Text = release.Title;
        stack.Children.Add(horizon.View);

        Button start = new()
        {
            Content = context.T(release.Archived ? "从本地安装" : "开始下载",
                release.Archived ? "Install from cache" : "Start download",
                release.Archived ? "從本機安裝" : "開始下載"),
            Height = 42, MinWidth = 148, Padding = new Thickness(20, 0, 20, 0),
            HorizontalAlignment = HorizontalAlignment.Center, FontSize = 16,
            CornerRadius = new CornerRadius(21), BorderThickness = new Thickness(0),
            Foreground = Brushes.White, Background = (IBrush)Application.Current!.Resources["JimmBlue"]!,
            Margin = new Thickness(0, 18, 0, 16)
        };
        void Validate()
        {
            string name = installNameBox.Text?.Trim() ?? "";
            bool valid = name.Length is > 0 and <= 70;
            start.IsEnabled = valid;
            hint.IsVisible = !valid;
            hint.Text = name.Length == 0
                ? context.T("请输入实例名称", "Enter an instance name", "請輸入實例名稱")
                : name.Length > 70
                    ? context.T("实例名称最多 70 个字符", "Instance name must be at most 70 characters",
                        "實例名稱最多 70 個字元")
                    : "";
        }
        installNameBox.TextChanged += (_, _) => Validate();
        start.Click += AsyncClick(InstallSelectedReleaseAsync);
        stack.Children.Add(start);
        Validate();
        installCard.Child = stack;
    }

    private void SelectRelease(HorizonRelease release)
    {
        if (!release.CanInstall) return;
        selectedRelease = release;
        ShowInstallSelection(release);
        installCard.IsVisible = true;
        releasesPanel.IsVisible = false;
        versionsScroll.Offset = default;
        installNameBox.Focus();
        installNameBox.SelectAll();
    }

    private async Task LoadReleasesAsync(bool force)
    {
        if (releasesLoading) return;
        releasesLoading = true;
        releaseLoading.IsError = false;
        releaseLoading.Text = context.T("正在获取 Horizon 版本列表", "Loading Horizon versions", "正在取得 Horizon 版本清單");
        releaseLoading.Running = true;
        releaseLoadingCard.IsVisible = true;
        releasesPanel.IsVisible = false;
        installCard.IsVisible = false;
        releasesStatus.IsVisible = true;
        releasesStatus.Foreground = Brushes.Gray;
        releasesStatus.Text = context.T("正在读取 Horizon 版本列表……",
            "Loading Horizon versions...", "正在讀取 Horizon 版本清單……");
        try
        {
            List<HorizonRelease> list = await store.FetchCatalogAsync(force, lifetime.Token);
            releases = list;
            if (selectedRelease is not null)
                selectedRelease = releases.FirstOrDefault(item =>
                    item.CanInstall && string.Equals(item.Tag, selectedRelease.Tag, StringComparison.OrdinalIgnoreCase));
            if (selectedRelease is null)
            {
                installCard.IsVisible = false;
                releasesPanel.IsVisible = true;
            }
            if (releases.Count == 0)
            {
                releasesStatus.IsVisible = true;
                releasesStatus.Text = string.Format(CultureInfo.InvariantCulture, context.T(
                    "当前平台（{0}）没有可用的 Horizon 版本。",
                    "No Horizon versions are available for this platform ({0}).",
                    "目前平台（{0}）沒有可用的 Horizon 版本。"), HorizonPlatform.Current.DisplayKey);
            }
            else
            {
                releasesStatus.IsVisible = false;
            }
            RefreshReleaseRows();
            releaseLoading.Running = false;
            releaseLoadingCard.IsVisible = false;
            if (selectedRelease is not null)
            {
                ShowInstallSelection(selectedRelease);
                installCard.IsVisible = true;
                releasesPanel.IsVisible = false;
            }
            else releasesPanel.IsVisible = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            releaseLoading.Running = false;
            releaseLoading.IsError = true;
            releaseLoading.TextError = context.T("无法获取 Horizon 版本列表，请检查网络后重试。",
                "Could not load Horizon versions. Check your network and retry.",
                "無法取得 Horizon 版本清單，請檢查網路後重試。");
            releasesStatus.IsVisible = true;
            releasesStatus.Foreground = UiKit.Danger;
            releasesStatus.Text = context.T("读取 Horizon 版本列表失败：",
                "Could not load Horizon versions: ", "讀取 Horizon 版本清單失敗：") + ex.Message;
        }
        finally
        {
            releasesLoading = false;
        }
    }

    private void RefreshReleaseRows()
    {
        releasesPanel.Children.Clear();
        if (releases.Count == 0) return;
        List<HorizonBuild> builds;
        try { builds = store.GetInstalledBuilds(); } catch { builds = new List<HorizonBuild>(); }
        var byRelease = builds.ToLookup(build => build.BuildTag, StringComparer.OrdinalIgnoreCase);
        void AddGroup(string title, HorizonRelease[] items)
        {
            if (items.Length == 0) return;
            var card = new D.Fold(title, list => D.Fill(list, items, ReleaseRow,
                context.T("显示更多","Show more","顯示更多")));
            card.Expand(true);
            releasesPanel.Children.Add(card.View);
        }
        AddGroup(context.T("最新版本","Latest version","最新版本"),[releases[0]]);
        AddGroup(context.T("其他 Horizon 版本","Other Horizon versions","其他 Horizon 版本"),releases.Skip(1).ToArray());

        Control ReleaseRow(HorizonRelease release)
        {
            List<HorizonBuild> matches = byRelease[release.Tag].ToList();
            HorizonBuild? installed = matches.FirstOrDefault(build =>
                    string.Equals(build.Tag, release.Tag, StringComparison.OrdinalIgnoreCase)) ??
                matches.FirstOrDefault();
            string info;
            if (!release.SupportsCurrentPlatform)
            {
                info = "Minecraft " + release.MinecraftVersion + " · " +
                    string.Format(CultureInfo.InvariantCulture, context.T("此平台不可用（{0}）",
                        "Unavailable on this platform ({0})",
                        "此平台無法使用（{0}）"), HorizonPlatform.Current.DisplayKey);
            }
            else if (release.Archived)
            {
                info = "Minecraft " + release.MinecraftVersion + " · " +
                    (release.CanInstall
                        ? context.T("可从本地缓存安装", "Can install from local cache", "可從本機快取安裝")
                        : context.T("本地安装包不可用", "Local package unavailable", "本機安裝包不可用"));
            }
            else
            {
                info = "Minecraft " + release.MinecraftVersion + " · " +
                    (release.Size / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            }
            if (installed is not null)
            {
                string suffix = matches.Count > 1 ? " (" + matches.Count.ToString(CultureInfo.InvariantCulture) + ")" : "";
                info = string.Format(CultureInfo.InvariantCulture, context.T("已安装{0} · {1}",
                    "Installed{0} · {1}", "已安裝{0} · {1}"), suffix, info);
            }
            var item = D.Item("Icons/Horizon",release.Title,info,() => SelectRelease(release));
            item.Height = 46;
            item.IsEnabled = release.CanInstall;
            if (installed == null) return item;
            var delete = D.Surface(new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(InstanceIcons.Delete), Fill = D.Grey, Stretch = Stretch.Uniform,
                Height = 15, Width = 15, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }, () => _ = RunSafeAsync(() => DeleteBuildAsync(installed)));
            delete.Width = delete.Height = 30;
            delete.Opacity = 0;
            ToolTip.SetTip(delete,context.T("删除版本","Delete version","刪除版本"));
            var row = D.Line("*,Auto",item,delete);
            row.PointerEntered += (_,_) => delete.Opacity = 1;
            row.PointerExited += (_,_) => delete.Opacity = 0;
            return row;
        }
    }

    private async Task InstallSelectedReleaseAsync()
    {
        HorizonRelease? release = selectedRelease;
        if (release is null) return;
        if (!release.CanInstall)
        {
            Notify(context.T("此版本在当前平台不可用。", "This version is unavailable on this platform.",
                "此版本在目前平台無法使用。"), true);
            return;
        }
        if (operationCts is not null)
        {
            Notify(context.T("已有操作正在进行，请稍候。", "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"), true);
            return;
        }
        string displayName = installNameBox.Text?.Trim() ?? "";
        if (displayName.Length == 0) displayName = store.SuggestInstanceName(release);
        if (displayName.Length > 70)
        {
            Notify(context.T("实例名称最多 70 个字符。", "Instance name must be at most 70 characters.",
                "實例名稱最多 70 個字元。"), true);
            return;
        }
        CancellationTokenSource cts = BeginOperation(context.T("正在安装 Horizon 版本……",
            "Installing Horizon version...", "正在安裝 Horizon 版本……"));
        try
        {
            IProgress<(long Done, long Total)> progress = DownloadProgress(cts, release.Title);
            string archive = store.ReleaseArchivePath(release);
            bool valid = await Task.Run(() => store.IsReleaseArchiveValid(release, archive), cts.Token);
            if (!valid)
            {
                if (release.Archived)
                    throw new InvalidDataException(context.T("本地安装包不可用，请刷新版本列表。",
                        "The local installer is unavailable. Refresh the version list.",
                        "本機安裝包不可用，請重新整理版本清單。"));
                if (string.IsNullOrWhiteSpace(release.DownloadUrl))
                    throw new InvalidDataException(context.T("此版本没有可用的下载地址。",
                        "This version has no download address.",
                        "此版本沒有可用的下載位址。"));
                progress.Report((0, release.Size));
                await store.DownloadVerifiedAsync(release.DownloadUrl, archive, release.Size, release.Sha256,
                    "SHA256", progress, cts.Token);
            }
            operation.SetIndeterminate(true);
            operation.SetMessage(context.T("正在安装 Horizon 版本……", "Installing Horizon version...",
                "正在安裝 Horizon 版本……"));
            HorizonBuild installed = await Task.Run(() =>
                store.InstallAnotherReleaseInstance(release, archive, displayName), cts.Token);
            prefs.Select(installed.Tag);
            selectedRelease = null;
            installCard.IsVisible = false;
            RefreshInstalled();
            RefreshReleaseRows();
            Notify(string.Format(CultureInfo.InvariantCulture, context.T(
                "{0} 已就绪，可以在启动页选择并启动。",
                "{0} is ready. Select and launch it from the launch page.",
                "{0} 已就緒，可以在啟動頁選擇並啟動。"), installed.Name));
            context.Window.ShowHome();
        }
        catch (OperationCanceledException)
        {
            Notify(context.T("已取消下载 Horizon 版本。", "Horizon version download canceled.",
                "已取消下載 Horizon 版本。"));
        }
        catch (Exception ex)
        {
            Notify(context.T("Horizon 版本下载或安装失败：",
                "Horizon version download or installation failed: ",
                "Horizon 版本下載或安裝失敗：") + ex.Message, true);
        }
        finally
        {
            EndOperation(cts);
        }
    }

    private void RefreshInstalled()
    {
        try { RefreshInstalledModSelectors(store.GetInstalledBuilds()); }
        catch (Exception ex)
        {
            RefreshInstalledModSelectors([]);
            Notify(ex.Message, true);
        }
    }

    private async Task DuplicateBuildAsync(HorizonBuild build)
    {
        string suggested = build.Name + " " + context.T("副本", "Copy", "副本");
        string? result = await inputOverlay.ShowAsync(context.T("复制 Horizon 实例", "Duplicate Horizon instance",
            "複製 Horizon 實例"), suggested);
        if (result is null) return;
        if (operationCts is not null)
        {
            Notify(context.T("已有操作正在进行，请稍候。", "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"), true);
            return;
        }
        CancellationTokenSource cts = BeginOperation(context.T("正在复制 Horizon 实例……",
            "Copying Horizon instance...", "正在複製 Horizon 實例……"));
        operation.SetIndeterminate(true);
        try
        {
            string name = string.IsNullOrWhiteSpace(result) ? suggested : result.Trim();
            HorizonBuild copy = await Task.Run(() => store.CreateInstance(build, name), cts.Token);
            RefreshInstalled();
            RefreshReleaseRows();
            Notify(string.Format(CultureInfo.InvariantCulture, context.T("已创建副本：{0}",
                "Created copy: {0}", "已建立副本：{0}"), copy.Name));
        }
        catch (OperationCanceledException)
        {
            Notify(context.T("已取消复制。", "Copy canceled.", "已取消複製。"));
        }
        catch (Exception ex)
        {
            Notify(context.T("复制 Horizon 实例失败：", "Could not duplicate Horizon instance: ",
                "複製 Horizon 實例失敗：") + ex.Message, true);
        }
        finally
        {
            EndOperation(cts);
        }
    }

    private async Task DeleteBuildAsync(HorizonBuild build)
    {
        string message = string.Format(CultureInfo.InvariantCulture, context.T(
            "确定要删除此 Horizon 版本吗？\n{0}\n如果这是该构建的最后一个实例，版本文件和已准备的资源会被删除；实例的存档与 Horizon Mod 会保留。",
            "Delete this Horizon version?\n{0}\nIf this is the last instance of the build, version files and prepared resources are removed; saves and Horizon Mods in the instance stay.",
            "確定要刪除此 Horizon 版本嗎？\n{0}\n如果這是該建置的最後一個實例，版本檔案與已準備的資源會被刪除；實例的存檔與 Horizon Mod 會保留。"), build.Name);
        if (!await context.ConfirmAsync(message)) return;
        try
        {
            bool deleted = await Task.Run(() => store.DeleteBuild(build.Tag));
            if (!deleted) return;
            prefs.SetHorizonFavorite(build.Tag, false);
            if (string.Equals(prefs.HorizonSelectedTag, build.Tag, StringComparison.OrdinalIgnoreCase))
                prefs.HorizonSelectedTag = "";
            if (selectedRelease is not null &&
                string.Equals(selectedRelease.Tag, build.Tag, StringComparison.OrdinalIgnoreCase))
            {
                selectedRelease = null;
                installCard.IsVisible = false;
            }
            RefreshInstalled();
            RefreshReleaseRows();
            Notify(context.T("Horizon 版本已删除。", "Horizon version deleted.", "Horizon 版本已刪除。"));
        }
        catch (Exception ex)
        {
            Notify(context.T("删除 Horizon 版本失败：", "Could not delete Horizon version: ",
                "刪除 Horizon 版本失敗：") + ex.Message, true);
        }
    }

    private async Task PrepareBuildAsync(HorizonBuild build)
    {
        if (operationCts is not null)
        {
            Notify(context.T("已有操作正在进行，请稍候。", "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"), true);
            return;
        }
        CancellationTokenSource cts = BeginOperation(context.T("正在准备 Horizon 资源……",
            "Preparing Horizon resources...", "正在準備 Horizon 資源……"));
        operation.SetIndeterminate(true);
        try
        {
            await store.PrepareResourcesAsync(build, ReportProgress(cts), cts.Token);
            Notify(context.T("Horizon 资源已准备完成。", "Horizon resources are ready.",
                "Horizon 資源已準備完成。"));
        }
        catch (OperationCanceledException)
        {
            Notify(context.T("已取消准备。", "Preparation canceled.", "已取消準備。"));
        }
        catch (Exception ex)
        {
            Notify(context.T("准备 Horizon 资源失败：", "Could not prepare Horizon resources: ",
                "準備 Horizon 資源失敗：") + ex.Message, true);
        }
        finally
        {
            EndOperation(cts);
        }
    }

    public async Task LaunchSelectedAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EnsureLifetime();
        using var registration = ct.Register(() => lifetime.Cancel());
        var selected = store.GetInstalledBuild(prefs.HorizonSelectedTag)
            ?? throw new InvalidOperationException(context.T("请重新选择 Horizon 版本。", "Select the Horizon version again.", "請重新選擇 Horizon 版本。"));
        await LaunchBuildAsync(selected);
    }

    private async Task LaunchBuildAsync(HorizonBuild build)
    {
        if (operationCts is not null)
        {
            Notify(context.T("已有操作正在进行，请稍候。", "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"), true);
            return;
        }
        if (store.GetInstalledBuild(build.Tag) is null)
        {
            Notify(context.T("Horizon 版本尚未安装。", "Horizon version is not installed.",
                "Horizon 版本尚未安裝。"), true);
            return;
        }
        var account = context.Account;
        if (account is null || !string.Equals(account.Type, "msa", StringComparison.OrdinalIgnoreCase))
        {
            string message = context.T(
                "Horizon（Rust 版）涉及修改游戏本体代码。离线启动可能涉及破解或盗版，因此 JimmCL 不支持以离线模式启动该版本。\n\n请在启动页选择「正版」，使用拥有 Minecraft 的微软账号登录后再试。",
                "Horizon (Rust edition) modifies the game itself. Offline launch is not supported by JimmCL.\n\nSign in with a Microsoft account that owns Minecraft, then try again.",
                "Horizon（Rust 版）涉及修改遊戲本體程式碼。離線啟動可能涉及破解或盜版，因此 JimmCL 不支援以離線模式啟動該版本。\n\n請在啟動頁選擇「正版」，使用擁有 Minecraft 的 Microsoft 帳號登入後再試。");
            Notify(context.T("Horizon 仅支持 Microsoft 正版登录。",
                "Horizon only supports Microsoft sign-in.", "Horizon 僅支援 Microsoft 正版登入。"), true);
            await context.ConfirmAsync(message);
            return;
        }
        CancellationTokenSource cts = BeginOperation(context.T("正在刷新 Microsoft 账号……",
            "Refreshing Microsoft account...", "正在重新整理 Microsoft 帳號……"));
        operation.SetIndeterminate(true);
        try
        {
            IProgress<string> progress = ReportProgress(cts);
            var refreshed = await context.GetAccountAsync(cts.Token);
            if (refreshed is null ||
                !string.Equals(refreshed.Type, "msa", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(refreshed.Name) ||
                string.IsNullOrWhiteSpace(refreshed.Uuid) ||
                string.IsNullOrWhiteSpace(refreshed.AccessToken))
                throw new InvalidOperationException(context.T("Microsoft 登录未返回完整的正版会话。",
                    "Microsoft sign-in did not return a complete licensed session.",
                    "Microsoft 登入未傳回完整的正版工作階段。"));
            var session = new HorizonLaunchSession
            {
                Name = refreshed.Name.Trim(),
                Uuid = refreshed.Uuid.Trim(),
                AccessToken = refreshed.AccessToken.Trim(),
                UserType = "msa",
                Xuid = refreshed.Xuid.Trim()
            };
            progress.Report(context.T("正在准备 Horizon 资源……", "Preparing Horizon resources...",
                "正在準備 Horizon 資源……"));
            string resources = await store.PrepareResourcesAsync(build, progress, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            operation.SetMessage(context.T("正在启动 Horizon 客户端……", "Starting Horizon client...",
                "正在啟動 Horizon 用戶端……"));
            HorizonLaunchPlan plan = await store.LaunchAsync(build, session, resources, cts.Token,
                startProcess: true, progress: progress);
            if (plan.StartedProcess is null)
                throw new InvalidOperationException(context.T("Horizon 客户端进程未启动。",
                    "The Horizon client process did not start.",
                    "Horizon 用戶端程序未啟動。"));
            operation.SetMessage(context.T("正在等待游戏窗口出现……", "Waiting for the game window...",
                "正在等待遊戲視窗出現……"));
            await WaitForHorizonWindowAsync(plan.StartedProcess, cts.Token);
            if (root is not null) RefreshInstalled();
            Notify(string.Format(CultureInfo.InvariantCulture, context.T("{0} 启动成功！",
                "{0} launched successfully!", "{0} 啟動成功！"), build.Name));
        }
        catch (OperationCanceledException)
        {
            Notify(context.T("已取消启动！", "Launch canceled.", "已取消啟動！"));
        }
        catch (Exception ex)
        {
            Notify(context.T("无法启动 Horizon 版本：", "Could not launch Horizon: ",
                "無法啟動 Horizon 版本：") + ex.Message, true);
        }
        finally
        {
            EndOperation(cts);
        }
    }

    private async Task WaitForHorizonWindowAsync(Process process, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return;
        DateTime until = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < until)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (process.HasExited)
                {
                    int code = process.ExitCode;
                    if (code != 0)
                        throw new Exception(string.Format(CultureInfo.InvariantCulture, context.T(
                            "Horizon 在游戏窗口出现前退出，退出码 {0}。",
                            "Horizon exited before the game window appeared (exit code {0}).",
                            "Horizon 在遊戲視窗出現前結束，結束碼 {0}。"), code));
                    return;
                }
                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero) return;
            }
            catch (InvalidOperationException)
            {
                return;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return;
            }
            await Task.Delay(150, ct);
        }
    }

    // ---- Horizion Mods catalog ------------------------------------------

    private Grid BuildModsView()
    {
        // WPF PageDownloadHorizonMod.xaml: card title "搜索 Horizion Mod" (typo kept
        // from the original), inner StackPanel Margin="25,40,25,15", 3-row filter.
        var listPanel = D.Sheet();
        listPanel.Margin = new Thickness(25);
        var form = new StackPanel { Margin = new Thickness(25, 40, 25, 15) };
        var filters = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,1.3*,1.2*,50,Auto,1*"),
            RowDefinitions = new RowDefinitions("28,9,28"),
            Margin = new Thickness(0, 0, 0, 11),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        void Field(Control control, int column, int row, int span = 1)
        {
            if (control is TextBlock) control.Margin = new Thickness(0, 0, 18, 0);
            Grid.SetColumn(control, column);
            Grid.SetRow(control, row);
            Grid.SetColumnSpan(control, span);
            filters.Children.Add(control);
        }
        TextBlock Label(string text) => new()
        {
            Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        modSearchBox = new TextBox
        {
            PlaceholderText = context.T("搜索 Horizion Mod 名称、作者或描述",
                "Search Horizion Mods by name, author or description",
                "搜尋 Horizion Mod 名稱、作者或描述")
        };
        modSearchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            ApplyModQuery();
        };
        var sourceBox = new ComboBox
        {
            ItemsSource = new[] { "Horizon" }, SelectedIndex = 0, IsEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var versionBox = new ComboBox
        {
            ItemsSource = new[] { "Minecraft 26.3" }, SelectedIndex = 0, IsEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        modCategoryBox = new ComboBox { IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
        Field(Label(context.T("名称", "Name", "名稱")), 0, 0);
        Field(modSearchBox, 1, 0, 2);
        Field(Label(context.T("来源", "Source", "來源")), 4, 0);
        Field(sourceBox, 5, 0);
        Field(Label(context.T("版本", "Version", "版本")), 0, 2);
        Field(versionBox, 1, 2, 2);
        Field(Label(context.T("类型", "Type", "類型")), 4, 2);
        Field(modCategoryBox, 5, 2);
        var tools = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Height = 35,
            Margin = new Thickness(0, 4, 0, 6)
        };
        Button search = UiKit.Button(context.T("搜索", "Search", "搜尋"), primary: true);
        search.MinWidth = 140;
        search.Height = 35;
        search.Padding = new Thickness(13, 0);
        search.Margin = new Thickness(0, 0, 20, 0);
        search.Click += (_, _) => ApplyModQuery();
        tools.Children.Add(search);
        Button reset = UiKit.Button(context.T("重置条件", "Reset filters", "重設條件"));
        reset.MinWidth = 140;
        reset.Height = 35;
        reset.Padding = new Thickness(13, 0);
        reset.Margin = new Thickness(0, 0, 20, 0);
        reset.Click += (_, _) => ResetModQuery();
        Grid.SetColumn(reset, 1);
        tools.Children.Add(reset);
        form.Children.Add(filters);
        form.Children.Add(tools);
        modSearchCard = UiKit.Card(form, context.T("搜索 Horizion Mod", "Search Horizion Mods",
            "搜尋 Horizion Mod"), 0);
        modSearchCard.IsVisible = false;
        listPanel.Children.Add(modSearchCard);

        modRowsPanel = new StackPanel { Spacing = 0 };
        modProjectsCard = D.Card(modRowsPanel, new Thickness(12));
        modProjectsCard.IsVisible = false;
        listPanel.Children.Add(modProjectsCard);

        var pagerBody = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(10, 7)
        };
        modFirstButton = UiKit.Button(context.T("首页", "First", "首頁"));
        modFirstButton.Click += (_, _) => SetModPage(0);
        pagerBody.Children.Add(modFirstButton);
        modPrevButton = UiKit.Button(context.T("上一页", "Previous", "上一頁"));
        modPrevButton.Click += (_, _) => SetModPage(modPageIndex - 1);
        pagerBody.Children.Add(modPrevButton);
        modPageLabel = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.SemiBold,
            FontSize = 15,
            Margin = new Thickness(8, 0, 8, 0)
        };
        pagerBody.Children.Add(modPageLabel);
        modNextButton = UiKit.Button(context.T("下一页", "Next", "下一頁"));
        modNextButton.Click += (_, _) => SetModPage(modPageIndex + 1);
        pagerBody.Children.Add(modNextButton);
        foreach (Button button in new[] { modFirstButton, modPrevButton, modNextButton })
        {
            button.Height = 28;
            button.MinHeight = 0;
            button.Margin = new Thickness(0);
            button.Padding = new Thickness(10, 0);
        }
        paginationBar = D.Card(pagerBody, new Thickness(0));
        paginationBar.HorizontalAlignment = HorizontalAlignment.Center;
        paginationBar.IsVisible = false;
        listPanel.Children.Add(paginationBar);

        modLoading = new JimmCL.Desktop.MyLoading
        {
            Text = context.T("正在获取 Horizon Mod 列表", "Loading Horizon Mod list", "正在取得 Horizon Mod 清單"),
            TextError = context.T("无法获取 Horizon Mod 列表，请检查网络后重试。",
                "Could not load the Horizon Mod list. Check your network and try again.",
                "無法取得 Horizon Mod 清單。請檢查網路後重試。"),
            ShowProgress = true,
            Running = false,
            Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!,
            Margin = new Thickness(20, 20, 20, 17)
        };
        modLoadingCard = D.Card(modLoading, new Thickness(0));
        modLoadingCard.HorizontalAlignment = HorizontalAlignment.Center;
        modLoadingCard.Margin = new Thickness(40, 50);
        modLoadingCard.IsVisible = false;
        modLoadingCard.PointerReleased += (_, e) =>
        {
            if (modLoading.IsError && !modsLoading && e.InitialPressMouseButton == MouseButton.Left)
                _ = RunSafeAsync(() => LoadModCatalogAsync(true));
        };
        listPanel.Children.Add(modLoadingCard);

        modStatus = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(2, 0, 2, 0),
            IsVisible = false
        };
        listPanel.Children.Add(modStatus);

        modListScroll = UiKit.Scroll(listPanel);
        modDetailPanel = new StackPanel { Margin = new Thickness(25, 25, 25, 10), Spacing = 0 };
        modDetailScroll = UiKit.Scroll(modDetailPanel);
        modDetailScroll.IsVisible = false;
        var grid = new Grid();
        grid.Children.Add(modListScroll);
        grid.Children.Add(modDetailScroll);
        return grid;
    }

    private async Task LoadModCatalogAsync(bool force)
    {
        if (modsLoading) return;
        modsLoading = true;
        modStatus.IsVisible = false;
        modSearchCard.IsVisible = false;
        modRowsPanel.IsVisible = false;
        modProjectsCard.IsVisible = false;
        paginationBar.IsVisible = false;
        modLoading.IsError = false;
        modLoading.Text = context.T("正在获取 Horizon Mod 列表", "Loading Horizon Mod list",
            "正在取得 Horizon Mod 清單");
        modLoading.TextError = context.T("无法获取 Horizon Mod 列表，请检查网络后重试。",
            "Could not load the Horizon Mod list. Check your network and try again.",
            "無法取得 Horizon Mod 清單。請檢查網路後重試。");
        modLoading.Progress = 0;
        modLoading.Running = true;
        modLoadingCard.IsVisible = true;
        try
        {
            modProjects = await store.FetchModCatalogAsync(force, lifetime.Token);
            modsLoaded = true;
            PopulateModCategories();
            modQuery = "";
            modCategory = "";
            modPageIndex = 0;
            modSearchBox.Text = "";
            if (modCategoryKeys.Count > 0) modCategoryBox.SelectedIndex = 0;
            modLoading.Running = false;
            modLoadingCard.IsVisible = false;
            modSearchCard.IsVisible = true;
            ApplyModFilter();
        }
        catch (OperationCanceledException)
        {
            modLoading.Running = false;
            modLoadingCard.IsVisible = false;
        }
        catch (Exception ex)
        {
            modsLoaded = false;
            modLoading.Running = false;
            modLoading.IsError = true;
            modLoadingCard.IsVisible = true;
            modStatus.IsVisible = true;
            modStatus.Foreground = UiKit.Danger;
            modStatus.Text = context.T("读取 Horizon Mod 目录失败：",
                "Could not load the Horizon Mod catalog: ", "讀取 Horizon Mod 目錄失敗：") + ex.Message;
        }
        finally
        {
            modsLoading = false;
        }
    }

    private void PopulateModCategories()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (HorizonModProject project in modProjects)
        {
            foreach (string category in project.Categories)
                counts[category] = counts.GetValueOrDefault(category) + 1;
        }
        modCategoryKeys.Clear();
        modCategoryKeys.Add("");
        var labels = new List<string> { context.T("全部", "All", "全部") };
        foreach (var pair in counts.OrderByDescending(entry => entry.Value)
                     .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
        {
            modCategoryKeys.Add(pair.Key);
            labels.Add(UiKit.Category(context, pair.Key));
        }
        modCategoryBox.ItemsSource = labels;
        modCategoryBox.IsEnabled = true;
        modCategoryBox.SelectedIndex = 0;
    }

    private void ApplyModQuery()
    {
        if (!modsLoaded || modsLoading) return;
        modQuery = modSearchBox.Text?.Trim() ?? "";
        int index = modCategoryBox.SelectedIndex;
        modCategory = index > 0 && index < modCategoryKeys.Count ? modCategoryKeys[index] : "";
        modPageIndex = 0;
        ApplyModFilter();
        modListScroll.Offset = default;
    }

    private void ResetModQuery()
    {
        modSearchBox.Text = "";
        modQuery = "";
        modCategory = "";
        if (modCategoryKeys.Count > 0) modCategoryBox.SelectedIndex = 0;
        ApplyModQuery();
    }

    private bool MatchesMod(HorizonModProject project)
    {
        if (modCategory.Length != 0 && !project.Categories.Any(value =>
            string.Equals(value, modCategory, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (string.IsNullOrWhiteSpace(modQuery)) return true;
        string haystack = string.Join(" ", new object[]
        {
            project.Id, project.Kind, project.Name, project.Summary, project.Description,
            string.Join(" ", project.Authors), string.Join(" ", project.Tags),
            string.Join(" ", project.Categories),
            string.Join(" ", project.Categories.Select(category => UiKit.Category(context, category)))
        }).ToLowerInvariant();
        return modQuery.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .All(part => haystack.Contains(part.ToLowerInvariant(), StringComparison.Ordinal));
    }

    private void ApplyModFilter()
    {
        filteredProjects = modProjects.Where(MatchesMod)
            .OrderByDescending(project => project.Downloads)
            .ThenBy(project => project.Name, StringComparer.OrdinalIgnoreCase).ToList();
        int pages = Math.Max(1, (int)Math.Ceiling(filteredProjects.Count / (double)ModPageSize));
        if (modPageIndex >= pages) modPageIndex = pages - 1;
        if (modPageIndex < 0) modPageIndex = 0;
        modRowsPanel.IsVisible = true;
        modProjectsCard.IsVisible = true;
        modRowsPanel.Children.Clear();
        if (filteredProjects.Count == 0)
        {
            modRowsPanel.Children.Add(UiKit.Muted(context.T("没有找到匹配的 Horizon Mod。",
                "No matching Horizon Mods were found.", "找不到符合的 Horizon Mod。")));
        }
        else
        {
            foreach (HorizonModProject project in filteredProjects.Skip(modPageIndex * ModPageSize).Take(ModPageSize))
                modRowsPanel.Children.Add(CreateModRow(project));
        }
        paginationBar.IsVisible = modsLoaded && pages > 1;
        modPageLabel.Text = (modPageIndex + 1).ToString(CultureInfo.InvariantCulture);
        modFirstButton.IsEnabled = modPageIndex > 0;
        modPrevButton.IsEnabled = modPageIndex > 0;
        modNextButton.IsEnabled = modPageIndex + 1 < pages;
        modFirstButton.Opacity = modPageIndex > 0 ? 1 : 0.35;
        modPrevButton.Opacity = modPageIndex > 0 ? 1 : 0.35;
        modNextButton.Opacity = modPageIndex + 1 < pages ? 1 : 0.35;
        if (modsLoaded) modStatus.IsVisible = false;
    }

    private void SetModPage(int value)
    {
        int pages = Math.Max(1, (int)Math.Ceiling(filteredProjects.Count / (double)ModPageSize));
        if (value < 0 || value >= pages) return;
        modPageIndex = value;
        ApplyModFilter();
        modListScroll.Offset = new Vector(0, 0);
    }

    private Control CreateModRow(HorizonModProject project)
    {
        // Compact WPF MyResourceItem: 7 | 50 logo | 8 | text, 64 px minimum height,
        // title plus author subtitle, tags plus summary, then one meta line.
        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("7,50,8,*"),
            MinHeight = 64
        };
        Image icon = D.Icon("Icons/NoIcon", 50);
        icon.Clip = new RectangleGeometry { Rect = new Rect(0, 0, 50, 50), RadiusX = 6, RadiusY = 6 };
        Grid.SetColumn(icon, 1);
        layout.Children.Add(icon);
        string? cachedIcon = store.CachedModIconPath(project.Id);
        if (cachedIcon is not null)
        {
            Bitmap? bitmap = UiKit.TryBitmap(cachedIcon);
            if (bitmap is not null) icon.Source = bitmap;
        }
        else if (!string.IsNullOrWhiteSpace(project.IconUrl))
        {
            _ = LoadModRowIconAsync(project, icon);
        }

        var info = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 3);
        var titleLine = new DockPanel { LastChildFill = true };
        TextBlock title = D.Caption(project.Name, 14);
        title.Foreground = D.Ink;
        title.VerticalAlignment = VerticalAlignment.Bottom;
        DockPanel.SetDock(title, Dock.Left);
        titleLine.Children.Add(title);
        string authors = string.Join(" · ", project.Authors.Where(author => !string.IsNullOrWhiteSpace(author)).Take(2));
        if (authors.Length > 0)
        {
            TextBlock subtitle = D.Caption("  |  " + authors, 12, true);
            subtitle.VerticalAlignment = VerticalAlignment.Bottom;
            subtitle.Margin = new Thickness(2, 0, 0, 1);
            titleLine.Children.Add(subtitle);
        }
        info.Children.Add(titleLine);

        var tags = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (string category in project.Categories.Take(3))
        {
            tags.Children.Add(new Border
            {
                Child = new TextBlock
                {
                    Text = UiKit.Category(context, category), FontSize = 11, Foreground = Brush.Parse("#868686")
                },
                Background = new SolidColorBrush(Color.Parse("#11000000")),
                Padding = new Thickness(3, 1),
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        string summaryText = project.Summary ?? "";
        var summaryLine = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(0, 1, 0, 1)
        };
        summaryLine.Children.Add(tags);
        if (!string.IsNullOrWhiteSpace(summaryText))
        {
            var summary = new TextBlock
            {
                Text = summaryText, FontSize = 12, Foreground = D.Grey,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(tags.Children.Count > 0 ? 3 : 0, 0, 0, 0)
            };
            Grid.SetColumn(summary, 1);
            summaryLine.Children.Add(summary);
        }
        if (tags.Children.Count > 0 || !string.IsNullOrWhiteSpace(summaryText))
            info.Children.Add(summaryLine);

        string latestGame = string.IsNullOrEmpty(project.LatestVersion?.Game) ? "26.3" : project.LatestVersion!.Game;
        string kind = project.IsNative
            ? context.T("原生 Mod", "Native Mod", "原生 Mod")
            : context.T("内容 Mod", "Content Mod", "內容 Mod");
        var footerParts = new List<string>
        {
            kind + " · Minecraft " + latestGame,
            "Horizon",
            UiKit.Count(context, project.Downloads) + " " + context.T("次下载", "downloads", "次下載")
        };
        if (!string.IsNullOrWhiteSpace(project.LatestVersion?.Published))
            footerParts.Add(project.LatestVersion!.Published);
        info.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", footerParts), FontSize = 12, Foreground = D.Grey,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        layout.Children.Add(info);
        return D.Surface(layout, () => ShowModDetail(project));
    }

    private async Task LoadModRowIconAsync(HorizonModProject project, Image image)
    {
        try
        {
            string? path = await store.FetchModIconAsync(project.Id, project.IconUrl, lifetime.Token);
            if (path is null) return;
            Bitmap? bitmap = UiKit.TryBitmap(path);
            if (bitmap is not null) image.Source = bitmap;
        }
        catch
        {
        }
    }

    private void ShowModDetail(HorizonModProject project)
    {
        modDetailProject = project;
        modTarget = null;
        modListScroll.IsVisible = false;
        modDetailScroll.IsVisible = true;
        modDetailPanel.Children.Clear();
        Button back = UiKit.Button("← " + context.T("返回 Horizion Mod 列表", "Back to Horizion Mods",
            "返回 Horizion Mod 清單"));
        back.Click += (_, _) =>
        {
            modDetailProject = null;
            modDetailScroll.IsVisible = false;
            modListScroll.IsVisible = true;
            modListScroll.Offset = new Vector(0, 0);
        };
        modDetailPanel.Children.Add(back);
        var headerBody = new StackPanel { Spacing = 6 };
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        headerGrid.Children.Add(CreateModIconHost(project));
        var titleStack = new StackPanel { Spacing = 3, Margin = new Thickness(12, 0, 0, 0) };
        titleStack.Children.Add(new TextBlock
        {
            Text = project.Name, FontSize = 18, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        string authorText = string.Join(" · ", project.Authors);
        if (!string.IsNullOrWhiteSpace(authorText)) titleStack.Children.Add(UiKit.Muted(authorText));
        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(project.License))
            meta.Add(context.T("许可证", "License", "授權") + " " + project.License);
        meta.Add(UiKit.Count(context, project.Downloads) + " " + context.T("次下载", "downloads", "次下載"));
        if (project.LatestVersion is not null && !string.IsNullOrWhiteSpace(project.LatestVersion.Published))
            meta.Add(context.T("更新于", "Updated", "更新於") + " " + project.LatestVersion.Published);
        titleStack.Children.Add(UiKit.Muted(string.Join(" · ", meta)));
        var tags = UiKit.Wrap(new Thickness(0, 2, 0, 0));
        foreach (string category in project.Categories)
            tags.Children.Add(UiKit.Tag(UiKit.Category(context, category)));
        if (tags.Children.Count > 0) titleStack.Children.Add(tags);
        Grid.SetColumn(titleStack, 1);
        headerGrid.Children.Add(titleStack);
        headerBody.Children.Add(headerGrid);
        if (!string.IsNullOrWhiteSpace(project.Description))
            headerBody.Children.Add(UiKit.Body(project.Description));
        if (project.IsNative)
        {
            headerBody.Children.Add(new Border
            {
                Child = UiKit.Muted(context.T(
                    "这是原生 Mod。它需要 Horizon Launcher 的 Rust 构建工具链；JimmCL 当前可以浏览和查看版本，但不能直接安装原生 Mod。请使用 Horizon Launcher 安装，或选择同功能的内容 Mod。",
                    "This is a native Mod. It requires Horizon Launcher's Rust build toolchain; JimmCL can currently browse it and view versions, but cannot install native Mods directly. Install it with Horizon Launcher, or choose a content Mod with the same functionality.",
                    "這是原生 Mod。它需要 Horizon Launcher 的 Rust 建置工具鏈；JimmCL 目前可以瀏覽與檢視版本，但不能直接安裝原生 Mod。請使用 Horizon Launcher 安裝，或選擇同功能內容的 Mod。")),
                Padding = new Thickness(10, 8),
                CornerRadius = new CornerRadius(6),
                BorderBrush = UiKit.Warning,
                BorderThickness = new Thickness(1)
            });
        }
        var actions = UiKit.Wrap();
        Button source = UiKit.Button(context.T("打开源页面", "Open source page", "開啟來源頁面"));
        source.IsEnabled = UiKit.IsSafeHttpLink(project.Source);
        source.Click += (_, _) => UiKit.OpenUrl(project.Source);
        actions.Children.Add(source);
        Button page = UiKit.Button(context.T("打开项目页面", "Open project page", "開啟專案頁面"));
        page.IsEnabled = UiKit.IsSafeHttpLink(project.PageUrl);
        page.Click += (_, _) => UiKit.OpenUrl(project.PageUrl);
        actions.Children.Add(page);
        headerBody.Children.Add(actions);
        modDetailPanel.Children.Add(UiKit.Card(headerBody));

        currentModBuilds = store.GetInstalledBuilds();
        string selectedTag = prefs.HorizonSelectedTag;
        HorizonBuild? preferred = currentModBuilds.FirstOrDefault(build =>
            string.Equals(build.Tag, selectedTag, StringComparison.OrdinalIgnoreCase));
        if (preferred is not null) modTarget = preferred;
        else if (currentModBuilds.Count == 1) modTarget = currentModBuilds[0];
        var targetBody = new StackPanel { Spacing = 6 };
        modTargetLabel = UiKit.Body("", true, 12);
        targetBody.Children.Add(modTargetLabel);
        if (currentModBuilds.Count > 1)
        {
            modTargetTags.Clear();
            modTargetTags.AddRange(currentModBuilds.Select(build => build.Tag));
            var targetBox = new ComboBox
            {
                ItemsSource = currentModBuilds
                    .Select(build => build.Name + " · Minecraft " + build.MinecraftVersion).ToList(),
                Margin = new Thickness(0, 4, 0, 0)
            };
            updatingModDetail = true;
            targetBox.SelectedIndex = modTarget is null ? -1 : modTargetTags.FindIndex(tag =>
                string.Equals(tag, modTarget.Tag, StringComparison.OrdinalIgnoreCase));
            updatingModDetail = false;
            targetBox.SelectionChanged += (_, _) =>
            {
                if (updatingModDetail) return;
                int index = targetBox.SelectedIndex;
                modTarget = index >= 0 && index < modTargetTags.Count
                    ? currentModBuilds.FirstOrDefault(build =>
                        string.Equals(build.Tag, modTargetTags[index], StringComparison.OrdinalIgnoreCase))
                    : null;
                UpdateModTargetLabel();
                BuildModVersionRows(project);
            };
            targetBody.Children.Add(targetBox);
        }
        modDetailPanel.Children.Add(UiKit.Card(targetBody, context.T("安装目标", "Install target", "安裝目標")));
        UpdateModTargetLabel();
        modVersionsPanel = new StackPanel { Spacing = 0 };
        modDetailPanel.Children.Add(UiKit.Card(modVersionsPanel, context.T("可用版本",
            "Available versions", "可用版本")));
        BuildModVersionRows(project);
        modDetailScroll.Offset = new Vector(0, 0);
    }

    private void UpdateModTargetLabel()
    {
        if (currentModBuilds.Count == 0)
            modTargetLabel.Text = context.T(
                "尚未安装 Horizon 版本；安装 Mod 前请先安装一个 Horizon 版本。",
                "No Horizon version is installed. Install one before installing Mods.",
                "尚未安裝 Horizon 版本；安裝 Mod 前請先安裝一個 Horizon 版本。");
        else if (modTarget is not null)
            modTargetLabel.Text = context.T("将安装到：", "Install to: ", "將安裝到：") + modTarget.Name;
        else
            modTargetLabel.Text = context.T("尚未选择安装目标；请从上方选择实例。",
                "No install target selected. Choose an instance above.",
                "尚未選擇安裝目標；請從上方選擇實例。");
    }

    private void BuildModVersionRows(HorizonModProject project)
    {
        modVersionsPanel.Children.Clear();
        var versions = project.Versions.OrderByDescending(version => version.Published, StringComparer.Ordinal)
            .ThenByDescending(version => version.Version, StringComparer.Ordinal).ToList();
        if (versions.Count == 0)
        {
            modVersionsPanel.Children.Add(UiKit.Muted(context.T("没有适用于 Minecraft 26.3 的版本。",
                "There are no versions for Minecraft 26.3.", "沒有適用於 Minecraft 26.3 的版本。")));
            return;
        }
        foreach (HorizonModVersion version in versions)
        {
            var left = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 14, 0) };
            left.Children.Add(new TextBlock
            {
                Text = version.Version + "  ·  " + version.Published,
                FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap
            });
            string kind = version.IsNative
                ? context.T("原生 Mod", "Native Mod", "原生 Mod")
                : context.T("内容 Mod", "Content Mod", "內容 Mod");
            string info = kind + " · API " + version.Api;
            if (!string.IsNullOrWhiteSpace(version.Side)) info += " · " + version.Side;
            left.Children.Add(UiKit.Muted(info));
            if (!string.IsNullOrWhiteSpace(version.Changelog))
            {
                string changelog = version.Changelog.Replace("\r\n", " ").Replace("\n", " ").Trim();
                if (changelog.Length > 420) changelog = changelog.Substring(0, 420) + "…";
                left.Children.Add(new TextBlock
                {
                    Text = changelog, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12,
                    Margin = new Thickness(0, 4, 0, 0)
                });
            }
            bool installed = modTarget is not null &&
                store.IsModInstalled(project.Id, version.Version, version.File.Sha256, modTarget.GameDir);
            string buttonText = version.IsNative
                ? context.T("需要构建", "Requires build", "需要建置")
                : installed ? context.T("已安装", "Installed", "已安裝") : context.T("安装", "Install", "安裝");
            Button install = UiKit.Button(buttonText, primary: !version.IsNative && !installed);
            install.VerticalAlignment = VerticalAlignment.Center;
            if (version.IsNative || installed)
            {
                install.IsEnabled = false;
            }
            else
            {
                HorizonModVersion captured = version;
                install.Click += AsyncClick(() => InstallModVersionAsync(project, captured));
            }
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(left);
            Grid.SetColumn(install, 1);
            row.Children.Add(install);
            modVersionsPanel.Children.Add(UiKit.RowCard(row));
        }
    }

    private Control CreateModIconHost(HorizonModProject project)
    {
        var host = new Grid { Width = 64, Height = 64 };
        var placeholder = new Border
        {
            Background = UiKit.TagFill,
            CornerRadius = new CornerRadius(8),
            Child = new TextBlock
            {
                Text = string.IsNullOrEmpty(project.Name) ? "?" : project.Name.Substring(0, 1),
                FontSize = 26,
                FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var image = new Image { Width = 64, Height = 64, Stretch = Stretch.Uniform, IsVisible = false };
        host.Children.Add(placeholder);
        host.Children.Add(image);
        string? cached = store.CachedModIconPath(project.Id);
        if (cached is not null)
        {
            ApplyModIcon(image, placeholder, cached);
        }
        else if (!string.IsNullOrWhiteSpace(project.IconUrl))
        {
            _ = LoadModIconAsync(project, image, placeholder);
        }
        return host;
    }

    private async Task LoadModIconAsync(HorizonModProject project, Image image, Border placeholder)
    {
        try
        {
            string? path = await store.FetchModIconAsync(project.Id, project.IconUrl, lifetime.Token);
            if (path is null || modDetailProject is null ||
                !string.Equals(modDetailProject.Id, project.Id, StringComparison.OrdinalIgnoreCase))
                return;
            ApplyModIcon(image, placeholder, path);
        }
        catch
        {
        }
    }

    private static void ApplyModIcon(Image image, Border placeholder, string path)
    {
        Bitmap? bitmap = UiKit.TryBitmap(path);
        if (bitmap is null) return;
        image.Source = bitmap;
        image.IsVisible = true;
        placeholder.IsVisible = false;
    }

    private async Task InstallModVersionAsync(HorizonModProject project, HorizonModVersion version)
    {
        if (operationCts is not null)
        {
            Notify(context.T("已有操作正在进行，请稍候。", "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"), true);
            return;
        }
        if (version.IsNative)
        {
            Notify(context.T("原生 Mod 需要 Horizon Launcher 的 Rust 构建工具链，JimmCL 当前不能直接安装。",
                "Native Mods require Horizon Launcher's Rust build toolchain and cannot be installed directly by JimmCL.",
                "原生 Mod 需要 Horizon Launcher 的 Rust 建置工具鏈，JimmCL 目前不能直接安裝。"), true);
            return;
        }
        HorizonBuild? target = modTarget is null ? null : store.GetInstalledBuild(modTarget.Tag);
        if (target is null)
        {
            Notify(context.T("请先安装一个 Horizon 版本，再安装 Mod。",
                "Install a Horizon version before installing Mods.",
                "請先安裝一個 Horizon 版本，再安裝 Mod。"), true);
            return;
        }
        if (store.IsModInstalled(project.Id, version.Version, version.File.Sha256, target.GameDir))
        {
            BuildModVersionRows(project);
            return;
        }
        CancellationTokenSource cts = BeginOperation(context.T("正在安装 Horizon Mod……",
            "Installing Horizon Mod...", "正在安裝 Horizon Mod……"));
        try
        {
            IProgress<(long Done, long Total)> progress = DownloadProgress(cts, project.Name + " " + version.Version);
            progress.Report((0, version.File.Size));
            await store.InstallModAsync(project, version, target.GameDir, progress, cts.Token);
            operation.SetIndeterminate(true);
            operation.SetMessage(context.T("正在完成安装……", "Finishing installation...", "正在完成安裝……"));
            selectedInstalledMods.Clear();
            updatingInstalledModBuild = true;
            installedModBuildTag = target.Tag;
            int targetIndex = installedModBuildTags.FindIndex(tag =>
                string.Equals(tag, target.Tag, StringComparison.OrdinalIgnoreCase));
            if (targetIndex >= 0) installedModBuildBox.SelectedIndex = targetIndex;
            updatingInstalledModBuild = false;
            RefreshInstalledMods();
            if (modDetailProject is not null &&
                string.Equals(modDetailProject.Id, project.Id, StringComparison.OrdinalIgnoreCase))
            {
                modTarget = target;
                UpdateModTargetLabel();
                BuildModVersionRows(project);
            }
            Notify(string.Format(CultureInfo.InvariantCulture, context.T("{0} {1} 已安装到 {2}",
                "{0} {1} installed to {2}", "{0} {1} 已安裝到 {2}"), project.Name, version.Version, target.Name));
        }
        catch (OperationCanceledException)
        {
            Notify(context.T("已取消安装 Horizon Mod。", "Horizon Mod installation canceled.",
                "已取消安裝 Horizon Mod。"));
        }
        catch (Exception ex)
        {
            Notify(context.T("安装 Horizon Mod 失败：", "Could not install Horizon Mod: ",
                "安裝 Horizon Mod 失敗：") + ex.Message, true);
        }
        finally
        {
            EndOperation(cts);
        }
    }

    // ---- Installed Mods manager -----------------------------------------

    private Control BuildInstalledModsView()
    {
        var panel = new StackPanel { Margin = new Thickness(25, 25, 25, 10), Spacing = 0 };
        var selectorBody = new StackPanel { Spacing = 6 };
        installedModBuildBox = new ComboBox { MinWidth = 260 };
        installedModBuildBox.SelectionChanged += (_, _) =>
        {
            if (updatingInstalledModBuild) return;
            int index = installedModBuildBox.SelectedIndex;
            if (index < 0 || index >= installedModBuildTags.Count) return;
            installedModBuildTag = installedModBuildTags[index];
            RefreshInstalledMods();
        };
        installedModBuildBox.IsVisible = string.IsNullOrEmpty(prefs.HorizonSelectedTag);
        selectorBody.Children.Add(installedModBuildBox);
        var actions = UiKit.Wrap();
        Button browse = UiKit.Button(context.T("浏览 Horizion Mod", "Browse Horizion Mods", "瀏覽 Horizion Mod"),
            primary: true);
        browse.Click += (_, _) => context.Navigate("horizon-mod");
        actions.Children.Add(browse);
        installedModsOpenButton = UiKit.Button(context.T("打开 Mod 文件夹", "Open Mods folder", "開啟 Mod 資料夾"));
        installedModsOpenButton.Click += (_, _) => OpenInstalledModsFolder();
        actions.Children.Add(installedModsOpenButton);
        Button refresh = UiKit.Button(context.T("刷新", "Refresh", "重新整理"));
        refresh.Click += (_, _) => RefreshInstalledMods();
        actions.Children.Add(refresh);
        selectorBody.Children.Add(actions);
        panel.Children.Add(UiKit.Card(selectorBody, context.T("Mod 管理","Mod management","Mod 管理")));
        installedModsStatus = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(2, 0, 2, 8)
        };
        panel.Children.Add(installedModsStatus);
        installedModsPanel = new StackPanel { Spacing = 0 };
        panel.Children.Add(installedModsPanel);
        var barBody = new StackPanel { Spacing = 6 };
        modSelectLabel = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        barBody.Children.Add(modSelectLabel);
        var barActions = UiKit.Wrap();
        Button selectAll = UiKit.Button(context.T("全选", "Select all", "全選"));
        selectAll.Click += (_, _) => SelectAllInstalledMods();
        barActions.Children.Add(selectAll);
        modEnableButton = UiKit.Button(context.T("启用", "Enable", "啟用"));
        modEnableButton.Click += AsyncClick(() => SetSelectedModsEnabledAsync(true));
        barActions.Children.Add(modEnableButton);
        modDisableButton = UiKit.Button(context.T("禁用", "Disable", "停用"));
        modDisableButton.Click += AsyncClick(() => SetSelectedModsEnabledAsync(false));
        barActions.Children.Add(modDisableButton);
        modDeleteButton = UiKit.Button(context.T("删除", "Delete", "刪除"), danger: true);
        modDeleteButton.Click += AsyncClick(DeleteSelectedModsAsync);
        barActions.Children.Add(modDeleteButton);
        Button cancel = UiKit.Button(context.T("取消选择", "Clear selection", "取消選取"));
        cancel.Click += (_, _) => ClearInstalledModSelection();
        barActions.Children.Add(cancel);
        barBody.Children.Add(barActions);
        modSelectionBar = new Border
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
        panel.Children.Add(modSelectionBar);
        return panel;
    }

    private void RefreshInstalledModSelectors(List<HorizonBuild>? builds = null)
    {
        builds ??= store.GetInstalledBuilds();
        if (tabIndex == 2 && !installedModBuildBox.IsVisible)
            builds = builds.Where(build => string.Equals(build.Tag,prefs.HorizonSelectedTag,StringComparison.OrdinalIgnoreCase)).ToList();
        string wanted = installedModBuildTag;
        if (string.IsNullOrWhiteSpace(wanted) ||
            !builds.Any(build => string.Equals(build.Tag, wanted, StringComparison.OrdinalIgnoreCase)))
            wanted = prefs.HorizonSelectedTag;
        if (string.IsNullOrWhiteSpace(wanted) ||
            !builds.Any(build => string.Equals(build.Tag, wanted, StringComparison.OrdinalIgnoreCase)))
            wanted = builds.Count > 0 ? builds[0].Tag : "";
        updatingInstalledModBuild = true;
        installedModBuildTags.Clear();
        installedModBuildTags.AddRange(builds.Select(build => build.Tag));
        installedModBuildBox.ItemsSource = builds
            .Select(build => build.Name + " · Minecraft " + build.MinecraftVersion).ToList();
        int index = installedModBuildTags.FindIndex(tag =>
            string.Equals(tag, wanted, StringComparison.OrdinalIgnoreCase));
        installedModBuildBox.SelectedIndex = index;
        installedModBuildTag = index >= 0 ? installedModBuildTags[index] : "";
        updatingInstalledModBuild = false;
        if (tabIndex == 2) RefreshInstalledMods();
    }

    private void RefreshInstalledMods()
    {
        installedModsPanel.Children.Clear();
        installedModChecks.Clear();
        installedModEnabled.Clear();
        if (string.IsNullOrWhiteSpace(installedModBuildTag) && installedModBuildTags.Count > 0)
            installedModBuildTag = installedModBuildTags[0];
        HorizonBuild? build = string.IsNullOrWhiteSpace(installedModBuildTag)
            ? null
            : store.GetInstalledBuild(installedModBuildTag);
        installedModsBuild = build;
        if (installedModsOpenButton is not null) installedModsOpenButton.IsEnabled = build is not null;
        if (build is null)
        {
            installedModsStatus.IsVisible = true;
            installedModsStatus.Text = context.T("尚未安装 Horizon 版本。", "No Horizon version is installed.",
                "尚未安裝 Horizon 版本。");
            modSelectionBar.IsVisible = false;
            return;
        }
        List<HorizonInstalledMod> mods;
        try
        {
            mods = store.GetInstalledMods(build.GameDir).Values
                .OrderBy(mod => mod.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex)
        {
            installedModsStatus.IsVisible = true;
            installedModsStatus.Text = context.T("读取已安装 Mod 失败：", "Could not read installed Mods: ",
                "讀取已安裝 Mod 失敗：") + ex.Message;
            modSelectionBar.IsVisible = false;
            return;
        }
        foreach (string id in selectedInstalledMods
                     .Where(id => !mods.Any(mod => string.Equals(mod.Id, id, StringComparison.OrdinalIgnoreCase))).ToList())
            selectedInstalledMods.Remove(id);
        installedModsStatus.IsVisible = true;
        installedModsStatus.Text = string.Format(CultureInfo.InvariantCulture, context.T(
            "{0} 个已安装 Mod · 更改会写入该实例独立的游戏目录，并在下次启动 Horizon 时生效。",
            "{0} installed Mods · Changes are written to this instance's isolated game folder and apply the next time Horizon starts.",
            "{0} 個已安裝 Mod · 變更會寫入該實例獨立的遊戲目錄，並在下次啟動 Horizon 時生效。"), mods.Count);
        if (mods.Count == 0)
        {
            installedModsPanel.Children.Add(UiKit.Card(UiKit.Muted(context.T(
                "还没有安装 Horizon Mod。可以前往 Horizion Mod 页面浏览并安装。",
                "No Horizon Mods are installed yet. Browse and install some on the Horizion Mod page.",
                "還沒有安裝 Horizon Mod。可以前往 Horizion Mod 頁面瀏覽並安裝。")),
                context.T("Mod 列表", "Mod list", "Mod 清單")));
            modSelectionBar.IsVisible = false;
            return;
        }
        foreach (HorizonInstalledMod mod in mods)
        {
            bool enabled = store.IsModEnabled(mod.Id, build.GameDir);
            installedModEnabled[mod.Id] = enabled;
            string modId = mod.Id;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            var check = new CheckBox
            {
                IsChecked = selectedInstalledMods.Contains(mod.Id),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) selectedInstalledMods.Add(modId);
                else selectedInstalledMods.Remove(modId);
                UpdateModSelectionUi();
            };
            installedModChecks[mod.Id] = check;
            row.Children.Add(check);
            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(UiKit.Body(mod.Name, true));
            string detail = string.Format(CultureInfo.InvariantCulture, context.T("版本 {0} · {1}",
                "Version {0} · {1}", "版本 {0} · {1}"), mod.Version,
                enabled ? context.T("已启用", "Enabled", "已啟用") : context.T("已禁用", "Disabled", "已停用"));
            info.Children.Add(UiKit.Muted(detail));
            Grid.SetColumn(info, 1);
            row.Children.Add(info);
            Button open = UiKit.Button(context.T("打开文件位置", "Open file location", "開啟檔案位置"));
            string normalized = mod.File.Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);
            string filePath = Path.Combine(build.GameDir, normalized);
            open.Click += (_, _) => UiKit.OpenExplorer(File.Exists(filePath)
                ? filePath
                : Path.Combine(build.GameDir, "horizon-mods"));
            open.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(open, 2);
            row.Children.Add(open);
            installedModsPanel.Children.Add(UiKit.RowCard(row));
        }
        UpdateModSelectionUi();
    }

    private void UpdateModSelectionUi()
    {
        List<string> active = selectedInstalledMods.Where(id => installedModEnabled.ContainsKey(id)).ToList();
        if (active.Count == 0)
        {
            modSelectionBar.IsVisible = false;
            return;
        }
        modSelectLabel.Text = string.Format(CultureInfo.InvariantCulture, context.T("已选择 {0} 个 Mod",
            "{0} Mods selected", "已選取 {0} 個 Mod"), active.Count);
        modEnableButton.IsEnabled = active.Any(id => !installedModEnabled[id]);
        modDisableButton.IsEnabled = active.Any(id => installedModEnabled[id]);
        modDeleteButton.IsEnabled = true;
        modSelectionBar.IsVisible = true;
    }

    private void SelectAllInstalledMods()
    {
        foreach (var pair in installedModChecks)
        {
            pair.Value.IsChecked = true;
            selectedInstalledMods.Add(pair.Key);
        }
        UpdateModSelectionUi();
    }

    private void ClearInstalledModSelection()
    {
        foreach (CheckBox check in installedModChecks.Values) check.IsChecked = false;
        selectedInstalledMods.Clear();
        UpdateModSelectionUi();
    }

    private async Task SetSelectedModsEnabledAsync(bool enabled)
    {
        if (operationCts is not null)
        {
            Notify(context.T("已有操作正在进行，请稍候。", "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"), true);
            return;
        }
        HorizonBuild? build = installedModsBuild;
        if (build is null) return;
        List<string> ids = selectedInstalledMods.Where(id => installedModEnabled.ContainsKey(id)).ToList();
        if (ids.Count == 0) return;
        string? error = null;
        foreach (string id in ids)
        {
            try { store.SetModEnabled(id, enabled, build.GameDir); }
            catch (Exception ex) { error = ex.Message; }
        }
        selectedInstalledMods.Clear();
        RefreshInstalledMods();
        if (error is null)
        {
            Notify(enabled
                ? context.T("已启用选中的 Horizon Mod。", "Selected Horizon Mods enabled.", "已啟用選取的 Horizon Mod。")
                : context.T("已禁用选中的 Horizon Mod。", "Selected Horizon Mods disabled.", "已停用選取的 Horizon Mod。"));
        }
        else
        {
            Notify(context.T("更新 Horizon Mod 状态失败：", "Could not update Horizon Mod state: ",
                "更新 Horizon Mod 狀態失敗：") + error, true);
        }
        await Task.CompletedTask;
    }

    private async Task DeleteSelectedModsAsync()
    {
        HorizonBuild? build = installedModsBuild;
        if (build is null) return;
        List<string> ids = selectedInstalledMods.Where(id => installedModEnabled.ContainsKey(id)).ToList();
        if (ids.Count == 0) return;
        string message = string.Format(CultureInfo.InvariantCulture, context.T(
            "确定要删除选中的 {0} 个 Horizon Mod 吗？\nMod 文件会被移除；存档和其他 Mod 不受影响。",
            "Delete the selected {0} Horizon Mods?\nMod files are removed; saves and other Mods are unaffected.",
            "確定要刪除選取的 {0} 個 Horizon Mod 嗎？\nMod 檔案會被移除；存檔和其他 Mod 不受影響。"), ids.Count);
        if (!await context.ConfirmAsync(message)) return;
        int removed = 0;
        string? lastError = null;
        foreach (string id in ids)
        {
            try { if (store.RemoveMod(id, build.GameDir)) removed++; }
            catch (Exception ex) { lastError = ex.Message; }
        }
        selectedInstalledMods.Clear();
        RefreshInstalledMods();
        if (removed > 0)
            Notify(context.T("Horizon Mod 已删除。", "Horizon Mods deleted.", "Horizon Mod 已刪除。"));
        if (lastError is not null)
            Notify(context.T("删除 Horizon Mod 失败：", "Could not delete Horizon Mod: ",
                "刪除 Horizon Mod 失敗：") + lastError, true);
    }

    private void OpenInstalledModsFolder()
    {
        HorizonBuild? build = installedModsBuild;
        if (build is null) return;
        string folder = Path.Combine(build.GameDir, "horizon-mods");
        Directory.CreateDirectory(folder);
        UiKit.OpenExplorer(folder);
    }
}
