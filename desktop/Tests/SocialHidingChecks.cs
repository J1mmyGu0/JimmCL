using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class SocialHidingChecks
{
    public static void Run(MainWindow w, DesktopContext ctx, bool motion, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        IEnumerable<Button> Buttons() => w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible);
        CheckBox Box(string id) => Buttons().OfType<CheckBox>().Single(b => b.Name == "Hide-" + id);
        Button? Tab() => Buttons().SingleOrDefault(b => b.Classes.Contains("chrome") && AutomationProperties.GetName(b) == "社交");
        Button? Side(string name) => Buttons().SingleOrDefault(b => b.Classes.Contains("side") && AutomationProperties.GetName(b) == name);
        bool Manage() => Buttons().Any(b => b.Content as string == "管理服务器" || AutomationProperties.GetName(b) == "管理服务器");
        void Settle() => pump(motion ? 620 : 32);
        void Toggle(string id)
        {
            var box = Box(id);
            box.BringIntoView();
            pump(45);
            bool before = box.IsChecked == true;
            click(box);
            pump(45);
            require(Box(id).IsChecked == !before,"social visibility toggle " + id);
        }
        void F12(Window? target = null)
        {
            (target ?? w).KeyPressQwerty(PhysicalKey.F12,RawInputModifiers.None);
            (target ?? w).KeyReleaseQwerty(PhysicalKey.F12,RawInputModifiers.None);
            Settle();
        }

        int theme = ctx.Settings.Theme;
        Toggle("friends");
        Toggle("top-rooms");
        require(Tab() == null && w.Hidden("rooms") && w.Hidden("servers") && Box("rooms").IsChecked == false &&
            Box("servers").IsChecked == false,"hiding Social must preserve independent child settings");
        Toggle("top-rooms");
        Toggle("servers");
        click(Tab()!);
        Settle();
        require(Side("联机")?.Classes.Contains("current") == true && Side("网络") == null && Side("服务器") == null &&
            !Manage(),"only Multiplayer is visible, including its server shortcut");
        F12();
        require(Side("网络") != null && Side("服务器") != null && Manage() && ctx.Settings.HideServers &&
            ctx.Settings.HiddenPages.Contains("friends"),"F12 reveals all social pages and shortcuts without changing preferences");
        F12();
        require(Side("网络") == null && Side("服务器") == null && !Manage(),"F12 restores hidden social pages");

        w.OpenPage("appearance");
        Settle();
        Toggle("friends");
        click(Tab()!);
        Settle();
        require(Side("联机")?.Classes.Contains("current") == true && Side("网络") != null,
            "restoring the first social page preserves the selected section");
        w.OpenPage("appearance");
        Settle();
        Toggle("friends");
        Toggle("rooms");
        var saved = LocalState.Load(ctx.Data);
        require(Tab() == null && saved.HideRooms && saved.HideServers && saved.HiddenPages.Contains("friends") &&
            !saved.HiddenPages.Contains("link-settings"),"all social pages hidden, multiplayer settings remain independent");
        F12();
        require(Tab() != null && Box("friends").IsChecked == true && Box("rooms").IsChecked == true &&
            Box("servers").IsChecked == true,"temporary reveal keeps the saved check marks");

        // Simulate a returning user in the isolated profile without starting or joining a network.
        File.WriteAllText(Path.Combine(ctx.Data,"friends-beta-notice.v1"),"1");
        w.OpenPage("friends");
        Settle();
        click(Buttons().Single(b => b.Classes.Contains("friendPopOut")));
        Settle();
        var floating = w.FriendsWindow!;
        require(floating.IsVisible && Side("网络") == null && Side("联机")?.Classes.Contains("current") == true,
            "temporary Networks view can still pop out");
        F12(floating);
        require(Tab() == null && floating.IsVisible && !floating.GetVisualDescendants().OfType<Button>().Any(b =>
            b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "回到启动器") &&
            Buttons().Any(b => b.Classes.Contains("current") && AutomationProperties.GetName(b) == "启动"),
            "ending F12 with a detached window hides its dock action and returns the launcher to Play");
        floating.Close();
        Settle();
        require(w.FriendsWindow == null && Tab() == null,"closing a hidden detached page leaves the Social tab hidden");
        w.OpenPage("appearance");
        Settle();
        w.ResetPage("appearance");
        Settle();
        saved = LocalState.Load(ctx.Data);
        require(Tab() != null && !saved.HideRooms && !saved.HideServers && !saved.HiddenPages.Contains("friends") &&
            !saved.HiddenPages.Contains("top-rooms"),"resetting Personalization restores Social");
        if (ctx.Settings.Theme != theme)
        {
            click(Buttons().OfType<RadioButton>().Single(b => b.Name == "RadioLauncherTheme" + theme));
            Settle();
        }
    }
}
