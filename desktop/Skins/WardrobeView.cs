using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Navigation;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.Skins;

// The widget tree follows PCL's PageWardrobe / PageDownloadSkin flow while using
// only Avalonia controls created in code. The active GameAccount is deliberately
// never touched while constructing the page; it is read only inside actions.
internal sealed class WardrobeView
{
    private readonly DesktopContext _context;
    private readonly WardrobeStore _store;
    private readonly LittleSkinClient _littleSkin;
    private readonly MinecraftSkinClient _minecraft;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _token;
    private readonly List<WardrobeSkin> _local = [];
    private readonly Dictionary<string, Button> _capeButtons = [];
    private readonly UniformGrid _localList = new() { Columns = 2 };
    private Border _localDetailHost = new() { IsVisible = false };
    private readonly TextBlock _statusText = new() { Text = "", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _offlineText = new()
    {
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly ComboBox _armsBox = new() { Name = "WardrobeArmModel" };
    private readonly Button _applyModel = new()
    {
        Name = "WardrobeApplyArmModel", MinWidth = 78, Height = 32,
        Margin = new Thickness(10, 0, 0, 0), IsEnabled = false
    };
    private readonly StackPanel _skinsPanel = new();
    private readonly StackPanel _capesPanel = new() { IsVisible = false };
    private readonly TextBox _searchBox = new();
    private readonly ComboBox _sortBox = new();
    private readonly TextBlock _browseStatus = new() { Text = "", TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _browseError = new()
    {
        IsVisible = false,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Left
    };
    private readonly UniformGrid _searchResults = new() { Columns = 2 };
    private readonly TextBlock _pageLabel = new() { Text = "", VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _prevButton = new();
    private readonly Button _nextButton = new();
    private Border _remoteDetailHost = new() { IsVisible = false };
    private readonly Button _refreshCapesButton = new();
    private readonly Button _removeCapeButton = new();
    private readonly TextBlock _capeStatus = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly UniformGrid _capeList = new() { Name = "WardrobeCapeList", Columns = 3, ColumnSpacing = 14, RowSpacing = 14 };
    private readonly TranslateTransform _selection = new();
    private ScrollViewer? _scroll;
    private string? _loadedCapeOwner;
    private CancellationTokenSource? _capeImages;

    private WardrobeSkin? _selectedLocal;
    private Image? _localDetailPreview;
    private TextBox? _localDetailName;
    private ComboBox? _localDetailModel;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _detailCts;
    private MyLoading? _searchLoader;
    private MyCard? _searchLoadingCard;
    private int _searchPage = 1;
    private string _searchKeyword = "";
    private string _searchSort = "likes";
    private bool _searchHasNext;
    private bool _actionBusy;
    private List<MinecraftCapeInfo> _loadedCapes = [];

    public WardrobeView(DesktopContext context, WardrobeStore store,
        LittleSkinClient littleSkin, MinecraftSkinClient minecraft)
    {
        _context = context;
        _token = _lifetime.Token;
        _store = store;
        _littleSkin = littleSkin;
        _minecraft = minecraft;
    }

    private bool _detailOpen;
    private bool _attached;
    private bool _browse;
    private bool _openCapes;
    private LittleSkinPage? _page;
    private Button? _skinTab, _capeTab;

    public Control Build(bool browse = false, bool capes = false)
    {
        _browse = browse;
        _openCapes = capes;
        ConfigureControls();
        var content = new StackPanel { Margin = new Thickness(25), Spacing = 15 };
        if (browse) content.Children.Add(BuildBrowseCard());
        else
        {
            BuildSkinsPanel();
            BuildCapesPanel();
            // A single PageMotion target keeps the toolbar and the list together,
            // including thumbnails that arrive after the transition has begun.
            content.Children.Add(new Border
            {
                Name = "WardrobePage", Background = Brushes.Transparent,
                Child = new Grid { Children = { _skinsPanel, _capesPanel } }
            });
        }
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _scroll = scroll;
        Control root = browse ? scroll : new MainWindow.SplitPage(150,BuildTabs(),scroll,scaleLeft:false,key:"wardrobe")
            { Name = "WardrobeRoot", Tag = this };
        scroll.SizeChanged += (_, e) =>
        {
            int cols = Math.Clamp((int)(e.NewSize.Width / 300), 2, 6);
            _searchResults.Columns = _localList.Columns = cols;
        };
        root.AttachedToVisualTree += (_, _) =>
        {
            if (_token.IsCancellationRequested) return;
            _attached = true;
            _detailOpen = false;
            if (browse)
            {
                _remoteDetailHost.Child = null;
                if (_page == null) _ = SearchAsync();
                else
                {
                    _searchCts?.Dispose();
                    _searchCts = CancellationTokenSource.CreateLinkedTokenSource(_token);
                    RenderSearchPage(_page, _searchCts.Token);
                }
            }
            else
            {
                _selectedLocal = null;
                HideLocalDetail();
                if (!LaunchPolicy.OnlineOnly) UpdateOfflineStatus();
                RefreshLocalFromDisk();
                if (_openCapes)
                {
                    _openCapes = false;
                    ShowTab(true, animate: false);
                }
                else if (_capesPanel.IsVisible && _loadedCapeOwner == _context.Account.Uuid) RenderCapeTiles();
            }
        };
        root.DetachedFromVisualTree += (_, _) =>
        {
            _attached = false;
            _searchCts?.Cancel();
            if (!_detailOpen) Release();
        };
        return root;
    }

    private void Release()
    {
        if (_token.IsCancellationRequested) return;
        _lifetime.Cancel();
        _capeImages?.Dispose();
        _searchCts?.Dispose();
        _searchCts = null;
        _lifetime.Dispose();
    }

    private void Present(string title, Border host)
    {
        _detailOpen = true;
        host.IsVisible = true;
        var detail = new ScrollViewer { Content = host, Padding = new Thickness(25) };
        detail.DetachedFromVisualTree += (_, _) =>
        {
            _detailCts?.Cancel();
            // ShowDetail detaches the parent. A normal back navigation reattaches
            // it immediately. Leaving the section entirely releases this view.
            Dispatcher.UIThread.Post(() => { if (!_attached && _detailOpen) Release(); }, DispatcherPriority.Background);
        };
        _context.ShowDetail(title, detail);
    }

    private static Control SplitPreview(Control preview, StackPanel actions)
    {
        var left = D.Card(preview, new Thickness(12));
        left.Margin = new Thickness(0, 0, 18, 0);
        left.VerticalAlignment = VerticalAlignment.Top;
        var right = D.Card(actions, new Thickness(20));
        right.VerticalAlignment = VerticalAlignment.Top;
        return D.Line("3*,2*", left, right);
    }

    private static Button Tile(Image image, string name)
    {
        image.Height = 225;
        image.Margin = new Thickness(8);
        var panel = new StackPanel { Children = { OwnPreview(image), D.Caption(name, 14) } };
        var card = D.Card(panel, new Thickness(12));
        var button = D.Surface(card, () => { });
        button.Margin = new Thickness(6);
        return button;
    }

    private void ConfigureControls()
    {
        _searchBox.PlaceholderText = T("搜索皮肤名称", "Search skin names", "搜尋皮膚名稱");
        _searchBox.MinWidth = 0;
        _searchBox.Height = 28;
        _searchBox.MinHeight = 28;
        _searchBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        _searchBox.Margin = new Thickness(0);
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            SearchFromControls();
        };

        _sortBox.ItemsSource = new[]
        {
            T("收藏最多", "Most liked", "收藏最多"),
            T("最新上传", "Newest", "最新上傳")
        };
        _sortBox.SelectedIndex = 0;
        _sortBox.Height = 28;
        _sortBox.MinHeight = 28;
        _sortBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        _sortBox.Margin = new Thickness(0);
        _browseError.Classes.Add("flat");
        _browseError.Click += (_, _) => _ = SearchAsync();

        _armsBox.ItemsSource = new[]
        {
            T("按皮肤模型", "Use skin model", "依皮膚模型"),
            T("粗手臂（Steve）", "Wide arms (Steve)", "粗手臂（Steve）"),
            T("细手臂（Alex）", "Narrow arms (Alex)", "細手臂（Alex）")
        };
        _armsBox.SelectedIndex = 0;
        _armsBox.MinWidth = 0;
        _armsBox.SelectionChanged += (_, _) =>
        {
            UpdateModelButton();
            if (_armsBox.SelectedIndex < 0)
                return;
            RenderLocalList();
            UpdateLocalDetailPreview();
        };

        _pageLabel.Margin = new Thickness(6, 0, 6, 0);
        _prevButton.Content = T("上一页", "Previous", "上一頁");
        _prevButton.IsEnabled = false;
        _prevButton.Margin = new Thickness(0, 0, 8, 6);
        _prevButton.Click += (_, _) =>
        {
            if (_searchPage <= 1)
                return;
            _searchPage--;
            _ = SearchAsync();
        };
        _nextButton.Content = T("下一页", "Next", "下一頁");
        _nextButton.IsEnabled = false;
        _nextButton.Margin = new Thickness(8, 0, 0, 6);
        _nextButton.Click += (_, _) =>
        {
            if (!_searchHasNext)
                return;
            _searchPage++;
            _ = SearchAsync();
        };

        _refreshCapesButton.Content = T("刷新披风", "Refresh capes", "重新整理披風");
        _refreshCapesButton.Click += async (_, _) => await LoadCapesAsync();
        _removeCapeButton.Content = T("取下披风", "Remove cape", "取下披風");
        _removeCapeButton.IsEnabled = false;
        _removeCapeButton.Click += async (_, _) => await RemoveCapeAsync();
    }

    private Control BuildTabs()
    {
        var panel = new StackPanel();
        Button Tab(string label, string path, bool cape)
        {
            var icon = D.Glyph(path, 16, 17);
            var caption = D.Caption(label, 14);
            var row = D.Line("38,*", icon, caption);
            row.Margin = new Thickness(5, 0);
            var button = D.Surface(row, () => ShowTab(cape));
            button.Name = cape ? "WardrobeCapes" : "WardrobeSkins";
            icon[!Avalonia.Controls.Shapes.Shape.StrokeProperty] = button[!Button.ForegroundProperty];
            Avalonia.Automation.AutomationProperties.SetName(button,label);
            MainWindow.OnSidebarMode(button,compact =>
            {
                caption.IsVisible = !compact;
                row.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
                ToolTip.SetTip(button,compact ? label : null);
            });
            button.Classes.Add("side");
            button.Height = 36;
            panel.Children.Add(button);
            return button;
        }
        _skinTab = Tab(T("皮肤", "Skins", "皮膚"), "M8,1 L16,1 16,9 8,9 Z M4,10 L20,10 20,22 14,22 14,17 10,17 10,22 4,22 Z", false);
        _capeTab = Tab(T("披风", "Capes", "披風"), "M7,2 L17,2 22,22 2,22 Z M8,4 L5,20 19,20 16,4 Z", true);
        _skinTab.Classes.Add("current");
        var marker = new Border
        {
            Name = "WardrobeSelection", Width = 4, Height = 24, CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0), IsHitTestVisible = false, RenderTransform = _selection
        };
        marker.Bind(Border.BackgroundProperty, new DynamicResourceExtension("JimmBlue"));
        // Follow the inner edge of the floating sidebar even in compact mode.
        var inset = _context.Settings.RoundedLayout ? 8 : 0;
        return new Grid { Margin = new Thickness(inset, 0), Children = { panel, marker } };
    }

    private void BuildSkinsPanel()
    {
        _skinsPanel.Spacing = 15;
        var settings = new StackPanel { Spacing = 10 };
        settings.Children.Add(Heading(T("皮肤设置", "Skin settings", "皮膚設定")));
        _armsBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        _armsBox.Height = 32;
        _applyModel.Content = T("应用", "Apply", "套用");
        ToolTip.SetTip(_applyModel, T("将手臂模型应用到当前皮肤", "Change the arm model of your current skin", "將手臂模型套用到目前的皮膚"));
        _applyModel.Click += async (_, _) => await ApplyArmModelAsync();
        var model = D.Line("Auto,*,Auto", D.Caption(T("手臂模型    ", "Arm model    ", "手臂模型    ")), _armsBox, _applyModel);
        model.Margin = new Thickness(10, 2, 10, 2);
        settings.Children.Add(model);
        var actions = new WrapPanel { Margin = new Thickness(10, 0) };
        var import = MakeButton("添加皮肤", "Add skin", "新增皮膚");
        import.MinWidth = 140;
        import.Classes.Add("primary");
        import.Click += async (_, _) => await ImportSkinAsync(import);
        var open = MakeButton("打开文件目录", "Open folder", "開啟檔案目錄");
        open.MinWidth = 145;
        open.Click += (_, _) => OpenFolder(_store.Folder);
        var refresh = MakeButton("刷新", "Refresh", "重新整理");
        refresh.MinWidth = 85;
        refresh.Click += (_, _) => RefreshLocalFromDisk();
        actions.Children.Add(import);
        actions.Children.Add(open);
        actions.Children.Add(refresh);
        settings.Children.Add(actions);
        if (!LaunchPolicy.OnlineOnly)
        {
            var clear = MakeButton("清除离线皮肤", "Clear offline skin", "清除離線皮膚");
            clear.Click += (_, _) => ClearOfflineSkin();
            var offline = D.Line("*,Auto", _offlineText, clear);
            offline.IsVisible = !string.IsNullOrWhiteSpace(_context.OfflineSkinPath);
            settings.Children.Add(offline);
        }
        _statusText.IsVisible = false;
        _statusText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) _statusText.IsVisible = !string.IsNullOrEmpty(_statusText.Text);
        };
        settings.Children.Add(_statusText);
        _skinsPanel.Children.Add(D.Card(settings));
        _skinsPanel.Children.Add(_localList);
    }

