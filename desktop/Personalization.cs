using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class DesktopSettings
{
    public HashSet<string> HiddenPages { get; set; } = [];
    public int LogoMode { get; set; } = 1;
    public string LogoText { get; set; } = "";
    public string LogoImage { get; set; } = "";
    public int HomeMode { get; set; }
    // Read old single-preset profiles once. New profiles only store cards.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int HomePreset { get; set; }
    public string HomeUrl { get; set; } = "";
    public int CommunitySource { get; set; } = 2;
    public bool TranslateDescriptions { get; set; } = true;
    public int DownloadNameFormat { get; set; } = 1;
    public int ModNameStyle { get; set; }
    public bool UpdateRelease { get; set; }
    public bool UpdateSnapshot { get; set; }
    public string LastRelease { get; set; } = "";
    public string LastSnapshot { get; set; } = "";
}

public sealed partial class MainWindow
{
    bool revealHidden;
    static bool IsSocialPage(string key) => key is "friends" or "rooms" or "servers";
    // Preserve the existing per-page settings independently of the parent tab and F12.
    bool ConfiguredHidden(string key) => key switch
    {
        "rooms" => S.HideRooms,
        "servers" => S.HideServers,
        _ => S.HiddenPages?.Contains(key) == true
    };
    internal bool Hidden(string key) => (key == "mail" || !revealHidden) &&
        (ConfiguredHidden(key) || IsSocialPage(key) && ConfiguredHidden("top-rooms") ||
         key == "global-gallery" && ConfiguredHidden("top-profile"));
    string InstanceTitle(string name) => T("版本设置","Version settings","版本設定") +
        (string.IsNullOrWhiteSpace(name) ? "" : " - " + name);

    Grid WithReset(Button action,Grid icon,string id,SideEntry entry)
    {
        bool compact = false, keyboard = false;
        var track = new TitleTrack();
        var turn = new RotateTransform();
        var glyph = D.Glyph("M2,6 A6,6 0 1 1 2,10 M2,2 V6 H6",13,13);
        glyph.Stroke = Blue;
        glyph.RenderTransform = turn;
        var reset = D.Surface(glyph,async () =>
        {
            if (compact && (id != current || changingPage)) return;
            if (!await ctx.WarnAsync(T("是否要初始化该页的所有设置？该操作不可撤销。",
                "Reset all settings on this page? This cannot be undone.","是否要初始化該頁的所有設定？此操作無法復原。"))) return;
            ResetPage(id);
        });
        reset.VerticalAlignment = VerticalAlignment.Center;
        reset.Name = "Reset-" + id;
        string tip = T("初始化本页设置","Reset this page","初始化本頁設定");
        ToolTip.SetTip(reset,tip);
        Avalonia.Automation.AutomationProperties.SetName(reset,tip);
        var row = new Grid { Children = { action, reset } };
        void Sync(bool animate = true)
        {
            // The active icon keeps a fixed hit target throughout the crossfade.
            // Inactive rows pass the first click straight through to navigation.
            bool active = action.Classes.Contains("current");
            bool show = compact ? active && (reset.IsPointerOver || keyboard)
                                : row.IsPointerOver || row.IsKeyboardFocusWithin;
            reset.IsEnabled = !compact || active;
            reset.IsHitTestVisible = compact ? active : show;
            double start = reset.Opacity, duration = show ? 160 : 125;
            track.Run(row,compact && animate && S.Animations,duration,ms =>
            {
                double progress = TitleMix(start,show ? 1 : 0,TitleSoftOut.Ease(ms/duration));
                reset.Opacity = progress;
                icon.Opacity = compact ? 1-progress : 1;
                turn.Angle = compact ? -60*(1-progress) : 0;
            });
        }
        void LayoutReset(bool collapsed)
        {
            compact = collapsed;
            reset.Width = reset.Height = compact ? 32 : 25;
            glyph.Width = glyph.Height = compact ? 18 : 13;
            reset.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Right;
            reset.Margin = compact ? default : new Thickness(0,0,5,0);
            Sync(false);
        }
        entry.SelectionChanged = () => Sync(false);
        OnSidebarMode(row,LayoutReset);
        row.PointerEntered += (_,_) => { if (!compact) Sync(); };
        row.PointerExited += (_,_) => { if (!compact) Sync(); };
        row.GotFocus += (_,e) =>
        {
            keyboard = reset.IsFocused && e.NavigationMethod is Avalonia.Input.NavigationMethod.Tab or Avalonia.Input.NavigationMethod.Directional;
            Sync();
        };
        row.LostFocus += (_,_) => { keyboard = false; Sync(); };
        reset.PointerEntered += (_,_) => { if (compact) Sync(); };
        reset.PointerExited += (_,_) => { if (compact) Sync(); };
        LayoutReset(false);
        return row;
    }

