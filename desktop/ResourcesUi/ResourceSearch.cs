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

    private Control ProjectSummary(Project project, bool full)
    {
        var body = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var title = D.Caption(project.Name, 15);
        title.FontWeight = FontWeight.SemiBold;
        var count = project.Downloads >= 10000 && context.Language != "en-US"
            ? (project.Downloads / 10000d).ToString("0.#") + T(" 万", "", " 萬") : project.Downloads.ToString("N0");
        var meta = D.Caption($"{project.Source}    {project.Author}    ↓ {count}", 12, true);
        var description = Label(project.Description, 13);
        description.TextTrimming = TextTrimming.CharacterEllipsis;
        if (!full) description.MaxLines = 2;
        body.Children.Add(title);
        body.Children.Add(description);
        body.Children.Add(meta);
        var box = new Border { Padding = full ? new Thickness(0) : new Thickness(10, 9), Child = WithIcon(project, body) };
        return box;
    }

    private Control Browse(Kind kind)
    {
        var work = new Work(context);
        var sheet = D.Sheet();
        var view = new ScrollViewer { Content = sheet };
        string all = T("全部", "All", "全部");
        var header = Label(SearchTitle(kind), 14, true);
        header.Margin = new Thickness(15, 0, 0, 0);
        var search = new TextBox { MinHeight = 28, FontSize = 13, Padding = new Thickness(7, 2) };
        var sources = new List<Source> { Source.All, Source.CurseForge, Source.Modrinth };
        if (kind == Kind.Mod) sources.Add(Source.Builder);
        var source = Options(sources.Select(x => x switch
        {
            Source.All => all, Source.Builder => T("构筑者", "Builder", "構築者"), _ => x.ToString()
        }).ToArray());
        if (kind == Kind.World) { source.SelectedIndex = 1; source.IsEnabled = false; }
        string anyVersion = T("全部 (也可自行输入)", "All (or enter a version)", "全部 (也可自行輸入)");
        var game = Options([anyVersion, "26.2", "26.1", "1.21.11", "1.21.8", "1.21.4", "1.21.1", "1.20.1",
            "1.19.2", "1.18.2", "1.16.5", "1.12.2", "1.7.10"], true);
        bool showLoader = kind is Kind.Mod or Kind.Modpack or Kind.Plugin;
        string[] loaders = kind == Kind.Plugin
            ? [T("任意服务端", "Any server", "任意伺服器"), "Paper", "Spigot", "Bukkit", "Purpur", "Folia"]
            : [T("任意 Mod 加载器", "Any mod loader", "任意 Mod 載入器"), "Forge", "NeoForge", "Fabric", "LiteLoader", "Quilt"];
        var loader = Options(loaders);
        loader.IsVisible = showLoader;
        loader.Margin = new Thickness(10, 0, 0, 0);
        var categories = Categories(kind);
        var category = Options([all, .. categories.Select(c => c.Name)], true);
        var filters = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,1.3*,1.2*,36,Auto,1.18*"),
            RowDefinitions = new RowDefinitions("Auto,9,Auto"),
            Margin = new Thickness(25, 0, 25, 14)
        };
        void Field(Control control, int col, int row, int span = 1)
        {
            if (control is TextBlock) control.Margin = new Thickness(0, 0, 14, 0);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, col);
            Grid.SetColumnSpan(control, span);
            filters.Children.Add(control);
        }
        Field(Label(T("名称", "Name", "名稱"), 13), 0, 0);
        Field(search, 1, 0, 2);
        Field(Label(T("来源", "Source", "來源"), 13), 4, 0);
        Field(source, 5, 0);
        Field(Label(T("版本", "Version", "版本"), 13), 0, 2);
        Field(game, 1, 2, showLoader ? 1 : 2);
        if (showLoader) Field(loader, 2, 2);
        Field(Label(T("类型", "Type", "類型"), 13), 4, 2);
        Field(category, 5, 2);

        var results = new StackPanel();
        var projects = D.Card(results, new Thickness(12));
        var pager = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var pagination = D.Card(pager, new Thickness(12, 4));
        pagination.HorizontalAlignment = HorizontalAlignment.Center;
        projects.IsVisible = pagination.IsVisible = false;
        Query? previous = null;
        var buttons = new WrapPanel { Margin = new Thickness(25, 0, 12, 15) };
        var cancel = Command(T("取消", "Cancel", "取消"), work.Cancel, false, 60);
        cancel.IsVisible = false;
        var status = new StackPanel { Spacing = 7, Margin = new Thickness(25, 0, 25, 0) };
        status.Children.Add(work.Activity);
        status.Children.Add(work.Message);
        work.Message.IsVisible = false;
        work.Message.FontSize = 13;
        work.Message.Margin = new Thickness(0, 0, 0, 10);
        work.Message.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) work.Message.IsVisible = !string.IsNullOrWhiteSpace(work.Message.Text);
        };
        work.Activity.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty) cancel.IsVisible = work.Activity.IsVisible;
        };
        var title = D.Line("*,Auto", header, cancel);
        title.Height = 40;
        var form = new StackPanel { Children = { title, filters, buttons, status } };
        sheet.Children.Add(D.Card(form, new Thickness(0)));
        sheet.Children.Add(projects);
        sheet.Children.Add(pagination);

        void Match()
        {
            var profile = ResourceFiles.Profile(context);
            game.Text = profile.Game;
            loader.SelectedIndex = Math.Max(0, Array.FindIndex(loaders, x => x.Equals(profile.Loader, StringComparison.OrdinalIgnoreCase)));
        }

        Query ReadQuery()
        {
            string version = game.Text?.Trim() ?? "";
            string type = category.Text?.Trim() ?? "";
            var selected = categories.FirstOrDefault(c => c.Name == type);
            return new Query(kind, sources[Math.Max(0, source.SelectedIndex)], search.Text?.Trim() ?? "",
                version == anyVersion ? "" : version, loader.SelectedIndex > 0 ? loaders[loader.SelectedIndex] : "",
                type == all ? "" : selected.Tag ?? type);
        }

        void Search(int page, bool reuse = false) => work.Run(async ct =>
        {
            var query = reuse && previous != null ? previous : ReadQuery();
            var found = await catalog.SearchAsync(query, page, ct);
            previous = query;
            results.Children.Clear();
            pager.Children.Clear();
            work.Message.Text = string.Join("\n", found.Errors);
            foreach (var project in found.Projects)
            {
                var row = D.Surface(ProjectSummary(project, false), () => ShowProject(project, query));
                results.Children.Add(row);
            }
            if (found.Projects.Count == 0)
                results.Children.Add(Label(T("未找到匹配的项目", "No matching projects", "沒有符合的專案"), 13));
            void PageButton(string path, string text, bool enabled, int destination)
            {
                var button = D.Surface(D.Glyph(path, 12, 12), () => Search(destination, true));
                button.Width = button.Height = 28;
                button.IsEnabled = enabled;
                button.Opacity = enabled ? 1 : .25;
                ToolTip.SetTip(button, text);
                pager.Children.Add(button);
            }
            PageButton("M1,1 V13 M12,1 L5,7 12,13", T("第一页", "First", "第一頁"), page > 0, 0);
            PageButton("M9,1 L3,7 9,13", T("上一页", "Previous", "上一頁"), page > 0, page - 1);
            pager.Children.Add(Label((page + 1).ToString(), 14, true));
            PageButton("M3,1 L9,7 3,13", T("下一页", "Next", "下一頁"), found.HasMore, page + 1);
            projects.IsVisible = true;
            pagination.IsVisible = page > 0 || found.HasMore;
            view.Offset = default;
        });

        void Reset()
        {
            search.Text = "";
            source.SelectedIndex = kind == Kind.World ? 1 : 0;
            game.SelectedIndex = loader.SelectedIndex = category.SelectedIndex = 0;
            game.Text = anyVersion;
            category.Text = all;
            Search(0);
        }
        buttons.Children.Add(Command(T("搜索", "Search", "搜尋"), () => Search(0), true));
        buttons.Children.Add(Command(T("重置条件", "Reset filters", "重設條件"), Reset));
        if (kind is Kind.Modpack or Kind.World)
        {
            string import = kind == Kind.Modpack ? T("安装已有整合包", "Import pack", "安裝已有整合包") : T("导入世界", "Import world", "匯入世界");
            buttons.Children.Add(Command(import, () => work.Run(async token =>
            {
                if (await context.ChooseFileAsync() is not { } path) return;
                if (kind == Kind.World) context.Status(await Packs.InstallWorld(path, context.Instance, token));
                else await new Packs(context, catalog).Install(path, token);
            })));
        }
        if (kind == Kind.Modpack)
            buttons.Children.Add(Command(T("导出", "Export", "匯出"), ShowExport, false, 62));
        else if (kind != Kind.Plugin)
        {
            var match = Command(T("匹配实例", "Use instance", "符合實例"), () => work.Run(_ =>
            {
                Match();
                return Task.CompletedTask;
            }), false, 80);
            match.Classes.Add("link");
            buttons.Children.Add(match);
        }
        filters.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Search(0); } };
        string? lastServer = null;
        view.Loaded += (_, _) =>
        {
            bool fresh = previous == null;
            if (kind == Kind.Mod && searchForInstance)
            {
                searchForInstance = false;
                search.Text = "";
                source.SelectedIndex = category.SelectedIndex = 0;
                category.Text = all;
                Match();
                fresh = true;
            }
            if (kind == Kind.Plugin && JimmServerStore.PreferredPluginServerId is { Length: > 0 } preferred && preferred != lastServer)
            {
                var servers = new JimmServerStore(Path.Combine(context.Data, "Servers"));
                var profile = servers.PluginServers().FirstOrDefault(x => x.Id == preferred);
                if (profile != null)
                {
                    lastServer = preferred;
                    game.Text = profile.Version;
                    fresh = true;
                }
            }
            if (fresh) Search(0);
        };
        view.DetachedFromVisualTree += (_, _) => work.Cancel();
        return view;
    }
}
