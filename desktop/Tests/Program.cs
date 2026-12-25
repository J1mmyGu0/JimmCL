using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Navigation;

internal static class LayoutTests
{
    private static int checks;
    [STAThread]
    public static void Main()
    {
        Environment.SetEnvironmentVariable("PCL_MS_CLIENT_ID","test-client",EnvironmentVariableTarget.Process);
        Environment.SetEnvironmentVariable("JIMMCL_CURSEFORGE_API_KEY",null,EnvironmentVariableTarget.Process);
        Environment.SetEnvironmentVariable("JIMMCL_BUILDER_MOD_API_KEY",null,EnvironmentVariableTarget.Process);
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        {
            UseHeadlessDrawing = false, OverlayPopups = true, ShouldRenderOnUIThread = true
        }).SetupWithoutStarting();
        MotionClock.SetManual(true);
        using (var logo = App.LoadLogoBitmap())
            Require(logo.PixelSize.Width == 256 && logo.PixelSize.Height == 256,
                "embedded splash logo should decode at 256x256");
        var defaults = new DesktopSettings();
        Require(defaults.LaunchWidth == 854 && defaults.LaunchHeight == 480,
            "fresh game window defaults should match WPF 854x480");
        Inspect(1.0,false);
        Inspect(1.5,true);
        Console.WriteLine($"PASS {checks} geometry, motion and input assertions");
    }

    private static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        checks++;
    }

    private static void Inspect(double scale,bool motion)
    {
        // Use a fresh window and profile. Never launch a game, request a real code,
        // use the clipboard, sign out a real user, import data or accept downloads.
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"isolated-"+Guid.NewGuid().ToString("N")));
        var settings = LocalState.Load(root.FullName);
        settings.UpdateMode = 2;
        settings.Language = "zh-CN";
        settings.Animations = motion;
        settings.Theme = 0; // Avoid snowfall changing the pixels between stationary frames.
        settings.Microsoft = true;
        settings.PreferMicrosoft = true;
        settings.ProfileName = "Demo";
        settings.ProfileIssuer = "test-client";
        settings.Version = "Test-1";
        var directory = Directory.CreateDirectory(Path.Combine(settings.Root,"versions",settings.Version));
        File.WriteAllText(Path.Combine(directory.FullName,"Test-1.json"),"{\"id\":\"Test-1\",\"type\":\"release\",\"libraries\":[]}");
        // Satisfy version picker discovery without consulting real Lunar installations.
        var lunar = Path.Combine(root.FullName,"lunarclient-fixture.txt");
        File.WriteAllText(lunar,"Layout fixture");
        File.WriteAllText(Path.Combine(root.FullName,"clients-settings.json"),JsonSerializer.Serialize(new { lunarLauncher = lunar }));
        LocalState.Save(root.FullName,settings);
        var captureDir = Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR");
        var frames = new Dictionary<string,Bitmap>();
        var w = new MainWindow(root.FullName);
        w.SetRenderScaling(scale);
        w.Show();
        var pointerAway = new Point(w.Width-65,110);
        IEnumerable<T> Visible<T>() where T : Control => w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        Button ButtonNamed(string name) => Visible<Button>().Where(b => b.IsEffectivelyEnabled)
            .OrderByDescending(b => b.Classes.Contains("chrome")).First(c => c.Content as string == name || AutomationProperties.GetName(c) == name);
        TextBlock Label(string value) => Visible<TextBlock>().First(t => t.Text == value);
        bool Has(string value) => Visible<TextBlock>().Any(t => t.Text == value);
        static bool AtRest(MyCard card) => Math.Abs(card.Opacity-1)<.001 &&
            (card.RenderTransform is not TranslateTransform shift || (Math.Abs(shift.X)<.1 && Math.Abs(shift.Y)<.1));
        Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),w)!.Value;

        // Step MotionClock manually so Stopwatch-backed RequestAnimationFrame
        // transitions advance deterministically regardless of CPU or software Skia speed.
        void Tick()
        {
            MotionClock.Advance(16);
            MotionClock.FlushFrames();
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(4);
        }
        void Pump(int minimum = 16)
        {
            double start = MotionClock.NowMs;
            do { Tick(); } while (MotionClock.ElapsedMs(start) < minimum);
        }
        void Capture(string name)
        {
            if (string.IsNullOrWhiteSpace(captureDir) || frames.ContainsKey(name)) return;
            // Delay all PNG encoding and file I/O until timing measurements have finished.
            if (w.GetLastRenderedFrame() is { } snapshot) frames.Add(name,snapshot);
        }
        void WaitFor(Func<bool> test,string step)
        {
            double start = MotionClock.NowMs;
            var real = Stopwatch.StartNew();
            while (!test() && (MotionClock.ElapsedMs(start) < 3500 || real.ElapsedMilliseconds < 500) && real.ElapsedMilliseconds < 15000)
            {
                Tick();
                if (!test() && MotionClock.ElapsedMs(start) >= 3500) Thread.Sleep(5);
            }
            if (!test()) Console.WriteLine($"{scale}x {step}: {string.Join(" | ",Visible<TextBlock>().Take(14).Select(t=>t.Text))}");
            Require(test(),step);
        }
        void WaitPage(string marker)
        {
            WaitFor(() => Has(marker),"page content: " + marker);
            // A queued entry animation can initially leave a new card at opacity 1.
            if (motion) Pump(620);
            else Tick();
            WaitFor(() => Visible<MyCard>().All(AtRest),"unsettled cards: " + marker);
        }
        Point Aim(Control c)
        {
            var point = Center(c);
            w.MouseMove(point);
            if (c is Button b && b.Classes.Contains("chrome"))
            {
                Pump(motion ? 265 : 16);
                point = Center(c);
                w.MouseMove(point);
            }
            return point;
        }
        void Click(Control c)
        {
            var point = Aim(c);
            w.MouseDown(point,MouseButton.Left);
            w.MouseUp(point,MouseButton.Left);
            w.MouseMove(pointerAway);
        }
        void Escape()
        {
            w.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
        }
        void CheckButton(string name,double x,double y,double width,double height)
        {
            var button = ButtonNamed(name);
            var position = button.TranslatePoint(default,w)!.Value;
            Require(Math.Abs(position.X-x) <= 1 && Math.Abs(position.Y-y) <= 1 &&
                    Math.Abs(button.Bounds.Width-width) <= 1 && Math.Abs(button.Bounds.Height-height) <= 1,
                $"{name} misaligned at {scale}x: {position} {button.Bounds.Size}");
        }

        void CheckHover()
        {
            var tab = ButtonNamed("启动");
            w.MouseMove(Center(tab));
            var widths = new List<double>();
            double hoverStart = MotionClock.NowMs;
            do
            {
                Tick();
                widths.Add(tab.Bounds.Width);
                if (tab.Bounds.Width is > 34 and < 56) Capture("tab-middle");
            } while (MotionClock.ElapsedMs(hoverStart) < 290);
            Require(tab.Bounds.Width > 50,"hover expansion");
            if (motion)
                Require(widths.Where(v => v > 32.1 && v < tab.Bounds.Width-.1).Distinct().Count() >= 2,
                    "title tab skipped intermediate widths");
            Require(tab.Presenter?.Background is ISolidColorBrush bg && bg.Color == Colors.White,
                "Fluent hover palette leaked onto active tab");
            Capture("tab-expanded");
            w.MouseMove(pointerAway);
            WaitFor(()=>Math.Abs(tab.Bounds.Width-32)<.1,"hover collapse");
        }

        void CheckPress()
        {
            // A normal outlined button, not the chrome/flat buttons excluded by ButtonMotion.
            var button = ButtonNamed("版本选择");
            var p = Aim(button);
            double Scale() => (button.Presenter?.RenderTransform as ScaleTransform)?.ScaleX ?? 1;
            w.MouseDown(p,MouseButton.Left);
            var samples = new List<double>();
            double pressStart = MotionClock.NowMs;
            do
            {
                Tick();
                samples.Add(Scale());
                if (Scale() is < .99 and > .955) Capture("press-middle");
            } while (MotionClock.ElapsedMs(pressStart) < 135);
            Require(button.IsPressed && Scale() is > .93 and < .97,"button did not compress while held");
            if (motion) Require(samples.Distinct().Count() > 1,"no intermediate press scale");
            else Require(Math.Abs(samples[0]-.955)<.001,"disabled press motion was delayed");
            Capture("press-held");
            // Releasing outside avoids navigation. Exercise release independently.
            w.MouseMove(pointerAway);
            w.MouseUp(pointerAway,MouseButton.Left);
            bool releasing = false;
            WaitFor(() =>
            {
                if (Scale() is > .962 and < .999) { releasing = true; Capture("press-release"); }
                return !button.IsPressed && Math.Abs(Scale()-1)<.0001;
            },"button did not recover after release");
            if (motion) Require(releasing,"button skipped release transition");
            Require(Has("启动游戏"),"release outside activated the picker");
        }

        void CheckPageTransition()
        {
            var old = ButtonNamed("启动游戏");
            var p = Aim(ButtonNamed("设置"));
            Capture("settings-before");
            w.MouseDown(p,MouseButton.Left);
            double pageStart = MotionClock.NowMs;
            var exitWatch = Stopwatch.StartNew();
            w.MouseUp(p,MouseButton.Left);
            w.MouseMove(pointerAway);
            Tick();
            if (!motion)
            {
                Require(!old.IsAttachedToVisualTree() && Has("启动选项") && Visible<MyCard>().All(AtRest),
                    "navigation was delayed with animations disabled");
                Capture("settings-instant");
                return;
            }

            // Observe the old page leaving, the replacement, and the staggered cards.
            long swapped = -1, swappedReal = -1, settled = -1;
            bool staggered = false;
            var samples = new HashSet<(double Alpha,double X,double Y)>();
            MyCard? first = null, second = null;
            do
            {
                long ms = (long)MotionClock.ElapsedMs(pageStart);
                if (old.IsAttachedToVisualTree() && exitWatch.ElapsedMilliseconds >= 35) Capture("settings-exit");
                if (first == null && Has("启动选项"))
                {
                    first = Label("启动选项").GetVisualAncestors().OfType<MyCard>().FirstOrDefault();
                    second = Visible<MyCard>().FirstOrDefault(c => c != first);
                    if (first != null) { swapped = ms; swappedReal = exitWatch.ElapsedMilliseconds; }
                }
                if (first != null)
                {
                    var shift = first.RenderTransform as TranslateTransform;
                    double x = shift?.X ?? 0, y = shift?.Y ?? 0;
                    if (first.Opacity is > .001 and < .999 || Math.Abs(x)+Math.Abs(y) is > .1 and < 30)
                    {
                        samples.Add((Math.Round(first.Opacity,3),Math.Round(x,2),Math.Round(y,2)));
                        if (first.Opacity is > .1 and < .95) Capture("settings-enter");
                    }
                    if (second != null && (Math.Abs(first.Opacity - second.Opacity) > .015 ||
                        Math.Abs(y - ((second.RenderTransform as TranslateTransform)?.Y ?? 0)) > .15))
                        staggered = true;
                    if (ms-swapped >= 120) Capture("settings-middle");
                    if (samples.Count > 1 && !old.IsAttachedToVisualTree() && Visible<MyCard>().All(AtRest))
                    {
                        settled = ms;
                        break;
                    }
                }
                Tick();
            } while (MotionClock.ElapsedMs(pageStart) < 1350);
            Console.WriteLine($"Settings transition {scale}x, swapped {swappedReal} ms, settled {settled} ms, {samples.Count} intermediate states");
            Require(swappedReal >= 50,"home was replaced before the exit transition");
            Require(samples.Count >= 2,"missing intermediate settings card states");
            Require(staggered,"settings cards moved in lockstep");
            // Allow a frame/scheduling margin over the 600 ms animation budget.
            Require(settled > swapped && settled-swapped < 800,"settings cards failed to settle");
            Tick();
            Capture("settings-after");
        }

        void CheckFold()
        {
            var title = Label("离线皮肤");
            var card = title.GetVisualAncestors().OfType<MyCard>().First();
            Require(Math.Abs(card.Bounds.Height - 40)<.9 && !card.IsExpanded,"folded height");
            void Change(bool expand)
            {
                var heights = new HashSet<double>();
                void Record(object? sender,AvaloniaPropertyChangedEventArgs e)
                {
                    if (e.Property == Visual.BoundsProperty && double.IsFinite(card.Height) && card.Bounds.Height > 40)
                        heights.Add(card.Bounds.Height);
                }
                card.PropertyChanged += Record;
                Click(title);
                Tick();
                bool End() => card.IsExpanded == expand && (expand
                    ? double.IsNaN(card.Height) && card.Bounds.Height>40
                    : Math.Abs(card.Bounds.Height-40)<.9 && card.Height==40);
                if (!motion) Require(End(),"fold operation delayed while motion disabled");
                WaitFor(() =>
                {
                    if (double.IsFinite(card.Height) && card.Bounds.Height > 40)
                    {
                        heights.Add(card.Bounds.Height);
                        Capture(expand ? "fold-opening" : "fold-closing");
                    }
                    return End();
                },expand ? "expand" : "collapse");
                card.PropertyChanged -= Record;
                Console.WriteLine($"Fold {scale}x, expanded={expand}, distinct heights={heights.Count}, final={card.Bounds.Height}");
                if (motion) Require(heights.Count > 1,"fold height jumped directly to its destination");
                Pump();
            }
            Change(true);
            Capture("fold-open");
            if (motion)
            {
                // Async content growth (loader/version batch) must use the same
                // guarded height transition instead of jumping to its new size.
                var body = (Panel)((StackPanel)card.Child!).Children[1];
                double beforeGrowth = card.Bounds.Height;
                var growthHeights = new HashSet<double>();
                body.Children.Add(new Border { Width = 2000, Height = 45 });
                WaitFor(() =>
                {
                    if (double.IsFinite(card.Height)) growthHeights.Add(card.Bounds.Height);
                    return double.IsNaN(card.Height) && card.Bounds.Height >= beforeGrowth + 30;
                }, "natural card content growth");
                Require(growthHeights.Count > 1, "card content growth jumped to its new height");
                Console.WriteLine($"Fold growth {scale}x, distinct heights={growthHeights.Count}, final={card.Bounds.Height}");
            }
            Change(false);
        }

        void CheckLanguageMenu()
        {
            Click(ButtonNamed("语言"));
            WaitPage("区域格式");
            var box = Visible<ComboBox>().First(x => x.SelectedItem as string == "简体中文");
            int selected = box.SelectedIndex;
            Point origin = box.TranslatePoint(default,w)!.Value;
            Capture("language-closed");
            Click(box);
            WaitFor(() => box.IsDropDownOpen && Visible<ComboBoxItem>().Any(),"language menu opens");
            Pump(motion ? 300 : 20);
            var first = Visible<ComboBoxItem>().First();
            var popup = first.GetVisualAncestors().OfType<Control>().First(c => c.GetType().Name == "OverlayPopupHost");
            var actual = popup.TranslatePoint(default,w)!.Value;
            var width = popup.Bounds.Width;
            Capture("language-open");
            Require(Math.Abs(actual.X-origin.X) <= 1.1 && Math.Abs(width-box.Bounds.Width) <= 1.1,
                $"language popup x/width {actual.X:F2}/{width:F2} vs field {origin.X:F2}/{box.Bounds.Width:F2}");
            Require(Visible<ComboBoxItem>().Count() == box.ItemCount,"language menu missing choices");
            Escape();
            WaitFor(()=>!box.IsDropDownOpen && !Visible<ComboBoxItem>().Any(),"language menu closes");
            Require(box.SelectedIndex == selected,"Escape changed the language");
        }

        void CheckPickerMenu()
        {
            Click(ButtonNamed("版本选择"));
            WaitPage("文件夹列表");
            var folder = Visible<Button>().First(c => c.ContextMenu != null);
            var menu = folder.ContextMenu!;
            var p = Aim(folder);
            w.MouseDown(p,MouseButton.Right);
            w.MouseUp(p,MouseButton.Right);
            WaitFor(()=>menu.IsOpen && menu.IsEffectivelyVisible,"folder context menu");
            Pump(motion ? 250 : 20);
            var entries = menu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToArray();
            Require(new[] { "重命名","打开","刷新" }.All(label => entries.Contains(label)),"missing folder commands");
            Capture("folder-menu");
            Escape();
            WaitFor(()=>!menu.IsOpen,"context menu dismissal");
            Pump(motion ? 170 : 16);
            Require(Has("文件夹列表"),"Escape navigated away while dismissing menu");
            Click(ButtonNamed("返回"));
            WaitPage("启动游戏");
        }

        void CheckMorePage()
        {
            var language = Label("区域格式");
            var point = Aim(ButtonNamed("更多"));
            w.MouseDown(point,MouseButton.Left);
            var moreWatch = Stopwatch.StartNew();
            w.MouseUp(point,MouseButton.Left);
            w.MouseMove(pointerAway);
            Tick();
            if (!motion)
                Require(!language.IsAttachedToVisualTree() && Has("数据迁移"),"More page was delayed with motion off");
            else
            {
                WaitFor(() =>
                {
                    if (language.IsAttachedToVisualTree() && moreWatch.ElapsedMilliseconds >= 35) Capture("more-exit");
                    return Has("数据迁移") && !language.IsAttachedToVisualTree();
                },"More page replacement");
                Require(moreWatch.ElapsedMilliseconds >= 50,"More skipped its exit animation");
                Pump(115);
                Capture("more-enter");
            }
            WaitPage("数据迁移");
            Require(!Has("反馈") && !Has("新功能投票") && !Has("Feedback") && !Has("Feature voting"),
                "removed Feedback / Feature voting entries reappeared in More");
            Capture("more");
            Click(ButtonNamed("数据迁移"));
            WaitPage("从 PCL 导入");
            Capture("migration");
            Require(Visible<MyCard>().Count()==1 && !Has("备份与恢复") && !Has("便携包") &&
                !Has("创建备份") && !Has("生成便携包"),"extra cards on migration page");
        }

        void CheckLoginDialog()
        {
            const string code = "TEST1234";
            int cancelled = 0;
            // This reserved host invokes the presentation-only branch; there is
            // no authentication request, external navigation or clipboard write.
            bool CodeShown() => Visible<TextBlock>().Any(t => t.Text?.Contains(code) == true) ||
                                Visible<TextBox>().Any(t => t.Text?.Contains(code) == true);
            using (w.ShowLoginOverlay(new Uri("https://example.invalid/"),code,() => cancelled++))
            {
                // The WPF/CE entrance takes 60 ms delay + 300 ms movement;
                // click only after the card has settled so the moving button
                // cannot slip away from the headless pointer.
                Pump(motion ? 520 : 20);
                Require(CodeShown(),"login challenge was not displayed");
                Capture("login-overlay");
                var close = Visible<Button>().First(b => b.IsEffectivelyEnabled &&
                    (b.Content?.ToString()?.Contains("取消") == true || AutomationProperties.GetName(b) == "取消"));
                var closePoint = Center(close);
                w.MouseMove(closePoint);
                w.MouseDown(closePoint, MouseButton.Left);
                w.MouseUp(closePoint, MouseButton.Left);
                w.MouseMove(pointerAway);
                WaitFor(() => cancelled == 1,"login cancellation callback");
                Pump();
            }
            WaitFor(()=>!CodeShown() && Has("Demo"),"login overlay cleanup");
            Require(ButtonNamed("版本选择").IsEffectivelyEnabled,"login overlay left input blocked");

            // Dispose is the success/logout cleanup path. Stopwatch/click dispatch
            // in headless mode can block past a transition, so drive it directly and
            // verify the WPF 180 ms exit keeps the overlay mounted before cleanup.
            int secondCancelled = 0;
            var second = w.ShowLoginOverlay(new Uri("https://example.invalid/"), "TEST5678", () => secondCancelled++);
            Pump(motion ? 520 : 20);
            Require(Visible<TextBlock>().Any(t => t.Text?.Contains("TEST5678") == true),
                "second login challenge was not displayed");
            var overlayHost = (Grid)typeof(MainWindow).GetField("OverlayHost",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(w)!;
            second.Dispose();
            if (motion) Require(overlayHost.Children.Count > 1,
                "login overlay vanished before its WPF exit animation");
            WaitFor(() => !Visible<TextBlock>().Any(t => t.Text?.Contains("TEST5678") == true),
                "login overlay dispose cleanup");
            Require(secondCancelled == 0, "dispose invoked the cancel callback");
            Require(ButtonNamed("版本选择").IsEffectivelyEnabled,"disposed login overlay left input blocked");
        }

        void CheckLoadingAnimation()
        {
            var overlayHost = (Grid)typeof(MainWindow).GetField("OverlayHost",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(w)!;
            var loader = new MyLoading
            {
                Width = 160, Height = 120, IsHitTestVisible = false,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Text = "Loading fixture", Foreground = Brushes.Black
            };
            overlayHost.Children.Add(loader);
            Tick();
            var rotation = (RotateTransform)typeof(MyLoading).GetField("pickaxeRotation",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(loader)!;
            var angles = new HashSet<double>();
            double loadStart = MotionClock.NowMs;
            while (MotionClock.ElapsedMs(loadStart) < (motion ? 700 : 120))
            {
                Tick();
                angles.Add(Math.Round(rotation.Angle, 2));
            }
            if (motion) Require(angles.Count > 3,
                $"MyLoading pickaxe did not swing through intermediate angles: {angles.Count}, values={string.Join(',', angles.Take(5))}");
            else Require(angles.All(angle => Math.Abs(angle - 55) < .05), "MyLoading animated with motion disabled");
            Capture("my-loading");
            loader.Running = false;
            overlayHost.Children.Remove(loader);
            WaitFor(() => overlayHost.Children.Count == 1, "MyLoading overlay cleanup");
        }

        void CheckLanguageSwitching()
        {
            // Verify all three interface languages rebuild the current page, navigation,
            // and the persisted update status instead of leaving stale translated text.
            Click(ButtonNamed("设置"));
            WaitPage("界面语言");
            WaitPage("区域格式");
            var language = Visible<ComboBox>().First(c => c.Name == "PresentationLanguage");

            language.SelectedIndex = 3; // English
            WaitFor(() => Has("Interface language") && Has("Regional format"), "English language switch");
            Require(!Has("界面语言") && !Has("区域格式"), "Chinese labels survived switching to English");
            Require(Visible<TextBlock>().Any(t => t.Text == "Language"), "English navigation was not rebuilt");
            WaitPage("Interface language");
            Capture("language-en");

            var updatesField = typeof(MainWindow).GetField("updates",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var updates = updatesField.GetValue(w)!;
            var setStatus = updates.GetType().GetMethod("SetStatus",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            setStatus.Invoke(updates, new object?[]
            {
                "当前已是本仓库的最新发布版本。",
                "JimmCL is up to date with the latest stable release.",
                "目前已是本儲存庫的最新發佈版本。",
                null, true
            });
            Pump(20);
            WaitFor(() => Has("JimmCL is up to date with the latest stable release."),
                "English update hint/status was not reported");
            Click(ButtonNamed("Updates"));
            WaitPage("Update settings");
            Require(Has("JimmCL is up to date with the latest stable release."),
                "update status was not translated to English");
            Require(!Has("当前已是本仓库的最新发布版本。"), "Chinese update status survived English switch");
            Capture("updates-en");

            Click(ButtonNamed("Language"));
            WaitPage("Interface language");
            language = Visible<ComboBox>().First(c => c.Name == "PresentationLanguage");
            setStatus.Invoke(updates, new object?[]
            {
                "当前已是本仓库的最新发布版本。",
                "JimmCL is up to date with the latest stable release.",
                "目前已是本儲存庫的最新發佈版本。",
                null, true
            });
            Pump(20);
            language.SelectedIndex = 2; // Traditional Chinese
            WaitFor(() => Has("介面語言") && Has("區域格式"), "Traditional Chinese language switch");
            Require(!Has("Interface language") && !Has("界面语言"), "English/Simplified labels survived Traditional Chinese switch");
            WaitFor(() => Has("目前已是本儲存庫的最新發佈版本。"),
                "update hint did not follow Traditional Chinese switch");
            Require(!Has("JimmCL is up to date with the latest stable release."),
                "English update hint survived Traditional Chinese switch");
            WaitPage("介面語言");
            Capture("language-tw");
            Click(ButtonNamed("軟體更新"));
            WaitPage("更新設定");
            Require(Has("目前已是本儲存庫的最新發佈版本。"),
                "update status was not translated to Traditional Chinese");
            Require(!Has("JimmCL is up to date with the latest stable release."),
                "English update status survived Traditional Chinese switch");

            Click(ButtonNamed("語言"));
            WaitPage("介面語言");
            language = Visible<ComboBox>().First(c => c.Name == "PresentationLanguage");
            setStatus.Invoke(updates, new object?[]
            {
                "当前已是本仓库的最新发布版本。",
                "JimmCL is up to date with the latest stable release.",
                "目前已是本儲存庫的最新發佈版本。",
                null, true
            });
            Pump(20);
            language.SelectedIndex = 1; // Simplified Chinese
            WaitFor(() => Has("界面语言") && Has("区域格式"), "Simplified Chinese language switch");
            WaitFor(() => Has("当前已是本仓库的最新发布版本。"),
                "update hint did not follow Simplified Chinese switch");
            Require(!Has("目前已是本儲存庫的最新發佈版本。"),
                "Traditional Chinese update hint survived Simplified Chinese switch");
            WaitPage("界面语言");
            Click(ButtonNamed("软件更新"));
            WaitPage("更新设置");
            Require(Has("当前已是本仓库的最新发布版本。"),
                "update status was not restored to Simplified Chinese");
            Require(!Has("目前已是本儲存庫的最新發佈版本。"),
                "Traditional Chinese update status survived restoring Simplified Chinese");
            Click(ButtonNamed("启动"));
            WaitPage("启动游戏");
        }

        void CheckInstallOptions()
        {
            // Call the real second-step builder directly with a local GameVersion fixture.
            // No manifest, loader list, Fabric API, download or game launch is requested.
            var factory = typeof(MainWindow).GetMethod("InstallOptions",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            int backs = 0;
            var options = (Control)factory.Invoke(w, new object?[]
            {
                new JimmCL.Desktop.Game.GameVersion("1.12.2", "release"), (Action)(() => backs++), null
            })!;
            var opened = w.SwitchPage(options, false, () => { });
            WaitFor(() => opened.IsCompleted, "install step two mounted");
            Pump(motion ? 620 : 16);
            WaitFor(() => Has("开始下载") && Visible<MyCard>().All(AtRest), "install step two settled");
            var download = ButtonNamed("开始下载");
            var nameBox = Visible<TextBox>().First(t => t.MaxLength == 70);
            Require(nameBox.Text == "1.12.2" && download.IsEffectivelyEnabled,
                "install step two default name/download state");
            Capture("install-options");

            Directory.CreateDirectory(Path.Combine(settings.Root, "versions", "Existing"));
            nameBox.Text = "Existing";
            WaitFor(() => Has("实例名称已存在") && !download.IsEffectivelyEnabled,
                "install duplicate name validation");
            Capture("install-options-existing");
            nameBox.Text = " ";
            WaitFor(() => Has("请输入实例名称") && !download.IsEffectivelyEnabled,
                "install empty name validation");
            nameBox.Text = "1.12.2";
            WaitFor(() => download.IsEffectivelyEnabled &&
                !Has("实例名称已存在") && !Has("请输入实例名称"),
                "install name validation recovery");
            Require(nameBox.Text == "1.12.2" && download.IsEffectivelyEnabled,
                "install name validation blocked a valid name");

            var back = Visible<Button>().First(b => b.IsEffectivelyEnabled &&
                ToolTip.GetTip(b) as string == "返回");
            Click(back);
            WaitFor(() => backs == 1, "install step two back button");
            w.ShowHome();
            WaitPage("启动游戏");
        }

        void CheckInterruptedTransition()
        {
            if (!motion) return;
            w.OpenPage("help");
            WaitFor(() => Has("数据迁移"), "interrupted transition: More page mounted");
            Pump(70);
            var card = Visible<MyCard>().FirstOrDefault(c => c.Opacity > .05 && c.Opacity < .98);
            Require(card != null, "More page entry did not expose an intermediate card opacity");
            double before = card!.Opacity;
            w.OpenPage("home");
            Tick();
            Require(card.IsAttachedToVisualTree(), "old page vanished before the interrupted exit swap");
            Require(card.Opacity <= before + .05,
                $"interrupted exit jumped from {before:F3} back to {card.Opacity:F3}");
            WaitPage("启动游戏");
        }

        try
        {
            WaitFor(() => Has("已阅读并同意"),"first-run prompt");
            Click(ButtonNamed("已阅读并同意"));
            WaitPage("启动游戏");
            Require(w.WindowDecorations == WindowDecorations.None,"system caption duplicated");
            Require(!Has("Java Edition") && !Has("其他客户端"),"dashboard remnants");
            CheckButton("启动游戏",30,426,260,54);
            CheckButton("版本选择",30,490,125,35);
            CheckButton("版本设置",165,490,125,35);
            CheckButton("启动",w.Width/2 - 100,20.5,32,27);
            Require(Visible<Image>().Any(i=>Math.Abs(i.Bounds.Width-56)<.01),"avatar overlay missing");
            Capture("home");
            CheckLoadingAnimation();
            CheckHover();
            CheckPress();
            CheckLoginDialog();
            for (int i=0; i<3; i++)
            {
                Click(ButtonNamed("离线"));
                WaitFor(()=>Visible<AutoCompleteBox>().Count()==1 && !Has("Demo"),"offline name entry");
                Pump(motion ? 220 : 16);
                Capture("offline");
                Click(ButtonNamed("正版"));
                WaitFor(()=>Has("Demo") && !Visible<AutoCompleteBox>().Any(),"profile switch");
                Pump(motion ? 220 : 16);
            }
            CheckPickerMenu();
            Click(ButtonNamed("版本设置"));
            WaitPage("概览");
            Click(ButtonNamed("返回"));
            WaitPage("启动游戏");
            CheckPageTransition();
            CheckFold();
            CheckLanguageMenu();
            CheckMorePage();
            Click(ButtonNamed("启动"));
            WaitPage("启动游戏");
            CheckLanguageSwitching();
            CheckInstallOptions();
            CheckInterruptedTransition();
            Click(ButtonNamed("资源"));
            WaitFor(()=>Has("资源条款"),"resource consent");
            Click(ButtonNamed("取消"));
            WaitFor(()=>!Has("资源条款"),"dismiss");
            Require(!File.Exists(Path.Combine(root.FullName,"resources-consent.v1")) && Has("启动游戏"),"cancel changed destination");
            using var bitmap = w.CaptureRenderedFrame();
            Require(bitmap?.PixelSize.Width >= 830*scale,"headless render");
        }
        finally
        {
            w.Close();
            try
            {
                if (!string.IsNullOrWhiteSpace(captureDir))
                {
                    Directory.CreateDirectory(captureDir);
                    foreach (var (name,bitmap) in frames)
                    {
                        using var file = File.Create(Path.Combine(captureDir,$"{scale*100:0}-{name}.png"));
                        bitmap.Save(file,new PngBitmapEncoderOptions());
                    }
                }
            }
            finally
            {
                foreach (var frame in frames.Values) frame.Dispose();
                root.Delete(true);
            }
        }
    }
}
