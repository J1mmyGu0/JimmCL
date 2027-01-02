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
        public readonly CompactLoginPicker Modes;
        public readonly Border Profile = new() { VerticalAlignment = VerticalAlignment.Center };
        public readonly StackPanel Actions = new() { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };

        public CompactLaunch(MainWindow owner,Grid original,Border profile,Action<bool> choose,Action chooseProvider,bool allowProvider)
        {
            Modes = new CompactLoginPicker(owner,choose,chooseProvider,allowProvider);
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
        }
    }

    // The rail has one stable hit target. The choices live in the window
    // overlay so opening them never resizes the rail or shifts the profile.
    sealed class CompactLoginPicker : Grid
    {
        readonly LoginStrip choices;
        readonly Popup popup;
        readonly Button trigger;
        readonly PathIcon icon = Glyph("RadioLoginType5",18);
        readonly GlassTrack reveal = new();

        public CompactLoginPicker(MainWindow owner,Action<bool> choose,Action chooseProvider,bool allowProvider)
        {
            Width = 37;
            Height = 34;
            HorizontalAlignment = HorizontalAlignment.Center;
            var anchor = new Grid();
            var glass = owner.GlassNavigation ? new GlassMenuPresenter(owner,anchor,false,login:true) : null;
            var entry = owner.CreateTab("CompactLoginMode","",icon,glass,null,onPanel:true,compact:true);
            trigger = entry.Button;
            anchor.Children.Add(trigger);
            Children.Add(glass ?? (Control)anchor);
            entry.Select(true,false);
            choices = new LoginStrip(owner,compact:true,allowProvider:allowProvider);
            var offset = new TranslateTransform();
            var tray = new Border
            {
                Name = "CompactLoginMenu", Child = choices, Padding = new Thickness(5),
                Background = Ink(owner.GlassNavigation ? "#F9DFE9FA" : "#FFFFFF"),
                BorderBrush = Ink(owner.GlassNavigation ? "#E8FFFFFF" : "#D1DDF1"), BorderThickness = new Thickness(1),
                BoxShadow = BoxShadows.Parse("0 2 7 0 #350D2450"),
                CornerRadius = new CornerRadius(owner.RoundedLayout ? 22 * owner.NavigationRoundScale : 8),
                RenderTransform = offset
            };
            popup = new Popup
            {
                PlacementTarget = trigger, Placement = PlacementMode.Right,
                HorizontalOffset = (CompactSidebarWidth - Width) / 2 + 6,
                IsLightDismissEnabled = true, ShouldUseOverlayLayer = true, Child = tray
            };
            Children.Add(popup);
            choices.Bind(value => { Close(); choose(value); },() => { Close(); chooseProvider(); });
            trigger.Click += (_,_) =>
            {
                if (LaunchPolicy.OnlineOnly) return;
                if (popup.IsOpen) { Close(); return; }
                choices.CenterSelected();
                popup.Open();
            };
            popup.Opened += (_,_) =>
            {
                ToolTip.SetIsOpen(trigger,false);
                ToolTip.SetTip(trigger,null);
                choices.Selected.Focus();
                reveal.Run(tray,owner.TabMotion,150,ms =>
                {
                    double t = TabSlideEase.Ease(ms/150);
                    tray.Opacity = t;
                    offset.X = -8*(1-t);
                });
            };
            popup.Closed += (_,_) =>
            {
                ToolTip.SetTip(trigger,AutomationProperties.GetName(trigger));
                if (trigger.IsAttachedToVisualTree() && trigger.IsEffectivelyVisible && trigger.IsEffectivelyEnabled)
                    trigger.Focus();
            };
            KeyboardNavigation.SetTabNavigation(tray,KeyboardNavigationMode.Cycle);
            tray.KeyDown += (_,e) =>
            {
                if (e.Key == Key.Escape) Close();
                else if (e.Key is Key.Left or Key.Right && e.KeyModifiers == KeyModifiers.None)
                {
                    var buttons = choices.Buttons.ToArray();
                    int i = Array.FindIndex(buttons,b => b.IsKeyboardFocusWithin);
                    int step = e.Key == Key.Left ? -1 : 1;
                    buttons[(i+step+buttons.Length)%buttons.Length].Focus(NavigationMethod.Directional);
                }
                else return;
                e.Handled = true;
            };
            DetachedFromVisualTree += (_,_) => Close();
            trigger.PropertyChanged += (_,e) =>
            {
                if (e.Property == IsEffectivelyEnabledProperty && !trigger.IsEffectivelyEnabled) Close();
            };
        }

        public void Close() { if (popup.IsOpen) popup.Close(); }

        public void Select(bool online,bool provider)
        {
            choices.Select(online,provider,false);
            IsVisible = choices.IsVisible;
            if (!IsVisible) { Close(); return; }
            icon.Data = Geometry.Parse(shapes[provider ? "ServerLogo" : online ? "RadioLoginType5" : "RadioLoginType0"]);
            var caption = AutomationProperties.GetName(choices.Selected);
            AutomationProperties.SetName(trigger,caption);
            if (!popup.IsOpen) ToolTip.SetTip(trigger,caption);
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
            button.Classes.Add("compactVersion");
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
        ToolTip.SetTip(play,VersionTooltip(command + Environment.NewLine + caption));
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
