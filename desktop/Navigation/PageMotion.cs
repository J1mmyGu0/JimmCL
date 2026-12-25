// Adapted from PCL-CE MyPageLeft, MyPageRight and PageRouter (Apache-2.0).
// JimmCL supplies its page roots and the Avalonia per-window rendering clock.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop.Motion;

namespace JimmCL.Desktop.Navigation;

internal static class PageMotion
{
    static readonly FluentEaseOut Fade = new(EasePower.Weak);
    static readonly FluentEaseOut Move = new();
    static readonly BackEaseWithPowerOut Back = new();
    static readonly BackEaseWithPowerOut LeftBack = new(EasePower.Weak);
    static readonly ConditionalWeakTable<Control, Animation> Active = new();

    public static void Enter(Control root, bool sidebar) => Start(root, sidebar, true);
    public static void Exit(Control root, bool sidebar) => Start(root, sidebar, false);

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

    static void Start(Control root, bool sidebar, bool enter)
    {
        if (!enter && Active.TryGetValue(root,out var active) && !active.Entering) return;
        if (enter) Reset(root);
        else if (Active.TryGetValue(root,out var interrupted) && interrupted.Entering)
        {
            // A second navigation during an entry must continue from the
            // current frame. Rebuild only the exit timing and keep the real
            // baseline in each retargeted item for the later swap/reset.
            if (!root.IsVisible || TopLevel.GetTopLevel(root) is not { } interruptedClock ||
                (root.TryFindResource("JimmMotion",out var interruptedMotion) && interruptedMotion is false))
            {
                Reset(root);
                return;
            }
            var retarget = new Animation(root,interruptedClock,sidebar,false);
            int count = interrupted.Items.Count(item => !item.Scrollbar);
            int index = 0;
            foreach (var oldItem in interrupted.Items)
            {
                if (oldItem.Scrollbar)
                {
                    retarget.Items.Add(oldItem.RetargetExit(0));
                    continue;
                }
                int childDelay = sidebar
                    ? (int)Math.Round(70d * index / Math.Max(1,count))
                    : index * 15;
                retarget.Items.Add(oldItem.RetargetExit(childDelay));
                index++;
            }
            Active.Remove(root);
            Active.Add(root,retarget);
            root.DetachedFromVisualTree -= Detached;
            root.DetachedFromVisualTree += Detached;
            retarget.Frame(default);
            return;
        }
        if (!root.IsVisible || TopLevel.GetTopLevel(root) is not { } clock ||
            (root.TryFindResource("JimmMotion",out var motion) && motion is false)) return;
        var controls = Targets(root).ToList();
        if (controls.Count == 0) return;
        var batch = new Animation(root,clock,sidebar,enter);
        int delay = 0;
        for (int i = 0; i < controls.Count; i++)
        {
            var control = controls[i];
            // MyPageLeft uses an absolute 70/Count*i exit delay; non-sidebar
            // exits keep WPF's unbounded 15 ms stagger.
            int itemDelay = sidebar && !enter
                ? (int)Math.Round(70d * i / controls.Count)
                : delay;
            batch.Items.Add(new Item(control,itemDelay));
            delay += sidebar ? (enter ? Math.Max(15-i,7)*2 : 0) : enter ? 25 : 15;
        }
        if (!sidebar && root is ScrollViewer viewer &&
            viewer.GetVisualDescendants().OfType<ScrollBar>().FirstOrDefault(b => b.IsVisible) is { } bar)
            batch.Items.Add(new Item(bar,0,true));
        Active.Remove(root);
        Active.Add(root,batch);
        root.DetachedFromVisualTree -= Detached;
        root.DetachedFromVisualTree += Detached;
        batch.Frame(default);
    }

    sealed class Item
    {
        readonly Control target;
        readonly ITransform? original;
        readonly TranslateTransform offset = new();
        readonly double baseOpacity;
        readonly int delay;
        readonly double startOpacity, startX, startY;
        public bool Scrollbar { get; }

        public Item(Control target, int delay, bool scrollbar = false)
        {
            this.target = target;
            this.delay = delay;
            Scrollbar = scrollbar;
            original = target.RenderTransform;
            baseOpacity = target.Opacity;
            startOpacity = baseOpacity;
        }

        Item(Item previous, int delay)
        {
            target = previous.target;
            original = previous.original;
            baseOpacity = previous.baseOpacity;
            this.delay = delay;
            Scrollbar = previous.Scrollbar;
            startOpacity = target.Opacity;
            if (previous.original == null && target.RenderTransform is TranslateTransform shift)
            {
                startX = shift.X;
                startY = shift.Y;
            }
        }

        public Item RetargetExit(int delay) => new(this, delay);

        public void Restore()
        {
            if (ReferenceEquals(target.RenderTransform,offset))
                target.SetCurrentValue(Visual.RenderTransformProperty,original);
            if (!Scrollbar) target.SetCurrentValue(Visual.OpacityProperty,baseOpacity);
        }

        public bool Update(double elapsed,bool sidebar,bool enter)
        {
            double t = Math.Max(0,elapsed-delay);
            if (original == null && !ReferenceEquals(target.RenderTransform,offset))
                target.SetCurrentValue(Visual.RenderTransformProperty,offset);
            if (Scrollbar)
            {
                offset.X = enter ? 10*(1-Move.Ease(t/350)) : startX + 10*Math.Pow(Math.Min(1,t/90),3);
                return t < (enter ? 350 : 90);
            }
            if (!enter)
            {
                // WPF starts an interrupted entry from its current opacity and
                // translation, not from the restored baseline.
                double progress = Math.Min(1,t/(sidebar ? 50 : 70));
                target.SetCurrentValue(Visual.OpacityProperty,startOpacity*(1-progress));
                if (sidebar) offset.X = startX - 6*progress;
                else offset.Y = startY - 6*progress;
                return progress < 1;
            }
            target.SetCurrentValue(Visual.OpacityProperty,baseOpacity*Fade.Ease(t/100));
            if (sidebar) offset.X = -25 + 5*Move.Ease(t/200) + 20*LeftBack.Ease(t/300);
            else offset.Y = -16 + 5*Move.Ease(t/250) + 11*Back.Ease(t/350);
            return t < (sidebar ? 300 : 350);
        }
    }

    sealed class Animation
    {
        readonly Control root;
        readonly TopLevel clock;
        readonly bool sidebar;
        readonly bool enter;
        public readonly List<Item> Items = [];
        long previous = Stopwatch.GetTimestamp();
        double elapsed;
        public bool Entering { get; }
        public Animation(Control root, TopLevel clock, bool sidebar, bool enter)
        {
            this.root = root;
            this.clock = clock;
            this.sidebar = sidebar;
            this.enter = enter;
            Entering = enter;
        }
        public void Frame(TimeSpan stamp)
        {
            if (!Active.TryGetValue(root,out var current) || current != this) return;
            long now = Stopwatch.GetTimestamp();
            // Don't lose the whole fade to the first layout pass on a cold page.
            elapsed += Math.Min(40,Stopwatch.GetElapsedTime(previous,now).TotalMilliseconds);
            previous = now;
            bool more = false;
            foreach (var item in Items) more |= item.Update(elapsed,sidebar,enter);
            if (more) clock.RequestAnimationFrame(Frame);
            else if (enter) Reset(root);
            // Leave the exiting page transparent until the host actually swaps.
        }
    }
}
