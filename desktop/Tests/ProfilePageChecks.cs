using System.Diagnostics;
using System.Reflection;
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
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Skins;

internal static class ProfilePageChecks
{
    sealed class OfflineHandler : HttpMessageHandler
    {
        public int SkinRequests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (request.RequestUri?.Host is "textures.minecraft.net" or "sessionserver.mojang.com" or "api.minecraftservices.com")
                Interlocked.Increment(ref SkinRequests);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }
    }

    internal static void Run(Action<bool,string> require)
    {
        Check("zh-CN",1.5,true,"我的","社交","更多",require);
        Check("zh-CN",1,false,"我的","社交","更多",require);
        Check("zh-TW",1,false,"我的","社交","更多",require);
        Check("en-US",1.5,false,"Me","Social","More",require);
    }

    static void Check(string language,double scale,bool sample,string title,string social,string more,Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-profile-");
        string Skin(string model) => Path.Combine(AppContext.BaseDirectory,"Images","Skins",model+".png");
        var settings = new DesktopSettings
        {
            Language = language, Root = Path.Combine(dir.FullName,"game"), OfflineName = "Player",
            Animations = sample, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
            Theme = language == "en-US" ? 0 : 42, RoundedLayout = sample, TwoColumnHome = sample,
            HomeCards = [new("version"),new("shortcuts"),new("playtime"),new("launches")]
        };
        bool hideSocial = language == "zh-TW";
        if (hideSocial) settings.HiddenPages.Add("top-rooms");
        if (sample)
        {
            settings.CollapsedSidebars.Add("home");
            settings.Microsoft = true;
            settings.PreferMicrosoft = true;
            settings.ProfileIssuer = Accounts.Client;
            settings.ProfileUuid = "0123456789abcdef0123456789abcdef";
            settings.ProfileName = "Alex";
            string key = new('1',32);
            settings.ProfileSkin = "https://textures.minecraft.net/texture/"+key;
            Directory.CreateDirectory(Path.Combine(dir.FullName,"avatars"));
            File.Copy(Skin("Alex"),Path.Combine(dir.FullName,"avatars",key+".png"));
            var today = DateOnly.FromDateTime(DateTime.Today);
            int[] minutes = [34,74,28,102,0,0,0];
            var sampleStats = new { Monday = today.AddDays(-(((int)today.DayOfWeek+6)%7)),
                Ticks = minutes.Select(m => TimeSpan.FromMinutes(m).Ticks).ToArray(), LauncherStarts = 87, GameStarts = 56,
                TotalTicks = TimeSpan.FromMinutes(8042).Ticks, Year = today.Year, YearTicks = TimeSpan.FromMinutes(2238).Ticks };
            File.WriteAllBytes(Path.Combine(dir.FullName,"play-statistics.json"), JsonSerializer.SerializeToUtf8Bytes(sampleStats));
        }
        File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
        var network = new OfflineHandler();
        var window = new MainWindow(dir.FullName,settings,network) { Width = sample ? 831 : 810, Height = sample ? 555 : 470 };
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window)!;
        var frames = sample ? Environment.GetEnvironmentVariable("JIMMCL_PROFILE_FRAMES") : null;
        var captured = new List<(long Time,Bitmap Image)>();
        var clock = new Stopwatch();
        long nextFrame = 0;
        void Pump(int ms = 65,Action? observe = null)
        {
            var timer = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                observe?.Invoke();
                if (clock.IsRunning && frames != null && clock.ElapsedMilliseconds >= nextFrame)
                {
                    long frame = clock.ElapsedMilliseconds;
                    // Encode only once the transition has stopped. PNG writes can stall UI frames.
                    captured.Add((frame,window.GetLastRenderedFrame()!));
                    nextFrame = frame + 28;
                }
                Thread.Sleep(4);
            } while (timer.ElapsedMilliseconds < ms);
        }
        IEnumerable<T> Visible<T>() where T : Control => window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        T Find<T>(string name) where T : Control => Visible<T>().Single(c => c.Name == name);
        Button Tab(string label) => Visible<Button>().Single(b => b.Classes.Contains("chrome") && AutomationProperties.GetName(b) == label);
        Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),window)!.Value;
        void Click(Point p)
        {
            window.MouseMove(p); window.MouseDown(p,MouseButton.Left); window.MouseUp(p,MouseButton.Left);
            window.MouseMove(new Point(12,12)); Pump(sample ? 310 : 55);
        }
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } output) return;
            Directory.CreateDirectory(output);
            using var bitmap = window.CaptureRenderedFrame()!;
            using var file = File.Create(Path.Combine(output,"profile-"+name+".png"));
            bitmap.Save(file,new PngBitmapEncoderOptions());
        }
        bool Matches(Image portrait,string model)
        {
            var pixels = MainWindow.PortraitPixels(SkinImage.Decode(File.ReadAllBytes(Skin(model))))!.Value;
            using var png = new MemoryStream();
            ((Bitmap)portrait.Source!).Save(png,new PngBitmapEncoderOptions());
            return pixels.Face.Pixels.SequenceEqual(SkinImage.Decode(png.ToArray()).Pixels);
        }
        try
        {
            window.SetRenderScaling(frames == null ? scale : 1); window.Show(); Pump(185);
            if (sample)
            {
                // The first cold render can delay the window slide. Aim only at its final position.
                Task entrance = window.WaitForWindowEntranceAsync(default);
                var timer = Stopwatch.StartNew();
                while (!entrance.IsCompleted && timer.ElapsedMilliseconds < 3500) Pump(16);
                require(entrance.IsCompletedSuccessfully && window.Content is Grid { RenderTransform: null },
                    "window settles before measuring the title hover");
                Pump(50);
            }
            var button = Tab(title);
            var home = Visible<Button>().Single(b => b.Classes.Contains("chrome") && b.Classes.Contains("current"));
            var options = Tab(language switch { "en-US" => "Settings", "zh-TW" => "設定", _ => "设置" });
            var extra = Tab(more);
            require((hideSocial || Center(Tab(social)).X < Center(button).X) &&
                Center(button).X < Center(extra).X && Center(extra).X < Center(options).X,
                "top-level order is Social, Me, More, Settings");
            var homeWeek = Find<TextBlock>("WeeklyPlaytimeTotal").Text;
            var text = button.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == title);
            require(button.Bounds.Width == 32 && text.Opacity == 0,"profile uses collapsed title style at rest");
            var requests = network.SkinRequests;
            if (frames != null)
            {
                Directory.CreateDirectory(frames);
                window.MouseMove(Center(extra)); Pump(310);
                window.MouseMove(new Point(12,12)); Pump(400);
                clock.Start(); Pump(330);
            }
            var widths = new HashSet<double>();
            bool midLabel = false, movingCard = false, fadingCard = false;
            window.MouseMove(Center(button));
            Pump(sample ? 400 : 60,() =>
            {
                if (button.Bounds.Width > 32.1) widths.Add(button.Bounds.Width);
                midLabel |= text.Opacity is > 0 and < 1;
            });
            require(button.Bounds.Width > 40 && text.Opacity == 1 && (!sample || (widths.Count > 2 && midLabel)),
                $"profile expands with title text and intermediate frames ({widths.Count} widths, text {text.Opacity}, fade {midLabel})");
            var click = Center(button);
            window.MouseDown(click,MouseButton.Left); Pump(48);
            window.MouseUp(click,MouseButton.Left);
            Pump(sample ? 760 : 80,() =>
            {
                var week = Visible<MyCard>().FirstOrDefault(c => c.Name == "ProfileCardWeek");
                movingCard |= week?.RenderTransform is TranslateTransform { Y: < -.1 };
                fadingCard |= week?.Opacity is > 0 and < 1;
            });
            var page = Find<ScrollViewer>("MyProfilePage");
            var face = Find<Image>("MyProfileFace");
            var cards = page.GetVisualDescendants().OfType<MyCard>()
                .Where(card => card.Name?.StartsWith("ProfileCard",StringComparison.Ordinal) == true).ToArray();
            if (frames == null) Capture(sample ? "sample" : "offline-"+language);
            window.MouseMove(new Point(window.Width/2,100)); Pump(sample ? 500 : 50);
            clock.Stop();
            if (frames != null)
            {
                foreach (var (time,image) in captured)
                {
                    using var file = File.Create(Path.Combine(frames,$"{time:000000}.png"));
                    image.Save(file,new PngBitmapEncoderOptions());
                    image.Dispose();
                }
                captured.Clear();
            }
            if (sample && frames == null) Capture("rest");
            require(!sample || (movingCard && fadingCard),$"normal page slide and fade run on profile cards (slide {movingCard}, fade {fadingCard})");
            require(button.Classes.Contains("current") && !home.Classes.Contains("current") &&
                button.Bounds.Width == 32 && text.Opacity == 0,"selected Me tab retracts on pointer exit");
            require(Math.Abs(Center(face).X - Center(page).X) < 1.5 && page.Bounds.Width >= window.Width - 22 &&
                !Visible<HomeCardPanel>().Any(),"profile replaces the whole content area and centres the portrait");
            var galleryEntry = page.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => b.Name == "GlobalGalleryEntry");
            var pageButtons = page.GetVisualDescendants().OfType<Button>()
                .Where(b => !(b.Name ?? "").StartsWith("PART_", StringComparison.Ordinal)).ToList();
            require(cards.Length == 4 && galleryEntry != null &&
                pageButtons.Count == 1 && pageButtons[0].Name == "GlobalGalleryEntry" &&
                cards.All(c => Center(c).Y+c.Bounds.Height/2 < window.Bounds.Height-8 && c.Opacity == 1),
                $"all four fixed cards fit at minimum window size with the Global gallery entry " +
                $"({string.Join("; ", cards.Select(c => $"{c.Name}:{Center(c).Y + c.Bounds.Height / 2:0.0}"))}; window={window.Bounds}; " +
                $"entry={galleryEntry != null}; buttons={string.Join(",", pageButtons.Select(b => b.Name))})");
            string subtitle = language switch { "en-US" => "View my screenshots", "zh-TW" => "查看我的截圖", _ => "查看我的截图" };
            require(galleryEntry != null && ToolTip.GetTip(galleryEntry) as string == subtitle &&
                galleryEntry.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == subtitle) &&
                galleryEntry.Classes.Contains("surface") && !Visible<Control>().Any(c => c.Name == "ProfileGalleryGlass"),
                "plain profile keeps its gallery button and matching localized caption and tooltip");
            var galleryCard = Find<MyCard>("ProfileGalleryCard");
            require(galleryEntry?.Parent is Border { Background: ISolidColorBrush { Color.A: > 0 } } surface &&
                galleryCard.Child == galleryEntry && galleryCard.Bounds.Size == galleryEntry.Bounds.Size &&
                galleryEntry.Bounds.Height > 0 && galleryEntry.Bounds.Width == Find<MyCard>("ProfileCardWeek").Bounds.Width &&
                surface.CornerRadius == galleryEntry.CornerRadius,
                "the gallery button fills a visible, full-width card with matching corners at rest");
            if (sample)
            {
                var entry = galleryEntry!;
                var point = Center(entry);
                window.MouseMove(point); Pump(200);
                var hover = entry.Presenter?.Background as ISolidColorBrush;
                require(entry.IsPointerOver && hover is { Color.A: > 0 },"hover highlights the gallery card");
                Capture("gallery-hover");
                window.MouseDown(point,MouseButton.Left); Pump(200);
                require(entry.IsPressed && entry.Presenter?.Background is ISolidColorBrush pressed &&
                    pressed.Color != hover!.Color && entry.Bounds.Size == galleryCard.Bounds.Size,
                    "pressing the gallery changes the highlight without resizing the card");
                Capture("gallery-pressed");
                var away = new Point(12,70);
                window.MouseMove(away); window.MouseUp(away,MouseButton.Left); Pump(220);
            }
            require(Find<TextBlock>("ProfilePlayerName").Text == (sample ? "Alex" : "Player") &&
                Matches(face,sample ? "Alex" : "Steve"),"local account portrait and name");
            require(Find<TextBlock>("ProfileJimmCLStarts").Text == (sample ? "88" : "1") &&
                Find<TextBlock>("ProfileMinecraftStarts").Text == (sample ? "56" : "0"),"lifetime counters");
            require(Find<TextBlock>("ProfileWeeklyPlaytimeTotal").Text == homeWeek,
                "profile week matches the home card");
            if (sample)
            {
                require(Find<TextBlock>("ProfileTotalPlaytime").Text == "134 小时 2 分钟" &&
                    Find<TextBlock>("ProfileYearPlaytime").Text == "37 小时 18 分钟","independent yearly and lifetime totals");
                ctx.Accounts.UseOffline("LocalPlayer"); Pump();
                require(Matches(face,"Alex") && Find<TextBlock>("ProfilePlayerName").Text == "Alex",
                    "a retained Microsoft profile takes priority over offline selection");
                settings.Microsoft = false;
                ctx.Accounts.UseOffline("LocalPlayer"); Pump();
                require(Matches(face,"Steve") && Find<TextBlock>("ProfilePlayerName").Text == "LocalPlayer",
                    "clearing profile never leaves a previous player's portrait on screen");
            }
            else
            {
                ctx.OfflineSkinPath = Skin("Kai"); Pump();
                require(Matches(face,"Kai"),"custom offline skin refreshed in place");
                var corrupt = Path.Combine(dir.FullName,"broken.png");
                File.WriteAllBytes(corrupt,new byte[48]);
                ctx.OfflineSkinPath = corrupt; Pump();
                require(Matches(face,"Steve"),"invalid offline skin falls back");
                ctx.OfflineSkinPath = ""; Pump();
                require(Matches(face,"Steve"),"missing offline skin falls back");
            }
            ctx.Statistics.GameStarted(123); Pump();
            require(Find<TextBlock>("ProfileMinecraftStarts").Text == (sample ? "57" : "1"),"live counter updates");
            ctx.Statistics.GameExited(123);
            window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None); Pump(185);
            Click(Center(button)); Click(new Point(27,96));
            require(page.IsAttachedToVisualTree() && button.Classes.Contains("current"),
                "Escape, repeated tab click and blank space do not dismiss a page");
            Click(Center(extra)); Pump(360);
            require(!page.IsAttachedToVisualTree() && face.Source == null && extra.Classes.Contains("current"),
                "switching pages frees the portrait and selects More");
            Click(Center(button)); Pump(360);
            require(Find<TextBlock>("ProfileMinecraftStarts").Text == (sample ? "57" : "1") &&
                button.Classes.Contains("current") && network.SkinRequests == requests,
                "revisiting Me updates stats without network access");
            Click(Center(options)); Pump(360);
            require(options.Classes.Contains("current") && !Visible<ScrollViewer>().Any(v => v.Name == "MyProfilePage"),
                "Settings still owns its page after visiting Me");
            if (!sample)
            {
                window.OpenPage("appearance"); Pump(180);
                var gallery = Find<CheckBox>("Hide-global-gallery");
                var row = gallery.GetVisualAncestors().OfType<WrapPanel>().First();
                require(row.Children.OfType<TextBlock>().Any(label => label.Text == ctx.T("我的 子页面","Me","我的 子頁面")) &&
                    gallery.Content as string == ctx.T("全局图库","Global gallery","全域圖庫") && gallery.IsChecked == false,
                    "Global gallery has a separate localized Me row, visible by default");
                gallery.GetVisualAncestors().OfType<MyCard>().First().BringIntoView(); Pump(100);
                Capture("feature-hiding-"+language);
            }
            if (hideSocial)
            {
                void ToggleSetting(string id)
                {
                    var toggle = Find<CheckBox>("Hide-"+id);
                    toggle.BringIntoView(); Pump();
                    Click(Center(toggle)); Pump(100);
                }
                void ToggleHidden()
                {
                    window.KeyPressQwerty(PhysicalKey.F12,RawInputModifiers.None);
                    window.KeyReleaseQwerty(PhysicalKey.F12,RawInputModifiers.None); Pump(150);
                }
                ToggleSetting("global-gallery");
                require(LocalState.Load(ctx.Data).HiddenPages.Contains("global-gallery") &&
                    Find<CheckBox>("Hide-top-profile").IsChecked == false, "Gallery preference saves separately from Me");
                Click(Center(Tab(title)));
                bool GalleryVisible() => Visible<Button>().Any(b => b.Name == "GlobalGalleryEntry");
                var hiddenPage = Find<ScrollViewer>("MyProfilePage");
                require(!GalleryVisible() && hiddenPage.Content is Grid layout &&
                    layout.RowDefinitions.Count == layout.Children.Max(child => Grid.GetRow(child)) + 1 &&
                    Visible<MyCard>().Any(card => card.Name == "ProfileCardWeek"),
                    "Hiding the gallery keeps the profile and statistics without trailing empty rows");
                ToggleHidden();
                require(GalleryVisible() && settings.HiddenPages.Contains("global-gallery"),"F12 reveals the hidden gallery");
                ToggleHidden();
                require(!GalleryVisible() && Tab(title).Classes.Contains("current") && settings.HiddenPages.Contains("global-gallery"),
                    "Ending the temporary reveal hides only the gallery");
                window.OpenPage("appearance"); Pump(180);
                require(Find<CheckBox>("Hide-global-gallery").IsChecked == true,"Gallery checkbox restores the saved choice");
                ToggleSetting("global-gallery");
                ToggleSetting("top-help");
                require(Tab(title).IsEffectivelyVisible && !Visible<Button>().Any(b => b.Name == "NavigationTab_help"),
                    "hiding More leaves Me accessible");
                ToggleSetting("top-help");
                require(Center(Tab(title)).X < Center(Tab(more)).X, "restoring More keeps it after Me");
                ToggleSetting("top-profile");
                require(settings.HiddenPages.Contains("top-profile") && !Visible<Button>().Any(b =>
                    b.Classes.Contains("chrome") && AutomationProperties.GetName(b) == title) &&
                    window.Hidden("global-gallery") && Find<CheckBox>("Hide-global-gallery").IsChecked == false,
                    "Hiding Me preserves the independent gallery setting");
                ToggleHidden();
                Click(Center(Tab(title)));
                require(Find<ScrollViewer>("MyProfilePage").IsEffectivelyVisible && GalleryVisible(),"F12 reveals Me and gallery");
                ToggleHidden();
                require(Visible<HomeCardPanel>().Any() && settings.HiddenPages.Contains("top-profile") &&
                    !LocalState.Load(ctx.Data).HiddenPages.Contains("global-gallery"),
                    "leaving temporary reveal returns from hidden Me to home");
            }
        }
        finally
        {
            foreach (var (_,image) in captured) image.Dispose();
            window.Close(); Pump(); dir.Delete(true);
        }
    }
}
