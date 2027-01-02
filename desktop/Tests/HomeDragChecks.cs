using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using SkiaSharp;
using Themes = JimmCL.Desktop.Themes;

internal static class HomeDragChecks
{
    internal static void CheckColumns(Action<bool,string> require)
    {
        CheckColumns(false,require);
        CheckColumns(true,require);
    }

    static void CheckColumns(bool motion,Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-column-drag-");
        var settings = new DesktopSettings { Language = "en-US", TwoColumnHome = true, UpdateMode = 2, Animations = false,
            ShowStartupLogo = false, Root = Path.Combine(root.FullName,"game"),
            HomeCards = [new("custom","A","<TextBlock Text=\"First\"/>"),
                new("custom","B","<TextBlock Text=\"Second\"/>"), new("custom","C","<TextBlock Text=\"Third\"/>")] };
        if (motion)
        {
            settings.Language = "zh-CN";
            settings.Theme = 42;
            settings.RoundedLayout = true;
            settings.CommunityTheme = MainWindow.BuiltInAppearance(true,true,18);
            settings.WindowShape = settings.CommunityTheme.WindowShape!;
            settings.HomeCards.Add(new("simple-home"));
        }
        LocalState.Save(root.FullName,settings);
        Directory.CreateDirectory(settings.Root);
        File.WriteAllText(Path.Combine(root.FullName,MainWindow.LauncherConsentFileName),"ok");
        var window = new MainWindow(root.FullName,settings) { Width = 1150, Height = 695 };
        void Pump(int ms = 90)
        {
            var timer = Stopwatch.StartNew();
            do { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(3); }
            while (timer.ElapsedMilliseconds < ms);
        }
        HomeCardPanel Board() => window.GetVisualDescendants().OfType<HomeCardPanel>().Single(c => c.Name == "HomeCards");
        Button Grip(Control card) => card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MoveHomeCard");
        void Capture(string stage)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } dir) return;
            Directory.CreateDirectory(dir);
            using var frame = window.CaptureRenderedFrame()!;
            using var output = File.Create(Path.Combine(dir,$"home-drag-{(motion ? 150 : 100)}-{stage}.png"));
            frame.Save(output,new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        MyCard Card(string title) => Board().Children.OfType<MyCard>().Single(c => c.Tag is HomeCardSpec item && item.Title == title);
        Point At(Control control,double x=.25,double y=.4) => control.TranslatePoint(new Point(control.Bounds.Width*x,control.Bounds.Height*y),window)!.Value;
        void Begin(MyCard card)
        {
            var grip = Grip(card);
            var start = At(grip,.5,.5); window.MouseMove(start); window.MouseDown(start,MouseButton.Left);
        }
        void Move(Point point) { window.MouseMove(point,RawInputModifiers.LeftMouseButton); Pump(); }
        try
        {
            window.SetRenderScaling(motion ? 1.5 : 1);
            window.Show(); Pump(220);
            settings.Animations = motion;
            MainWindow.GlassReducedMotionFixture = () => false;
            var a = Card("A"); var b = Card("B"); var c = Card("C");
            void Order(string names) => require(
                string.Concat(settings.HomeCards.Select(t => t.Title)) == names &&
                settings.HomeCards.SequenceEqual(LocalState.Load(root.FullName).HomeCards),
                "saved order is " + names);
            void Follow(MyCard card,Point cursor)
            {
                var at = At(Grip(card),.5,.5);
                require(Math.Abs(at.X-cursor.X) < 1.5 && Math.Abs(at.Y-cursor.Y) < 1.5 &&
                    card.ZIndex > 0 && Board().Reordering && card.IsAttachedToVisualTree(),
                    $"the original card follows the pointer at {cursor}, grip at {at} Z={card.ZIndex}");
            }
            void Finish(Point point)
            {
                window.MouseUp(point,MouseButton.Left); Pump(motion ? 350 : 75);
                require(!Board().Reordering && Board().Children.All(x => x.ZIndex == 0 &&
                    (x.RenderTransform == null || x.RenderTransform.Value.IsIdentity)),
                    "release clears all drag transforms and elevation");
            }
            require(Board().ColumnCount == 2,"wide home uses two columns for pointer drag verification");
            var first = At(a,.91,.48); var second = At(b,.9,.45);
            Begin(c); Move(first); Follow(c,first);
            require(a.Bounds.X > b.Bounds.X && a.Bounds.Top == c.Bounds.Top && b.Bounds.Top > a.Bounds.Top,
                "neighbours make space in the live two-column layout before release");
            Order("ABC");
            Capture("first");
            Move(second); Follow(c,second);
            require(c.Bounds.X > a.Bounds.X && c.Bounds.Top == a.Bounds.Top,
                "moving again retargets the actual same-row slot");
            Capture("second");
            Finish(second); Order("ACB");
            var end = At(b,1.91,.4);
            Begin(a); Move(end); Follow(a,end);
            Finish(end); Order("CBA");
            var cancel = At(c,.93,.3);
            Begin(a); Move(cancel); Follow(a,cancel);
            window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None); Pump(60);
            require(!Board().Reordering,"Escape cancels a live reorder");
            Finish(cancel); Order("CBA");
            Begin(a); Move(cancel); Move(new Point(70,135)); Finish(new Point(70,135)); Order("CBA");
            if (motion)
            {
                var wide = Board().Children.OfType<MyCard>().Single(HomeCardPanel.FullRow);
                var point = At(b,.94,.4);
                Begin(wide); Move(point); Follow(wide,point);
                require(Math.Abs(wide.Bounds.Width-Board().Bounds.Width) < 1 && wide.Bounds.Top < a.Bounds.Top &&
                    ReferenceEquals(Board().Children[^1],wide),"wide card reflows without committing the order");
                Capture("wide");
                Finish(point);
                require(settings.HomeCards[1].Kind == "simple-home" && b.Bounds.Top > wide.Bounds.Top &&
                    b.Bounds.Top == a.Bounds.Top,"a wide card breaks the row and the next two cards pair again");
                Capture("settled");
            }
            window.Width = 810; window.Height = 555; Pump(240);
            require(Board().ColumnCount == 1,"narrow home returns to one drag column");
            if (motion)
            {
                var view = window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "HomeDashboard");
                view.ScrollToEnd(); Pump(150);
                var bottomOffset = view.Offset.Y;
                var edge = At(view,.92,.02);
                Begin(a); Move(edge);
                using var stop = new CancellationTokenSource(420);
                Dispatcher.UIThread.MainLoop(stop.Token);
                Pump(40);
                require(view.Offset.Y < bottomOffset && Board().Reordering,
                    "holding a card at the upper edge scrolls the dashboard without releasing it");
                view.ScrollToHome(); Pump(80);
            }
            else Begin(a);
            var top = Board().TranslatePoint(new Point(Board().Bounds.Width * .93,24),window)!.Value;
            Move(top); Follow(a,top);
            Capture("single");
            require(Math.Abs(a.Bounds.Width-Board().Bounds.Width) < 1 && a.Bounds.Y < c.Bounds.Y,
                $"one-column live layout: {a.Bounds} vs {c.Bounds}, panel={Board().Bounds}, point={top}");
            Finish(top); Order("ACB");
            var motionSurfaces = window.GetVisualDescendants().OfType<Control>().Where(window.IsThemeMotionSurface).ToArray();
            foreach (var surface in motionSurfaces) surface.Opacity = .2;
            Themes.ThemeStyles.Apply(window,new Themes.CommunityTheme { Styles = [new() { Selector = "Control", Setters = new() { ["Opacity"] = ".8" } }] });
            Pump();
            require(motionSurfaces.Length >= 3 && motionSurfaces.All(c => c.Opacity == .2) && Card("A").Opacity == .8,
                "live root, page and sidebar motion wrappers retain their opacity under a broad theme style");
            Themes.ThemeStyles.Apply(window,null);
        }
        finally { MainWindow.GlassReducedMotionFixture = null; window.Close(); Pump(); root.Delete(true); }
    }

    static void CheckImages(DirectoryInfo root,Action<bool,string> require)
    {
        var file = Path.Combine(root.FullName,"wallpaper.jpg");
        using (var pixels = new SKBitmap(3840,2160))
        {
            pixels.Erase(SKColors.CornflowerBlue);
            using var jpeg = pixels.Encode(SKEncodedImageFormat.Jpeg,90);
            File.WriteAllBytes(file,jpeg.ToArray());
        }
        var original = File.ReadAllBytes(file);
        using (var scaled = MainWindow.LoadDisplayImage(file,1920,1200))
            require(scaled.PixelSize == new PixelSize(1920,1080),"decode 4K JPEG at half size without stretching");
        require(File.ReadAllBytes(file).SequenceEqual(original),"never rewrite original wallpaper");
        using (var icon = new SKBitmap(48,72))
        {
            icon.Erase(SKColors.Transparent);
            using var png = icon.Encode(SKEncodedImageFormat.Png,100);
            File.WriteAllBytes(file,png.ToArray());
        }
        using var small = MainWindow.LoadDisplayImage(file,1920,1200);
        require(small.PixelSize == new PixelSize(48,72),"do not upscale small pictures");
        using var portrait = MainWindow.LoadDisplayImage(file,48,36);
        require(portrait.PixelSize == new PixelSize(24,36),"bound tall background images by height");
    }

    static void CheckPresets(DirectoryInfo root,Action<bool,string> require)
    {
        var fresh = new DesktopSettings();
        fresh.RepairLoadedValues();
        require(fresh.HomeCards.Count == 0,"new statistic card registration does not populate a fresh home");
        var statistics = new DesktopSettings { HomeCards =
            [new("shortcuts"),new("playtime",Hidden:true),new("launches"),new("version"),new("launches")] };
        LocalState.Save(root.FullName,statistics);
        var remembered = LocalState.Load(root.FullName);
        require(remembered.HomeCards is [{ Kind:"shortcuts" },{ Kind:"playtime", Hidden:true },
            { Kind:"launches", Hidden:false },{ Kind:"version" }],
            "statistics cards retain their order and visibility across settings reload and deduplicate normally");
        int[] ids = [0,2,3,4,5,8,9,11,13,14,15,20];
        var kinds = new HashSet<string>();
        foreach (var id in ids)
        {
            string? kind = CommunityCard.FormerKind(id);
            require(kind != null && kinds.Add(kind),"each legacy preset has a distinct card: " + id);
            var old = new DesktopSettings { HomeMode = 3, HomePreset = id, HomeCards = [new("version")] };
            LocalState.Save(root.FullName,old);
            var current = LocalState.Load(root.FullName);
            require(current.HomeMode == 0 && current.HomePreset == 0 &&
                current.HomeCards is [{Kind:"version"}, { Hidden:false } item] && item.Kind == kind,
                "restore the former preset after other cards: " + id);
            current.HomeCards[1] = current.HomeCards[1] with { Hidden = true };
            LocalState.Save(root.FullName,current);
            var next = LocalState.Load(root.FullName);
            require(next.HomeCards.SequenceEqual(current.HomeCards),"a hidden preset stays hidden on relaunch");
        }
        var duplicate = new DesktopSettings { HomeMode = 3, HomePreset = 0,
            HomeCards = [new("tips",Hidden:true),new("custom","标题","<TextBlock/>"),new("tips")] };
        duplicate.RepairLoadedValues();
        require(duplicate.HomeCards is [{Kind:"tips",Hidden:false},{Kind:"custom",Title:"标题"}],
            "restore the original preset slot and retain custom cards");
        var invalid = new DesktopSettings { HomeMode = 3, HomePreset = 999, HomeCards = [new("unknown")] };
        invalid.RepairLoadedValues();
        require(invalid.HomeMode == 0 && invalid.HomeCards.Count == 0,"unknown preset cannot trigger a remote load");
        foreach (int mode in new[] { 1,2 })
        {
            var saved = new DesktopSettings { HomeMode = mode, HomeUrl = "https://example.org/home" };
            saved.RepairLoadedValues();
            require(saved.HomeCards is [{ Kind:"saved-home", Hidden:false, Markup:"" }],"keep a previous page as a manageable card");
            saved.HomeCards[0] = saved.HomeCards[0] with { Hidden = true };
            saved.RepairLoadedValues();
            require(saved.HomeCards is [{ Kind:"saved-home", Hidden:true }],"old page stays hidden across restarts");
        }
    }

    public static void Run(Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-card-drag-");
        var settings = LocalState.Load(root.FullName);
        settings.Language = "zh-CN";
        settings.ShowStartupLogo = settings.Animations = settings.UpdateRelease = settings.UpdateSnapshot = false;
        settings.UpdateMode = 2;
        settings.HomeCards = [new("shortcuts"),new("friends",Hidden:true),new("version")];
        File.WriteAllText(Path.Combine(root.FullName,MainWindow.LauncherConsentFileName),"ok");
        var w = new MainWindow(root.FullName,settings);
        void Pump(int ms = 60)
        {
            var clock = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(4);
            } while (clock.ElapsedMilliseconds < ms);
        }

        static T Named<T>(Window win,string name) where T : Control =>
            win.GetVisualDescendants().OfType<T>().Single(c => c.Name == name && c.IsEffectivelyVisible);
        static Point Center(Window window,Control control) =>
            control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),window)!.Value;
        void Press(Window win,Button button)
        {
            button.BringIntoView();
            Pump();
            var point = Center(win,button);
            win.MouseMove(point);
            win.MouseDown(point,MouseButton.Left);
            win.MouseUp(point,MouseButton.Left);
            win.MouseMove(new(0,0));
            Pump(90);
        }
        bool Present(string name) => w.GetVisualDescendants().OfType<Control>().Any(c => c.IsEffectivelyVisible && c.Name == name);
        void Drag(Window source,Button button,Point target)
        {
            var p = Center(source,button);
            var end = source.PointToClient(w.PointToScreen(target));
            source.MouseMove(p);
            source.MouseDown(p,MouseButton.Left);
            source.MouseMove(end,RawInputModifiers.LeftMouseButton);
            Pump(32);
            source.MouseUp(end,MouseButton.Left);
            Pump();
        }
        try
        {
            CheckImages(root,require);
            CheckPresets(root,require);
            LocalState.Save(root.FullName,settings);
            w.SetRenderScaling(1.5);
            w.PrepareFirstPage();
            w.Show();
            Pump(200);
            var card = Named<MyCard>(w,"HomeCard_version");
            var grip = card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MoveHomeCard");
            var top = Center(w,Named<MyCard>(w,"HomeCard_shortcuts")).WithY(85);
            Drag(w,grip,top);
            require(settings.HomeCards.Select(x=>x.Kind).SequenceEqual(["version","shortcuts","friends"]),
                "drag between home cards preserves hidden cards");
            var add = Center(w,Named<Button>(w,"BtnAddHomeCard"));
            w.MouseMove(add);
            w.MouseDown(add,MouseButton.Left);
            w.MouseUp(add,MouseButton.Left);
            Pump();
            var picker = w.OwnedWindows.Single(x => x.Name=="HomeCardWindow");
            picker.Position = new PixelPoint(w.Position.X + 1410,w.Position.Y);
            Pump();
            var calls = new System.Collections.Concurrent.ConcurrentQueue<string>();
            MainWindow.CommunityFixture = url =>
            {
                calls.Enqueue(url);
                var project = url.Contains("sodamc.com") ? "https://sodamc.com/pcl_sub_file_v2_go?id=7" : "https://modrinth.com/mod/example";
                return $"""
                    <local:MyCard><TextBlock Text="Offline community sample"/>
                      <local:MyButton EventType="打开网页" EventData="{project}"/>
                    </local:MyCard>
                    """;
            };
            require(CommunityCard.All.All(item => Named<Button>(picker,"CardChoice_" + item.Kind).IsEnabled)
                && calls.IsEmpty && !picker.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "ToggleCard_saved-home"),
                "listing all community cards does not make network requests or add a legacy option");
            var friends = Named<Button>(picker,"CardChoice_friends");
            Drag(picker,friends,new Point(20,100));
            require(settings.HomeCards[2].Hidden,"a drop on the login pane is canceled");
            Drag(picker,friends,top);
            require(settings.HomeCards is [{Kind:"friends",Hidden:false},{Kind:"version"},{Kind:"shortcuts"}] &&
                Named<MyCard>(w,"HomeCard_friends").IsVisible,"drag across two windows revives a hidden card at the requested position");
            require(LocalState.Load(root.FullName).HomeCards.SequenceEqual(settings.HomeCards),"persist drag order");
            Press(picker,Named<Button>(picker,"ToggleCard_simple-home"));
            var simple = Named<MyCard>(w,"HomeCard_simple-home");
            require(calls.IsEmpty && simple.GetVisualDescendants().OfType<Button>().Count(b =>
                b.Name?.StartsWith("HomeGo_") == true) == 4 && Present("SimpleHome"),
                "the simple home must render with local version and shortcuts, even offline");
            Press(picker,Named<Button>(picker,"ToggleCard_simple-home"));
            require(!Present("SimpleHome") && calls.IsEmpty,"toggling the built-in card never contacts the old site");
            var sample = CommunityCard.All.Single(c => c.Id == 20);
            Press(picker,Named<Button>(picker,"ToggleCard_" + sample.Kind));
            var timer = Stopwatch.StartNew();
            while (!w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Offline community sample") &&
                timer.ElapsedMilliseconds < 2500) Pump(20);
            require(calls.SequenceEqual([sample.Url]) && Named<MyCard>(w,"HomeCard_" + sample.Kind)
                .GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Offline community sample"),
                "adding a community card loads just its selected source");
            Press(picker,Named<Button>(picker,"ToggleCard_daily-pack"));
            require(settings.HomeCards.Count(c => !c.Hidden && CommunityCard.Find(c.Kind) != null) == 2,
                "multiple former presets can be shown simultaneously");
            Press(picker,Named<Button>(picker,"ToggleCard_" + sample.Kind));
            require(!Present("HomeCard_" + sample.Kind) && Present("HomeCard_daily-pack"),"independent switches for community cards");
            int attempts = 0;
            MainWindow.CommunityFixture = _ => Interlocked.Increment(ref attempts) == 1
                ? throw new HttpRequestException("fixture",null,System.Net.HttpStatusCode.Forbidden)
                : "<local:MyCard Title=\"Release\"><FlowDocument><Paragraph>Retry succeeded</Paragraph></FlowDocument></local:MyCard>";
            Press(picker,Named<Button>(picker,"ToggleCard_community-log"));
            timer.Restart();
            while (!Present("RetryHomeSource") && timer.ElapsedMilliseconds < 2400) Pump(20);
            require(w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("HTTP 403") == true)
                && Present("HomeCard_daily-pack"),"unavailable cards explain the cause without blocking other cards");
            Press(w,Named<Button>(w,"RetryHomeSource"));
            timer.Restart();
            while (Present("RetryHomeSource") && timer.ElapsedMilliseconds < 2400) Pump(20);
            require(attempts == 2 && w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Retry succeeded"),
                "retry reloads only the unavailable card");
            string cached = Path.Combine(root.FullName,"community-community-log.xml");
            timer.Restart();
            while (!File.Exists(cached) && timer.ElapsedMilliseconds < 2000) Pump(20);
            require(File.Exists(cached),"the successfully rendered community article is cached");
            MainWindow.CommunityFixture = _ => "<html><body>blocked</body></html>";
            Pump(60);
            Press(w,Named<MyCard>(w,"HomeCard_community-log").GetVisualDescendants().OfType<Button>()
                .Single(b=>b.Name=="RefreshCommunityCard"));
            timer.Restart();
            while (!Present("RetryHomeSource") && timer.ElapsedMilliseconds < 2500) Pump(20);
            require(Present("RetryHomeSource") && File.ReadAllText(cached).Contains("Retry succeeded") &&
                w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Retry succeeded"),
                "a failed refresh leaves the previous result visible and the good cache intact");
            Press(picker,Named<Button>(picker,"ToggleCard_community-log"));
            var savedOrder = settings.HomeCards.ToArray();
            var daily = Named<MyCard>(w,"HomeCard_daily-pack");
            Press(w,Named<Button>(w,"BtnHideAddHomeCard"));
            var saved = LocalState.Load(root.FullName);
            require(!Present("BtnAddHomeCard") && !Present("BtnHideAddHomeCard") &&
                saved.HiddenPages.Contains("home-add") && saved.HomeCards.SequenceEqual(savedOrder),
                "quick hide removes only the add row and persists its setting");
            require(picker.IsVisible && ReferenceEquals(daily,Named<MyCard>(w,"HomeCard_daily-pack")),
                "quick hide preserves the open editor and existing cards");
            require(Named<StackPanel>(w,"PanHint").GetVisualDescendants().OfType<TextBlock>().Any(t =>
                t.Text?.Contains("设置 → 个性化 → 主页") == true && t.Text.Contains("取消勾选")),
                "quick hide shows the exact recovery path");
            w.OpenPage("appearance");
            Pump();
            require(!picker.IsVisible,"card picker closes when leaving the home page");
            require(!w.GetVisualDescendants().OfType<RadioButton>().Any(r => r.Name?.StartsWith("RadioCustomType") == true),
                "home content is managed in the card picker without legacy radio buttons");
            var hidden = Named<CheckBox>(w,"Hide-home-add");
            require(hidden.IsChecked == true,"appearance reflects quick hide");
            Press(w,hidden);
            w.ShowHome();
            Pump();
            require(Present("BtnAddHomeCard") && Present("BtnHideAddHomeCard") &&
                !LocalState.Load(root.FullName).HiddenPages.Contains("home-add"),
                "unchecking the saved setting restores both add and quick hide");
            w.OpenPage("appearance");
            Pump();
            Press(w,Named<CheckBox>(w,"Hide-home-add"));
            require(LocalState.Load(root.FullName).HiddenPages.Contains("home-add"),"hide Add cards is saved");
            settings.HiddenPages.Add("friends");
            w.ShowHome();
            Pump();
            require(!Present("BtnAddHomeCard") && !Present("HomeCard_friends") && Present("HomeCard_daily-pack") &&
                Named<ScrollViewer>(w,"HomeDashboard").Content is StackPanel { Children.Count:1 },
                "hide entire add row and social shortcut without removing other cards");
            void F12()
            {
                w.KeyPressQwerty(PhysicalKey.F12,RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.F12,RawInputModifiers.None);
                Pump(120);
            }
            F12();
            require(Present("BtnAddHomeCard") && Present("HomeCard_friends") && settings.HiddenPages.Contains("home-add"),
                "F12 temporarily restores hidden add and social features");
            F12();
            require(!Present("BtnAddHomeCard") && !Present("HomeCard_friends"),"F12 restores saved hidden features");
            settings.HomeCards.Clear();
            settings.HiddenPages.Remove("home-add");
            settings.HiddenPages.Add("appearance");
            w.ShowHome();
            Pump();
            Press(w,Named<Button>(w,"BtnHideAddHomeCard"));
            require(!Present("BtnAddHomeCard") && !Present("HomeCards") &&
                !w.OwnedWindows.Any(x => x.IsVisible && x.Name == "HomeCardWindow"),
                "hiding the only row leaves an empty home and does not open the picker");
            require(Named<StackPanel>(w,"PanHint").GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.Text?.Contains("F12") == true && t.Text.Contains("个性化")),
                "restore hint explains how to reveal hidden settings");
        }
        finally
        {
            MainWindow.CommunityFixture = null;
            w.Close();
            Pump();
            root.Delete(true);
        }
    }
}
