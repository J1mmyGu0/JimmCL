using System.Globalization;
using JimmCL.Desktop.Utility;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Grid Setting(string name,Control input)
    {
        var row = new Grid { ColumnDefinitions = new(ctx.Language == "en-US" ? "160,*" : "122,*") };
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.Children.Add(Text(name));
        Cell(row,input,0,1);
        return row;
    }
    static MyCard Options(string title,params Control[] rows)
    {
        var content = Column(rows);
        content.Spacing = 16;
        content.Margin = new Thickness(10,9,10,10);
        return Card(Text(title,18),content);
    }
    static MyCard Fold(string title,params Control[] rows)
    {
        var body = Column(rows);
        body.Margin = new Thickness(25,0,25,22);
        return MyCard.Collapsible(title,body);
    }
    bool refreshingSetup;
    void ReloadSetup()
    {
        if (refreshingSetup) return;
        refreshingSetup = true;
        Dispatcher.UIThread.Post(() =>
        {
            refreshingSetup = false;
            if (disposed) return;
            ApplyPresentation();
            updates.RefreshReportedStatus();
            OpenPage(current);
        });
    }
    static MyCard SetupCard(string title, Control content, Thickness? bodyMargin = null)
    {
        var header = new TextBlock
        {
            Text = title, FontSize = 13, FontWeight = FontWeight.Bold,
            Margin = new Thickness(15, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false
        };
        var body = new Border { Padding = bodyMargin ?? new Thickness(25, 40, 25, 15), Child = content };
        return new MyCard { Padding = new Thickness(0), Child = new Grid { Children = { header, body } } };
    }
    static ScrollViewer SetupScroll(double top, params Control[] cards)
    {
        var panel = new StackPanel { Margin = new Thickness(25, top, 25, 10) };
        foreach (var card in cards)
        {
            card.Margin = new Thickness(0, 0, 0, 15);
            panel.Children.Add(card);
        }
        return new ScrollViewer
        {
            Content = panel,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
    }
    static TextBlock SetupLabel(string text) => new()
    {
        Text = text, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 0, 25, 0), TextWrapping = TextWrapping.Wrap
    };
    ComboBox SetupCombo(string[] items, int selected, Action<int>? save = null, string[]? tips = null)
    {
        var box = new ComboBox
        {
            ItemsSource = items, SelectedIndex = Math.Clamp(selected, 0, items.Length - 1),
            MinHeight = 0, Height = 28, HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (tips != null)
        {
            box.ContainerPrepared += (_, e) =>
            {
                if (e.Index >= 0 && e.Index < tips.Length) ToolTip.SetTip(e.Container, tips[e.Index]);
            };
        }
        if (save != null)
        {
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedIndex < 0 || box.SelectedIndex >= items.Length) return;
                // Finish the active overlay selection before replacing a localized page.
                box.IsDropDownOpen = false;
                try { save(box.SelectedIndex); ctx.Save(); }
                catch (Exception ex) { Report(ex.Message, HintKind.Red); }
            };
        }
        return box;
    }

    Grid PresentationRow(string caption, ComboBox editor)
    {
        var row = new Grid { ColumnDefinitions = new($"{LabelWidth()},*"), Margin = new Thickness(0,4) };
        editor.Margin = new Thickness(12,4,0,4);
        Cell(row, Text(caption), 0, 0);
        Cell(row, editor, 0, 1);
        return row;
    }
    string LabelWidth() => ctx.Language == "en-US" ? "160" : "110";

    static readonly string[] LanguageCodes = ["", "zh-CN", "zh-TW", "en-US"];
    static readonly string[] RegionCodes = ["", "zh-CN", "zh-TW", "en-US", "en-GB"];

    Control LanguageSettings()
    {
        var language = SetupCombo([T("跟随系统语言", "System language", "跟隨系統語言"), "简体中文", "繁體中文", "English"],
            Array.IndexOf(LanguageCodes, S.Language), i =>
            {
                S.Language = LanguageCodes[i];
                ReloadSetup();
            });
        language.Name = "PresentationLanguage";
        var region = SetupCombo([T("跟随系统区域格式", "Follow system regional format", "跟隨系統區域格式"),
                T("中国大陆", "Mainland China", "中國大陸"), T("台灣", "Taiwan", "台灣"), "United States", "United Kingdom"],
            Array.IndexOf(RegionCodes, S.Region), i =>
            {
                S.Region = RegionCodes[i];
                ReloadSetup();
            });
        region.Name = "PresentationRegion";
        var body = new StackPanel { Children =
        {
            PresentationRow(T("界面语言", "Interface language", "介面語言"), language),
            PresentationRow(T("区域格式", "Regional format", "區域格式"), region)
        }};
        return SetupScroll(25, SetupCard(T("语言", "Language", "語言"), body, new Thickness(25, 40, 25, 18)));
    }

    Control LinkSettings()
    {
        var name = Field(S.LinkPlayerName, T("留空使用匿名昵称", "Leave blank to stay anonymous", "留空將使用匿名暱稱"));
        name.MaxLength = 32;
        name.MinHeight = 0;
        name.Height = 28;
        name.LostFocus += (_,_) => { S.LinkPlayerName = name.Text?.Trim() ?? ""; ctx.Save(); cached.Remove("rooms"); };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var caption = SetupLabel(T("联机昵称", "Nickname", "連線暱稱"));
        caption.Margin = new Thickness(0, 0, 20, 0);
        Cell(row, caption, 0, 0);
        Cell(row, name, 0, 1);
        var note = Text(T("昵称仅用于房间成员列表。加入或创建房间时会自动准备联机组件。",
            "Your nickname appears only in the room’s member list. JimmCL sets up Terracotta when you join or create a room.",
            "暱稱僅用於房間成員清單。加入或建立房間時會自動準備連線元件。"));
        note.Margin = new Thickness(0, 14, 0, 0);
        var link = Click(T("Terracotta 陶瓦联机 © Burning_TNT 及贡献者",
            "Terracotta © Burning_TNT and contributors",
            "Terracotta 陶瓦連線 © Burning_TNT 及貢獻者"), () => ctx.Open("https://github.com/burningtnt/Terracotta"));
        link.Classes.Add("link");
        link.Padding = new Thickness(0);
        link.MinHeight = 0;
        link.HorizontalAlignment = HorizontalAlignment.Left;
        link.Margin = new Thickness(0, 12, 0, 0);
        ToolTip.SetTip(link, "https://github.com/burningtnt/Terracotta");
        var content = new StackPanel();
        content.Children.Add(row);
        content.Children.Add(note);
        content.Children.Add(link);
        var card = SetupCard(T("陶瓦联机", "Terracotta", "陶瓦連線"), content, new Thickness(25, 40, 25, 22));
        return SetupScroll(25, card);
    }
    static RadioButton SetupRadio(string label, bool isChecked, string group, string? tip = null)
    {
        var radio = new RadioButton
        {
            Content = label, IsChecked = isChecked, GroupName = group,
            MinHeight = 0, Height = 22, VerticalAlignment = VerticalAlignment.Center
        };
        radio.Classes.Add("themeChoice");
        if (!string.IsNullOrEmpty(tip)) ToolTip.SetTip(radio, tip);
        return radio;
    }
    // Mirrors the original PageSetupLaunch.GetRam(LaunchRamCustom) tick mapping.
    static double SetupRamGb(double tick) => tick switch
    {
        <= 12 => tick * 0.1 + 0.3,
        <= 25 => (tick - 12) * 0.5 + 1.5,
        <= 33 => tick - 25 + 8,
        _ => (tick - 33) * 2 + 16
    };
    static int SetupRamMb(int tick) =>
        Math.Clamp((int)Math.Round(SetupRamGb(Math.Max(2, tick)) * 1024), 512, 1048576);
    static int SetupRamTick(int mb)
    {
        double gb = mb / 1024d;
        int best = 0;
        double distance = double.MaxValue;
        for (int tick = 2; tick <= 49 || SetupRamGb(tick - 1) < gb; tick++)
        {
            double next = Math.Abs(SetupRamGb(tick) - gb);
            if (next < distance) { distance = next; best = tick; }
        }
        return best;
    }


    static Grid SetupRows(params (string Name, Control Editor)[] fields)
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,*"),
            RowDefinitions = new(string.Join(",9,", fields.Select(_ => "28"))) };
        for (int i = 0; i < fields.Length; i++)
        {
            Cell(grid, SetupLabel(fields[i].Name), 2 * i, 0);
            fields[i].Editor.MinHeight = 0;
            fields[i].Editor.HorizontalAlignment = HorizontalAlignment.Stretch;
            Cell(grid, fields[i].Editor, 2 * i, 1);
        }
        return grid;
    }

    static WrapPanel SetupButtons(params Button[] buttons)
    {
        var row = new WrapPanel { ItemSpacing = 20, LineSpacing = 9 };
        foreach (var button in buttons)
        {
            button.MinWidth = 140;
            button.Height = 35;
            button.Padding = new Thickness(13,0);
            row.Children.Add(button);
        }
        return row;
    }

    Control Preferences()
    {
        var isolationTips = new[]
        {
            T("所有版本均使用同一档案，存档、Mod、资源包等均为公用。\n若存在多个安装了 Mod 的版本，可能会导致 Mod 冲突。",
                "All versions share one game folder, including worlds, mods and resource packs.\nMultiple modded versions may conflict with each other.",
                "所有版本均使用同一檔案，存檔、Mod、資源包等均為公用。\n若存在多個安裝了 Mod 的版本，可能會導致 Mod 衝突。"),
            T("可安装 Mod 的版本（例如 Forge、Fabric）均互相独立以避免 Mod 冲突，其他版本（例如原版）则不会被隔离。",
                "Modded versions (Forge, Fabric, etc.) are isolated from each other to avoid mod conflicts; other versions are not isolated.",
                "可安裝 Mod 的版本（例如 Forge、Fabric）均互相獨立以避免 Mod 衝突，其他版本（例如原版）則不會被隔離。"),
            T("将 Minecraft 快照、预发布版、远古版本、愚人节版本与其他版本进行隔离。",
                "Isolates Minecraft snapshots, pre-releases, old versions and April Fools versions from other versions.",
                "將 Minecraft 快照、預發布版、遠古版本、愚人節版本與其他版本進行隔離。"),
            T("将可安装 Mod 的版本、Minecraft 快照、预发布版、远古版本、愚人节版本与其他版本进行隔离。",
                "Isolates modded versions, snapshots, pre-releases, old versions and April Fools versions from other versions.",
                "將可安裝 Mod 的版本、Minecraft 快照、預發布版、遠古版本、愚人節版本與其他版本進行隔離。"),
            T("不同版本之间的存档、Mod、资源包等均不互通。\n这会导致不同原版版本间的存档不能共用，所以一般不推荐。",
                "Worlds, mods and resource packs are separate for every version.\nSaves cannot be shared between vanilla versions, so this is usually not recommended.",
                "不同版本之間的存檔、Mod、資源包等均不互通。\n這會導致不同原版版本間的存檔不能共用，所以一般不推薦。")
        };
        var isolation = SetupCombo([
            T("关闭","Off","關閉"),
            T("隔离可安装 Mod 的版本","Modded versions","隔離可安裝 Mod 的版本"),
            T("隔离非正式版","Previews","隔離非正式版"),
            T("隔离可安装 Mod 的版本与非正式版","Modded versions and previews","隔離可安裝 Mod 的版本與非正式版"),
            T("隔离所有版本","All versions","隔離所有版本")
        ], S.IsolationMode ?? (S.Isolate ? 4 : 0),
        i => { S.IsolationMode = i; S.Isolate = i == 4; cached.Clear(); }, isolationTips);

        int visibilityIndex = Math.Clamp(S.VisibilityMode ?? (S.HideDuringPlay ? 2 : 4), 0, 4);
        var visibilityBox = SetupCombo([
            T("游戏启动后立即关闭","Close after launch","遊戲啟動後立即關閉"),
            T("游戏启动后隐藏，游戏退出后自动关闭","Hide and close when the game exits","遊戲啟動後隱藏，遊戲退出後自動關閉"),
            T("游戏启动后隐藏，游戏退出后重新打开","Hide until the game exits","遊戲啟動後隱藏，遊戲退出後重新開啟"),
            T("游戏启动后最小化","Minimize after launch","遊戲啟動後最小化"),
            T("游戏启动后仍保持不变","Keep visible","遊戲啟動後仍保持不變")
        ], visibilityIndex, i =>
        {
            S.VisibilityMode = i;
            S.HideDuringPlay = i == 2;
        });

        var width = Field(S.LaunchWidth.ToString(CultureInfo.InvariantCulture));
        var height = Field(S.LaunchHeight.ToString(CultureInfo.InvariantCulture));
        var times = Text(" × ");
        times.FontSize = 18;
        width.Margin = new Thickness(50,0,0,0);
        foreach (var box in new[] { width, height })
        {
            box.MinWidth = box.Width = 60;
            box.MinHeight = 0;
            box.Height = 28;
            box.MaxLength = 5;
            box.Padding = new Thickness(0, 0, 5, 0);
            box.HorizontalContentAlignment = HorizontalAlignment.Center;
            box.LostFocus += (_, _) =>
            {
                if (int.TryParse(box.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= 1 and <= 99999)
                {
                    if (box == width) S.LaunchWidth = value; else S.LaunchHeight = value;
                    ctx.Save();
                }
                box.Text = (box == width ? S.LaunchWidth : S.LaunchHeight).ToString(CultureInfo.InvariantCulture);
            };
        }
        void ShowCustomSize() => width.IsVisible = times.IsVisible = height.IsVisible = S.WindowMode == 2;
        var size = SetupCombo([T("全屏", "Full screen", "全螢幕"), T("默认", "Default", "預設"),
            T("与启动器尺寸一致", "Match launcher window", "與啟動器尺寸一致"),
            T("自定义尺寸", "Custom size", "自訂尺寸")],
            S.WindowMode switch { 1 => 0, 3 => 2, 2 => 3, _ => 1 }, i =>
            {
                // Preserve the stored value 2 for existing custom sizes.
                S.WindowMode = i switch { 0 => 1, 2 => 3, 3 => 2, _ => 0 };
                ShowCustomSize();
            });
        size.Name = "ComboArgumentWindowType";
        ShowCustomSize();
        var resolution = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto") };
        Cell(resolution,size,0,0);
        Cell(resolution,width,0,1);
        Cell(resolution,times,0,2);
        Cell(resolution,height,0,3);

        var title = Field(S.GameTitle, T("默认","Default","預設"));
        title.Name = "TextArgumentTitle";
        title.MaxLength = 100;
        title.IsEnabled = OperatingSystem.IsWindows();
        ToolTip.SetTip(title, T("自定义游戏窗口的标题，若留空则不进行更改。支持 {name}、{version}、{user}、{date}、{time}。",
            "Customize the Windows game title, or leave blank. Supports {name}, {version}, {user}, {date}, {time}.",
            "自訂遊戲視窗標題，留空則不修改。支援 {name}、{version}、{user}、{date}、{time}。"));
        title.LostFocus += (_,_) => { S.GameTitle = title.Text ?? ""; ctx.Save(); };
        var info = Field(S.GameInfo);
        info.Name = "TextArgumentInfo";
        ToolTip.SetTip(info, T("该信息会显示在游戏主界面的左下角，与 F3 调试页面的左上角。Minecraft 26.1 起不再支持。",
            "Shown in the main menu and the F3 debug screen before Minecraft 26.1.",
            "該資訊會顯示在遊戲主畫面的左下角與 F3 除錯頁面的左上角。Minecraft 26.1 起不再支援。"));
        info.LostFocus += (_,_) =>
        {
            if (info.Text?.IndexOfAny(['"', '“', '”']) >= 0)
            {
                info.Text = S.GameInfo;
                Report(T("自定义信息不能包含引号。","Quotation marks are not allowed.","自訂資訊不能包含引號。"),HintKind.Red);
                return;
            }
            S.GameInfo = info.Text ?? "";
            ctx.Save();
        };
        var priority = SetupCombo([
            T("高（优先保证游戏运行，游戏性能更佳，但可能造成其他程序卡顿）","High (favor the game over other apps)","高（優先保證遊戲執行，遊戲效能更佳，但可能造成其他程式卡頓）"),
            T("中（平衡）","Normal (balanced)","中（平衡）"),
            T("低（优先保证其他程序运行，但可能让游戏卡顿，适合挂机时使用）","Low (favor other apps while idle)","低（優先保證其他程式執行，但可能讓遊戲卡頓，適合掛機時使用）")
        ], S.GamePriority, i => S.GamePriority = i);
        priority.Name = "ComboArgumentPriority";
        var launchGrid = SetupRows(
            (T("默认版本隔离", "Version isolation", "預設版本隔離"),isolation),
            (T("游戏窗口标题","Game window title","遊戲視窗標題"),title),
            (T("自定义信息","Custom info","自訂資訊"),info),
            (T("启动器可见性","Launcher visibility","啟動器可見性"),visibilityBox),
            (T("进程优先级","Process priority","處理程序優先權"),priority),
            (T("窗口大小","Window size","視窗大小"),resolution));
        var optionsCard = SetupCard(T("启动选项", "Launch options", "啟動選項"), launchGrid, new Thickness(25, 40, 25, 25));
        var changeSkin = ActionButton(T("更改皮肤", "Change skin", "更改皮膚"), OpenWardrobe);
        var skinButtons = LaunchPolicy.OnlineOnly ? SetupButtons(changeSkin) : SetupButtons(changeSkin,
            Click(T("重置皮肤", "Reset skin", "重設皮膚"), () => { ctx.OfflineSkinPath = ""; cached.Remove("home"); }));
        skinButtons.Margin = new Thickness(25, 0, 25, 20);
        var skinCard = MyCard.Collapsible(LaunchPolicy.OnlineOnly ? T("皮肤衣柜", "Wardrobe", "皮膚衣櫃")
            : T("离线皮肤", "Offline skin", "離線皮膚"),skinButtons);
        var change = InstallTransition.DownloadButton(T("版本独立设置","Version settings","版本獨立設定"),
            "M73 584L920 584 608 896C579 925 579 972 608 1001 637 1030 683 1030 712 1001L1149 565C1164 550 1170 531 1170 511 1170 492 1164 472 1149 457L712 21C683-7 637-7 608 21 579 50 579 97 608 126L920 438 73 438C33 438 0 471 0 511 0 551 33 584 73 584Z");
        change.Name = "BtnSwitch";
        change.AttachedToVisualTree += (_,_) => change.IsVisible = ctx.Version.Length > 0 && clients.Selected() == null;
        change.Click += (_,_) =>
        {
            if (ctx.Version.Length > 0 && clients.Selected() == null)
                ShowDetail(InstanceTitle(DisplayName(ctx.Version,ctx.For(ctx.Version))),InstanceOptions(true));
        };
        var page = SetupScroll(25, optionsCard, SetupMemory(), skinCard, SetupAdvanced(), change);
        change.Margin = new Thickness(0,5,0,15);
        return page;
    }

    MyCard SetupMemory()
    {
        var slider = new Slider
        {
            Name = "SliderRamCustom", IsEnabled = !S.AutoMemory,
            Minimum = 2, Maximum = Math.Max(49, SetupRamTick(S.MemoryMb)), Value = SetupRamTick(S.MemoryMb),
            TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Height = 22
        };
        BindSliderProgress(slider);
        var auto = SetupRadio(T("自动配置","Automatic","自動設定"), S.AutoMemory,"LaunchRamType",
            T("根据安装的 Mod 量与电脑剩余内存，动态调整为游戏分配的内存","Adjust memory based on mods and available RAM.","根據已安裝的 Mod 數量與可用記憶體動態調整。"));
        var custom = SetupRadio(T("自定义","Custom","自訂"), !S.AutoMemory,"LaunchRamType");
        auto.Name = "RadioRamType0";
        custom.Name = "RadioRamType1";
        var optimize = new CheckBox { Name = "CheckArgumentRam", IsChecked = S.OptimizeMemory,
            Content = T("启动游戏前进行内存优化","Optimize memory before launch","啟動遊戲前進行記憶體最佳化"), MinHeight = 0, Height = 22 };
        ToolTip.SetTip(optimize,T("启动前回收启动器的托管内存，可能延长启动耗时。","Collect unused launcher memory before starting. This may delay launch.","啟動前回收啟動器的受控記憶體，可能延長啟動耗時。"));
        optimize.Click += (_,_) => { S.OptimizeMemory = optimize.IsChecked == true; ctx.Save(); };
        var choice = new Grid { ColumnDefinitions = new("130,*"), RowDefinitions = new("20,9,20,9,22"), Margin = new Thickness(0,0,0,3) };
        auto.Height = custom.Height = 20;
        Cell(choice,auto,0,0);
        Cell(choice,custom,2,0);
        Cell(choice,slider,2,1);
        Grid.SetColumnSpan(optimize,2);
        Cell(choice,optimize,4,0);
        var usedColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var gameColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var emptyColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var ramBar = new Grid { Margin = new Thickness(0, 11, 2, 0), RowDefinitions = new RowDefinitions("Auto,4,Auto") };
        ramBar.ColumnDefinitions.Add(usedColumn);
        ramBar.ColumnDefinitions.Add(gameColumn);
        ramBar.ColumnDefinitions.Add(emptyColumn);
        var usedTitle = new TextBlock
        {
            Text = T("已使用内存", "Used memory", "已使用記憶體"), FontSize = 11, Opacity = 0.7,
            Margin = new Thickness(2, 0, 0, 5)
        };
        var gameTitle = new TextBlock
        {
            Text = T("游戏分配", "Allocated to game", "遊戲分配"), FontSize = 11, Opacity = 0.7,
            Margin = new Thickness(2, 0, 0, 5)
        };
        var captions = new Grid { ColumnDefinitions = new("*,*") };
        var values = new Grid { ColumnDefinitions = new("*,*") };
        Grid.SetColumnSpan(captions, 3);
        Grid.SetColumnSpan(values, 3);
        Cell(ramBar, captions, 0, 0);
        Cell(ramBar, values, 2, 0);
        Cell(captions, usedTitle, 0, 0);
        Cell(captions, gameTitle, 0, 1);
        Cell(ramBar, new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(Color.Parse("#2B4BAD"), 0),
                    new GradientStop(Color.Parse("#243C8A"), 0.5)
                ]
            }
        }, 1, 0);
        Cell(ramBar, new Border { Background = Blue, Opacity = 0.5 }, 1, 1);
        Cell(ramBar, new Border { Background = Ink("#D6DFF7"), Opacity = 0.7 }, 1, 2);
        var usedValue = new TextBlock { FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        var totalValue = new TextBlock { FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        var usedLine = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(2, 3, 0, 0),
            Children = { usedValue, totalValue }
        };
        var gameValue = new TextBlock { FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 3, 0, 0) };
        Cell(values, usedLine, 0, 0);
        Cell(values, gameValue, 0, 1);

        string loader = "";
        int mods = 0;
        void UpdateRamBar()
        {
            var (totalGb, availableGb) = LaunchMemory.Read();
            double usedGb = Math.Clamp(totalGb - availableGb, 0, totalGb);
            double gameGb = (S.AutoMemory ? LaunchMemory.AutomaticMb(availableGb,loader,mods) : S.MemoryMb) / 1024d;
            double ratio = Math.Clamp(usedGb / Math.Max(.1,totalGb), .05, .95);
            foreach (var labels in new[] { captions, values })
            {
                labels.ColumnDefinitions[0].MinWidth = 142;
                labels.ColumnDefinitions[1].MinWidth = 94;
                labels.ColumnDefinitions[0].Width = new GridLength(ratio, GridUnitType.Star);
                labels.ColumnDefinitions[1].Width = new GridLength(1-ratio, GridUnitType.Star);
            }
            double gameActual = Math.Min(gameGb, availableGb);
            double emptyGb = Math.Max(0, totalGb - usedGb - gameGb);
            usedColumn.Width = new GridLength(Math.Max(0.01, usedGb), GridUnitType.Star);
            gameColumn.Width = new GridLength(Math.Max(0.01, gameActual), GridUnitType.Star);
            emptyColumn.Width = new GridLength(Math.Max(0.01, emptyGb), GridUnitType.Star);
            string Gb(double value) => Math.Round(value, 1).ToString("0.0", CultureInfo.CurrentCulture);
            usedValue.Text = usedGb > 0 ? Gb(usedGb) + " GB" : "—";
            totalValue.Text = totalGb > 0 ? " / " + Gb(totalGb) + " GB" : "";
            gameValue.Text = Gb(gameGb) + " GB" +
                (usedGb > 0 && Math.Abs(gameGb - gameActual) > 0.005 ? " (" + T("可用", "Available", "可用") + " " + Gb(gameActual) + " GB)" : "");
        }
        void Choose(bool automatic)
        {
            S.AutoMemory = automatic;
            slider.IsEnabled = !automatic;
            ctx.Save();
            UpdateRamBar();
        }
        auto.Click += (_,_) => Choose(true);
        custom.Click += (_,_) => Choose(false);
        slider.ValueChanged += (_, _) =>
        {
            if (!slider.IsEnabled) return;
            int next = SetupRamMb((int)Math.Round(slider.Value));
            if (S.MemoryMb == next) return;
            S.MemoryMb = next;
            ctx.Save();
            UpdateRamBar();
        };
        UpdateRamBar();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_,_) => UpdateRamBar();
        ramBar.AttachedToVisualTree += (_,_) =>
        {
            loader = ctx.Version.Length == 0 ? "" : ctx.Loader;
            mods = loader is "" or "OptiFine" ? 0 : LaunchMemory.ModCount(ctx.Instance);
            UpdateRamBar();
            timer.Start();
        };
        ramBar.DetachedFromVisualTree += (_,_) => timer.Stop();
        return SetupCard(T("内存分配", "Memory allocation", "記憶體分配"), new StackPanel { Children = { choice, ramBar } });
    }

    MyCard SetupAdvanced()
    {
        var vm = Field(S.Jvm);
        vm.LostFocus += (_,_) => { S.Jvm = vm.Text ?? ""; ctx.Save(); };
        var args = Field(S.Arguments);
        args.LostFocus += (_,_) => { S.Arguments = args.Text ?? ""; ctx.Save(); };
        var java = new ComboBox { Height = 28, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        string[] paths = [];
        bool populating = false;
        void RefreshJava(string path, IEnumerable<string>? results = null)
        {
            populating = true;
            try
            {
                paths = new[] { path }.Concat(results ?? paths).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToArray();
                java.ItemsSource = new[] { T("自动选择 Java", "Select Java automatically", "自動選擇 Java") }.Concat(paths).ToArray();
                java.SelectedIndex = Array.IndexOf(paths,path) + 1;
            }
            finally { populating = false; }
        }
        void SetJava(string path) { S.JavaPath = path; RefreshJava(path); ctx.Save(); }
        RefreshJava(S.JavaPath);
        java.SelectionChanged += (_,_) =>
        {
            if (populating || java.SelectedIndex < 0) return;
            S.JavaPath = java.SelectedIndex == 0 ? "" : paths[java.SelectedIndex - 1];
            ctx.Save();
        };
        var scan = ActionButton(T("搜索 Java", "Scan for Java", "搜尋 Java"), async () =>
        {
            var found = await Task.Run(() => GameEngine.JavaCandidates().Distinct().ToArray());
            RefreshJava(S.JavaPath, found);
            Report(T($"找到 {found.Length} 个 Java", $"Found {found.Length} Java runtimes", $"找到 {found.Length} 個 Java"));
        });
        var javaRow = new Grid { ColumnDefinitions = new("*,Auto") };
        scan.Classes.Add("flat");
        scan.MinHeight = 0;
        scan.Height = 28;
        scan.Margin = new Thickness(5,0,0,0);
        Cell(javaRow, java, 0);
        Cell(javaRow, scan, 0, 1);
        var fields = SetupRows((T("Java 虚拟机参数","JVM arguments","Java 虛擬機參數"), vm),
            (T("游戏参数","Game arguments","遊戲參數"), args), (T("Java 列表","Java runtimes","Java 清單"), javaRow));
        int[] versions = [8,16,17,21,25];
        var releases = SetupCombo(versions.Select(v => "Java " + v).ToArray(),3);
        var buttons = SetupButtons(
            ActionButton(T("手动导入", "Import Java", "手動匯入"),async () =>
            {
                if (await ctx.ChooseFileAsync() is string path) SetJava(path);
            }),
            ActionButton(T("下载 Java","Download Java","下載 Java"),() => Run(async ct =>
                SetJava(await Game.EnsureJavaAsync(versions[releases.SelectedIndex],TaskProgress(),ct)))));
        var row = new WrapPanel { ItemSpacing = 20, LineSpacing = 9, Children = { releases, buttons } };
        var pane = Column(fields, row);
        pane.Margin = new Thickness(25, 0, 25, 20);
        return MyCard.Collapsible(T("高级选项","Advanced options","進階選項"), pane);
    }

    // Font enumeration can be expensive on systems with many typefaces.
    // The desktop rebuilds this page on every theme change.
    static readonly Dictionary<string,string[]> setupFonts = new();
    static string[] SetupFontNames()
    {
        string locale = CultureInfo.CurrentCulture.Name;
        if (setupFonts.TryGetValue(locale,out var names)) return names;
        return setupFonts[locale] = FontManager.Current.SystemFonts.Select(f => f.Name)
        .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.CurrentCulture).ToArray();
    }

    Control Appearance()
    {
        var announcement = Text(T("蓝色，蓝色，还是蓝色！想要更多主题？请使用 PCL 官方快照版！",
            "Blue, blue and more blue! For more themes, try the official PCL snapshot.",
            "藍色，藍色，還是藍色！想要更多主題？請使用 PCL 官方快照版！"));
        announcement.TextAlignment = TextAlignment.Center;
        announcement.Margin = new Thickness(0,0,0,12);
        var official = Click(T("获取官方快照版","Get the official snapshot","取得官方快照版"),
            () => ctx.Open("https://meloong.com/afd/a/LTCat"));
        official.MinWidth = 210;
        official.Height = 35;
        official.Padding = new Thickness(16,0);
        official.HorizontalAlignment = HorizontalAlignment.Center;
        var promo = new Border
        {
            Background = Ink("#087F7F7F"), CornerRadius = new CornerRadius(4), Padding = new Thickness(18,15),
            Margin = new Thickness(0,8,0,14), Child = new StackPanel { Children = { announcement,official } }
        };
        var themes = new Grid { Height = 34, ColumnDefinitions = new("Auto,*,*"), Margin = new Thickness(0,0,0,7) };
        var themeLabel = SetupLabel(T("主题", "Theme", "主題"));
        themeLabel.Margin = new Thickness(0,0,20,0);
        Cell(themes,themeLabel,0);
        void Theme(int col, int id, string label)
        {
            var radio = SetupRadio(label, S.Theme == id, "SetupTheme");
            radio.Name = "RadioLauncherTheme" + id;
            radio.Click += (_,_) =>
            {
                if (radio.IsChecked != true || S.Theme == id) return;
                S.Theme = id;
                if (S.CommunityTheme is { } appearance)
                {
                    appearance.BaseTheme = id;
                    ctx.Save();
                    ReloadSetup();
                    return;
                }
                ctx.Save();
                // Keep the live controls and scroll offset. Rebuilding font pickers during
                // selection can dispatch another selection change while still in Click.
                Dispatcher.UIThread.Post(() =>
                {
                    if (disposed || S.Theme != id) return;
                    ApplyPalette();
                    cached.Clear();
                    titleGroups = null;
                    ShowTitle(innerTitle);
                    sideGroup = null;
                    if (sidebar.IsVisible && Where(current) >= 0) BuildSide(groups[Where(current)]);
                });
            };
            Cell(themes,radio,0,col);
        }
        Theme(1,0,T("原版蓝","Original Blue","原版藍"));
        Theme(2,42,T("星空蓝","Star Blue","星空藍"));
        var splash = Check(T("打开启动器时显示 JimmCL 图标","Show the JimmCL icon on startup","開啟啟動器時顯示 JimmCL 圖示"),S.ShowStartupLogo);
        splash.MinHeight = 0;
        splash.Height = 22;
        splash.Margin = new Thickness(-1,0,0,1);
        splash.Click += (_,_) => { S.ShowStartupLogo = splash.IsChecked == true; ctx.Save(); };
        var general = SetupCard(T("基础","General","基礎"),new StackPanel { Children = { promo,themes,splash } },
            new Thickness(25,40,25,17));

        var names = SetupFontNames();
        ComboBox FontChoice(string name, string saved, Action<string> save)
        {
            var editor = SetupCombo([T("默认","Default","預設"), .. names],
                Array.FindIndex(names, font => string.Equals(font,saved,StringComparison.OrdinalIgnoreCase)) + 1,
                i =>
                {
                    string value = i == 0 ? "" : names[i-1];
                    if (value == saved) return;
                    save(value);
                    ReloadSetup();
                });
            editor.Name = name;
            editor.MinWidth = 240;
            return editor;
        }
        var fontControls = new StackPanel { Children =
        {
            PresentationRow(T("全局字体","Global font","全域字型"),FontChoice("UiGlobalFont",S.Font,v => S.Font = v)),
            PresentationRow(T("MOTD 字体","MOTD font","MOTD 字型"),FontChoice("UiMotdFont",S.MotdFont,v => S.MotdFont = v))
        }};
        var fontCard = SetupCard(T("字体","Fonts","字型"),fontControls,new Thickness(25,40,25,18));

        void SetImage(string file)
        {
            S.Background = file;
            ctx.Save();
            ReloadSetup();
        }
        var choose = ActionButton(T("选择背景", "Choose image", "選擇背景"),async () =>
        {
            if (await ctx.ChooseFileAsync() is string file) SetImage(file);
        });
        var clear = Click(T("清空背景图片","Clear background","清空背景圖片"),() => SetImage(""));
        clear.IsVisible = S.Background.Length != 0;
        var image = SetupCard(T("背景图片","Background image","背景圖片"),SetupButtons(choose,clear),new Thickness(25,40,25,20));
        var music = SetupCard(T("背景音乐","Background music","背景音樂"),
            SetupButtons(Click(T("打开文件夹","Open folder","開啟資料夾"),() => ctx.Open(playlist.MusicDirectory)),
                ActionButton(T("刷新背景音乐","Refresh music","重新整理背景音樂"),playlist.RefreshDirectory),
                Click(T("管理本地音乐","Local music","管理本機音樂"),
                () => ShowDetail(T("背景音乐","Background music","背景音樂"),playlist.Panel()))),new Thickness(25,42,25,20));
        return SetupScroll(25,general,GlassSettings(),LayoutOptions(),fontCard,image,music,LogoSettings(),HomeSettings(),FeatureHidingCard());
    }

    // Draw the active track up to the thumb centre. The track buttons
    // remain transparent hit targets even when the slider is disabled.
    static void BindSliderProgress(Slider slider)
    {
        Border? fill = null;
        void Refresh()
        {
            if (fill == null) return;
            double fraction = (slider.Value - slider.Minimum) / Math.Max(1,slider.Maximum - slider.Minimum);
            fill.Width = 5 + Math.Max(0,slider.Bounds.Width-10) * Math.Clamp(fraction,0,1);
        }
        slider.TemplateApplied += (_,e) => { fill = e.NameScope.Find("PART_Filled") as Border; Refresh(); };
        slider.SizeChanged += (_,_) => Refresh();
        slider.ValueChanged += (_,_) => Refresh();
    }

    void ApplyDownloadSettings()
    {
        GameEngine.ConfigureLimits(S.DownloadThreads, S.DownloadSpeed);
        GameEngine.ConfigureSources(S.DownloadSource, S.VersionSource);
    }

    Control DownloadSettings()
    {
        string automatic = T("优先使用官方源，在加载缓慢时换用镜像源","Prefer official, switch to a mirror if slow","優先使用官方源，在載入緩慢時換用鏡像源");
        string official = T("尽量使用官方源","Prefer official sources","儘量使用官方源");
        var files = SetupCombo([T("尽量使用镜像源","Prefer mirrors","儘量使用鏡像源"),automatic,official],
            S.DownloadSource, i => { S.DownloadSource = i; ApplyDownloadSettings(); });
        var versions = SetupCombo([T("尽量使用镜像源（可能缺少刚刚更新的版本）",
            "Prefer mirrors (recent versions may be missing)","儘量使用鏡像源（可能缺少剛剛更新的版本）"),automatic,official],
            S.VersionSource, i => { S.VersionSource = i; ApplyDownloadSettings(); cached.Remove("install"); });
        files.Name = "ComboDownloadSource";
        versions.Name = "ComboDownloadVersion";

        int revision = 0;
        bool pending = false;
        void SavePending()
        {
            if (!pending) return;
            pending = false;
            try { ctx.Save(); }
            catch (Exception ex) { Report(ex.Message, HintKind.Red); }
        }
        async Task SaveWhenIdle(int edit)
        {
            await Task.Delay(180).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() => { if (edit == revision && !disposed) SavePending(); });
        }
        Control Limit(string name,int min,int max,int value,Action<int> set,Func<int,string> display)
        {
            var slider = new Slider { Name = name, Minimum = min, Maximum = max, Value = value, Height = 22,
                TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, VerticalAlignment = VerticalAlignment.Center };
            BindSliderProgress(slider);
            ToolTip.SetTip(slider,display(value));
            slider.ValueChanged += (_,_) =>
            {
                int tick = (int)Math.Round(slider.Value);
                set(tick);
                ToolTip.SetTip(slider,display(tick));
                ApplyDownloadSettings();
                pending = true;
                _ = SaveWhenIdle(++revision);
            };
            slider.DetachedFromVisualTree += (_,_) => SavePending();
            return slider;
        }
        var threads = Limit("SliderDownloadThread",0,255,S.DownloadThreads-1,
            i => S.DownloadThreads = i+1, i => (i+1).ToString(CultureInfo.CurrentCulture));
        var speed = Limit("SliderDownloadSpeed",0,42,S.DownloadSpeed,i => S.DownloadSpeed = i,
            i => i == 42 ? T("无限制","Unlimited","無限制") : $"{GameEngine.SpeedLimitBytes(i) / 1048576d:0.#} M/s");
        var fields = SetupRows(
            (T("文件下载源","File source","檔案下載源"), files),
            (T("版本列表源","Version list source","版本清單源"), versions),
            (T("最大线程数","Max threads","最大執行緒數"), threads),
            (T("速度限制","Speed limit","速度限制"), speed));
        fields.RowDefinitions = new("28,7,28,7,27,0,27,0,Auto");
        if (ctx.Language != "en-US") fields.ColumnDefinitions[0].Width = new GridLength(105);
        Cell(fields,SetupLabel(T("目标文件夹","Destination","目標資料夾")),8,0);
        var help = Text(T("请在 启动 → 版本选择 → 文件夹列表 中更改下载目标文件夹。\n在某个文件夹或游戏版本上右键，即可选择打开对应文件夹。",
            "Change the destination under Play → Select version → Folders. Right-click a folder or game version to open it.",
            "請在 啟動 → 版本選擇 → 資料夾清單 中更改下載目標資料夾。\n在資料夾或版本上按右鍵即可開啟。"));
        help.Opacity = .5;
        Cell(fields,help,8,1);
        return SetupCard(T("下载","Download","下載"),fields,new Thickness(25,37,25,20));
    }

    Control SystemSettings()
    {
        // PageSetupSystem.xaml.vb currently uses the same hint for both buttons.
        void Pending() => Report(T("该功能尚在开发中！","This feature is still under development!","此功能尚在開發中！"));
        var log = Check(T("每次打开 JimmCL 时保存启动日志", "Save a startup log each time JimmCL opens", "每次開啟 JimmCL 時儲存啟動記錄"),S.SaveStartupLog);
        log.Name = "SaveStartupLog";
        log.Click += (_,_) => { S.SaveStartupLog = log.IsChecked == true; ctx.Save(); };
        ToolTip.SetTip(log,T("下次启动生效。每次单独保存一份，关闭后保留已有日志。",
            "Applies on next start. Each launch creates a new file. Existing logs are kept.",
            "下次啟動生效。每次單獨儲存一份，關閉後保留已有記錄。"));
        var openLogs = Click(T("打开日志文件夹","Open log folder","開啟記錄資料夾"), () =>
        {
            try { ctx.Open(Directory.CreateDirectory(StartupTrace.LogFolder(ctx.Data)).FullName); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                Report(T("无法打开日志文件夹，请检查读写权限。","Cannot open the log folder. Check permissions.","無法開啟記錄資料夾，請檢查讀寫權限。"),HintKind.Red);
            }
        });
        openLogs.Name = "OpenStartupLogs";
        var launcher = SetupCard(T("启动器", "Launcher", "啟動器"),new StackPanel { Spacing = 12, Children =
        {
            new WrapPanel { ItemSpacing = 15, LineSpacing = 8, Children = { log,openLogs } },
            SetupButtons(Click(T("导出设置", "Export settings", "匯出設定"),Pending),
                Click(T("导入设置", "Import settings", "匯入設定"),Pending))
        }},new Thickness(25,40,25,20));
        var animations = SetupCombo([T("正常","Normal","正常"), T("关闭","Off","關閉")],
            S.Animations ? 0 : 1, i => { S.Animations = i == 0; ReloadSetup(); });
        var storageLabels = new[]
        {
            T("可执行文件旁（便携）", "Beside executable (portable)", "可執行檔旁（可攜）"),
            T("当前用户共享", "Shared by this user", "目前使用者共享"),
            T("本机所有用户共享", "Shared by all users on this device", "本機所有使用者共享"),
        };
        int StorageIndex(ConfigStorageMode value) => value switch
        {
            ConfigStorageMode.Portable => 0,
            ConfigStorageMode.Machine => 2,
            _ => 1,
        };
        ConfigStorageMode StorageModeAt(int value) => value switch
        {
            0 => ConfigStorageMode.Portable,
            2 => ConfigStorageMode.Machine,
            _ => ConfigStorageMode.User,
        };
        var storageLocation = SetupCombo(storageLabels, StorageIndex(ctx.PendingStorageMode ?? ctx.StorageMode));
        storageLocation.Name = "ComboStorageMode";
        storageLocation.IsEnabled = !ctx.StorageModeLocked;
        if (ctx.StorageModeLocked)
            ToolTip.SetTip(storageLocation, T("当前通过 --data-dir 或 JIMMCL_DATA_DIR 使用隔离目录，不能在这里切换配置位置。",
                "This session uses an isolated directory via --data-dir or JIMMCL_DATA_DIR, so its storage location cannot be changed here.",
                "目前透過 --data-dir 或 JIMMCL_DATA_DIR 使用隔離目錄，不能在這裡切換設定位置。"));
        int appliedStorage = storageLocation.SelectedIndex;
        bool selectingStorage = false;
        storageLocation.SelectionChanged += (_, _) =>
        {
            if (selectingStorage || storageLocation.SelectedIndex < 0 ||
                storageLocation.SelectedIndex == appliedStorage) return;
            int chosen = storageLocation.SelectedIndex;
            ConfigStorageMode mode = StorageModeAt(chosen);
            try
            {
                var change = ConfigStorage.SwitchMode(mode, ctx.Data, S);
                appliedStorage = chosen;
                ctx.PendingStorageMode = mode;
                string message = change.Copied
                    ? T($"已切换为「{storageLabels[chosen]}」，并复制了当前配置和凭据。请重启 JimmCL 使新目录生效。",
                        $"Switched to \"{storageLabels[chosen]}\" and copied the current settings and credentials. Restart JimmCL to use the new directory.",
                        $"已切換為「{storageLabels[chosen]}」，並複製目前設定和憑據。請重新啟動 JimmCL 使新目錄生效。")
                    : change.DestinationHadSettings
                        ? T($"已选择「{storageLabels[chosen]}」；目标目录已有配置，未覆盖它。请重启 JimmCL 使新目录生效。",
                            $"Selected \"{storageLabels[chosen]}\". That directory already has settings; they were not overwritten. Restart JimmCL to use it.",
                            $"已選擇「{storageLabels[chosen]}」；目標目錄已有設定，未覆寫它。請重新啟動 JimmCL 使新目錄生效。")
                        : T($"已选择「{storageLabels[chosen]}」。请重启 JimmCL 使新目录生效。",
                            $"Selected \"{storageLabels[chosen]}\". Restart JimmCL to use the new directory.",
                            $"已選擇「{storageLabels[chosen]}」。請重新啟動 JimmCL 使新目錄生效。");
                Report(message, HintKind.Green);
            }
            catch (Exception ex)
            {
                selectingStorage = true;
                try { storageLocation.SelectedIndex = appliedStorage; }
                finally { selectingStorage = false; }
                Report(T($"无法使用此配置目录：{ex.Message}",
                    $"This configuration directory cannot be used: {ex.Message}",
                    $"無法使用此設定目錄：{ex.Message}"), HintKind.Red);
            }
        };
        var pane = SetupRows(
            (T("配置目录位置", "Configuration directory", "設定目錄位置"), storageLocation),
            (T("动画速度", "Animation speed", "動畫速度"), animations));
        pane.Margin = new Thickness(25,0,25,15);
        return SetupScroll(25, DownloadSettings(), CommunitySettings(), NotificationSettings(), launcher, MyCard.Collapsible(T("调试选项","Debug options","偵錯選項"),pane));
    }
}
