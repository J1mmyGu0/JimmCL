using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Social;
using JimmCL.Desktop.Themes;

internal static class SocialHeaderChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> require)
    {
        // Only the Windows vault is scoped entirely to the temporary profile.
        if (!OperatingSystem.IsWindows()) return;
        Check(true,require);
        Check(false,require);
    }

    static void Check(bool liquid,Action<bool,string> require)
    {
        using var network = new TestFriendNetwork();
        var folder = Directory.CreateTempSubdirectory("social-header-");
        const double scale = 1.5;
        var glass = liquid ? MainWindow.BuiltInAppearance(glass:true,rounded:true) : null;
        string groupName = liquid ? "积木工坊" : "积木工坊多人冒险与红石建筑爱好者交流小组";
        var settings = new DesktopSettings
        {
            Root = Path.Combine(folder.FullName,"game"), Language = "zh-CN", Theme = 42,
            Animations = liquid, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false,
            UpdateSnapshot = false, CommunityTheme = glass, WindowShape = glass?.WindowShape ?? new(), HomeCards = []
        };
        Directory.CreateDirectory(settings.Root);
        File.WriteAllBytes(Path.Combine(folder.FullName,MainWindow.LauncherConsentFileName),[1]);
        File.WriteAllBytes(Path.Combine(folder.FullName,"friends-beta-notice.v1"),[1]);
        var window = new MainWindow(folder.FullName,settings,new Offline());
        Window Surface() => window.FriendsWindow ?? window;
        IEnumerable<T> Visible<T>() where T : Control => Surface().GetVisualDescendants().OfType<T>()
            .Where(c => c.IsEffectivelyVisible);
        Button? Find(string name) => Visible<Button>().SingleOrDefault(b => AutomationProperties.GetName(b) == name);
        void Click(string name) => (Find(name) ?? throw new InvalidOperationException(name))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            window.FriendsWindow?.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        void Wait(Func<bool> ready,string reason)
        {
            var clock = Stopwatch.StartNew();
            do { Pump(); Thread.Sleep(5); } while (!ready() && clock.ElapsedMilliseconds < 6000);
            require(ready(),reason);
        }
        Grid Header() => Visible<Grid>().Single(g => g.Name == "SocialHeader");
        double CheckEdge(string stage,bool capture = false)
        {
            Pump();
            var header = Header();
            var rim = Visible<GlassRim>().Single(r => r.Name == "GlassWindowRim");
            var bottom = header.TranslatePoint(new Point(0,header.Bounds.Height),rim)!.Value.Y;
            require(header.Background is LinearGradientBrush && header.Bounds.Width > 0 &&
                Math.Abs(header.Bounds.Width - rim.Bounds.Width) < 1 && bottom > 0 && bottom < rim.Bounds.Height &&
                Math.Abs(rim.HeaderHeight - bottom) * scale < .51,
                $"social glass {stage}: side highlights start at {rim.HeaderHeight:F2}, header ends at {bottom:F2} DIP");
            if (capture) Capture(stage);
            return header.Bounds.Height;
        }
        void Capture(string stage)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is { Length: > 0 } target)
            {
                Directory.CreateDirectory(target);
                using var image = Surface().CaptureRenderedFrame() ?? throw new InvalidOperationException("Missing social header frame");
                using var stream = File.Create(Path.Combine(target,$"social-header-{stage}-150.png"));
                image.Save(stream,new PngBitmapEncoderOptions());
            }
        }
        void CheckPicker(Window popup)
        {
            popup.Width = popup.MinWidth;
            var picker = Find("我的群组")!;
            Wait(() => Math.Abs(popup.ClientSize.Width - popup.MinWidth) < 1 && picker.Opacity == 1 &&
                picker.RenderTransform?.Value.IsIdentity != false,"group picker settles at minimum width");
            var title = Visible<TextBlock>().Single(t => t.Name == "CurrentNetworkName");
            var count = Visible<TextBlock>().Single(t => t.Name == "NetworkMemberCount");
            var link = Visible<TextBlock>().Single(t => t.Text == "我的群组");
            var face = picker.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
            var point = picker.TranslatePoint(new Point(picker.Bounds.Width/2,picker.Bounds.Height/2),popup)!.Value;
            popup.MouseMove(point);
            Wait(() => picker.IsPointerOver && picker.Background is ISolidColorBrush { Color.A: > 0 and < 100 } fill &&
                face.Background is ISolidColorBrush shown && shown.Color == fill.Color,
                "the rendered group picker hover stays translucent");
            bool Inset(TextBlock text)
            {
                var p = text.TranslatePoint(default,picker)!.Value;
                return p.X >= 7 && p.Y >= 3 && p.X + text.Bounds.Width <= picker.Bounds.Width - 7 &&
                    p.Y + text.Bounds.Height <= picker.Bounds.Height - 3;
            }
            require(Inset(title) && Inset(link) && Inset(count) && face.CornerRadius.TopLeft <= 8 &&
                count.Text == "3 位成员" && !count.TextLayout.TextLines.Any(line => line.HasCollapsed) &&
                ToolTip.GetTip(title) as string == title.Text && title.Text!.StartsWith(groupName,StringComparison.Ordinal) &&
                (liquid || title.TextLayout.TextLines.Any(line => line.HasCollapsed)),
                "group picker keeps the full count and both lines clear of rounded edges, with a tooltip for long names");
            Capture(liquid ? "group-hover-glass" : "group-hover-normal");
            popup.MouseDown(point,MouseButton.Left);
            popup.MouseUp(point,MouseButton.Left);
            popup.MouseMove(new Point(2,2));
            Wait(() => Find(groupName) != null,"clicking the group picker opens My groups");
            Click("返回");
            Wait(() => Find("我的群组") != null,"return from the group picker");
        }
        try
        {
            var peer = new FriendCode(new string('A',64),"松果",1,"26.1.2.2");
            var other = new FriendCode(new string('B',64),"云杉",4,"26.1.2.3");
            using (var context = new DesktopContext(window,folder.FullName,settings,new Offline()))
            using (var store = SocialStorage.OpenAsync(context).GetAwaiter().GetResult())
                store.Save(new SocialProfile("小方块",0,false,[new Contact(peer),new Contact(other)])
                    { Network = new(Guid.NewGuid(),groupName,peer.Pin) });
            window.SetRenderScaling(scale);
            window.Show();
            Wait(() => window.Friends.Online,"restore the isolated social profile");
            window.OpenPage("friends");
            Wait(() => Find("独立窗口") != null,"social list opens in the launcher");
            Click("独立窗口");
            Wait(() => window.FriendsWindow?.IsVisible == true,"open the detached social window");
            var popup = window.FriendsWindow!;
            popup.SetRenderScaling(scale);
            var root = (Grid)popup.Content!;
            Wait(() => root.RenderTransform == null && root.Opacity == 1,"finish companion entrance");
            require(popup.Classes.Contains("liquid") == liquid && popup.RenderScaling == scale &&
                Find(peer.Name) != null,"Chinese social list in a 150% companion window");
            if (!liquid) { CheckPicker(popup); return; }
            var list = Header();
            double plain = CheckEdge("plain",true);
            bool Pinned() => Header().GetVisualDescendants().OfType<Button>().Any(b =>
                b.IsEffectivelyVisible && AutomationProperties.GetName(b) == peer.Name);
            window.Friends.SetPinned(peer.Pin,true);
            Wait(Pinned,"pinning adds a tile to the same header");
            double pinned = CheckEdge("pinned",true);
            require(Header() == list && pinned > plain + 50,"adding a tile grows the existing blue region");
            window.Friends.SetPinned(other.Pin,true);
            Wait(() => Header().GetVisualDescendants().OfType<Button>().Count(b => b.IsEffectivelyVisible &&
                AutomationProperties.GetName(b) is "松果" or "云杉") == 2,"two pinned contacts share the blue area");
            require(CheckEdge("paired",true) >= pinned - 1,"multiple pins keep the full header");
            window.Friends.SetPinned(other.Pin,false);
            double width = list.Bounds.Width, height = popup.ClientSize.Height;
            popup.Width += 100;
            popup.Height -= 90;
            Wait(() => list.Bounds.Width > width + 80 && popup.ClientSize.Height < height - 70,"resize the companion");
            require(CheckEdge("resized",true) > plain,"resizing preserves the pinned header");

            Click("网络设置");
            Wait(() => Visible<TextBox>().Any(b => b.Name == "FriendNickname"),"open social settings");
            require(Header() != list && CheckEdge("settings") < plain,"settings replaces the tall list header");
            Click("返回");
            Wait(Pinned,"return to the pinned list");
            require(Math.Abs(CheckEdge("returned") - pinned) < 1,"the replacement list restores the expanded header");
            window.Friends.SetPinned(peer.Pin,false);
            Wait(() => !Pinned(),"remove the last pinned tile");
            require(Math.Abs(CheckEdge("unpinned") - plain) < 1,"unpinning restores the normal glass edge");
            CheckPicker(popup);

            bool faded = false;
            root.PropertyChanged += (_,e) =>
            {
                if (e.Property == Visual.OpacityProperty && popup.IsVisible && root.Opacity is > 0 and < 1) faded = true;
            };
            Click("回到启动器");
            Wait(() => window.FriendsWindow == null,"dock closes the social window");
            Wait(() => Find("独立窗口") != null,"dock restores the social list");
            require(faded && root.Opacity == 0 && !popup.IsVisible,"docking fades the companion before closing it");
        }
        finally
        {
            settings.Animations = false;
            window.FriendsWindow?.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            folder.Delete(true);
        }
    }
}