    private Control BuildBrowseCard()
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(Heading(T("搜索皮肤", "Search skins", "搜尋皮膚")));
        var source = new ComboBox { ItemsSource = new[] { "LittleSkin" }, SelectedIndex = 0, Height = 28, MinHeight = 28, HorizontalAlignment = HorizontalAlignment.Stretch };
        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,2*,20,Auto,*"),
            RowDefinitions = new RowDefinitions("28,10,28"), Margin = new Thickness(10, 2, 10, 0) };
        void Add(Control control, int col, int row)
        {
            if (control is TextBlock) control.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(control, col);
            Grid.SetRow(control, row);
            filters.Children.Add(control);
        }
        Add(D.Caption(T("名称", "Name", "名稱")), 0, 0);
        Add(_searchBox, 1, 0);
        Add(D.Caption(T("来源", "Source", "來源")), 3, 0);
        Add(source, 4, 0);
        Add(D.Caption(T("排序", "Sort", "排序")), 0, 2);
        Add(_sortBox, 1, 2);
        stack.Children.Add(filters);
        var search = MakeButton("搜索", "Search", "搜尋");
        search.Classes.Add("primary");
        search.Click += (_, _) => SearchFromControls();
        var reset = MakeButton("重置条件", "Reset filters", "重設條件");
        reset.Click += (_, _) =>
        {
            _searchBox.Text = "";
            _sortBox.SelectedIndex = 0;
            SearchFromControls();
        };
        search.MinWidth = reset.MinWidth = 140;
        search.Width = reset.Width = 140;
        search.Height = reset.Height = 35;
        var actions = new WrapPanel { Margin = new Thickness(10, 0, 10, 2), Children = { search, reset } };
        stack.Children.Add(actions);
        var paging = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _prevButton, _pageLabel, _nextButton } };
        var loader = new MyLoading
        {
            Text = T("正在加载皮肤……", "Loading skins…", "正在載入皮膚……"),
            Running = false
        };
        var loadingCard = loader.CreateCard();
        loadingCard.IsVisible = false;
        _searchLoader = loader;
        _searchLoadingCard = loadingCard;
        return new StackPanel { Spacing = 15, Children = { D.Card(stack), loadingCard, _browseStatus, _browseError, _searchResults, paging } };
    }

    private void SetSearchLoading(bool loading)
    {
        if (_searchLoader is not null)
            _searchLoader.Running = loading;
        if (_searchLoadingCard is not null)
            _searchLoadingCard.IsVisible = loading;
    }

    private void ShowBrowseMessage(string message)
    {
        _browseError.Content = null;
        _browseError.IsVisible = false;
        _browseStatus.Text = message;
        _browseStatus.IsVisible = message.Length > 0;
    }

    private void ShowBrowseError(string message)
    {
        _browseStatus.Text = "";
        _browseStatus.IsVisible = false;
        _browseError.Content = ErrorText(message);
        _browseError.IsVisible = true;
    }

    private void BuildCapesPanel()
    {
        _capesPanel.Spacing = 14;
        var card = Card();
        card.Name = "WardrobeCapeHeader";
        var stack = new StackPanel { Spacing = 10 };
        var title = Heading(T("披风", "Capes", "披風"));
        title.VerticalAlignment = VerticalAlignment.Center;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { _refreshCapesButton, _removeCapeButton } };
        stack.Children.Add(D.Line("*,Auto", title, buttons));
        _capeStatus.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) _capeStatus.IsVisible = !string.IsNullOrEmpty(_capeStatus.Text);
        };
        stack.Children.Add(_capeStatus);
        card.Child = stack;
        _capeList.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
                _capeList.Columns = Math.Clamp((int)((e.NewSize.Width + _capeList.ColumnSpacing) /
                    (184 + _capeList.ColumnSpacing)), 1, 8);
        };
        _capesPanel.Children.Add(card);
        _capesPanel.Children.Add(_capeList);
    }

    internal static bool TrySelectTab(Control? root, bool capes)
    {
        if (root?.Tag is not WardrobeView view || !view._attached) return false;
        view.ShowTab(capes);
        return true;
    }

    private void ShowTab(bool capes, bool animate = true)
    {
        if (_capesPanel.IsVisible == capes || _scroll == null) return;
        animate &= _context.Settings.Animations;
        PageMotion.Reset(_scroll);
        _skinTab?.Classes.Set("current", !capes);
        _capeTab?.Classes.Set("current", capes);
        if (animate)
            _selection.Transitions ??= [new DoubleTransition { Property = TranslateTransform.YProperty,
                Duration = TimeSpan.FromMilliseconds(210), Easing = new CubicEaseOut() }];
        else _selection.Transitions = null;
        _selection.Y = capes ? _skinTab!.Height : 0;
        _skinsPanel.IsVisible = !capes;
        _capesPanel.IsVisible = capes;
        _scroll.Offset = default;
        LoadVisibleCapes();
        if (animate) PageMotion.Enter(_scroll, sidebar: false);
    }

    private void LoadVisibleCapes()
    {
        if (!_attached || !_capesPanel.IsVisible || (_loadedCapeOwner != null && _loadedCapeOwner == _context.Account.Uuid)) return;
        if (_actionBusy)
            SetCapeStatus(T("正在读取披风……", "Loading capes…", "正在讀取披風……"));
        else
            _ = LoadCapesAsync();
    }

    private string T(string zh, string en, string tw) => _context.T(zh, en, tw);

    private static MyCard Card() => new() { Padding = new Thickness(15) };

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 14,
        FontWeight = FontWeight.SemiBold
    };

    private Button MakeButton(string zh, string en, string tw) =>
        MakeButtonWithText(T(zh, en, tw));

    private static Button MakeButtonWithText(string text) => new()
    {
        Content = text, MinHeight = 35,
        Margin = new Thickness(0, 0, 10, 6)
    };

    private static Image OwnPreview(Image image)
    {
        image.DetachedFromVisualTree += (_, _) =>
        {
            var old = image.Source as IDisposable;
            image.Source = null;
            old?.Dispose();
        };
        return image;
    }

    private void OnUi(Action action)
    {
        if (_token.IsCancellationRequested) return;
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(() => { if (!_token.IsCancellationRequested) action(); });
    }

    private void Report(string message, Action<string>? detailStatus = null, HintKind kind = HintKind.Blue)
    {
        OnUi(() =>
        {
            if (detailStatus is not null)
                detailStatus(message);
            else
                _statusText.Text = message;
            _context.Status(message, kind);
        });
    }

    // Skin uploads notify the avatar through DesktopContext.SkinChanged. Never
    // navigate/recreate this view to update appearance: it owns tab and scroll.
    private void Applied(string message, Action<string>? detailStatus = null, HintKind kind = HintKind.Green) => OnUi(() =>
    {
        _statusText.Text = "";
        _capeStatus.Text = "";
        detailStatus?.Invoke("");
        _context.Status(message, kind);
    });

    private void UpdateCapeSelection()
    {
        foreach (var cape in _loadedCapes)
            if (_capeButtons.TryGetValue(cape.Id, out var button))
            {
                button.Content = cape.IsActive ? T("正在使用", "Equipped", "正在使用")
                    : T("装备披风", "Equip cape", "裝備披風");
                button.IsEnabled = !cape.IsActive;
            }
        _removeCapeButton.IsEnabled = _loadedCapes.Any(cape => cape.IsActive);
    }

    private void SetCapeStatus(string message) =>
        OnUi(() => _capeStatus.Text = message);

    private string OfflineStatusText()
    {
        string path = _context.OfflineSkinPath ?? "";
        if (string.IsNullOrWhiteSpace(path))
            return T("离线皮肤：未设置", "Offline skin: not set", "離線皮膚：未設定");
        return string.Format(T("离线皮肤：{0}", "Offline skin: {0}", "離線皮膚：{0}"), path);
    }

    private void UpdateOfflineStatus() =>
        OnUi(() => _offlineText.Text = OfflineStatusText());

    private void ClearOfflineSkin()
    {
        if (string.IsNullOrWhiteSpace(_context.OfflineSkinPath))
            return;
        _context.OfflineSkinPath = "";
        UpdateOfflineStatus();
        Applied(T("已清除离线皮肤", "Offline skin cleared", "已清除離線皮膚"));
    }

    private void RefreshLocalFromDisk()
    {
        if (_browse || _detailOpen) return;
        List<WardrobeSkin> items;
        try
        {
            items = _store.List();
        }
        catch
        {
            items = [];
        }
        _local.Clear();
        _local.AddRange(items);
        RenderLocalList();
    }

    private void RenderLocalList()
    {
        if (_browse || _detailOpen) return;
        _localList.Children.Clear();
        if (_local.Count == 0)
        {
            _localList.Children.Add(new TextBlock
            {
                Text = T("衣柜里还没有皮肤", "Your wardrobe is empty", "衣櫃裡還沒有皮膚"),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        foreach (WardrobeSkin item in _local)
        {
            var preview = new Image
            {
                Height = 170,
                Stretch = Stretch.Uniform,
                Source = TryRender(item, GetPreviewSlim(item))
            };
            var button = Tile(preview, item.Name);
            ToolTip.SetTip(button, ModelLabel(item.Slim));
            button.Click += (_, _) => ShowLocalDetail(item);
            _localList.Children.Add(button);
        }
    }

    private void ShowLocalDetail(WardrobeSkin item)
    {
        _selectedLocal = item;
        _localDetailHost = new Border();
        var stack = new StackPanel { Spacing = 9 };
        var title = new TextBlock { Text = item.Name, FontSize = 22, TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(title);
        var preview = OwnPreview(new Image { Height = 365, Stretch = Stretch.Uniform });
        _localDetailPreview = preview;
        var name = new TextBox { Text = item.Name, MaxLength = 80, MinHeight = 32 };
        _localDetailName = name;
        stack.Children.Add(name);
        var rename = MakeButton("重命名", "Rename", "重新命名");
        rename.Click += (_, _) => { RenameSelectedLocal(); title.Text = item.Name; };
        var folder = MakeButton("打开文件目录", "Open folder", "開啟檔案目錄");
        folder.Click += (_, _) => OpenFolder(Path.GetDirectoryName(item.File) ?? _store.Folder);
        var apply = MakeButton("更换皮肤", "Apply skin", "更換皮膚");
        apply.Classes.Add("primary");
        apply.IsEnabled = !item.IsHd;
        apply.Click += async (_, _) => await ApplyLocalSkinAsync(item, apply);
        foreach (var btn in new[] { rename, folder, apply })
        {
            btn.Margin = new Thickness(0);
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            stack.Children.Add(btn);
        }
        var model = new ComboBox
        {
            ItemsSource = new[] { T("经典（粗手臂）", "Classic (wide arms)", "經典（粗手臂）"),
                T("纤细（细手臂）", "Slim (narrow arms)", "纖細（細手臂）") },
            SelectedIndex = item.Slim ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _localDetailModel = model;
        model.SelectionChanged += (_, _) => ChangeSelectedLocalModel();
        var actions = new StackPanel { Spacing = 8, Children = { model } };
        if (!LaunchPolicy.OnlineOnly)
        {
            var offline = MakeButton("设为离线皮肤", "Use offline", "設為離線皮膚");
            offline.IsEnabled = !item.IsHd;
            offline.Click += (_, _) => SetOfflineFromLocal(item);
            actions.Children.Add(offline);
        }
        var delete = MakeButton("从衣柜删除", "Remove from wardrobe", "從衣櫃刪除");
        delete.Click += async (_, _) => await DeleteLocalAsync(item);
        actions.Children.Add(delete);
        var options = new Expander { Header = T("更多操作", "More actions", "更多操作"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Content = actions };
        stack.Children.Add(options);
        if (item.IsHd) stack.Children.Add(ErrorText(T("高清皮肤无法应用到 Java 版账号。",
            "HD skins cannot be applied to Java accounts.", "高畫質皮膚無法套用至 Java 版帳號。")));
        _localDetailHost.Child = SplitPreview(preview, stack);
        UpdateLocalDetailPreview();
        Present(item.Name, _localDetailHost);
    }

    private void HideLocalDetail()
    {
        _localDetailHost.IsVisible = false;
        _localDetailHost.Child = null;
        _localDetailPreview = null;
        _localDetailName = null;
        _localDetailModel = null;
    }

    private void UpdateLocalDetailPreview()
    {
        if (_localDetailPreview is null || _selectedLocal is null)
            return;
        var old = _localDetailPreview.Source as IDisposable;
        _localDetailPreview.Source = TryRender(_selectedLocal, GetPreviewSlim(_selectedLocal));
        old?.Dispose();
    }

    private bool GetPreviewSlim(WardrobeSkin item) => _armsBox.SelectedIndex switch
    {
        1 => false,
        2 => true,
        _ => item.Slim
    };

    private static WriteableBitmap? TryRender(WardrobeSkin item, bool slim)
    {
        try
        {
            return SkinImage.RenderPreview(item.Texture, slim);
        }
        catch
        {
            return null;
        }
    }

    private string ModelLabel(bool slim) => slim
        ? T("纤细（Alex）", "Slim (Alex)", "纖細（Alex）")
        : T("经典（Steve）", "Classic (Steve)", "經典（Steve）");

    private void RenameSelectedLocal()
    {
        if (_selectedLocal is null || _localDetailName is null)
            return;
        string name = (_localDetailName.Text ?? "").Trim();
        if (name.Length == 0)
        {
            Report(T("皮肤名称不能为空", "Skin name cannot be empty", "皮膚名稱不能為空"), kind: HintKind.Red);
            return;
        }
        try
        {
            if (name.Length > 80)
                name = name[..80].Trim();
            _store.Rename(_selectedLocal.File, name, _selectedLocal.Slim);
            _selectedLocal.Name = name;
            _localDetailName.Text = name;
            RenderLocalList();
            Report(T("皮肤名称已保存", "Skin name saved", "皮膚名稱已儲存"), kind: HintKind.Green);
        }
        catch
        {
            Report(T("无法保存皮肤名称", "Unable to save the skin name", "無法儲存皮膚名稱"), kind: HintKind.Red);
        }
    }

    private void ChangeSelectedLocalModel()
    {
        if (_selectedLocal is null || _localDetailModel is null || _localDetailModel.SelectedIndex < 0)
            return;
        bool slim = _localDetailModel.SelectedIndex == 1;
        if (slim == _selectedLocal.Slim)
            return;
        try
        {
            _store.Rename(_selectedLocal.File, _selectedLocal.Name, slim);
            _selectedLocal.Slim = slim;
            RenderLocalList();
            UpdateLocalDetailPreview();
            Report(T("皮肤模型已保存", "Skin model saved", "皮膚模型已儲存"), kind: HintKind.Green);
        }
        catch
        {
            Report(T("无法保存皮肤模型", "Unable to save the skin model", "無法儲存皮膚模型"), kind: HintKind.Red);
        }
    }

    private async Task ImportSkinAsync(Button button)
    {
        if (_actionBusy)
            return;
        bool wasEnabled = button.IsEnabled;
        _actionBusy = true;
        button.IsEnabled = false;
        try
        {
            string? path = await _context.ChooseFileAsync();
            if (string.IsNullOrWhiteSpace(path))
                return;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= 0 || info.Length > SkinImage.MaxFileBytes)
                throw new InvalidDataException("Invalid skin file.");
            byte[] bytes = await File.ReadAllBytesAsync(path, _token);
            var texture = SkinImage.Decode(bytes);
            if (!SkinImage.IsWardrobeLayout(texture))
                throw new InvalidDataException("Unexpected skin layout.");
            bool slim = _armsBox.SelectedIndex == 2;
            string name = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(name))
                name = T("皮肤", "Skin", "皮膚");
            _store.Save(bytes, name, slim);
            RefreshLocalFromDisk();
            Report(T("皮肤已添加到衣柜", "Skin added to wardrobe", "皮膚已加入衣櫃"), kind: HintKind.Green);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            Report(T("无法添加皮肤，请选择有效的 Minecraft 皮肤 PNG",
                "Unable to add the skin. Choose a valid Minecraft skin PNG.",
                "無法加入皮膚，請選擇有效的 Minecraft 皮膚 PNG"));
        }
        finally
        {
            _actionBusy = false;
            button.IsEnabled = wasEnabled;
        }
    }

    private void SetOfflineFromLocal(WardrobeSkin item)
    {
        if (_actionBusy)
            return;
        if (item.IsHd || !SkinImage.IsJavaSkin(item.Texture))
        {
            Report(T("高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号",
                "HD skins can be downloaded but cannot be applied to a Minecraft Java account",
                "高畫質皮膚可以下載，但無法直接套用到 Minecraft Java 帳號"));
            return;
        }
        try
        {
            _context.OfflineSkinPath = Path.GetFullPath(item.File);
            UpdateOfflineStatus();
            Applied(T("已设为离线皮肤", "Set as offline skin", "已設為離線皮膚"));
        }
        catch
        {
            Report(T("无法设置离线皮肤", "Unable to set the offline skin", "無法設定離線皮膚"));
        }
    }

    private bool StillSelected(GameAccount account)
    {
        var current = _context.Account;
        return MinecraftSkinClient.IsMicrosoftAccount(current) &&
            string.Equals(MinecraftSkinClient.NormalizeUuid(current.Uuid), MinecraftSkinClient.NormalizeUuid(account.Uuid),
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(current.AccessToken, account.AccessToken, StringComparison.Ordinal);
    }

    private void UpdateModelButton() => _applyModel.IsEnabled = !_actionBusy && _armsBox.SelectedIndex is 1 or 2;

    private async Task ApplyArmModelAsync()
    {
        if (_actionBusy || _armsBox.SelectedIndex is not (1 or 2) || _armsBox.SelectedItem is not string model) return;
        bool slim = _armsBox.SelectedIndex == 2;
        _actionBusy = true;
        _applyModel.IsEnabled = _armsBox.IsEnabled = false;
        try
        {
            var account = await ResolveMicrosoftAsync(message => Report(message));
            if (account == null) return;
            bool changed = await _minecraft.ApplyCurrentModelAsync(slim, account.AccessToken, account.Uuid,
                _token, () => StillSelected(account));
            if (!StillSelected(account)) return;
            if (changed)
                Applied(string.Format(T("已切换为{0}", "Switched to {0}", "已切換為{0}"), model));
            else
                Applied(string.Format(T("当前已是{0}", "Already using {0}", "目前已是{0}"), model), kind: HintKind.Blue);
        }
        catch (SkinSyncException)
        {
            Report(T("刚更换的皮肤还在同步，请稍后重试", "Your new skin is still syncing. Try again shortly.",
                "剛更換的皮膚還在同步，請稍後重試"));
        }
        catch (NoActiveSkinException)
        {
            Report(T("当前账号没有可修改的皮肤，请先更换皮肤", "Equip a skin before changing the arm model.",
                "目前帳號沒有可修改的皮膚，請先更換皮膚"));
        }
        catch (UnauthorizedAccessException)
        {
            Report(T("账号已切换或登录已过期，请检查后重试", "Your account changed or sign-in expired. Check your account and retry.",
                "帳號已切換或登入已過期，請檢查後重試"));
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        catch
        {
            Report(T("未能确认手臂模型已更改，请检查网络和当前皮肤后重试",
                "Could not confirm the arm model change. Check your connection and current skin before retrying.",
                "無法確認手臂模型已變更，請檢查網路和目前皮膚後重試"), kind: HintKind.Red);
        }
        finally
        {
            _actionBusy = false;
            _armsBox.IsEnabled = true;
            UpdateModelButton();
            LoadVisibleCapes();
        }
    }

    private async Task ApplyLocalSkinAsync(WardrobeSkin item, Button button)
    {
        if (_actionBusy)
            return;
        if (item.IsHd)
        {
            Report(T("高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号",
                "HD skins can be downloaded but cannot be applied to a Minecraft Java account",
                "高畫質皮膚可以下載，但無法直接套用到 Minecraft Java 帳號"));
            return;
        }
        bool wasEnabled = button.IsEnabled;
        _actionBusy = true;
        button.IsEnabled = false;
        try
        {
            byte[] png;
            try
            {
                png = await WardrobeStore.ReadPngAsync(item.File, _token);
            }
            catch
            {
                Report(T("无法读取皮肤，请检查 PNG 格式",
                    "Unable to read the skin. Check the PNG file.",
                    "無法讀取皮膚，請檢查 PNG 格式"));
                return;
            }
            await ApplySkinCoreAsync(png, GetPreviewSlim(item), "wardrobe",
                item.File, item.Name, null);
        }
        finally
        {
            _actionBusy = false;
            button.IsEnabled = wasEnabled;
        }
    }

    private async Task<bool> ApplySkinCoreAsync(byte[] png, bool slim, string source,
        string? localPath, string displayName, Action<string>? detailStatus)
    {
        try
        {
            var texture = SkinImage.Decode(png);
            if (!SkinImage.IsJavaSkin(texture))
                throw new InvalidDataException("Skin is not a Java skin.");
        }
        catch
        {
            Report(T("高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号",
                "HD skins can be downloaded but cannot be applied to a Minecraft Java account",
                "高畫質皮膚可以下載，但無法直接套用到 Minecraft Java 帳號"), detailStatus);
            return false;
        }

        if (_lifetime.IsCancellationRequested) return false;
        var selected = _context.Account;
        if (!LaunchPolicy.OnlineOnly && selected.Type == "legacy" && string.IsNullOrEmpty(selected.AuthServer))
        {
            try
            {
                string target = localPath is not null
                    ? Path.GetFullPath(localPath)
                    : Path.GetFullPath(_store.Save(png, displayName, slim));
                _context.OfflineSkinPath = target;
                UpdateOfflineStatus();
                Applied(T("已设为离线皮肤", "Set as offline skin", "已設為離線皮膚"), detailStatus);
                return true;
            }
            catch
            {
                Report(T("无法设置离线皮肤", "Unable to set the offline skin", "無法設定離線皮膚"), detailStatus);
                return false;
            }
        }

        var account = await ResolveMicrosoftAsync(message => Report(message, detailStatus));
        if (account == null) return false;
        string token = account.AccessToken;
        string uuid = account.Uuid;
        string accountName = account.Name;

        bool confirmed;
        try
        {
            confirmed = await _context.ConfirmAsync(string.Format(
                T("确定要将皮肤应用到微软账号 {0} 吗？当前皮肤会先备份。",
                    "Apply this skin to Microsoft account {0}? Your current skin will be backed up first.",
                    "確定要將皮膚套用到 Microsoft 帳號 {0} 嗎？目前皮膚會先備份。"), accountName));
        }
        catch
        {
            confirmed = false;
        }
        if (!confirmed)
            return false;

        OnUi(() => detailStatus?.Invoke(T("正在备份旧皮肤并应用新皮肤……",
            "Backing up the current skin and applying the new one…",
            "正在備份舊皮膚並套用新皮膚……")));
        string expectedUuid = uuid;
        try
        {
            await _minecraft.ApplySkinAsync(png, slim, token, expectedUuid, source,
                _token, () => StillSelected(account));
            Applied(T("皮肤已应用，旧皮肤已备份至衣柜的 skins 文件夹",
                "Skin applied. The previous skin was backed up to the wardrobe skins folder.",
                "皮膚已套用，舊皮膚已備份至衣櫃的 skins 資料夾"), detailStatus);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            Report(T("登录已过期，请重新登录微软账号后重试",
                "Sign-in expired. Sign in to your Microsoft account again and retry.",
                "登入已過期，請重新登入 Microsoft 帳號後重試"), detailStatus);
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch
        {
            Report(T("应用未完成，请检查网络和备份目录；若请求中断，请先检查当前皮肤再重试",
                "Apply did not finish. Check your connection and the backup folder; if the request was interrupted, check your current skin before retrying.",
                "套用未完成，請檢查網路和備份目錄；若請求中斷，請先檢查目前皮膚再重試"), detailStatus);
            return false;
        }
    }

    private async Task DeleteLocalAsync(WardrobeSkin item)
    {
        if (_actionBusy)
            return;
        _actionBusy = true;
        try
        {
            bool confirmed = await _context.WarnAsync(string.Format(
                T("确定要从衣柜删除“{0}”吗？",
                    "Delete “{0}” from your wardrobe?",
                    "確定要從衣櫃刪除「{0}」嗎？"), item.Name));
            if (!confirmed)
                return;
            string path = Path.GetFullPath(item.File);
            if (SamePath(_context.OfflineSkinPath ?? "", path))
            {
                _context.OfflineSkinPath = "";
                UpdateOfflineStatus();
            }
            _store.Delete(item);
            if (_selectedLocal is not null && SamePath(_selectedLocal.File, path))
                _selectedLocal = null;
            _context.Back();
            Report(T("皮肤已从衣柜删除", "Skin deleted from wardrobe", "皮膚已從衣櫃刪除"));
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            Report(T("无法删除皮肤", "Unable to delete the skin", "無法刪除皮膚"));
        }
        finally
        {
            _actionBusy = false;
        }
    }

    private void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch
        {
            Report(T("无法打开文件夹", "Unable to open the folder", "無法開啟資料夾"));
        }
    }

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            Report(T("无法打开网址", "Unable to open the link", "無法開啟網址"));
        }
    }

    private void SearchFromControls()
    {
        _searchKeyword = (_searchBox.Text ?? "").Trim();
        _searchSort = _sortBox.SelectedIndex == 1 ? "time" : "likes";
        _searchPage = 1;
        _ = SearchAsync();
    }

    private async Task SearchAsync()
    {
        if (_token.IsCancellationRequested) return;
        _page = null;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_token);
        _searchCts = cts;
        CancellationToken ct = cts.Token;
        OnUi(() =>
        {
            ShowBrowseMessage("");
            SetSearchLoading(true);
            _searchResults.Children.Clear();
            _prevButton.IsEnabled = false;
            _nextButton.IsEnabled = false;
        });
        try
        {
            LittleSkinPage result = await _littleSkin.SearchAsync(_searchKeyword, _searchSort, _searchPage, ct);
            if (ct.IsCancellationRequested)
                return;
            OnUi(() => RenderSearchPage(result, ct));
        }
        catch (OperationCanceledException)
        {
            if (!ct.IsCancellationRequested)
                OnUi(() =>
                {
                    SetSearchLoading(false);
                    ShowBrowseError(T("连接超时，请重试", "Connection timed out. Please try again.", "連線逾時，請重試"));
                });
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                OnUi(() =>
                {
                    SetSearchLoading(false);
                    ShowBrowseError(T("无法加载皮肤，请检查网络后重试",
                        "Unable to load skins. Check your connection and try again.",
                        "無法載入皮膚，請檢查網路後重試"));
                    _prevButton.IsEnabled = _searchPage > 1;
                });
            }
        }
    }

    private void RenderSearchPage(LittleSkinPage page, CancellationToken ct)
    {
        _page = page;
        _searchHasNext = page.HasNext;
        SetSearchLoading(false);
        _pageLabel.Text = _searchPage.ToString(CultureInfo.InvariantCulture);
        _prevButton.IsEnabled = _searchPage > 1;
        _nextButton.IsEnabled = page.HasNext;
        ShowBrowseMessage(page.Entries.Count == 0
            ? T("没有找到皮肤，试试其他名称吧", "No skins found. Try another name.", "找不到皮膚，試試其他名稱吧")
            : "");
        _searchResults.Children.Clear();
        foreach (LittleSkinEntry entry in page.Entries)
        {
            var image = new Image { Height = 170, Stretch = Stretch.Uniform };
            var button = Tile(image, entry.Name);
            ToolTip.SetTip(button, $"{entry.Author}  ·  {entry.Likes:N0}  ·  {ModelLabel(entry.IsSlim)}");
            button.Click += async (_, _) => await OpenRemoteDetailAsync(entry);
            _searchResults.Children.Add(button);
            _ = LoadSearchImageAsync(image, entry.Id, ct);
        }
    }

    private async Task LoadSearchImageAsync(Image target, int id, CancellationToken ct)
    {
        try
        {
            byte[] data = await _littleSkin.ImageBytesAsync(id, false, ct);
            SkinTexture? texture = await DecodeAsync(data, ct);
            if (texture is null)
            {
                OnUi(() =>
                {
                    if (!ct.IsCancellationRequested)
                        ToolTip.SetTip(target, T("预览图加载失败，点击查看详情",
                            "Preview failed to load. Click to view details.",
                            "預覽圖載入失敗，點擊檢視詳情"));
                });
                return;
            }
            OnUi(() =>
            {
                if (ct.IsCancellationRequested)
                    return;
                try
                {
                    new MainWindow.ImageEntrance().Show(target, SkinImage.CreateBitmap(texture, premultiplied: false), 18);
                }
                catch
                {
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            OnUi(() =>
            {
                if (!ct.IsCancellationRequested)
                    ToolTip.SetTip(target, T("预览图加载失败，点击查看详情",
                        "Preview failed to load. Click to view details.",
                        "預覽圖載入失敗，點擊檢視詳情"));
            });
        }
    }

    private static async Task<SkinTexture?> DecodeAsync(byte[]? bytes, CancellationToken ct)
    {
        if (bytes is null)
            return null;
        try
        {
            return await Task.Run(() => SkinImage.Decode(bytes), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<byte[]?> TryDetailImageAsync(int id, bool avatar, CancellationToken ct)
    {
        try
        {
            return await _littleSkin.ImageBytesAsync(id, avatar, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private async Task OpenRemoteDetailAsync(LittleSkinEntry entry, bool present = true)
    {
        _detailCts?.Cancel();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_token);
        _detailCts = cts;
        CancellationToken ct = cts.Token;
        if (present)
        {
            _remoteDetailHost = new Border();
            Present(entry.Name, _remoteDetailHost);
        }
        var host = _remoteDetailHost;
        var loader = new MyLoading
        {
            Text = T("正在加载皮肤详情……", "Loading skin details…", "正在載入皮膚詳情……"),
            Running = false
        };
        var loadingCard = loader.CreateCard();
        loadingCard.IsVisible = true;
        host.Child = loadingCard;
        loader.Running = true;
        try
        {
            LittleSkinEntry details = await _littleSkin.DetailsAsync(entry, ct);
            ct.ThrowIfCancellationRequested();
            // Both requests share LittleSkinClient's image limit and the page
            // lifetime. Decode one at a time to bound peak PNG working memory.
            var images = await Task.WhenAll(
                TryDetailImageAsync(details.Id, false, ct),
                TryDetailImageAsync(details.AuthorId, true, ct));
            ct.ThrowIfCancellationRequested();
            SkinTexture? preview = await DecodeAsync(images[0], ct);
            SkinTexture? avatar = await DecodeAsync(images[1], ct);
            OnUi(() =>
            {
                if (!ct.IsCancellationRequested)
                {
                    loader.Running = false;
                    loadingCard.IsVisible = false;
                    host.Child = BuildRemoteDetail(details, preview, avatar);
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidDataException)
        {
            OnUi(() =>
            {
                if (!ct.IsCancellationRequested)
                {
                    loader.Running = false;
                    loadingCard.IsVisible = false;
                    host.Child = ErrorRetry(T("该皮肤不可用", "This skin is unavailable", "此皮膚無法使用"),
                        () => _ = OpenRemoteDetailAsync(entry, false));
                }
            });
        }
        catch
        {
            OnUi(() =>
            {
                if (!ct.IsCancellationRequested)
                {
                    loader.Running = false;
                    loadingCard.IsVisible = false;
                    host.Child = ErrorRetry(T(
                        "无法加载皮肤详情，请检查网络后重试",
                        "Unable to load skin details. Check your connection and try again.",
                        "無法載入皮膚詳情，請檢查網路後重試"),
                        () => _ = OpenRemoteDetailAsync(entry, false));
                }
            });
        }
        finally
        {
            loader.Running = false;
            if (ReferenceEquals(_detailCts, cts))
                _detailCts = null;
        }
    }

    private static TextBlock ErrorText(string message) => new()
    {
        Text = message,
        TextWrapping = TextWrapping.Wrap
    };

    private static Button ErrorRetry(string message, Action retry)
    {
        var button = new Button
        {
            Content = ErrorText(message),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left
        };
        button.Classes.Add("flat");
        button.Click += (_, _) => retry();
        return button;
    }

    internal Control BuildRemoteDetail(LittleSkinEntry details, SkinTexture? preview, SkinTexture? avatar)
    {
        var stack = new StackPanel { Spacing = 10 };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions(avatar == null ? "0,*" : "58,*") };
        if (avatar is not null)
        {
            header.Children.Add(OwnPreview(new Image
            {
                Width = 48,
                Height = 48,
                Stretch = Stretch.Uniform,
                Source = SkinImage.CreateBitmap(avatar, premultiplied: false)
            }));
        }
        var title = new StackPanel { Spacing = 2 };
        title.Children.Add(new TextBlock
        {
            Text = details.Name,
            FontSize = 20,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap
        });
        title.Children.Add(new TextBlock { Text = details.Author, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        stack.Children.Add(header);
        Control picture = preview is null ? ErrorText(T("预览图无法显示", "Preview unavailable", "預覽圖無法顯示")) :
            OwnPreview(new Image { Height = 365, Stretch = Stretch.Uniform, Source = SkinImage.CreateBitmap(preview, false) });
        stack.Children.Add(new TextBlock
        {
            Text = string.Format(T("收藏 {0} · {1}", "Likes {0} · {1}", "收藏 {0} · {1}"),
                details.Likes.ToString("N0", CultureInfo.InvariantCulture), ModelLabel(details.IsSlim)),
            TextWrapping = TextWrapping.Wrap
        });
        if (details.IsHd)
        {
            stack.Children.Add(new TextBlock
            {
                Text = T("高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号",
                    "HD skins can be downloaded but cannot be applied to a Minecraft Java account",
                    "高畫質皮膚可以下載，但無法直接套用到 Minecraft Java 帳號"),
                TextWrapping = TextWrapping.Wrap
            });
        }
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var add = MakeButton("添加到衣柜", "Add to wardrobe", "加入衣櫃");
        add.Click += async (_, _) => await AddRemoteToWardrobeAsync(details, status, add);
        var download = MakeButton("下载皮肤图片", "Download PNG", "下載皮膚圖片");
        download.Click += async (_, _) => await DownloadRemoteAsync(details, status, download);
        var apply = MakeButton("应用皮肤", "Apply skin", "套用皮膚");
        apply.IsEnabled = !details.IsHd;
        apply.Click += async (_, _) => await ApplyRemoteAsync(details, status, apply);
        var actions = new List<Button> { add, download, apply };
        if (!LaunchPolicy.OnlineOnly)
        {
            var offline = MakeButton("设为离线皮肤", "Use as offline skin", "設為離線皮膚");
            offline.IsEnabled = !details.IsHd;
            offline.Click += async (_, _) => await SetOfflineFromRemoteAsync(details, status, offline);
            actions.Add(offline);
        }
        var original = MakeButton("查看原网站", "Open LittleSkin page", "檢視原始網站");
        original.Click += (_, _) => OpenUrl(details.SiteUrl);
        actions.Add(original);
        foreach (var button in actions)
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Margin = default;
            stack.Children.Add(button);
        }
        stack.Children.Add(status);
        return SplitPreview(picture, stack);
    }

    private async Task AddRemoteToWardrobeAsync(LittleSkinEntry details, TextBlock status, Button button)
    {
        if (_actionBusy)
            return;
        _actionBusy = true;
        bool wasEnabled = button.IsEnabled;
        button.IsEnabled = false;
        try
        {
            OnUi(() => status.Text = T("正在添加皮肤到衣柜……",
                "Adding skin to wardrobe…", "正在加入皮膚至衣櫃……"));
            byte[] png = await _littleSkin.SkinFileAsync(details, _token);
            _store.Save(png, details.Name, details.IsSlim);
            RefreshLocalFromDisk();
            Report(T("皮肤已添加到衣柜", "Skin added to wardrobe", "皮膚已加入衣櫃"),
                message => status.Text = message);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            Report(T("无法添加皮肤，请检查 PNG 格式或网络",
                "Unable to add the skin. Check the PNG file or your connection.",
                "無法加入皮膚，請檢查 PNG 格式或網路"), message => status.Text = message);
        }
        finally
        {
            _actionBusy = false;
            button.IsEnabled = wasEnabled;
        }
    }

    private async Task DownloadRemoteAsync(LittleSkinEntry details, TextBlock status, Button button)
    {
        if (_actionBusy)
            return;
        _actionBusy = true;
        bool wasEnabled = button.IsEnabled;
        button.IsEnabled = false;
        try
        {
            OnUi(() => status.Text = T("正在下载皮肤图片……",
                "Downloading skin image…", "正在下載皮膚圖片……"));
            byte[] png = await _littleSkin.SkinFileAsync(details, _token);
            SkinImage.Decode(png);
            string? folder = await _context.ChooseFolderAsync();
            if (string.IsNullOrWhiteSpace(folder))
            {
                OnUi(() => status.Text = "");
                return;
            }
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder,
                "LittleSkin-" + details.Id.ToString(CultureInfo.InvariantCulture) + ".png");
            await WriteFileAtomicAsync(target, png, _token);
            Report(T("皮肤图片已保存", "Skin image saved", "皮膚圖片已儲存"),
                message => status.Text = message);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            Report(T("下载失败，请检查网络或保存位置",
                "Download failed. Check your connection or save location.",
                "下載失敗，請檢查網路或儲存位置"), message => status.Text = message);
        }
        finally
        {
            _actionBusy = false;
            button.IsEnabled = wasEnabled;
        }
    }

    private static async Task WriteFileAtomicAsync(string path, byte[] bytes, CancellationToken ct)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path);
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            catch
            {
            }
        }
    }

    private async Task ApplyRemoteAsync(LittleSkinEntry details, TextBlock status, Button button)
    {
        if (_actionBusy)
            return;
        if (details.IsHd)
        {
            Report(T("高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号",
                "HD skins can be downloaded but cannot be applied to a Minecraft Java account",
                "高畫質皮膚可以下載，但無法直接套用到 Minecraft Java 帳號"), message => status.Text = message);
            return;
        }
        _actionBusy = true;
        bool wasEnabled = button.IsEnabled;
        button.IsEnabled = false;
        try
        {
            OnUi(() => status.Text = T("正在下载皮肤……", "Downloading skin…", "正在下載皮膚……"));
            byte[] png = await _littleSkin.SkinFileAsync(details, _token);
            await ApplySkinCoreAsync(png, details.IsSlim, details.SiteUrl, null,
                details.Name, message => status.Text = message);
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidDataException)
        {
            Report(T("下载失败，请检查网络或 PNG 格式",
                "Download failed. Check your connection or PNG file.",
                "下載失敗，請檢查網路或 PNG 格式"), message => status.Text = message);
        }
        catch
        {
            Report(T("下载失败，请检查网络", "Download failed. Check your connection.", "下載失敗，請檢查網路"),
                message => status.Text = message);
        }
        finally
        {
            _actionBusy = false;
            button.IsEnabled = wasEnabled;
        }
    }

    private async Task SetOfflineFromRemoteAsync(LittleSkinEntry details, TextBlock status, Button button)
    {
        if (_actionBusy)
            return;
        if (details.IsHd)
        {
            Report(T("高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号",
                "HD skins can be downloaded but cannot be applied to a Minecraft Java account",
                "高畫質皮膚可以下載，但無法直接套用到 Minecraft Java 帳號"), message => status.Text = message);
            return;
        }
        _actionBusy = true;
        bool wasEnabled = button.IsEnabled;
        button.IsEnabled = false;
        try
        {
            OnUi(() => status.Text = T("正在下载皮肤……", "Downloading skin…", "正在下載皮膚……"));
            byte[] png = await _littleSkin.SkinFileAsync(details, _token);
            var texture = SkinImage.Decode(png);
            if (!SkinImage.IsJavaSkin(texture))
                throw new InvalidDataException("Skin is not a Java skin.");
            string path = Path.GetFullPath(_store.Save(png, details.Name, details.IsSlim));
            _context.OfflineSkinPath = path;
            UpdateOfflineStatus();
            Applied(T("已设为离线皮肤", "Set as offline skin", "已設為離線皮膚"),
                message => status.Text = message);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            Report(T("无法下载皮肤", "Unable to download the skin", "無法下載皮膚"),
                message => status.Text = message);
        }
        finally
        {
            _actionBusy = false;
            button.IsEnabled = wasEnabled;
        }
    }

    private async Task<GameAccount?> ResolveMicrosoftAsync(Action<string> showError)
    {
        var selected = _context.Account;
        if (selected.Type != "msa" || !string.IsNullOrEmpty(selected.AuthServer))
        {
            showError(T("此操作需要使用 Microsoft 账号，请先切换账号。",
                "Switch to a Microsoft account to use this action.",
                "此操作需使用 Microsoft 帳號，請先切換帳號。"));
            return null;
        }
        try
        {
            // A restored profile starts with only its name. Renew its Minecraft
            // session before presenting an account-specific confirmation.
            var account = await _context.GetAccountAsync(_token);
            _token.ThrowIfCancellationRequested();
            if (!MinecraftSkinClient.IsMicrosoftAccount(account) ||
                (!string.IsNullOrEmpty(selected.Uuid) && !string.Equals(
                    MinecraftSkinClient.NormalizeUuid(selected.Uuid), MinecraftSkinClient.NormalizeUuid(account.Uuid),
                    StringComparison.OrdinalIgnoreCase)))
                throw new UnauthorizedAccessException();
            return account;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var message = T("无法刷新微软账号，请重新登录。", "Unable to refresh your Microsoft account. Sign in again.",
                "無法重新整理 Microsoft 帳號，請重新登入。");
            if (ex is HttpRequestException { StatusCode: { } code }) message += $" (HTTP {(int)code})";
            showError(message);
        }
        return null;
    }

    private async Task LoadCapesAsync()
    {
        if (_actionBusy)
            return;
        _actionBusy = true;
        UpdateModelButton();
        bool wasEnabled = _refreshCapesButton.IsEnabled;
        _refreshCapesButton.IsEnabled = false;
        _removeCapeButton.IsEnabled = false;
        OnUi(() =>
        {
            _loadedCapeOwner = null;
            _loadedCapes.Clear();
            _capeImages?.Cancel();
            _capeList.Children.Clear();
        _capeButtons.Clear();
            _capeStatus.Text = T("正在读取披风……", "Loading capes…", "正在讀取披風……");
        });
        try
        {
            var account = await ResolveMicrosoftAsync(SetCapeStatus);
            if (account == null) return;
            string token = account.AccessToken;
            string uuid = account.Uuid;
            MinecraftProfile profile = await _minecraft.GetProfileAsync(token, uuid, _token);
            OnUi(() => RenderCapes(profile));
        }
        catch (UnauthorizedAccessException)
        {
            SetCapeStatus(T("登录已过期，请重新登录微软账号后重试",
                "Sign-in expired. Sign in to your Microsoft account again and retry.",
                "登入已過期，請重新登入 Microsoft 帳號後重試"));
        }
        catch (OperationCanceledException)
        {
            if (!_lifetime.IsCancellationRequested)
                SetCapeStatus(T("读取披风超时，请重试",
                    "Loading capes timed out. Please try again.",
                    "讀取披風逾時，請重試"));
        }
        catch
        {
            SetCapeStatus(T("无法读取披风，请检查账号和网络",
                "Unable to load capes. Check your account and connection.",
                "無法讀取披風，請檢查帳號和網路"));
        }
        finally
        {
            _actionBusy = false;
            UpdateModelButton();
            _refreshCapesButton.IsEnabled = wasEnabled;
        }
    }

    private void RenderCapes(MinecraftProfile profile)
    {
        var selected = _context.Account;
        if (selected.Type != "msa" || !string.IsNullOrEmpty(selected.AuthServer) ||
            !string.Equals(MinecraftSkinClient.NormalizeUuid(selected.Uuid), MinecraftSkinClient.NormalizeUuid(profile.Id),
                StringComparison.OrdinalIgnoreCase))
        {
            SetCapeStatus(T("账号已切换，请刷新披风。", "Account changed. Refresh capes.", "帳號已切換，請重新整理披風。"));
            return;
        }
        _loadedCapeOwner = selected.Uuid;
        _loadedCapes = profile.Capes.ToList();
        RenderCapeTiles();
        _capeStatus.Text = _loadedCapes.Count == 0
            ? T("当前账号没有披风", "This account has no capes", "目前帳號沒有披風")
            : "";
    }

    private void RenderCapeTiles()
    {
        _capeImages?.Cancel();
        _capeImages?.Dispose();
        _capeImages = CancellationTokenSource.CreateLinkedTokenSource(_token);
        _capeList.Children.Clear();
        _capeButtons.Clear();
        _removeCapeButton.IsEnabled = _loadedCapes.Any(cape => cape.IsActive);
        if (_loadedCapes.Count == 0)
            return;
        foreach (MinecraftCapeInfo cape in _loadedCapes)
        {
            var panel = new StackPanel { Spacing = 8 };
            var image = new Image { Name = "WardrobeCapePreview", Height = 98, Stretch = Stretch.Uniform };
            Avalonia.Automation.AutomationProperties.SetName(image,
                T("披风与鞘翅", "Cape and elytra", "披風與鞘翅") + " · " + CapeAlias(cape.Alias));
            panel.Children.Add(OwnPreview(image));
            var title = new TextBlock
            {
                Text = CapeAlias(cape.Alias),
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = FontWeight.SemiBold
            };
            ToolTip.SetTip(title, title.Text + "\nID: " + cape.Id);
            panel.Children.Add(title);
            var equip = MakeButtonWithText(cape.IsActive
                ? T("正在使用", "Equipped", "正在使用")
                : T("装备披风", "Equip cape", "裝備披風"));
            equip.IsEnabled = !cape.IsActive;
            equip.HorizontalAlignment = HorizontalAlignment.Stretch;
            equip.Margin = default;
            equip.MinHeight = 30;
            equip.Click += async (_, _) => await EquipCapeAsync(
                _loadedCapes.First(current => current.Id == cape.Id), equip);
            _capeButtons[cape.Id] = equip;
            panel.Children.Add(equip);
            var card = Card();
            card.Name = "WardrobeCapeTile";
            card.Padding = new Thickness(12);
            card.Child = panel;
            _capeList.Children.Add(card);
            _ = LoadCapeImageAsync(image, cape.Url, _capeImages.Token);
        }
    }

    private async Task LoadCapeImageAsync(Image target, string url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            byte[] data = await _minecraft.MinecraftTextureAsync(url, ct);
            SkinTexture texture = await Task.Run(() => SkinImage.RenderCape(SkinImage.Decode(data)), ct);
            if (!ct.IsCancellationRequested)
                new MainWindow.ImageEntrance().Show(target, SkinImage.CreateBitmap(texture, premultiplied: true), 16);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Keep the owned cape metadata visible if its texture cannot be loaded.
        }
    }

    private async Task EquipCapeAsync(MinecraftCapeInfo cape, Button button)
    {
        if (_actionBusy || cape.IsActive)
            return;
        _actionBusy = true;
        bool wasEnabled = button.IsEnabled;
        button.IsEnabled = false;
        try
        {
            var account = await ResolveMicrosoftAsync(SetCapeStatus);
            if (account == null) return;
            string token = account.AccessToken;
            string uuid = account.Uuid;
            string accountName = account.Name ?? "";
            bool confirmed;
            try
            {
                confirmed = await _context.ConfirmAsync(string.Format(
                    T("确定要为微软账号 {0} 装备披风“{1}”吗？",
                        "Equip the “{1}” cape on Microsoft account {0}?",
                        "確定要為 Microsoft 帳號 {0} 裝備披風「{1}」嗎？"),
                    accountName, CapeAlias(cape.Alias)));
            }
            catch
            {
                confirmed = false;
            }
            if (!confirmed)
                return;
            string normalizedUuid = MinecraftSkinClient.NormalizeUuid(uuid);
            await _minecraft.ChangeCapeAsync(cape.Id, token, uuid, _token, () =>
            {
                var current = _context.Account;
                return MinecraftSkinClient.IsMicrosoftAccount(current) &&
                       string.Equals(MinecraftSkinClient.NormalizeUuid(current.Uuid ?? ""),
                           normalizedUuid, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(current.AccessToken ?? "", token, StringComparison.Ordinal);
            });
            OnUi(() =>
            {
                _loadedCapes = _loadedCapes
                    .Select(item => item with { State = item.Id == cape.Id ? "ACTIVE" : "INACTIVE" })
                    .ToList();
                UpdateCapeSelection();
            });
            string message = T("披风已更换", "Cape equipped", "披風已更換");
            Applied(message);
        }
        catch (UnauthorizedAccessException)
        {
            SetCapeStatus(T("无法更换披风，请检查账号和网络",
                "Unable to change the cape. Check your account and connection.",
                "無法更換披風，請檢查帳號和網路"));
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            SetCapeStatus(T("无法更换披风，请检查账号和网络",
                "Unable to change the cape. Check your account and connection.",
                "無法更換披風，請檢查帳號和網路"));
        }
        finally
        {
            _actionBusy = false;
            button.IsEnabled = !_loadedCapes.Any(current => current.Id == cape.Id && current.IsActive) && wasEnabled;
        }
    }

    private async Task RemoveCapeAsync()
    {
        if (_actionBusy)
            return;
        _actionBusy = true;
        _removeCapeButton.IsEnabled = false;
        try
        {
            var account = await ResolveMicrosoftAsync(SetCapeStatus);
            if (account == null) return;
            if (!_loadedCapes.Any(cape => cape.IsActive))
            {
                SetCapeStatus(T("当前账号没有披风", "This account has no capes", "目前帳號沒有披風"));
                return;
            }
            string token = account.AccessToken;
            string uuid = account.Uuid;
            string accountName = account.Name ?? "";
            bool confirmed;
            try
            {
                confirmed = await _context.ConfirmAsync(string.Format(
                    T("确定为微软账号 {0} 取下当前披风吗？",
                        "Remove the current cape from Microsoft account {0}?",
                        "確定為 Microsoft 帳號 {0} 取下目前披風嗎？"), accountName));
            }
            catch
            {
                confirmed = false;
            }
            if (!confirmed)
                return;
            string normalizedUuid = MinecraftSkinClient.NormalizeUuid(uuid);
            await _minecraft.ChangeCapeAsync(null, token, uuid, _token, () =>
            {
                var current = _context.Account;
                return MinecraftSkinClient.IsMicrosoftAccount(current) &&
                       string.Equals(MinecraftSkinClient.NormalizeUuid(current.Uuid ?? ""),
                           normalizedUuid, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(current.AccessToken ?? "", token, StringComparison.Ordinal);
            });
            OnUi(() =>
            {
                _loadedCapes = _loadedCapes
                    .Select(item => item with { State = "INACTIVE" })
                    .ToList();
                UpdateCapeSelection();
            });
            string message = T("披风已取下", "Cape removed", "披風已取下");
            Applied(message);
        }
        catch (UnauthorizedAccessException)
        {
            SetCapeStatus(T("无法更换披风，请检查账号和网络",
                "Unable to change the cape. Check your account and connection.",
                "無法更換披風，請檢查帳號和網路"));
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            SetCapeStatus(T("无法更换披风，请检查账号和网络",
                "Unable to change the cape. Check your account and connection.",
                "無法更換披風，請檢查帳號和網路"));
        }
        finally
        {
            _actionBusy = false;
            _removeCapeButton.IsEnabled = _loadedCapes.Any(cape => cape.IsActive);
        }
    }

    private string CapeAlias(string alias) => alias switch
    {
        "Migrator" => T("迁移者披风", "Migrator Cape", "遷移者披風"),
        "MapMaker" => T("Realms 地图制作者披风", "Realms Map Maker Cape", "Realms 地圖製作者披風"),
        "Moderator" => T("Mojira 管理员披风", "Mojira Moderator Cape", "Mojira 管理員披風"),
        "Translator-Chinese" => T("Crowdin 中文翻译者披风", "Crowdin Chinese Translator Cape", "Crowdin 中文翻譯者披風"),
        "Translator" => T("Crowdin 翻译者披风", "Crowdin Translator Cape", "Crowdin 翻譯者披風"),
        "Cobalt" => T("Cobalt 披风", "Cobalt Cape", "Cobalt 披風"),
        "Vanilla" => T("原版披风", "Vanilla Cape", "原版披風"),
        "Minecon2011" => T("Minecon 2011 参与者披风", "Minecon 2011 Attendee Cape", "Minecon 2011 參與者披風"),
        "Minecon2012" => T("Minecon 2012 参与者披风", "Minecon 2012 Attendee Cape", "Minecon 2012 參與者披風"),
        "Minecon2013" => T("Minecon 2013 参与者披风", "Minecon 2013 Attendee Cape", "Minecon 2013 參與者披風"),
        "Minecon2015" => T("Minecon 2015 参与者披风", "Minecon 2015 Attendee Cape", "Minecon 2015 參與者披風"),
        "Minecon2016" => T("Minecon 2016 参与者披风", "Minecon 2016 Attendee Cape", "Minecon 2016 參與者披風"),
        "Cherry Blossom" => T("樱花披风", "Cherry Blossom Cape", "櫻花披風"),
        "15th Anniversary" => T("15 周年纪念披风", "15th Anniversary Cape", "15 週年紀念披風"),
        "Purple Heart" => T("紫色心形披风", "Purple Heart Cape", "紫色心形披風"),
        "Follower's" => T("追随者披风", "Follower's Cape", "追隨者披風"),
        "MCC 15th Year" => T("MCC 15 周年披风", "MCC 15th Year Cape", "MCC 15 週年披風"),
        "Minecraft Experience" => T("村民救援披风", "Minecraft Experience Cape", "村民救援披風"),
        "Mojang Office" => T("Mojang 办公室披风", "Mojang Office Cape", "Mojang 辦公室披風"),
        "Home" => T("家园披风", "Home Cape", "家園披風"),
        "Menace" => T("入侵披风", "Menace Cape", "入侵披風"),
        "Yearn" => T("渴望披风", "Yearn Cape", "渴望披風"),
        "Common" => T("普通披风", "Common Cape", "普通披風"),
        "Pan" => T("薄煎饼披风", "Pancake Cape", "薄煎餅披風"),
        "Founder's" => T("创始人披风", "Founder's Cape", "創始人披風"),
        "Copper" => T("铜披风", "Copper Cape", "銅披風"),
        "Zombie Horse" => T("僵尸马披风", "Zombie Horse Cape", "殭屍馬披風"),
        "Builder" => T("建造者披风", "Builder Cape", "建造者披風"),
        "Crafter" => T("工匠披风", "Crafter Cape", "工匠披風"),
        "Aurora" => T("极光披风", "Aurora Cape", "極光披風"),
        "Hero" => T("英雄披风", "Hero Cape", "英雄披風"),
        "Twisted" => T("扭曲披风", "Twisted Cape", "扭曲披風"),
        "Avalanche" => T("雪崩披风", "Avalanche Cape", "雪崩披風"),
        "Cold Shoulder" => T("冷肩披风", "Cold Shoulder Cape", "冷肩披風"),
        "Pounce" => T("扑跃披风", "Pounce Cape", "撲躍披風"),
        "Winter Wings" => T("冬翼披风", "Winter Wings Cape", "冬翼披風"),
        "Snow Golem" => T("雪傀儡披风", "Snow Golem Cape", "雪傀儡披風"),
        _ => string.IsNullOrWhiteSpace(alias)
            ? T("未知披风", "Unknown cape", "未知披風")
            : alias
    };

    private static bool SamePath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }
}
