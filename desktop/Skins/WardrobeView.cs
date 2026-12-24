using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.Skins;

// The widget tree follows PCL's PageWardrobe / PageDownloadSkin flow while using
// only Avalonia controls created in code. The active GameAccount is deliberately
// never touched while constructing the page; it is read only inside actions.
internal sealed class WardrobeView
{
    private static readonly IBrush CardBackground = new SolidColorBrush(Color.FromArgb(0x14, 0x80, 0x80, 0x80));
    private static readonly IBrush CardBorder = new SolidColorBrush(Color.FromArgb(0x33, 0x80, 0x80, 0x80));

    private readonly DesktopContext _context;
    private readonly WardrobeStore _store;
    private readonly LittleSkinClient _littleSkin;
    private readonly MinecraftSkinClient _minecraft;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _token;
    private readonly List<WardrobeSkin> _local = [];
    private readonly WrapPanel _localList = new();
    private readonly Border _localDetailHost = new() { IsVisible = false };
    private readonly TextBlock _localHeading = new();
    private readonly TextBlock _statusText = new() { Text = "", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _offlineText = new()
    {
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly ComboBox _armsBox = new();
    private readonly StackPanel _skinsPanel = new();
    private readonly StackPanel _capesPanel = new() { IsVisible = false };
    private readonly TextBox _searchBox = new();
    private readonly ComboBox _sortBox = new();
    private readonly TextBlock _browseStatus = new() { Text = "", TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _searchResults = new();
    private readonly TextBlock _pageLabel = new() { Text = "", VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _prevButton = new();
    private readonly Button _nextButton = new();
    private readonly Border _remoteDetailHost = new() { IsVisible = false };
    private readonly Button _refreshCapesButton = new();
    private readonly Button _removeCapeButton = new();
    private readonly TextBlock _profileInfo = new() { Text = "", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _capeStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _capeList = new();

    private WardrobeSkin? _selectedLocal;
    private Image? _localDetailPreview;
    private TextBox? _localDetailName;
    private ComboBox? _localDetailModel;
    private TextBlock? _localDetailMeta;
    private bool _suppressLocalModelEvent;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _detailCts;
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

    public Control Build()
    {
        ConfigureControls();
        var content = new StackPanel { Margin = new Thickness(24), Spacing = 14 };
        content.Children.Add(new TextBlock
        {
            Text = T("衣柜", "Wardrobe", "衣櫃"),
            FontSize = 24,
            FontWeight = FontWeight.Bold
        });
        content.Children.Add(new TextBlock
        {
            Text = T("管理本地皮肤与披风，也可以浏览 LittleSkin 并下载或应用皮肤。",
                "Manage local skins and capes, or browse LittleSkin to download and apply skins.",
                "管理本地皮膚與披風，也可以瀏覽 LittleSkin 並下載或套用皮膚。"),
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(BuildTabs());
        BuildSkinsPanel();
        BuildCapesPanel();
        content.Children.Add(_skinsPanel);
        content.Children.Add(_capesPanel);
        var root = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        UpdateOfflineStatus();
        RefreshLocalFromDisk();
        root.AttachedToVisualTree += (_, _) =>
        {
            if (!_token.IsCancellationRequested) _ = SearchAsync();
        };
        root.DetachedFromVisualTree += (_, _) =>
        {
            if (_token.IsCancellationRequested) return;
            _lifetime.Cancel();
            _searchCts?.Dispose();
            _searchCts = null;
            _lifetime.Dispose();
        };
        return root;
    }

    private void ConfigureControls()
    {
        _searchBox.PlaceholderText = T("搜索皮肤名称", "Search skin names", "搜尋皮膚名稱");
        _searchBox.MinWidth = 220;
        _searchBox.Width = 260;
        _searchBox.Margin = new Thickness(0, 0, 8, 6);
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
        _sortBox.MinWidth = 150;
        _sortBox.Margin = new Thickness(0, 0, 8, 6);

        _armsBox.ItemsSource = new[]
        {
            T("按皮肤模型", "Use skin model", "依皮膚模型"),
            T("粗手臂（Steve）", "Wide arms (Steve)", "粗手臂（Steve）"),
            T("细手臂（Alex）", "Narrow arms (Alex)", "細手臂（Alex）")
        };
        _armsBox.SelectedIndex = 0;
        _armsBox.MinWidth = 190;
        _armsBox.SelectionChanged += (_, _) =>
        {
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
        _refreshCapesButton.Margin = new Thickness(0, 0, 8, 6);
        _refreshCapesButton.Click += async (_, _) => await LoadCapesAsync();
        _removeCapeButton.Content = T("取下披风", "Remove cape", "取下披風");
        _removeCapeButton.Margin = new Thickness(0, 0, 8, 6);
        _removeCapeButton.IsEnabled = false;
        _removeCapeButton.Click += async (_, _) => await RemoveCapeAsync();
    }

    private Control BuildTabs()
    {
        var wrapper = new StackPanel { Spacing = 8 };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var skinsTab = MakeButton("皮肤", "Skins", "皮膚");
        skinsTab.Click += (_, _) => ShowTab(false);
        var capesTab = MakeButton("披风", "Capes", "披風");
        capesTab.Click += (_, _) => ShowTab(true);
        tabs.Children.Add(skinsTab);
        tabs.Children.Add(capesTab);
        wrapper.Children.Add(tabs);

        var offlineRow = new WrapPanel();
        _offlineText.Margin = new Thickness(0, 0, 12, 6);
        offlineRow.Children.Add(_offlineText);
        var clearOffline = MakeButton("清除离线皮肤", "Clear offline skin", "清除離線皮膚");
        clearOffline.Click += (_, _) => ClearOfflineSkin();
        offlineRow.Children.Add(clearOffline);
        wrapper.Children.Add(offlineRow);
        return wrapper;
    }

    private void BuildSkinsPanel()
    {
        _skinsPanel.Spacing = 14;
        var settingsCard = Card();
        var settings = new StackPanel { Spacing = 10 };
        settings.Children.Add(Heading(T("皮肤设置", "Skin settings", "皮膚設定")));
        var modelRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        modelRow.Children.Add(new TextBlock
        {
            Text = T("手臂模型", "Arm model", "手臂模型"),
            VerticalAlignment = VerticalAlignment.Center
        });
        modelRow.Children.Add(_armsBox);
        settings.Children.Add(modelRow);

        var actions = new WrapPanel();
        var import = MakeButton("导入皮肤", "Import skin", "匯入皮膚");
        import.Click += async (_, _) => await ImportSkinAsync(import);
        var openFolder = MakeButton("打开衣柜文件夹", "Open wardrobe folder", "開啟衣櫃資料夾");
        openFolder.Click += (_, _) => OpenFolder(_store.Folder);
        var refresh = MakeButton("刷新", "Refresh", "重新整理");
        refresh.Click += (_, _) =>
        {
            RefreshLocalFromDisk();
            Report(T("已刷新衣柜", "Wardrobe refreshed", "已重新整理衣櫃"));
        };
        actions.Children.Add(import);
        actions.Children.Add(openFolder);
        actions.Children.Add(refresh);
        settings.Children.Add(actions);
        settings.Children.Add(_statusText);
        settingsCard.Child = settings;
        _skinsPanel.Children.Add(settingsCard);
        _skinsPanel.Children.Add(_localDetailHost);

        _localHeading.FontSize = 16;
        _localHeading.FontWeight = FontWeight.Bold;
        _skinsPanel.Children.Add(_localHeading);
        _skinsPanel.Children.Add(_localList);
        _skinsPanel.Children.Add(BuildBrowseCard());
    }

    private Control BuildBrowseCard()
    {
        var card = Card();
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(Heading(T("LittleSkin 皮肤库", "LittleSkin skins", "LittleSkin 皮膚庫")));
        var filters = new WrapPanel();
        filters.Children.Add(new TextBlock
        {
            Text = T("搜索皮肤名称", "Search skin names", "搜尋皮膚名稱"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 6)
        });
        filters.Children.Add(_searchBox);
        filters.Children.Add(_sortBox);
        var search = MakeButton("搜索", "Search", "搜尋");
        search.Click += (_, _) => SearchFromControls();
        var reset = MakeButton("重置条件", "Reset filters", "重設條件");
        reset.Click += (_, _) =>
        {
            _searchBox.Text = "";
            _sortBox.SelectedIndex = 0;
        };
        filters.Children.Add(search);
        filters.Children.Add(reset);
        stack.Children.Add(filters);
        stack.Children.Add(_browseStatus);
        stack.Children.Add(_searchResults);
        var paging = new WrapPanel();
        paging.Children.Add(_prevButton);
        paging.Children.Add(_pageLabel);
        paging.Children.Add(_nextButton);
        stack.Children.Add(paging);
        stack.Children.Add(_remoteDetailHost);
        card.Child = stack;
        return card;
    }

    private void BuildCapesPanel()
    {
        _capesPanel.Spacing = 14;
        var card = Card();
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(Heading(T("披风", "Capes", "披風")));
        stack.Children.Add(new TextBlock
        {
            Text = T("登录 Microsoft 账号后可以查看并更换 Java 版披风。",
                "Sign in to a Microsoft account to view and change Java Edition capes.",
                "登入 Microsoft 帳號後可以檢視並更換 Java 版披風。"),
            TextWrapping = TextWrapping.Wrap
        });
        var buttons = new WrapPanel();
        buttons.Children.Add(_refreshCapesButton);
        buttons.Children.Add(_removeCapeButton);
        stack.Children.Add(buttons);
        stack.Children.Add(_profileInfo);
        _capeStatus.Text = T("点击“刷新披风”读取此账号的披风。",
            "Click “Refresh capes” to load this account’s capes.",
            "點擊「重新整理披風」讀取此帳號的披風。");
        stack.Children.Add(_capeStatus);
        card.Child = stack;
        _capesPanel.Children.Add(card);
        _capesPanel.Children.Add(_capeList);
    }

    private void ShowTab(bool capes)
    {
        _skinsPanel.IsVisible = !capes;
        _capesPanel.IsVisible = capes;
        if (capes)
            _ = LoadCapesAsync();
    }

    private string T(string zh, string en, string tw) => _context.T(zh, en, tw);

    private static Border Card() => new()
    {
        Background = CardBackground,
        BorderBrush = CardBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16)
    };

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 17,
        FontWeight = FontWeight.Bold
    };

    private Button MakeButton(string zh, string en, string tw) =>
        MakeButtonWithText(T(zh, en, tw));

    private static Button MakeButtonWithText(string text) => new()
    {
        Content = text,
        Margin = new Thickness(0, 0, 8, 6)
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

    private void Report(string message, Action<string>? detailStatus = null)
    {
        OnUi(() =>
        {
            if (detailStatus is not null)
                detailStatus(message);
            else
                _statusText.Text = message;
            _context.Status(message);
        });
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
        Report(T("已清除离线皮肤", "Offline skin cleared", "已清除離線皮膚"));
        _context.Refresh();
    }

    private void RefreshLocalFromDisk(string? selectFile = null)
    {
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
        string? selectedPath = selectFile ?? _selectedLocal?.File;
        _selectedLocal = selectedPath is null
            ? null
            : _local.FirstOrDefault(item => SamePath(item.File, selectedPath));
        _localHeading.Text = string.Format(
            T("本地衣柜（{0}）", "Local wardrobe ({0})", "本地衣櫃（{0}）"),
            _local.Count.ToString(CultureInfo.InvariantCulture));
        RenderLocalList();
        if (_selectedLocal is not null)
            ShowLocalDetail(_selectedLocal);
        else
            HideLocalDetail();
    }

    private void RenderLocalList()
    {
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
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(OwnPreview(preview));
            panel.Children.Add(new TextBlock
            {
                Text = item.Name,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 200,
                FontWeight = FontWeight.Bold
            });
            string metadata = ModelLabel(item.Slim);
            if (item.IsHd)
                metadata += " · " + T("高清", "HD", "高畫質");
            panel.Children.Add(new TextBlock { Text = metadata, TextWrapping = TextWrapping.Wrap });
            var card = Card();
            card.Padding = new Thickness(10);
            card.Width = 220;
            card.Child = panel;
            var button = new Button
            {
                Content = card,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 12, 12),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            ToolTip.SetTip(button, T("点击查看并管理此皮肤", "Click to view and manage this skin", "點擊檢視並管理此皮膚"));
            button.Click += (_, _) =>
            {
                _selectedLocal = item;
                ShowLocalDetail(item);
            };
            _localList.Children.Add(button);
        }
    }

    private void ShowLocalDetail(WardrobeSkin item)
    {
        _selectedLocal = item;
        _localDetailHost.IsVisible = true;
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(Heading(T("皮肤详情", "Skin details", "皮膚詳情")));
        var preview = new Image
        {
            Height = 220,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _localDetailPreview = preview;
        stack.Children.Add(OwnPreview(preview));
        var meta = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _localDetailMeta = meta;
        stack.Children.Add(meta);

        var nameRow = new WrapPanel();
        nameRow.Children.Add(new TextBlock
        {
            Text = T("名称", "Name", "名稱"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 6)
        });
        var nameBox = new TextBox
        {
            Text = item.Name,
            MaxLength = 80,
            MinWidth = 220,
            Margin = new Thickness(0, 0, 8, 6)
        };
        _localDetailName = nameBox;
        nameRow.Children.Add(nameBox);
        var rename = MakeButton("重命名", "Rename", "重新命名");
        rename.Click += (_, _) => RenameSelectedLocal();
        nameRow.Children.Add(rename);
        stack.Children.Add(nameRow);

        var modelRow = new WrapPanel();
        modelRow.Children.Add(new TextBlock
        {
            Text = T("皮肤模型", "Skin model", "皮膚模型"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 6)
        });
        var modelBox = new ComboBox
        {
            ItemsSource = new[]
            {
                T("经典（粗手臂）", "Classic (wide arms)", "經典（粗手臂）"),
                T("纤细（细手臂）", "Slim (narrow arms)", "纖細（細手臂）")
            },
            MinWidth = 190,
            Margin = new Thickness(0, 0, 8, 6)
        };
        _localDetailModel = modelBox;
        _suppressLocalModelEvent = true;
        modelBox.SelectedIndex = item.Slim ? 1 : 0;
        _suppressLocalModelEvent = false;
        modelBox.SelectionChanged += (_, _) => ChangeSelectedLocalModel();
        modelRow.Children.Add(modelBox);
        stack.Children.Add(modelRow);

        if (item.IsHd)
        {
            stack.Children.Add(new TextBlock
            {
                Text = T("高清皮肤可以下载，但无法直接应用到 Minecraft Java 账号",
                    "HD skins can be downloaded but cannot be applied to a Minecraft Java account",
                    "高畫質皮膚可以下載，但無法直接套用到 Minecraft Java 帳號"),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var actions = new WrapPanel();
        var apply = MakeButton("应用皮肤", "Apply skin", "套用皮膚");
        apply.IsEnabled = !item.IsHd;
        apply.Click += async (_, _) => await ApplyLocalSkinAsync(item, apply);
        var offline = MakeButton("设为离线皮肤", "Use as offline skin", "設為離線皮膚");
        offline.IsEnabled = !item.IsHd;
        offline.Click += (_, _) => SetOfflineFromLocal(item);
        var folder = MakeButton("打开所在文件夹", "Open containing folder", "開啟所在資料夾");
        folder.Click += (_, _) => OpenFolder(Path.GetDirectoryName(item.File) ?? _store.Folder);
        var delete = MakeButton("从衣柜删除", "Delete from wardrobe", "從衣櫃刪除");
        delete.Click += async (_, _) => await DeleteLocalAsync(item);
        var close = MakeButton("收起", "Close", "收起");
        close.Click += (_, _) =>
        {
            _selectedLocal = null;
            HideLocalDetail();
        };
        actions.Children.Add(apply);
        actions.Children.Add(offline);
        actions.Children.Add(folder);
        actions.Children.Add(delete);
        actions.Children.Add(close);
        stack.Children.Add(actions);
        _localDetailHost.Child = stack;
        UpdateLocalDetailPreview();
        UpdateLocalDetailMeta();
    }

    private void HideLocalDetail()
    {
        _localDetailHost.IsVisible = false;
        _localDetailHost.Child = null;
        _localDetailPreview = null;
        _localDetailName = null;
        _localDetailModel = null;
        _localDetailMeta = null;
    }

    private void UpdateLocalDetailMeta()
    {
        if (_localDetailMeta is null || _selectedLocal is null)
            return;
        string metadata = ModelLabel(_selectedLocal.Slim);
        if (_selectedLocal.IsHd)
            metadata += " · " + T("高清", "HD", "高畫質");
        _localDetailMeta.Text = metadata;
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
            Report(T("皮肤名称不能为空", "Skin name cannot be empty", "皮膚名稱不能為空"));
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
            Report(T("皮肤名称已保存", "Skin name saved", "皮膚名稱已儲存"));
        }
        catch
        {
            Report(T("无法保存皮肤名称", "Unable to save the skin name", "無法儲存皮膚名稱"));
        }
    }

    private void ChangeSelectedLocalModel()
    {
        if (_suppressLocalModelEvent || _selectedLocal is null || _localDetailModel is null)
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
            UpdateLocalDetailMeta();
            Report(T("皮肤模型已保存", "Skin model saved", "皮膚模型已儲存"));
        }
        catch
        {
            Report(T("无法保存皮肤模型", "Unable to save the skin model", "無法儲存皮膚模型"));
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
            Report(T("皮肤已添加到衣柜", "Skin added to wardrobe", "皮膚已加入衣櫃"));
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
            Report(T("已设为离线皮肤", "Set as offline skin", "已設為離線皮膚"));
            _context.Refresh();
        }
        catch
        {
            Report(T("无法设置离线皮肤", "Unable to set the offline skin", "無法設定離線皮膚"));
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
        bool refresh = false;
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
            refresh = await ApplySkinCoreAsync(png, GetPreviewSlim(item), "wardrobe",
                item.File, item.Name, null);
        }
        finally
        {
            _actionBusy = false;
            button.IsEnabled = wasEnabled;
        }
        if (refresh && !_token.IsCancellationRequested)
            _context.Refresh();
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
        if (selected.Type == "legacy" && string.IsNullOrEmpty(selected.AuthServer))
        {
            try
            {
                string target = localPath is not null
                    ? Path.GetFullPath(localPath)
                    : Path.GetFullPath(_store.Save(png, displayName, slim));
                _context.OfflineSkinPath = target;
                UpdateOfflineStatus();
                Report(T("已设为离线皮肤", "Set as offline skin", "已設為離線皮膚"), detailStatus);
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

        Report(T("正在备份旧皮肤并应用新皮肤……",
            "Backing up the current skin and applying the new one…",
            "正在備份舊皮膚並套用新皮膚……"), detailStatus);
        string expectedUuid = uuid;
        string normalizedUuid = MinecraftSkinClient.NormalizeUuid(uuid);
        try
        {
            await _minecraft.ApplySkinAsync(png, slim, token, expectedUuid, source,
                _token, () =>
                {
                    var current = _context.Account;
                    return MinecraftSkinClient.IsMicrosoftAccount(current) &&
                           string.Equals(MinecraftSkinClient.NormalizeUuid(current.Uuid ?? ""),
                               normalizedUuid, StringComparison.OrdinalIgnoreCase) &&
                           string.Equals(current.AccessToken ?? "", token, StringComparison.Ordinal);
                });
            Report(T("皮肤已应用，旧皮肤已备份至衣柜的 skins 文件夹",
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
            bool confirmed = await _context.ConfirmAsync(string.Format(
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
            RefreshLocalFromDisk();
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
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_token);
        _searchCts = cts;
        CancellationToken ct = cts.Token;
        OnUi(() =>
        {
            _browseStatus.Text = T("正在加载皮肤……", "Loading skins…", "正在載入皮膚……");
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
                OnUi(() => _browseStatus.Text = T("连接超时，请重试", "Connection timed out. Please try again.", "連線逾時，請重試"));
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                OnUi(() =>
                {
                    _browseStatus.Text = T("无法加载皮肤，请检查网络后重试",
                        "Unable to load skins. Check your connection and try again.",
                        "無法載入皮膚，請檢查網路後重試");
                    _prevButton.IsEnabled = _searchPage > 1;
                });
            }
        }
    }

    private void RenderSearchPage(LittleSkinPage page, CancellationToken ct)
    {
        _searchHasNext = page.HasNext;
        _pageLabel.Text = _searchPage.ToString(CultureInfo.InvariantCulture);
        _prevButton.IsEnabled = _searchPage > 1;
        _nextButton.IsEnabled = page.HasNext;
        _browseStatus.Text = page.Entries.Count == 0
            ? T("没有找到皮肤，试试其他名称吧", "No skins found. Try another name.", "找不到皮膚，試試其他名稱吧")
            : "";
        _searchResults.Children.Clear();
        foreach (LittleSkinEntry entry in page.Entries)
        {
            var image = new Image { Height = 170, Stretch = Stretch.Uniform };
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(OwnPreview(image));
            panel.Children.Add(new TextBlock
            {
                Text = entry.Name,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 200,
                FontWeight = FontWeight.Bold
            });
            panel.Children.Add(new TextBlock
            {
                Text = string.Format(T("作者：{0}", "By {0}", "作者：{0}"), entry.Author),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 200
            });
            panel.Children.Add(new TextBlock
            {
                Text = string.Format(T("收藏 {0} · {1}", "Likes {0} · {1}", "收藏 {0} · {1}"),
                    entry.Likes.ToString("N0", CultureInfo.InvariantCulture), ModelLabel(entry.IsSlim)),
                TextWrapping = TextWrapping.Wrap
            });
            var card = Card();
            card.Padding = new Thickness(10);
            card.Width = 220;
            card.Child = panel;
            var button = new Button
            {
                Content = card,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 12, 12),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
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
                    target.Source = SkinImage.CreateBitmap(texture, premultiplied: false);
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

    private async Task OpenRemoteDetailAsync(LittleSkinEntry entry)
    {
        _detailCts?.Cancel();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_token);
        _detailCts = cts;
        CancellationToken ct = cts.Token;
        _remoteDetailHost.IsVisible = true;
        _remoteDetailHost.Child = new TextBlock
        {
            Text = T("正在加载皮肤详情……", "Loading skin details…", "正在載入皮膚詳情……"),
            TextWrapping = TextWrapping.Wrap
        };
        try
        {
            LittleSkinEntry details = await _littleSkin.DetailsAsync(entry, ct);
            ct.ThrowIfCancellationRequested();
            byte[]? previewBytes = null;
            byte[]? avatarBytes = null;
            try
            {
                previewBytes = await _littleSkin.ImageBytesAsync(details.Id, false, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
            try
            {
                avatarBytes = await _littleSkin.ImageBytesAsync(details.AuthorId, true, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
            ct.ThrowIfCancellationRequested();
            SkinTexture? preview = await DecodeAsync(previewBytes, ct);
            SkinTexture? avatar = await DecodeAsync(avatarBytes, ct);
            OnUi(() =>
            {
                if (!ct.IsCancellationRequested)
                    ShowRemoteDetail(details, preview, avatar);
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
                    _remoteDetailHost.Child = ErrorText(T("该皮肤不可用", "This skin is unavailable", "此皮膚無法使用"));
            });
        }
        catch
        {
            OnUi(() =>
            {
                if (!ct.IsCancellationRequested)
                {
                    _remoteDetailHost.Child = ErrorText(T(
                        "无法加载皮肤详情，请检查网络后重试",
                        "Unable to load skin details. Check your connection and try again.",
                        "無法載入皮膚詳情，請檢查網路後重試"));
                }
            });
        }
        finally
        {
            if (ReferenceEquals(_detailCts, cts))
                _detailCts = null;
        }
    }

    private static TextBlock ErrorText(string message) => new()
    {
        Text = message,
        TextWrapping = TextWrapping.Wrap
    };

    private void ShowRemoteDetail(LittleSkinEntry details, SkinTexture? preview, SkinTexture? avatar)
    {
        var stack = new StackPanel { Spacing = 10 };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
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
        header.Children.Add(title);
        stack.Children.Add(header);
        if (preview is not null)
        {
            stack.Children.Add(OwnPreview(new Image
            {
                Height = 240,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                Source = SkinImage.CreateBitmap(preview, premultiplied: false)
            }));
        }
        else
        {
            stack.Children.Add(new TextBlock
            {
                Text = T("预览图无法显示", "Preview unavailable", "預覽圖無法顯示"),
                TextWrapping = TextWrapping.Wrap
            });
        }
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
        var buttons = new WrapPanel();
        var add = MakeButton("添加到衣柜", "Add to wardrobe", "加入衣櫃");
        add.Click += async (_, _) => await AddRemoteToWardrobeAsync(details, status, add);
        var download = MakeButton("下载皮肤图片", "Download PNG", "下載皮膚圖片");
        download.Click += async (_, _) => await DownloadRemoteAsync(details, status, download);
        var apply = MakeButton("应用皮肤", "Apply skin", "套用皮膚");
        apply.IsEnabled = !details.IsHd;
        apply.Click += async (_, _) => await ApplyRemoteAsync(details, status, apply);
        var offline = MakeButton("设为离线皮肤", "Use as offline skin", "設為離線皮膚");
        offline.IsEnabled = !details.IsHd;
        offline.Click += async (_, _) => await SetOfflineFromRemoteAsync(details, status, offline);
        var original = MakeButton("查看原网站", "Open LittleSkin page", "檢視原始網站");
        original.Click += (_, _) => OpenUrl(details.SiteUrl);
        var close = MakeButton("收起", "Close", "收起");
        close.Click += (_, _) =>
        {
            _detailCts?.Cancel();
            _remoteDetailHost.IsVisible = false;
            _remoteDetailHost.Child = null;
        };
        buttons.Children.Add(add);
        buttons.Children.Add(download);
        buttons.Children.Add(apply);
        buttons.Children.Add(offline);
        buttons.Children.Add(original);
        buttons.Children.Add(close);
        stack.Children.Add(buttons);
        stack.Children.Add(status);
        _remoteDetailHost.Child = stack;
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
        bool refresh = false;
        try
        {
            OnUi(() => status.Text = T("正在下载皮肤……", "Downloading skin…", "正在下載皮膚……"));
            byte[] png = await _littleSkin.SkinFileAsync(details, _token);
            refresh = await ApplySkinCoreAsync(png, details.IsSlim, details.SiteUrl, null,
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
        if (refresh && !_token.IsCancellationRequested)
            _context.Refresh();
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
        bool refresh = false;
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
            Report(T("已设为离线皮肤", "Set as offline skin", "已設為離線皮膚"),
                message => status.Text = message);
            refresh = true;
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
        if (refresh && !_token.IsCancellationRequested)
            _context.Refresh();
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
        bool wasEnabled = _refreshCapesButton.IsEnabled;
        _refreshCapesButton.IsEnabled = false;
        _removeCapeButton.IsEnabled = false;
        OnUi(() =>
        {
            _capeList.Children.Clear();
            _profileInfo.Text = "";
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
            _refreshCapesButton.IsEnabled = wasEnabled;
        }
    }

    private void RenderCapes(MinecraftProfile profile)
    {
        MinecraftSkinInfo? active = profile.Skins.FirstOrDefault(skin => skin.IsActive);
        string skinName = active is null
            ? T("默认皮肤", "Default skin", "預設皮膚")
            : ModelLabel(active.IsSlim);
        _profileInfo.Text = string.Format(
            T("当前皮肤：{0}", "Current skin: {0}", "目前皮膚：{0}"), skinName);
        _loadedCapes = profile.Capes.ToList();
        RenderCapeTiles();
        _capeStatus.Text = _loadedCapes.Count == 0
            ? T("当前账号没有披风", "This account has no capes", "目前帳號沒有披風")
            : "";
    }

    private void RenderCapeTiles()
    {
        _capeList.Children.Clear();
        _removeCapeButton.IsEnabled = _loadedCapes.Any(cape => cape.IsActive);
        if (_loadedCapes.Count == 0)
            return;
        foreach (MinecraftCapeInfo cape in _loadedCapes)
        {
            var panel = new StackPanel { Spacing = 4 };
            var image = new Image { Height = 100, Stretch = Stretch.Uniform };
            panel.Children.Add(OwnPreview(image));
            panel.Children.Add(new TextBlock
            {
                Text = CapeAlias(cape.Alias),
                TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeight.Bold
            });
            panel.Children.Add(new TextBlock
            {
                Text = string.Format(T("ID：{0}", "ID: {0}", "ID：{0}"), cape.Id),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 170
            });
            panel.Children.Add(new TextBlock
            {
                Text = cape.IsActive
                    ? T("使用中", "Active", "使用中")
                    : T("未使用", "Inactive", "未使用"),
                TextWrapping = TextWrapping.Wrap
            });
            var equip = MakeButtonWithText(cape.IsActive
                ? T("正在使用", "Equipped", "正在使用")
                : T("装备披风", "Equip cape", "裝備披風"));
            equip.IsEnabled = !cape.IsActive;
            equip.Click += async (_, _) => await EquipCapeAsync(cape, equip);
            panel.Children.Add(equip);
            var card = Card();
            card.Padding = new Thickness(10);
            card.Width = 190;
            card.Child = panel;
            _capeList.Children.Add(card);
            _ = LoadCapeImageAsync(image, cape.Url, _token);
        }
    }

    private async Task LoadCapeImageAsync(Image target, string url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            byte[] data = await _minecraft.MinecraftTextureAsync(url, ct);
            SkinTexture? texture = await DecodeAsync(data, ct);
            if (texture is null)
                return;
            OnUi(() =>
            {
                if (ct.IsCancellationRequested)
                    return;
                try
                {
                    target.Source = SkinImage.CreateBitmap(texture, premultiplied: false);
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
        bool refresh = false;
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
            SetCapeStatus(T("正在更换披风……", "Changing cape…", "正在更換披風……"));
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
                RenderCapeTiles();
            });
            string message = T("披风已更换", "Cape equipped", "披風已更換");
            SetCapeStatus(message);
            _context.Status(message);
            refresh = true;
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
            button.IsEnabled = wasEnabled;
        }
        if (refresh && !_token.IsCancellationRequested)
            _context.Refresh();
    }

    private async Task RemoveCapeAsync()
    {
        if (_actionBusy)
            return;
        _actionBusy = true;
        _removeCapeButton.IsEnabled = false;
        bool refresh = false;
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
            SetCapeStatus(T("正在取下披风……", "Removing cape…", "正在取下披風……"));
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
                RenderCapeTiles();
            });
            string message = T("披风已取下", "Cape removed", "披風已取下");
            SetCapeStatus(message);
            _context.Status(message);
            refresh = true;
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
        if (refresh && !_token.IsCancellationRequested)
            _context.Refresh();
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
