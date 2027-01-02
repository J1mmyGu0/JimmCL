// Based on PCL-CE PageDownloadLoaderPage, LoaderRowFactory and the eight
// loader presenters. Apache-2.0, see ThirdParty/Community/NOTICE.md.
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using JimmCL.Desktop.Navigation;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
#if SOCIAL_HEADLESS_TESTS
    internal Func<string,CancellationToken,Task<InstallerGroup[]>>? InstallerListFixture;
    internal Func<string,CancellationToken,Task<InstallerItem[]>>? InstallerRowsFixture;
    internal Func<string,Task<string?>>? InstallerSaveFixture;
#endif
    Control InstallerPage(string pageId,string title)
    {
        var (website,description) = pageId switch
        {
            "optifine" => ("https://www.optifine.net/",T("优化游戏画面和性能，提供更多视频设置与光影支持。","Tune graphics, improve performance and use shader packs.","最佳化遊戲畫面與效能，提供更多視訊設定與光影支援。")),
            "forge" => ("https://files.minecraftforge.net/",T("用于加载 Forge Mod。展开对应的 Minecraft 版本，查看推荐版和全部版本。","Load Forge mods. Expand your Minecraft version to see recommended and available builds.","用於載入 Forge Mod。展開對應的 Minecraft 版本，查看推薦版與所有版本。")),
            "neoforge" => ("https://neoforged.net/",T("用于加载 NeoForge Mod。请按游戏版本和 Mod 的要求选择。","Load NeoForge mods. Choose the build required by your game and mods.","用於載入 NeoForge Mod。請依照遊戲版本與 Mod 的需求選擇。")),
            "cleanroom" => ("https://cleanroommc.com/zh/",T("面向 Minecraft 1.12.2 的 Forge 分支，支持较新的 Java 运行环境。","A Forge fork for Minecraft 1.12.2 with support for newer Java runtimes.","適用於 Minecraft 1.12.2 的 Forge 分支，支援較新的 Java 執行環境。")),
            "fabric" => ("https://www.fabricmc.net",T("轻量的 Mod 加载器。安装器可为不同游戏版本安装 Fabric。","A lightweight mod loader. The installer lets you choose a Minecraft version.","輕量的 Mod 載入器。安裝程式可為不同遊戲版本安裝 Fabric。")),
            "legacyfabric" => ("https://legacyfabric.net/",T("为早期 Minecraft 版本提供 Fabric 支持。","Fabric support for older versions of Minecraft.","為早期 Minecraft 版本提供 Fabric 支援。")),
            "labymod" => ("https://labymod.net",T("提供游戏界面、外观和插件功能，可选择稳定版或快照版。","Customize your interface and use add-ons. Choose the stable or snapshot channel.","提供遊戲介面、外觀與擴充功能，可選擇穩定版或快照版。")),
            "liteloader" => ("https://www.liteloader.com",T("用于加载早期 Minecraft 版本的轻量 Mod。","Load lightweight mods on older Minecraft versions.","用於載入早期 Minecraft 版本的輕量 Mod。")),
            _ => throw new ArgumentOutOfRangeException(nameof(pageId))
        };
        CancellationTokenSource? source = null;
        var menu = new InstallerCatalog(ctx);
        bool choosing = false;
        var groupsHost = new StackPanel { Spacing = 15,Name = "InstallerGroups" };
        var open = Click(T("打开官网","Open website","開啟官網"),() => ctx.Open(website));
        open.Name = "InstallerWebsite";
        open.Classes.Add("primary");
        var refresh = Click(T("刷新","Refresh","重新整理"),() => _ = Reload());
        refresh.Name = "InstallerRefresh";
        var intro = Text(description,13);
        intro.TextWrapping = TextWrapping.Wrap;
        var body = new StackPanel { Spacing = 11,Children = { intro,Line(14,open,refresh) } };
        var sheet = D.Sheet();
        sheet.Margin = new Thickness(25,25,25,25);
        sheet.Children.Add(SetupCard(title,body));
        sheet.Children.Add(groupsHost);
        var scroll = new ScrollViewer { Content = sheet,Name = "InstallerPage_" + pageId };
        async Task Save(InstallerItem item)
        {
            if (choosing || operation != null || isLaunching || source == null) return;
            choosing = true;
            var request = source;
            try
            {
                string name = ResourceFiles.Leaf(item.FileName);
                string? path;
#if SOCIAL_HEADLESS_TESTS
                if (InstallerSaveFixture != null) path = await InstallerSaveFixture(name);
                else
#endif
                {
                    var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = T("选择保存位置","Select save location","選擇儲存位置"),
                        SuggestedFileName = name, DefaultExtension = Path.GetExtension(name).TrimStart('.'),
                        FileTypeChoices = [new FilePickerFileType(title) { Patterns = ["*" + Path.GetExtension(name)] }]
                    });
                    path = file?.TryGetLocalPath();
                }
                if (path == null || request != source || disposed) return;
                await Run(async token =>
                {
                    var transfer = TaskProgress();
                    var message = T("正在下载 ","Downloading ","正在下載 ") + name;
                    ShowPackHint(message);
                    try { await Task.Run(() => menu.SaveAsync(item,path,transfer,token),token); }
                    finally { ClearPackHint(message); }
                    ctx.Status(T("已保存 ","Saved ","已儲存 ") + Path.GetFileName(path),HintKind.Green);
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Report(ex.Message,HintKind.Red); }
            finally { choosing = false; }
        }

        Control Row(InstallerItem item)
        {
            if (item.FileName == "" && item.Urls.Length == 0)
                return new TextBlock { Text = item.Title,Margin = new Thickness(6,13,0,4),FontSize = 13 };
            var main = D.Item(item.Icon ?? "Blocks/Anvil",item.Title,item.Info,() => _ = Save(item));
            main.Name = "InstallerSave";
            AutomationProperties.SetName(main,item.Title);
            ToolTip.SetTip(main,T("另存为 ","Save as ","另存為 ") + item.FileName);
            ToolTip.SetShowDelay(main, 550);
            var actions = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal,Spacing = 3 };
            void Icon(string icon,string hint,Action action)
            {
                var button = Bare("flat",hint,ResourceGlyph.Create(icon,17));
                button.Name = "InstallerAction_" + icon;
                button.Width = button.Height = 30;
                button.CornerRadius = new CornerRadius(15);
                ToolTip.SetTip(button,hint);
                button.Click += (_,_) => action();
                actions.Children.Add(button);
            }
            if (pageId == "labymod") Icon("save",T("另存为","Save as","另存為"),() => _ = Save(item));
            if (Uri.TryCreate(item.Changelog,UriKind.Absolute,out var link) && WebPolicy.IsHttps(link))
            {
                bool lite = pageId == "liteloader";
                Icon(lite ? "list" : "info",lite ? T("查看所有版本","View all versions","查看所有版本") :
                    T("更新日志","Changelog","更新日誌"),() => ctx.Open(link.AbsoluteUri));
            }
            if (actions.Children.Count == 0) return main;
            var row = D.Line("*,Auto",main,actions);
            actions.VerticalAlignment = VerticalAlignment.Center;
            actions.Opacity = 0;
            if (S.Animations) actions.Transitions = [new Avalonia.Animation.DoubleTransition
                { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];
            row.PropertyChanged += (_,e) =>
            {
                if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty)
                    actions.Opacity = row.IsPointerOver || row.IsKeyboardFocusWithin ? 1 : 0;
            };
            return row;
        }

        async Task Fill(InstallerGroup group,StackPanel host,InstallerCatalog catalog,CancellationToken token)
        {
            try
            {
                InstallerItem[] rows = group.Items;
                if (group.LazyKey is { } key)
                {
                    host.Children.Clear();
                    host.Children.Add(MyLoading.Inline(T("正在获取版本列表","Loading versions","正在取得版本清單")));
#if SOCIAL_HEADLESS_TESTS
                    if (InstallerRowsFixture != null) rows = await InstallerRowsFixture(key,token);
                    else
#endif
                    rows = await Task.Run(() => catalog.ForgeRowsAsync(key,token),token);
                }
                token.ThrowIfCancellationRequested();
                host.Children.Clear();
                if (rows.Length == 0) host.Children.Add(D.Caption(T("暂无可用版本","No versions available","暫無可用版本"),13,true));
                // Use the same viewport-driven rows as the Mod list. Large builds
                // should not block the first frame of the card expansion.
                if (rows.Length > 40)
                    host.Children.Add(new ItemsControl
                    {
                        Name = "InstallerBuildList",
                        ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel()),
                        ItemTemplate = new FuncDataTemplate<InstallerItem>((item,_) => item == null ? null : Row(item)),
                        ItemsSource = rows
                    });
                else foreach (var item in rows) host.Children.Add(Row(item));
                if (group.LazyKey != null) PageMotion.Enter(host,false);
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                host.Children.Clear();
                host.Children.Add(MyLoading.Inline(T("加载失败，点击重试","Could not load. Click to retry.","載入失敗，點選重試"),
                    () => _ = Fill(group,host,catalog,token)));
            }
        }
        void Release()
        {
            var previous = source;
            source = null;
            previous?.Cancel();
            previous?.Dispose();
        }
        async Task Reload()
        {
            Release();
            source = new CancellationTokenSource();
            var token = source.Token;
            menu = new InstallerCatalog(ctx);
            var catalog = menu;
            groupsHost.Children.Clear();
            groupsHost.Children.Add(MyLoading.Inline(T("正在获取版本列表","Loading versions","正在取得版本清單")).CreateCard());
            try
            {
                InstallerGroup[] groups;
#if SOCIAL_HEADLESS_TESTS
                if (InstallerListFixture != null) groups = await InstallerListFixture(pageId,token);
                else
#endif
                groups = await Task.Run(() => catalog.LoadAsync(pageId,token),token);
                token.ThrowIfCancellationRequested();
                if (groups.Length == 0) throw new InvalidDataException();
                groupsHost.Children.Clear();
                foreach (var group in groups)
                {
                    var host = D.Content();
                    int count = group.Items.Where(t => t.FileName.Length > 0).DistinctBy(t => t.FileName).Count();
                    if (group.Title.Length == 0)
                    {
                        host.Margin = default;
                        groupsHost.Children.Add(SetupCard(T($"版本列表 ({count})",$"Versions ({count})",$"版本清單 ({count})"),
                            host,new Thickness(20,40,18,20)));
                        await Fill(group,host,catalog,token);
                    }
                    else
                    {
                        var card = MyCard.Collapsible(group.LazyKey != null ? group.Title : $"{group.Title} ({count})",host,
                            populate:() => _ = Fill(group,host,catalog,token));
                        card.Name = "InstallerGroup";
                        groupsHost.Children.Add(card);
                        if (group.Expanded) card.Expand(true);
                    }
                }
                PageMotion.Enter(groupsHost,false);
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                groupsHost.Children.Clear();
                groupsHost.Children.Add(MyLoading.Inline(T("获取版本列表失败，点击重试","Failed to load versions. Click to retry.",
                    "取得版本清單失敗，點選重試"),() => _ = Reload()).CreateCard());
            }
        }
        scroll.AttachedToVisualTree += (_,_) => _ = Reload();
        scroll.DetachedFromVisualTree += (_,_) => Release();
        return scroll;
    }
}
