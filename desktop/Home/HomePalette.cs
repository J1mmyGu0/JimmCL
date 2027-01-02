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

public sealed partial class MainWindow
{
    sealed partial class HomeBoard
    {
        Window? palette;
        TextBlock? heading;
        Border? pageHost;
        bool editing;
        HomeCardSpec? editedItem;
        string AddTitle => T("添加卡片","Add cards","新增卡片");
        double HomeCornerRadius => owner.RoundedLayout ? owner.LayoutRadius : owner.S.CommunityTheme?.Material.CornerRadius ?? 5;

        void RoundHomeSurface(Button button,double radius)
        {
            if (!owner.RoundedLayout) return;
            button.CornerRadius = new CornerRadius(radius);
            void Clip()
            {
                if (button.Bounds.Width <= 0 || button.Bounds.Height <= 0) return;
                button.Clip = new RectangleGeometry { Rect = new Rect(button.Bounds.Size), RadiusX = radius, RadiusY = radius };
            }
            button.SizeChanged += (_,_) => Clip();
            Clip();
        }

        void RoundHomeIcon(Button button,double size)
        {
            if (!owner.RoundedLayout) return;
            button.Width = button.Height = size;
            RoundHomeSurface(button,Math.Min(1,owner.LayoutRadius / 18) * size / 2);
        }

        void ApplyHomeCardAppearance(MyCard card)
        {
            if (owner.S.CommunityTheme?.Material is { } material)
                card.ApplyMaterial(material with { CornerRadius = HomeCornerRadius });
            else if (owner.RoundedLayout)
                card.ApplyMaterial(new Themes.MaterialOptions { Opacity = 245d / 255, CornerRadius = HomeCornerRadius, Shadow = 3 });
        }

        void ShowPalette(HomeCardSpec? edit = null)
        {
            if (palette == null)
            {
                var win = palette = new Window
                {
                    Name = "HomeCardWindow", Title = AddTitle, Icon = owner.Icon, FontFamily = owner.FontFamily,
                    Width = 360, Height = 625, MinWidth = 344, MinHeight = 380,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner
                };
                // Prefer the free space alongside the launcher, including on a
                // secondary display whose origin or scale differs from the primary.
                if (owner.Screens.ScreenFromWindow(owner) is { } screen)
                {
                    var area = screen.WorkingArea;
                    double scale = screen.Scaling;
                    win.Height = Math.Max(win.MinHeight,Math.Min(win.Height,area.Height / scale));
                    int wide = (int)Math.Ceiling(win.Width * scale), tall = (int)Math.Ceiling(win.Height * scale);
                    if (area.Width >= wide && area.Height >= tall)
                    {
                        var at = owner.Position;
                        int right = at.X + (int)Math.Round(owner.Width*owner.RenderScaling);
                        int x = right + wide <= area.Right ? right : at.X-wide >= area.X ? at.X-wide : area.Right-wide;
                        win.Position = new(Math.Clamp(x,area.X,area.Right-wide),Math.Clamp(at.Y,area.Y,area.Bottom-tall));
                        win.WindowStartupLocation = WindowStartupLocation.Manual;
                    }
                }
                win.Classes.Set("motion",owner.S.Animations);
                var bar = new Grid { Background = owner.header.Background };
                if (owner.S.Theme == 42) bar.Children.Add(new TitleSnow());
                var icon = Glyph("BtnTitleSelect4",16);
                icon.Foreground = Brushes.White;
                heading = CardHeading(AddTitle,15);
                heading.Foreground = Brushes.White;
                var minimize = owner.ChromeButton(T("最小化","Minimize","最小化"),"BtnTitleMin",() => win.WindowState = WindowState.Minimized);
                var close = owner.ChromeButton(T("关闭","Close","關閉"),"BtnTitleClose",win.Close);
                minimize.Name = "HomePaletteMinimize";
                close.Name = "HomePaletteClose";
                RoundHomeIcon(minimize,28); RoundHomeIcon(close,28);
                var controls = Line(4,minimize,close);
                var title = D.Line("Auto,*,Auto",Line(10,icon,heading),new Border(),controls);
                title.Margin = new Thickness(18,0,12,0);
                bar.Children.Add(title);
                LauncherChrome.AttachTitleBar(win,bar);
                var wrap = new Grid { Name = "HomePaletteContent", RowDefinitions = new("48,*"), Background = Brushes.Transparent };
                Cell(wrap,bar,0);
                pageHost = new Border();
                Cell(wrap,pageHost,1);
                var border = new Border { Name = "HomePaletteFrame", ClipToBounds = true, Child = wrap };
                TextOptions.SetTextRenderingMode(border,TextRenderingMode.Antialias);
                TextOptions.SetTextHintingMode(border,TextHintingMode.Light);
                var root = LauncherChrome.Create(win,border);
                owner.ApplyCompanionAppearance(win,border);
                win.Content = root;
                owner.PrepareAuxiliaryWindowMotion(win,root,() => palette == win);
                win.KeyDown += (_,e) =>
                {
                    if (e.Handled || e.Key != Key.Escape) return;
                    if (editing) ShowList(); else win.Close();
                    e.Handled = true;
                };
                win.Closed += (_,_) => { palette = null; heading = null; pageHost = null; editing = false; editedItem = null; };
                if (edit == null) ShowList(); else Editor(edit);
                win.Show(owner);
                return;
            }
            if (palette.WindowState == WindowState.Minimized) palette.WindowState = WindowState.Normal;
            if (!editing && edit != null) Editor(edit);
            palette.Activate();
        }

