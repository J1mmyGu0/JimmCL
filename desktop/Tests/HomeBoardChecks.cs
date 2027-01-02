using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class HomeBoardChecks
{
    public static void Run(MainWindow w,double scale,bool motion,Action<string> capture,Action<int> pump,
        Action<Button> click,Action<bool,string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w)!;
        static IEnumerable<T> Visible<T>(Control root) where T : Control =>
            root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        static T Named<T>(Control root,string name) where T : Control => Visible<T>(root).Single(c => c.Name == name);
        static bool Has(Control root,string text) => Visible<TextBlock>(root).Any(t => t.Text == text);
        Window? Palette() => w.OwnedWindows.SingleOrDefault(child => child.Name == "HomeCardWindow");
        void Wait(Func<bool> ready,string step)
        {
            var timer = Stopwatch.StartNew();
            do { pump(10); } while (!ready() && timer.ElapsedMilliseconds < 3500);
            require(ready(),$"Home cards at {scale}x: {step}");
        }
        void Settle() => pump(motion ? 680 : 35);
        Button Add() => Named<Button>(w,"BtnAddHomeCard");
        Panel Board() => w.GetVisualDescendants().OfType<Panel>().Single(c => c.Name == "HomeCards");
        HomeCardSpec[] Saved() => LocalState.Load(ctx.Data).HomeCards.ToArray();
        void CheckOrder(params string[] kinds)
        {
            var shown = Board().Children.Select(c => (HomeCardSpec)c.Tag!).ToArray();
            require(shown.Select(c => c.Kind).SequenceEqual(kinds) &&
                shown.SequenceEqual(Saved().Where(x => !x.Hidden)),"visible card order matches saved settings");
        }
        void MenuKey(PhysicalKey key)
        {
            w.KeyPressQwerty(key,RawInputModifiers.None);
            w.KeyReleaseQwerty(key,RawInputModifiers.None);
            pump(20);
        }
        ContextMenu RightClick(Control host,Control? target = null,Point? position = null)
        {
            target ??= host;
            if (position == null) { target.BringIntoView(); pump(55); }
            var point = position ?? target.TranslatePoint(new Point(target.Bounds.Width/2,target.Bounds.Height/2),w)!.Value;
            w.MouseMove(point);
            w.MouseDown(point,MouseButton.Right);
            w.MouseUp(point,MouseButton.Right);
            Wait(() => host.ContextMenu?.IsOpen == true,"right-click " + host.Name);
            pump(motion ? 210 : 25);
            return host.ContextMenu!;
        }
        void Choose(ContextMenu menu,string label,bool mouse = false)
        {
            require(menu.Items.Count == 1,"single home menu command: " + label);
            var command = menu.Items.OfType<MenuItem>().Single();
            require(command.Header as string == label,"home menu command: " + label);
            if (motion || mouse)
            {
                var at = command.TranslatePoint(new Point(command.Bounds.Width/2,command.Bounds.Height/2),w)!.Value;
                w.MouseMove(at);
                w.MouseDown(at,MouseButton.Left);
                w.MouseUp(at,MouseButton.Left);
            }
            else
            {
                MenuKey(PhysicalKey.ArrowDown);
                MenuKey(PhysicalKey.Enter);
            }
            Wait(() => !menu.IsOpen,"menu closes after " + label);
        }
        void CloseCard(MyCard card,Control? target = null)
        {
            Choose(RightClick(card,target),"关闭卡片");
            Wait(() => !card.IsAttachedToVisualTree(),"card disappears without a confirmation");
        }
        require(ctx.Settings.HomeCards.Count == 0 && !Board().IsVisible && Add().IsEffectivelyEnabled,
            "fresh home offers the add action without preset cards");
        try
        {
            var dashboard = Named<ScrollViewer>(w,"HomeDashboard");
            ContextMenu BackgroundMenu(Point? position = null)
            {
                var menu = RightClick(dashboard,position:position);
                require(Palette() == null && menu.Items.Count == 1 && menu.Items[0] is MenuItem { Header: "添加卡片" },
                    "right-click on the home background opens only the Add cards menu, not the picker");
                return menu;
            }
            var blank = BackgroundMenu();
            MenuKey(PhysicalKey.Escape);
            Wait(() => !blank.IsOpen && Palette() == null,"dismiss the background menu without opening the picker");
            click(Add());
            w.MouseMove(new Point(145,151));
            Wait(() => Palette() is { IsVisible:true },"open card picker");
            var picker = Palette()!;
            picker.SetRenderScaling(scale);
            Settle();
            void Shot(string name)
            {
                if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } folder) return;
                Directory.CreateDirectory(folder);
                using var frame = picker.CaptureRenderedFrame();
                using var file = File.Create(Path.Combine(folder,$"{scale*100:0}-{name}.png"));
                frame!.Save(file,new PngBitmapEncoderOptions());
            }
            Button Button(string name) => Named<Button>(picker,name);
            TextBox Title() => Named<TextBox>(picker,"HomeCardTitle");
            TextBox Code() => Named<TextBox>(picker,"HomeCardCode");
            Border Preview() => Named<Border>(picker,"HomeCardPreview");
            Button Save() => Button("SaveHomeCard");
            void PreviewChange(Func<bool> ready,string step)
            {
                // RunJobs alone does not deliver DispatcherTimer ticks in the headless host.
                var timer = Stopwatch.StartNew();
                do
                {
                    using var stop = new CancellationTokenSource(210);
                    Dispatcher.UIThread.MainLoop(stop.Token);
                    pump(12);
                } while (!ready() && timer.ElapsedMilliseconds < 3500);
                require(ready(),step);
            }
            void Press(Button button)
            {
                button.BringIntoView();
                pump(25);
                var point = button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),picker)!.Value;
                require(button.IsEffectivelyEnabled && new Rect(picker.Bounds.Size).Contains(point),
                    $"card action is reachable: {button.Name}");
                picker.MouseMove(point);
                picker.MouseDown(point,MouseButton.Left);
                picker.MouseUp(point,MouseButton.Left);
                picker.MouseMove(new Point(20,30));
                pump(25);
            }
            void Toggle(string kind) => Press(Button("ToggleCard_" + kind));
            Button SavedToggle() => Named<Button>((Grid)Visible<Button>(picker)
                .Single(b => b.Tag is HomeCardSpec { Kind:"custom" }).Parent!,"ToggleCard_custom");
            WindowChromeChecks.CheckWindow(picker,require,"card picker");
            require(HomeCardSpec.Kinds.All(k => Button("ToggleCard_" + k).IsEffectivelyEnabled),
                "all card choices in the owned picker");
            require(Button("CardChoice_playtime").Tag is HomeCardSpec { Hidden:true } &&
                Button("CardChoice_launches").Tag is HomeCardSpec { Hidden:true } && Saved().Length == 0,
                "statistics cards are available but remain off until explicitly added");
            Shot("card-picker");
            var width = picker.Width;
            bool TwoColumns() => Math.Abs(Button("CardChoice_news").TranslatePoint(default,picker)!.Value.Y -
                Button("CardChoice_changes").TranslatePoint(default,picker)!.Value.Y) < 1;
            picker.Width = 620;
            Wait(TwoColumns,"wide picker arranges the built-in cards in two columns");
            picker.Width = width;
            Wait(() => !TwoColumns(),"narrow picker returns to one column");
            Toggle("shortcuts");
            Press(Button("CardChoice_news"));
            Toggle("tips");
            CheckOrder("shortcuts","news","tips");
            Toggle("news");
            CheckOrder("shortcuts","tips");
            require(Saved()[1] is { Kind:"news",Hidden:true },"hidden card keeps its slot");
            Toggle("news");
            CheckOrder("shortcuts","news","tips");
            Settle();
            dashboard.Offset = default;
            pump(40);
            capture("home-cards");
            picker.Close();
            Wait(() => Palette() == null,"close picker before testing the gap between two cards");
            Settle();
            var first = Named<MyCard>(w,"HomeCard_shortcuts");
            var second = Named<MyCard>(w,"HomeCard_news");
            var bottom = first.TranslatePoint(new Point(first.Bounds.Width/2,first.Bounds.Height),w)!.Value;
            var top = second.TranslatePoint(default,w)!.Value;
            require(top.Y > bottom.Y && Add().IsEffectivelyEnabled,"the gap and Add cards row are both available");
            var gap = BackgroundMenu(new Point(bottom.X,(bottom.Y + top.Y)/2));
            capture("home-background-menu");
            Choose(gap,"添加卡片",mouse:true);
            Wait(() => Palette() is { IsVisible:true },"clicking the single menu item opens the card picker");
            picker = Palette()!;
            picker.SetRenderScaling(scale);
            Settle();
            CheckOrder("shortcuts","news","tips");
            var tips = Named<MyCard>(w,"HomeCard_tips");
            var child = Named<Button>(tips,"NextHomeTip");
            child.ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "子菜单" } } };
            var ownMenu = RightClick(child);
            require(tips.ContextMenu?.IsOpen == false && !gap.IsOpen,"a nested context menu takes precedence over card and background actions");
            MenuKey(PhysicalKey.Escape);
            Wait(() => !ownMenu.IsOpen,"dismiss child menu");
            child.ContextMenu = null;
            var grip = Named<Button>(tips,"MoveHomeCard");
            var cancel = RightClick(tips,grip);
            require(!gap.IsOpen && cancel.Items.Count == 1 && cancel.Items[0] is MenuItem { Header: "关闭卡片" },
                "the card menu never includes background actions");
            capture("home-card-menu");
            MenuKey(PhysicalKey.Escape);
            Wait(() => !cancel.IsOpen,"dismiss card menu without changing order");
            CheckOrder("shortcuts","news","tips");
            CloseCard(tips,grip);
            CheckOrder("shortcuts","news");
            require(Saved()[2].Hidden && Button("CardChoice_tips").Tag is HomeCardSpec { Hidden:true },
                "closing via grip updates the open picker and persists the hidden slot");
            Toggle("tips");
            CheckOrder("shortcuts","news","tips");
            Toggle("changes");
            Toggle("version");
            Toggle("friends");
            CheckOrder("shortcuts","news","tips","changes","version","friends");

            Toggle("playtime");
            Toggle("launches");
            CheckOrder("shortcuts","news","tips","changes","version","friends","playtime","launches");
            var statisticGrip = Named<Button>(Named<MyCard>(w,"HomeCard_launches"),"MoveHomeCard");
            statisticGrip.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up });
            CheckOrder("shortcuts","news","tips","changes","version","friends","launches","playtime");
            statisticGrip.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            CheckOrder("shortcuts","news","tips","changes","version","friends","playtime","launches");
            Toggle("playtime");
            CheckOrder("shortcuts","news","tips","changes","version","friends","launches");
            require(Saved()[^2] is { Kind:"playtime", Hidden:true },"hiding playtime retains its saved position");
            Toggle("playtime");
            CheckOrder("shortcuts","news","tips","changes","version","friends","playtime","launches");
            Toggle("playtime");
            Toggle("launches");
            CheckOrder("shortcuts","news","tips","changes","version","friends");
            require(Saved().TakeLast(2).All(item => item.Hidden),"both statistics choices remember their closed state");
            int savedBeforeCustom = Saved().Length;

            Toggle("custom");
            require(!Save().IsEnabled && Title().MaxLength == 40 && Code().MaxLength == HomeCardSpec.MaxMarkup,
                "custom editor requires a title and bounds both fields");
            Title().Text = "冒险计划";
            foreach (var invalid in new[] { "<TextBlock", "<Image />",
                "<local:MyButton EventType=\"打开网页\" EventData=\"http://example.org/\" />" })
            {
                var previous = Preview().Child;
                Code().Text = invalid;
                PreviewChange(() => Preview().Child != previous && !Save().IsEnabled &&
                    Visible<TextBlock>(Preview()).Any(t => t.Text?.Contains("HTTPS") == true),
                    "reject unsupported markup and insecure links: " + invalid);
                require(Saved().Length == savedBeforeCustom,"invalid preview never adds a card");
            }
            const string note = "出发前，记得带上地图和火把。";
            const string markup = "<TextBlock Text=\"" + note + "\" />";
            Code().Text = markup;
            Press(Button("HomeIcon_playtime"));
            Press(Button("HomeIcon_launches"));
            Press(Button("HomeIcon_version"));
            Wait(() => Save().IsEnabled && Has(Preview(),note) && Has(Preview(),"冒险计划"),"live custom card preview");
            Shot("card-editor");
            Press(Save());
            Settle();
            var expected = new HomeCardSpec("custom","冒险计划",markup,"version");
            require(Saved()[^1] == expected && Has(Board(),note) && Has(Board(),expected.Title),
                "custom title, icon and content rendered and saved");
            var edit = Named<Button>(w,"EditHomeCard");
            edit.BringIntoView();
            pump(40);
            click(edit);
            Wait(() => Visible<TextBox>(picker).Any(b => b.Name == "HomeCardTitle"),"edit from the home card");
            require(Palette() == picker && Title().Text == expected.Title && Code().Text == markup,
                "reuse the picker and load the original fields");
            Title().Text = "远行清单";
            PreviewChange(() => Save().IsEnabled && Has(Preview(),"远行清单"),"preview edits");
            Press(Save());
            Press(SavedToggle());
            Press(Button("EditSavedCard"));
            const string revised = "<TextBlock Text=\"记得带指南针。\" />";
            Code().Text = revised;
            PreviewChange(() => Save().IsEnabled && Has(Preview(),"记得带指南针。"),"edit a hidden card");
            Press(Save());
            expected = expected with { Title = "远行清单",Markup = revised,Hidden = true };
            var saved = Saved();
            require(saved.Length == savedBeforeCustom + 1 && saved[^1] == expected && !Has(Board(),expected.Title),
                "repeat edits preserve hidden status and icon without appending duplicates");
            Press(SavedToggle());
            CheckOrder("shortcuts","news","tips","changes","version","friends","custom");
            require(Has(Board(),"记得带指南针。") && !Has(Board(),note),"restore updated card body");
            Settle();
            var custom = Named<MyCard>(w,"HomeCard_custom");
            click(Named<Button>(custom,"EditHomeCard"));
            Wait(() => Visible<TextBox>(picker).Any(b => b.Name == "HomeCardTitle"),"reopen editor");
            Title().Text = "夜间远行";
            PreviewChange(() => Save().IsEnabled && Has(Preview(),"夜间远行"),"live draft");
            CloseCard(custom,Visible<TextBlock>(custom).Single(t => t.Text == "记得带指南针。"));
            require(Title().Text == "夜间远行" && Saved()[^1] == expected,
                "closing a custom card keeps the saved markup and open editor draft");
            Press(Save());
            expected = expected with { Title = "夜间远行" };
            require(Saved().Length == savedBeforeCustom+1 && Saved()[^1] == expected && !Has(Board(),expected.Title),
                "subsequent edits update the same hidden slot");
            Press(SavedToggle());
            foreach (var kind in new[] { "shortcuts","news","tips","changes","version","friends" }) Toggle(kind);
            CheckOrder("custom");
            picker.Close();
            Wait(() => Palette() == null,"close picker before recovery");
            Settle();
            CloseCard(Named<MyCard>(w,"HomeAddCard"),Add());
            require(LocalState.Load(ctx.Data).HiddenPages.Contains("home-add"),"add card can also be closed by menu");
            CloseCard(Named<MyCard>(w,"HomeCard_custom"));
            CheckOrder();
            require(Saved()[^1] == expected,"closing the last card preserves all custom data");
            var restore = RightClick(Named<ScrollViewer>(w,"HomeDashboard"));
            capture("home-card-restore");
            Choose(restore,"添加卡片");
            Wait(() => Palette() is { IsVisible:true },"recover the picker from an empty home");
            picker = Palette()!;
            picker.SetRenderScaling(scale);
            Settle();
            Press(SavedToggle());
            CheckOrder("custom");
            require(Has(Board(),"记得带指南针。") && !Visible<Button>(w).Any(b => b.Name == "BtnAddHomeCard") &&
                Saved()[^1] == expected with { Hidden = false },"reopening preserves content, order, and the add-button preference");
        }
        finally
        {
            Palette()?.Close();
            Wait(() => Palette() == null,"close the owned window");
            var old = Board();
            ctx.Settings.HomeCards.Clear();
            ctx.Settings.HiddenPages.Remove("home-add");
            ctx.Save();
            w.ShowHome();
            Wait(() => !old.IsAttachedToVisualTree() && Visible<Button>(w).Any(b => b.Name == "BtnAddHomeCard"),
                "return to the original home page");
            Settle();
            require(Saved().Length == 0 && !Board().IsVisible && Has(w,"Demo"),"restore the empty demo dashboard");
        }
    }
}
