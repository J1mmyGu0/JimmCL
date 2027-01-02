using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Navigation;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

// Only the choice, order and user-written markup belong in the settings.
// Never serialize feed responses, account information or friend previews.
internal sealed record HomeCardSpec(string Kind, string Title = "", string Markup = "", string Icon = "custom", bool Hidden = false)
{
    public const int MaxCustom = 16, MaxMarkup = 8192;
    public static readonly string[] Kinds = ["news","changes","version","shortcuts","friends","tips","simple-home","custom","playtime","launches"];
}

public sealed partial class DesktopSettings
{
    [JsonInclude] internal List<HomeCardSpec> HomeCards { get; set; } = [];

    void RepairHomeCards()
    {
        var kinds = new HashSet<string>();
        int custom = 0;
        HomeCards = (HomeCards ?? []).Where(s => s != null &&
            (HomeCardSpec.Kinds.Contains(s.Kind) || CommunityCard.Find(s.Kind) != null ||
                s.Kind == "saved-home" && HasSavedHome) &&
            (s.Kind == "custom"
                ? s.Title is { Length: > 0 and <= 40 } && s.Markup is { Length: <= HomeCardSpec.MaxMarkup } && ++custom <= HomeCardSpec.MaxCustom
                : kinds.Add(s.Kind))).ToList();

        // A selected preset was visible below the user’s cards. Keep that
        // position unless this card already has a saved slot.
        if (HomeMode == 3 && CommunityCard.FormerKind(HomePreset) is { } kind)
        {
            int slot = HomeCards.FindIndex(c => c.Kind == kind);
            if (slot < 0) HomeCards.Add(new(kind));
            else if (HomeCards[slot].Hidden) HomeCards[slot] = HomeCards[slot] with { Hidden = false };
        }
        if (HomeMode is < 0 or > 2) HomeMode = 0;
        HomePreset = 0;
        IncludeSavedHome();
    }

    // Existing profiles keep their own page as one ordinary, hideable card.
    // Never add a source picker, copy a URL into card data or reload a hidden page.
    internal bool HasSavedHome => HomeMode == 1 || HomeMode == 2 && MainWindow.IsHomeUrl(HomeUrl);

    internal void IncludeSavedHome()
    {
        if (HasSavedHome && !HomeCards.Any(c => c.Kind == "saved-home"))
            HomeCards.Add(new("saved-home"));
    }
}

public sealed partial class MainWindow
{
    Control HomeDashboard() => new HomeBoard(this).Root;

    string CardName(string kind) => kind switch
    {
        "news" => T("Minecraft 新闻","Minecraft news","Minecraft 新聞"),
        "changes" => T("更新日志","Changelog","更新日誌"),
        "version" => T("当前版本","Current version","目前版本"),
        "shortcuts" => T("快捷入口","Shortcuts","快速入口"),
        "friends" => T("在线好友","Online friends","線上好友"),
        "tips" => T("你知道吗？","Did you know?","你知道嗎？"),
        "simple-home" => T("简单主页","Simple home","簡單首頁"),
        "playtime" => T("本周游玩时长","Playtime this week","本週遊玩時長"),
        "launches" => T("启动次数","Launch count","啟動次數"),
        "saved-home" => T("原有主页","Previous home","原有首頁"),
        _ when CommunityCard.Find(kind) is { } card => T(card.Zh,card.En,card.Tw),
        _ => T("自定义卡片","Custom card","自訂卡片")
    };

    Control CardSymbol(string kind, int size)
    {
        if (kind is "playtime" or "launches")
        {
            var statistic = D.Glyph(kind == "playtime"
                ? "M10 1 A9 9 0 1 1 10 19 A9 9 0 1 1 10 1 M10 5 V10 L14 12"
                : "M2 3 L10 9 L2 15 Z M14 4 H19 M14 9 H19 M14 14 H19",size,size);
            statistic.Stroke = Blue;
            return statistic;
        }
        if (kind == "custom")
        {
            var code = D.Glyph("M6 5 L1 10 L6 15 M14 5 L19 10 L14 15 M12 2 L8 18",size,size-2);
            code.Stroke = Blue;
            return code;
        }
        var icon = kind == "friends" ? FriendsGlyph(size) : Glyph(kind switch
        {
            "news" => "ItemLanguage", "changes" => "BtnExtraDownload", "version" => "ItemLaunch",
            "shortcuts" => "BtnTitleSelect4", "simple-home" or "saved-home" => "ItemOverall",
            _ => CommunityCard.Find(kind)?.Icon ?? "ItemHelp"
        },size);
        icon.Foreground = Blue;
        return icon;
    }

