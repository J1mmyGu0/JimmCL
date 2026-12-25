using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;
using Icons = JimmCL.Desktop.Clients.InstanceIcons;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    InstancePresentation? display;
    InstancePresentation VersionDisplay => display ??= new(ctx);
    IBrush InstanceAccent => Application.Current?.Resources["JimmBlue"] as IBrush ?? UiKit.Accent;

    static readonly Dictionary<string,Geometry> instancePaths = [];
    static Control InstanceGlyph(string data, IBrush brush, int size = 16)
    {
        if (!instancePaths.TryGetValue(data, out var shape))
        {
            try { shape = Geometry.Parse(data); }
            catch (FormatException) { shape = Geometry.Parse("M0,0 H16 V16 H0 Z M2,2 V14 H14 V2 Z"); }
            instancePaths[data] = shape;
        }
        return new Avalonia.Controls.Shapes.Path
        {
            Width = size, Height = size, Data = shape, Fill = brush, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
    }

    internal Control VersionIcon(string name, int size = 32)
    {
        if (name == "Lunar") return InstanceGlyph(Icons.Lunar, Brushes.Black, size);
        if (!Path.IsPathFullyQualified(name) && name != "Horizon")
            return DownloadStyle.Icon("Blocks/" + name, size);
        var path = Path.IsPathFullyQualified(name) ? name : Path.Combine(AppContext.BaseDirectory, "Images",
            name == "Horizon" ? "Icons" : "Blocks", name + ".png");
        try
        {
            if (!icons.TryGetValue(path, out var icon) && File.Exists(path))
            {
                using var source = File.OpenRead(path);
                icon = Bitmap.DecodeToWidth(source, 96);
                icons[path] = icon;
            }
            if (icon != null) return new Image { Source = icon, Width = size, Height = size, Stretch = Stretch.Uniform };
        }
        catch (Exception) { /* An obsolete custom icon should not block game selection. */ }
        return InstanceGlyph(Icons.Overview, InstanceAccent, size);
    }

    static string DefaultIcon(string loader) => loader switch
    {
        "Fabric" or "Quilt" => "Fabric", "Forge" => "Anvil", "NeoForge" => "NeoForge", _ => "Grass"
    };

    internal string JavaIconName(string id)
    {
        var saved = VersionDisplay.Get(Path.Combine(ctx.Root, "versions", id)).Icon;
        return string.IsNullOrWhiteSpace(saved) ? DefaultIcon(ctx.Describe(id).Loader) : saved;
    }

    static Control VersionSplit(int width, StackPanel menu, Control content)
    {
        var grid = new Grid { ColumnDefinitions = new($"{width},*") };
        grid.Children.Add(new Border
        {
            Background = Brushes.White, Child = new ScrollViewer { Content = menu },
            BoxShadow = BoxShadows.Parse("1 0 4 0 #100B2044")
        });
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        return grid;
    }

    static TextBlock TrimLabel(string value, int size = 13) => new()
    {
        Text = value, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    static Control PairLabel(string title, string hint)
    {
        var line = TrimLabel(hint, 12);
        line.Opacity = .67;
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { TrimLabel(title, 14), line } };
    }

    static void FlatButton(Button b)
    {
        b.Classes.Add("flat");
        b.BorderThickness = new Thickness(0);
        b.CornerRadius = new CornerRadius(3);
        b.Padding = default;
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
    }

    Button VersionTool(string title, string path, Func<Task> click, bool selected = false)
    {
        var b = ActionButton(title, click);
        FlatButton(b);
        b.Width = b.Height = 30;
        b.MinHeight = b.MinWidth = 0;
        b.Content = InstanceGlyph(path, selected ? InstanceAccent : Brushes.DimGray, 15);
        ToolTip.SetTip(b, title);
        return b;
    }

    Button VersionNav(string name, Func<Task> activate, bool selected = false, string sub = "", Control? icon = null)
    {
        var b = ActionButton(name, activate);
        FlatButton(b);
        b.Height = !string.IsNullOrEmpty(sub) ? 40 : 36;
        var grid = new Grid { ColumnDefinitions = new("4,Auto,*") };
        if (selected)
        {
            b.Foreground = InstanceAccent;
            b.Background = new SolidColorBrush(Color.FromArgb(18, 55, 113, 191));
            grid.Children.Add(new Border { Background = InstanceAccent, Height = 24, CornerRadius = new CornerRadius(2) });
        }
        if (icon != null)
        {
            icon.Margin = new Thickness(13,0,0,0);
            Grid.SetColumn(icon, 1);
            grid.Children.Add(icon);
        }
        var text = string.IsNullOrEmpty(sub) ? TrimLabel(name,14) : PairLabel(name,sub);
        text.Margin = new Thickness(11,0,6,0);
        Grid.SetColumn(text,2);
        grid.Children.Add(text);
        b.Content = grid;
        ToolTip.SetTip(b, string.IsNullOrEmpty(sub) ? name : name + "\n" + sub);
        return b;
    }

    async Task<string?> AskInstanceText(string title, string value, int length = 80)
    {
        var box = Field(value);
        box.MaxLength = length;
        var dialog = new Window { Title = title, Width = 445, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var save = Click(T("确定","OK","確定"), () => dialog.Close(box.Text?.Trim() ?? ""));
        save.IsDefault = true;
        var cancelButton = Click(T("取消","Cancel","取消"), () => dialog.Close());
        cancelButton.IsCancel = true;
        var actions = Row(cancelButton,save);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var body = Column(Text(title,17),box,actions);
        body.Margin = new Thickness(20);
        dialog.Content = body;
        dialog.Opened += (_,_) => { box.Focus(); box.SelectAll(); };
        return await dialog.ShowDialog<string?>(this);
    }

    sealed record VersionChoice(string Title, string Info, string Image, string Category, bool Favorite,
        Action Activate, Func<Task> Settings, Action Star, Action? Folder = null, Func<Task>? Delete = null, string Loader = "");

    Task OpenVersionDetails()
    {
        var title = clients.Selected()?.Name ?? DisplayName(ctx.Version,ctx.For(ctx.Version));
        ShowDetail(title,InstanceOptions());
        return Task.CompletedTask;
    }

    Control VersionRow(VersionChoice entry, Action refresh)
    {
        var grid = new Grid { ColumnDefinitions = new("*,Auto"), Height = 46 };
        var label = VersionStrip(entry.Title,entry.Info,entry.Image);
        var choice = Click(entry.Title, entry.Activate);
        FlatButton(choice);
        choice.Content = label;
        ToolTip.SetTip(choice, entry.Title + "\n" + entry.Info);
        grid.Children.Add(choice);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        void Visibility() => tools.Opacity = grid.IsPointerOver || grid.IsKeyboardFocusWithin ? 1 : 0;
        grid.PointerEntered += (_,_) => tools.Opacity = 1;
        grid.PointerExited += (_,_) => Visibility();
        grid.GotFocus += (_,_) => Visibility();
        grid.LostFocus += (_,_) => Visibility();
        tools.Children.Add(VersionTool(entry.Favorite ? T("取消收藏","Unfavorite","取消收藏") : T("收藏","Favorite","收藏"),
            entry.Favorite ? Icons.LikeFill : Icons.LikeLine, () => { entry.Star(); refresh(); return Task.CompletedTask; },entry.Favorite));
        tools.Children.Add(VersionTool(T("版本设置","Version settings","版本設定"), Icons.Setup,entry.Settings));
        if (entry.Folder != null)
            tools.Children.Add(VersionTool(T("版本文件夹","Version folder","版本資料夾"),
                "M0 3 H9 L12 6 H24 V8 H6 L1 21 H0 Z M7 10 H27 L23 22 H2 Z", () => { entry.Folder(); return Task.CompletedTask; }));
        if (entry.Delete != null) tools.Children.Add(VersionTool(T("删除版本","Delete version","刪除版本"), Icons.Delete,entry.Delete));
        Grid.SetColumn(tools,1);
        grid.Children.Add(tools);
        return grid;
    }

    Grid VersionStrip(string name, string info, string icon)
    {
        var strip = new Grid { ColumnDefinitions = new("46,*"), Height = 42 };
        strip.Children.Add(VersionIcon(icon, icon == "Lunar" ? 23 : 32));
        var label = PairLabel(name,info);
        Grid.SetColumn(label,1);
        strip.Children.Add(label);
        return strip;
    }

    Control VersionGroup(string title, VersionChoice[] choices, bool collapsed, Action refresh)
    {
        var section = new DownloadStyle.Fold(title, list =>
        {
            foreach (var choice in choices) list.Children.Add(VersionRow(choice,refresh));
        });
        section.Expand(!collapsed);
        return section.View;
    }

    Control EmptyVersions()
    {
        var title = TrimLabel(T("无可用版本","No versions available","無可用版本"),19);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Foreground = InstanceAccent;
        var download = ActionButton(T("下载游戏","Download game","下載遊戲"), () => Navigate("install"));
        download.HorizontalAlignment = HorizontalAlignment.Center;
        download.Foreground = download.BorderBrush = InstanceAccent;
        download.MinWidth = 140;
        download.Height = 35;
        var hint = Text(T("未找到任何版本的游戏，请先下载任意版本的游戏。\n若有已存在的游戏，请在左边的列表中选择“添加已有文件夹”，选择 .minecraft 文件夹将其导入。",
            "Download a Minecraft version to get started.\nIf you already have the game, choose Add existing folder on the left and select its .minecraft folder.",
            "未找到任何版本的遊戲，請先下載任意版本的遊戲。\n若已有遊戲，請在左邊的清單中選擇「新增現有資料夾」，選擇 .minecraft 資料夾將其匯入。"));
        hint.Margin = new Thickness(10,5);
        var card = Card(title,new Border { Height = 2, Background = InstanceAccent },hint,download);
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.Margin = new Thickness(40);
        card.Padding = new Thickness(20,17);
        return card;
    }

    string FolderName(string folder)
    {
        if (folder == Path.Combine(ctx.Data,".minecraft")) return T("当前文件夹","Current folder","目前資料夾");
        var info = new DirectoryInfo(folder);
        return info.Name == ".minecraft" ? info.Parent?.Name ?? info.Name : info.Name;
    }

    void SelectGameFolder(string path)
    {
        if (operation != null) throw new InvalidOperationException(T("请等待任务完成。","Wait for active tasks to finish.","請等候工作完成。"));
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        if (path != ctx.Root)
        {
            var first = new GameEngine(path).Installed().FirstOrDefault() ?? "";
            S.Root = path;
            S.Version = first;
        }
        clients.SelectJava();
        ctx.Save();
        cached.Clear();
    }

    async Task AddGameFolder(bool create)
    {
        if (operation != null || await ctx.ChooseFolderAsync() is not { } folder) return;
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Path.GetFileName(target).Equals(".minecraft",StringComparison.OrdinalIgnoreCase) &&
            (create || (!Directory.Exists(Path.Combine(target,"versions")) && Directory.Exists(Path.Combine(target,".minecraft")))))
            target = Path.Combine(target,".minecraft");
        var name = await AskInstanceText(T("文件夹名称","Folder name","資料夾名稱"), FolderName(target));
        if (name == null) return;
        if (create) Directory.CreateDirectory(target);
        SelectGameFolder(target);
        VersionDisplay.Get(target).Label = name;
        VersionDisplay.Save();
        RefreshPage();
    }

    async Task ImportGameArchive()
    {
        if (!await AcceptTerms(true) || await ctx.ChooseFileAsync() is not { } path) return;
        await Run(async ct =>
        {
            await new Packs(ctx,new Catalog(ctx)).Install(path, ct);
            clients.SelectJava();
            cached.Clear();
            ShowHome();
        });
    }

    Control FolderEntry(string path, bool selected, Action switchFolder, Action refresh)
    {
        var info = VersionDisplay.Get(path);
        var name = string.IsNullOrWhiteSpace(info.Label) ? FolderName(path) : info.Label;
        var entry = VersionNav(name, () => { switchFolder(); return Task.CompletedTask; },selected,path);
        var menu = new ContextMenu();
        void Option(string title, Func<Task> action)
        {
            var item = new MenuItem { Header = title };
            item.Click += async (_,_) =>
            {
                try { await action(); }
                catch (Exception ex) { Report(ex.Message); }
            };
            menu.Items.Add(item);
        }
        Option(T("重命名","Rename","重新命名"), async () =>
        {
            if (await AskInstanceText(T("文件夹名称","Folder name","資料夾名稱"),name) is not { } value) return;
            info.Label = value;
            VersionDisplay.Save();
            refresh();
        });
        Option(T("打开","Open","開啟"), () => { ctx.Open(path); return Task.CompletedTask; });
        Option(T("刷新","Refresh","重新整理"), () => { refresh(); return Task.CompletedTask; });
        if (S.Folders.Count > 1)
            Option(T("移出列表","Remove from list","移出清單"),async () =>
            {
                if (!await ctx.ConfirmAsync(T("将此文件夹移出列表？磁盘上的游戏文件将保留。","Remove this folder from the list? Files on disk will be kept.","將此資料夾移出清單？磁碟上的遊戲檔案會保留。") + "\n" + path)) return;
                if (ctx.Root == path) SelectGameFolder(S.Folders.First(f => f != path && Directory.Exists(f)));
                S.Folders.Remove(path);
                ctx.Save();
                RefreshPage();
            });
        entry.ContextMenu = menu;
        var options = VersionTool(T("文件夹设置","Folder options","資料夾設定"), Icons.Setup,() => { menu.Open(entry); return Task.CompletedTask; });
        var grid = new Grid { ColumnDefinitions = new("*,Auto") };
        grid.Children.Add(entry);
        Grid.SetColumn(options,1);
        grid.Children.Add(options);
        options.Opacity = 0;
        grid.PointerEntered += (_,_) => options.Opacity = 1;
        grid.PointerExited += (_,_) => options.Opacity = 0;
        return grid;
    }

    static TextBlock FolderGroup(string name)
    {
        var title = TrimLabel(name,12);
        title.Margin = new Thickness(13,18,5,4);
        title.Opacity = .6;
        return title;
    }

    Control Instances()
    {
        var menu = new StackPanel();
        var body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var screen = VersionSplit(250,menu,body);
        string view = clients.Selected()?.Kind ?? "java";
        var preferences = clients.Preferences;
        bool hidden = false;
        int revision = 0;
        void HotKey(object? sender,KeyEventArgs e)
        {
            if (view != "java" || e.Key != Key.F11) return;
            e.Handled = true;
            hidden = !hidden;
            Render();
        }
        screen.AttachedToVisualTree += (_,_) =>
        {
            AddHandler(KeyDownEvent,HotKey,RoutingStrategies.Tunnel);
            Render();
        };
        screen.DetachedFromVisualTree += (_,_) => { RemoveHandler(KeyDownEvent,HotKey); revision++; };

        async void Render()
        {
            int currentRevision = ++revision;
            try
            {
                var loading = new MyLoading
                {
                    Text = T("正在获取版本列表","Loading versions","正在取得版本清單"),
                    Foreground = Blue
                };
                var loadingCard = new MyCard
                {
                    Child = loading, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40),
                    Padding = new Thickness(20, 20, 20, 17)
                };
                body.Content = loadingCard;
                menu.Children.Clear();
                menu.Children.Add(FolderGroup(T("文件夹列表","Folders","資料夾清單")));
                foreach (string path in S.Folders.ToArray())
                    menu.Children.Add(FolderEntry(path,view == "java" && path == ctx.Root,() =>
                    {
                        SelectGameFolder(path); view = "java"; hidden = false; Render();
                    },Render));
                if (clients.LunarClient.FindLauncher(preferences.LunarLauncherPath) != null || view == "lunar")
                    menu.Children.Add(VersionNav(T("Lunar 版本","Lunar versions","Lunar 版本"),
                        () => { view = "lunar"; Render(); return Task.CompletedTask; },view == "lunar", icon: VersionIcon("Lunar",22)));
                if (clients.Store.HasInstalledBuild() || view == "horizon")
                    menu.Children.Add(VersionNav(T("Horizon 版本","Horizon versions","Horizon 版本"),
                        () => { view = "horizon"; Render(); return Task.CompletedTask; },view == "horizon","JimmCL/.horizionminecraft",VersionIcon("Horizon",23)));
                menu.Children.Add(FolderGroup(T("添加或导入","Add or import","新增或匯入")));
                void ActionRow(string title, string glyph, Func<Task> click) =>
                    menu.Children.Add(VersionNav(title,click,icon:InstanceGlyph(glyph,Brushes.DimGray)));
                ActionRow(T("新建 .minecraft 文件夹","New .minecraft folder","新增 .minecraft 資料夾"),Icons.Create,() => AddGameFolder(true));
                ActionRow(T("添加已有文件夹","Add existing folder","新增現有資料夾"),Icons.Add,() => AddGameFolder(false));
                ActionRow(T("导入整合包","Import modpack","匯入整合包"),Icons.Import,ImportGameArchive);
                var items = new List<VersionChoice>();
                var favorites = T("收藏夹","Favorites","收藏夾");
                string groupName;
                if (view == "lunar")
                {
                    groupName = T("Lunar 版本","Lunar versions","Lunar 版本");
                    var profiles = await Task.Run(clients.LunarClient.ReadProfiles);
                    if (revision != currentRevision) return;
                    foreach (var lunar in profiles)
                    {
                        bool star = preferences.IsLunarFavorite(lunar.Id);
                        void Select() => preferences.Select(profile:lunar.Id);
                        items.Add(new(lunar.Name, lunar.GameVersion, "Lunar", groupName,star,
                            () => { Select(); ShowHome(); }, () => { Select(); return OpenVersionDetails(); },
                            () => preferences.SetLunarFavorite(lunar.Id,!star)));
                    }
                    if (items.Count == 0)
                    {
                        body.Content = Scroll(Card(Text(groupName,17),Text(T("请先打开 Lunar Client 以初始化版本列表。",
                            "Open Lunar Client once to initialize its profile list.","請先開啟 Lunar Client 以初始化版本清單。")),
                            ActionButton(T("打开 Lunar Client","Open Lunar Client","開啟 Lunar Client"), () => OpenLunar(null))));
                        return;
                    }
                }
                else if (view == "horizon")
                {
                    groupName = T("Horizon 版本","Horizon versions","Horizon 版本");
                    var builds = await Task.Run(clients.Store.GetInstalledBuilds);
                    if (revision != currentRevision) return;
                    foreach (var build in builds)
                    {
                        bool star = preferences.IsHorizonFavorite(build.Tag);
                        var info = "Minecraft " + build.MinecraftVersion + " · " + (build.BuildTag == build.Tag ?
                            "JimmCL/.horizionminecraft" : T("同版本实例","Additional instance","同版本實例"));
                        void Select() => preferences.Select(build.Tag);
                        items.Add(new(build.Name, info, "Horizon", groupName,star,
                            () => { Select(); ShowHome(); }, () => { Select(); return OpenVersionDetails(); },
                            () => preferences.SetHorizonFavorite(build.Tag,!star),
                            Delete: async () => { if (await RemoveHorizon(build)) RefreshPage(); }));
                    }
                    if (items.Count == 0)
                    {
                        body.Content = Scroll(Card(Text(groupName,17),ActionButton(T("下载 Horizon","Download Horizon","下載 Horizon"), () => Navigate("horizon"))));
                        return;
                    }
                }
                else
                {
                    string folder = ctx.Root;
                    var metadata = await Task.Run(() => ReadInstalledVersions(folder));
                    if (revision != currentRevision || folder != ctx.Root) return;
                    foreach (var entry in metadata)
                    {
                        var id = entry.Id;
                        var path = Path.Combine(folder,"versions",id);
                        var custom = VersionDisplay.Get(path);
                        var settings = ctx.For(id);
                        int category = custom.Category is >= 1 and <= 5 ? custom.Category : entry.Category;
                        if ((category == 1) != hidden) continue;
                        string description = string.IsNullOrWhiteSpace(custom.Description) ? entry.Info : custom.Description;
                        string image = string.IsNullOrWhiteSpace(custom.Icon) ? entry.Image : custom.Icon;
                        items.Add(new(DisplayName(id,settings),description,image,category.ToString(),settings.Favorite,
                            () => Activate(id),() =>
                            {
                                clients.SelectJava(); ctx.SelectVersion(id); cached.Clear();
                                return OpenVersionDetails();
                            },
                            () => { settings.Favorite = !settings.Favorite; ctx.Save(); },() => ctx.Open(path),Loader:entry.Loader));
                    }
                    if (items.Count == 0)
                    {
                        body.Content = hidden ? Scroll(Card(Text(T("没有隐藏的版本。按 F11 返回。","No hidden versions. Press F11 to return.","沒有隱藏的版本。按 F11 返回。")))) : EmptyVersions();
                        return;
                    }
                }
                var groups = items.GroupBy(i => i.Category).OrderBy(g => g.Key).ToArray();
                var panels = new List<Control>();
                if (items.Any(x => x.Favorite) && !hidden)
                    panels.Add(VersionGroup(favorites,items.Where(x => x.Favorite).ToArray(),false,Render));
                foreach (var group in groups)
                {
                    var title = group.Key switch
                    {
                        "1" => T("隐藏的版本","Hidden versions","隱藏的版本"),
                        "2" => T("可安装 Mod","Modded versions","可安裝 Mod"),
                        "3" => T("常规版本","Regular versions","常規版本"),
                        "4" => T("不常用版本","Infrequent versions","不常用版本"),
                        "5" => T("愚人节版本","April Fools’ versions","愚人節版本"),
                        "6" => T("错误的版本","Invalid versions","錯誤的版本"),
                        _ => group.Key
                    };
                    if (group.Key == "2" && group.Select(x => x.Loader).Distinct().Count() == 1)
                    {
                        string loader = group.First().Loader;
                        if (loader != "") title = loader + T(" 版本"," versions"," 版本");
                    }
                    if (view == "java") title += " (" + group.Count() + ")";
                    panels.Add(VersionGroup(title,group.ToArray(),groups.Length > 1 && group.Key is "4" or "5" or "6",Render));
                }
                body.Content = Scroll(panels.ToArray());
            }
            catch (Exception ex)
            {
                if (revision == currentRevision)
                    body.Content = Scroll(Card(Text(ex.Message),Click(T("重试","Retry","重試"),Render)));
            }
        }
        return screen;
    }

    sealed record LocalVersion(string Id,string Image,string Info,int Category,string Loader);
    static List<LocalVersion> ReadInstalledVersions(string folder)
    {
        var game = new GameEngine(folder);
        var result = new List<LocalVersion>();
        foreach (var id in game.Installed())
        {
            var (mc,loader) = game.Describe(id);
            string image = DefaultIcon(loader);
            string info = "Minecraft " + mc + (loader.Length == 0 ? "" : " · " + loader);
            int category = loader.Length == 0 ? 3 : 2;
            try
            {
                using var stream = File.OpenRead(Path.Combine(folder,"versions",id,id+".json"));
                using var json = JsonDocument.Parse(stream,new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                var type = json.RootElement.TryGetProperty("type",out var t) ? t.GetString() : "release";
                if (loader.Length == 0 && type is "snapshot" or "special" or "old_beta" or "old_alpha")
                {
                    var version = new GameVersion(mc,type);
                    image = BlockFor(version).Split('/').Last();
                    category = Classify(version) switch { ReleaseGroup.April => 5, ReleaseGroup.Ancient => 4, _ => 3 };
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
            {
                image = "RedstoneBlock";
                info = ex.Message;
                category = 6;
            }
            result.Add(new(id,image,info,category,loader));
        }
        return result;
    }

    Control InstanceOptions()
    {
        var menu = new StackPanel { Margin = new Thickness(0,12) };
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var prefs = clients.Preferences;
        var horizon = clients.Store.GetInstalledBuild(prefs.HorizonSelectedTag);
        var lunar = prefs.LunarSelectedProfileId is { } profileId ? clients.LunarClient.ReadProfiles().FirstOrDefault(p => p.Id == profileId) : null;
        string id = ctx.Version;
        bool java = horizon == null && lunar == null;
        if (java && id.Length == 0) return EmptyVersions();
        string overview = T("概览","Overview","概覽");
        string settings = T("设置","Settings","設定");
        string mods = T("Mod 管理","Mods","Mod 管理");
        string change = T("修改","Modify","修改");
        string export = T("导出","Export","匯出");
        var active = overview;
        void Render()
        {
            menu.Children.Clear();
            void Tab(string label, string path)
            {
                bool selected = active == label;
                var tab = VersionNav(label, async () =>
                {
                    if (label != overview && label != settings && !await AcceptTerms(true)) return;
                    if (label == mods) await ctx.LoadCatalogKeysAsync();
                    active = label;
                    Render();
                },selected,icon:InstanceGlyph(path,selected ? InstanceAccent : Brushes.Black));
                menu.Children.Add(tab);
            }
            Tab(overview,Icons.Overview);
            if (java) { Tab(settings,Icons.Settings); Tab(change,Icons.Change); }
            Tab(mods,Icons.Mods);
            if (java) Tab(export,Icons.Export);
            if (active == mods)
            {
                host.Content = horizon != null ? clients.InstalledHorizonMods() : lunar != null ? clients.LunarMods(lunar) : resources.Manage();
            }
            else if (horizon != null) host.Content = HorizonOverview(horizon, updated =>
            {
                horizon = updated;
                ShowTitle(ClientPages.BuildTitle(updated.Name));
                Render();
            });
            else if (lunar != null) host.Content = LunarOverview(lunar);
            else if (active == settings) host.Content = JavaSettings(id,Render);
            else if (active == export) host.Content = ExportVersion(id);
            else if (active == change) host.Content = InstallOptions(new GameVersion(ctx.Describe(id).Minecraft,"release"),
                () => { active = overview; Render(); },id);
            else host.Content = JavaOverview(id,Render);
        }
        Render();
        return VersionSplit(lunar == null ? 140 : 155,menu,host);
    }

    static MyCard InstanceActions(string title, params Control[] lines)
    {
        var contents = Column(lines);
        contents.Margin = new Thickness(10,2,10,0);
        return Card(Text(title,17),contents);
    }

    static WrapPanel InstanceButtons(params Button[] buttons)
    {
        var panel = new WrapPanel();
        foreach (var b in buttons)
        {
            b.MinWidth = 140;
            b.MinHeight = 35;
            b.Margin = new Thickness(0,0,20,5);
            panel.Children.Add(b);
        }
        return panel;
    }

    Button RemoveVersionButton(Func<Task> action)
    {
        var button = ActionButton(T("删除版本","Delete version","刪除版本"),action);
        button.Foreground = button.BorderBrush = UiKit.Danger;
        return button;
    }

    MyCard VersionHeader(string name,string info,string icon)
    {
        var card = Card(VersionStrip(name,info,icon));
        card.Padding = new Thickness(10,7);
        return card;
    }

    string FavoriteCommand(bool marked) => marked ? T("从收藏夹中移除","Remove favorite","從收藏夾中移除") : T("加入收藏夹","Add favorite","加入收藏夾");

    async Task<bool> RemoveHorizon(HorizonBuild build)
    {
        if (operation != null) return false;
        if (!await ctx.ConfirmAsync(T("确定要删除此 Horizon 版本吗？版本文件和已准备的资源会被删除，存档与 Horizon Mod 会保留。",
            "Delete this Horizon version? Version files and prepared resources will be removed. Worlds and Horizon mods will be kept.",
            "確定要刪除此 Horizon 版本嗎？版本檔案與已準備的資源將被刪除，存檔與 Horizon Mod 會保留。") + "\n" + build.Name + "\n" + build.VersionDir)) return false;
        var removed = false;
        await Run(async ct => removed = await Task.Run(() => clients.Store.DeleteBuild(build.Tag),ct));
        if (!removed) return false;
        if (clients.Preferences.HorizonSelectedTag == build.Tag) clients.SelectJava();
        clients.Preferences.SetHorizonFavorite(build.Tag,false);
        return true;
    }

    Control HorizonOverview(HorizonBuild build,Action<HorizonBuild> refresh)
    {
        var prefs = clients.Preferences;
        string tag = build.Tag;
        var favorite = prefs.IsHorizonFavorite(tag);
        var renameText = T("修改版本名","Rename version","修改版本名稱");
        var rename = ActionButton(renameText,async () =>
        {
            if (await AskInstanceText(renameText,build.Name,70) is not { Length: > 0 } value) return;
            refresh(clients.Store.SetDisplayName(tag,value));
        });
        return Scroll(VersionHeader(ClientPages.BuildTitle(build.Name),"Horizon · Minecraft " + build.MinecraftVersion +
                (tag == build.BuildTag ? "" : " · " + build.BuildTag),"Horizon"),
            InstanceActions(T("个性化","Personalization","個人化"), InstanceButtons(rename,Click(FavoriteCommand(favorite),() =>
            {
                prefs.SetHorizonFavorite(tag,!favorite);
                refresh(build);
            }))),
            InstanceActions(T("快捷方式","Shortcuts","捷徑"),InstanceButtons(
                Click(T("版本文件夹","Version folder","版本資料夾"),() => ctx.Open(build.VersionDir)),
                Click(T("打开游戏文件夹","Open game folder","開啟遊戲資料夾"),() => OpenFolder(build.GameDir)),
                ActionButton(T("浏览 Horizon Mod","Browse Horizon mods","瀏覽 Horizon Mod"),() => Navigate("horizon-mod")))),
            InstanceActions(T("高级管理","Advanced","進階管理"),InstanceButtons(RemoveVersionButton(async () =>
            {
                if (await RemoveHorizon(build)) await Navigate("instances");
            }))));
    }

    Task OpenLunar(LunarProfile? profile)
    {
        string? exe = clients.LunarClient.FindLauncher(clients.Preferences.LunarLauncherPath);
        if (exe == null) return Navigate("lunar");
        if (profile == null) clients.LunarClient.OpenVersions(exe);
        else clients.LunarClient.OpenProfileMods(exe,profile.Id);
        return Task.CompletedTask;
    }

    Control LunarOverview(LunarProfile lunar)
    {
        var notes = new StackPanel { Spacing = 8 };
        var detail = Card(notes);
        detail.IsVisible = false;
        detail.AttachedToVisualTree += async (_,_) =>
        {
            try
            {
                var definition = await clients.LunarClient.GetVersionDefinitionAsync(lunar,closing.Token);
                notes.Children.Clear();
                if (definition.GroupDescription.Length != 0)
                {
                    notes.Children.Add(Text(definition.GroupName,17));
                    notes.Children.Add(Text(definition.GroupDescription));
                }
                if (definition.ModuleDescription.Length != 0)
                {
                    notes.Children.Add(Text(definition.ModuleName,17));
                    notes.Children.Add(Text(definition.ModuleDescription));
                }
                detail.IsVisible = notes.Children.Count != 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { ctx.Status(ex.Message); }
            catch (OperationCanceledException) { }
        };
        var buttons = InstanceButtons(ActionButton(T("打开 Lunar 版本设置","Lunar versions","開啟 Lunar 版本設定"),() => OpenLunar(null)),
            ActionButton(T("在 Lunar 中管理 Mod","Manage mods in Lunar","在 Lunar 中管理 Mod"),() => OpenLunar(lunar)));
        if (clients.LunarClient.ModsFolderFor(lunar) is { } folder)
            buttons.Children.Add(Click(T("Mod 文件夹","Mods folder","Mod 資料夾"),() => OpenFolder(folder)));
        return Scroll(Card(Text(T("概览","Overview","概覽"),17),VersionStrip(lunar.Name,"Minecraft " + lunar.GameVersion,"Lunar")),
            detail, InstanceActions(T("快捷方式","Shortcuts","捷徑"),buttons));
    }

    static Grid VersionSetting(string name, Control field, int labelWidth = 120)
    {
        var line = new Grid { ColumnDefinitions = new($"{labelWidth},*") };
        line.Children.Add(Text(name));
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(field,1);
        line.Children.Add(field);
        return line;
    }

    static ComboBox VersionSelect(int index, params string[] values) =>
        new() { ItemsSource = values, SelectedIndex = Math.Clamp(index,0,values.Length-1), MinHeight = 30 };

    Control JavaOverview(string id,Action refresh)
    {
        var path = Path.Combine(ctx.Root,"versions",id);
        var profile = ctx.For(id);
        var detail = VersionDisplay.Get(path);
        var (mc,loader) = ctx.Describe(id);
        string auto = T("自动","Automatic","自動");
        string[] icons = ["","Custom","CobbleStone","CommandBlock","GoldBlock","Grass","GrassPath","Anvil","RedstoneBlock","RedstoneLampOn","RedstoneLampOff","Egg","Fabric","NeoForge"];
        var image = VersionSelect(Path.IsPathFullyQualified(detail.Icon) ? 1 : Array.IndexOf(icons,detail.Icon),
            auto,T("自定义…","Custom…","自訂…"),T("圆石","Cobblestone","鵝卵石"),T("命令方块","Command block","指令方塊"),
            T("金块","Gold block","金磚"),T("草方块","Grass","草地"),T("土径","Dirt path","土徑"),T("铁砧","Anvil","鐵砧"),
            T("红石块","Redstone block","紅石方塊"),T("红石灯（开）","Redstone lamp (lit)","紅石燈（開）"),
            T("红石灯（关）","Redstone lamp (off)","紅石燈（關）"),T("鸡蛋","Egg","雞蛋"),T("布料（Fabric）","Fabric","布料（Fabric）"),
            T("狐狸（NeoForge）","NeoForge","狐狸（NeoForge）"));
        var type = VersionSelect(detail.Category,auto,T("从版本列表中隐藏","Hide from list","從版本清單隱藏"),
            T("可安装 Mod 的版本","Modded versions","可安裝 Mod 的版本"),T("常规版本","Regular versions","常規版本"),
            T("不常用版本","Infrequent versions","不常用版本"),T("愚人节版本","April Fools’ versions","愚人節版本"));
        type.SelectionChanged += (_,_) =>
        {
            if (type.SelectedIndex < 0) return;
            detail.Category = type.SelectedIndex;
            VersionDisplay.Save();
            if (detail.Category == 1) Report(T("在版本选择页按 F11 可以显示隐藏的版本。","Press F11 in version selection to show hidden versions.","在版本選擇頁按 F11 可以顯示隱藏的版本。"));
        };
        image.SelectionChanged += async (_,_) =>
        {
            if (image.SelectedIndex < 0) return;
            try
            {
                var value = icons[image.SelectedIndex];
                if (value == "Custom")
                {
                    if (await ctx.ChooseFileAsync() is not { } file) return;
                    using var stream = File.OpenRead(file);
                    using var decoded = Bitmap.DecodeToWidth(stream,96);
                    value = file;
                }
                detail.Icon = value;
                VersionDisplay.Save();
            }
            catch (Exception ex) { Report(ex.Message); }
            finally { refresh(); }
        };
        var renameText = T("修改版本名","Rename version","修改版本名稱");
        var descriptionText = T("修改版本描述","Change description","修改版本描述");
        var rename = ActionButton(renameText,async () =>
        {
            if (await AskInstanceText(renameText,DisplayName(id,profile)) is not { } name) return;
            profile.Name = name == id ? "" : name;
            ctx.Save();
            ShowTitle(DisplayName(id,profile));
            refresh();
        });
        var describe = ActionButton(descriptionText,async () =>
        {
            if (await AskInstanceText(descriptionText,detail.Description,220) is not { } desc) return;
            detail.Description = desc;
            VersionDisplay.Save();
            refresh();
        });
        string info = string.IsNullOrWhiteSpace(detail.Description) ? "Minecraft " + mc + (loader.Length == 0 ? "" : " · " + loader) : detail.Description;
        var instance = ctx.Instance;
        return Scroll(VersionHeader(DisplayName(id,profile),info,JavaIconName(id)),
            InstanceActions(T("个性化","Personalization","個人化"),
                VersionSetting(T("图标","Icon","圖示"),image,75),VersionSetting(T("分类","Category","分類"),type,75),
                InstanceButtons(rename,describe,Click(FavoriteCommand(profile.Favorite),() => { profile.Favorite = !profile.Favorite; ctx.Save(); refresh(); }))),
            InstanceActions(T("快捷方式","Shortcuts","捷徑"),InstanceButtons(
                Click(T("版本文件夹","Version folder","版本資料夾"),() => ctx.Open(path)),
                Click(T("存档文件夹","Worlds","存檔資料夾"),() => OpenFolder(Path.Combine(instance,"saves"))),
                Click(T("Mod 文件夹","Mods folder","Mod 資料夾"),() => OpenFolder(Path.Combine(instance,"mods"))),
                Click(T("截图文件夹","Screenshots","螢幕截圖資料夾"),() => OpenFolder(Path.Combine(instance,"screenshots"))))),
            InstanceActions(T("高级管理","Advanced","進階管理"),InstanceButtons(
                ActionButton(T("补全文件","Repair files","補全檔案"),() => Run(async ct =>
                {
                    await ctx.InstallAsync(id,ct);
                    ctx.Status(T("已补全游戏文件。","Game files repaired.","已補全遊戲檔案。"));
                })),RemoveVersionButton(() => ArchiveVersion(path,id)))));
    }

    async Task ArchiveVersion(string path, string id)
    {
        if (runningGames != 0 || operation != null) throw new InvalidOperationException(T("请先关闭游戏并等待任务完成。","Close the game and finish active tasks first.","請先關閉遊戲並等候工作完成。"));
        var archive = Path.Combine(ctx.Root,".jimmcl-removed",id + "-" + DateTime.UtcNow.Ticks);
        if (!await ctx.ConfirmAsync(T("从版本列表移除此版本？版本目录和其中的存档将移到以下位置，依赖此版本的其他实例可能需要补全文件。",
            "Remove this version? Its directory and saves will be moved here. Other versions that depend on it may need repair.",
            "從版本清單移除此版本？版本目錄與其中的存檔將移到下列位置，依賴此版本的其他實例可能需要補全檔案。") + "\n" + archive)) return;
        if (runningGames != 0 || operation != null || id != ctx.Version || path != Path.Combine(ctx.Root,"versions",id)) return;
        var destination = Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
        if (((destination.Attributes | File.GetAttributes(path) | File.GetAttributes(Path.GetDirectoryName(path)!)) & FileAttributes.ReparsePoint) != 0)
            throw new IOException(T("无法移动链接目录。","Cannot move linked folders.","無法移動連結目錄。"));
        Directory.Move(path,archive);
        if (S.Instances.Remove(path,out var old)) S.Instances[archive] = old;
        S.Version = Game.Installed().FirstOrDefault() ?? "";
        ctx.Save();
        VersionDisplay.Move(path,archive);
        cached.Clear();
        await Navigate("instances");
    }

    Control JavaSettings(string id,Action refresh)
    {
        var instance = ctx.For(id);
        var inherit = T("跟随全局设置","Use global settings","跟隨全域設定");
        var following = instance.Isolate == null ? inherit + (ctx.UsesIsolation(id) ? T("（开启）"," (separate)","（開啟）") : T("（关闭）"," (shared)","（關閉）")) : inherit;
        var isolation = VersionSelect(instance.Isolate == null ? 0 : instance.Isolate == true ? 1 : 2,
            following,T("开启版本隔离","Separate game folder","開啟版本隔離"),T("关闭版本隔离","Shared game folder","關閉版本隔離"));
        var java = Field(instance.JavaPath,inherit);
        var memory = Number(instance.MemoryMb > 0 ? instance.MemoryMb : S.MemoryMb,256,1048576,256);
        var memoryMode = VersionSelect(instance.MemoryMb > 0 ? 1 : 0,inherit,T("自定义","Custom","自訂"));
        var slider = new Slider
        {
            Minimum = 256, Maximum = Math.Max((double)memory.Value!,Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576,4096,1048576)),
            Value = (double)memory.Value!, TickFrequency = 256, IsSnapToTickEnabled = true
        };
        var memoryRow = Setting(T("自定义","Custom","自訂"),Line(8,memory,Text("MiB")));
        memoryRow.IsVisible = slider.IsVisible = memoryMode.SelectedIndex == 1;
        var width = Number(instance.Width,320,32768);
        var height = Number(instance.Height,240,32768);
        var windowMode = VersionSelect(instance.WindowMode ?? (instance.FullScreen ? 1 : instance.Width != 960 || instance.Height != 540 ? 2 : 0),
            inherit,T("全屏","Full screen","全螢幕"),T("自定义窗口大小","Custom window size","自訂視窗大小"));
        var resolution = VersionSetting(T("分辨率","Resolution","解析度"),Row(width,Text("×"),height));
        resolution.IsVisible = windowMode.SelectedIndex == 2;
        var jvm = Field(instance.Jvm,inherit);
        var args = Field(instance.Arguments,inherit);
        var server = Field(instance.Server,T("留空则不自动进入服务器","Leave blank to start at the main menu","留空則不自動進入伺服器"));
        void Save()
        {
            instance.Isolate = isolation.SelectedIndex switch { 1 => true, 2 => false, _ => null };
            instance.JavaPath = java.Text?.Trim() ?? "";
            instance.MemoryMb = memoryMode.SelectedIndex == 1 ? (int)(memory.Value ?? S.MemoryMb) : 0;
            instance.Width = (int)(width.Value ?? 960);
            instance.Height = (int)(height.Value ?? 540);
            instance.WindowMode = windowMode.SelectedIndex;
            instance.FullScreen = instance.WindowMode == 1;
            instance.Jvm = jvm.Text?.Trim() ?? "";
            instance.Arguments = args.Text?.Trim() ?? "";
            instance.Server = server.Text?.Trim() ?? "";
            ctx.Save();
        }
        foreach (var box in new[] { java,jvm,args,server }) box.LostFocus += (_,_) => Save();
        foreach (var number in new[] { width,height }) number.ValueChanged += (_,_) => Save();
        memoryMode.SelectionChanged += (_,_) =>
        {
            memoryRow.IsVisible = slider.IsVisible = memoryMode.SelectedIndex == 1;
            Save();
        };
        slider.ValueChanged += (_,_) => memory.Value = (decimal)slider.Value;
        memory.ValueChanged += (_,_) =>
        {
            if (memory.Value == null) return;
            slider.Maximum = Math.Max(slider.Maximum,(double)memory.Value);
            slider.Value = (double)memory.Value;
            Save();
        };
        windowMode.SelectionChanged += (_,_) => { resolution.IsVisible = windowMode.SelectedIndex == 2; Save(); };
        isolation.SelectionChanged += (_,_) => { Save(); cached.Clear(); };
        var locate = ActionButton(T("手动导入","Import Java","手動匯入"),async () =>
        {
            if (await ctx.ChooseFileAsync() is { } exe) { java.Text = exe; Save(); }
        });
        var reset = ActionButton(T("初始化","Reset","初始化"),async () =>
        {
            if (!await ctx.ConfirmAsync(T("是否要初始化该版本的版本独立设置？该操作不可撤销。",
                "Initialize this version's per-instance settings? This cannot be undone.",
                "是否要初始化該版本的版本獨立設定？此操作無法復原。"))) return;
            S.Instances[Path.Combine(ctx.Root,"versions",id)] = new() { Name = instance.Name, Favorite = instance.Favorite };
            ctx.Save();
            refresh();
        });
        var installed = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
        installed.SelectionChanged += (_,_) =>
        {
            if (installed.SelectedItem is string path) { java.Text = path; Save(); }
        };
        var scan = ActionButton(T("搜索 Java","Scan for Java","搜尋 Java"),async () =>
        {
            var found = await Task.Run(() => GameEngine.JavaCandidates().Distinct().ToArray());
            installed.ItemsSource = found;
            installed.IsVisible = found.Length > 0;
            Report("Java · " + found.Length);
        });
        int[] releases = [8,16,17,21,25];
        var release = VersionSelect(3,releases.Select(v => "Java " + v).ToArray());
        var download = ActionButton(T("下载 Java","Download Java","下載 Java"), () => Run(async ct =>
        {
            var exe = await Game.EnsureJavaAsync(releases[release.SelectedIndex],new Progress<string>(ctx.Status),ct);
            if (id != ctx.Version || !ReferenceEquals(instance,ctx.For(id))) return;
            java.Text = exe;
            Save();
        }));
        return Scroll(Options(T("启动选项","Launch options","啟動選項"),
                Setting(T("版本隔离","Isolation","版本隔離"),isolation),
                Setting(T("游戏窗口大小","Window size","遊戲視窗大小"),windowMode),resolution,
                Setting("Java",java),
                Row(Click(inherit,() => { java.Text = ""; Save(); }),locate,scan),installed),
            Options(T("内存分配","Memory allocation","記憶體分配"),
                Setting(T("分配内存","Memory limit","分配記憶體"),memoryMode),memoryRow,slider),
            Fold(T("高级选项","Advanced options","進階選項"),
                Setting(T("自动进入服务器","Join server","自動進入伺服器"),server),
                Setting(T("Java 虚拟机参数","JVM arguments","Java 虛擬機參數"),jvm),
                Setting(T("游戏参数","Game arguments","遊戲參數"),args),
                Row(release,download),
                InstanceButtons(reset)));
    }

    Control ExportVersion(string id)
    {
        var name = Field(DisplayName(id,ctx.For(id)));
        var version = Field("1.0.0");
        var folders = new Dictionary<string,CheckBox>
        {
            ["mods"] = Check("Mod",true),
            ["resourcepacks"] = Check(T("资源包","Resource packs","資源包"),true),
            ["shaderpacks"] = Check(T("光影包","Shaders","光影包"),true),
            ["datapacks"] = Check(T("数据包","Data packs","資料包"),true)
        };
        var settings = Check(T("游戏设置","Game settings","遊戲設定"),false);
        var worlds = Check(T("所有世界存档（含玩家数据）","All worlds, including player data","所有世界存檔（含玩家資料）"),false);
        var offline = Check(T("包含所有资源文件，便于离线安装","Bundle resources for offline installation","包含所有資源檔案，方便離線安裝"),false);
        var export = ActionButton(T("导出整合包","Export modpack","匯出整合包"),() => Run(async ct =>
        {
            if (await ctx.ChooseFolderAsync() is not { } path) return;
            var selected = folders.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray();
            var options = new PackExport(name.Text ?? id,version.Text ?? "",selected,settings.IsChecked == true,
                worlds.IsChecked == true,offline.IsChecked == true);
            await new Packs(ctx,new Catalog(ctx)).Export(path,options,ct);
        }));
        return Scroll(InstanceActions(T("整合包信息","Modpack details","整合包資訊"),
                VersionSetting(T("整合包名称","Name","整合包名稱"),name),
                VersionSetting(T("整合包版本","Version","整合包版本"),version)),
            InstanceActions(T("导出内容","Contents","匯出內容"),Row(folders.Values.Cast<Control>().ToArray()),settings,worlds,offline),
            InstanceActions("Modrinth (.mrpack)",InstanceButtons(export)));
    }
}
