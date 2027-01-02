using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    sealed partial class HomeBoard
    {
        // Keep the real card and all its child controls mounted. Neighbours
        // animate from their current screen position to the new layout slot.
        sealed class CardOffset(Control card)
        {
            readonly TitleTrack track = new();
            readonly TranslateTransform shift = new();
            IDisposable? transform, elevation;

            internal void Lift()
            {
                track.Cancel();
                elevation ??= card.SetValue(Visual.ZIndexProperty,100,BindingPriority.Animation);
            }
            internal void Set(double x,double y)
            {
                transform ??= card.SetValue(Visual.RenderTransformProperty,shift,BindingPriority.Animation);
                shift.X = x;
                shift.Y = y;
            }
            internal void Settle(bool animate,Vector delta = default)
            {
                double x = shift.X + delta.X, y = shift.Y + delta.Y;
                track.Run(card,animate && Math.Abs(x)+Math.Abs(y) > .5,180,ms =>
                {
                    if (ms >= 180) { Reset(); return; }
                    double rest = 1 - TabSlideEase.Ease(ms / 180);
                    // A repeated timestamp can leave the transform unchanged.
                    // Keep the next render scheduled until the card lands.
                    if (shift.X == x * rest && shift.Y == y * rest) card.InvalidateVisual();
                    Set(x * rest,y * rest);
                });
            }
            internal void Reset()
            {
                track.Cancel();
                transform?.Dispose();
                elevation?.Dispose();
                transform = elevation = null;
                shift.X = shift.Y = 0;
            }
        }

        readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control,CardOffset> offsets = new();
        CardOffset Offset(Control card) => offsets.GetValue(card,static c => new CardOffset(c));

        // Hit-test the slots as they were at pickup. Animated cards passing
        // beneath a stationary cursor must never trigger another swap.
        static int Destination(Rect[] slots,Point point)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                bool pair = i+1 < slots.Length && Math.Abs(slots[i].Top-slots[i+1].Top) < 1;
                int end = pair ? i+1 : i;
                if (end+1 == slots.Length || point.Y < (slots[i].Bottom + slots[end+1].Top) / 2)
                    return pair && point.X >= (slots[i].Right + slots[end].Left) / 2 ? end : i;
                i = end;
            }
            return -1;
        }

        // Keep the drag local. Even when crossing windows, only the bound card
        // descriptor may move. The OS clipboard never receives custom markup.
        void WireDrag(Button source,HomeCardSpec item,MyCard? original)
        {
            IPointer? pointer = null;
            PixelPoint initial = default, screen = default;
            Point grab = default, location = default;
            Rect[] slots = [];
            Border? rim = null;
            object? dragTip = null;
            bool dragging = false;
            int slot = -1;
            DispatcherTimer? scroll = null;
            bool Motion() => owner.S.Animations && (!owner.GlassFinish || owner.GlassMotion);
            void Follow()
            {
                if (original == null) return;
                // Keep the card visible when the right-hand grip crosses to
                // the left column, even for a full-width card.
                double x = location.X - grab.X;
                if (View.TranslatePoint(default,cards) is { } edge)
                    x = Math.Clamp(x,edge.X,edge.X + Math.Max(0,View.Bounds.Width - original.Bounds.Width));
                Offset(original).Set(x - original.Bounds.X,location.Y - grab.Y - original.Bounds.Y);
            }
            void Reflow(Control card,Point from)
            {
                if (card == original) Follow();
                else Offset(card).Settle(Motion(),from - card.Bounds.Position);
            }
            void Track(bool autoScroll = false)
            {
                if (!View.IsAttachedToVisualTree() || !owner.IsVisible ||
                    owner.WindowState == WindowState.Minimized || !View.IsEffectivelyEnabled)
                { slot = -1; return; }
                var point = View.PointToClient(screen);
                bool inside = new Rect(View.Bounds.Size).Contains(point);
                if (original == null && palette != null &&
                    new Rect(palette.Bounds.Size).Contains(palette.PointToClient(screen))) inside = false;
                if (inside && autoScroll && (point.Y < 28 || point.Y > View.Bounds.Height - 28))
                    View.Offset = new Vector(0,Math.Max(0,View.Offset.Y + (point.Y < 28 ? -13 : 13)));
                if (View.TranslatePoint(point,cards) is not { } local) { slot = -1; return; }
                if (original == null)
                {
                    slot = inside ? cards.DropIndex(local) : -1;
                    return;
                }
                location = local;
                Follow();
                int next = inside && slots.Length == cards.Children.Count ? Destination(slots,local) : -1;
                if (slot == next) return;
                slot = next;
                int index = next >= 0 ? next : cards.Children.IndexOf(original);
                if (index >= 0) cards.Place(original,index);
            }
            void Clear(bool drop = false)
            {
                scroll?.Stop();
                scroll = null;
                var active = pointer;
                pointer = null;
                owner.Deactivated -= Deactivate;
                if (dragging && original != null)
                {
                    if (cards.IsAttachedToVisualTree() && original.Parent == cards)
                    {
                        if (!drop) cards.Place(original,cards.Children.IndexOf(original));
                        cards.UpdateLayout();
                    }
                    if (rim != null) original.Children.Remove(rim);
                    rim = null;
                    cards.Repositioned = null;
                    cards.EndReorder();
                    Offset(original).Settle(Motion() && original.IsAttachedToVisualTree());
                }
                if (dragTip != null) { ToolTip.SetTip(source,dragTip); dragTip = null; }
                slots = [];
                dragging = false;
                slot = -1;
                if (original == null) { source.Opacity = 1; source.Cursor = null; }
                if (active?.Captured == source) active.Capture(null);
            }
            void Deactivate(object? sender,EventArgs args) => Clear();
            source.AddHandler(InputElement.PointerPressedEvent,(_,e) =>
            {
                if (pointer != null || e.GetCurrentPoint(source).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
                initial = source.PointToScreen(e.GetPosition(source));
                if (original != null)
                {
                    grab = e.GetPosition(original);
                    owner.Deactivated += Deactivate;
                }
                pointer = e.Pointer;
                pointer.Capture(source);
                source.Focus();
                e.Handled = true;
            },RoutingStrategies.Tunnel);
            source.PointerMoved += (_,e) =>
            {
                if (pointer != e.Pointer) return;
                // Read screen coordinates from the stationary window rather
                // than integrating deltas from the moving drag handle.
                var top = TopLevel.GetTopLevel(source)!;
                screen = top.PointToScreen(e.GetPosition(top));
                if (!dragging)
                {
                    if (Math.Abs(screen.X-initial.X)+Math.Abs(screen.Y-initial.Y)<7) return;
                    dragging = true;
                    if (original != null)
                    {
                        slots = cards.Children.Select(c => c.Bounds).ToArray();
                        cards.Repositioned = Reflow;
                        Offset(original).Lift();
                        rim = new Border
                        {
                            BorderThickness = new Thickness(1.5), BorderBrush = owner.Blue,
                            CornerRadius = new CornerRadius(HomeCornerRadius), Opacity = .72,
                            BoxShadow = BoxShadows.Parse("0 6 16 0 #410D2450"), IsHitTestVisible = false
                        };
                        original.Children.Add(rim);
                    }
                    else
                    {
                        source.Opacity = .55;
                        source.Cursor = new Cursor(StandardCursorType.SizeAll);
                    }
                    ToolTip.SetIsOpen(source,false);
                    dragTip = ToolTip.GetTip(source);
                    ToolTip.SetTip(source,null);
                    scroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(24) };
                    scroll.Tick += (_,_) => { if (dragging) Track(true); };
                    scroll.Start();
                }
                Track();
            };
            source.AddHandler(InputElement.PointerReleasedEvent,(_,e) =>
            {
                if (pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
                var pos = e.GetPosition(source);
                bool moved = dragging;
                if (moved)
                {
                    var top = TopLevel.GetTopLevel(source)!;
                    screen = top.PointToScreen(e.GetPosition(top));
                    Track();
                }
                int target = slot;
                Clear(target >= 0);
                e.Handled = true;
                if (!moved)
                {
                    if (new Rect(source.Bounds.Size).Contains(pos))
                        source.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else if (target >= 0)
                {
                    if (original != null) Move(original,target,dragged:true);
                    else
                    {
                        Put(item with { Hidden=false },Index(item) < 0 ? null : item,target);
                        ShowList();
                    }
                }
            },RoutingStrategies.Tunnel);
            source.PointerCaptureLost += (_,_) => { if (pointer != null) Clear(); };
            source.DetachedFromVisualTree += (_,_) => { if (pointer != null) Clear(); };
            source.AddHandler(InputElement.KeyDownEvent,(_,e) =>
            {
                if (pointer == null) return;
                if (e.Key == Key.Escape) { Clear(); e.Handled = true; }
                else if (e.Key is Key.Up or Key.Down) e.Handled = true;
            },RoutingStrategies.Tunnel);
        }
    }
}
