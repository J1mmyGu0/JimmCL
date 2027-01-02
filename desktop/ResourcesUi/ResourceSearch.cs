using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Multiplayer.Engine;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    internal bool SearchOnNextOpen(string pageId, string query)
    {
        Kind? kind = pageId switch
        {
            "browse" => Kind.Mod,
            "pack" => Kind.Modpack,
            "datapack" => Kind.Datapack,
            "resourcepack" => Kind.Resourcepack,
            "shader" => Kind.Shader,
            "world" => Kind.World,
            "plugin" => Kind.Plugin,
            _ => null
        };
        if (kind is null) return false;
        pendingSearches[kind.Value] = query;
        return true;
    }

    private string SearchTitle(Kind kind) => kind switch
    {
        Kind.Mod => T("搜索 Mod", "Search mods", "搜尋 Mod"),
        Kind.Modpack => T("搜索整合包", "Search modpacks", "搜尋整合包"),
        Kind.Resourcepack => T("搜索资源包", "Search resource packs", "搜尋資源包"),
        Kind.Datapack => T("搜索数据包", "Search data packs", "搜尋資料包"),
        Kind.Shader => T("搜索光影包", "Search shaders", "搜尋光影包"),
        Kind.World => T("搜索世界", "Search worlds", "搜尋世界"),
        _ => T("搜索服务端插件", "Search server plugins", "搜尋伺服器插件")
    };

    private static Button Command(string title, Action action, bool primary = false, double width = 140)
    {
        var button = new Button { Content = title, MinWidth = width, Margin = new Thickness(0, 0, 14, 0) };
        button.Click += (_, _) => action();
        if (primary) button.Classes.Add("primary");
        return button;
    }

    private static ComboBox Options(string[] items, bool editable = false) => new()
    {
        ItemsSource = items, IsEditable = editable, SelectedIndex = 0, FontSize = 13, MinHeight = 28, MinWidth = 0,
        HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(7, 2)
    };

    private readonly ResourceDescriptions descriptions = new();
    private bool Translate => context.Language != "en-US" && context.Settings.TranslateDescriptions;
    private Control ProjectSummary(Project project, bool full, Dictionary<Project,TextBlock>? descriptionsOnPage = null)
    {
        var body = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var title = D.Caption(project.Name, 14);
        var count = project.Downloads >= 10000 && context.Language != "en-US"
            ? (project.Downloads / 10000d).ToString("0.#") + T(" 万", "", " 萬") : project.Downloads.ToString("N0");
        string update = DateTimeOffset.TryParse(project.Updated,out var when) ? when.ToLocalTime().ToString("yyyy-MM-dd") : "";
        var tags = ProjectTags(project).Where(t => !string.IsNullOrWhiteSpace(t));
        string info = string.Join("   ·   ", new[] { "↓ " + count, update, project.Author, string.Join("  ",tags) }
            .Where(x => x.Length > 0));
        var meta = D.Caption(info,12,true);
        ToolTip.SetTip(meta,info);
        var description = Label(project.Description, 12);
        description.Foreground = D.Grey;
        description.TextTrimming = TextTrimming.CharacterEllipsis;
        if (!full) description.MaxLines = 1;
        if (descriptionsOnPage != null) descriptionsOnPage[project] = description;
        if (Translate && descriptions.Get(project) is { } translated) ShowTranslation(description,project,translated);
        else if (!string.IsNullOrWhiteSpace(project.Description)) ToolTip.SetTip(description, project.Description);
        body.Children.Add(title);
        body.Children.Add(description);
        body.Children.Add(meta);
        Control content = WithIcon(project, body);
        if (content is Grid layout && layout.Children[0] is Image icon)
        {
            layout.ColumnDefinitions = new ColumnDefinitions("58,*");
            icon.Width = icon.Height = 50;
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Clip = new RectangleGeometry { Rect = new Rect(0, 0, 50, 50), RadiusX = 6, RadiusY = 6 };
        }
        else content = D.Line("58,*", D.Icon("Icons/NoIcon", 50), body);
        return new Border { Padding = full ? default : new Thickness(7, 0), MinHeight = 64, Child = content };
    }

    private static void ShowTranslation(TextBlock field,Project project,string text)
    {
        field.Text = text;
        ToolTip.SetTip(field,new TextBlock { Text = text + "\n\n" + project.Description,MaxWidth = 395,TextWrapping = TextWrapping.Wrap });
    }

    private Control Browse(Kind kind)
    {
        var work = new Work(context);
        var installs = new Work(context);
        CancellationTokenSource? pending = null;
        bool attached = false;
        Query? requested = null;
        int requestedPage = -1;
        CancellationTokenSource? debounce = null;
        var sheet = D.Sheet();
        sheet.Margin = new Thickness(25);
        var view = new ScrollViewer { Content = sheet };
        string all = T("全部", "All", "全部");
        var header = Label(SearchTitle(kind), 13, true);
        header.FontWeight = FontWeight.Bold;
        header.Margin = new Thickness(15, 12, 0, 0);
        header.HorizontalAlignment = HorizontalAlignment.Left;
        header.VerticalAlignment = VerticalAlignment.Top;
        var search = new TextBox { MinHeight = 28, FontSize = 13 };
        var sources = new List<Source> { Source.All, Source.CurseForge, Source.Modrinth };
        if (kind == Kind.Mod) sources.Add(Source.Builder);
        var source = Options(sources.Select(x => x switch
        {
            Source.All => all, Source.Builder => T("构筑者", "Builder", "構築者"), _ => x.ToString()
        }).ToArray());
        if (kind == Kind.World) { source.SelectedIndex = 1; source.IsEnabled = false; }
        string[] versions = ["26.4.1","26.4","26.3","26.2","26.1.2","1.21.11","1.21.1","1.20.1","1.19.2","1.16.5","1.12.2","1.7.10"];
        (string Label, string Key)[] loaderChoices =
        [
            ("Forge", "Forge"), ("NeoForge", "NeoForge"), ("Fabric", "Fabric"), ("Quilt", "Quilt"),
            ("Legacy Fabric", "LegacyFabric"), ("Cleanroom", "Cleanroom"), ("LiteLoader", "LiteLoader")
        ];
        string clear = T("清空选择","Clear","清除選擇");
        Action? changed = null;
        void Schedule() => changed?.Invoke();
        var game = new FilterGroup("ResourceVersions",T("游戏版本","Game version","遊戲版本"),versions.Select(v => (v,v)),clear,Schedule);
        game.AllowManualVersion(T("输入其他版本","Enter another version","輸入其他版本"),T("添加","Add","新增"));
        var loader = new FilterGroup("ResourceLoaders",T("加载器","Loader","載入器"),
            loaderChoices.Select(choice => (choice.Label, choice.Key)),clear,Schedule);
        var category = new FilterGroup("ResourceTags",T("标签","Tags","標籤"),Categories(kind),clear,Schedule);
        bool loaderKind = kind is Kind.Mod or Kind.Modpack;
        var picker = FilterMenu(game,loader,category);
        var filterRow = loaderKind ? D.Line("*,*,*",game.Toggle,loader.Toggle,category.Toggle)
            : D.Line("*,*",game.Toggle,category.Toggle);
        filterRow.ColumnSpacing = 10;
        search.Name = "ResourceKeyword";
        search.PlaceholderText = T("输入名称，自动搜索","Type a name to search","輸入名稱，自動搜尋");
        source.Name = "ResourceSource";
        var queryRow = D.Line("2*,Auto,*",search,Label(T("来源","Source","來源"),13),source);
        queryRow.ColumnDefinitions = new ColumnDefinitions("2*,Auto,*");
        queryRow.ColumnSpacing = 12;
        var filters = new StackPanel { Spacing = 9, Margin = new Thickness(0,0,0,6), Children = {queryRow,filterRow} };
        var results = new StackPanel();
        var projects = D.Card(results, new Thickness(12));
        var pager = new StackPanel
        {
            Orientation = Orientation.Horizontal, Height = 23, Margin = new Thickness(10, 7)
        };
        var pagination = D.Card(pager, new Thickness(0));
        pagination.Name = "CardPages";
        pagination.HorizontalAlignment = HorizontalAlignment.Center;
        projects.IsVisible = pagination.IsVisible = false;
        Query? previous = null;
        int failedPage = 0;
        bool failedReuse = false;
        var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        var strict = new CheckBox
        {
            Content = T("使用严格校验", "Strict loader validation", "使用嚴格驗證"),
            IsVisible = loaderKind,
            Margin = new Thickness(0, 0, 14, 0)
        };
        ToolTip.SetTip(strict, T("只显示加载器完全属于所选加载器的 Mod，不会展示其他来源的兼容 Mod。",
            "Show only mods whose loader set consists entirely of the selected loaders; compatibility tags from other loaders are excluded.",
            "只顯示載入器完全屬於所選載入器的 Mod，不會展示其他來源的相容 Mod。"));
        work.Message.IsVisible = false;
        work.Message.FontSize = 13;
        work.Message.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) work.Message.IsVisible = !string.IsNullOrWhiteSpace(work.Message.Text);
        };
        var loadingText = kind switch
        {
            Kind.Mod => T("正在获取 Mod 列表", "Loading mods", "正在取得 Mod 清單"),
            Kind.Modpack => T("正在获取整合包列表", "Loading modpacks", "正在取得整合包清單"),
            Kind.Resourcepack => T("正在获取资源包列表", "Loading resource packs", "正在取得資源包清單"),
            Kind.Datapack => T("正在获取数据包列表", "Loading data packs", "正在取得資料包清單"),
            Kind.Shader => T("正在获取光影包列表", "Loading shaders", "正在取得光影包清單"),
            Kind.World => T("正在获取世界列表", "Loading worlds", "正在取得世界清單"),
            _ => T("正在获取服务端插件列表", "Loading server plugins", "正在取得伺服器插件清單")
        };
        var loadingView = new JimmCL.Desktop.MyLoading
        {
            Text = loadingText,
            Running = false
        };
        var loadingCard = loadingView.CreateCard();
        loadingCard.IsVisible = false;
        var form = new StackPanel
        {
            Margin = new Thickness(25, 40, 25, 15),
            Children = { filters, picker, buttons }
        };
        sheet.Children.Add(D.Card(new Grid { Children = { header, form } }, new Thickness(0)));
        sheet.Children.Add(work.Message);
        sheet.Children.Add(projects);
        sheet.Children.Add(pagination);
        sheet.Children.Add(loadingCard);

        void Match()
        {
            var profile = ResourceFiles.Profile(context);
            game.Set(profile.Game);
            if (loaderKind) loader.Set(LoaderOptions.AutoFilter(profile.Loader));
        }

        Query ReadQuery()
        {
            var query = new Query(kind, sources[Math.Max(0, source.SelectedIndex)], search.Text?.Trim() ?? "",
                game.Values,loaderKind ? loader.Values : [], category.Values);
            return strict.IsChecked == true && query.Loaders.Length > 0 ? query with { StrictLoader = true } : query;
        }

        async void Changed()
        {
            if (!attached) return;
            debounce?.Cancel();
            if (requestedPage == 0 && requested == ReadQuery() && pending?.IsCancellationRequested != true && !loadingView.IsError && !loadingView.Running) return;
            pending?.Cancel();
            using var delay = new CancellationTokenSource();
            debounce = delay;
            try
            {
                await Task.Delay(350,delay.Token);
                if (attached && !delay.IsCancellationRequested) Search(0);
            }
            catch (OperationCanceledException) when (delay.IsCancellationRequested) { }
            finally { if (debounce == delay) debounce = null; }
        }
        async void Search(int page, bool reuse = false)
        {
            debounce?.Cancel();
            if (!attached) return;
            var next = reuse && previous != null ? previous : ReadQuery();
            if (pending is { IsCancellationRequested:false } && next == requested && page == requestedPage && loadingView.Running) return;
            requested = next;
            requestedPage = page;
            pending?.Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            var ct = request.Token;
            var query = next;
            work.Message.Text = "";
            loadingView.IsError = false;
            loadingView.Text = loadingText;
            loadingView.Running = true;
            loadingCard.IsVisible = true;
            projects.IsVisible = pagination.IsVisible = false;
            try
            {
                var found = await (searchProvider ?? catalog.SearchAsync)(query, page, ct);
                ct.ThrowIfCancellationRequested();
                page = found.ActualPage ?? page;
                previous = query;
                var displayed = new Dictionary<Project,TextBlock>();
                results.Children.Clear();
                pager.Children.Clear();
                foreach (var project in found.Projects)
                {
                    var row = D.Surface(ProjectSummary(project,false,displayed), () => ShowProject(project,query));
                    var quick = QuickAction(project,installs);
                    results.Children.Add(quick == null ? row : D.Line("*,Auto",row,quick));
                }
                if (found.Projects.Count == 0)
                {
                    results.Children.Add(Label(T("未找到匹配的项目", "No matching projects", "沒有符合的專案"), 14,true));
                    results.Children.Add(D.Caption(T("试试更短的名称、减少筛选条件或切换来源。",
                        "Try a shorter name, fewer filters or another source.", "試試較短的名稱、減少篩選條件或切換來源。"),13,true));
                }
                void PageButton(string path, string text, bool enabled, int destination, double size, Thickness margin)
                {
                    var iconSize = size - 10;
                    var glyph = D.Glyph(path, iconSize, iconSize);
                    glyph.Stretch = Stretch.Uniform;
                    glyph.Stroke = null;
                    glyph.Fill = D.Ink;
                    var button = D.Surface(glyph, () => Search(destination, true));
                    button.Width = button.Height = size;
                    button.Margin = margin;
                    button.CornerRadius = new CornerRadius(1000);
                    button.IsEnabled = enabled;
                    button.Opacity = enabled ? 1 : .2;
                    ToolTip.SetTip(button, text);
                    pager.Children.Add(button);
                }
                PageButton("M496.213333 329.856L315.306667 510.848l180.992 181.077333a42.666667 42.666667 0 1 1-60.330667 60.330667l-211.2-211.2a42.453333 42.453333 0 0 1-11.818667-22.613333l-0.597333-5.034667v-5.034667a42.496 42.496 0 0 1 12.373333-27.648l211.2-211.2a42.666667 42.666667 0 0 1 60.373334 60.330667z m298.666667 0l-180.949333 180.992 180.992 181.077333a42.666667 42.666667 0 1 1-60.330667 60.330667l-211.2-211.2a42.453333 42.453333 0 0 1-11.818667-22.613333l-0.597333-5.034667v-5.034667a42.496 42.496 0 0 1 12.373333-27.648l211.2-211.2a42.666667 42.666667 0 0 1 60.373334 60.330667z", T("第一页", "First", "第一頁"),
                    page > 1, 0, 22, new Thickness(0, 0.5, 5, 0.5));
                PageButton("M650.752 278.357333l-241.322667 241.365334 241.322667 241.365333a42.666667 42.666667 0 1 1-60.330667 60.330667l-271.530666-271.530667a42.453333 42.453333 0 0 1-11.818667-22.613333l-0.597333-5.034667v-5.034667a42.496 42.496 0 0 1 12.416-27.648l271.530666-271.530666a42.666667 42.666667 0 0 1 60.330667 60.330666z", T("上一页", "Previous", "上一頁"),
                    page > 0, page - 1, 23, new Thickness(0, 0, 5, 0));
                var pageNumber = Label((page + 1).ToString(), 15);
                pageNumber.Margin = new Thickness(8, 0, 13, 0);
                pageNumber.Foreground = Application.Current?.Resources["ColorBrush3"] as IBrush;
                pager.Children.Add(pageNumber);
                var rightEnabled = found.HasMore;
                PageButton("M404.309333 278.357333l241.322667 241.365334-241.322667 241.365333a42.666667 42.666667 0 1 0 60.330667 60.330667l271.530667-271.530667a42.453333 42.453333 0 0 0 11.818666-22.613333l0.597334-5.034667v-5.034667a42.496 42.496 0 0 0-12.416-27.648L464.64 218.026667a42.666667 42.666667 0 0 0-60.330667 60.330666z", T("下一页", "Next", "下一頁"),
                    rightEnabled, page + 1, 23, new Thickness(0, 0, 30, 0));
                projects.IsVisible = true;
                pagination.IsVisible = page > 0 || found.HasMore;
                view.Offset = default;
                loadingView.Running = false;
                loadingCard.IsVisible = false;
                Navigation.PageMotion.Enter(projects, false);
                if (Translate && searchProvider == null)
                    await descriptions.Translate(found.Projects,(p,text) =>
                    {
                        if (!ct.IsCancellationRequested && Translate && displayed.TryGetValue(p,out var field))
                            ShowTranslation(field,p,text);
                    },ct);
            }
            catch (Exception) when (ct.IsCancellationRequested) { }
            catch (Exception ex)
            {
                failedPage = page;
                failedReuse = reuse;
                string message = work.Describe(ex);
                loadingView.Running = false;
                loadingView.IsError = true;
                loadingView.TextError = message;
            }
            finally
            {
                if (pending == request) pending = null;
            }
        }
        changed = Changed;
        strict.IsCheckedChanged += (_, _) => Changed();
        search.PropertyChanged += (_,e) => { if (e.Property == TextBox.TextProperty) Changed(); };
        source.SelectionChanged += (_,_) => Changed();

        loadingCard.PointerReleased += (_, e) =>
        {
            if (loadingView.IsError && e.InitialPressMouseButton == MouseButton.Left)
                Search(failedPage, failedReuse);
        };

        void Reset()
        {
            search.Text = "";
            source.SelectedIndex = kind == Kind.World ? 1 : 0;
            game.Set();
            loader.Set();
            category.Set();
            strict.IsChecked = false;
            Search(0);
        }
        buttons.Children.Add(strict);
        buttons.Children.Add(Command(T("搜索", "Search", "搜尋"), () => Search(0), true));
        buttons.Children.Add(Command(T("重置条件", "Reset filters", "重設條件"), Reset));
        if (kind == Kind.Modpack)
            buttons.Children.Add(Command(T("安装已有整合包", "Import pack", "安裝已有整合包"), () => work.Run(async token =>
            {
                if (await context.ChooseFileAsync() is not { } path) return;
                token.ThrowIfCancellationRequested();
                await context.Window.Run(job => new Packs(context, catalog).Install(path, job));
            })));
        foreach (var button in buttons.Children.OfType<Button>())
        {
            button.Height = 35;
            button.Padding = new Thickness(13, 0);
            button.Margin = new Thickness(0, 0, 20, 0);
        }
        void Submit(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = game.Toggle.Focus(NavigationMethod.Tab);
                return;
            }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Search(0);
        }
        search.KeyDown += Submit;
        string? lastServer = null;
        view.Loaded += (_, _) =>
        {
            attached = true;
            bool fresh = previous == null || previous != ReadQuery() || loadingView.Running;
            if (pendingSearches.Remove(kind, out string? keyword))
            {
                search.Text = keyword;
                source.SelectedIndex = kind == Kind.World ? 1 : 0;
                category.Set();
                Match();
                fresh = true;
            }
            if (kind == Kind.Plugin && JimmServerStore.PreferredPluginServerId is { Length: > 0 } preferred && preferred != lastServer)
            {
                var servers = new JimmServerStore(LegacyDirectories.Resolve(context.Data, "Servers"));
                var profile = servers.PluginServers().FirstOrDefault(x => x.Id == preferred);
                if (profile != null)
                {
                    lastServer = preferred;
                    game.Set(profile.Version);
                    fresh = true;
                }
            }
            if (fresh) Search(0);
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            attached = false;
            debounce?.Cancel();
            pending?.Cancel();
            work.Cancel();
            installs.Cancel();
        };
        return view;
    }
}