        string CardDescription(string kind) => kind switch
        {
            "news" => T("浏览 Minecraft 新鲜事","News from Minecraft","瀏覽 Minecraft 新鮮事"),
            "changes" => T("查看启动器更新内容","What's new in JimmCL","檢視啟動器更新內容"),
            "version" => T("查看和切换游戏版本","See or switch versions","檢視和切換遊戲版本"),
            "shortcuts" => T("一键前往常用下载页面","Jump to downloads","一鍵前往常用下載頁面"),
            "friends" => T("看看谁在玩游戏","See who's playing","看看誰在玩遊戲"),
            "tips" => T("换一条游戏小知识","Discover game tips","換一則遊戲小知識"),
            "simple-home" => T("月历、游戏版本与快捷入口","Calendar, versions and shortcuts","月曆、遊戲版本與快速入口"),
            "playtime" => T("查看本周每天的游玩时长","See daily playtime for this week","檢視本週每天的遊玩時長"),
            "launches" => T("统计启动器和游戏的启动次数","Launcher and game starts","統計啟動器和遊戲的啟動次數"),
            "saved-home" => T("从旧版保留的主页内容","Content from your previous setup","從舊版保留的首頁內容"),
            _ when CommunityCard.Find(kind) is { } source => new Uri(source.Url).Host,
            _ => T("用 XAML 编写自己的卡片","Write a card in XAML","用 XAML 撰寫自己的卡片")
        };

        void ShowList()
        {
            if (pageHost == null) return;
            var offset = (pageHost.Child as ScrollViewer)?.Offset ?? default;
            editing = false;
            editedItem = null;
            heading!.Text = AddTitle;
            var description = Text(T("用开关显示或隐藏卡片，也可拖到主页添加。",
                "Show or hide cards with the switches, or drag a card onto the home page.",
                "用開關顯示或隱藏卡片，也可拖到首頁新增。"));
            description.Foreground = D.Grey;
            description.Margin = new Thickness(1,0,0,14);
            HomeCardSpec Option(string kind) =>
                Items.FirstOrDefault(x => x.Kind == kind) ?? new HomeCardSpec(kind,Hidden:true);
            var options = HomeCardSpec.Kinds.Where(k => k != "custom" && Available(k)).Select(Option)
                .Concat(Items.Where(x => x.Kind is "custom" or "saved-home")).ToArray();
            var community = CardHeading(T("社区卡片","Community cards","社群卡片"));
            community.Margin = new Thickness(1,20,0,4);
            var note = Text(T("启用后从下方网站获取内容。推荐图片在滚动到时加载。",
                "Enabled cards use the sites below. Previews load when in view.",
                "啟用後從下方網站取得內容。推薦圖片在捲動到時載入。"),12);
            note.Foreground = D.Grey;
            note.Margin = new Thickness(1,0,0,12);
            var list = new StackPanel
            {
                Margin = new Thickness(18,15,18,18),
                Children = { description,ChoiceGrid(options,true),community,note,
                    ChoiceGrid(CommunityCard.All.Select(c => Option(c.Kind)).ToArray(),false) }
            };
            var scroll = new ScrollViewer { Content = list, Name = "HomeCardChoices" };
            pageHost.Child = scroll;
            if (offset != default) Dispatcher.UIThread.Post(() => scroll.Offset = offset,DispatcherPriority.Loaded);
        }

