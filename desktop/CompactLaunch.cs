using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.Game;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    const string FolderIconPath = "M2,7.4 V5.5 Q2,3 4.6,3 H8.3 Q9.4,3 10.1,3.9 L11.5,5.5 Q12.1,6.2 13.2,6.2 H19.2 Q22,6.2 22,9 V17.8 Q22,20.5 19.3,20.5 H4.7 Q2,20.5 2,17.8 Z M2,9.9 H22";

    // Both layouts belong to the same home page. Keep the editable controls,
    // account session and the active LaunchRun in the expanded panel.
    sealed class CompactLaunch : Grid
    {
        public readonly StackPanel Modes = new() { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        public readonly Border Profile = new() { VerticalAlignment = VerticalAlignment.Center };
        public readonly StackPanel Actions = new() { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        readonly Action<bool,bool> selectMicrosoft;
        readonly Action<bool,bool>? selectOffline;

        public CompactLaunch(MainWindow owner,Grid original,Border profile,Action<bool> choose)
        {
            RowDefinitions = new("Auto,*,Auto");
            Margin = new Thickness(0,5,0,14);
            Cell(this,Modes,0);
            Cell(this,Profile,1);
            Cell(this,Actions,2);
            Profile[!OpacityProperty] = profile[!OpacityProperty];
            this[!OpacityProperty] = original[!OpacityProperty];
            this[!IsVisibleProperty] = original[!IsVisibleProperty];
            this[!IsHitTestVisibleProperty] = original[!IsHitTestVisibleProperty];
            this[!IsEnabledProperty] = original[!IsHitTestVisibleProperty];
            var ms = owner.LoginTab("RadioLoginType5",owner.T("正版","Microsoft","正版"),16,true);
            selectMicrosoft = ms.Select;
            ms.Button.Click += (_,_) => choose(true);
            Modes.Children.Add(ms.Button);
            if (!LaunchPolicy.OnlineOnly)
            {
                var offline = owner.LoginTab("RadioLoginType0",owner.T("离线","Offline","離線"),16,true);
                selectOffline = offline.Select;
                offline.Button.Click += (_,_) => choose(false);
                Modes.Children.Add(offline.Button);
            }
        }

        public void Select(bool online,bool provider,bool animate)
        {
            Modes.IsVisible = !provider;
            selectMicrosoft(online && !provider,animate);
            selectOffline?.Invoke(!online && !provider,animate);
        }
    }

    static void CompactTip(Button button,string label)
    {
        // A cursor-relative tooltip can flip over the bottom button at high DPI.
        ToolTip.SetPlacement(button,PlacementMode.Right);
        ToolTip.SetHorizontalOffset(button,8);
        ToolTip.SetVerticalOffset(button,0);
        ToolTip.SetTip(button,label);
    }

    Button CompactAction(string id,string label,Control icon,Func<Task> action,bool primary = false)
    {
        var button = ActionButton(label,action,primary);
        button.Name = id;
        button.Content = icon;
        button.Width = button.Height = 44;
        button.CornerRadius = new CornerRadius(RoundedLayout && id != "CompactAvatar" ? 22*NavigationRoundScale : 6);
        button.Padding = default;
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        if (id is "CompactVersions" or "CompactVersionSettings")
        {
            button.BorderBrush = Ink("#89929F");
            button.BorderThickness = new Thickness(1);
        }
        else if (!primary)
        {
            button.Classes.Add("surface");
            button.BorderThickness = default;
        }
        CompactTip(button,label);
        AutomationProperties.SetName(button,label);
        return button;
    }

    void CompactGameActions(CompactLaunch compact,string command,string caption,bool available,Func<Task> launch)
    {
        var play = CompactAction("CompactLaunchGame",command,Glyph("ItemLaunch",20),launch,true);
        ToolTip.SetTip(play,command + Environment.NewLine + caption);
        compact.Actions.Children.Add(play);
        if (Hidden("version")) return;
        var icon = D.Glyph(FolderIconPath,19,16.5);
        icon.StrokeThickness = 1.8;
        icon.Stroke = D.Ink;
        compact.Actions.Children.Add(CompactAction("CompactVersions",T("版本选择","Select version","版本選擇"),
            icon,() => Navigate("instances")));
        if (available)
            compact.Actions.Children.Add(CompactAction("CompactVersionSettings",T("版本设置","Version settings","版本設定"),
                new PathIcon { Data = Geometry.Parse(InstanceIcons.Setup), Width = 19, Height = 19 },() => Navigate("instance")));
    }

    static void RevealAccountField(SplitPage view,ComboBox field)
    {
        view.SetCollapsed(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (!field.IsAttachedToVisualTree() || !field.IsEffectivelyVisible) return;
            if (field.IsEditable && field.FindDescendantOfType<TextBox>() is { } name)
            {
                name.Focus();
                name.SelectAll();
            }
            else
            {
                field.Focus();
                field.IsDropDownOpen = true;
            }
        },DispatcherPriority.Loaded);
    }

    static Image PortraitLayer(double size)
    {
        var layer = new Image { Width = size, Height = size, Stretch = Stretch.Fill,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapInterpolationMode(layer,BitmapInterpolationMode.None);
        return layer;
    }

    Button CompactAvatar(Button original,string label,Func<Task> action)
    {
        // Mirror just the decoded face and hat. The normal avatar still owns
        // texture lifetime and is the only control that resolves a profile.
        var layers = new Grid { Width = 64, Height = 64, Effect = new DropShadowEffect
            { OffsetX = 0, OffsetY = 0, BlurRadius = 10, Color = LaunchColor(2), Opacity = .2 } };
        foreach (var source in ((Grid)original.Content!).Children.OfType<Image>())
        {
            var layer = PortraitLayer(source.Width);
            layer[!Image.SourceProperty] = source[!Image.SourceProperty];
            layers.Children.Add(layer);
        }
        var face = CompactAction("CompactAvatar",label,new Viewbox { Width = 51, Height = 51, Child = layers },action);
        face.Width = face.Height = 51;
        return face;
    }

    Button CompactMore(string label)
    {
        Control Dot() => new Border { Width = 2.7, Height = 2.7, CornerRadius = new(2), Background = Blue };
        var dots = Line(3,Dot(),Dot(),Dot());
        dots.UseLayoutRounding = false;
        dots.HorizontalAlignment = HorizontalAlignment.Center;
        var more = Bare("flat",label,dots);
        more.Name = "CompactAccountOptions";
        more.Classes.Add("surface");
        more.Width = 36;
        more.Height = 23;
        more.HorizontalAlignment = HorizontalAlignment.Center;
        CompactTip(more,label);
        return more;
    }

    Control CompactAccountTray(Func<Action,Border> createTray)
    {
        string label = T("账号操作","Account options","帳號操作");
        var more = CompactMore(label);
        var popup = new Popup { PlacementTarget = more, Placement = PlacementMode.Right, HorizontalOffset = 6,
            IsLightDismissEnabled = true, ShouldUseOverlayLayer = true };
        var tray = createTray(popup.Close);
        tray.Name = "CompactAccountTray";
        tray.Margin = new Thickness(7);
        tray.BoxShadow = BoxShadows.Parse("0 1 6 0 #360D2450");
        popup.Child = tray;
        var actions = ((StackPanel)tray.Child!).Children.OfType<Button>().ToArray();
        foreach (var button in actions)
            if (button.ContextMenu is { } menu)
            {
                menu.Placement = PlacementMode.Bottom;
                menu.Closed += (_,_) => { if (popup.IsOpen) button.Focus(); };
            }
        KeyboardNavigation.SetTabNavigation(tray,KeyboardNavigationMode.Cycle);
        tray.KeyDown += (_,e) =>
        {
            if (e.Key == Key.Escape) popup.Close();
            else if (e.Key is Key.Left or Key.Right && e.KeyModifiers == KeyModifiers.None)
            {
                int index = Array.FindIndex(actions,b => b.IsKeyboardFocusWithin);
                int step = e.Key == Key.Left ? -1 : 1;
                actions[(index + step + actions.Length) % actions.Length].Focus(NavigationMethod.Directional);
            }
            else return;
            e.Handled = true;
        };
        var fade = new TweenSlot();
        more.Click += (_,_) => popup.IsOpen = !popup.IsOpen;
        popup.Opened += (_,_) =>
        {
            ToolTip.SetIsOpen(more,false);
            ToolTip.SetTip(more,null);
            actions[0].Focus();
            tray.Opacity = 0;
            Tween(tray,fade,0,1,120,0,value => tray.Opacity = value,EaseOutCubic);
        };
        popup.Closed += (_,_) =>
        {
            ToolTip.SetTip(more,label);
            if (more.IsAttachedToVisualTree() && more.IsEffectivelyVisible) more.Focus();
        };
        return new Grid { Children = { more,popup } };
    }

    Control CompactOffline(SplitPage view,ComboBox player,Button portrait)
    {
        var face = CompactAvatar(portrait,T("离线皮肤","Offline skin","離線皮膚"),() => Navigate("settings"));
        string change = T("修改玩家名","Change player name","修改玩家名稱");
        var edit = CompactMore(change);
        edit.Click += (_,_) => RevealAccountField(view,player);
        void Hint() => ToolTip.SetTip(edit,string.IsNullOrWhiteSpace(player.Text) ? change : change + Environment.NewLine + player.Text);
        player.PropertyChanged += (_,e) => { if (e.Property == ComboBox.TextProperty) Hint(); };
        Hint();
        return new StackPanel { Children = { face,edit } };
    }

    // Use the full panel's animation clock and progress value even if the
    // sidebar is collapsed or expanded halfway through starting a game.
    (Grid Layer,Action<double,string> Update) CompactLaunching(SplitPage view,Grid launching,string caption,Button abort)
    {
        var percent = new TextBlock { Name = "CompactLaunchPercent", Foreground = Blue,
            FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
        string label = T("查看启动进度","Show launch progress","查看啟動進度");
        var details = CompactAction("CompactLaunchDetails",label,Column(Glyph("ItemLaunch",20),percent),() =>
        {
            view.SetCollapsed(false);
            return Task.CompletedTask;
        });
        details.Width = 60;
        details.Height = 64;
        details.VerticalAlignment = VerticalAlignment.Center;
        var cancel = Bare("flat",T("取消","Cancel","取消"),Glyph("BtnTitleClose",15));
        cancel.Name = "CompactCancel";
        cancel.Width = cancel.Height = 44;
        cancel.HorizontalAlignment = HorizontalAlignment.Center;
        CompactTip(cancel,T("取消","Cancel","取消"));
        cancel.Click += (_,_) => operation?.Cancel();
        cancel.VerticalAlignment = VerticalAlignment.Bottom;
        cancel.Margin = new Thickness(0,0,0,20);
        var layer = new Grid { Name = "CompactLaunching", Children = { details,cancel } };
        layer[!OpacityProperty] = launching[!OpacityProperty];
        layer[!IsHitTestVisibleProperty] = launching[!IsHitTestVisibleProperty];
        layer[!IsEnabledProperty] = launching[!IsHitTestVisibleProperty];
        cancel[!IsEnabledProperty] = abort[!IsEnabledProperty];
        int previous = -1;
        string? current = null;
        void Update(double fraction,string stage)
        {
            int value = (int)(fraction * 100);
            if (previous == value && current == stage) return;
            previous = value;
            current = stage;
            percent.Text = value + "%";
            ToolTip.SetTip(details,caption + Environment.NewLine + stage + " · " + percent.Text);
        }
        return (layer,Update);
    }
}