    static TextBlock CardHeading(string text,double size = 14)
    {
        var label = D.Caption(text,size);
        label.FontWeight = FontWeight.SemiBold;
        // The bundled Latin face only has a regular cut. Use the same real
        // numeric face as the version list to avoid broken strokes on '2'.
        if (text.Any(char.IsDigit)) label.Classes.Add("versionHeading");
        return label;
    }

    static void HomeTip(Button button,string label)
    {
        AutomationProperties.SetName(button,label);
        ToolTip.SetTip(button,label);
    }

    sealed partial class HomeBoard
    {
        readonly MainWindow owner;
        // A lifted card can extend over the Add cards row.
        readonly HomeCardPanel cards = new() { Name = "HomeCards", ZIndex = 1 };
        readonly ScrollViewer View;
        public Grid Root { get; } = new();
        List<HomeCardSpec> Items => owner.S.HomeCards;
        string T(string zh,string en,string tw) => owner.T(zh,en,tw);

        bool Available(string kind) => kind != "friends" || !owner.Hidden("friends");
        bool Shown(HomeCardSpec item) => !item.Hidden && Available(item.Kind);

        public HomeBoard(MainWindow owner)
        {
            this.owner = owner;
            // The dashboard's own column preference survives material and radius changes.
            cards.Columns = owner.S.TwoColumnHome ? 2 : 1;
            cards.Gap = owner.S.CommunityTheme?.Layout.CardGap ?? 15;
            var body = D.Sheet();
            if (owner.S.CommunityTheme?.Layout.ContentWidth is > 0)
            {
                body.MaxWidth = owner.S.CommunityTheme.Layout.ContentWidth;
                body.HorizontalAlignment = HorizontalAlignment.Center;
            }
            body.Margin = new Thickness(25);
            View = new ScrollViewer { Name = "HomeDashboard", Content = body };
            Root.Children.Add(View);
            View.DetachedFromVisualTree += (_,_) => palette?.Close();
            foreach (var item in Items.Where(Shown)) cards.Children.Add(MakeCard(item));
            body.Children.Add(cards);
            EnablePickerShortcut();
            if (!owner.Hidden("home-add")) AddCardButton(body);
            UpdateControls();
        }

        // Let Avalonia route ContextRequested from the innermost control.
        // A child with its own menu keeps it, and left-button drags are untouched.
        void CloseMenu(MyCard card,Action close)
        {
            var command = new MenuItem { Name = "CloseHomeCard", Header = T("关闭卡片","Close card","關閉卡片") };
            command.Click += async (_,_) =>
            {
                if (!card.IsAttachedToVisualTree() || !card.IsHitTestVisible) return;
                if (owner.S.Animations)
                {
                    card.IsHitTestVisible = false;
                    PageMotion.Exit(card,false);
                    await Task.Delay(90);
                    card.IsHitTestVisible = true;
                    if (!card.IsAttachedToVisualTree()) return;
                }
                close();
            };
            card.ContextMenu = new ContextMenu { Items = { command } };
        }

        void EnablePickerShortcut()
        {
            // A transparent hit surface includes the gaps between cards and
            // the empty dashboard. Card and child menus handle their own requests.
            var add = new MenuItem { Name = "OpenHomeCardPicker", Header = AddTitle };
            add.Click += (_,_) => ShowPalette();
            View.Background = Brushes.Transparent;
            View.ContextMenu = new ContextMenu { Items = { add } };
        }

        void CloseCard(HomeCardSpec item)
        {
            if (Index(item) < 0) return;
            var hidden = item with { Hidden = true };
            if (ReferenceEquals(editedItem,item)) editedItem = hidden;
            Put(hidden,item);
            if (!editing) ShowList();
            if (owner.Hidden("home-add"))
                owner.EnqueueHint(T("右键主页空白处，选择「添加卡片」即可恢复。",
                    "Right-click an empty part of Home and choose Add cards to restore it.",
                    "在首頁空白處按右鍵，選擇「新增卡片」即可恢復。"),HintKind.Blue);
        }

