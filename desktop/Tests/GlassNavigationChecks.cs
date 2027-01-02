using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Navigation;
using JimmCL.Desktop.Themes;

internal static class GlassNavigationChecks
{
    static double animationClock;
    internal static void Run(Action<bool,string> require)
    {
        try
        {
            MainWindow.GlassReducedMotionFixture = () => false;
            // Keep time monotonic across windows, including outstanding close callbacks.
            MainWindow.NavigationClockFixture = () => animationClock;
            Check(1,"en-US",false,require);
            foreach (double scale in new[] { 1.5d,1d })
                foreach (string language in new[] { "en-US","zh-CN" }) Check(scale,language,true,require);
            Check(1,"zh-CN",true,require,true);
        }
        finally { MainWindow.GlassReducedMotionFixture = null; MainWindow.NavigationClockFixture=null; }
    }
    static void Check(double scale,string language,bool glass,Action<bool,string> require,bool floating=false)
    {
        var root=Directory.CreateTempSubdirectory("jimmcl-glass-navigation-");
        var settings=new DesktopSettings { Language=language, Root=Path.Combine(root.FullName,"game"),
            Animations=false, ShowStartupLogo=false, UpdateMode=2, UpdateRelease=false, UpdateSnapshot=false,
            WindowShape=new WindowShapeOptions { RoundedLayout=floating, FloatingSidebar=floating, CornerRadius=floating ? 27 : 18 },
            LayoutRadius=floating ? 27 : 18 };
        Directory.CreateDirectory(settings.Root);
        File.WriteAllBytes(Path.Combine(root.FullName,MainWindow.LauncherConsentFileName),[1]);
        if (glass)
        {
            var store=new CommunityThemeStore(root.FullName);
            var theme=store.Save(new(new CommunityTheme { Name="Navigation fixture",
                WindowMaterial=new() { Kind="glass",Opacity=.3,Blur=12,CornerRadius=18 },
                Material=new() { Kind="glass",Opacity=.55,Blur=8,CornerRadius=14 },
                Cards=[new("custom","Navigation","<TextBlock Text='Local navigation fixture'/>")] },[]));
            store.Apply(settings,theme);
        }
        var window=new MainWindow(root.FullName,settings);
        window.SetRenderScaling(scale);
        void Pump(int milliseconds=40)
        {
            var timer=Stopwatch.StartNew();
            double start=animationClock;
            do { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); animationClock+=16; AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(3); }
            while (timer.ElapsedMilliseconds<milliseconds || animationClock-start<milliseconds);
        }
        T Named<T>(string name) where T:Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name==name && c.IsEffectivelyVisible);
        PageViewport Page() => window.GetVisualDescendants().OfType<PageViewport>().Single();
        MainWindow.GlassMenuIndicator Lens(bool top) => Named<MainWindow.GlassMenuIndicator>(top?"GlassTopCapsule":"GlassSideCapsule");
        void Wait(Func<bool> ready,string label)
        {
            var timer=Stopwatch.StartNew();
            do { Pump(8); } while (!ready() && timer.ElapsedMilliseconds<8000);
            require(ready(),$"{scale}/{language}: {label}");
        }
        void Settle() => Wait(()=>Page().Opacity==1 && Page().RenderTransform==null,"page animation completes");
        Point Center(Button button) => button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;
        void Click(string name)
        {
            var button=Named<Button>(name);
            var p=Center(button);
            window.MouseMove(p);
            window.MouseDown(p,MouseButton.Left);
            window.MouseUp(p,MouseButton.Left);
        }
        void CheckHover()
        {
            var home=Named<Button>("NavigationTab_home");
            var other=Named<Button>("NavigationTab_settings");
            double closed=home.Bounds.Width;
            double Sample(double advance=32)
            {
                // Deliver the pointer event before advancing the shared clock.
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                animationClock+=advance;
                home.InvalidateVisual();
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                window.UpdateLayout();
                if (glass)
                {
                    var lens=Lens(true);
                    require(Math.Abs(lens.Marker.Width-home.Bounds.Width)<.1 &&
                        Math.Abs(lens.Marker.X-home.TranslatePoint(default,lens)!.Value.X)<.1,
                        "the selected lens tracks the actual hit area during hover");
                }
                return home.Bounds.Width;
            }
            window.MouseMove(Center(home));
            double first=Sample(), second=Sample();
            double opened=Sample(200);
            require(closed<first && first<second && second<opened,
                $"{scale}/{language} glass={glass}: title expands progressively ({closed}, {first}, {second}, {opened})");
            window.MouseMove(Center(other));
            first=Sample(); second=Sample();
            require(opened>first && first>second && second>closed && other.Bounds.Width>closed,
                "moving to another tab does not instantly clip the old label");
            window.MouseMove(Center(home));
            require(Sample()>second,"a reversal continues expanding from the current width");
            Sample(200);
        }
        void Capture(string state)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length:>0 } folder) return;
            Directory.CreateDirectory(folder);
            using var frame=window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No navigation frame.");
            using var stream=File.Create(Path.Combine(folder,$"glass-navigation-{scale*100:0}-{language}-{state}.png"));
            frame.Save(stream,new PngBitmapEncoderOptions());
        }
        void Aligned(bool top,string buttonName)
        {
            var lens=Lens(top); var button=Named<Button>(buttonName);
            var p=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),lens)!.Value;
            require(Math.Abs(lens.Marker.Center.X-p.X)<1 && Math.Abs(lens.Marker.Center.Y-p.Y)<1,
                $"{scale}/{language}: capsule settles on the actual localized button");
        }
        try
        {
            window.Show(); Pump(150);
            settings.Animations=true;
            CheckHover();
            if (!glass)
            {
                require(!window.GetVisualDescendants().OfType<MainWindow.GlassMenuIndicator>().Any(),"stock navigation creates no glass capsules");
                window.OpenPage("language"); Pump(600);
                require(Named<Button>("NavigationItem_language").GetVisualDescendants().OfType<Border>().Any(c=>c.Name=="RectCheck" && c.IsVisible),
                    "stock sidebar retains its original selected bar");
                return;
            }
            Aligned(true,"NavigationTab_home");
            var from=Lens(true).Marker;
            Click("NavigationTab_settings");
            Wait(()=>Lens(true).Marker!=from && Page().Opacity<1,"top capsule and outgoing page have an intermediate frame");
            require(Lens(true).Marker!=from && Lens(true).Marker.Center.X<Named<Button>("NavigationTab_settings").TranslatePoint(
                new Point(Named<Button>("NavigationTab_settings").Bounds.Width/2,13.5),Lens(true))!.Value.X,
                $"{scale}/{language}: top capsule visibly travels between menu entries before settling; from={from}, now={Lens(true).Marker}, selected={Named<Button>("NavigationTab_settings").Classes.Contains("current")}");
            require(Page().Opacity<1 && Page().RenderTransform!=null,"glass page switch has a visible native-wrapper fade and glide");
            Capture("top-flight");
            Settle(); Aligned(true,"NavigationTab_settings"); Aligned(false,"NavigationItem_settings");
            Border RowBack(Button b)=>b.GetVisualDescendants().OfType<Border>().First(x=>x.Name=="RectBack");
            void NoCompetingBack(string stage)
            {
                foreach (var current in window.GetVisualDescendants().OfType<Button>()
                    .Where(x=>x.IsEffectivelyVisible && x.Name?.StartsWith("NavigationItem_")==true && x.Classes.Contains("current")))
                    require(RowBack(current).Opacity==0,
                        $"{scale}/{language}/floating={floating}: selected glass row has no separate RectBack border/fill during {stage}");
            }
            var sideFrom=Lens(false).Marker;
            var languageButton=Named<Button>("NavigationItem_language");
            var point=languageButton.TranslatePoint(new Point(languageButton.Bounds.Width/2,languageButton.Bounds.Height/2),window)!.Value;
            window.MouseMove(point); Pump(120);
            require(languageButton.Content is Control { RenderTransform:ScaleTransform hover } && hover.ScaleX>1,
                "glass menu hover responds without changing button layout bounds");
            require(RowBack(languageButton).Opacity>.99 && Math.Abs(RowBack(languageButton).Margin.Left-(window.FloatingSidebar?10:6))<.01,
                "unselected glass row hover keeps its own highlight aligned with the capsule inset");
            NoCompetingBack("previous selection hover");
            window.MouseDown(point,MouseButton.Left);
            Wait(()=>languageButton.Content is Control { RenderTransform:ScaleTransform value } && value.ScaleX<1,"pressed feedback reaches its compressed state");
            require(languageButton.Content is Control { RenderTransform:ScaleTransform press } && press.ScaleX<1,"glass menu press compresses its content");
            NoCompetingBack("press");
            window.MouseUp(point,MouseButton.Left);
            double maxHeight=Lens(false).Marker.Height; bool leftRow=false;
            for (int step=0;step<26;step++)
            {
                Pump(24);
                maxHeight=Math.Max(maxHeight,Lens(false).Marker.Height);
                leftRow|=Lens(false).Marker!=sideFrom;
                NoCompetingBack($"glide/release frame {step}");
            }
            require(leftRow && maxHeight>sideFrom.Height,"sidebar capsule stretches during its glide");
            Capture("side-flight");
            Settle(); Aligned(false,"NavigationItem_language");
            window.MouseMove(new Point(500,400)); Pump(220);
            NoCompetingBack("settled after pointer leave");
            window.MouseMove(point); Pump(220);
            NoCompetingBack("re-hovering selected row");
            require(Page().Opacity==1 && Page().RenderTransform==null && Page().IsHitTestVisible,"page returns to crisp interactive resting state");
            Capture("settled");
            window.OpenPage("system"); Pump(20); window.OpenPage("appearance"); Pump(20); window.OpenPage("language"); Settle(); Pump(420);
            require(Named<Button>("NavigationItem_language").Classes.Contains("current") && Page().Opacity==1 && Page().IsHitTestVisible,
                "rapid reversal cancels obsolete page and menu transitions");
            Aligned(false,"NavigationItem_language");
            window.OpenPage("settings"); Pump(155); window.OpenPage("about"); Pump(20); window.OpenPage("language"); Settle(); Pump(420);
            Aligned(true,"NavigationTab_settings"); Aligned(false,"NavigationItem_language");
            require(Page().Opacity==1 && Page().RenderTransform==null,"rapid cross-group switches leave only the newest native page mounted");
            Click("BtnToggleSidebar"); Pump(300); Aligned(false,"NavigationItem_language");
            require(Lens(false).Marker.Width<72,"collapsed sidebar capsule follows the compact hit target");
            Capture("compact");
            settings.Animations=false;
            window.OpenPage("appearance"); Pump(20); Aligned(false,"NavigationItem_appearance");
            require(Page().Opacity==1 && Page().RenderTransform==null,"disabled animations switch glass pages immediately");
            settings.Animations=true; MainWindow.GlassReducedMotionFixture=()=>true;
            window.OpenPage("language"); Pump(20); Aligned(false,"NavigationItem_language");
            require(Page().Opacity==1 && Page().RenderTransform==null,"reduced motion disables spatial menu and page transitions");
            MainWindow.GlassReducedMotionFixture=()=>false;
        }
        finally
        {
            settings.Animations=false; window.Close(); Pump(); root.Delete(true);
            MainWindow.GlassReducedMotionFixture=()=>false;
        }
    }
}
