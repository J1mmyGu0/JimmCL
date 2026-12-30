using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Navigation;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    const int CompactSidebarWidth = 72;
    readonly HashSet<string> collapsedSidebars = [];
    SidebarPane sharedSidebar = null!;

    // Inherit the mode so dynamically rebuilt version rows also pick it up.
    // Neither the navigation button nor the page it controls is recreated.
    static readonly AttachedProperty<bool> SidebarCollapsedProperty =
        AvaloniaProperty.RegisterAttached<MainWindow,Control,bool>("SidebarCollapsed",inherits:true);

    internal static void OnSidebarMode(Control control,Action<bool> update)
    {
        control.PropertyChanged += (_,e) =>
        {
            if (e.Property == SidebarCollapsedProperty) update(control.GetValue(SidebarCollapsedProperty));
        };
    }

    sealed class SidebarPane : Grid
    {
        readonly string key;
        readonly Control expanded;
        readonly Control? compact;
        readonly double expandedWidth;
        readonly Button toggle;
        readonly RotateTransform turn = new();
        readonly TitleTrack motion = new();
        readonly Grid content = new() { RowDefinitions = new("50,*") };
        readonly ScaleTransform scale = new(1,1);
        double minimum;
        Vector expandedOffset;
        bool collapsed;

        public Control Active => collapsed && compact != null ? compact : expanded;
        public double PaneWidth => collapsed ? CompactSidebarWidth : expandedWidth;
        public bool Resizing { get; private set; }

        public SidebarPane(string key,Control expanded,double width = double.NaN,Control? compact = null)
        {
            this.key = key;
            this.expanded = expanded;
            this.compact = compact;
            Width = expandedWidth = width;
            Name = "SidebarPane";
            ClipToBounds = true;
            content.RenderTransform = scale;
            content.RenderTransformOrigin = new RelativePoint(0,.5,RelativeUnit.Relative);
            Children.Add(content);
            // The launch pane already has headroom beside the login modes.
            // Keep its original full-height layout, including the progress layer.
            if (compact != null) SetRowSpan(expanded,2);
            else SetRow(expanded,1);
            content.Children.Add(expanded);
            if (compact != null)
            {
                SetRow(compact,1);
                compact.IsVisible = false;
                content.Children.Add(compact);
            }
            var arrow = Glyph("BtnTitleInner",14);
            arrow.RenderTransform = turn;
            toggle = new Button
            {
                Name = "BtnToggleSidebar", Content = arrow, Padding = default, CornerRadius = new(6),
                Width = 36, Height = 30, VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = key == "folders" ? HorizontalAlignment.Left : HorizontalAlignment.Right
            };
            toggle.Classes.Add("sideToggle");
            toggle.Click += (_,_) => SetCollapsed(!collapsed);
            Children.Add(toggle);
            AttachedToVisualTree += (_,_) =>
            {
                if (TopLevel.GetTopLevel(this) is MainWindow owner)
                    Apply(owner,owner.collapsedSidebars.Contains(key),false);
            };
        }

        public void Configure(MainWindow owner,double minimumWidth)
        {
            minimum = minimumWidth;
            MinWidth = collapsed ? 0 : minimum;
            UpdateLabel(owner);
        }

        void UpdateLabel(MainWindow owner)
        {
            string label = collapsed ? owner.T("展开侧栏","Expand sidebar","展開側欄")
                : owner.T("折叠侧栏","Collapse sidebar","摺疊側欄");
            AutomationProperties.SetName(toggle,label);
            ToolTip.SetTip(toggle,label);
        }

        public void SetCollapsed(bool value)
        {
            if (collapsed == value || TopLevel.GetTopLevel(this) is not MainWindow owner || owner.changingPage) return;
            if (value) owner.collapsedSidebars.Add(key);
            else owner.collapsedSidebars.Remove(key);
            Apply(owner,value,owner.S.Animations);
            if (!Resizing && double.IsFinite(PaneWidth)) owner.ResizeLeft(PaneWidth,false);
        }

        void Apply(MainWindow owner,bool value,bool animate)
        {
            double from = Bounds.Width;
            bool changing = value != collapsed;
            if (changing && expanded is ScrollViewer scroll)
            {
                if (value) expandedOffset = scroll.Offset;
                else Dispatcher.UIThread.Post(() =>
                {
                    if (!collapsed && TopLevel.GetTopLevel(scroll) == owner) scroll.Offset = expandedOffset;
                },DispatcherPriority.Loaded);
            }
            if (changing) PageMotion.Reset(Active);
            collapsed = value;
            MinWidth = collapsed ? 0 : minimum;
            Width = PaneWidth;
            content.Width = double.NaN;
            if (compact != null)
            {
                expanded.IsVisible = !collapsed;
                compact.IsVisible = collapsed;
            }
            SetValue(SidebarCollapsedProperty,collapsed);
            toggle.Width = collapsed ? 44 : 36;
            double inset = collapsed ? (CompactSidebarWidth - toggle.Width) / 2 : 10;
            toggle.Margin = toggle.HorizontalAlignment == HorizontalAlignment.Left
                ? new Thickness(inset,10,0,0) : new Thickness(0,10,inset,0);
            UpdateLabel(owner);
            double start = turn.Angle;
            Resizing = animate && changing && from > 0;
            double to = PaneWidth;
            if (Resizing)
            {
                // Measure translated labels at their final size once. Clipping
                // the content while the edge moves avoids rewrapping each row.
                if (!double.IsFinite(to))
                {
                    Measure(new Size(double.PositiveInfinity,Bounds.Height));
                    to = DesiredSize.Width;
                }
                MinWidth = 0;
                content.Width = to;
                content.HorizontalAlignment = HorizontalAlignment.Left;
                owner.ResizeLeft(from,false);
            }
            const double duration = 220;
            motion.Run(toggle,Resizing,duration,ms =>
            {
                double t = TabWidthEase.Ease(ms/duration);
                turn.Angle = TitleMix(start,collapsed ? 180 : 0,t);
                scale.ScaleX = scale.ScaleY = TitleMix(.965,1,t);
                content.Opacity = TitleMix(.58,1,t);
                if (Resizing && IsEffectivelyVisible)
                    owner.leftFill.Width = Width = TitleMix(from,to,t);
                if (ms < duration) return;
                Resizing = false;
                Width = PaneWidth;
                MinWidth = collapsed ? 0 : minimum;
                content.Width = double.NaN;
                content.HorizontalAlignment = HorizontalAlignment.Stretch;
            });
        }
    }

    // RectLeftBackground and RectLeftShadow stay in the shell and follow
    // the active pane independently of the page's entrance and exit motion.
    internal sealed class SplitPage : Grid
    {
        readonly SidebarPane pane;
        public double PaneWidth => pane.PaneWidth;
        public Control Left => pane.Active;
        public Control? CompactLeft { get; }
        public readonly Control? Right;
        public readonly bool ScaleLeft;

        public SplitPage(int width,Control left,Control? right,bool scaleLeft,Control? compact = null,string key = "home")
        {
            CompactLeft = compact;
            Right = right;
            ScaleLeft = scaleLeft;
            ColumnDefinitions = new("Auto,*");
            pane = new SidebarPane(key,left,width,compact);
            Children.Add(pane);
            if (right == null) return;
            SetColumn(right,1);
            Children.Add(right);
        }

        public void SetCollapsed(bool collapsed) => pane.SetCollapsed(collapsed);
    }
}
