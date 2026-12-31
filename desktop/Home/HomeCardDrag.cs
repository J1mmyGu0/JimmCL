using Avalonia;
using Avalonia.Controls;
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
        // Keep the drag local. Even when crossing windows, only the bound card
        // descriptor may move. The OS clipboard never receives custom markup.
        void WireDrag(Button source,HomeCardSpec item,MyCard? original)
        {
            IPointer? pointer = null;
            PixelPoint initial = default, screen = default;
            bool dragging = false;
            int slot = -1;
            DispatcherTimer? scroll = null;
            void Track()
            {
                marker.IsVisible = false;
                slot = -1;
                if (!View.IsAttachedToVisualTree() || !owner.IsVisible ||
                    owner.WindowState == WindowState.Minimized || !View.IsEffectivelyEnabled) return;
                var point = View.PointToClient(screen);
                if (!new Rect(View.Bounds.Size).Contains(point)) return;
                if (original == null && palette != null &&
                    new Rect(palette.Bounds.Size).Contains(palette.PointToClient(screen))) return;
                var y = point.Y;
                int count = cards.Children.Count;
                if (View.TranslatePoint(point,cards) is not { } local) return;
                int i = cards.DropIndex(local);
                double width = Math.Max(0,(cards.Bounds.Width - cards.Gap * (cards.ColumnCount - 1)) / cards.ColumnCount);
                var position = new Point(0,-cards.Gap / 2);
                if (i < count)
                {
                    var bounds = cards.Children[i].Bounds;
                    position = new Point(bounds.Left,bounds.Top - cards.Gap / 2);
                }
                else if (count > 0)
                {
                    var bounds = cards.Children[^1].Bounds;
                    position = cards.ColumnCount == 2 && count % 2 == 1
                        ? new Point(width + cards.Gap,bounds.Top - cards.Gap / 2)
                        : new Point(0,bounds.Bottom + cards.Gap / 2);
                }
                if (cards.TranslatePoint(position,View) is not { } line) return;
                slot = i;
                marker.Width = width;
                marker.RenderTransform = new TranslateTransform(line.X,Math.Clamp(line.Y,1,Math.Max(1,View.Bounds.Height-4)));
                marker.IsVisible = true;
                if (y < 28 || y > View.Bounds.Height-28)
                    View.Offset = new Vector(0,Math.Max(0,View.Offset.Y+(y < 28 ? -13 : 13)));
            }
            void Clear()
            {
                scroll?.Stop();
                scroll = null;
                marker.IsVisible = false;
                pointer = null;
                dragging = false;
                source.Opacity = 1;
                source.Cursor = original == null ? null : new Cursor(StandardCursorType.SizeAll);
            }
            source.AddHandler(InputElement.PointerPressedEvent,(_,e) =>
            {
                if (pointer != null || e.GetCurrentPoint(source).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
                initial = source.PointToScreen(e.GetPosition(source));
                pointer = e.Pointer;
                pointer.Capture(source);
                source.Focus();
                e.Handled = true;
            },RoutingStrategies.Tunnel);
            source.PointerMoved += (_,e) =>
            {
                if (pointer != e.Pointer) return;
                screen = source.PointToScreen(e.GetPosition(source));
                if (!dragging)
                {
                    if (Math.Abs(screen.X-initial.X)+Math.Abs(screen.Y-initial.Y)<7) return;
                    dragging = true;
                    source.Opacity = .55;
                    source.Cursor = new Cursor(StandardCursorType.SizeAll);
                    ToolTip.SetIsOpen(source,false);
                    scroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(32) };
                    scroll.Tick += (_,_) => Track();
                    scroll.Start();
                }
                Track();
            };
            source.AddHandler(InputElement.PointerReleasedEvent,(_,e) =>
            {
                if (pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
                var pos = e.GetPosition(source);
                screen = source.PointToScreen(pos);
                bool moved = dragging;
                if (moved) Track();
                int target = slot;
                Clear();
                e.Pointer.Capture(null);
                e.Handled = true;
                if (!moved)
                {
                    if (new Rect(source.Bounds.Size).Contains(pos))
                        source.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else if (target >= 0)
                {
                    if (original != null)
                        Move(original,target > cards.Children.IndexOf(original) ? target-1 : target);
                    else
                    {
                        Put(item with { Hidden=false },Index(item) < 0 ? null : item,target);
                        ShowList();
                    }
                }
            },RoutingStrategies.Tunnel);
            source.PointerCaptureLost += (_,_) => { if (pointer != null) Clear(); };
            source.DetachedFromVisualTree += (_,_) => { if (pointer != null) Clear(); };
            source.KeyDown += (_,e) =>
            {
                if (pointer == null || e.Key != Key.Escape) return;
                var active = pointer;
                Clear();
                active.Capture(null);
                e.Handled = true;
            };
        }
    }
}
