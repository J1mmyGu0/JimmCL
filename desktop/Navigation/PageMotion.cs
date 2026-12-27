// Adapted from PCL-CE MyPageLeft, MyPageRight and PageRouter (Apache-2.0).
// JimmCL supplies its page roots and the Avalonia per-window rendering clock.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Threading;
using JimmCL.Desktop.Motion;

namespace JimmCL.Desktop.Navigation;

internal static class PageMotion
{
    static readonly FluentEaseOut Fade = new(EasePower.Weak);
    static readonly FluentEaseOut Move = new();
    static readonly BackEaseWithPowerOut Back = new();
    static readonly BackEaseWithPowerOut LeftBack = new(EasePower.Weak);
    static readonly ConditionalWeakTable<Control, Animation> Active = new();

    // The render pass runs before Loaded. Avoid an extra fixed blank interval
    // and never wait for a LayoutUpdated event from an already detached page.
    internal static async Task AfterLayout(Control root)
    {
        if (!root.IsArrangeValid && root.IsAttachedToVisualTree())
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded);
    }

    public static void Enter(Control root, bool sidebar, bool scalePanel = false) => Start(root, sidebar, true, scalePanel);
    public static void Exit(Control root, bool sidebar, bool scalePanel = false) => Start(root, sidebar, false, scalePanel);
    public static void Resume(Control root)
    {
        if (Active.TryGetValue(root,out var active) && !active.Entering)
            Start(root,active.Sidebar,true,false);
    }

    public static void Reset(Control root)
    {
        if (!Active.TryGetValue(root,out var animation)) return;
        Active.Remove(root);
        root.DetachedFromVisualTree -= Detached;
        foreach (var item in animation.Items) item.Restore();
    }

    static void Detached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        if (sender is Control root) Reset(root);
    }

    // Stop at the card boundary. In particular, never walk every Minecraft row,
    // touch control templates or replace a button's press/hover transform.
    static IEnumerable<Control> Targets(Control element)
    {
        if (!element.IsVisible || element.Opacity == 0) yield break;
        switch (element)
        {
            case MyCard or Button or TextBlock:
                yield return element;
                break;
            case ScrollViewer { Content: Control inner }:
                foreach (var target in Targets(inner)) yield return target;
                break;
            case Decorator { Child: Control child } when element.BackgroundIsTransparent():
                foreach (var target in Targets(child)) yield return target;
                break;
            case Panel panel:
                foreach (var part in panel.Children)
                    foreach (var target in Targets(part)) yield return target;
                break;
            default:
                yield return element;
                break;
        }
    }

    static bool BackgroundIsTransparent(this Control c) => c is not Border { Background: not null };

    static void Start(Control root, bool sidebar, bool enter, bool scalePanel)
    {
        if (!root.IsVisible || TopLevel.GetTopLevel(root) is not { } clock ||
            (root.TryFindResource("JimmMotion",out var motion) && motion is false))
        {
            Reset(root);
            return;
        }
        var batch = new Animation(root,clock,sidebar,enter);
        if (Active.TryGetValue(root,out var interrupted) && interrupted.Entering != enter)
        {
            // A quick reversal keeps the actual frame and the original resting
            // values, even when the old page has already faded completely.
            int count = interrupted.Items.Count(item => !item.Scrollbar);
            int index = 0;
            foreach (var item in interrupted.Items)
            {
                int delay = enter || item.Scrollbar ? 0 : ExitDelay(index++,count,sidebar);
                batch.Items.Add(item.Reverse(delay));
            }
        }
        else
        {
            if (interrupted != null && !enter) return;
            Reset(root);
            if (scalePanel)
                batch.Items.Add(new Item(root,0,scalePanel:true));
            else
            {
                var controls = Targets(root).ToList();
                int delay = 0;
                for (int i = 0; i < controls.Count; i++)
                {
                    batch.Items.Add(new Item(controls[i],enter ? delay : ExitDelay(i,controls.Count,sidebar)));
                    delay += sidebar ? Math.Max(15-i,7)*2 : 25;
                }
                // Only the viewer's own bars belong to this motion. A visual
                // tree walk scans every list row and may pick a nested viewer.
                if (!sidebar && root is ScrollViewer viewer &&
                    viewer.GetTemplateDescendants().OfType<ScrollBar>().FirstOrDefault(b => b.IsVisible) is { } bar)
                    batch.Items.Add(new Item(bar,0,scrollbar:true));
            }
            if (batch.Items.Count == 0) return;
        }
        Active.Remove(root);
        Active.Add(root,batch);
        root.DetachedFromVisualTree -= Detached;
        root.DetachedFromVisualTree += Detached;
        batch.Frame(default);
    }

    static int ExitDelay(int i,int count,bool sidebar) =>
        sidebar ? (int)Math.Round(70d * i / count) : 15 * i;

    sealed class Item
    {
        readonly Control target;
        readonly ITransform? original;
        readonly TranslateTransform offset = new();
        readonly ScaleTransform? scale;
        readonly bool reversing;
        readonly double baseOpacity;
        readonly int delay;
        readonly double startOpacity, startX, startY, startScale = 1;
        public bool Scrollbar { get; }

        public Item(Control target, int delay, bool scrollbar = false, bool scalePanel = false)
        {
            this.target = target;
            this.delay = delay;
            Scrollbar = scrollbar;
            original = target.RenderTransform;
            baseOpacity = target.Opacity;
            startOpacity = baseOpacity;
            if (scalePanel) scale = new ScaleTransform();
        }

        Item(Item previous, int delay)
        {
            target = previous.target;
            original = previous.original;
            baseOpacity = previous.baseOpacity;
            this.delay = delay;
            Scrollbar = previous.Scrollbar;
            reversing = true;
            startOpacity = target.Opacity;
            offset = previous.offset;
            startX = offset.X;
            startY = offset.Y;
            scale = previous.scale;
            startScale = scale?.ScaleX ?? 1;
        }

        public Item Reverse(int delay) => new(this, delay);

        public void Restore()
        {
            if (ReferenceEquals(target.RenderTransform,offset) || (scale != null && ReferenceEquals(target.RenderTransform,scale)))
                target.SetCurrentValue(Visual.RenderTransformProperty,original);
            if (!Scrollbar) target.SetCurrentValue(Visual.OpacityProperty,baseOpacity);
        }

        bool initialized;
        public bool Update(double elapsed,bool sidebar,bool enter)
        {
            // Set up a delayed item once, then leave it alone until its cue.
            if (initialized && elapsed <= delay) return true;
            initialized = true;
            double t = Math.Max(0,elapsed-delay);
            ITransform transform = (ITransform?)scale ?? offset;
            // FluentTheme gives native buttons an identity TransformOperations
            // even when idle. Treat it as an empty slot, then restore it.
            if ((original == null || original.Value.IsIdentity) && !ReferenceEquals(target.RenderTransform,transform))
                target.SetCurrentValue(Visual.RenderTransformProperty,transform);
            double initial = enter && !reversing ? 0 : startOpacity;
            if (scale != null)
            {
                // MyPageLeft without AnimatedControl (launch, link and tasks).
                double from = enter && !reversing ? .96 : startScale;
                double progress = enter ? LeftBack.Ease(t/400) : Math.Pow(Math.Min(t/110,1),2);
                double value = from + ((enter ? 1 : .95)-from)*progress;
                if (scale.ScaleX != value) scale.ScaleX = value;
                if (scale.ScaleY != value) scale.ScaleY = value;
                SetOpacity(enter
                    ? initial + (baseOpacity-initial)*Math.Min(1,t/100)
                    : initial*(1-Math.Clamp((t-30)/80,0,1)));
                return t < (enter ? 400 : 110);
            }
            if (Scrollbar)
            {
                SetX(enter ? (reversing ? startX : 10)*(1-Move.Ease(t/350))
                    : startX + (10-startX)*Math.Pow(Math.Min(1,t/90),3));
                return t < (enter ? 350 : 90);
            }
            if (!enter)
            {
                // WPF starts an interrupted entry from its current opacity and
                // translation, not from the restored baseline.
                double progress = Math.Min(1,t/(sidebar ? 50 : 70));
                SetOpacity(startOpacity*(1-progress));
                if (sidebar) SetX(startX - 6*progress);
                else SetY(startY - 6*progress);
                return progress < 1;
            }
            SetOpacity(initial+(baseOpacity-initial)*Fade.Ease(t/100));
            if (sidebar) SetX((reversing ? startX : -25)*(1-.2*Move.Ease(t/200)-.8*LeftBack.Ease(t/300)));
            else SetY((reversing ? startY : -16)*(1-(5*Move.Ease(t/250)+11*Back.Ease(t/350))/16));
            return t < (sidebar ? 300 : 350);
        }

        void SetOpacity(double value)
        {
            if (target.Opacity != value) target.SetCurrentValue(Visual.OpacityProperty,value);
        }

        void SetX(double value)
        {
            if (offset.X != value) offset.X = value;
        }

        void SetY(double value)
        {
            if (offset.Y != value) offset.Y = value;
        }
    }

    sealed class Animation
    {
        readonly Control root;
        readonly TopLevel clock;
        readonly bool sidebar;
        readonly bool enter;
        public readonly List<Item> Items = [];
        readonly List<Item> pending = [];
        readonly Action<TimeSpan> nextFrame;
        bool pendingReady;
        long previous = Stopwatch.GetTimestamp();
        double elapsed;
        public bool Entering { get; }
        public bool Sidebar => sidebar;
        public Animation(Control root, TopLevel clock, bool sidebar, bool enter)
        {
            this.root = root;
            this.clock = clock;
            this.sidebar = sidebar;
            this.enter = enter;
            Entering = enter;
            nextFrame = Frame;
        }
        public void Frame(TimeSpan stamp)
        {
            if (!Active.TryGetValue(root,out var current) || current != this) return;
            long now = Stopwatch.GetTimestamp();
            // Don't lose the whole fade to the first layout pass on a cold page.
            elapsed += Math.Min(40,Stopwatch.GetElapsedTime(previous,now).TotalMilliseconds);
            previous = now;
            if (!pendingReady)
            {
                pendingReady = true;
                pending.AddRange(Items);
            }
            int alive = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                if (!pending[i].Update(elapsed,sidebar,enter)) continue;
                if (alive != i) pending[alive] = pending[i];
                alive++;
            }
            if (alive < pending.Count) pending.RemoveRange(alive,pending.Count-alive);
            if (alive > 0) clock.RequestAnimationFrame(nextFrame);
            else if (enter) Reset(root);
            // Leave the exiting page transparent until the host actually swaps.
        }
    }
}
