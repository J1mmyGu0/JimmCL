using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal static class CompactLaunchChecks
{
    public static void Run(MainWindow w,double scale,bool motion,Action<string> capture,Action<int> pump,
        Action<Button> click,Action<bool,string> require)
    {
        IEnumerable<T> Visible<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(v => v.IsEffectivelyVisible);
        Button ButtonNamed(string name) => Visible<Button>().Single(b => b.Name == name);
        void Wait(Func<bool> ready,string reason)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 3500) pump(8);
            require(ready(),$"Compact home {scale}x: {reason}");
        }
        void Settle() => pump(motion ? 340 : 40);
        void Toggle() { click(ButtonNamed("BtnToggleSidebar")); Settle(); }

        var left = Visible<Border>().Single(b => b.Name == "PanLaunchLeft");
        var input = (Grid)left.Child!;
        var home = left.FindAncestorOfType<MainWindow.SplitPage>()!;
        var compact = (Grid)home.CompactLeft!;
        var dashboard = home.Right;
        bool LoginOpen() => Visible<Border>().Any(b => b.Name == "CompactLoginMenu");
        bool IsChoice(Button b) => b.Name is "CompactMicrosoft" or "CompactOffline" or "CompactProvider";
        void ClosedLogin(string label)
        {
            Wait(() => !LoginOpen() && !Visible<Button>().Any(IsChoice),"sign-in choices close");
            var mode = ButtonNamed("CompactLoginMode");
            require(mode.Classes.Contains("current") && AutomationProperties.GetName(mode) == label &&
                mode.Content is Control && compact.IsEffectivelyVisible,"single compact mode reflects " + label);
        }
        Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),w)!.Value;
        void OpenLogin(string selected,bool keyboard = false)
        {
            var mode = ButtonNamed("CompactLoginMode");
            if (keyboard)
            {
                require(mode.IsFocused,"keyboard opens the focused compact sign-in button");
                Press(PhysicalKey.Enter);
            }
            else click(mode);
            Wait(() => LoginOpen() && Visible<Button>().Count(IsChoice) == 3,"open the three compact sign-in choices");
            pump(motion ? 250 : 35);
            var menu = Visible<Border>().Single(b => b.Name == "CompactLoginMenu");
            var choices = menu.GetVisualDescendants().OfType<Button>().Where(IsChoice).OrderBy(b => Center(b).X).ToArray();
            var start = menu.TranslatePoint(default,w)!.Value;
            var edge = mode.TranslatePoint(new Point(mode.Bounds.Width,mode.Bounds.Height/2),w)!.Value;
            require(Math.Abs(compact.Bounds.Width-72) < 1 && home.Right == dashboard &&
                start.X >= edge.X - 1 && start.X + menu.Bounds.Width <= w.Bounds.Width &&
                start.Y >= 0 && start.Y + menu.Bounds.Height <= w.Bounds.Height &&
                Math.Abs(Center(menu).Y - edge.Y) < mode.Bounds.Height/2,"sign-in popup fits to the right of the rail");
            require(choices.Length == 3 && choices.All(b => b.Content is Control && b.IsEffectivelyEnabled &&
                    Math.Abs(Center(b).Y-Center(menu).Y) < 2) &&
                choices.Zip(choices.Skip(1),(a,b) => Center(b).X-Center(a).X >= (a.Bounds.Width+b.Bounds.Width)/2-1).All(x => x),
                "three non-overlapping horizontal sign-in icons");
            require(choices[1].Name == selected && choices[1].IsFocused &&
                choices.Single(b => b.Classes.Contains("current")) == choices[1],
                "the active sign-in choice is centered, selected and focused");
        }
        void SelectLogin(string from,string to,string label)
        {
            OpenLogin(from);
            click(ButtonNamed(to));
            Settle();
            ClosedLogin(label);
        }
        Toggle();
        require(!left.IsEffectivelyVisible && compact.IsEffectivelyVisible && Math.Abs(compact.Bounds.Width-72) < 1 &&
            home.Right == dashboard && dashboard!.IsAttachedToVisualTree(),"collapse preserves dashboard and login controls");
        var play = ButtonNamed("CompactLaunchGame");
        var folder = ButtonNamed("CompactVersions");
        var setup = ButtonNamed("CompactVersionSettings");
        require(new[]{play,folder,setup}.All(b => b.Bounds.Width == 44 && b.Bounds.Height == 44 &&
            ToolTip.GetTip(b) != null && ToolTip.GetPlacement(b) == PlacementMode.Right &&
            AutomationProperties.GetName(b) != null),"compact launch and version actions");
        ClosedLogin("正版");
        require(new[]{ folder,setup }.All(b => b.BorderBrush is Avalonia.Media.ISolidColorBrush ink &&
            ink.Color == Avalonia.Media.Color.Parse("#89929F") && b.BorderThickness == new Thickness(1)) &&
            play.Classes.Contains("primary"),"gray secondary outlines and blue play button");
        var account = ButtonNamed("CompactAccountOptions");
        bool TrayOpen() => Visible<Border>().Any(b => b.Name == "CompactAccountTray");
        void Press(PhysicalKey key)
        {
            w.KeyPressQwerty(key,RawInputModifiers.None);
            w.KeyReleaseQwerty(key,RawInputModifiers.None);
            pump(25);
        }
        click(account);
        Wait(TrayOpen,"signed-in account tray opens");
        Settle();
        var tray = Visible<Border>().Single(b => b.Name == "CompactAccountTray");
        var actions = tray.GetVisualDescendants().OfType<Button>().ToArray();
        require(account.ContextMenu == null && tray.Child is StackPanel { Orientation: Orientation.Horizontal } &&
            actions.Select(AutomationProperties.GetName).SequenceEqual(new[] { "衣柜","修改信息","切换账号" }) &&
            actions.All(b => b.Content is Control && ToolTip.GetTip(b) != null),"three compact profile icons in order");
        var origin = tray.TranslatePoint(default,w)!.Value;
        var anchor = account.TranslatePoint(new Point(account.Bounds.Width,account.Bounds.Height/2),w)!.Value;
        require(origin.X > anchor.X && origin.X - anchor.X <= 12 &&
            Math.Abs(origin.Y + tray.Bounds.Height/2 - anchor.Y) < 2 &&
            origin.X + tray.Bounds.Width < w.Bounds.Width && origin.Y + tray.Bounds.Height < w.Bounds.Height,
            "account tray fits next to the dots");
        capture("compact-account-actions");
        require(actions[0].IsFocused,"account tray focuses wardrobe");
        Press(PhysicalKey.ArrowRight);
        require(actions[1].IsFocused,"keyboard reaches edit profile");
        Press(PhysicalKey.Enter);
        Wait(() => actions[1].ContextMenu?.IsOpen == true,"edit opens account links");
        require(actions[1].ContextMenu!.Items.OfType<MenuItem>().Select(i => i.Header)
            .SequenceEqual(new[] { "修改密码","修改玩家名" }),"account links stay inside edit");
        Press(PhysicalKey.Escape);
        require(TrayOpen() && !actions[1].ContextMenu!.IsOpen,"Escape dismisses just the account links");
        var wardrobe = actions[0].TranslatePoint(new Point(12,12),w)!.Value;
        w.MouseMove(wardrobe);
        w.MouseDown(wardrobe,MouseButton.Right);
        w.MouseUp(wardrobe,MouseButton.Right);
        Wait(() => actions[0].ContextMenu?.IsOpen == true,"wardrobe keeps its right-click menu");
        Press(PhysicalKey.Escape);
        Press(PhysicalKey.Escape);
        require(!TrayOpen() && account.IsFocused,"Escape dismisses the tray and restores focus");
        Press(PhysicalKey.Enter);
        Wait(TrayOpen,"keyboard opens account tray");
        var outside = account.TranslatePoint(new Point(-6,10),w)!.Value;
        w.MouseMove(outside);
        w.MouseDown(outside,MouseButton.Left);
        w.MouseUp(outside,MouseButton.Left);
        Wait(() => !TrayOpen(),"outside click dismisses the tray");
        OpenLogin("CompactMicrosoft");
        capture("compact-login-menu");
        var right = Visible<Button>().Where(IsChoice).OrderBy(b => Center(b).X).Last();
        Press(PhysicalKey.ArrowRight);
        require(right.IsFocused && ButtonNamed("CompactMicrosoft").Classes.Contains("current"),
            "arrow navigation moves focus without changing the account");
        Press(PhysicalKey.Escape);
        ClosedLogin("正版");
        OpenLogin("CompactMicrosoft",keyboard:true);
        var outsideMenu = ButtonNamed("CompactLoginMode").TranslatePoint(new Point(-6,10),w)!.Value;
        w.MouseMove(outsideMenu);
        w.MouseDown(outsideMenu,MouseButton.Left);
        w.MouseUp(outsideMenu,MouseButton.Left);
        ClosedLogin("正版");
        require(account.IsEffectivelyVisible && !TrayOpen(),"dismissing the menu keeps the Microsoft profile");
        SelectLogin("CompactMicrosoft","CompactProvider","外置登录");
        require(ButtonNamed("CompactProviderLogin").IsEffectivelyVisible,"external mode stays on the narrow rail");
        SelectLogin("CompactProvider","CompactOffline","离线");
        var portrait = ButtonNamed("CompactAvatar");
        require(portrait.GetVisualDescendants().OfType<Image>().Any(i => i.Source != null),"compact offline avatar");
        capture("home-compact");
        click(ButtonNamed("CompactAccountOptions"));
        Settle();
        var player = Visible<ComboBox>().Single(b => b.Name == "ComboName");
        require(player.IsKeyboardFocusWithin,"offline options expand and focus the name editor");
        string? previous = player.Text;
        player.Text = "Maple";
        Toggle();
        require(ToolTip.GetTip(ButtonNamed("CompactAccountOptions"))?.ToString()?.Contains("Maple") == true,
            "the compact profile follows the unsaved name");
        OpenLogin("CompactOffline");
        var microsoft = ButtonNamed("CompactMicrosoft");
        Press(Center(microsoft).X < Center(ButtonNamed("CompactOffline")).X ? PhysicalKey.ArrowLeft : PhysicalKey.ArrowRight);
        require(microsoft.IsFocused,"keyboard reaches the Microsoft choice");
        Press(PhysicalKey.Enter);
        Settle();
        ClosedLogin("正版");
        SelectLogin("CompactMicrosoft","CompactOffline","离线");
        Toggle();
        require(Visible<ComboBox>().Single(b => b.Name == "ComboName") == player && player.Text == "Maple",
            "toggling layouts and accounts preserves the live editor");
        player.Text = previous;
        Toggle();
        SelectLogin("CompactOffline","CompactMicrosoft","正版");

        // Exercise the production launch state machine, without logging in,
        // downloading files or starting a game.
        var run = w.StartFromHome(left,input,"Fabric 26.3",null,(ct,session) =>
        {
            session.Complete(LaunchStepId.Login);
            session.Start(LaunchStepId.Files);
            return Task.Delay(Timeout.Infinite,ct);
        });
        Wait(() => Visible<Button>().Any(b => b.Name == "CompactCancel" && b.IsEffectivelyEnabled) &&
            Visible<TextBlock>().Any(t => t.Name == "CompactLaunchPercent" && t.Text != "0%") &&
            !play.IsEffectivelyVisible && !LoginOpen() && !Visible<Button>().Any(b => b.Name == "CompactLoginMode"),
            "compact launch progress replaces login");
        Settle();
        capture("home-compact-progress");
        w.OpenPage("settings");
        Wait(() => Visible<ComboBox>().Any(c => c.Name == "ComboArgumentWindowType"),"leave the running game page");
        Settle();
        w.ShowHome();
        Wait(() => compact.IsEffectivelyVisible && compact.IsAttachedToVisualTree() &&
            Visible<Button>().Any(b => b.Name == "CompactCancel"),"return to the same run");
        Settle();
        click(ButtonNamed("CompactLaunchDetails"));
        Settle();
        require(Visible<Button>().Any(b => b.Name == "BtnCancel") && !input.IsVisible,"expanded launch details");
        Toggle();
        click(ButtonNamed("CompactCancel"));
        Wait(() => run.IsCompleted,"compact cancel completes");
        run.GetAwaiter().GetResult();
        require(play.IsEffectivelyVisible && !Visible<Button>().Any(b => b.Name == "CompactCancel"),
            "cancel restores the compact controls");
        ClosedLogin("正版");
        Toggle();
        require(left.Child == input && input.IsEffectivelyVisible && Visible<TextBlock>().Any(t => t.Text == "Demo"),
            "restored the original expanded Microsoft profile");
    }
}