        Grid ChoiceGrid(HomeCardSpec[] options,bool includeEditor)
        {
            var grid = new Grid();
            foreach (var item in options) grid.Children.Add(Choice(item));
            if (includeEditor) grid.Children.Add(Choice(null));
            bool? wide = null;
            void Layout(double width)
            {
                bool two = width >= 510;
                if (two == wide) return;
                wide = two;
                int cols = two ? 2 : 1;
                int rows = (options.Length + cols - 1) / cols + (includeEditor ? 1 : 0);
                grid.ColumnDefinitions = new(two ? "*,12,*" : "*");
                grid.RowDefinitions = new(string.Join(",10,",Enumerable.Repeat("62",rows)));
                for (int i = 0; i < grid.Children.Count; i++)
                {
                    var c = grid.Children[i];
                    bool editor = i == options.Length;
                    Grid.SetColumn(c,editor ? 0 : i % cols * 2);
                    Grid.SetColumnSpan(c,editor && two ? 3 : 1);
                    Grid.SetRow(c,editor ? (rows-1)*2 : i/cols*2);
                }
            }
            Layout(palette!.Width-56);
            grid.SizeChanged += (_,e) => Layout(e.NewSize.Width);
            return grid;
        }

        MyCard Choice(HomeCardSpec? item)
        {
            var kind = item?.Kind ?? "custom";
            bool custom = item?.Kind == "custom";
            var name = custom ? item!.Title : owner.CardName(kind);
            var label = CardHeading(name);
            var text = Words(label,D.Caption(custom ? owner.CardName("custom") : CardDescription(kind),12,true));
            text.Spacing = 3;
            var symbol = new Border { Width = 36, Height = 36,
                CornerRadius = new(owner.RoundedLayout ? Math.Min(18,HomeCornerRadius) : 6),
                Background = (IBrush)Application.Current!.Resources["ColorBrush8"]!,
                Child = owner.CardSymbol(custom ? item!.Icon : kind,19) };
            void Toggle()
            {
                if (item == null) { Editor(null); return; }
                Put(item with { Hidden = !item.Hidden }, Index(item) < 0 ? null : item);
                ShowList();
                pageHost?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Tag is HomeCardSpec x &&
                    x.Kind == kind && (!custom || x.Title == name))?.Focus();
            }
            var row = D.Surface(D.Line("38,10,*",symbol,new Border(),text),Toggle);
            row.Name = "CardChoice_" + kind;
            if (owner.GlassFinish) row.Background = Brushes.Transparent;
            row.Tag = item;
            row.Height = 56;
            RoundHomeSurface(row,Math.Min(28,HomeCornerRadius));
            HomeTip(row,name);
            if (kind is "daily-pack" or "mod-picks")
                ToolTip.SetTip(row,name + " · " + (kind == "daily-pack" ? "media.forgecdn.net" : "g-fish.dpdns.org"));
            Control mark;
            if (item == null)
            {
                var plus = D.Glyph("M7 2 V12 M2 7 H12",13,13);
                plus.Stroke = owner.Blue;
                mark = plus;
                row.IsEnabled = Items.Count(c => c.Kind == "custom") < HomeCardSpec.MaxCustom;
            }
            else
            {
                mark = new Border { Width = 32, Height = 18, CornerRadius = new(9), Padding = new Thickness(3),
                    Background = item.Hidden ? Ink("#D5DBE5") : owner.Blue, VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new Border { Width = 12,Height = 12,CornerRadius = new(6),Background = Brushes.White,
                        HorizontalAlignment = item.Hidden ? HorizontalAlignment.Left : HorizontalAlignment.Right } };
                WireDrag(row,item,null);
            }
            var toggle = D.Surface(mark,Toggle);
            toggle.Name = "ToggleCard_" + kind;
            if (owner.GlassFinish) toggle.Background = Brushes.Transparent;
            toggle.IsEnabled = row.IsEnabled;
            toggle.Height = 36;
            RoundHomeSurface(toggle,Math.Min(18,HomeCornerRadius));
            HomeTip(toggle,item is { Hidden:false } ? T("隐藏 ","Hide ","隱藏 ")+name : T("添加 ","Add ","新增 ")+name);
            Grid body;
            if (custom)
            {
                var edit = D.Surface(Glyph("BtnEdit",14),() => Editor(item));
                edit.Name = "EditSavedCard";
                if (owner.GlassFinish) edit.Background = Brushes.Transparent;
                edit.Height = 32;
                RoundHomeSurface(edit,Math.Min(16,HomeCornerRadius));
                HomeTip(edit,T("编辑","Edit","編輯"));
                body = D.Line("*,30,38",row,edit,toggle);
            }
            else body = D.Line("*,38",row,toggle);
            var card = D.Card(body,new Thickness(12,0,11,0));
            ApplyHomeCardAppearance(card);
            return card;
        }
    }
}
