using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using JimmCL.Desktop.Motion;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

// PageInstance/MyLocalModItem.xaml(.vb) geometry and animation tracks, with
// PCL-CE Views/Pages/Instance/MyLocalModItem.axaml's layered background/check.
internal sealed class LocalModRow : Grid
{
    internal const double RowHeight = 44;
    private static readonly FluentEaseOut Out = new();
    private static readonly FluentEaseOut Rise = new(EasePower.Weak);
    private static readonly BackEaseWithPowerOut Bounce = new(EasePower.Weak);
    private static readonly FluentEaseIn Fall = new(EasePower.Weak);
    private readonly ScaleTransform scale = new(.8, .8);
    private readonly Border back = new()
    {
        Name = "RectBack", CornerRadius = new(3), IsHitTestVisible = false, Opacity = 0,
        RenderTransformOrigin = RelativePoint.Center
    };
    private readonly Border mark = new()
    {
        Name = "RectCheck", Width = 5, Height = 0, Opacity = 0, Margin = new(-3, 0, 0, 0),
        CornerRadius = new(2), HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false, IsHitTestVisible = false
    };
    private readonly StackPanel actions = new()
    {
        Name = "ButtonStack", Opacity = 0, IsHitTestVisible = false, Margin = new(0, 0, 5, 0),
        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Grid content = new()
    {
        ColumnDefinitions = new("6,34,7,*,4"), RowDefinitions = new("*,17,18,*"),
        Height = RowHeight, IsHitTestVisible = false
    };
    private readonly TextBlock title;
    private readonly Button body;
    private readonly LocalMod item;
    private int selectionTrack, hoverTrack;
    private bool hovered, pressed;
    internal bool Selected => item.Selected;
    private bool Motion => !this.TryFindResource("JimmMotion", out var value) || value is not false;
    private IBrush Ink(string key) => this.TryFindResource(key, out var value) && value is IBrush brush ? brush : D.Ink;

    internal LocalModRow(LocalMod item, Func<string, string, string, string> t, Action toggle,
        Action details, Action location, Action<ModAction> change, bool fileFirst = false)
    {
        this.item = item;
        Height = RowHeight;
        back.RenderTransform = scale;
        var image = D.Icon("Icons/NoIcon",34);
        image.Name = "ImgModIcon";
        var placeholder = image.Source;
        var logo = new Border
        {
            Name = "PathLogo", Width = 34, Height = 34, CornerRadius = new(6), ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center, Child = image
        };
        CancellationTokenSource? iconRequest = null;
        Bitmap? displayed = null;
        async Task ShowIcon()
        {
            using var request = new CancellationTokenSource();
            iconRequest = request;
            try
            {
                var png = await item.ReadIconAsync(request.Token);
                if (png == null || iconRequest != request) return;
                using var input = new MemoryStream(png,false);
                displayed = new Bitmap(input);
                image.Source = displayed;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
            {
                // Keep the default image if the platform cannot decode this thumbnail.
            }
            finally { if (iconRequest == request) iconRequest = null; }
        }
        Add(logo, 1, 1, 2);
        if (!item.Enabled)
        {
            var badge = D.Icon("Icons/Disabled", 20);
            badge.Name = "ImgState";
            badge.HorizontalAlignment = HorizontalAlignment.Right;
            badge.VerticalAlignment = VerticalAlignment.Bottom;
            badge.Margin = new(0, 0, -5, -3);
            Add(badge, 1, 1, 2);
        }
        title = D.Caption(fileFirst ? Path.GetFileNameWithoutExtension(item.ActiveName) : item.Title, 14);
        title.Name = "LabTitle";
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Bottom;
        title.UseLayoutRounding = false;
        if (!item.Enabled) title.TextDecorations = TextDecorations.Strikethrough;
        var sub = D.Caption("  |  " + item.Version, 12);
        sub.Name = "LabSubtitle";
        sub.Classes.Add("versionNote");
        sub.VerticalAlignment = VerticalAlignment.Bottom;
        sub.IsVisible = item.Version.Length > 0;
        var heading = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(title, Dock.Left);
        heading.Children.Add(title);
        heading.Children.Add(sub);
        Add(heading, 3, 1);
        var file = fileFirst ? item.Title : Path.GetFileNameWithoutExtension(item.ActiveName);
        if (!string.IsNullOrWhiteSpace(item.Description))
            file += ": " + item.Description.ReplaceLineEndings("");
        var info = D.Caption(file, 12, true);
        info.Name = "LabInfo";
        info.VerticalAlignment = VerticalAlignment.Bottom;
        info.Margin = new(0, 0, 3, 1);
        Add(info, 3, 2);
        body = D.Surface(content, toggle);
        body.Name = "ModEntry";
        body.Background = Brushes.Transparent;
        body.Height = 44;
        AutomationProperties.SetName(body, item.Title + " " + item.Version);
        ToolTip.SetTip(body, item.Name);
        body.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right) return;
            e.Handled = true;
            details();
        };
        Children.Add(back);
        Children.Add(body);
        Children.Add(mark);
        Children.Add(actions);
        if (item.Update is { } update)
        {
            var updateButton = Icon(t("更新", "Update", "更新") + " · " + update.Version,
                ModGlyphs.Update, () => change(ModAction.Update));
            updateButton.Name = "BtnUpdate";
            updateButton.Opacity = .4;
            updateButton.Width = updateButton.Height = 21;
            updateButton.VerticalAlignment = VerticalAlignment.Top;
            updateButton.HorizontalAlignment = HorizontalAlignment.Left;
            heading.SizeChanged += (_, _) => PlaceUpdate();
            title.SizeChanged += (_, _) => PlaceUpdate();
            void PlaceUpdate()
            {
                double width = Math.Min(heading.Bounds.Width - 21, title.Bounds.Width + sub.DesiredSize.Width);
                updateButton.Margin = new(47 + Math.Max(0, width), 2.9, 0, 0);
            }
            Children.Add(updateButton);
        }
        void Add(Control control, int column, int row, int span = 1)
        {
            SetColumn(control, column);
            SetRow(control, row);
            SetRowSpan(control, span);
            content.Children.Add(control);
        }

        void RefreshPointer()
        {
            bool over = IsPointerOver || IsKeyboardFocusWithin && !body.IsFocused;
            if (over == hovered && pressed == body.IsPressed) return;
            hovered = over;
            pressed = body.IsPressed;
            if (over && actions.Children.Count == 0)
            {
                actions.Children.Add(Icon(t("详情", "Details", "詳情"), ModGlyphs.Info, details));
                actions.Children.Add(Icon(t("打开文件位置", "Open file location", "開啟檔案位置"), ModGlyphs.Open, location, 1.05));
                var action = item.Enabled ? ModAction.Disable : ModAction.Enable;
                actions.Children.Add(Icon(item.Enabled ? t("禁用", "Disable", "停用") : t("启用", "Enable", "啟用"),
                    ModSelection.Logo(action).Path, () => change(action)));
                actions.Children.Add(Icon(t("删除", "Delete", "刪除"), ModSelection.Logo(ModAction.Remove).Path,
                    () => change(ModAction.Remove)));
            }
            Paint(true);
        }
        PointerEntered += (_, _) => RefreshPointer();
        PointerExited += (_, _) => RefreshPointer();
        PropertyChanged += (_, e) => { if (e.Property == IsKeyboardFocusWithinProperty) RefreshPointer(); };
        body.PropertyChanged += (_, e) => { if (e.Property == Button.IsPressedProperty) RefreshPointer(); };
        AttachedToVisualTree += (_, _) =>
        {
            back.BorderThickness = new(1 / (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
            back.BorderBrush = Ink("ColorBrush6");
            mark.Background = Ink("ColorBrush3");
            SetSelected(item.Selected, false);
            if (item.IconEntries.Length > 0) _ = ShowIcon();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            hoverTrack++; selectionTrack++; hovered = pressed = false;
            iconRequest?.Cancel();
            iconRequest = null;
            image.Source = placeholder;
            displayed?.Dispose();
            displayed = null;
        };
    }

    private static Button Icon(string tip, string path, Action click, double scale = 1)
    {
        var glyph = new PathIcon { Data = Geometry.Parse(path), Width = 16 * scale, Height = 16 * scale };
        var button = D.Surface(glyph, click);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Width = button.Height = 25;
        button.CornerRadius = new(12.5);
        ToolTip.SetTip(button, tip);
        AutomationProperties.SetName(button, tip);
        return button;
    }

    internal void SetSelected(bool selected, bool animate = true)
    {
        if (animate && Selected == selected) return;
        item.Selected = selected;
        bool motion = animate && Motion;
        int ticket = ++selectionTrack;
        title.Transitions = motion ? [new BrushTransition
        {
            Property = TextBlock.ForegroundProperty, Duration = TimeSpan.FromMilliseconds(selected ? 200 : 120)
        }] : null;
        title.Foreground = item.Enabled ? Ink(selected ? "ColorBrush2" : "ColorBrush1")
            : selected ? Ink("ColorBrush5") : D.Grey;
        Paint(motion);
        double h = mark.Height, opacity = mark.Opacity;
        Animate(motion, selected ? 300 : 120, () => ticket == selectionTrack, ms =>
        {
            mark.Height = selected
                ? h + (32 - h) * (.4 * Rise.Ease(Progress(ms, 200)) + .6 * Bounce.Ease(Progress(ms, 300)))
                : h * (1 - Fall.Ease(Progress(ms, 120)));
            mark.Opacity = selected ? opacity + (1 - opacity) * Progress(ms, 30)
                : opacity * (1 - Progress(ms - 40, 70));
        });
    }

    private void Paint(bool animate)
    {
        int ticket = ++hoverTrack;
        bool visible = hovered || Selected;
        double duration = hovered ? 120 : 180;
        double alpha = back.Opacity, size = scale.ScaleX, buttons = actions.Opacity;
        double padding = content.ColumnDefinitions[4].Width.Value;
        double target = visible && !pressed ? 1 : .996;
        back.Transitions = animate && Motion ? [new BrushTransition
        {
            Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(duration)
        }] : null;
        back.Background = Ink(pressed ? "ColorBrush6" : "ColorBrushBg1");
        actions.IsHitTestVisible = hovered && !pressed;
        Animate(animate && Motion, visible ? duration * 1.2 : duration, () => ticket == hoverTrack, ms =>
        {
            double t = Progress(ms, duration);
            back.Opacity = visible ? alpha + (1 - alpha) * Out.Ease(t) : alpha * (1 - t);
            scale.ScaleX = scale.ScaleY = !visible && t >= 1 ? .8 :
                size + (target - size) * Out.Ease(visible ? Progress(ms, duration * 1.2) : t);
            actions.Opacity = hovered ? buttons + (1 - buttons) * Progress(t - .3, .7)
                : buttons * (1 - Progress(t, .4));
            content.ColumnDefinitions[4].Width = new GridLength(hovered
                ? padding + (105 - padding) * Progress(t - .7, .3) : padding + (4 - padding) * Progress(t, .4));
        });
    }

    private static double Progress(double value, double duration) => Math.Clamp(value / duration, 0, 1);
    private void Animate(bool enabled, double duration, Func<bool> current, Action<double> draw)
    {
        if (!enabled || TopLevel.GetTopLevel(this) is not { } clock)
        {
            draw(duration);
            return;
        }
        long start = Stopwatch.GetTimestamp();
        clock.RequestAnimationFrame(Frame);
        void Frame(TimeSpan _)
        {
            if (!current()) return;
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            draw(Math.Min(duration, elapsed));
            if (elapsed < duration) clock.RequestAnimationFrame(Frame);
        }
    }
}