    internal void ResetPage(string id)
    {
        switch (id)
        {
            case "settings":
                S.GameTitle = ""; S.GameInfo = "JimmCL"; S.GamePriority = 1;
                S.AutoMemory = true; S.OptimizeMemory = false; S.MemoryMb = 4096;
                S.JavaPath = S.Arguments = S.Jvm = ""; S.Isolate = true;
                S.VisibilityMode = S.IsolationMode = null; S.HideDuringPlay = false;
                S.WindowMode = 0; S.LaunchWidth = 854; S.LaunchHeight = 480;
                S.OfflineSkinPath = "";
                break;
            case "link-settings": S.LinkPlayerName = ""; break;
            case "appearance":
                if (S.CommunityTheme != null) new Themes.CommunityThemeStore(ctx.Data).RestorePreviousAppearance(S);
                S.WindowShape = new();
                S.LastGlass = null; S.LastGlassCard = null; S.LastLayoutRadius = null;
                S.TwoColumnHome = S.RoundedLayout = false;
                S.LayoutRadius = 18;
                S.Theme = 42; S.Font = S.MotdFont = S.Background = "";
                S.ShowStartupLogo = true; S.LogoMode = 1; S.LogoImage = S.LogoText = "";
                S.HomeMode = S.HomePreset = 0; S.HomeUrl = "";
                S.HomeCards.RemoveAll(c => c.Kind == "saved-home");
                S.HiddenPages = []; S.HideRooms = S.HideServers = false;
                break;
            case "system":
                S.DownloadSource = S.VersionSource = S.DownloadNameFormat = 1;
                S.DownloadSpeed = 42; S.DownloadThreads = 64;
                S.CommunitySource = 2; S.ModNameStyle = 0; S.TranslateDescriptions = true;
                S.UpdateSnapshot = S.UpdateRelease = false;
                S.Animations = true;
                ApplyDownloadSettings();
                break;
            default: return;
        }
        ctx.Save();
        ReloadSetup();
    }

    Control CommunitySettings()
    {
        var source = SetupCombo([T("尽量使用镜像源（可能缺少刚刚更新的版本）","Prefer mirrors (recent versions may be missing)","儘量使用鏡像源（可能缺少剛剛更新的版本）"),
            T("仅在官方源加载缓慢时改用镜像源","Use mirrors if official sources are slow","僅在官方源載入緩慢時改用鏡像源"),
            T("尽量使用官方源","Prefer official sources","儘量使用官方源")], S.CommunitySource, i => S.CommunitySource = i);
        source.Name = "ComboDownloadMod";
        var example = T("机械动力","Create","機械動力");
        const string file = "create-1.21.1-6.0.4";
        var format = SetupCombo([$"【{example}】{file}",$"[{example}] {file}",$"{example}-{file}",$"{file}-{example}",file],
            S.DownloadNameFormat, i => S.DownloadNameFormat = i);
        format.Name = "ComboDownloadTranslateV2";
        var style = SetupCombo([T("标题显示译名，详情显示文件名","Title first, file name below","標題顯示譯名，詳情顯示檔名"),
            T("标题显示文件名，详情显示译名","File name first, title below","標題顯示檔名，詳情顯示譯名")],
            S.ModNameStyle,i => S.ModNameStyle = i);
        style.Name = "ComboModLocalNameStyle";
        var translate = Check(T("自动翻译资源简介，悬停查看原文", "Translate summaries into Chinese and show originals on hover", "自動翻譯資源簡介，懸停查看原文"),S.TranslateDescriptions);
        translate.Name = "TranslateResourceDescriptions";
        translate.Click += (_,_) => { S.TranslateDescriptions = translate.IsChecked == true; ctx.Save(); };
        return SetupCard(T("社区资源","Community","社群資源"),SetupRows((T("来源","Source","來源"),source),
            (T("中文简介","Chinese text","中文簡介"),translate),
            (T("文件名格式","File name format","檔名格式"),format),(T("Mod 管理样式","Mod list style","Mod 管理樣式"),style)));
    }

