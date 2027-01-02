using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Mirror PageDownloadInstall.ShowMinecraftVersionList, keeping the manifest ID
    // untouched for installation (notably 20w14infinite, displayed as 20w14∞).
    private enum ReleaseGroup { Release, Snapshot, Ancient, April }
    private static ReleaseGroup Classify(GameVersion version)
    {
        if (version.Type == "release") return ReleaseGroup.Release;
        if (version.Type == "special") return ReleaseGroup.April;
        if (version.Type != "snapshot") return ReleaseGroup.Ancient;
        string id = version.Id.ToLowerInvariant();
        if (id is "20w14infinite" or "20w14∞" or "3d shareware v1.34" or "1.rv-pre1" or "15w14a"
            or "2.0" or "22w13oneblockatatime" or "23w13a_or_b" or "24w14potato" or "25w14craftmine"
            or "26w14a" || version.ReleaseTime.UtcDateTime.AddHours(2) is { Month: 4, Day: 1 })
            return ReleaseGroup.April;
        return id.StartsWith("1.", StringComparison.Ordinal) && !id.Contains("combat") && !id.Contains("rc")
            && !id.Contains("experimental") && !id.Contains("pre") ? ReleaseGroup.Release : ReleaseGroup.Snapshot;
    }

    private static string BlockFor(GameVersion version) => Classify(version) switch
    {
        ReleaseGroup.Release => "Blocks/Grass", ReleaseGroup.Snapshot => "Blocks/CommandBlock",
        ReleaseGroup.Ancient => "Blocks/CobbleStone", _ => "Blocks/GoldBlock"
    };

    // WPF GetMcFoolName: known April Fools versions carry a description that
    // replaces the date (and any "latest" prefix) in the list row.
    private string FoolLore(string id)
    {
        string lower = id.ToLowerInvariant();
        if (lower.StartsWith("2.0", StringComparison.Ordinal))
            return T("2013 | 这个秘密计划了两年的更新将游戏推向了一个新高度！",
                "2013 | A secret update two years in the making takes Minecraft to new heights!",
                "2013 | 這個秘密計劃了兩年的更新將遊戲推向了一個新高度！");
        return lower switch
        {
            "15w14a" => T("2015 | 作为一款全年龄向的游戏，我们需要和平，需要爱与拥抱。",
                "2015 | A game for all ages needs peace, love and hugs.",
                "2015 | 作為一款全年齡向的遊戲，我們需要和平，需要愛與擁抱。"),
            "1.rv-pre1" => T("2016 | 是时候将现代科技带入 Minecraft 了！",
                "2016 | Time to bring modern technology to Minecraft!",
                "2016 | 是時候將現代科技帶入 Minecraft 了！"),
            "3d shareware v1.34" => T("2019 | 我们从地下室的废墟里找到了这个开发于 1994 年的杰作！",
                "2019 | A masterpiece from 1994, discovered in a basement!",
                "2019 | 我們從地下室的廢墟裡找到了這個開發於 1994 年的傑作！"),
            _ when lower.StartsWith("20w14inf", StringComparison.Ordinal) || lower == "20w14∞" =>
                T("2020 | 我们加入了 20 亿个新的维度，让无限的想象变成了现实！",
                    "2020 | Two billion new dimensions make infinite imagination real!",
                    "2020 | 我們加入了 20 億個新的維度，讓無限的想像變成了現實！"),
            "22w13oneblockatatime" => T("2022 | 一次一个方块更新！迎接全新的挖掘、合成与骑乘玩法吧！",
                "2022 | One block at a time: a new way to mine, craft and ride!",
                "2022 | 一次一個方塊更新！迎接全新的挖掘、合成與騎乘玩法吧！"),
            "23w13a_or_b" => T("2023 | 研究表明：玩家喜欢作出选择——越多越好！",
                "2023 | Research shows players love choices. The more, the better!",
                "2023 | 研究表明：玩家喜歡作出選擇——越多越好！"),
            "24w14potato" => T("2024 | 毒马铃薯一直都被大家忽视和低估，于是我们超级加强了它！",
                "2024 | The overlooked poisonous potato gets a huge upgrade!",
                "2024 | 毒馬鈴薯一直都被大家忽視和低估，於是我們超級加強了它！"),
            "25w14craftmine" => T("2025 | 你可以合成任何东西——包括合成你的世界！",
                "2025 | Craft anything, including your own world!",
                "2025 | 你可以合成任何東西——包括合成你的世界！"),
            "26w14a" => T("2026 | 为什么需要物品栏？让方块们跟着你走吧！",
                "2026 | Who needs an inventory? Let the blocks follow you!",
                "2026 | 為什麼需要物品欄？讓方塊們跟著你走吧！"),
            _ => ""
        };
    }

    private void VersionNotes(GameVersion version)
    {
        bool en = ctx.Language == "en-US";
        string prefix = en ? "Java_Edition_" : "Java版";
        string id = version.Id;
        string title = id.ToLowerInvariant() switch
        {
            "3d shareware v1.34" => "3D_Shareware_v1.34",
            "1.rv-pre1" => prefix + "1.RV-Pre1",
            "20w14infinite" => "20w14∞",
            "1.0.0-rc2-2" => prefix + "RC2",
            "b1.9-pre6" => prefix + "Beta_1.9_Prerelease_6",
            "inf-20100618" => prefix + "Infdev_20100618",
            _ when id.StartsWith('b') => prefix + "Beta_" + id[1..].TrimEnd('a', 'b', 'c', 'd', 'e'),
            _ when id.StartsWith('a') => prefix + "Alpha_v" + id[1..].TrimEnd('a', 'b', 'c', 'd', 'e'),
            _ when id.StartsWith('c') => prefix + "Classic_" + id[1..],
            _ => (id.Contains('w') ? "" : prefix) + id.Replace(" Pre-Release ", "-pre")
        };
        ctx.Open((en ? "https://minecraft.wiki/w/" : "https://zh.minecraft.wiki/w/") +
            Uri.EscapeDataString(title.Replace("_experimental-snapshot-", "-exp")));
    }

    private Control Install() => DownloadVersionPage(ct => Game.CatalogAsync(ct));

    internal Control DownloadVersionPage(Func<CancellationToken,Task<IReadOnlyList<GameVersion>>> catalog,
        Action<GameVersion>? pickVersion = null)
    {
        // Adapted from PCL-CE Views/Pages/Download/DownloadVersionList.cs::Build/CreateItem
        // and WPF PageDownloadInstall.ShowMinecraftVersionList / ModDownloadLib.McDownloadListItem.
        // Local changes: no search/refresh header or paging button; latest card stays collapsible
        // and expanded, category cards default collapsed and use CE virtualized rows; no
        // installed/UVMC tags, category counts or LogoScale 0.9.
        const double rowHeight = 42;
        var host = new Grid();
        var sheet = D.Sheet();
        // WPF PageDownloadInstall.xaml: PanInner Margin="25,10,25,25".
        sheet.Spacing = 0;
        sheet.Margin = new Thickness(25, 10, 25, 25);
        var main = new ScrollViewer { Content = sheet };
        host.Children.Add(main);
        main.IsVisible = false;
        var loader = new MyLoading
        {
            Text = T("正在加载", "Loading", "正在載入"), ShowProgress = true,
            TextError = T("加载失败", "Loading failed", "載入失敗"),
            Foreground = (IBrush)Application.Current!.Resources["JimmBlue"]!,
            Margin = new Thickness(20, 20, 20, 17)
        };
        var stateCard = loader.CreateCard();
        host.Children.Add(stateCard);
        var categories = new StackPanel();
        var latestBody = new StackPanel { Margin = new Thickness(20, 0, 18, 18) };
        var latestCard = MyCard.Collapsible(T("最新版本", "Latest versions", "最新版本"), latestBody);
        // WPF latest card Margin="0,15,0,15", expanded by default; category cards use 0,0,0,15
        // and start collapsed.
        latestCard.Margin = new Thickness(0, 15, 0, 15);
        sheet.Children.Add(latestCard);
        sheet.Children.Add(categories);
        latestCard.Expand(true);
        string[] names = [T("正式版", "Releases", "正式版"), T("预览版", "Snapshots", "預覽版"),
            T("远古版", "Old versions", "遠古版"), T("愚人节版", "April Fools", "愚人節版")];
        IReadOnlyList<GameVersion> manifest = [];
        bool loading = false;
        bool detailOpen = false;
        var ink = Brush.Parse("#2F323B");
        var hover = Brush.Parse("#142F56BE");
        var stages = new InstallTransition(host);
        void SelectGame(GameVersion game)
        {
            if (pickVersion != null) { pickVersion(game); return; }
            if (detailOpen) return;
            detailOpen = true;
            Control? detail = null;
            detail = InstallOptions(game, () =>
            {
                if (detail != null && host.Children.Contains(detail))
                {
                    detailOpen = false;
                    stages.Switch(detail,main,back:true);
                }
            });
            host.Children.Add(detail);
            stages.Switch(main,detail,back:false);
        }

        Control VersionRow(GameVersion v, string? label = null)
        {
            string time = v.ReleaseTime == default ? "" : v.ReleaseTime.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
            string lore = FoolLore(v.Id);
            string info = lore.Length > 0 ? lore : label == null ? time : label + time;
            string titleText = v.Id == "20w14infinite" ? "20w14∞" : v.Id;
            // WPF MyListItem / CE MyListItem: height 42, icon column 38, title starts at 44,
            // 25x25 hover buttons with right padding 4 -> 80 (5 + 3 * 25), rounded 6 hover back.
            var row = new Grid { Height = rowHeight, Background = Brushes.Transparent };
            var back = new Border
            {
                CornerRadius = new CornerRadius(6), Background = hover, BorderThickness = new Thickness(0.7),
                BorderBrush = Brush.Parse("#332F56BE"),
                Opacity = 0, IsHitTestVisible = false
            };
            row.Children.Add(back);
            var inner = new Grid { ColumnDefinitions = new("2,38,*,4"), Height = rowHeight };
            var icon = D.Icon(BlockFor(v), 32);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(icon, 1);
            inner.Children.Add(icon);
            var text = new StackPanel
            {
                Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            text.Children.Add(D.Caption(titleText, 14));
            if (info.Length > 0)
            {
                var infoLabel = D.Caption(info, 12);
                infoLabel.Classes.Add("secondary");
                text.Children.Add(infoLabel);
            }
            Grid.SetColumn(text, 2);
            inner.Children.Add(text);
            var item = D.Surface(inner, () => SelectGame(v));
            item.Background = Brushes.Transparent;
            item.Foreground = ink;
            item.VerticalContentAlignment = VerticalAlignment.Stretch;
            row.Children.Add(item);
            void Save(bool server) => _ = Run(async ct =>
            {
                if (await ctx.ChooseFolderAsync() is not { } folder) return;
                string missing = server ? T("此版本未提供官方服务端下载。", "No official server download for this version.", "此版本未提供官方伺服器下載。")
                    : T("此版本未提供客户端下载。", "No client download for this version.", "此版本未提供用戶端下載。");
                var path = await GameEngine.SaveVersionAsync(folder, v.Id, server, missing, ct);
                Report(T("下载完成", "Download complete", "下載完成") + " · " + path, HintKind.Green);
            });
            StackPanel? menu = null;
            StackPanel BuildMenu()
            {
                var builtMenu = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Opacity = 0, IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 5, 0)
                };
                void Add(string tip, string path, Action action)
                {
                    var glyph = D.Glyph(path, 14, 14);
                    glyph.Stroke = Blue;
                    glyph.StrokeThickness = 1.35;
                    var button = D.Surface(glyph, action);
                    button.Width = button.Height = 25;
                    button.HorizontalAlignment = HorizontalAlignment.Center;
                    button.VerticalAlignment = VerticalAlignment.Center;
                    button.IsTabStop = false;
                    ToolTip.SetTip(button, tip);
                    builtMenu.Children.Add(button);
                }
                Add(T("另存为", "Save to folder", "另存新檔"), "M2,1 H11 L15,5 V14 Q15,15 14,15 H2 Q1,15 1,14 V2 Q1,1 2,1 Z M4,1 V5 H11 V3 M4,15 V10 H12 V15 M4,7 H10", () => Save(false));
                Add(T("更新日志", "Changelog", "更新記錄"), "M8,1 A7,7 0 1 0 8.01,1 M8,4 V5 M8,8 V12", () => VersionNotes(v));
                Add(T("下载服务端", "Download server", "下載伺服器"), "M2,1 H14 Q15,1 15,2 V14 Q15,15 14,15 H2 Q1,15 1,14 V2 Q1,1 2,1 Z M1,8 H15 M4,4 H4.2 M7,4 H12 M4,11 H4.2 M7,11 H12", () => Save(true));
                if (S.Animations)
                    builtMenu.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];
                row.Children.Add(builtMenu);
                return builtMenu;
            }
            if (S.Animations)
                back.Transitions = [new DoubleTransition { Property = OpacityProperty,Duration = TimeSpan.FromMilliseconds(100) }];
            void SyncHover()
            {
                bool show = row.IsPointerOver || row.IsKeyboardFocusWithin;
                if (show) menu ??= BuildMenu();
                back.Opacity = show ? 1 : 0;
                if (menu != null)
                {
                    menu.Opacity = show ? 1 : 0;
                    menu.IsHitTestVisible = show;
                    foreach (var tool in menu.Children.OfType<Button>()) tool.IsTabStop = show;
                }
                inner.ColumnDefinitions[3].Width = new GridLength(show ? 80 : 4);
            }
            row.PointerEntered += (_, _) => SyncHover();
            row.PointerExited += (_, _) => SyncHover();
            row.GotFocus += (_, _) => SyncHover();
            row.LostFocus += (_, _) => SyncHover();
            SyncHover();
            return row;
        }
        void Render()
        {
            latestBody.Children.Clear();
            categories.Children.Clear();
            var groups = manifest.OrderByDescending(v => v.ReleaseTime).ToLookup(Classify);
            var release = groups[ReleaseGroup.Release].FirstOrDefault();
            var snapshot = groups[ReleaseGroup.Snapshot].FirstOrDefault();
            if (release != null) latestBody.Children.Add(VersionRow(release,
                T("最新正式版，发布于 ", "Latest release, published ", "最新正式版，發佈於 ")));
            if (snapshot != null && (release == null || snapshot.ReleaseTime > release.ReleaseTime))
                latestBody.Children.Add(VersionRow(snapshot,
                    T("最新预览版，发布于 ", "Latest snapshot, published ", "最新預覽版，發佈於 ")));
            if (latestBody.Children.Count == 0) latestBody.Children.Add(groups.Count == 0
                ? D.Caption(T("没有匹配的版本", "No matching versions", "沒有相符的版本"))
                : VersionRow(groups.SelectMany(x => x).First()));
            foreach (var group in Enum.GetValues<ReleaseGroup>())
            {
                var list = groups[group].ToList();
                if (list.Count == 0) continue;
                var body = new StackPanel { Margin = new Thickness(20, 0, 18, 18) };
                var fold = MyCard.Collapsible(names[(int)group], body, null, () =>
                {
                    // The page owns scrolling. Keep its extent independent of the
                    // realized viewport while MyCard interpolates its height.
                    body.Children.Add(new ItemsControl
                    {
                        Name = "DownloadRows", Height = list.Count * rowHeight, UseLayoutRounding = false,
                        ItemsSource = list,
                        ItemTemplate = new FuncDataTemplate<GameVersion>((v, _) => v is null ? null : VersionRow(v)),
                        ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel())
                    });
                });
                fold.Margin = new Thickness(0, 0, 0, 15);
                categories.Children.Add(fold);
            }
        }
        async Task Reload()
        {
            if (loading) return;
            loading = true;
            categories.Children.Clear();
            latestBody.Children.Clear();
            loader.IsError = false;
            loader.Text = T("正在加载", "Loading", "正在載入");
            loader.Progress = 0;
            loader.Running = true;
            stateCard.IsVisible = true;
            main.IsVisible = false;
            try
            {
                manifest = await catalog(closing.Token);
                loader.Running = false;
                stateCard.IsVisible = false;
                main.IsVisible = true;
                Render();
            }
            catch (OperationCanceledException) when (closing.IsCancellationRequested || disposed) { }
            catch (Exception ex)
            {
                loader.Running = false;
                loader.IsError = true;
                loader.TextError = ex.Message;
                stateCard.IsVisible = true;
                main.IsVisible = false;
            }
            finally { loading = false; }
        }
        loader.PointerReleased += (_, e) =>
        {
            if (loader.IsError && !loading && e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left)
                _ = Reload();
        };
        host.Loaded += async (_, _) => { if (manifest.Count == 0) await Reload(); };
        return host;
    }

    private sealed record ModifyChoice(string? Name, string? Loader, string? Build, string? Api);

    Control InstanceModify(string id)
    {
        var host = new Grid { Name = "PanModify" };
        var busy = new MyLoading { Text = T("正在获取版本信息", "Reading version", "正在取得版本資訊") };
        var loadingCard = busy.CreateCard();
        host.Children.Add(loadingCard);
        int revision = 0;
        async Task Load()
        {
            int ticket = ++revision;
            busy.Running = true;
            try
            {
                string root = ctx.Root, folder = ctx.Instance;
                var snapshot = await Task.Run(() => new InstanceEdit(root, id, folder));
                if (ticket != revision || disposed || ctx.Root != root || ctx.Version != id) return;
                var original = new GameVersion(ctx.Describe(id).Minecraft, snapshot.Metadata()["type"]?.ToString() ?? "release");
                var currentGame = original;
                var stages = new InstallTransition(host);
                Control? picker = null;
                Control options = null!;
                ModifyChoice? pending = null;
                void Select(GameVersion next)
                {
                    if (ticket != revision || disposed || ctx.Root != root || ctx.Version != id) return;
                    if (currentGame.Id != next.Id)
                    {
                        var previous = options;
                        currentGame = next;
                        options = CreateEditor();
                        host.Children.Remove(previous);
                        host.Children.Add(options);
                    }
                    if (picker?.IsVisible == true) stages.Switch(picker, options, back: false);
                    pending = null;
                }
                void Choose(ModifyChoice choice, bool restore)
                {
                    pending = choice;
                    if (restore) { Select(original); return; }
                    if (picker == null)
                    {
                        var requests = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                        var catalogToken = requests.Token;
                        void StopCatalog(object? sender, VisualTreeAttachmentEventArgs args)
                        {
                            host.DetachedFromVisualTree -= StopCatalog;
                            requests.Cancel();
                            requests.Dispose();
                        }
                        host.DetachedFromVisualTree += StopCatalog;
                        picker = DownloadVersionPage(_ => Game.CatalogAsync(catalogToken), Select);
                        host.Children.Add(picker);
                    }
                    stages.Switch(options, picker, back: true, keepOutgoing: true);
                }
                Control CreateEditor() => InstallOptions(currentGame, () => OpenPage("instance"),
                    snapshot, original, Choose, pending);
                options = CreateEditor();
                busy.Running = false;
                host.Children.Clear();
                host.Children.Add(options);
                Navigation.PageMotion.Enter(options, false);
            }
            catch (Exception ex)
            {
                if (ticket != revision || disposed) return;
                busy.Running = false;
                host.Children.Clear();
                host.Children.Add(MyLoading.Inline(ex.Message, () => _ = Load()));
            }
        }
        host.Loaded += (_, _) => { if (host.Children.Contains(loadingCard)) _ = Load(); };
        host.DetachedFromVisualTree += (_, _) => { revision++; busy.Running = false; };
        return host;
    }

    internal sealed record ComponentLists(
        Func<string,string,CancellationToken,Task<IReadOnlyList<string>>> Loaders,
        Func<string,CancellationToken,Task<List<OptBuild>>> OptiFine);
    internal ComponentLists? ComponentListsFixture { get; set; }

    private Control InstallOptions(GameVersion game, Action back, InstanceEdit? edit = null,
        GameVersion? originalGame = null, Action<ModifyChoice, bool>? chooseGame = null, ModifyChoice? previous = null)
    {
        string? sourceId = edit?.Id;
        string mc = game.Id;
        var lists = ComponentListsFixture ?? new ComponentLists(Game.LoadersAsync, OptComponents.OptList);
        int drop = D.VersionDrop(mc, game.ReleaseTime);
        bool editing = sourceId != null;
        bool changedGame = originalGame != null && originalGame.Id != mc;
        bool matchingLoader = false;
        var sheet = D.Sheet();
        sheet.Spacing = 0;
        sheet.Margin = new Thickness(25,25,25,70);
        var scroll = new ScrollViewer { Content = sheet };
        var host = new Grid();
        host.Children.Add(scroll);
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        var ct = lifetime.Token;
        string? selectedLoader = null, selectedBuild = null;
        ResourceFile? api = null;
        string defaultName = mc;
        bool nameEdited = editing, updatingName = false, submitting = false;
        bool left = false;
        var name = new TextBox { Text = editing ? sourceId! : mc, FontSize = 15, MaxLength = 70,
            Height = 30, MinHeight = 30, VerticalAlignment = VerticalAlignment.Center };
        void Leave()
        {
            if (left) return;
            left = true;
            lifetime.Cancel();
            lifetime.Dispose();
            back();
        }
        var arrow = D.Glyph("M1097 584 250 584 562 896C591 925 591 972 562 1001 533 1030 487 1030 458 1001L21 565C6 550-0 531 0 511L0 511 0 511C-0 492 6 472 21 457L458 21C487-7 533-7 562 21 591 50 591 97 562 126L250 438 1097 438C1137 438 1170 471 1170 511 1170 551 1137 584 1097 584L1097 584Z", 14, 13);
        arrow.Fill = D.Ink;
        arrow.Stroke = null;
        var goBack = D.Surface(arrow, Leave);
        goBack.Width = goBack.Height = 26;
        goBack.Opacity = .6;
        goBack.HorizontalAlignment = HorizontalAlignment.Left;
        goBack.IsVisible = !editing;
        ToolTip.SetTip(goBack, T("返回", "Back", "返回"));
        var logo = D.Icon(BlockFor(game));
        logo.HorizontalAlignment = HorizontalAlignment.Left;
        TextBlock? originalNameLabel = null;
        Button? restoreOriginalName = null;
        string? initialLoader = null, initialBuild = null;
        ResourceFile? initialApi = null;
        OptBuild? initialOpt = null;
        LiteBuild? initialLite = null;
        ResourceFile? initialBridge = null;
        bool initialReady = false;
        void SyncOriginalName()
        {
            if (sourceId == null || originalNameLabel == null || restoreOriginalName == null) return;
            bool changed = !string.Equals(name.Text, sourceId, StringComparison.Ordinal);
            originalNameLabel.IsVisible = changed;
            restoreOriginalName.IsVisible = changed;
            name.Margin = new Thickness(56, 16, changed ? 40 : 16, 0);
        }
        void RestoreOriginalName()
        {
            if (sourceId == null) return;
            updatingName = true;
            name.Text = sourceId;
            updatingName = false;
            nameEdited = !string.Equals(sourceId, defaultName, StringComparison.Ordinal);
            SyncOriginalName();
        }
        Control top;
        if (editing)
        {
            // WPF PageDownloadModify.LoadInstanceFinished edit-mode title card.
            logo.VerticalAlignment = VerticalAlignment.Top;
            logo.Margin = new Thickness(15, 15, 0, 0);
            name.VerticalAlignment = VerticalAlignment.Top;
            name.Margin = new Thickness(56, 16, 16, 0);
            originalNameLabel = new TextBlock
            {
                Text = T("原名\u200A:\u200A\u200A\u200A", "Original name\u200A:\u200A\u200A\u200A",
                    "原名\u200A:\u200A\u200A\u200A") + sourceId,
                Height = 21, Margin = new Thickness(56, 47, 42, 11), Padding = new Thickness(0, 4, 0, 0),
                VerticalAlignment = VerticalAlignment.Top, FontSize = 12.5,
                Foreground = Brush.Parse("#8C8C8C"), TextTrimming = TextTrimming.CharacterEllipsis,
                IsVisible = false
            };
            var restoreIcon = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M9.83,3.17 A1.18,1.18 0 0 1 9.83,4.83 L6.85,7.82 H14.5 A6.68,6.68 0 0 1 14.5,21.18 H11 A1.18,1.18 0 0 1 11,18.82 H14.5 A4.32,4.32 0 0 0 14.5,10.18 H6.85 L9.83,13.17 A1.18,1.18 0 0 1 8.17,14.83 L3.17,9.83 A1.18,1.18 0 0 1 3.17,8.17 L8.17,3.17 A1.18,1.18 0 0 1 9.83,3.17 Z"),
                Width = 20, Height = 20, Stretch = Stretch.Uniform, Fill = Brush.Parse("#A0000000"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = new ScaleTransform(0.55, 0.55)
            };
            restoreOriginalName = D.Surface(restoreIcon, RestoreOriginalName);
            restoreOriginalName.Name = "BtnOriginalNameRestore";
            restoreOriginalName.Width = restoreOriginalName.Height = 30;
            restoreOriginalName.MinWidth = restoreOriginalName.MinHeight = 0;
            restoreOriginalName.Padding = new Thickness(0);
            restoreOriginalName.HorizontalAlignment = HorizontalAlignment.Right;
            restoreOriginalName.VerticalAlignment = VerticalAlignment.Top;
            restoreOriginalName.Margin = new Thickness(0, 16, 6, 0);
            restoreOriginalName.IsVisible = false;
            ToolTip.SetTip(restoreOriginalName, T("撤销更改", "Undo changes", "復原變更"));
            var editTop = new Grid { MinHeight = 62 };
            editTop.Children.Add(logo);
            editTop.Children.Add(name);
            editTop.Children.Add(originalNameLabel);
            editTop.Children.Add(restoreOriginalName);
            top = editTop;
        }
        else
        {
            var line = D.Line("39,41,*", goBack, logo, name);
            line.Height = 62;
            top = line;
        }
        var nameCard = D.Card(top, editing ? new Thickness(0) : new Thickness(13, 0, 16, 0));
        nameCard.Margin = new Thickness(0,0,0,15);
        sheet.Children.Add(nameCard);
        var nameHintText = D.HintText();
        var nameHint = D.Hint(nameHintText);
        nameHint.IsVisible = false;
        sheet.Children.Add(nameHint);
        var hintFabricApi = D.Hint(D.HintText(T("如果不安装 Fabric API，大多数 Mod 都会无法使用！",
            "Most Fabric mods require Fabric API.", "如果不安裝 Fabric API，大多數 Mod 都會無法使用！")));
        var hintOptiFabric = D.Hint(D.HintText(T("必须安装 OptiFabric 才能正常使用 OptiFine！",
            "OptiFabric is required to use OptiFine properly!", "必須安裝 OptiFabric 才能正常使用 OptiFine！")));
        var hintOptiFabricOld = D.Hint(D.HintText(T(
            "安装结束后，请在 Mod 下载中搜索 OptiFabric Origins 并下载，否则 OptiFine 会无法使用！",
            "After installation, search for OptiFabric Origins in Mod download and install it, or OptiFine will not work!",
            "安裝結束後，請在 Mod 下載中搜尋 OptiFabric Origins 並下載，否則 OptiFine 將無法使用！")), true);
        var hintModOptiFine = D.Hint(D.HintText(T("OptiFine 与一部分 Mod 的兼容性不佳，请谨慎安装。",
            "OptiFine is incompatible with some mods. Install with caution.", "OptiFine 與部分 Mod 的相容性不佳，請謹慎安裝。")), true);
        foreach (var hint in new[] { hintFabricApi, hintOptiFabric, hintOptiFabricOld, hintModOptiFine })
        {
            hint.IsVisible = false;
            sheet.Children.Add(hint);
        }
        var loaders = new Dictionary<string, D.Fold>();
        var loaderItems = new Dictionary<string, List<string>>();
        var loaderLoaded = new HashSet<string>();
        var loaderBusy = new HashSet<string>();
        var loaderRender = new Dictionary<string, Action>();
        string lastOpt = "\0";
        var idle = T("可以添加", "Available", "可以新增");
        var fetching = T("正在获取版本列表…", "Loading versions…", "正在取得版本清單…");
        var empty = T("没有可用版本", "No compatible versions", "沒有可用版本");
        D.Fold addApi = null!;
        var apiRows = D.Content();
        bool apiBusy = false, apiReady = false;
        var apiBuilds = new List<ResourceFile>();
        LoaderCards? components = null;
        Button? download = null;
        string Incompatible(string name) =>
            T($"与 {name} 不兼容", $"Incompatible with {name}", $"與 {name} 不相容");
        static string Label(string kind) => kind == "LegacyFabric" ? "Legacy Fabric" : kind;
        static string? LoaderKind(string value) => value.ToLowerInvariant() switch
        {
            "fabric" => "Fabric", "forge" => "Forge", "neoforge" => "NeoForge", "quilt" => "Quilt",
            "legacy-fabric" or "legacyfabric" => "LegacyFabric", "cleanroom" => "Cleanroom", _ => null
        };
        string? NameError()
        {
            string raw = name.Text ?? "";
            if (string.IsNullOrWhiteSpace(raw))
                return T("请输入实例名称", "Enter an instance name", "請輸入實例名稱");
            if (raw.Length > 70)
                return T("实例名称不能超过 70 个字符", "Instance name cannot exceed 70 characters", "實例名稱不能超過 70 個字元");
            string requested = raw.Trim();
            try
            {
                ResourceFiles.Leaf(requested);
                string target = ResourceFiles.Resolve(ctx.Root, "versions/" + requested);
                if (requested != sourceId && (Directory.Exists(target) || File.Exists(target)))
                    return T("实例名称已存在", "Instance name already in use", "實例名稱已存在");
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                return T("实例名称包含无效字符", "Instance name contains invalid characters", "實例名稱包含無效字元");
            }
            return null;
        }
        bool HasChanges()
        {
            if (!editing) return true;
            if (!initialReady) return false;
            return changedGame || !string.Equals(name.Text?.Trim(), sourceId, StringComparison.Ordinal) ||
                selectedLoader != initialLoader || selectedBuild != initialBuild ||
                api?.Version != initialApi?.Version ||
                components?.Opt != initialOpt || components?.Lite != initialLite ||
                components?.Bridge != initialBridge;
        }
        void RefreshName()
        {
            string? error = NameError();
            if (components?.Opt?.NeoForge != null && !components.AllowsLoader(selectedLoader,selectedBuild))
                error ??= T("请先选择兼容的 NeoForge 版本", "Choose a compatible NeoForge build first", "請先選取相容的 NeoForge 版本");
            nameHintText.Text = error ?? "";
            nameHint.IsVisible = error != null;
            if (download != null) download.IsEnabled = error == null && !submitting && !matchingLoader && HasChanges();
        }
        string? LoaderError(string kind)
        {
            if (kind == "Forge")
            {
                if (Version.TryParse(mc, out var forgeVersion) && forgeVersion >= new Version(1, 1) && forgeVersion <= new Version(1, 5, 1))
                    return empty;
                if (selectedLoader != null && selectedLoader != kind) return Incompatible(selectedLoader);
                if (components?.Opt is { } opt && (opt.NeoForge != null || D.IsForgeOptiFineBlocked(mc))) return Incompatible("OptiFine");
                if (loaderLoaded.Contains(kind) && loaderItems.TryGetValue(kind, out var forgeItems))
                {
                    if (forgeItems.Count == 0)
                        return components?.Opt != null ? Incompatible("OptiFine") : empty;
                    if (components?.Opt != null && !forgeItems.Any(build => components.AllowsLoader(kind,build)))
                        return Incompatible("OptiFine");
                }
                return null;
            }
            if (kind == "NeoForge")
            {
                if (components?.Opt is { NeoForge:null }) return Incompatible("OptiFine");
                if (selectedLoader != null && selectedLoader != kind) return Incompatible(selectedLoader);
                if (loaderLoaded.Contains(kind) && loaderItems.TryGetValue(kind, out var neoItems))
                {
                    if (neoItems.Count == 0) return empty;
                    if (components?.Opt != null && !neoItems.Any(build => components.AllowsLoader(kind,build)))
                        return Incompatible("OptiFine");
                }
                return null;
            }
            if (kind == "Fabric")
            {
                if (components?.Opt is { } opt && (opt.NeoForge != null || D.IsFabricOptiFineBlocked(mc))) return Incompatible("OptiFine");
                if (selectedLoader != null && selectedLoader != kind) return Incompatible(selectedLoader);
                if (loaderLoaded.Contains(kind) && loaderItems.TryGetValue(kind, out var fabricItems) && fabricItems.Count == 0)
                    return empty;
                return null;
            }
            if (kind is "Quilt" or "LegacyFabric")
            {
                if (components?.Opt != null) return Incompatible("OptiFine");
                if (selectedLoader != null && selectedLoader != kind) return Incompatible(Label(selectedLoader));
                if (loaderLoaded.Contains(kind) && loaderItems.TryGetValue(kind, out var items) && items.Count == 0)
                    return kind == "LegacyFabric"
                        ? T($"Legacy Fabric 不支持 Minecraft {mc}", $"Legacy Fabric does not support Minecraft {mc}",
                            $"Legacy Fabric 不支援 Minecraft {mc}")
                        : empty;
                return null;
            }
            if (kind == "Cleanroom")
            {
                if (mc != "1.12.2") return T("仅支持 1.12.2", "Minecraft 1.12.2 only", "僅支援 1.12.2");
                if (components?.Opt != null) return Incompatible("OptiFine");
                if (selectedLoader != null && selectedLoader != kind) return Incompatible(Label(selectedLoader));
                if (loaderLoaded.Contains(kind) && loaderItems.TryGetValue(kind, out var cleanroomItems) && cleanroomItems.Count == 0)
                    return empty;
                return null;
            }
            return null;
        }
        void Update()
        {
            components!.Sync(selectedLoader, selectedBuild);
            string optNow = components.Opt?.Label ?? "";
            if (optNow != lastOpt)
            {
                lastOpt = optNow;
                // WPF Forge_Loaded reruns from the full list when OptiFine
                // is selected or cleared; never rebuild from a filtered list.
                foreach (var render in loaderRender.Values) render();
            }
            static string BeforeBuild(string? value)
            {
                string text = value ?? "";
                int plus = text.IndexOf('+');
                return plus < 0 ? text : text[..plus];
            }
            // WPF GetSelectName: keep the visible separator/casing and strip
            // Fabric/NeoForge "+build" suffixes; the engine profile id remains
            // the normalized lowercase id returned by InstallLoaderAsync.
            string next = mc;
            if (selectedLoader == "Fabric") next += "-Fabric " + BeforeBuild(selectedBuild);
            else if (selectedLoader == "Quilt") next += "-Quilt_" + BeforeBuild(selectedBuild);
            else if (selectedLoader == "LegacyFabric") next += "-LegacyFabric_" + BeforeBuild(selectedBuild);
            else if (selectedLoader == "Cleanroom") next += "-Cleanroom_" + BeforeBuild(selectedBuild);
            else if (selectedLoader == "Forge") next += "-Forge_" + selectedBuild;
            else if (selectedLoader == "NeoForge") next += "-NeoForge_" + BeforeBuild(selectedBuild);
            next += components.Suffix;
            // The edited profile must not inherit from itself. With no
            // loader, retain its original name instead of claiming the
            // directory of the newly selected vanilla parent.
            if (changedGame && next == mc) next = sourceId!;
            defaultName = next;
            if (!nameEdited && name.Text != next)
            {
                updatingName = true;
                name.Text = next;
                updatingName = false;
            }
            string logoPath = selectedLoader == "Fabric" ? "Blocks/Fabric"
                : selectedLoader is "Quilt" or "LegacyFabric" ? "Blocks/Fabric"
                : selectedLoader == "Cleanroom" ? "Blocks/Anvil"
                : selectedLoader == "Forge" ? "Blocks/Anvil"
                : selectedLoader == "NeoForge" ? "Blocks/NeoForge"
                : components.Lite != null ? "Blocks/Egg"
                : components.Opt != null ? "Blocks/GrassPath" : BlockFor(game);
            D.SetIcon(logo, logoPath);
            foreach (var (loader, card) in loaders)
            {
                string? selected = selectedLoader == loader ? selectedBuild : null;
                string? error = LoaderError(loader);
                card.Detail.Text = selected ?? error ?? idle;
                card.SetSelected(selected != null);
                if (editing && initialReady)
                {
                    string? old = initialLoader == loader ? initialBuild : null;
                    card.Compare(old, selected, T("无","None","無"), T("移除","Remove","移除"),
                        T("撤销更改","Undo changes","復原變更"), old == null || changedGame ? null : () => Pick(loader, old));
                }
                card.CanExpand = error == null;
                if (error != null) card.Expand(false);
            }
            bool apiVisible = selectedLoader == "Fabric";
            addApi.View.IsVisible = apiVisible || initialApi != null;
            string? apiCardError = apiVisible
                ? (apiBusy ? fetching : apiReady && apiBuilds.Count == 0 ? empty : null)
                : null;
            addApi.Detail.Text = api?.Version ?? apiCardError ?? idle;
            addApi.SetSelected(api != null);
            if (editing && initialReady)
                addApi.Compare(initialApi?.Version, api?.Version, T("无","None","無"), T("移除","Remove","移除"),
                    T("撤销更改","Undo changes","復原變更"),
                    apiVisible && !changedGame && initialApi != null ? () => PickApi(initialApi) : null);
            addApi.CanExpand = apiVisible && (apiCardError == null || editing && apiBusy);
            if (!addApi.CanExpand) addApi.Expand(false);
            hintFabricApi.IsVisible = selectedLoader == "Fabric" && api == null;
            bool optiFabricMissing = selectedLoader == "Fabric" && components.Opt != null && components.Bridge == null;
            bool oldOptiFabric = D.IsOptiFabricOldRange(drop);
            hintOptiFabric.IsVisible = optiFabricMissing && !oldOptiFabric;
            hintOptiFabricOld.IsVisible = optiFabricMissing && oldOptiFabric;
            hintModOptiFine.IsVisible = components.Opt != null &&
                (selectedLoader == "NeoForge" || drop >= 160 && selectedLoader is "Forge" or "Fabric");
            RefreshName();
        }
        void PickApi(ResourceFile? file)
        {
            api = file;
            addApi.Expand(false);
            Update();
        }
        static DateTimeOffset PublishedAt(ResourceFile file) =>
            DateTimeOffset.TryParse(file.Published, out var time) ? time : DateTimeOffset.MinValue;
        // Ported from WPF PageDownloadInstall.IsFabricApiCompatible: exact game
        // versions first, then bracket/slash/.x parsing of the display name.
        static bool IsFabricApiCompatible(ResourceFile file, string minecraftVersion)
        {
            // WPF FabricApi.Display is Modrinth's "name"; version_number may be
            // only "0.169.4+26.4.1" and carry none of the bracketed range syntax.
            string? display = string.IsNullOrEmpty(file.Display) ? file.Version : file.Display;
            try
            {
                if (string.IsNullOrEmpty(display) || string.IsNullOrEmpty(minecraftVersion)) return false;
                display = display.ToLowerInvariant();
                string target = minecraftVersion.Replace("∞", "infinite")
                    .Replace("Combat Test 7c", "1.16_combat-3").ToLowerInvariant();
                if (file.Games.Any(g => string.Equals(g, target, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(g, minecraftVersion, StringComparison.OrdinalIgnoreCase)))
                    return true;
                if (display.StartsWith("[" + target + "]", StringComparison.Ordinal)) return true;
                if (!display.Contains(']')) return false;
                string before = display[..display.IndexOf(']')].TrimStart('[');
                foreach (string part in before.Split('/'))
                {
                    string pattern = "^" + System.Text.RegularExpressions.Regex.Escape(part)
                        .Replace(@"\.x", @"(\.[0-9]+)?") + "$";
                    if (System.Text.RegularExpressions.Regex.IsMatch(target, pattern)) return true;
                }
                if (!display.Contains('/')) return false;
                var lefts = System.Text.RegularExpressions.Regex.Matches(before, "[a-z/]+|[0-9/]+")
                    .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToList();
                string targetBefore = target.Contains(']') ? target[..target.IndexOf(']')] : target;
                var rights = System.Text.RegularExpressions.Regex.Matches(targetBefore, "[a-z/]+|[0-9/]+")
                    .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToList();
                for (int i = 0; ; i++)
                {
                    bool leftEnd = lefts.Count - 1 < i, rightEnd = rights.Count - 1 < i;
                    if (leftEnd && rightEnd) return true;
                    string leftValue = leftEnd ? "-1" : lefts[i];
                    string rightValue = rightEnd ? "-1" : rights[i];
                    if (!leftValue.Contains('/'))
                    {
                        if (leftValue != rightValue) return false;
                    }
                    else if (!leftValue.Contains(rightValue)) return false;
                }
            }
            catch (Exception) { return false; }
        }
        async Task LoadApi()
        {
            if (apiBusy) return;
            apiBusy = true;
            apiRows.Children.Clear();
            apiRows.Children.Add(MyLoading.Inline(fetching));
            Update();
            try
            {
                var project = new Project(Kind.Mod, Source.Modrinth, "P7dR8mSH", "Fabric API", "", "", 0, "", "");
                var files = await new Catalog(ctx).Versions(project, ct);
                ct.ThrowIfCancellationRequested();
                apiBuilds = files.Where(f => IsFabricApiCompatible(f, mc))
                    .OrderByDescending(PublishedAt)
                    .ThenByDescending(f => f.Published, StringComparer.Ordinal).ToList();
                apiReady = true;
                apiRows.Children.Clear();
                if (apiBuilds.Count == 0) apiRows.Children.Add(D.Caption(empty));
                else
                {
                    D.RenderAll(apiRows, apiBuilds,
                        f => D.Item("Blocks/Fabric", f.Version, f.Published.Split('T')[0], () => PickApi(f)));
                    if (!editing && selectedLoader == "Fabric" && api == null) api = apiBuilds[0];
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                apiRows.Children.Clear();
                apiRows.Children.Add(MyLoading.Inline(ex.Message, () => _ = LoadApi()));
            }
            finally
            {
                apiBusy = false;
                Update();
            }
        }
        void Pick(string loader, string version)
        {
            if (selectedLoader != null && selectedLoader != loader) return;
            if (components?.AllowsLoader(loader,version) == false) return;
            bool changedLoader = selectedLoader != loader;
            selectedLoader = loader;
            selectedBuild = version;
            if (changedLoader)
            {
                if (loader == "Fabric")
                {
                    if (editing && initialReady && !changedGame && initialLoader == "Fabric") api = initialApi;
                    if (!editing && api == null && apiBuilds.Count > 0) api = apiBuilds[0];
                }
                else api = null;
            }
            if (loaders.TryGetValue(loader, out var card)) card.Expand(false);
            Update();
            if (loader == "Fabric" && !editing && !apiReady && !apiBusy) _ = LoadApi();
        }
        void ClearLoader(string kind)
        {
            if (selectedLoader != kind) return;
            selectedLoader = null;
            selectedBuild = null;
            if (kind == "Fabric")
            {
                api = null;
                components?.ClearBridge(true);
            }
            if (loaders.TryGetValue(kind, out var card)) card.Expand(false);
            Update();
        }
        void AddLoader(string kind, string icon, string? label = null)
        {
            async Task Load(StackPanel body)
            {
                if (!loaderBusy.Add(kind)) return;
                body.Children.Clear();
                body.Children.Add(MyLoading.Inline(fetching));
                try
                {
                    var items = loaderItems.TryGetValue(kind, out var prior)
                        ? prior : (await lists.Loaders(mc, kind, ct)).ToList();
                    ct.ThrowIfCancellationRequested();
                    loaderItems[kind] = items;
                    loaderLoaded.Add(kind);
                    void Render()
                    {
                        body.Children.Clear();
                        var visible = kind is "Forge" or "NeoForge" && components?.Opt != null
                            ? items.Where(build => components.AllowsLoader(kind,build)).ToList()
                            : items;
                        if (visible.Count == 0)
                        {
                            body.Children.Add(D.Caption(LoaderError(kind) ?? empty));
                            return;
                        }
                        foreach (string build in visible)
                            body.Children.Add(D.Item(icon, build, "", () => Pick(kind, build)));
                    }
                    loaderRender[kind] = Render;
                    Render();
                    Update();
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) return;
                    body.Children.Clear();
                    body.Children.Add(MyLoading.Inline(ex.Message, () => _ = Load(body)));
                }
                finally { loaderBusy.Remove(kind); }
            }
            var card = new D.Fold(label ?? kind, body => _ = Load(body), icon, () => ClearLoader(kind),
                T("取消安装", "Clear selection", "取消安裝"), editing);
            loaders.Add(kind, card);
            sheet.Children.Add(card.View);
        }
        addApi = new D.Fold("Fabric API", body =>
        {
            if (editing && !apiReady && !apiBusy) _ = LoadApi();
            apiRows.Margin = new Thickness(0);
            body.Children.Add(apiRows);
        }, "Blocks/Fabric", () => PickApi(null), T("取消安装", "Clear selection", "取消安裝"), editing);
        components = new LoaderCards(ctx, mc, Update, ct, lists.OptiFine, drop, editing);
        if (chooseGame != null && originalGame != null)
        {
            var minecraft = new D.Fold("Minecraft", _ => { }, BlockFor(game), editing:true);
            minecraft.Detail.Text = mc;
            minecraft.SetSelected(true);
            void Choose(bool restore) => chooseGame(new ModifyChoice(nameEdited ? name.Text : null,
                selectedLoader, selectedBuild, api?.Version), restore);
            minecraft.View.ExpansionChanged += expanded =>
            {
                if (!expanded) return;
                minecraft.Expand(false);
                Choose(false);
            };
            minecraft.Compare(originalGame.Id, mc, "", "", T("撤销更改","Undo changes","復原變更"), () => Choose(true));
            sheet.Children.Add(minecraft.View);
        }
        if (Version.TryParse(mc, out _)) AddLoader("Forge", "Blocks/Anvil");
        if (game.ReleaseTime == default ? Version.TryParse(mc, out var parsed) && parsed >= new Version(1, 20, 1)
            : game.ReleaseTime.UtcDateTime >= new DateTime(2023, 7, 11))
            AddLoader("NeoForge", "Blocks/NeoForge");
        bool fabricAvailable = Version.TryParse(mc, out var mcVersion) ? mcVersion >= new Version(1, 14) : game.ReleaseTime.Year >= 2018;
        if (fabricAvailable)
        {
            AddLoader("Fabric", "Blocks/Fabric");
        }
        if (Version.TryParse(mc, out _))
        {
            AddLoader("Quilt", "Blocks/Fabric", "Quilt");
            AddLoader("LegacyFabric", "Blocks/Fabric", "Legacy Fabric");
        }
        if (mc == "1.12.2") AddLoader("Cleanroom", "Blocks/Anvil", "Cleanroom");
        if (fabricAvailable) sheet.Children.Add(addApi.View);
        components.AddTo(sheet);
        foreach (var item in sheet.Children)
            if (item != nameCard && item != nameHint)
                item.Margin = new Thickness(0,item is MyCard ? 12 : 10,0,0);
        string downloadLabel = sourceId == null ? T("开始下载", "Start download", "開始下載")
            : T("开始修改","Start modification","開始修改");
        download = InstallTransition.DownloadButton(downloadLabel, sourceId == null ? null : Clients.InstanceIcons.Change);
        download.Click += async (_, _) => await Submit();
        host.Children.Add(download);
        async Task Submit()
        {
            if (download == null || !download.IsEnabled || submitting) return;
            var button = download;
            submitting = true;
            button.IsEnabled = false;
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task? job = null;
            try
            {
                job = Run(async token =>
                {
                    string requested = ResourceFiles.Leaf((name.Text ?? "").Trim());
                    string root = ctx.Root;
                    string? loader = selectedLoader, build = selectedBuild;
                    var addon = api;
                    var lite = components.Lite;
                    var opt = components.Opt;
                    var bridge = components.Bridge;
                    bool layered = lite != null || opt != null;
                    bool oldOptiFabric = D.IsOptiFabricOldRange(drop);
                    if (opt != null && (opt.NeoForge != null || loader == "NeoForge") && !opt.Allows(loader,build))
                        throw new InvalidOperationException(T("请先选择兼容的 NeoForge 版本", "Choose a compatible NeoForge build first", "請先選取相容的 NeoForge 版本"));
                    if (opt != null && loader == "Fabric" && bridge == null && !oldOptiFabric)
                        throw new InvalidOperationException(T("请先选择兼容的 OptiFabric。", "Select a compatible OptiFabric build.", "請先選取相容的 OptiFabric。"));
                    if (opt != null && loader == null && Version.TryParse(mc, out var standalone) &&
                        standalone >= new Version(1, 14))
                        throw new InvalidOperationException(T("请先选择兼容的加载器", "Choose a compatible loader first", "請先選取相容的載入器"));
                    if (loader == "Fabric" && apiBusy)
                        throw new InvalidOperationException(T("正在获取 Fabric API，请稍后重试。", "Fabric API is loading. Please wait.", "正在取得 Fabric API，請稍後重試。"));
                    var engine = new GameEngine(root);
                    string id = mc;
                    string parentId = loader == null ? mc : $"{mc}-{loader.ToLowerInvariant()}-{build}";
                    if (!editing && ((layered && requested == parentId) ||
                        ((layered || requested != defaultName) && Directory.Exists(ResourceFiles.Resolve(root, "versions/" + requested)))))
                        throw new IOException(T("实例名称已存在", "Instance name already in use", "實例名稱已存在") + " · " + requested);
                    if (opt != null && !await ctx.ConfirmAsync(T(
                        "OptiFine 将从 BMCLAPI 下载。该来源没有提供发布者校验值，仅检查文件大小和 JAR 结构。是否继续？",
                        "Download OptiFine from BMCLAPI? No publisher digest is available. Only size and JAR structure can be checked.",
                        "OptiFine 將從 BMCLAPI 下載。此來源沒有提供發佈者驗證值，僅檢查檔案大小和 JAR 結構。是否繼續？") + "\n" + opt.File)) return;
                    if (edit != null)
                    {
                        bool loaderChanged = changedGame || loader != initialLoader || build != initialBuild;
                        bool apiChanged = addon?.Version != initialApi?.Version || changedGame && initialApi != null;
                        void CheckTarget()
                        {
                            if (runningGames != 0 || ctx.Version != edit.Id || root != ctx.Root || root != edit.Root)
                                throw new InvalidOperationException(T("请关闭游戏并重新选择要修改的版本。",
                                    "Close the game and select this version again.", "請關閉遊戲並重新選取要修改的版本。"));
                        }
                        CheckTarget();
                        if ((loaderChanged || layered) && (mc == edit.Id || string.Equals(mc, requested, StringComparison.OrdinalIgnoreCase)))
                            throw new InvalidOperationException(T("请先单独修改版本名。", "Rename this base version first.", "請先單獨修改版本名稱。"));
                        if (loaderChanged || layered || requested != edit.Id)
                        {
                            try { await Task.Run(edit.CheckDependents, token); }
                            catch (InvalidOperationException error)
                            {
                                throw new InvalidOperationException(T("以下版本依赖当前版本，无法修改：",
                                    "Another version depends on this one: ", "以下版本依賴目前版本，無法修改：") + error.Message);
                            }
                        }
                        if (!await ctx.WarnAsync(T("修改版本可能影响已有的 Mod 和存档，请先备份。是否继续？",
                            "Changing this version may affect mods and saves. Make a backup first. Continue?",
                            "修改版本可能影響已有的 Mod 和存檔，請先備份。是否繼續？"))) return;
                        CheckTarget();
                        host.IsEnabled = false;
                        string stage = ResourceFiles.TempIn(ResourceFiles.DirectoryFor(root, "versions"));
                        Directory.CreateDirectory(stage);
                        try
                        {
                            var metadata = edit.Metadata();
                            if (loaderChanged && loader != null && build != null)
                                metadata = await engine.BuildLoaderProfileAsync(mc, loader, build, requested, TaskProgress(), token);
                            else if (loaderChanged)
                            {
                                await engine.InstallAsync(mc, TaskProgress(), token);
                                metadata = new JsonObject { ["inheritsFrom"] = mc, ["type"] = game.Type };
                            }
                            if (layered)
                                await OptComponents.Apply(root, stage, metadata, lite, opt, loader != null || lite != null, token);
                            foreach (var file in new[] { apiChanged ? addon : null, bridge }.OfType<ResourceFile>())
                                await ResourceFiles.Download(ctx.Http, file, ResourceFiles.DirectoryFor(stage, "mods"), Kind.Mod, token, TaskProgress());
                            token.ThrowIfCancellationRequested();
                            CheckTarget();
                            try { edit.Commit(requested, metadata, stage, apiChanged && initialApi != null, token); }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                throw new IOException(T("版本文件已变更或无法写入，请检查权限并刷新后重试。",
                                    "Version files changed or could not be written. Check access and refresh before retrying.",
                                    "版本檔案已變更或無法寫入，請檢查權限並重新整理後重試。"), ex);
                            }
                            string destination = edit.Destination(requested);
                            var settings = ctx.For(edit.Id);
                            if (edit.Id != requested)
                            {
                                S.Instances.Remove(edit.Folder);
                                S.Instances[destination] = settings;
                                S.Version = requested;
                                settings.Name = "";
                            }
                            if (loaderChanged && settings.Isolate == null) settings.Isolate = edit.Mods == Path.Combine(edit.Folder, "mods");
                            ctx.Save();
                            if (edit.Id != requested) VersionDisplay.Move(edit.Folder, destination);
                            cached.Clear();
                            Report(T("修改完成", "Version modified", "修改完成") + " · " + requested, HintKind.Green);
                            if (host.IsLoaded) Leave();
                        }
                        finally
                        {
                            host.IsEnabled = true;
                            if (Directory.Exists(stage)) Directory.Delete(stage, true);
                        }
                        return;
                    }
                    // WPF McInstallStart returns to the version list as soon as the
                    // install is queued; it must not hold the options page until the
                    // download finishes. Signal after the real install task starts.
                    if (loader != null && build != null)
                    {
                        var installing = engine.InstallLoaderAsync(mc, loader, build, TaskProgress(), token);
                        started.TrySetResult(true);
                        id = await installing;
                    }
                    else
                    {
                        var installing = engine.InstallAsync(mc, TaskProgress(), token);
                        started.TrySetResult(true);
                        await installing;
                    }
                    if (requested != id)
                    {
                        // Keep the downloaded base intact; named instances inherit the verified profile.
                        var versions = ResourceFiles.DirectoryFor(root, "versions");
                        string dest = ResourceFiles.Resolve(versions, requested);
                        string stage = ResourceFiles.TempIn(versions);
                        try
                        {
                            Directory.CreateDirectory(stage);
                            var metadata = new JsonObject { ["id"] = requested, ["inheritsFrom"] = id, ["type"] = game.Type };
                            if (layered)
                            {
                                Report(T("正在安装附加组件", "Installing components", "正在安裝附加元件") + " · " + requested);
                                await OptComponents.Apply(root, stage, metadata, lite, opt, loader != null || lite != null, token);
                            }
                            foreach (var file in new[] { addon, bridge }.OfType<ResourceFile>())
                                await ResourceFiles.Download(ctx.Http, file, ResourceFiles.DirectoryFor(stage, "mods"), Kind.Mod, token, TaskProgress());
                            await File.WriteAllTextAsync(Path.Combine(stage, requested + ".json"), metadata.ToJsonString(), token);
                            token.ThrowIfCancellationRequested();
                            Directory.Move(stage, dest);
                            id = requested;
                        }
                        finally
                        {
                            if (Directory.Exists(stage)) Directory.Delete(stage, true);
                        }
                    }
                    else if (addon != null)
                    {
                        string mods = ResourceFiles.DirectoryFor(root, $"versions/{id}/mods");
                        string dest = ResourceFiles.Resolve(mods, ResourceFiles.Leaf(addon.Name));
                        if (!File.Exists(dest)) await ResourceFiles.Download(ctx.Http, addon, mods, Kind.Mod, token, TaskProgress());
                    }
                    if (ctx.Root == root)
                    {
                        if (addon != null || layered)
                        {
                            ctx.For(id).Isolate = true;
                            ctx.Save();
                        }
                    }
                    if (loader == "Cleanroom")
                        GameEngine.DisableCleanroomSplash(ResourceFiles.DirectoryFor(root, $"versions/{id}"));
                    Report(T("安装完成", "Installed", "安裝完成") + " · " + id, HintKind.Green);
                });
                await Task.WhenAny(started.Task, job);
                if (started.Task.IsCompletedSuccessfully)
                {
                    // The background task keeps its own Run cancellation token;
                    // only the options page's loader requests are canceled here.
                    Leave();
                    return;
                }
                await job;
            }
            catch (Exception ex) { Report(ex.Message, HintKind.Red); }
            finally
            {
                submitting = false;
                RefreshName();
            }
        }
        // TextChanged is deferred until after updatingName has been reset.
        // Treat only synchronous user edits as overrides of the generated name.
        name.TextChanging += (_, _) =>
        {
            if (!updatingName) nameEdited = true;
            SyncOriginalName();
            RefreshName();
        };
        name.KeyDown += async (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter || download == null || !download.IsEnabled) return;
            e.Handled = true;
            await Submit();
        };
        if (editing)
            host.DetachedFromVisualTree += (_, _) =>
            {
                if (left) return;
                left = true;
                lifetime.Cancel();
                lifetime.Dispose();
            };
        if (sourceId != null && sourceId == ctx.Version)
        {
            var configured = ResourceFiles.Profile(ctx);
            var loader = LoaderKind(configured.Loader);
            if (loader != null && !loaders.ContainsKey(loader)) loader = null;
            if (changedGame)
            {
                initialLoader = LoaderKind(configured.Loader);
                if (initialLoader != null && !loaders.ContainsKey(initialLoader)) initialLoader = null;
                initialBuild = initialLoader == null ? null : configured.LoaderVersion;
                if (initialLoader == "Fabric") initialApi = edit?.FabricApi;
            }
            else if (loader == "Fabric") api = edit?.FabricApi;
            if (!changedGame && loader != null && configured.LoaderVersion.Length > 0) Pick(loader, configured.LoaderVersion);
            else Update();
        }
        else Update();
        if (editing)
        {
            if (!changedGame)
            {
                initialLoader = selectedLoader;
                initialBuild = selectedBuild;
                initialApi = api;
            }
            initialOpt = components?.Opt;
            initialLite = components?.Lite;
            initialBridge = components?.Bridge;
            initialReady = true;
            Update();
            nameEdited = !string.Equals(sourceId, defaultName, StringComparison.Ordinal);
            if (previous != null)
            {
                nameEdited = previous.Name != null;
                name.Text = previous.Name ?? defaultName;
            }
            SyncOriginalName();
            RefreshName();
            if (changedGame && previous?.Loader is { } oldLoader && loaders.ContainsKey(oldLoader))
                _ = MatchPrevious(oldLoader);
        }
        async Task MatchPrevious(string kind)
        {
            matchingLoader = true;
            RefreshName();
            try
            {
                var versions = await lists.Loaders(mc, kind, ct);
                ct.ThrowIfCancellationRequested();
                loaderItems[kind] = versions.ToList();
                loaderLoaded.Add(kind);
                Update();
                if (selectedLoader != null || LoaderError(kind) != null) return;
                // PageDownloadModify.ReloadSelected prefers the same build,
                // then the first compatible version for the new Minecraft.
                var chosen = versions.FirstOrDefault(v => v == previous?.Build) ?? versions.FirstOrDefault();
                if (chosen == null) return;
                Pick(kind, chosen);
                if (kind == "Fabric" && previous?.Api is { } wanted)
                {
                    await LoadApi();
                    if (!ct.IsCancellationRequested && api == null && selectedLoader == "Fabric" && apiReady)
                        PickApi(apiBuilds.FirstOrDefault(f => f.Version == wanted) ?? apiBuilds.FirstOrDefault());
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) { if (!ct.IsCancellationRequested) Report(ex.Message, HintKind.Red); }
            finally
            {
                matchingLoader = false;
                if (!ct.IsCancellationRequested) RefreshName();
            }
        }
        return host;
    }
}
