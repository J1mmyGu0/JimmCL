using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class SocialAppearanceChecks
{
    internal static void Run(Action<bool,string> require)
    {
        foreach (double scale in new[] { 1d,1.5d }) Check(scale,require);
    }

    static void Check(double scale,Action<bool,string> require)
    {
        using var fixture = new TestFriendNetwork();
        var folder = Directory.CreateTempSubdirectory("social-appearance-");
        var settings = new DesktopSettings { Root = Path.Combine(folder.FullName,"game"), Language = "en-US",
            Theme = 42, Animations = false, ShowStartupLogo = false, UpdateMode = 2 };
        Directory.CreateDirectory(settings.Root);
        File.WriteAllBytes(Path.Combine(folder.FullName,MainWindow.LauncherConsentFileName),[1]);
        File.WriteAllBytes(Path.Combine(folder.FullName,"friends-beta-notice.v1"),[1]);
        var store = new CommunityThemeStore(folder.FullName);
        store.Apply(settings,store.Save(new(MainWindow.GlassThemeExample(),[])));
        settings.WindowShape = new() { FloatingSidebar = true, CornerRadius = 22 };
        var window = new MainWindow(folder.FullName,settings);
        window.SetRenderScaling(scale);
        Window Surface() => window.FriendsWindow ?? window;
        IEnumerable<T> Visible<T>(Window? root = null) where T : Control =>
            (root ?? Surface()).GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            window.FriendsWindow?.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        void Wait(Func<bool> ready,string message)
        {
            var clock = Stopwatch.StartNew();
            do { Pump(); Thread.Sleep(4); } while (!ready() && clock.ElapsedMilliseconds < 5000);
            require(ready(),message);
        }
        void Click(string caption)
        {
            var button = Visible<Button>().First(b => b.Content as string == caption || AutomationProperties.GetName(b) == caption);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        void Reload()
        {
            typeof(MainWindow).GetMethod("ReloadSetup",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
            Pump();
        }
        Grid Body() => Visible<Grid>().Single(g => g.Name == "SocialBody");
        Border Frame() => Visible<Border>().Single(b => b.Name == "SocialWindowFrame");
        static bool Translucent(IBrush? brush) => brush is ISolidColorBrush color && color.Color.A < 255;
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } target) return;
            Pump();
            Directory.CreateDirectory(target);
            using var image = Surface().CaptureRenderedFrame() ?? throw new InvalidOperationException("Missing social appearance frame");
            using var output = File.Create(Path.Combine(target,$"social-appearance-{name}-{scale*100}.png"));
            image.Save(output,new PngBitmapEncoderOptions());
        }
        try
        {
            window.Show();
            window.OpenPage("friends");
            Wait(() => Visible<Grid>().Any(g => g.Name == "SocialBody"),"social page opens inside the glass launcher");
            require(Translucent(Body().Background),"docked social body leaves its glass material visible");
            require(Visible<Border>().Single(b => b.Name == "SocialContentClip").CornerRadius == new CornerRadius(22),
                "docked social clipping follows the selected corner radius");
            require(Visible<Border>().Where(b => b.Name == "SocialGuideChoice").Any() &&
                Visible<Border>().Where(b => b.Name == "SocialGuideChoice").All(b => Translucent(b.Background)),
                "social guide choices use translucent inner panels");
            Capture("docked-glass");
            Click("Pop out");
            Wait(() => window.FriendsWindow?.IsVisible == true,"social page detaches into a companion window");
            var popup = window.FriendsWindow!;
            popup.SetRenderScaling(scale);
            Pump();
            require(popup.Classes.Contains("liquid") && Frame().CornerRadius == new CornerRadius(22) &&
                popup.TransparencyLevelHint.Contains(WindowTransparencyLevel.AcrylicBlur),
                "detached social receives glass chrome and the selected window radius");
            require(Translucent(Body().Background) && popup.GetVisualDescendants().All(v => v.BackdropEffect == null),
                "detached social keeps glass visible without per-panel background blurs");
            Click("Invite friends");
            Wait(() => Visible<TextBox>().Any(b => b.Name == "FriendNickname"),"social guide remains interactive in the detached glass window");
            Visible<TextBox>().Single(b => b.Name == "FriendNickname").Text = "LocalAppearanceDraft";
            require(Visible<Border>().Where(b => b.Name == "SocialInnerCard").Any() &&
                Visible<Border>().Where(b => b.Name == "SocialInnerCard").All(b => Translucent(b.Background)),
                "profile and connection panels adopt the glass material");
            require(Visible<Border>().Where(b => b.Name == "SocialFooter").Any() &&
                Visible<Border>().Where(b => b.Name == "SocialFooter").All(b => Translucent(b.Background)),
                "social action footers retain their divider without an opaque white strip");
            Capture("detached-glass");

            settings.CommunityTheme = null;
            settings.CommunityThemeId = "";
            settings.WindowShape = new() { FloatingSidebar = false, CornerRadius = 8 };
            Reload();
            require(window.FriendsWindow == popup && popup.IsVisible && !popup.Classes.Contains("liquid") &&
                Frame().CornerRadius == new CornerRadius(8),"live solid/normal switch keeps the same detached window and updates its shape");
            require(Body().Background is ISolidColorBrush { Color.A: 255 } &&
                Visible<Border>().Where(b => b.Name == "SocialInnerCard").All(b => b.Background is ISolidColorBrush { Color.A: 255 }),
                "solid mode restores opaque social surfaces");
            require(Visible<TextBox>().Single(b => b.Name == "FriendNickname").Text == "LocalAppearanceDraft",
                "live appearance switching preserves the local guide draft");
            Capture("detached-solid");

            store.Apply(settings,store.Save(new(MainWindow.GlassThemeExample(),[])));
            settings.WindowShape = new() { FloatingSidebar = true, CornerRadius = 26 };
            Reload();
            require(window.FriendsWindow == popup && popup.Classes.Contains("liquid") &&
                Frame().CornerRadius == new CornerRadius(26) && Translucent(Body().Background),
                "live glass/floating switch restores the same companion's glass and new radius");
            Click("Dock in launcher");
            Wait(() => window.FriendsWindow == null,"social glass companion docks back into the launcher");
            require(Translucent(Body().Background) && Visible<Border>().Single(b => b.Name == "SocialContentClip").CornerRadius == new CornerRadius(26),
                "docking retains glass and current corner geometry");
            require(Visible<TextBox>().Single(b => b.Name == "FriendNickname").Text == "LocalAppearanceDraft",
                "docking keeps the same unsent local guide draft");
            Capture("redocked-glass");
        }
        finally { window.FriendsWindow?.Close(); window.Close(); Dispatcher.UIThread.RunJobs(); folder.Delete(true); }
    }
}