    Control NotificationSettings()
    {
        var release = Check(T("正式版更新提示","Releases","正式版更新提示"),S.UpdateRelease);
        var snapshot = Check(T("测试版更新提示","Snapshots","測試版更新提示"),S.UpdateSnapshot);
        release.Click += (_,_) => { S.UpdateRelease = release.IsChecked == true; ctx.Save(); };
        snapshot.Click += (_,_) => { S.UpdateSnapshot = snapshot.IsChecked == true; ctx.Save(); };
        return SetupCard(T("辅助功能","Additional features","輔助功能"),
            SetupRows((T("游戏更新提示","Game updates","遊戲更新提示"),Line(35,release,snapshot))));
    }

    async Task NotifyGameUpdates(CancellationToken token)
    {
        if (!S.UpdateRelease && !S.UpdateSnapshot) return;
        try
        {
            var versions = await Game.CatalogAsync(token);
            if (disposed || token.IsCancellationRequested) return;
            foreach (var kind in new[] { "release", "snapshot" })
            {
                bool release = kind == "release";
                if (!(release ? S.UpdateRelease : S.UpdateSnapshot)) continue;
                var latest = versions.FirstOrDefault(v => v.Type == kind);
                if (latest == null) continue;
                string last = release ? S.LastRelease : S.LastSnapshot;
                if (last == latest.Id) continue;
                if (release) S.LastRelease = latest.Id; else S.LastSnapshot = latest.Id;
                ctx.Save();
                if (last.Length != 0)
                    Report(T($"Minecraft {latest.Id} 已发布！",$"Minecraft {latest.Id} is available!",$"Minecraft {latest.Id} 已發布！"));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed) Report(ex.Message,HintKind.Red); }
    }

    Control Choices(string group, int selected, (string Text,int Id)[] items, Action<int> select)
    {
        var row = new Grid { ColumnDefinitions = new(string.Join(",",Enumerable.Repeat("*",items.Length))),Height = 22 };
        for (int i=0; i<items.Length; i++)
        {
            var item = items[i];
            var radio = SetupRadio(item.Text,selected == item.Id,group);
            radio.Name = "Radio" + group + item.Id;
            radio.Click += (_,_) =>
            {
                if (radio.IsChecked != true) return;
                select(item.Id);
                ctx.Save();
            };
            Cell(row,radio,0,i);
        }
        return row;
    }

    Control LogoSettings()
    {
        var text = Field(S.LogoText,"JimmCL");
        text.MaxLength = 100;
        text.MinHeight = 0; text.Height = 28;
        var words = SetupRows((T("标题栏文本","Title text","標題列文字"),text));
        text.TextChanged += (_,_) =>
        {
            if (S.LogoMode != 2) return;
            S.LogoText = text.Text ?? "";
            ApplyTitleLogo(2,S.LogoText,S.LogoImage);
        };
        text.LostFocus += (_,_) => ctx.Save();
        var image = SetupButtons(ActionButton(T("选择图片","Choose image","選擇圖片"),async () =>
        {
            string? image = await ctx.ChooseFileAsync();
            if (image == null) return;
            try
            {
                using var preview = new Avalonia.Media.Imaging.Bitmap(image);
                S.LogoImage = image;
                ApplyTitleLogo(S.LogoMode,S.LogoText,image);
                ctx.Save();
            }
            catch (Exception ex) { Report(ex.Message,HintKind.Red); }
        }));
        void Select(int mode)
        {
            S.LogoMode = mode;
            words.IsVisible = mode == 2; image.IsVisible = mode == 3;
            ApplyTitleLogo(mode,S.LogoText,S.LogoImage);
        }
        Select(S.LogoMode);
        var choices = Choices("LogoType",S.LogoMode,[(T("无","None","無"),0),(T("默认","Default","預設"),1),
            (T("文本","Text","文字"),2),(T("图片","Image","圖片"),3)],Select);
        return SetupCard(T("标题栏","Title bar","標題列"),Column(choices,words,image));
    }


