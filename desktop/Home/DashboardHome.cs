using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Original JimmCL dashboard: a launch deck, version shortcuts, local playtime
    // records and pinned saves. It keeps only the shared design language of dark
    // rounded cards, a narrow icon rail and a warm accent; the composition, copy,
    // icons and content are JimmCL's own.
    Control BuildDashboardHome(Border hero, Control accountCard, IReadOnlyList<string> installed,
        string caption, bool available, Control customCards)
    {
        var root = new Grid
        {
            Name = "DashboardHomeRoot",
            ColumnDefinitions = new ColumnDefinitions("*,16,306"),
            Margin = new Thickness(16,14,16,14)
        };

        var mainStack = new StackPanel { Spacing = 14 };
        var mainScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            Content = mainStack
        };
        root.Children.Add(mainScroll);
        mainStack.Children.Add(hero);

        var quickRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,14,286") };
        var versions = BuildVersionShelf(installed, caption, available);
        quickRow.Children.Add(versions);
        var records = BuildPlaytimeCard();
        Grid.SetColumn(records, 2);
        quickRow.Children.Add(records);
        mainStack.Children.Add(quickRow);

        var hub = new Border
        {
            Name = "HomeCardHub",
            CornerRadius = new CornerRadius(16), Background = DashInk("#1B2027"),
            BorderBrush = DashInk("#2C333E"), BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 16, 18, 10), Child = customCards
        };
        mainStack.Children.Add(hub);

        var sideStack = new StackPanel { Spacing = 14 };
        sideStack.Children.Add(accountCard);
        sideStack.Children.Add(BuildWorldBookmarksCard());
        sideStack.Children.Add(BuildTipCard());
        sideStack.Children.Add(BuildUpdateSummaryCard());
        var sideScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            Content = sideStack
        };
        root.Children.Add(sideScroll);
        Grid.SetColumn(sideScroll, 2);
        return root;
    }

    static SolidColorBrush DashInk(string color) => new(Color.Parse(color));

    Border DashCard(Control child, double padding = 16, string? name = null,
        string background = "#1B2027", string border = "#2C333E")
        => new()
        {
            Name = name ?? "",
            CornerRadius = new CornerRadius(16), Background = DashInk(background),
            BorderBrush = DashInk(border), BorderThickness = new Thickness(1),
            Padding = new Thickness(padding), Child = child
        };

    TextBlock DashHeading(string text, double size = 13.5)
        => new()
        {
            Text = text, FontSize = size, FontWeight = FontWeight.SemiBold,
            Foreground = DashInk("#ECEEF2"), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
        };

    Button DashLink(string text, Action click, string name)
    {
        var label = new TextBlock { Text = text, FontSize = 11.5, Foreground = Blue, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Name = name, Content = label, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 2), MinHeight = 0, HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        button.Click += (_, _) => click();
        AutomationProperties.SetName(button, text);
        return button;
    }

    Control DashHeader(string path, string title, Button? action = null)
    {
        var icon = D.Glyph(path, 15, 15);
        icon.Stroke = Blue;
        icon.StrokeThickness = 1.6;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        row.Children.Add(Line(7, icon, DashHeading(title)));
        if (action != null)
        {
            Grid.SetColumn(action, 1);
            row.Children.Add(action);
        }
        return row;
    }

    Control BuildVersionShelf(IReadOnlyList<string> installed, string caption, bool available)
    {
        var body = new StackPanel();
        var manage = DashLink(T("管理版本 →", "Manage versions →", "管理版本 →"), () => _ = Navigate("instances"), "HomeManageVersions");
        body.Children.Add(DashHeader("M3 3 H17 V17 H3 Z M3 8 H17 M8 8 V17", T("版本快捷入口", "Version shortcuts", "版本快捷入口"), manage));

        if (installed.Count == 0)
        {
            var empty = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 4) };
            empty.Children.Add(new TextBlock
            {
                Text = available ? caption : T("还没有安装游戏版本", "No game version installed yet", "還沒有安裝遊戲版本"),
                FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = DashInk("#ECEEF2")
            });
            empty.Children.Add(new TextBlock
            {
                Text = T("安装一个原版或加载器版本后，这里会变成一键切换入口。",
                    "Install a vanilla or modded version and it will appear here for quick switching.",
                    "安裝一個原版或載入器版本後，這裡會變成快速切換入口。"),
                FontSize = 11.5, Foreground = DashInk("#8A93A1"), TextWrapping = TextWrapping.Wrap
            });
            empty.Children.Add(DashLink(T("前往下载游戏 →", "Go to Downloads →", "前往下載遊戲 →"), () => _ = Navigate("install"), "HomeEmptyInstall"));
            body.Children.Add(empty);
            return DashCard(body, 16, "HomeVersionShelf");
        }

        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        int count = Math.Min(4, installed.Count);
        for (int i = 0; i < count; i++)
        {
            string id = installed[i];
            string loader = "";
            string minecraft = "";
            try
            {
                var info = ctx.Describe(id);
                loader = info.Loader;
                minecraft = info.Minecraft;
            }
            catch { }
            string subtitle = string.Join(" · ", new[] { loader, string.IsNullOrWhiteSpace(minecraft) ? "" : "MC " + minecraft }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            if (subtitle.Length == 0) subtitle = T("Minecraft 版本", "Minecraft version", "Minecraft 版本");
            var tile = BuildVersionTile(id, subtitle, id == S.Version, i);
            Grid.SetRow(tile, i / 2);
            Grid.SetColumn(tile, i % 2);
            grid.Children.Add(tile);
        }
        body.Children.Add(grid);
        return DashCard(body, 16, "HomeVersionShelf");
    }

    Button BuildVersionTile(string id, string subtitle, bool current, int index)
    {
        string iconName = index % 2 == 0 ? "Blocks/Grass" : "Blocks/GrassPath";
        try
        {
            var loader = ctx.Describe(id).Loader.ToLowerInvariant();
            iconName = loader.Contains("fabric") ? "Blocks/Fabric"
                : loader.Contains("neoforge") ? "Blocks/NeoForge"
                : loader.Contains("forge") ? "Blocks/Anvil"
                : loader.Contains("quilt") ? "Blocks/Fabric"
                : index % 2 == 0 ? "Blocks/Grass" : "Blocks/GrassPath";
        }
        catch { }

        var iconBox = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(10),
            Background = DashInk("#252C36"), Child = D.Icon(iconName, 26),
            VerticalAlignment = VerticalAlignment.Center
        };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock
        {
            Text = id, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = DashInk("#EEF1F5"),
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, MaxWidth = 108
        };
        nameRow.Children.Add(name);
        if (current)
        {
            var badge = new Border
            {
                CornerRadius = new CornerRadius(6), Background = DashInk("#3A2E21"), Padding = new Thickness(5, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = T("当前", "Active", "目前"), FontSize = 9.5, Foreground = Blue }
            };
            nameRow.Children.Add(badge);
        }
        var words = new StackPanel
        {
            Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                nameRow,
                new TextBlock
                {
                    Text = subtitle, FontSize = 10.5, Foreground = DashInk("#858E9C"),
                    TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
                }
            }
        };
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,9,*") };
        content.Children.Add(iconBox);
        Grid.SetColumn(words, 2);
        content.Children.Add(words);
        var button = new Button
        {
            Name = "HomeVersionTile_" + index,
            Content = content, Height = 60, Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Background = current ? DashInk("#262A26") : DashInk("#212630"),
            BorderBrush = current ? DashInk("#5B452F") : DashInk("#313A46"),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, id);
        ToolTip.SetTip(button, T($"切换到 {id}", $"Switch to {id}", $"切換到 {id}"));
        button.Click += (_, _) =>
        {
            if (!ctx.Settings.Version.Equals(id, StringComparison.Ordinal))
            {
                ctx.SelectVersion(id);
                Report(T($"已切换到 {id}", $"Switched to {id}", $"已切換到 {id}"), HintKind.Green);
            }
            ctx.Refresh();
        };
        return button;
    }

    Control BuildPlaytimeCard()
    {
        var data = PlaytimeStore.Load(ctx.Data);
        var today = DateTime.Today;
        long week = PlaytimeStore.WeekSeconds(data, today);
        var body = new StackPanel();
        body.Children.Add(DashHeader("M10 2 A8 8 0 1 1 9.9 2 M10 6 V10 L13 12",
            T("游玩记录", "Playtime", "遊玩記錄"), DashLink(T("详情", "Details", "詳情"), () => _ = ShowPlaytimeDetailsAsync(), "HomePlaytimeDetails")));

        var numbers = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 2) };
        void Stat(int column, string label, string value)
        {
            var stack = new StackPanel { Spacing = 0 };
            stack.Children.Add(new TextBlock { Text = label, FontSize = 10.5, Foreground = DashInk("#858E9C") });
            stack.Children.Add(Line(3,
                new TextBlock { Text = value, FontSize = 23, FontWeight = FontWeight.Bold, Foreground = DashInk("#F2F4F7") },
                new TextBlock { Text = T("小时", "h", "小時"), FontSize = 10.5, Foreground = DashInk("#858E9C"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) }));
            Grid.SetColumn(stack, column);
            numbers.Children.Add(stack);
        }
        Stat(0, T("本周", "This week", "本週"), PlaytimeStore.Hours(week));
        Stat(2, T("累计", "All time", "累計"), PlaytimeStore.Hours(data.TotalSeconds));
        body.Children.Add(numbers);

        string summary = data.Sessions == 0
            ? T("启动一次游戏后会自动开始记录", "Launch a game once to start tracking", "啟動一次遊戲後會自動開始記錄")
            : T($"共 {data.Sessions} 次启动 · 最近 {data.LastPlayed?.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "--"}",
                $"{data.Sessions} launches · last {data.LastPlayed?.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "--"}",
                $"共 {data.Sessions} 次啟動 · 最近 {data.LastPlayed?.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "--"}");
        body.Children.Add(new TextBlock
        {
            Text = summary, FontSize = 10.5, Foreground = DashInk("#7F8896"), Margin = new Thickness(0, 0, 0, 8),
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
        });

        var values = PlaytimeStore.WeekBars(data, today);
        long max = Math.Max(1, values.Max());
        string[] days = ["一", "二", "三", "四", "五", "六", "日"];
        var bars = new Grid { ColumnDefinitions = new("*,*,*,*,*,*,*"), Height = 58 };
        for (int i = 0; i < 7; i++)
        {
            var col = new Grid { RowDefinitions = new("*,Auto") };
            double barHeight = values[i] <= 0 ? 4 : 6 + values[i] * 30d / max;
            var bar = new Border
            {
                Width = 14, Height = barHeight, CornerRadius = new CornerRadius(4),
                Background = values[i] > 0 ? Blue : DashInk("#343B46"),
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center
            };
            col.Children.Add(bar);
            var label = new TextBlock
            {
                Text = days[i], FontSize = 9.5,
                Foreground = i == (((int)today.DayOfWeek + 6) % 7) ? Blue : DashInk("#6F7886"),
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0)
            };
            Grid.SetRow(label, 1);
            col.Children.Add(label);
            Grid.SetColumn(col, i);
            bars.Children.Add(col);
        }
        body.Children.Add(bars);
        return DashCard(body, 16, "HomePlaytimeCard", "#20252D");
    }

    async Task ShowPlaytimeDetailsAsync()
    {
        var data = PlaytimeStore.Load(ctx.Data);
        var panel = new StackPanel { Spacing = 10, Width = 430 };
        panel.Children.Add(new TextBlock
        {
            Text = T($"累计 {PlaytimeStore.Hours(data.TotalSeconds)} 小时 · 共 {data.Sessions} 次启动",
                $"{PlaytimeStore.Hours(data.TotalSeconds)} hours total · {data.Sessions} launches",
                $"累計 {PlaytimeStore.Hours(data.TotalSeconds)} 小時 · 共 {data.Sessions} 次啟動"),
            FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = DashInk("#ECEEF2"), TextWrapping = TextWrapping.Wrap
        });
        if (data.LastPlayed is { } last)
            panel.Children.Add(new TextBlock
            {
                Text = T($"最近一次：{last:yyyy-MM-dd HH:mm} · {data.LastVersion}", $"Last played: {last:yyyy-MM-dd HH:mm} · {data.LastVersion}",
                    $"最近一次：{last:yyyy-MM-dd HH:mm} · {data.LastVersion}"),
                FontSize = 11.5, Foreground = DashInk("#8A93A1"), TextWrapping = TextWrapping.Wrap
            });
        panel.Children.Add(new TextBlock { Text = T("按版本统计", "By version", "依版本統計"), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = DashInk("#D9E0EA"), Margin = new Thickness(0, 4, 0, 0) });
        var versions = data.Versions.OrderByDescending(x => x.Value).Take(8).ToArray();
        if (versions.Length == 0)
            panel.Children.Add(new TextBlock { Text = T("还没有游玩记录。", "No playtime recorded yet.", "還沒有遊玩記錄。"), FontSize = 12, Foreground = DashInk("#8A93A1") });
        foreach (var (name, seconds) in versions)
            panel.Children.Add(new TextBlock
            {
                Text = $"{name}  ·  {PlaytimeStore.Hours(seconds)} " + T("小时", "h", "小時"),
                FontSize = 12, Foreground = DashInk("#C5CCD6"), TextTrimming = TextTrimming.CharacterEllipsis
            });
        panel.Children.Add(new TextBlock { Text = T("最近 14 天", "Last 14 days", "最近 14 天"), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = DashInk("#D9E0EA"), Margin = new Thickness(0, 4, 0, 0) });
        var today = DateTime.Today;
        bool any = false;
        for (int i = 0; i < 14; i++)
        {
            var day = today.AddDays(-i);
            long seconds = PlaytimeStore.DaySeconds(data, day);
            if (seconds <= 0) continue;
            any = true;
            panel.Children.Add(new TextBlock
            {
                Text = $"{day:yyyy-MM-dd}  ·  {PlaytimeStore.Hours(seconds)} " + T("小时", "h", "小時"),
                FontSize = 12, Foreground = DashInk("#C5CCD6")
            });
        }
        if (!any)
            panel.Children.Add(new TextBlock { Text = T("最近两周没有游玩记录。", "No sessions in the last two weeks.", "最近兩週沒有遊玩記錄。"), FontSize = 12, Foreground = DashInk("#8A93A1") });
        await PromptAsync("", T("游玩记录", "Playtime details", "遊玩記錄"), T("关闭", "Close", "關閉"), [], singleButton: true, content: panel);
    }

    Control BuildWorldBookmarksCard()
    {
        var pinned = WorldBookmarks.ResolvePinned(ctx, out _, out var all);
        var manage = DashLink(T("管理 →", "Manage →", "管理 →"), () => _ = ManageWorldsAsync(), "HomeManageWorlds");
        var body = new StackPanel();
        body.Children.Add(DashHeader("M3 5 H10 L12 7 H17 V16 H3 Z", T("世界收藏", "Pinned worlds", "世界收藏"), manage));

        if (pinned.Count == 0)
        {
            var prompt = new StackPanel { Spacing = 7 };
            var icon = D.Glyph("M4 6 H16 V15 H4 Z M8 6 V15", 30, 30);
            icon.Stroke = DashInk("#AAB3C1");
            icon.StrokeThickness = 1.4;
            prompt.Children.Add(new Border
            {
                Width = 42, Height = 42, CornerRadius = new CornerRadius(21), Background = DashInk("#252C36"),
                Child = icon, HorizontalAlignment = HorizontalAlignment.Left
            });
            prompt.Children.Add(new TextBlock
            {
                Text = T("还没有收藏的世界", "No pinned worlds yet", "還沒有收藏的世界"),
                FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = DashInk("#ECEEF2")
            });
            prompt.Children.Add(new TextBlock
            {
                Text = T("从本地存档里挑一张常玩的地图，固定后会显示在这里。",
                    "Pick a save from your local worlds and keep it within reach.",
                    "從本地存檔裡挑一張常玩的地圖，固定後會顯示在這裡。"),
                FontSize = 11.5, Foreground = DashInk("#8A93A1"), TextWrapping = TextWrapping.Wrap, LineHeight = 17
            });
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2, 0, 0) };
            if (all.Count > 0)
                actions.Children.Add(DashLink(T("选择存档 →", "Choose a save →", "選擇存檔 →"), () => _ = ManageWorldsAsync(), "HomeChooseWorld"));
            actions.Children.Add(DashLink(T("打开存档目录", "Open saves folder", "開啟存檔資料夾"), OpenCurrentSavesFolder, "HomeOpenSaves"));
            prompt.Children.Add(actions);
            body.Children.Add(prompt);
            return DashCard(body, 16, "HomePinnedWorlds", "#1C2129");
        }

        foreach (var world in pinned.Take(3))
        {
            var icon = D.Icon("Blocks/GrassPath", 26);
            var title = new TextBlock
            {
                Text = world.Name, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = DashInk("#EDF0F4"),
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
            };
            var sub = new TextBlock
            {
                Text = $"{world.Version} · {world.ModifiedUtc.ToLocalTime():MM-dd}",
                FontSize = 10.5, Foreground = DashInk("#858E9C"),
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
            };
            var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, sub } };
            var open = new Button
            {
                Content = D.Glyph("M3 5 H9 L11 7 H17 V16 H3 Z", 15, 14), Width = 30, Height = 30,
                Background = DashInk("#252C36"), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(open, T("打开世界文件夹", "Open world folder", "開啟世界資料夾"));
            ToolTip.SetTip(open, world.Path);
            open.Click += (_, _) => ctx.Open(world.Path);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,9,*,Auto") };
            row.Children.Add(icon);
            Grid.SetColumn(words, 2);
            row.Children.Add(words);
            Grid.SetColumn(open, 3);
            row.Children.Add(open);
            var select = new Button
            {
                Name = "HomePinnedWorld_" + world.Folder,
                Content = row, Padding = new Thickness(8, 7), Margin = new Thickness(0, 0, 0, 6),
                Background = DashInk("#232932"), BorderBrush = DashInk("#303946"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(select, $"{world.Name} · {world.Version}");
            ToolTip.SetTip(select, T($"切换到 {world.Version} 以进入这个世界", $"Switch to {world.Version} for this world", $"切換到 {world.Version} 以進入這個世界"));
            select.Click += (_, _) =>
            {
                bool changed = !ctx.Settings.Version.Equals(world.Version, StringComparison.Ordinal);
                if (changed) ctx.SelectVersion(world.Version);
                Report(changed ? T($"已切换到 {world.Version}，可以启动游戏进入「{world.Name}」",
                        $"Switched to {world.Version}; launch the game to enter “{world.Name}”.",
                        $"已切換到 {world.Version}，可以啟動遊戲進入「{world.Name}」")
                    : T($"当前已是 {world.Version}，点击主卡片的启动按钮即可进入游戏",
                        $"{world.Version} is already selected; use the main Launch button.",
                        $"目前已是 {world.Version}，點擊主卡片的啟動按鈕即可進入遊戲"), HintKind.Green);
                ctx.Refresh();
            };
            body.Children.Add(select);
        }

        body.Children.Add(new TextBlock
        {
            Text = T("点击世界可切换到对应版本；右上角文件夹按钮可查看存档位置。",
                "Select a world to switch versions; the folder button opens its save folder.",
                "點擊世界可切換到對應版本；右上角資料夾按鈕可查看存檔位置。"),
            FontSize = 10.5, Foreground = DashInk("#7F8896"), TextWrapping = TextWrapping.Wrap, LineHeight = 15
        });
        return DashCard(body, 16, "HomePinnedWorlds", "#1C2129");
    }

    void OpenCurrentSavesFolder()
    {
        try
        {
            string folder = Path.Combine(Maintenance.InstanceBackups.InstanceDirectory(ctx, ctx.Version), "saves");
            OpenFolder(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Report(ex.Message, HintKind.Red);
        }
    }

    async Task ManageWorldsAsync()
    {
        var worlds = WorldBookmarks.Scan(ctx);
        var pins = WorldBookmarks.Load(ctx.Data);
        var panel = new StackPanel { Spacing = 8, Width = 480 };
        panel.Children.Add(new TextBlock
        {
            Text = T("只列出本地版本 saves 文件夹中检测到的世界。收藏不会移动或修改存档。",
                "Only worlds found in local saves folders are listed. Pinning never moves or edits a save.",
                "只列出本地版本 saves 資料夾中偵測到的世界。收藏不會移動或修改存檔。"),
            FontSize = 12, Foreground = DashInk("#9CA5B3"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
        });
        if (worlds.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = T("当前没有检测到单人世界存档。进入一次单人游戏并保存后，再回来看看。",
                    "No singleplayer saves were found. Enter a world once and save it, then come back.",
                    "目前沒有偵測到單人世界存檔。進入一次單人遊戲並儲存後，再回來看看。"),
                FontSize = 12.5, Foreground = DashInk("#C5CCD6"), TextWrapping = TextWrapping.Wrap
            });
            var openSaves = new Button
            {
                Content = T("打开当前版本的存档目录", "Open the current version's saves folder", "開啟目前版本的存檔資料夾"),
                HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5)
            };
            openSaves.Click += (_, _) => OpenCurrentSavesFolder();
            panel.Children.Add(openSaves);
        }
        else
        {
            foreach (var world in worlds.Take(36))
            {
                bool pinned = WorldBookmarks.IsPinned(pins, world.Version, world.Folder);
                var name = new TextBlock
                {
                    Text = world.Name, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = DashInk("#ECEEF2"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                var sub = new TextBlock
                {
                    Text = $"{world.Version} · {world.ModifiedUtc.ToLocalTime():yyyy-MM-dd HH:mm}",
                    FontSize = 10.5, Foreground = DashInk("#8A93A1"), TextTrimming = TextTrimming.CharacterEllipsis
                };
                var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { name, sub } };
                var mark = new TextBlock { FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = Blue, VerticalAlignment = VerticalAlignment.Center };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                row.Children.Add(words);
                Grid.SetColumn(mark, 1);
                row.Children.Add(mark);
                var button = new Button
                {
                    Name = "WorldChoice_" + world.Folder,
                    Content = row, Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(10),
                    Background = pinned ? DashInk("#262A26") : DashInk("#222831"),
                    BorderBrush = pinned ? DashInk("#5B452F") : DashInk("#313A46"), BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                void Paint() => mark.Text = pinned ? T("已收藏 · 点击取消", "Pinned · click to remove", "已收藏 · 點擊取消")
                    : T("收藏", "Pin", "收藏");
                Paint();
                button.Click += (_, _) =>
                {
                    WorldBookmarks.Toggle(ctx.Data, world.Version, world.Folder, world.Name);
                    pins = WorldBookmarks.Load(ctx.Data);
                    pinned = WorldBookmarks.IsPinned(pins, world.Version, world.Folder);
                    button.Background = pinned ? DashInk("#262A26") : DashInk("#222831");
                    button.BorderBrush = pinned ? DashInk("#5B452F") : DashInk("#313A46");
                    Paint();
                };
                panel.Children.Add(button);
            }
        }
        await PromptAsync("", T("管理世界收藏", "Manage pinned worlds", "管理世界收藏"), T("完成", "Done", "完成"), [], singleButton: true, content: panel);
        Dispatcher.UIThread.Post(() => { if (!disposed && current == "home") ctx.Refresh(); }, DispatcherPriority.Background);
    }

    Control BuildTipCard()
    {
        var body = new StackPanel { Spacing = 8 };
        var refresh = new Button
        {
            Name = "HomeNextTip", Content = D.Glyph("M4 6 A6 6 0 1 0 4 11 M4 2 V6 H8", 14, 14),
            Width = 28, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(8),
            Background = DashInk("#252C36"), BorderThickness = new Thickness(0)
        };
        AutomationProperties.SetName(refresh, T("换一条小贴士", "Next tip", "換一則小提示"));
        var hint = new TextBlock
        {
            Text = RandomLaunchHint(), FontSize = 12.5, Foreground = DashInk("#E2E7EE"), LineHeight = 19,
            TextWrapping = TextWrapping.Wrap, MinHeight = 40
        };
        refresh.Click += (_, _) => hint.Text = RandomLaunchHint();
        body.Children.Add(DashHeader("M6 2 V4 M14 2 V4 M4 4 H16 V17 H4 Z M4 8 H16",
            T("启动小贴士", "Launch tip", "啟動小提示"), refresh));
        body.Children.Add(hint);
        return DashCard(body, 16, "HomeTipCard", "#1D222A");
    }

    Control BuildUpdateSummaryCard()
    {
        string version = updates.DisplayVersion;
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(DashHeader("M3 4 H17 V16 H3 Z M7 4 V16 M10 8 H14 M10 11 H14",
            T("JimmCL 动态", "JimmCL news", "JimmCL 動態")));
        var versionLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        versionLine.Children.Add(new TextBlock { Text = "JimmCL", FontSize = 11.5, Foreground = DashInk("#9AA4B2"), VerticalAlignment = VerticalAlignment.Center });
        versionLine.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8), Background = DashInk("#2E2A25"), BorderBrush = DashInk("#574536"),
            BorderThickness = new Thickness(1), Padding = new Thickness(8, 2),
            Child = new TextBlock { Text = version, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Blue }
        });
        body.Children.Add(versionLine);
        var features = new StackPanel { Spacing = 5, Margin = new Thickness(0, 2, 0, 2) };
        foreach (string line in new[]
        {
            T("主页新增版本快捷切换","Quick version switching on Home","主頁新增版本快速切換"),
            T("本地统计每周与累计游玩时长","Local weekly and total playtime","本機統計每週與累計遊玩時間"),
            T("支持收藏本地世界存档","Pin local world saves","支援收藏本地世界存檔")
        })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            row.Children.Add(new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(3), Background = Blue, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = line, FontSize = 11.5, Foreground = DashInk("#BAC3D0"), TextWrapping = TextWrapping.Wrap });
            features.Children.Add(row);
        }
        body.Children.Add(features);
        body.Children.Add(DashLink(T("查看完整更新 →", "View full changelog →", "查看完整更新 →"), () => _ = Navigate("updates"), "HomeViewUpdates"));
        return DashCard(body, 16, "HomeUpdateCard", "#1B2027");
    }
}