        void AddCardButton(StackPanel body)
        {
            var plus = D.Glyph("M10 1 V19 M1 10 H19",17,17);
            plus.Stroke = owner.Blue;
            plus.StrokeThickness = 1.8;
            var label = D.Caption(AddTitle,14);
            label.Foreground = owner.Blue;
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
                HorizontalAlignment = HorizontalAlignment.Center, Children = { plus,label } };
            var add = D.Surface(line,() => ShowPalette());
            add.Name = "BtnAddHomeCard";
            add.Height = 62;
            add.CornerRadius = new(HomeCornerRadius);
            RoundHomeSurface(add,HomeCornerRadius);
            // The parent card is the surface. Opaque button hover/pressed
            // fills must not replace its glass with a square white slab.
            add.Background = Brushes.Transparent;
            AutomationProperties.SetName(add,AddTitle);

            // Sibling hit targets keep the label centered and the close action out of the picker.
            var row = new Grid { Children = { add } };
            var card = D.Card(row,new Thickness(0));
            card.Name = "HomeAddCard";
            ApplyHomeCardAppearance(card);
            void Hide()
            {
                owner.SetHomeAddHidden(true);
                body.Children.Remove(card);
                bool reveal = owner.Hidden("top-settings") || owner.Hidden("appearance");
                string first = reveal ? T("先按 F12，再","Press F12. ","先按 F12，再") : "";
                owner.EnqueueHint(T($"已隐藏「添加卡片」，{first}到「设置 → 个性化 → 主页」取消勾选即可恢复喵",
                    $"{first}Restore “Add cards” in Settings → Personalization → Home.",
                    $"已隱藏「新增卡片」，{first}到「設定 → 個人化 → 首頁」取消勾選即可恢復喵"),HintKind.Blue);
            }
            CloseMenu(card,Hide);
            var hide = D.Surface(D.Glyph("M1 1 L9 9 M9 1 L1 9",10,10),Hide);
            hide.Name = "BtnHideAddHomeCard";
            hide.Width = hide.Height = 24;
            hide.HorizontalAlignment = HorizontalAlignment.Right;
            hide.VerticalAlignment = VerticalAlignment.Top;
            hide.Margin = new Thickness(0,3,3,0);
            hide.CornerRadius = new(4);
            RoundHomeIcon(hide,24);
            if (owner.RoundedLayout)
            {
                double inset = Math.Max(3,Math.Ceiling((HomeCornerRadius-12) * (1-1/Math.Sqrt(2))));
                hide.Margin = new Thickness(0,inset,inset,0);
            }
            HomeTip(hide,owner.HideAddCardLabel);
            row.Children.Add(hide);
            body.Children.Add(card);
        }

        void UpdateControls()
        {
            cards.IsVisible = cards.Children.Count > 0;
        }