    string HideAddCardLabel => T("隐藏主页上的「添加卡片」","Hide “Add cards” on the home page","隱藏首頁上的「新增卡片」");

    void SetHomeAddHidden(bool hidden)
    {
        if (hidden) S.HiddenPages.Add("home-add");
        else S.HiddenPages.Remove("home-add");
        ctx.Save();
    }

    Control HomeSettings()
    {
        var hide = Check(HideAddCardLabel,S.HiddenPages.Contains("home-add"));
        hide.Name = "Hide-home-add";
        hide.MinHeight = 0;
        hide.Height = 22;
        hide.Click += (_,_) => SetHomeAddHidden(hide.IsChecked == true);
        return SetupCard(T("主页","Home","首頁"),hide);
    }

    Control FeatureHidingCard()
    {
        S.HiddenPages ??= [];
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(Text(T("你可以隐藏不需要的页面或功能。在任意界面按 F12 可以暂时显示被隐藏的功能。",
            "Hide pages or features you do not need. Press F12 to temporarily show hidden features.",
            "你可以隱藏不需要的頁面或功能。在任意介面按 F12 可以暫時顯示被隱藏的功能。")));
        void Add(string title, params (string Id,string Text)[] fields)
        {
            var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 5 };
            var label = SetupLabel(title);
            label.Width = ctx.Language == "en-US" ? 100 : 78;
            label.Margin = default;
            row.Children.Add(label);
            foreach (var (id,text) in fields)
            {
                var box = Check(text,ConfiguredHidden(id));
                box.Name = "Hide-" + id;
                box.Height = 22; box.MinHeight = 0; box.MinWidth = 76;
                box.Click += (_,_) =>
                {
                    bool hide = box.IsChecked == true;
                    if (id == "rooms") S.HideRooms = hide;
                    else if (id == "servers") S.HideServers = hide;
                    else if (hide) S.HiddenPages.Add(id);
                    else S.HiddenPages.Remove(id);
                    ctx.Save();
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (disposed) return;
                        ApplyPresentation();
                        if (Where(current) < 0) { ShowHome(); return; }
                        SelectTab(Where(current));
                        if (sidebar.IsVisible) BuildSide(groups[Where(current)]);
                        if (id == "hiding") body.IsVisible = !Hidden("hiding");
                    });
                };
                row.Children.Add(box);
            }
            body.Children.Add(row);
        }
        Add(T("主页面","Pages","主頁面"),("top-install",T("下载","Download","下載")),("top-rooms",T("社交","Social","社交")),
            ("top-profile",T("我的","Me","我的")),("top-help",T("更多","More","更多")),("top-settings",T("设置","Settings","設定")));
        Add(T("社交 子页面","Social","社交 子頁面"),("friends",FriendsTitle),("rooms",T("联机","Multiplayer","連線")),
            ("servers",T("服务器","Servers","伺服器")));
        Add(T("我的 子页面","Me","我的 子頁面"),("global-gallery",T("全局图库","Global gallery","全域圖庫")));
        Add(T("更多 子页面","More","更多 子頁面"),("about",T("关于与鸣谢","About","關於與鳴謝")),("help",T("帮助","Help","說明")),("tools",T("百宝箱","Toolbox","百寶箱")));
        Add(T("设置 子页面","Settings","設定 子頁面"),("settings",T("启动","Launch","啟動")),("link-settings",T("联机","Multiplayer","連線")),
            ("appearance",T("个性化","Appearance","個人化")),("system",T("其他","Other","其他")));
        Add(T("特定功能","Features","特定功能"),("mail",T("邮箱隐藏","Hide email","信箱隱藏")),("version",T("版本管理","Versions","版本管理")),
            ("mod-update",T("Mod 更新","Mod updates","Mod 更新")),("hiding",T("功能隐藏","Hide features","功能隱藏")),("modify",T("版本修改","Modify","版本修改")));
        var card = SetupCard(T("功能隐藏","Hide features","功能隱藏"),body);
        card.IsVisible = !Hidden("hiding");
        body.PropertyChanged += (_,e) => { if (e.Property == IsVisibleProperty) card.IsVisible = body.IsVisible; };
        return card;
    }
}
