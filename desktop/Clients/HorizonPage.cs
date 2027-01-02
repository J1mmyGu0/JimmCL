using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Navigation;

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

    private Grid root = null!;
    private ScrollViewer versionsScroll = null!;
    private TextBlock statusText = new();
    private int tabIndex;
    private CancellationTokenSource? operationCts;

    private StackPanel releasesPanel = null!;
    private Grid versionsHost = null!;
    private InstallTransition stages = null!;
    private Grid? installPane;
    private MyLoading releaseLoading = null!;
    private MyCard releaseLoadingCard = null!;
    private IReadOnlyList<HorizonRelease> releases = [];
    private bool releasesLoading;
    private bool installing;

    private ScrollViewer modListScroll = null!;
    private TextBox modSearchBox = null!;
    private ComboBox modCategoryBox = null!;
    private ComboBox modVersionBox = null!;
    private string modGame = "";
    private string[] modGameKeys = [];
    private readonly List<string> modCategoryKeys = new();
    private StackPanel modRowsPanel = null!;
    private Border modNotice = null!;
    private MyCard modProjectsCard = null!;
    private MyLoading modLoading = null!;
    private MyCard modLoadingCard = null!;
    private MyCard paginationBar = null!;
    private TextBlock modPageLabel = null!;
    private Button modFirstButton = null!;
    private Button modPrevButton = null!;
    private Button modNextButton = null!;
    private IReadOnlyList<HorizonModProject> modProjects = [];
    private List<HorizonModProject> filteredProjects = new();
    private int modPageIndex;
    private string modQuery = "";
    private string modCategory = "";
    private bool modsLoaded;
    private bool modsLoading;
    private HorizonModProject? modDetailProject;
    private HorizonBuild? modTarget;
    private List<HorizonBuild> currentModBuilds = new();
    private StackPanel modVersionsPanel = null!;
    private TextBlock modTargetLabel = null!;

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
    }

    public Control Build(int initialTab = 0, IReadOnlyList<HorizonRelease>? initialCatalog = null,
        IReadOnlyList<HorizonModProject>? initialMods = null)
    {
        root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        root.Children.Add(operation.Root);
        // Each tab is a separate shell route. Avoid mounting two hidden
        // control trees and scanning Mod directories for the version list.
        tabIndex = initialTab;
        Control content;
        if (initialTab == 0)
        {
            versionsHost = BuildVersionsPanel();
            stages = new InstallTransition(versionsHost);
            content = versionsHost;
        }
        else if (initialTab == 1) content = BuildModsView();
        else content = UiKit.Scroll(BuildInstalledModsView());
        Grid.SetRow(content, 1);
        root.Children.Add(content);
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
            if (tabIndex == 2) RefreshInstalled();
            if (tabIndex == 0)
            {
                stages.Reset();
                // Re-entering during either half of a transition must also
                // discard the outgoing pane, which has no installPane reference.
                foreach (var child in versionsHost.Children.Where(c => c != versionsScroll && c != releaseLoadingCard).ToArray())
                    versionsHost.Children.Remove(child);
                installPane = null;
                versionsScroll.Opacity = 1;
                versionsScroll.RenderTransform = null;
                versionsScroll.IsHitTestVisible = true;
                if (initialCatalog is null) _ = RunSafeAsync(() => LoadReleasesAsync(false));
                else DisplayReleases(initialCatalog);
            }
            if (tabIndex == 1 && !modsLoaded)
            {
                if (initialMods == null) _ = RunSafeAsync(() => LoadModCatalogAsync(false));
                else DisplayModCatalog(initialMods, initialCatalog);
            }
        };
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

    private void Notify(string message, bool error = false, HintKind kind = HintKind.Green)
    {
        statusText.IsVisible = !string.IsNullOrWhiteSpace(message);
        statusText.Text = message;
        statusText.Foreground = error ? UiKit.Danger : UiKit.Success;
        context.Status(message, error ? HintKind.Red : kind);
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

    private async Task WithDownloadProgressAsync(string caption, CancellationToken ct,
        Func<IProgress<(long Done, long Total)>, Task> download)
    {
        var watch = Stopwatch.StartNew();
        long last = 0, previousBytes = 0;
        var transfer = context.Window.TaskProgress();
        transfer.BeginBatch(1);
        var progress = new Progress<(long Done, long Total)>(value =>
        {
            if (!watch.IsRunning || ct.IsCancellationRequested) return;
            long now = watch.ElapsedMilliseconds;
            transfer.RecordDownload((int)Math.Clamp(value.Done - previousBytes, 0, int.MaxValue));
            previousBytes = value.Done;
            transfer.FileProgress(value.Done, value.Total);
            if (now - last < 250) return;
            last = now;
            string size = value.Total > 0
                ? (100d * value.Done / value.Total).ToString("0.0", CultureInfo.InvariantCulture) + "%"
                : UiKit.Size(value.Done);
            transfer.Report(caption + " · " + size);
        });
        try { await download(progress); transfer.CompleteFile(); }
        finally { watch.Stop(); }
    }

    // PageDownloadInstall uses one centered load/error card outside the scroll
    // viewer. The list and selection page then share the same transition host.
    private Grid BuildVersionsPanel()
    {
        releasesPanel = new StackPanel { Spacing = 15, Margin = new Thickness(25, 25, 25, 30) };
        versionsScroll = UiKit.Scroll(releasesPanel);
        versionsScroll.IsVisible = false;
        releaseLoading = new MyLoading
        {
            Text = context.T("正在加载", "Loading", "正在載入"),
            ShowProgress = true, Running = false,
            Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!
        };
        releaseLoadingCard = new MyCard
        {
            Child = releaseLoading, Padding = new Thickness(20, 20, 20, 17),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(40, 0), IsVisible = false
        };
        releaseLoadingCard.PointerReleased += (_, e) =>
        {
            if (releaseLoading.IsError && e.InitialPressMouseButton == MouseButton.Left)
                _ = RunSafeAsync(() => LoadReleasesAsync(true));
        };
        return new Grid { Children = { versionsScroll, releaseLoadingCard } };
    }

    private void ExitSelection()
    {
        if (installPane is not { } detail) return;
        installPane = null;
        versionsScroll.Offset = default;
        stages.Switch(detail, versionsScroll, back: true);
    }

    // PageDownloadInstall.xaml's CardSelectName / CardHorizonGame / CardMinecraft.
    // The Horizon row returns to the catalog. Only Minecraft expands in place.
    private void SelectRelease(HorizonRelease release)
    {
        if (!release.CanInstall || installing || installPane != null) return;
        var stack = new StackPanel { Margin = new Thickness(25, 25, 25, 85) };
        var detail = new Grid { Children = { UiKit.Scroll(stack) } };
        installPane = detail;
        var backIcon = new PathIcon
        {
            Data = Geometry.Parse("M1097 584 250 584 562 896C591 925 591 972 562 1001 533 1030 487 1030 458 1001L21 565C6 550 0 531 0 511C0 492 6 472 21 457L458 21C487-7 533-7 562 21 591 50 591 97 562 126L250 438 1097 438C1137 438 1170 471 1170 511 1170 551 1137 584 1097 584Z"),
            Width = 14, Height = 12, HorizontalAlignment = HorizontalAlignment.Center
        };
        var back = D.Surface(backIcon, ExitSelection);
        back.Width = back.Height = 26;
        back.CornerRadius = new CornerRadius(13);
        back.Margin = new Thickness(13, 0, 13, 0);
        back.Opacity = .6;
        AutomationProperties.SetName(back, context.T("返回", "Back", "返回"));
        var logo = context.Window.VersionIcon("Horizon", 32);
        logo.HorizontalAlignment = HorizontalAlignment.Left;
        var name = new TextBox
        {
            FontSize = 15, Height = 30, MaxLength = 70,
            Margin = new Thickness(0, 16, 16, 0), Padding = new Thickness(-1, 0),
            VerticalAlignment = VerticalAlignment.Top, Text = store.SuggestInstanceName(release)
        };
        var header = D.Line("52,41,*", back, logo, name);
        header.Height = 62;
        var nameCard = D.Card(header, default(Thickness));
        nameCard.Margin = new Thickness(0, 0, 0, 15);
        stack.Children.Add(nameCard);
        var hintText = D.HintText();
        var hint = D.Hint(hintText);
        stack.Children.Add(hint);

        var minecraftText = D.Caption(release.MinecraftVersion);
        var choices = D.Content();
        var minecraft = MyCard.Collapsible("Minecraft", choices, minecraftText,
            titleWidth: 103, swapLogoRight: true);
        minecraft.Margin = new Thickness(0, 12, 0, 0);
        BindGameHeader(minecraft, minecraftText);
        stack.Children.Add(minecraft);

        var nightly = D.Caption(release.Title);
        var title = D.Caption("Horizon");
        title.FontWeight = FontWeight.Bold;
        title.Margin = new Thickness(15, 0, 0, 0);
        var arrow = new PathIcon
        {
            Data = Geometry.Parse("M2,4 l-2,2 10,10 10,-10 -2,-2 -8,8 -8,-8 z"),
            Width = 10, Height = 6, RenderTransformOrigin = RelativePoint.Center,
            RenderTransform = new RotateTransform(270), Margin = new Thickness(0, 0, 16, 0)
        };
        var row = D.Line("100,25,*,26", title, context.Window.VersionIcon("Horizon", 18), nightly, arrow);
        row.Children[1].HorizontalAlignment = HorizontalAlignment.Left;
        var changeBuild = D.Surface(row, ExitSelection);
        changeBuild.Height = 40;
        changeBuild.Background = Brushes.Transparent;
        changeBuild.Foreground = D.Ink;
        AutomationProperties.SetName(changeBuild, "Horizon");
        var versionCard = D.Card(changeBuild, default(Thickness));
        versionCard.Margin = new Thickness(0, 12, 0, 0);
        stack.Children.Add(versionCard);

        HorizonRelease selected = release;
        string DownloadLabel() => selected.Archived
            ? context.T("从本地安装", "Install from cache", "從本機安裝")
            : context.T("开始下载", "Start download", "開始下載");
        var start = InstallTransition.DownloadButton(DownloadLabel());
        detail.Children.Add(start);
        bool edited = false, updating = false;
        void Validate()
        {
            bool empty = string.IsNullOrWhiteSpace(name.Text);
            bool tooLong = name.Text?.Length > 70;
            hint.IsVisible = empty || tooLong;
            if (hint.IsVisible)
                hintText.Text = empty ? context.T("请输入实例名称", "Enter an instance name", "請輸入實例名稱")
                    : context.T("实例名称最多 70 个字符", "Instance name must be at most 70 characters", "實例名稱最多 70 個字元");
            start.IsEnabled = !installing && !hint.IsVisible;
        }
        // TextChanged is queued by Avalonia. Watch the actual property change
        // synchronously so our automatic suggestions do not mark the name edited.
        name.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            if (!updating) edited = true;
            Validate();
        };
        void SelectGame(HorizonRelease target)
        {
            if (installing) return;
            selected = target;
            minecraftText.Text = target.MinecraftVersion;
            nightly.Text = target.Title;
            InstallTransition.SetDownloadLabel(start, DownloadLabel());
            minecraft.Expand(false);
            if (edited) return;
            updating = true;
            try { name.Text = store.SuggestInstanceName(target); }
            finally { updating = false; }
        }
        // Snapshot choices once per selection so switching back restores the
        // original nightly, including a non-latest choice for the same game.
        foreach (var group in releases.Where(x => x.CanInstall).OrderBy(x => x.Archived).GroupBy(x => x.MinecraftVersion))
        {
            var target = group.Key == release.MinecraftVersion ? release : group.First();
            choices.Children.Add(VersionItem(group.Key, target.Title, () => SelectGame(target)));
        }

        async Task Submit()
        {
            if (installPane != detail || installing || !start.IsEnabled) return;
            installing = true;
            name.IsEnabled = minecraft.IsEnabled = start.IsEnabled = false;
            InstallTransition.SetDownloadLabel(start, selected.Archived
                ? context.T("正在安装……", "Installing…", "正在安裝……")
                : context.T("下载中……", "Downloading…", "下載中……"));
            try
            {
                string displayName = name.Text!.Trim();
                await context.Window.Run(ct => InstallReleaseAsync(selected, displayName, ct));
            }
            finally
            {
                installing = false;
                name.IsEnabled = minecraft.IsEnabled = true;
                InstallTransition.SetDownloadLabel(start, DownloadLabel());
                Validate();
            }
        }
        start.Click += AsyncClick(Submit);
        name.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || !start.IsEnabled) return;
            e.Handled = true;
            await RunSafeAsync(Submit);
        };
        Validate();
        versionsHost.Children.Add(detail);
        versionsScroll.Offset = default;
        stages.Switch(versionsScroll, detail, back: false);
    }

    private void BindGameHeader(MyCard card, TextBlock summary)
    {
        // WPF SetPanelVisibility: fade and drop 6 px over 60 ms when
        // expanding, then ease back over 150 ms on collapse.
        var shift = new TranslateTransform();
        summary.RenderTransform = shift;
        if (context.Settings.Animations)
            summary.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(60) }];
        card.ExpansionChanged += open =>
        {
            if (context.Settings.Animations)
                shift.Transitions = [new DoubleTransition
                {
                    Property = TranslateTransform.YProperty, Duration = TimeSpan.FromMilliseconds(open ? 60 : 150),
                    Easing = open ? new LinearEasing() : new CubicEaseOut()
                }];
            shift.Y = open ? 6 : 0;
            summary.Opacity = open ? 0 : 1;
        };
    }

    private async Task LoadReleasesAsync(bool force)
    {
        if (releasesLoading) return;
        var token = lifetime.Token;
        releasesLoading = true;
        releaseLoading.IsError = false;
        releaseLoading.Running = true;
        releaseLoadingCard.IsVisible = true;
        versionsScroll.IsVisible = false;
        try
        {
            var list = await store.FetchCatalogAsync(force, token);
            token.ThrowIfCancellationRequested();
            DisplayReleases(list);
            PageMotion.Enter(versionsScroll, false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            releaseLoading.Running = false;
            releaseLoading.TextError = context.T("无法获取 Horizon 版本列表，请检查网络后重试。",
                "Could not load Horizon versions. Check your network and retry.",
                "無法取得 Horizon 版本清單，請檢查網路後重試。");
            releaseLoading.IsError = true;
        }
        finally
        {
            if (token == lifetime.Token) releasesLoading = false;
        }
    }

    private void DisplayReleases(IReadOnlyList<HorizonRelease> list)
    {
        releases = list;
        RefreshReleaseRows();
        releaseLoading.Running = false;
        releaseLoadingCard.IsVisible = false;
        versionsScroll.Offset = default;
        versionsScroll.IsVisible = true;
    }

    private void RefreshReleaseRows()
    {
        if (tabIndex != 0) return;
        releasesPanel.Children.Clear();
        if (releases.Count == 0)
        {
            releasesPanel.Children.Add(D.Hint(D.HintText(context.T("当前没有可用的 Horizon 版本。",
                "No Horizon versions are available.", "目前沒有可用的 Horizon 版本。")), yellow: true));
            return;
        }
        List<HorizonBuild> builds;
        try { builds = store.GetInstalledBuilds(); } catch { builds = []; }
        var byRelease = builds.ToLookup(build => build.BuildTag, StringComparer.OrdinalIgnoreCase);
        void AddGroup(string title, IEnumerable<HorizonRelease> items)
        {
            var body = new StackPanel { Margin = new Thickness(20, 0, 18, 18) };
            foreach (var release in items) body.Children.Add(ReleaseRow(release));
            var card = MyCard.Collapsible(title, body);
            card.Expand(true);
            releasesPanel.Children.Add(card);
        }
        AddGroup(context.T("最新版本", "Latest version", "最新版本"), releases.Take(1));
        if (releases.Count > 1)
            AddGroup(context.T("其他 Horizon 版本", "Other Horizon versions", "其他 Horizon 版本"), releases.Skip(1));

        Control ReleaseRow(HorizonRelease release)
        {
            var matches = byRelease[release.Tag];
            var installed = matches.FirstOrDefault(build => string.Equals(build.Tag, release.Tag, StringComparison.OrdinalIgnoreCase))
                ?? matches.FirstOrDefault();
            string size = Math.Round(release.Size / 1048576.0, 1).ToString(CultureInfo.CurrentCulture) + " MB";
            if (!release.SupportsCurrentPlatform)
                size = string.Format(CultureInfo.InvariantCulture, context.T("此平台不可用（{0}）",
                    "Unavailable on this platform ({0})", "此平台無法使用（{0}）"), HorizonPlatform.Current.DisplayKey);
            else if (release.Archived)
                size = release.CanInstall
                    ? context.T("可从本地缓存安装", "Can install from local cache", "可從本機快取安裝")
                    : string.Format(CultureInfo.InvariantCulture, context.T("暂无 {0} 下载",
                        "No {0} download available", "暫無 {0} 下載"), HorizonPlatform.Current.DisplayKey);
            string info = "Minecraft " + release.MinecraftVersion + " · " + size;
            if (installed != null)
            {
                int count = matches.Count();
                info = context.T("已安装", "Installed", "已安裝") + (count > 1 ? $" ({count})" : "") + " · " + info;
            }
            return VersionItem(release.Title, info, release.CanInstall ? () => SelectRelease(release) : null, installed);
        }
    }

    private Control VersionItem(string title, string info, Action? onClick, HorizonBuild? installed = null)
    {
        var icon = context.Window.VersionIcon("Horizon", 31);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(D.Caption(title, 14));
        var sub = D.Caption(info, 12);
        sub.Classes.Add("secondary");
        text.Children.Add(sub);
        text.Margin = new Thickness(4, 0, installed == null ? 4 : 55, 0);
        var line = D.Line("40,*", icon, text);
        var item = ListSurface(line, () => onClick?.Invoke(), resource: false);
        item.Height = 46;
        item.CornerRadius = new CornerRadius(6);
        item.Foreground = D.Ink;
        AutomationProperties.SetName(item, title);
        if (onClick == null)
        {
            item.Opacity = .65;
            item.IsEnabled = false;
        }
        if (installed == null) return item;
        var delete = D.Surface(new PathIcon
        {
            Data = Geometry.Parse(InstanceIcons.Delete), Width = 15, Height = 15,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        }, () => _ = RunSafeAsync(() => DeleteBuildAsync(installed)));
        delete.Width = delete.Height = 25;
        delete.CornerRadius = new CornerRadius(13);
        delete.Margin = new Thickness(0, 0, 5, 0);
        delete.HorizontalAlignment = HorizontalAlignment.Right;
        delete.VerticalAlignment = VerticalAlignment.Center;
        delete.Opacity = 0;
        delete.IsHitTestVisible = false;
        string deleteLabel = context.T("删除版本", "Delete version", "刪除版本");
        ToolTip.SetTip(delete, deleteLabel);
        AutomationProperties.SetName(delete, deleteLabel);
        var row = new Grid { Background = Brushes.Transparent, Children = { item, delete } };
        void Reveal(bool show)
        {
            if (context.Settings.Animations)
                delete.Transitions = [new DoubleTransition
                {
                    Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(show ? 84 : 72),
                    Delay = TimeSpan.FromMilliseconds(show ? 36 : 0)
                }];
            delete.IsHitTestVisible = show;
            delete.Opacity = show ? 1 : 0;
        }
        row.PointerEntered += (_, _) => Reveal(true);
        row.PointerExited += (_, _) => Reveal(false);
        return row;
    }

    // Adapted from PCL-CE MyListItem.RefreshColor (Apache-2.0) and JimmCL
    // MyListItem / MyResourceItem. Keep native button activation and focus.
    private Button ListSurface(Control content, Action activate, bool resource)
    {
        var fillScale = new ScaleTransform(.8, .8);
        var pressScale = new ScaleTransform();
        var fill = new Border
        {
            Opacity = 0, CornerRadius = new CornerRadius(6), IsHitTestVisible = false,
            RenderTransform = fillScale, RenderTransformOrigin = RelativePoint.Center
        };
        var face = new Grid
        {
            RenderTransform = pressScale, RenderTransformOrigin = RelativePoint.Center,
            Children = { fill, content }
        };
        var item = D.Surface(face, activate);
        item.Background = Brushes.Transparent;
        item.Foreground = D.Ink;
        int generation = 0;
        void Refresh()
        {
            bool over = item.IsPointerOver && item.IsEffectivelyEnabled;
            bool down = over && item.IsPressed;
            var brush = down ? "ColorBrush6" : over ? "ColorBrushBg1" : "ColorBrush7";
            fill.Background = (IBrush)Application.Current!.Resources[brush]!;
            double alpha = fill.Opacity, size = fillScale.ScaleX, scale = pressScale.ScaleX;
            int ticket = ++generation;
            var clock = TopLevel.GetTopLevel(item);
            double fadeMs = over ? 120 : 180, growMs = over ? resource ? 144 : 192 : 180;
            double pressMs = down ? 108 : over ? 144 : 540;
            var ease = new Motion.FluentEaseOut();
            long start = Stopwatch.GetTimestamp();
            void Frame(TimeSpan _)
            {
                if (ticket != generation) return;
                bool live = context.Settings.Animations && clock != null && TopLevel.GetTopLevel(item) == clock;
                double t = live ? Stopwatch.GetElapsedTime(start).TotalMilliseconds : 540;
                fill.Opacity = over ? alpha + (1 - alpha) * ease.Ease(t / fadeMs)
                    : alpha * Math.Max(0, 1 - t / fadeMs);
                fillScale.ScaleX = fillScale.ScaleY = !over && t >= fadeMs ? resource ? .8 : .75
                    : size + ((over && !(resource && down) ? 1 : .996) - size) * ease.Ease(t / growMs);
                pressScale.ScaleX = pressScale.ScaleY = scale + ((down && !resource ? .98 : 1) - scale) * ease.Ease(t / pressMs);
                if (t < Math.Max(growMs, scale == 1 && !down ? 0 : pressMs)) clock!.RequestAnimationFrame(Frame);
            }
            Frame(default);
        }
        item.PropertyChanged += (_, change) =>
        {
            if (change.Property == InputElement.IsPointerOverProperty || change.Property == Button.IsPressedProperty) Refresh();
        };
        return item;
    }

    private async Task InstallReleaseAsync(HorizonRelease release, string displayName, CancellationToken ct)
    {
        // The task belongs to the window, not to this page's lifetime. Back and
        // tab navigation must leave the verified install running in the task bar.
        string caption = release.Archived
            ? context.T("正在安装……", "Installing…", "正在安裝……")
            : context.T("正在下载 Horizon……", "Downloading Horizon…", "正在下載 Horizon……");
        Notify(caption + " " + release.Title, kind: HintKind.Blue);
        try
        {
            string archive = store.ReleaseArchivePath(release);
            bool valid = await Task.Run(() => store.IsReleaseArchiveValid(release, archive), ct);
            if (!valid)
            {
                if (release.Archived)
                    throw new InvalidDataException(context.T("本地安装包不可用，请刷新版本列表。",
                        "The local installer is unavailable. Refresh the version list.",
                        "本機安裝包不可用，請重新整理版本清單。"));
                if (string.IsNullOrWhiteSpace(release.DownloadUrl))
                    throw new InvalidDataException(context.T("此版本没有可用的下载地址。",
                        "This version has no download address.", "此版本沒有可用的下載位址。"));
                await WithDownloadProgressAsync(caption + " " + release.Title, ct,
                    progress => store.DownloadVerifiedAsync(release.DownloadUrl, archive, release.Size, release.Sha256,
                        "SHA256", progress, ct));
            }
            context.Status(context.T("正在安装 Horizon 版本……", "Installing Horizon version...", "正在安裝 Horizon 版本……"));
            var installed = await Task.Run(() => store.InstallAnotherReleaseInstance(release, archive, displayName), ct);
            prefs.Select(installed.Tag);
            RefreshInstalled();
            RefreshReleaseRows();
            ExitSelection();
            Notify(string.Format(CultureInfo.InvariantCulture, context.T(
                "{0} 已就绪，可以在启动页选择并启动。",
                "{0} is ready. Select and launch it from the launch page.",
                "{0} 已就緒，可以在啟動頁選擇並啟動。"), installed.Name));
        }
        catch (OperationCanceledException)
        {
            Notify(context.T("已取消下载 Horizon 版本。", "Horizon version download canceled.",
                "已取消下載 Horizon 版本。"), kind: HintKind.Blue);
        }
        catch (Exception ex)
        {
            Notify(context.T("Horizon 版本下载或安装失败：",
                "Horizon version download or installation failed: ",
                "Horizon 版本下載或安裝失敗：") + ex.Message, true);
        }
    }

    private void RefreshInstalled()
    {
        if (tabIndex != 2) return;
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
        string? result = await context.Window.AskInstanceText(context.T("复制 Horizon 实例", "Duplicate Horizon instance",
            "複製 Horizon 實例"), suggested, 1000);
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
            Notify(context.T("已取消复制。", "Copy canceled.", "已取消複製。"), kind: HintKind.Blue);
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
        if (!await context.WarnAsync(message)) return;
        try
        {
            bool deleted = await Task.Run(() => store.DeleteBuild(build.Tag));
            if (!deleted) return;
            prefs.SetHorizonFavorite(build.Tag, false);
            if (string.Equals(prefs.HorizonSelectedTag, build.Tag, StringComparison.OrdinalIgnoreCase))
                prefs.HorizonSelectedTag = "";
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
            Notify(context.T("已取消准备。", "Preparation canceled.", "已取消準備。"), kind: HintKind.Blue);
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

    public async Task LaunchSelectedAsync(CancellationToken ct = default, LaunchRun? run = null)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var selected = store.GetInstalledBuild(prefs.HorizonSelectedTag)
                ?? throw new InvalidOperationException(context.T("请重新选择 Horizon 版本。", "Select the Horizon version again.", "請重新選擇 Horizon 版本。"));
            await LaunchBuildAsync(selected, ct, run);
        }
        catch (OperationCanceledException) { run?.Cancel(); throw; }
        catch { run?.Fail(); throw; }
    }

    private async Task LaunchBuildAsync(HorizonBuild build, CancellationToken ct, LaunchRun? run = null)
    {
        if (operationCts is not null)
        {
            run?.Fail();
            Notify(context.T("已有操作正在进行，请稍候。", "Another operation is already running. Please wait.",
                "已有操作正在進行，請稍候。"), true);
            return;
        }
        if (store.GetInstalledBuild(build.Tag) is null)
        {
            run?.Fail();
            Notify(context.T("Horizon 版本尚未安装。", "Horizon version is not installed.",
                "Horizon 版本尚未安裝。"), true);
            return;
        }
        // Horizon resolves its own Java runtime as part of resource preparation.
        run?.Complete(LaunchStepId.Java);
        run?.Start(LaunchStepId.Login);
        var account = context.Account;
        if (account is null || !string.Equals(account.Type, "msa", StringComparison.OrdinalIgnoreCase))
        {
            run?.Fail();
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
            using var registration = ct.Register(() => cts.Cancel());
            cts.Token.ThrowIfCancellationRequested();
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
            run?.Complete(LaunchStepId.Login);
            run?.Start(LaunchStepId.Files);
            progress.Report(context.T("正在准备 Horizon 资源……", "Preparing Horizon resources...",
                "正在準備 Horizon 資源……"));
            // PageLaunchLeft.HorizonLaunchPrepare advances once per nonempty
            // preparation callback. Keep its final 14% for successful completion.
            int stepIndex = 0;
            var prepareProgress = new Progress<string>(message =>
            {
                if (operationCts != cts || cts.IsCancellationRequested || string.IsNullOrWhiteSpace(message)) return;
                run?.Report(LaunchStepId.Files, Math.Min(.86, .08 + ++stepIndex * .08));
                progress.Report(message);
            });
            string resources = await store.PrepareResourcesAsync(build, prepareProgress, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            run?.Complete(LaunchStepId.Files);
            // These steps belong to the Java edition pipeline, not the native client.
            run?.Complete(LaunchStepId.Arguments);
            run?.Complete(LaunchStepId.Natives);
            run?.Complete(LaunchStepId.PreLaunch);
            run?.Complete(LaunchStepId.CustomCommand);
            run?.Start(LaunchStepId.StartProcess);
            operation.SetMessage(context.T("正在启动 Horizon 客户端……", "Starting Horizon client...",
                "正在啟動 Horizon 用戶端……"));
            var startedUtc = DateTime.UtcNow;
            HorizonLaunchPlan plan = await store.LaunchAsync(build, session, resources, cts.Token,
                startProcess: true, progress: progress);
            if (plan.StartedProcess is null)
                throw new InvalidOperationException(context.T("Horizon 客户端进程未启动。",
                    "The Horizon client process did not start.",
                    "Horizon 用戶端程序未啟動。"));
            run?.Complete(LaunchStepId.StartProcess);
            run?.Start(LaunchStepId.WaitWindow);
            operation.SetMessage(context.T("正在等待游戏窗口出现……", "Waiting for the game window...",
                "正在等待遊戲視窗出現……"));
            var diagnostics = new CrashSession(plan.WorkingDirectory,startedUtc,plan.StartedProcess.Id,null,
                Task.CompletedTask,build.MinecraftVersion,"Horizon").Track();
            try { await WaitForHorizonWindowAsync(plan.StartedProcess, cts.Token); }
            catch (GameWindowExit ex) when (!cts.IsCancellationRequested)
            {
                run?.Fail();
                if (!await context.Window.InspectGameExitAsync(diagnostics,ex.ExitCode,true)) throw;
                return;
            }
            catch { diagnostics.Untrack(); throw; }
            _ = context.Window.ObserveHorizonAsync(plan.StartedProcess,diagnostics);
            cts.Token.ThrowIfCancellationRequested();
            if (!plan.StartedProcess.HasExited) context.Statistics.Track(plan.StartedProcess);
            run?.Complete(LaunchStepId.WaitWindow);
            run?.Start(LaunchStepId.End);
            if (root is not null) RefreshInstalled();
            run?.Complete(LaunchStepId.End);
            Notify(string.Format(CultureInfo.InvariantCulture, context.T("{0} 启动成功！",
                "{0} launched successfully!", "{0} 啟動成功！"), build.Name));
        }
        catch (OperationCanceledException)
        {
            run?.Cancel();
            Notify(context.T("已取消启动！", "Launch canceled.", "已取消啟動！"), kind: HintKind.Blue);
        }
        catch (Exception ex)
        {
            run?.Fail();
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
                        throw new GameWindowExit(code);
                    return;
                }
                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero) return;
            }
            catch (InvalidOperationException ex) when (ex is not GameWindowExit)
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

    private static MyCard TitledCard(string title, Control body)
    {
        var heading = D.Caption(title);
        heading.FontWeight = FontWeight.Bold;
        heading.Margin = new Thickness(15, 12, 15, 0);
        heading.VerticalAlignment = VerticalAlignment.Top;
        return D.Card(new Grid { Children = { heading, body } }, default(Thickness));
    }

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
        modSearchBox = new TextBox();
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
        modVersionBox = new ComboBox { Name = "HorizonModGameVersion", IsEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        modCategoryBox = new ComboBox { IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
        Field(Label(context.T("名称", "Name", "名稱")), 0, 0);
        Field(modSearchBox, 1, 0, 2);
        Field(Label(context.T("来源", "Source", "來源")), 4, 0);
        Field(sourceBox, 5, 0);
        Field(Label(context.T("版本", "Version", "版本")), 0, 2);
        Field(modVersionBox, 1, 2, 2);
        Field(Label(context.T("类型", "Type", "類型")), 4, 2);
        Field(modCategoryBox, 5, 2);
        var tools = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Height = 35,
            Margin = new Thickness(0, 4, 0, 6)
        };
        tools.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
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
        var refresh = UiKit.Button(context.T("刷新目录", "Refresh catalog", "重新整理目錄"));
        refresh.Height = 35;
        refresh.Click += AsyncClick(() => LoadModCatalogAsync(true));
        Grid.SetColumn(refresh, 2);
        tools.Children.Add(refresh);
        form.Children.Add(filters);
        form.Children.Add(tools);
        // PanAlways remains mounted while the catalog loads or retries.
        listPanel.Children.Add(TitledCard(context.T("搜索 Horizion Mod", "Search Horizion Mods",
            "搜尋 Horizion Mod"), form));

        modRowsPanel = new StackPanel { Spacing = 0 };
        modProjectsCard = D.Card(modRowsPanel, new Thickness(12));
        modProjectsCard.IsVisible = false;
        listPanel.Children.Add(modProjectsCard);

        var pagerBody = new StackPanel
        {
            Orientation = Orientation.Horizontal, Height = 23, Margin = new Thickness(10, 7)
        };
        Button PageButton(string name, string glyph, int width, int right, Action select)
        {
            var button = D.Surface(D.Glyph(glyph, width, 12), select);
            button.Width = button.Height = 23;
            button.Margin = new Thickness(0, 0, right, 0);
            button.CornerRadius = new CornerRadius(12);
            AutomationProperties.SetName(button, name);
            return button;
        }
        modFirstButton = PageButton(context.T("首页", "First", "首頁"), "M7 1 L1 7 7 13 M13 1 L7 7 13 13", 12, 5, () => SetModPage(0));
        pagerBody.Children.Add(modFirstButton);
        modPrevButton = PageButton(context.T("上一页", "Previous", "上一頁"), "M7 1 L1 7 7 13", 7, 5, () => SetModPage(modPageIndex - 1));
        pagerBody.Children.Add(modPrevButton);
        modPageLabel = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!,
            FontSize = 15,
            Margin = new Thickness(8, 0, 13, 0)
        };
        pagerBody.Children.Add(modPageLabel);
        modNextButton = PageButton(context.T("下一页", "Next", "下一頁"), "M1 1 L7 7 1 13", 7, 30, () => SetModPage(modPageIndex + 1));
        pagerBody.Children.Add(modNextButton);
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

        var notice = D.HintText(context.T(
            "Horizon Mod 来自 Horizon 官方目录。内容 Mod 可直接安装；原生 Mod 需要 Horizon Launcher 的 Rust 构建工具。Mod 仅保存在 JimmCL 的 .horizionminecraft 文件夹中。",
            "Horizon Mods come from the official Horizon catalog. Content Mods can be installed directly. Native Mods require Horizon Launcher's Rust build tools. Mods are stored only in JimmCL's .horizionminecraft folder.",
            "Horizon Mod 來自 Horizon 官方目錄。內容 Mod 可直接安裝；原生 Mod 需要 Horizon Launcher 的 Rust 建置工具。Mod 僅儲存在 JimmCL 的 .horizionminecraft 資料夾中。"));
        notice.Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!;
        modNotice = new Border
        {
            Child = notice, Background = Brush.Parse("#142F56BE"), BorderBrush = notice.Foreground,
            BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(2),
            Padding = new Thickness(12, 9, 12, 8), IsVisible = false
        };
        listPanel.Children.Add(modNotice);

        modListScroll = UiKit.Scroll(listPanel);
        return new Grid { Children = { modListScroll } };
    }

    private async Task LoadModCatalogAsync(bool force)
    {
        if (modsLoading) return;
        modsLoading = true;
        var token = lifetime.Token;
        modNotice.IsVisible = false;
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
            var gameCatalog = ReadSupportedModGamesAsync(force, token);
            var modCatalog = store.FetchModCatalogAsync(force, token);
            await Task.WhenAll(gameCatalog, modCatalog);
            var supported = await gameCatalog;
            var projects = await modCatalog;
            token.ThrowIfCancellationRequested();
            DisplayModCatalog(projects, supported);
            PageMotion.Enter(modProjectsCard, false);
        }
        catch (OperationCanceledException)
        {
            if (token != lifetime.Token) return;
            modLoading.Running = false;
            modLoadingCard.IsVisible = false;
        }
        catch (Exception)
        {
            if (token.IsCancellationRequested) return;
            modsLoaded = false;
            modLoading.Running = false;
            modLoading.IsError = true;
            modLoadingCard.IsVisible = true;
        }
        finally
        {
            if (token == lifetime.Token) modsLoading = false;
        }
    }

    private async Task<IReadOnlyList<HorizonRelease>> ReadSupportedModGamesAsync(bool force, CancellationToken token)
    {
        try { return await store.FetchCatalogAsync(force, token); }
        catch (Exception) when (!token.IsCancellationRequested) { return releases; }
    }

    internal static string[] ModGameVersions(IEnumerable<HorizonRelease> supported, IEnumerable<HorizonModProject> projects) =>
        supported.Select(release => release.MinecraftVersion)
            .Concat(projects.SelectMany(project => project.Versions).Select(version => version.Game))
            .Where(game => !string.IsNullOrWhiteSpace(game))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(game => Version.TryParse(game.Split('-', 2)[0], out var number) ? number : null)
            .ThenByDescending(game => game, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private void DisplayModCatalog(IReadOnlyList<HorizonModProject> projects, IReadOnlyList<HorizonRelease>? supported = null)
    {
        modProjects = projects;
        modGameKeys = ["", .. ModGameVersions(supported ?? releases, projects)];
        modVersionBox.ItemsSource = new[] { context.T("全部版本", "All versions", "全部版本") }
            .Concat(modGameKeys.Skip(1).Select(game => "Minecraft " + game)).ToArray();
        int selected = Array.IndexOf(modGameKeys, modGame);
        modVersionBox.SelectedIndex = Math.Max(0, selected);
        modGame = modGameKeys[modVersionBox.SelectedIndex];
        modVersionBox.IsEnabled = modGameKeys.Length > 1;
        modsLoaded = true;
        PopulateModCategories();
        modSearchBox.Text = "";
        modQuery = "";
        modCategory = "";
        modPageIndex = 0;
        modLoading.Running = false;
        modLoadingCard.IsVisible = false;
        ApplyModFilter();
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
        int versionIndex = modVersionBox.SelectedIndex;
        modGame = versionIndex >= 0 && versionIndex < modGameKeys.Length ? modGameKeys[versionIndex] : "";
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
        modGame = "";
        if (modCategoryKeys.Count > 0) modCategoryBox.SelectedIndex = 0;
        if (modGameKeys.Length > 0) modVersionBox.SelectedIndex = 0;
        ApplyModQuery();
    }

    private IEnumerable<HorizonModVersion> VisibleModVersions(HorizonModProject project) =>
        project.Versions.Where(version => modGame.Length == 0 ||
            string.Equals(version.Game, modGame, StringComparison.OrdinalIgnoreCase));

    private bool MatchesMod(HorizonModProject project)
    {
        if (!VisibleModVersions(project).Any()) return false;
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
            string message = modGame.Length == 0
                ? context.T("没有找到匹配的 Horizon Mod。", "No matching Horizon Mods were found.", "找不到符合的 Horizon Mod。")
                : context.T($"没有找到适用于 Minecraft {modGame} 的匹配 Mod。",
                    $"No matching Mods were found for Minecraft {modGame}.", $"找不到適用於 Minecraft {modGame} 的相符 Mod。");
            var empty = D.Caption(message, 13, true);
            empty.Margin = new Thickness(12, 18);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            modRowsPanel.Children.Add(empty);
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
        modFirstButton.Opacity = modPrevButton.Opacity = modPageIndex > 0 ? 1 : .2;
        modNextButton.Opacity = modPageIndex + 1 < pages ? 1 : .2;
        modNotice.IsVisible = modsLoaded && modProjects.Count == 0;
    }

    private void SetModPage(int value)
    {
        int pages = Math.Max(1, (int)Math.Ceiling(filteredProjects.Count / (double)ModPageSize));
        if (value < 0 || value >= pages) return;
        modPageIndex = value;
        ApplyModFilter();
        modListScroll.Offset = new Vector(0, 0);
    }

    // Original MyResourceItem.xaml metadata icons, shared across all visible rows.
    private static class ModIcons
    {
        internal static readonly Geometry Version = Geometry.Parse("M940.4 463.7L773.3 174.2c-17.3-30-49.2-48.4-83.8-48.4H340.2c-34.6 0-66.5 18.5-83.8 48.4L89.2 463.7c-17.3 30-17.3 66.9 0 96.8L256.4 850c17.3 30 49.2 48.4 83.8 48.4h349.2c34.6 0 66.5-18.5 83.8-48.4l167.2-289.5c17.3-29.9 17.3-66.8 0-96.8z m-94.6 96.8L725.9 768.1c-17.3 30-49.2 48.4-83.8 48.4H387.5c-34.6 0-66.5-18.5-83.8-48.4L183.9 560.5c-17.3-30-17.3-66.9 0-96.8l119.8-207.5c17.3-30 49.2-48.4 83.8-48.4h254.6c34.6 0 66.5 18.5 83.8 48.4l119.8 207.5c17.3 30 17.3 66.9 0.1 96.8z M522.3 321.2c-2.5-0.1-5-0.2-7.5-0.2-119.9 0-214 110.3-186.3 235 15.8 70.9 71.5 126.6 142.4 142.4 17.5 3.9 34.7 5.4 51.4 4.7 102.1-3.9 183.6-87.9 183.6-191 0.1-103-81.5-187-183.6-190.9z m68.6 269.1c-18.5 18-43 28.9-68.6 30.7l-6 0.3c-30.2 0.4-58.6-11.4-79.7-33-19.5-20.1-30.7-47-30.9-75-0.3-29.6 11.1-57.4 32-78.3 20.6-20.6 48-32 77.2-32 2.5 0 5 0.1 7.5 0.3 26.7 1.8 51.5 13.2 70.5 32.5 19.6 20 30.8 46.9 31.2 74.9 0.2 30.2-11.5 58.6-33.2 79.6z");
        internal static readonly Geometry Download = Geometry.Parse("M955 610h-59c-15 0-29 13-29 29v196c0 15-13 29-29 29h-649c-15 0-29-13-29-29v-196c0-15-13-29-29-29h-59c-15 0-29 13-29 29V905c0 43 35 78 78 78h787c43 0 78-35 78-78V640c0-15-13-29-29-29zM492 740c11 11 29 11 41 0l265-265c11-11 11-29 0-41l-41-41c-11-11-29-11-41 0l-110 110c-11 11-33 3-33-13V68C571 53 555 39 541 39h-59c-15 0-29 13-29 29v417c0 17-21 25-33 13l-110-110c-11-11-29-11-41 0L226 433c-11 11-11 29 0 41L492 740z");
        internal static readonly Geometry Time = Geometry.Parse("M810 403l-39 39c-10 10-28 10-39 0l-162-162v412c0 15-12 28-28 28h-56c-15 0-28-12-28-28v-412l-162 162c-10 10-28 10-39 0l-39-39c-10-10-10-28 0-39l278-278c10-10 28-10 39 0l278 278c10 10 10 28-0 39zM568 946h-112v-112h112v112z");
        internal static readonly Geometry Source = Geometry.Parse("M511 143c-203 0-369 165-369 369 0 203 165 369 369 369s369-165 369-369c0-203-165-369-369-369z m0 673c-29 0-68-59-89-159l178 0c-20 100-59 159-89 159z m-98-224c-2-24-3-51-3-79 0-29 1-57 4-83l197 0c2 25 4 53 4 83 0 28-1 54-3 79l-198-0z m98-383c29 0 67 58 88 156l-177-0c20-98 59-155 88-155z m164 221l128 0c7 26 11 54 11 82 0 27-3 54-10 80l-129-0c2-26 3-52 3-79 0-28-1-56-4-83z m101-64l-110-0c-7-37-16-72-28-102-4-11-9-22-15-33 66 25 121 74 155 135z m-376-135c-5 10-10 21-15 33-12 30-21 64-28 102l-110-0c34-60 89-109 154-134z m-181 199l128 0c-2 27-3 54-3 83 0 27 1 53 3 79l-127-0v6c-8-27-12-55-12-85-0-29 3-57 11-83z m24 227l112 0c7 38 16 74 29 105 4 11 9 22 15 33-67-26-122-76-156-139zM621 795c5-10 10-21 15-33 12-30 22-66 29-105l111 0c-34 62-89 111-156 137z");
    }

    private Control CreateModRow(HorizonModProject project)
    {
        // Compact WPF MyResourceItem: 7 | 50 logo | 8 | text, 64 px minimum height,
        // title plus author subtitle, tags plus summary, then one meta line.
        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("7,50,8,*"),
            Height = 64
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
            _ = LoadModRowIconAsync(project, icon, lifetime.Token);
        }

        var info = new Grid { RowDefinitions = new RowDefinitions("17,18,16"), VerticalAlignment = VerticalAlignment.Center };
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
            subtitle.Classes.Add("versionNote");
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
                    Text = UiKit.Category(context, category), FontSize = 11, Foreground = D.Grey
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
        Grid.SetRow(summaryLine, 1);
        info.Children.Add(summaryLine);

        var latest = VisibleModVersions(project).FirstOrDefault();
        string kind = project.IsNative
            ? context.T("原生 Mod", "Native Mod", "原生 Mod")
            : context.T("内容 Mod", "Content Mod", "內容 Mod");
        var meta = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,0.7*,Auto,55,*,Auto,Auto,*,Auto,Auto,1.7*")
        };
        void Add(int col, Geometry glyph, double size, string value)
        {
            var path = new PathIcon
            {
                Data = glyph, Width = size, Height = size, Foreground = Brush.Parse("#A6A6A6"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var label = D.Caption(value, 12, true);
            label.Margin = new Thickness(col == 0 ? 4 : 5, 0, 2, 0);
            if (col == 0) label.MaxWidth = 190;
            if (col == 6) label.MinWidth = 57;
            Grid.SetColumn(path, col);
            Grid.SetColumn(label, col + 1);
            meta.Children.Add(path);
            meta.Children.Add(label);
        }
        Add(0, ModIcons.Version, 11, string.IsNullOrEmpty(latest?.Game) ? kind : kind + " · Minecraft " + latest.Game);
        Add(3, ModIcons.Download, 10.5, UiKit.Count(context, project.Downloads));
        Add(6, ModIcons.Time, 11.5, latest?.Published ?? "");
        Add(9, ModIcons.Source, 11.5, "Horizon");
        Grid.SetRow(meta, 2);
        info.Children.Add(meta);
        layout.Children.Add(info);
        return ListSurface(layout, () => ShowModDetail(project), resource: true);
    }

    private async Task LoadModRowIconAsync(HorizonModProject project, Image image, CancellationToken token)
    {
        try
        {
            string? path = await store.FetchModIconAsync(project.Id, project.IconUrl, token);
            if (path is null) return;
            Bitmap? bitmap = UiKit.TryBitmap(path);
            if (bitmap is not null) image.Source = bitmap;
        }
        catch
        {
        }
    }

    // PageHorizonModDetail.Open pushes a detail route and hides the resource
    // sidebar. Going back must leave query, page number and scroll offset intact.
    private void ShowModDetail(HorizonModProject project)
    {
        modDetailProject = project;
        currentModBuilds = store.GetInstalledBuilds();
        modTarget = currentModBuilds.FirstOrDefault(build =>
            string.Equals(build.Tag, prefs.HorizonSelectedTag, StringComparison.OrdinalIgnoreCase));
        if (modTarget == null && currentModBuilds.Count == 1) modTarget = currentModBuilds[0];

        var sheet = D.Sheet();
        sheet.Margin = new Thickness(25, 25, 25, 40);
        var detailScroll = UiKit.Scroll(sheet);
        var image = D.Icon("Icons/NoIcon", 72);
        image.VerticalAlignment = VerticalAlignment.Top;
        image.Clip = new RectangleGeometry { Rect = new Rect(0, 0, 72, 72), RadiusX = 8, RadiusY = 8 };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        if (store.CachedModIconPath(project.Id) is { } cached && UiKit.TryBitmap(cached) is { } bitmap)
            image.Source = bitmap;
        else if (!string.IsNullOrWhiteSpace(project.IconUrl))
        {
            // The list detaches while this page is visible, so the detail icon
            // cannot use the list's cancellation token.
            var iconLifetime = new CancellationTokenSource();
            detailScroll.DetachedFromVisualTree += (_, _) => iconLifetime.Cancel();
            _ = LoadModRowIconAsync(project, image, iconLifetime.Token);
        }

        // PCL English ships one face. Synthetic semibold produces striped
        // diagonals on some Skia backends, especially in dates and version IDs.
        var title = D.Caption(project.Name, 22);
        var authors = D.Caption(string.Join(" · ", project.Authors), 13, true);
        authors.Margin = new Thickness(0, 5, 0, 0);
        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(project.License))
            meta.Add(context.T("许可证", "License", "授權") + " " + project.License);
        meta.Add(UiKit.Count(context, project.Downloads) + " " + context.T("次下载", "downloads", "次下載"));
        if (!string.IsNullOrWhiteSpace(project.LatestVersion?.Published))
            meta.Add(context.T("更新于", "Updated", "更新於") + " " + project.LatestVersion.Published);
        var metadata = D.Caption(string.Join(" · ", meta), 13, true);
        metadata.Margin = new Thickness(0, 6, 0, 0);
        var tags = UiKit.Wrap(new Thickness(0, 8, 0, 0));
        foreach (string category in project.Categories)
            tags.Children.Add(new Border
            {
                Child = new TextBlock { Text = UiKit.Category(context, category), FontSize = 11, Foreground = D.Grey },
                Padding = new Thickness(4, 1), Margin = new Thickness(0, 0, 4, 4),
                Background = Brush.Parse("#11000000"), CornerRadius = new CornerRadius(3)
            });
        var titleStack = new StackPanel
        {
            Margin = new Thickness(16, 0, 12, 0), Children = { title, authors, metadata, tags }
        };
        var source = new Button
        {
            Content = context.T("打开主页", "Open homepage", "開啟首頁"),
            MinWidth = 115, Height = 34, Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top, IsEnabled = UiKit.IsSafeHttpLink(project.Source)
        };
        source.Click += (_, _) => UiKit.OpenUrl(project.Source);
        var headerBody = new StackPanel { Children = { D.Line("Auto,*,Auto", image, titleStack, source) } };
        if (project.IsNative)
        {
            var native = D.Hint(D.HintText(context.T(
                "这是原生 Mod。它需要 Horizon Launcher 的 Rust 构建工具链；JimmCL 当前可以浏览和查看版本，但不能直接安装原生 Mod。请使用 Horizon Launcher 安装，或选择同功能的内容 Mod。",
                "This native Mod requires Horizon Launcher's Rust build tools. You can browse versions in JimmCL. Install it through Horizon Launcher or choose a similar content Mod.",
                "這是原生 Mod。它需要 Horizon Launcher 的 Rust 建置工具鏈；JimmCL 目前可以瀏覽和查看版本，但不能直接安裝原生 Mod。請使用 Horizon Launcher 安裝，或選擇同功能的內容 Mod。")), yellow: true);
            native.Margin = new Thickness(0, 16, 0, 0);
            headerBody.Children.Add(native);
        }
        if (!string.IsNullOrWhiteSpace(project.Description))
        {
            headerBody.Children.Add(new Border { Background = Brush.Parse("#302F56BE"), Height = 1, Margin = new Thickness(0, 16, 0, 0) });
            var description = UiKit.Body(project.Description);
            description.Margin = new Thickness(0, 14, 0, 0);
            headerBody.Children.Add(description);
        }
        sheet.Children.Add(D.Card(headerBody, new Thickness(22, 18, 22, 19)));

        modTargetLabel = UiKit.Body("");
        modTargetLabel.VerticalAlignment = VerticalAlignment.Center;
        modTargetLabel.Foreground = D.Grey;
        var change = new Button
        {
            Content = context.T("切换实例", "Switch instance", "切換實例"),
            MinWidth = 95, Height = 30, Padding = new Thickness(10, 0),
            Margin = new Thickness(12, 0, 0, 0), IsVisible = currentModBuilds.Count > 1
        };
        change.Click += AsyncClick(async () =>
        {
            await ChooseModTargetAsync();
            UpdateModTargetLabel();
            BuildModVersionRows(project);
            detailScroll.Offset = default;
        });
        var targetRow = D.Line("*,Auto", modTargetLabel, change);
        targetRow.Margin = new Thickness(0, 0, 0, 10);
        modVersionsPanel = new StackPanel();
        var versions = new StackPanel
        {
            Margin = new Thickness(18, 40, 18, 16), Children = { targetRow, modVersionsPanel }
        };
        sheet.Children.Add(TitledCard(context.T("版本", "Versions", "版本"), versions));
        UpdateModTargetLabel();
        BuildModVersionRows(project);
        context.ShowDetail(project.Name, detailScroll);
    }

    private async Task ChooseModTargetAsync()
    {
        currentModBuilds = store.GetInstalledBuilds();
        if (currentModBuilds.Count < 2)
        {
            modTarget = currentModBuilds.FirstOrDefault();
            return;
        }
        var choices = new StackPanel { Spacing = 6 };
        foreach (var build in currentModBuilds)
            choices.Children.Add(new RadioButton
            {
                Content = build.Name + " · " + build.MinecraftVersion, Tag = build,
                IsChecked = string.Equals(build.Tag, modTarget?.Tag, StringComparison.OrdinalIgnoreCase)
            });
        if (await context.Window.PromptAsync("", context.T("选择安装 Mod 的 Horizon 实例",
            "Choose a Horizon instance for this Mod", "選擇安裝 Mod 的 Horizon 實例"),
            context.T("确定", "OK", "確定"), [], content: choices) &&
            choices.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Tag is HorizonBuild selected)
            modTarget = selected;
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
            modTargetLabel.Text = context.T("尚未选择安装目标；点击「切换实例」选择。",
                "Choose Switch instance to select an install target.",
                "尚未選擇安裝目標；點擊「切換實例」選擇。");
    }

    private void BuildModVersionRows(HorizonModProject project)
    {
        modVersionsPanel.Children.Clear();
        var versions = VisibleModVersions(project).OrderByDescending(version => version.Published, StringComparer.Ordinal)
            .ThenByDescending(version => version.Version, StringComparer.Ordinal).ToList();
        if (versions.Count == 0)
        {
            var empty = D.Caption(context.T("没有适用于所选游戏版本的 Mod 文件。",
                "No Mod files match the selected game version.", "沒有適用於所選遊戲版本的 Mod 檔案。"), 13, true);
            empty.Margin = new Thickness(0, 6);
            modVersionsPanel.Children.Add(empty);
            return;
        }
        foreach (HorizonModVersion version in versions)
        {
            var left = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            left.Children.Add(new TextBlock
            {
                Text = version.Version + "  ·  " + version.Published,
                FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis
            });
            string kind = version.IsNative
                ? context.T("原生 Mod", "Native Mod", "原生 Mod")
                : context.T("内容 Mod", "Content Mod", "內容 Mod");
            string info = kind + " · API " + version.Api;
            if (version.Game.Length > 0) info += " · Minecraft " + version.Game;
            if (!string.IsNullOrWhiteSpace(version.Side)) info += " · " + version.Side;
            var infoLabel = D.Caption(info, 12, true);
            infoLabel.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(infoLabel);
            if (!string.IsNullOrWhiteSpace(version.Changelog))
            {
                string changelog = version.Changelog.Replace("\r\n", " ").Replace("\n", " ").Trim();
                if (changelog.Length > 420) changelog = changelog.Substring(0, 420) + "…";
                left.Children.Add(new TextBlock
                {
                    Text = changelog, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12,
                    Margin = new Thickness(0, 5, 0, 0)
                });
            }
            bool installed = modTarget is not null &&
                store.IsModInstalled(project.Id, version.Version, version.File.Sha256, modTarget.GameDir);
            string buttonText = version.IsNative
                ? context.T("需要构建", "Requires build", "需要建置")
                : installed ? context.T("已安装", "Installed", "已安裝") : context.T("安装", "Install", "安裝");
            Button install = UiKit.Button(buttonText, primary: !version.IsNative && !installed);
            install.VerticalAlignment = VerticalAlignment.Center;
            install.MinWidth = 112;
            install.Height = 32;
            install.Margin = default;
            install.Padding = new Thickness(13, 0);
            if (version.IsNative)
                ToolTip.SetTip(install, context.T("原生 Mod 需要 Horizon Launcher 的 Rust 构建工具链，JimmCL 当前不能直接安装。",
                    "Native Mods require Horizon Launcher's Rust build tools. Install them in Horizon Launcher.",
                    "原生 Mod 需要 Horizon Launcher 的 Rust 建置工具鏈，JimmCL 目前不能直接安裝。"));
            if (version.IsNative || installed)
            {
                install.IsEnabled = false;
            }
            else
            {
                install.Click += AsyncClick(async () =>
                {
                    if (installing) return;
                    installing = true;
                    install.IsEnabled = false;
                    install.Content = context.T("安装中……", "Installing…", "安裝中……");
                    try { await InstallModVersionAsync(project, version); }
                    finally
                    {
                        installing = false;
                        install.Content = buttonText;
                        install.IsEnabled = true;
                    }
                });
            }
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(left);
            Grid.SetColumn(install, 1);
            row.Children.Add(install);
            row.Margin = new Thickness(0, 0, 0, 13);
            modVersionsPanel.Children.Add(row);
        }
    }

    private async Task InstallModVersionAsync(HorizonModProject project, HorizonModVersion version)
    {
        if (version.IsNative) return;
        var target = modTarget == null ? null : store.GetInstalledBuild(modTarget.Tag);
        if (target == null)
        {
            modTarget = null;
            await ChooseModTargetAsync();
            target = modTarget;
            UpdateModTargetLabel();
            if (target == null)
            {
                if (currentModBuilds.Count == 0)
                    Notify(context.T("请先安装一个 Horizon 版本，再安装 Mod。",
                        "Install a Horizon version before installing Mods.",
                        "請先安裝一個 Horizon 版本，再安裝 Mod。"), true);
                return;
            }
        }
        if (version.Game.Length == 0 || !string.Equals(version.Game, target.MinecraftVersion, StringComparison.OrdinalIgnoreCase))
        {
            Notify(context.T("此 Mod 文件与所选 Horizon 实例的游戏版本不匹配，或未声明兼容版本。",
                "This Mod file does not match the selected Horizon instance or does not declare a compatible game version.",
                "此 Mod 檔案與所選 Horizon 實例的遊戲版本不符，或未宣告相容版本。"), true);
            return;
        }
        if (store.IsModInstalled(project.Id, version.Version, version.File.Sha256, target.GameDir))
        {
            BuildModVersionRows(project);
            return;
        }
        await context.Window.Run(async token =>
        {
            string caption = context.T("正在安装 Horizon Mod……", "Installing Horizon Mod…",
                "正在安裝 Horizon Mod……") + " " + project.Name;
            Notify(caption, kind: HintKind.Blue);
            try
            {
                await WithDownloadProgressAsync(caption, token,
                    progress => store.InstallModAsync(project, version, target.GameDir, progress, token));
                if (modDetailProject == project && modTarget?.Tag == target.Tag)
                    BuildModVersionRows(project);
                Notify(string.Format(CultureInfo.InvariantCulture, context.T("{0} {1} 已安装到 {2}",
                    "{0} {1} installed to {2}", "{0} {1} 已安裝到 {2}"), project.Name, version.Version, target.Name));
            }
            catch (OperationCanceledException)
            {
                Notify(context.T("已取消安装 Horizon Mod。", "Horizon Mod installation canceled.",
                    "已取消安裝 Horizon Mod。"), kind: HintKind.Blue);
            }
            catch (Exception ex)
            {
                Notify(context.T("安装 Horizon Mod 失败：", "Could not install Horizon Mod: ",
                    "安裝 Horizon Mod 失敗：") + ex.Message, true);
            }
        });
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
        if (!await context.WarnAsync(message)) return;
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
