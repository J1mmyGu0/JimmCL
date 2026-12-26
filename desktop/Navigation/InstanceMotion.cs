using Avalonia.Controls;
using JimmCL.Desktop.Navigation;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // A Grid keeps the actual cards visible to PageMotion.Targets on entry and
    // Back. An opaque ContentControl would animate the whole page as one item.
    sealed class InstancePane : Grid
    {
        readonly MainWindow owner;
        string? mounted;
        Task? exit;
        int generation;

        internal InstancePane(MainWindow owner)
        {
            this.owner = owner;
            Name = "PanVersionRight";
            DetachedFromVisualTree += (_, _) =>
            {
                generation++;
                exit = null;
                PageMotion.Reset(this);
                Opacity = 1;
                IsHitTestVisible = true;
            };
        }

        internal void BeginLoad()
        {
            generation++;
            IsHitTestVisible = false;
            if (exit != null) PageMotion.Resume(this);
            exit = null;
            Opacity = 1;
        }

        // PageInstanceLeft.PageChange uses 130 ms for exit and 30 ms for layout.
        // Repeated clicks share that exit. Only the most recent request may mount.
        internal async Task Switch(string key, Control next, bool refresh = false)
        {
            int ticket = ++generation;
            bool animate = owner.S.Animations && !owner.changingPage && TopLevel.GetTopLevel(this) != null;
            if (mounted == key && !refresh)
            {
                exit = null;
                IsHitTestVisible = true;
                bool waiting = Opacity == 0;
                Opacity = 1;
                if (!animate) PageMotion.Reset(this);
                else if (waiting) PageMotion.Enter(this, false);
                else PageMotion.Resume(this);
                return;
            }
            if (animate && Children.Count > 0)
            {
                IsHitTestVisible = false;
                if (exit == null)
                {
                    PageMotion.Exit(this, false);
                    exit = Task.Delay(130);
                }
                await exit;
                if (ticket != generation) return;
                exit = null;
                if (owner.disposed || owner.changingPage) return;
            }
            PageMotion.Reset(this);
            Children.Clear();
            mounted = key;
            Children.Add(next);
            if (animate && owner.S.Animations)
            {
                IsHitTestVisible = false;
                Opacity = 0;
                await Task.Delay(30);
                if (ticket != generation) return;
                Opacity = 1;
                if (!owner.disposed && !owner.changingPage) PageMotion.Enter(this, false);
            }
            IsHitTestVisible = true;
            Opacity = 1;
        }
    }
}
