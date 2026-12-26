using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Navigation;

internal static class RenderChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        // Scrolling content may have its own scrollbar before the page bar in
        // visual-tree order. Neither it nor a row may inherit the page motion.
        var rows = new StackPanel();
        for (int i = 0; i < 256; i++) rows.Children.Add(new Border { Height = 20 });
        var nested = new ScrollViewer { Height = 100, Content = rows };
        var card = new MyCard { Height = 980, Child = nested, Opacity = .9 };
        var view = new ScrollViewer { Content = card };
        var mount = w.SwitchPage(view, false, () => { });
        Wait(() => mount.IsCompletedSuccessfully && view.IsArrangeValid, "mount nested viewers");
        PageMotion.Reset(view);
        static ScrollBar VisibleBar(ScrollViewer viewer) =>
            viewer.GetTemplateDescendants().OfType<ScrollBar>().Single(b => b.IsVisible);
        var outerBar = VisibleBar(view);
        var innerBar = VisibleBar(nested);
        var outerTransform = outerBar.RenderTransform;
        var innerTransform = innerBar.RenderTransform;
        var cardTransform = card.RenderTransform;
        bool Restored() => ReferenceEquals(card.RenderTransform, cardTransform) &&
            ReferenceEquals(outerBar.RenderTransform, outerTransform) && Math.Abs(card.Opacity - .9) < .001;

        PageMotion.Enter(view, false);
        if (motion)
        {
            require(outerBar.RenderTransform is TranslateTransform { X: > 0 }, "page scrollbar missed its entry");
            require(card.Opacity < .9, "card skipped entry");
            pump(35);
            PageMotion.Exit(view, false);
            pump(18);
            PageMotion.Resume(view);
            Wait(Restored, "resume from a partially hidden frame");
        }
        else require(Restored(), "disabled page motion changed the card or scrollbar");
        require(ReferenceEquals(innerBar.RenderTransform, innerTransform), "page motion moved a nested scrollbar");

        PageMotion.Exit(view, false);
        if (motion) Wait(() => card.Opacity == 0, "page exit");
        else require(Restored(), "disabled page motion delayed exit");
        require(ReferenceEquals(innerBar.RenderTransform, innerTransform), "page exit moved a nested scrollbar");
        PageMotion.Reset(view);
        require(Restored(), "page reset lost original opacity or transforms");
        w.ShowHome();
        Wait(() => !view.IsAttachedToVisualTree(), "return home");
        pump(motion ? 520 : 16);

        void Wait(Func<bool> ready, string step)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.ElapsedMilliseconds < 3000) pump(10);
            require(ready(), "render checks: " + step);
        }
    }
}
