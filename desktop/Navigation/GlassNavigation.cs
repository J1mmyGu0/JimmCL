using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Navigation;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // The established animation implementation is shared by both rounded modes.
    // Material selection never enables geometry or changes hit-target bounds.
    bool GlassNavigation => RoundedLayout;
    double NavigationRoundScale => Math.Clamp(LayoutRadius/18,0,1);
    internal static Func<bool>? GlassReducedMotionFixture;
    internal static Func<double>? GlassAnimationClockFixture;
    bool GlassMotion => S.Animations && !(GlassReducedMotionFixture?.Invoke() ?? ReducedWindowMotion());
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ReadSystemAnimation(uint action,uint parameter,out int enabled,uint flags);
    static bool ReducedWindowMotion() => OperatingSystem.IsWindows() && ReadSystemAnimation(0x1042,0,out int enabled,0) && enabled == 0;
    ScrollViewer navigationScroll = null!;
    GlassMenuPresenter? glassSideMenu;
    readonly GlassTrack glassPageMotion = new();
    readonly TranslateTransform glassPageOffset = new();
    readonly ScaleTransform glassPageScale = new(1,1);

    // Start the timeline with the first compositor frame. A busy layout must
    // not consume an entire transition before any intermediate frame is shown.
    sealed class GlassTrack
    {
        int generation;
        Action? finishPrevious;
        internal Task Run(Control owner,bool animate,double duration,Action<double> draw)
        {
            int ticket=++generation;
            finishPrevious?.Invoke(); finishPrevious=null;
            if (!animate || duration<=0 || TopLevel.GetTopLevel(owner) is not { } window)
            { draw(duration); return Task.CompletedTask; }
            var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            double? last=null;
            double elapsed=0;
            void Finish()
            {
                owner.DetachedFromVisualTree-=Detached;
                completion.TrySetResult();
                if (ticket==generation) finishPrevious=null;
            }
            void Detached(object? sender,VisualTreeAttachmentEventArgs e) { if (ticket==generation) ++generation; Finish(); }
            finishPrevious=Finish;
            owner.DetachedFromVisualTree+=Detached;
            draw(0);
            window.RequestAnimationFrame(Frame);
            owner.InvalidateVisual();
            void Frame(TimeSpan _)
            {
                if (ticket!=generation || TopLevel.GetTopLevel(owner)!=window) { Finish(); return; }
                double now=GlassAnimationClockFixture?.Invoke() ?? Stopwatch.GetTimestamp()*1000d/Stopwatch.Frequency;
                if (last is { } previous) elapsed+=Math.Max(0,now-previous);
                last=now;
                draw(Math.Min(elapsed,duration));
                if (elapsed<duration)
                {
                    window.RequestAnimationFrame(Frame);
                    // Keep the frame clock alive even when composition reuses
                    // recorded content. Menu tracks target only the tiny lens.
                    owner.InvalidateVisual();
                }
                else Finish();
            }
            return completion.Task;
        }
    }

    void ConfigureGlassSideMenu()
    {
        sidebar.Background = FloatingSidebar ? Brushes.Transparent : GlassFinish ? new SolidColorBrush(Color.FromArgb(82,245,249,255)) : Brushes.White;
        if (GlassNavigation && glassSideMenu == null)
        {
            navigationScroll.Content = null;
            glassSideMenu = new(this,side,false);
            navigationScroll.Content = glassSideMenu;
        }
        else if (!GlassNavigation && glassSideMenu != null)
        {
            glassSideMenu.Release();
            navigationScroll.Content = side;
            glassSideMenu = null;
        }
    }

    // The overlay has no layout footprint and never intercepts a pointer. It
    // follows the real buttons, including localized labels and collapsed rows.
    sealed class GlassMenuPresenter : Grid
    {
        readonly MainWindow owner;
        readonly Control content;
        readonly bool horizontal;
        readonly GlassMenuIndicator indicator;
        readonly GlassTrack glide = new();
        readonly GlassTrack reflow = new();
        readonly Dictionary<Button,TranslateTransform> offsets=[];
        Dictionary<Button,Point>? beforeReflow;
        bool animateReflow;
        Button? selected;
        bool moving, initialized;
        internal double RoundScale => owner.NavigationRoundScale;
        public GlassMenuPresenter(MainWindow owner,Control content,bool horizontal)
        {
            this.owner = owner; this.content = content; this.horizontal = horizontal;
            Name = horizontal ? "GlassTopMenu" : "GlassSideMenu";
            indicator = new GlassMenuIndicator(horizontal,()=>owner.GlassFinish,()=>owner.NavigationRoundScale) { Name = horizontal ? "GlassTopCapsule" : "GlassSideCapsule", IsHitTestVisible = false };
            Children.Add(indicator); Children.Add(content);
            AttachedToVisualTree+=(_,_)=>owner.Classes.CollectionChanged+=FinishChanged;
            LayoutUpdated += (_,_) => { if (!moving && Target() is { } target) Draw(target); };
            DetachedFromVisualTree += (_,_) => { owner.Classes.CollectionChanged-=FinishChanged; glide.Run(this,false,0,_ => {}); moving = false; initialized = false; };
        }
        void FinishChanged(object? sender,NotifyCollectionChangedEventArgs e)=>indicator.InvalidateVisual();
        internal void Release() { Children.Remove(content); selected = null; }
        internal void ResizeTab(Button button,double width,bool animate)
        {
            if (button.Width==width || content is not Panel panel) return;
            bool queued=beforeReflow!=null;
            beforeReflow ??= panel.Children.OfType<Button>().Where(b=>b.IsVisible)
                .ToDictionary(b=>b,b=>b.TranslatePoint(default,this) ?? default);
            animateReflow|=animate;
            button.Width=width; // One layout per hover, not one layout per frame.
            if (queued) return;
            Dispatcher.UIThread.Post(() =>
            {
                var previous=beforeReflow; beforeReflow=null;
                bool motion=animateReflow && owner.GlassMotion; animateReflow=false;
                if (previous==null || !this.IsAttachedToVisualTree()) return;
                UpdateLayout();
                var starts=new Dictionary<TranslateTransform,double>();
                foreach (var (tab,point) in previous)
                {
                    if (!offsets.TryGetValue(tab,out var shift))
                    { shift=new TranslateTransform(); offsets[tab]=shift; tab.RenderTransform=shift; }
                    var placed=tab.TranslatePoint(default,this) ?? point;
                    starts[shift]=point.X-(placed.X-shift.X);
                }
                reflow.Run(indicator,motion,220,ms =>
                {
                    double progress=1-Math.Pow(1-ms/220,3);
                    foreach (var (shift,start) in starts) shift.X=start*(1-progress);
                    if (!moving && Target() is { } target) Draw(target);
                });
            },DispatcherPriority.Loaded);
        }
        Rect? Target()
        {
            if (selected is not { IsVisible: true } || selected.Bounds.Width <= 0 || selected.TranslatePoint(default,this) is not { } p) return null;
            double insetX = horizontal ? 0 : owner.FloatingSidebar ? 10 : 6, insetY = horizontal ? 0 : 2;
            return new Rect(p.X+insetX,p.Y+insetY,Math.Max(1,selected.Bounds.Width-2*insetX),Math.Max(1,selected.Bounds.Height-2*insetY));
        }
        void Draw(Rect rect) { indicator.Move(rect); initialized = true; }
        internal void Select(Button button,bool animate)
        {
            if (ReferenceEquals(selected,button)) return;
            selected = button;
            if (Target() is not { } target) return;
            var from = indicator.Marker;
            bool motion = animate && owner.GlassMotion && initialized;
            moving = motion;
            glide.Run(indicator,motion,380,ms =>
            {
                var to = Target() ?? target;
                double t = ms/380, ease = 1-Math.Pow(1-t,4);
                double distance = horizontal ? Math.Abs(to.Center.X-from.Center.X) : Math.Abs(to.Center.Y-from.Center.Y);
                double stretch = Math.Sin(Math.PI*t) * Math.Min(26,distance*.22);
                double width = TitleMix(from.Width,to.Width,ease) + (horizontal ? stretch : -Math.Min(2,stretch*.12));
                double height = TitleMix(from.Height,to.Height,ease) + (horizontal ? -Math.Min(1.5,stretch*.1) : stretch);
                var center = new Point(TitleMix(from.Center.X,to.Center.X,ease),TitleMix(from.Center.Y,to.Center.Y,ease));
                Draw(new Rect(center.X-width/2,center.Y-height/2,width,height));
                if (ms >= 380) { moving = false; Draw(to); }
            });
        }
    }

    // Draw the lens as one visual rather than restyling all native buttons.
    internal sealed class GlassMenuIndicator(bool horizontal,Func<bool>? glassFinish=null,Func<double>? roundScale=null) : Control
    {
        internal Rect Marker { get; private set; }
        readonly IBrush fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0,0,RelativeUnit.Relative), EndPoint = new RelativePoint(0,1,RelativeUnit.Relative),
            GradientStops = [new(Color.FromArgb(235,255,255,255),0),new(Color.FromArgb(175,226,238,255),1)]
        };
        readonly Pen edge = new(new SolidColorBrush(Color.FromArgb(180,255,255,255)),1);
        readonly Pen shade = new(new SolidColorBrush(Color.FromArgb(32,34,70,140)),1);
        static readonly IBrush ShadowFill=new SolidColorBrush(Color.FromArgb(24,25,57,105));
        static readonly IBrush ShineFill=new SolidColorBrush(Color.FromArgb(55,255,255,255));
        static readonly IBrush SolidFill=new SolidColorBrush(Color.FromRgb(234,240,252));
        static readonly Pen SolidEdge=new(new SolidColorBrush(Color.FromRgb(205,217,239)),1);
        public GlassMenuIndicator() : this(false) { }
        internal void Move(Rect rect) { if (Marker == rect) return; Marker = rect; InvalidateVisual(); }
        public override void Render(DrawingContext context)
        {
            if (Marker.Width <= 0 || Marker.Height <= 0) return;
            double radius = Math.Min(Marker.Height/2,(horizontal ? 16 : 14)*(roundScale?.Invoke() ?? 1));
            if (glassFinish?.Invoke()==false)
            {
                context.DrawRectangle(SolidFill,SolidEdge,Marker,radius,radius);
                return;
            }
            var shadow = Marker.Translate(new Vector(0,1.5));
            context.DrawRectangle(ShadowFill,null,shadow,radius,radius);
            context.DrawRectangle(fill,edge,Marker,radius,radius);
            context.DrawRectangle(null,shade,Marker.Deflate(.5),radius,radius);
            var shine = new Rect(Marker.X+5,Marker.Y+1,Math.Max(1,Marker.Width-10),Math.Max(1,Marker.Height*.35));
            context.DrawRectangle(ShineFill,null,shine,radius,radius);
        }
        protected override Size MeasureOverride(Size availableSize) => default;
    }

    sealed class GlassMenuFeedback
    {
        readonly MainWindow owner;
        readonly Button button;
        readonly Control content;
        readonly ScaleTransform scale = new(1,1);
        readonly GlassTrack track = new();
        internal GlassMenuFeedback(MainWindow owner,Button button,Control content)
        {
            this.owner = owner; this.button = button; this.content = content;
            content.RenderTransform = scale; content.RenderTransformOrigin = RelativePoint.Center;
            button.PropertyChanged += (_,e) =>
            {
                if (e.Property == Button.IsPressedProperty || e.Property == IsPointerOverProperty) Update();
            };
            button.DetachedFromVisualTree += (_,_) => track.Run(content,false,0,_ => scale.ScaleX=scale.ScaleY=1);
        }
        void Update()
        {
            double from = scale.ScaleX;
            double to = button.IsPressed ? .94 : button.IsPointerOver ? 1.025 : 1;
            bool motion=owner.GlassMotion;
            if (!motion) to = 1;
            if (Math.Abs(from-to)<.0001)
            { track.Run(content,false,0,_=>scale.ScaleX=scale.ScaleY=to); return; }
            double duration=button.IsPressed ? 85 : 220;
            track.Run(content,motion,duration,ms =>
            {
                scale.ScaleX = scale.ScaleY = TitleMix(from,to,1-Math.Pow(1-Math.Min(1,ms/duration),3));
            });
        }
    }

    void ResetGlassPageMotion()
    {
        glassPageMotion.Run(page,false,0,_ => {});
        page.Opacity = sidebar.Opacity = 1;
        if (page.RenderTransform is TransformGroup group && group.Children.Contains(glassPageOffset)) page.RenderTransform = null;
        glassPageOffset.X = 0; glassPageScale.ScaleX = glassPageScale.ScaleY = 1;
    }

    async Task SwitchGlassPage(Control next,bool animateLeft,Action mount)
    {
        int generation = ++transitionGeneration;
        changingPage = true;
        var old = page.Content;
        var outgoing = GetPanes(old);
        animateLeft |= old is SplitPage || next is SplitPage;
        bool animate = GlassMotion && old != null && old != next && TopLevel.GetTopLevel(page) != null;
        try
        {
            if (outgoing.Right != null) PageMotion.Reset(outgoing.Right);
            if (outgoing.Left != null) PageMotion.Reset(outgoing.Left);
            if (animate)
            {
                page.IsHitTestVisible = false;
                if (pendingExit == null)
                {
                    double alpha = page.Opacity, x = glassPageOffset.X;
                    page.RenderTransformOrigin = RelativePoint.Center;
                    page.RenderTransform = new TransformGroup { Children = { glassPageScale,glassPageOffset } };
                    pendingExit = glassPageMotion.Run(page,true,110,ms =>
                    {
                        double t=ms/110;
                        page.Opacity = alpha*(1-t);
                        glassPageOffset.X = TitleMix(x,-10,t*t);
                    });
                }
                await pendingExit;
                if (generation != transitionGeneration || disposed) return;
            }
            pendingExit = null;
            ResetGlassPageMotion();
            mount();
            page.ReleaseUnused(cached.Values);
            if (cached.ContainsValue(next)) page.Prepare(next);
            page.Content = next;
            if (animateLeft || old == null)
            {
                if (sidebar.IsVisible) sidebar.Measure(new Size(double.PositiveInfinity,Math.Max(0,Bounds.Height-48)));
                ResizeLeft(next is SplitPage split ? split.PaneWidth : sidebar.IsVisible ? sidebar.DesiredSize.Width : 0,animate);
            }
            if (animate)
            {
                page.Opacity = 0;
                await PageMotion.AfterLayout(page);
                if (generation != transitionGeneration || disposed) return;
                page.RenderTransformOrigin = RelativePoint.Center;
                page.RenderTransform = new TransformGroup { Children = { glassPageScale,glassPageOffset } };
                await glassPageMotion.Run(page,true,300,ms =>
                {
                    double t=ms/300, ease=1-Math.Pow(1-t,4);
                    page.Opacity = Math.Clamp(ms/180,0,1);
                    page.IsHitTestVisible = ms >= 90;
                    glassPageOffset.X = 14*(1-ease);
                    glassPageScale.ScaleX=glassPageScale.ScaleY=.992+.008*ease;
                });
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        finally
        {
            if (generation == transitionGeneration && !disposed)
            {
                ResetGlassPageMotion(); changingPage=false; page.IsHitTestVisible=true;
            }
        }
    }
}
