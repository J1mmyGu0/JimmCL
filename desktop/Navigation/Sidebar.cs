using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Navigation;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    const int CompactSidebarWidth = 72;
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
        readonly Border floatingFrame = new()
        {
            Name="FloatingSidebarFrame", Margin=new Thickness(8), CornerRadius=new CornerRadius(16),
            Background=Brushes.White, BorderBrush=new SolidColorBrush(Color.FromArgb(35,60,85,130)),
            BorderThickness=new Thickness(1), IsHitTestVisible=false, IsVisible=false
        };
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
            Children.Add(floatingFrame);
            Children.Add(content);
            SizeChanged+=(_,_)=>UpdateFloatingClip();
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
            toggle.Classes.Add("primary");
            toggle.Click += (_,_) => SetCollapsed(!collapsed);
            Children.Add(toggle);
            AttachedToVisualTree += (_,_) =>
            {
                if (TopLevel.GetTopLevel(this) is MainWindow owner)
                    Apply(owner,owner.S.CollapsedSidebars.Contains(key),false);
            };
        }

        public void Configure(MainWindow owner,double minimumWidth)
        {
            minimum = minimumWidth;
            MinWidth = collapsed ? 0 : minimum;
            UpdateLabel(owner);
            RefreshShape(owner);
        }

        internal void RefreshShape(MainWindow owner)
        {
            ApplyFloatingFrame(owner);
            UpdateToggleGeometry(owner);
        }

        void ApplyFloatingFrame(MainWindow owner)
        {
            // An authored card around the launch/navigation slot already gives
            // it an independent surface; avoid drawing a second rounded frame.
            bool alreadyFramed=this.GetVisualAncestors().TakeWhile(a=>a is not SplitPage).Any(a=>a is MyCard);
            floatingFrame.IsVisible=owner.FloatingSidebar && !alreadyFramed;
            floatingFrame.CornerRadius=new CornerRadius(owner.LayoutRadius);
            bool glass=owner.GlassFinish && floatingFrame.IsVisible;
            floatingFrame.Background=glass ? Brushes.Transparent : Brushes.White;
            floatingFrame.BorderThickness=new Thickness(glass ? 0 : 1);
            if (glass && owner.S.CommunityTheme?.Material is { } material)
            {
                var pane=material with { CornerRadius=owner.LayoutRadius };
                var accent=((ISolidColorBrush)owner.Blue).Color;
                if (floatingFrame.Child is Themes.MaterialSurface existing) existing.Apply(pane,accent);
                else floatingFrame.Child=new Themes.MaterialSurface(pane,accent);
            }
            else floatingFrame.Child=null;
            UpdateFloatingClip();
        }
        void UpdateFloatingClip()
        {
            content.Clip=floatingFrame.IsVisible
                ? new RectangleGeometry { Rect=new Rect(8,8,Math.Max(0,Bounds.Width-16),Math.Max(0,Bounds.Height-16)),RadiusX=floatingFrame.CornerRadius.TopLeft,RadiusY=floatingFrame.CornerRadius.TopLeft }
                : null;
        }

        void UpdateLabel(MainWindow owner)
        {
            string label = collapsed ? owner.T("展开侧栏","Expand sidebar","展開側欄")
                : owner.T("折叠侧栏","Collapse sidebar","摺疊側欄");
            AutomationProperties.SetName(toggle,label);
            ToolTip.SetTip(toggle,label);
        }

        void UpdateToggleGeometry(MainWindow owner)
        {
            // The toggle stays rectangular even when the launch actions become circles.
            toggle.Width = collapsed ? 44 : 36;
            toggle.CornerRadius = new CornerRadius(owner.RoundedLayout ? toggle.Height / 3 * owner.NavigationRoundScale : 6);
            // Only the inner frame consumes space in the 50-DIP header. A wrapping
            // home card already provides its own inset outside this pane.
            double frameInset = floatingFrame.IsVisible ? floatingFrame.Margin.Top : 0;
            double top = (content.RowDefinitions[0].Height.Value + frameInset - toggle.Height) / 2;
            double inset = collapsed ? (CompactSidebarWidth - toggle.Width) / 2 : frameInset + 10;
            toggle.Margin = toggle.HorizontalAlignment == HorizontalAlignment.Left
                ? new Thickness(inset,top,0,0) : new Thickness(0,top,inset,0);
        }

        public void SetCollapsed(bool value)
        {
            if (collapsed == value || TopLevel.GetTopLevel(this) is not MainWindow owner || owner.changingPage) return;
            if (value) owner.S.CollapsedSidebars.Add(key);
            else owner.S.CollapsedSidebars.Remove(key);
            owner.ctx.Save();
            Apply(owner,value,owner.GlassNavigation ? owner.GlassMotion : owner.S.Animations);
            if (!Resizing && double.IsFinite(PaneWidth)) owner.ResizeLeft(PaneWidth,false);
        }

        void Apply(MainWindow owner,bool value,bool animate)
        {
            ApplyFloatingFrame(owner);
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
            UpdateToggleGeometry(owner);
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

        internal void ApplyCommunity(MainWindow owner)
        {
            var theme = owner.S.CommunityTheme;
            if (theme == null || Right == null) return;
            if (theme.Home != null)
            {
                Themes.ThemeLayout.Validate(theme.Home,"launch","cards");
                Children.Clear();
                ColumnDefinitions = new("*");
                Grid.SetColumn(pane,0); Grid.SetColumn(Right,0);
                Children.Add(Themes.ThemeLayout.Build(theme.Home,new Dictionary<string,Control>
                    { ["launch"] = pane, ["cards"] = Right },theme.BaseTheme,
                    owner.OpenPage,owner.CommunityImage,theme.Material));
            }
            else if (theme.Layout.SidebarSide == "right")
            {
                ColumnDefinitions = new("*,Auto");
                SetColumn(pane,1); SetColumn(Right,0);
            }
        }
    }
}