        MyCard MakeCard(HomeCardSpec item)
        {
            var title = item.Kind == "custom" ? item.Title : owner.CardName(item.Kind);
            var label = CardHeading(title);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            var head = D.Line("18,9,*,Auto",owner.CardSymbol(item.Kind=="custom" ? item.Icon : item.Kind,16),new Border(),label,actions);
            // The original recommendation pages use one full-width gradient banner.
            // Keep the existing title and drag controls in it instead of repeating the heading.
            Control heading = head;
            if (item.Kind is "daily-pack" or "skin-picks")
                heading = new Border
                {
                    CornerRadius = new(owner.RoundedLayout ? HomeCornerRadius : 5,owner.RoundedLayout ? HomeCornerRadius : 5,0,0),
                    Margin = new(-15,-9,-15,2), Padding = new(15,11),
                    Background = item.Kind == "daily-pack" ? GalleryGradient("#B4E2FF","#B8F4CE")
                        : GalleryGradient("#DBC9FF","#AAF1FF"),
                    Child = head
                };
            var content = new StackPanel { Spacing = 6, Children = { heading } };
            var card = D.Card(content,new Thickness(15,9,15,14));
            ApplyHomeCardAppearance(card);
            card.Tag = item;
            card.Name = "HomeCard_" + item.Kind;
            CloseMenu(card,() => CloseCard(item));
            Button Tool(string name, string path, string text, Action click)
            {
                var b = D.Surface(D.Glyph(path,13,name == "MoveHomeCard" ? 9 : 13),click);
                b.Height = b.Width = 26;
                b.Name = name;
                RoundHomeIcon(b,26);
                HomeTip(b,text);
                actions.Children.Add(b);
                return b;
            }
            if (item.Kind == "custom")
                Tool("EditHomeCard","M2 13 L3 9 L12 0 L15 3 L6 12 Z M10 2 L13 5",T("编辑","Edit","編輯"),
                    () => ShowPalette(item));
            if (item.Kind == "tips")
            {
                var hint = Text(owner.RandomLaunchHint(),13.5);
                hint.Margin = new Thickness(1,0,5,1);
                content.Children.Add(hint);
                Tool("NextHomeTip","M14 7 A6 6 0 1 0 14 11 M14 2 V7 H9",T("换一条","Next tip","換一則"),
                    () => hint.Text = owner.RandomLaunchHint());
            }
            else
            {
                var body = owner.HomeBody(item);
                content.Children.Add(body);
                if (body is CommunityPageView page)
                    Tool("RefreshCommunityCard","M14 7 A6 6 0 1 0 14 11 M14 2 V7 H9",T("刷新","Refresh","重新整理"),
                        page.Refresh);
            }
            var grip = Tool("MoveHomeCard","M1 2 H15 M1 8 H15 M1 14 H15",
                T("拖动排序，或点击调整位置","Drag to reorder or click to move","拖曳排序，或點擊調整位置"),() => {});
            grip.Cursor = new Cursor(StandardCursorType.SizeAll);
            grip.Click += (_,_) =>
            {
                var index = cards.Children.IndexOf(card);
                if (index < 0 || cards.Children.Count < 2) return;
                var menu = new MenuFlyout();
                void Option(string text, int to)
                {
                    var move = new MenuItem { Header = text };
                    move.Click += (_,_) => Move(card,to);
                    menu.Items.Add(move);
                }
                if (index > 0) Option(T("上移","Move up","上移"),index-1);
                if (index < cards.Children.Count-1) Option(T("下移","Move down","下移"),index+1);
                menu.ShowAt(grip);
            };
            grip.KeyDown += (_,e) =>
            {
                if (e.Key is not (Key.Up or Key.Down)) return;
                Move(card,cards.Children.IndexOf(card) + (e.Key == Key.Up ? -1 : 1));
                grip.Focus();
                e.Handled = true;
            };
            WireDrag(grip,item,card);
            return card;
        }

        void Commit(Control? focus)
        {
            UpdateControls();
            owner.ctx.Save();
            if (focus == null) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (!focus.IsAttachedToVisualTree()) return;
                focus.BringIntoView();
                PageMotion.Enter(focus,false);
            },DispatcherPriority.Loaded);
        }

        // Hidden entries stay in the saved order. Equal custom cards are
        // independent, so locate the exact instance rather than comparing text.
        int Index(HomeCardSpec item) => Items.FindIndex(x => ReferenceEquals(x,item));
        int Slot(int visible) => visible < cards.Children.Count
            ? Index((HomeCardSpec)cards.Children[visible].Tag!) : Items.Count;

        void Put(HomeCardSpec item,HomeCardSpec? previous = null,int? drop = null)
        {
            if (!View.IsAttachedToVisualTree()) return;
            int pos = previous == null ? Items.Count : Index(previous);
            if (pos < 0) return;
            if (previous != null)
            {
                var existing = cards.Children.FirstOrDefault(c => ReferenceEquals(c.Tag,previous));
                if (existing != null)
                {
                    if (drop != null && cards.Children.IndexOf(existing) < drop.Value) drop--;
                    cards.Children.Remove(existing);
                }
                Items.RemoveAt(pos);
            }
            if (drop.HasValue) pos = Slot(Math.Clamp(drop.Value,0,cards.Children.Count));
            Items.Insert(pos,item);
            MyCard? card = null;
            if (Shown(item))
            {
                card = MakeCard(item);
                cards.Children.Insert(Items.Take(pos).Count(Shown),card);
            }
            Commit(card);
        }

        void Move(MyCard card,int to,bool dragged = false)
        {
            int index = cards.Children.IndexOf(card);
            if (index < 0 || to < 0 || to >= cards.Children.Count || index == to) return;
            var item = (HomeCardSpec)card.Tag!;
            int saved = Slot(to);
            Items.RemoveAt(Index(item));
            Items.Insert(saved,item);
            cards.Children.Move(index,to);
            Commit(dragged ? null : card);
        }
    }
}
