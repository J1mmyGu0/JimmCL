using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class CardMotionChecks
{
    private sealed class CountLayout : Border
    {
        internal int Measures, Arranges;
        protected override Size MeasureOverride(Size size) { Measures++; return base.MeasureOverride(size); }
        protected override Size ArrangeOverride(Size size) { Arranges++; return base.ArrangeOverride(size); }
    }

    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        int built = 0;
        var shortList = new StackPanel();
        var nested = MyCard.Collapsible("Nested", shortList, populate: () =>
        {
            built++;
            for (int i = 0; i < 10; i++) shortList.Children.Add(Row(i));
        });
        var parent = new MyCard { Child = nested };
        var longList = new StackPanel();
        for (int i = 0; i < 62; i++) longList.Children.Add(Row(i));
        var large = MyCard.Collapsible("Long list", longList);
        // Count the actual header+body layout, not just the individual rows.
        var content = large.Child;
        large.Child = null;
        var probe = new CountLayout { Child = content };
        large.Child = probe;
        var stack = new StackPanel { Margin = new Thickness(25), Spacing = 15, Children = { parent, large } };
        var view = new ScrollViewer { Content = stack };
        var mount = w.SwitchPage(view, false, () => { });
        Wait(() => mount.IsCompletedSuccessfully, "mounted");
        pump(motion ? 620 : 24);

        int parentWrites = 0;
        parent.PropertyChanged += (_, e) =>
        {
            if (e.Property == MyCard.HeightProperty) parentWrites++;
        };
        Change(large, true, 2520);
        Change(large, false, 40);
        Change(nested, true, 440);
        Change(nested, false, 40);
        require(parentWrites == 0, "nested resize triggered a second animation");

        // Reverse both animations before either one settles. An asynchronously
        // appended row must survive the handoff and the last target must win.
        nested.Expand(true);
        large.Expand(true);
        pump(32);
        nested.Expand(false);
        large.Expand(false);
        pump(18);
        nested.Expand(true);
        pump(15);
        shortList.Children.Add(Row(10));
        Wait(() => Settled(nested, 480) && Settled(large, 40), "rapid changes, sibling collapse and late content");
        require(built == 1 && parentWrites == 0 && Math.Abs(parent.Bounds.Height - 480) < 1,
            "lazy content rebuilt or enclosing card fought the resize");
        capture("card-nested");
        pump(80);
        shortList.Children.Add(Row(11));
        pump(40);
        Wait(() => Settled(nested, 520) && Math.Abs(parent.Bounds.Height - 520) < 1 && double.IsNaN(parent.Height),
            "async content did not settle in nested cards");

        large.Expand(true);
        pump(20);
        stack.Children.Remove(large);
        require(large.IsExpanded && double.IsNaN(large.Height), "detached card kept a transient height");
        stack.Children.Add(large);
        Wait(() => Settled(large, 2520), "reattached open card");
        large.Expand(false);
        Wait(() => Settled(large, 40), "reattached card closed");
        w.ShowHome();
        Wait(() => !view.IsAttachedToVisualTree(), "home restored");
        pump(motion ? 620 : 24);

        static TextBlock Row(int i) => new() { Text = "Row " + i, Height = 40, Padding = new Thickness(20, 8) };
        static bool Settled(MyCard card, double height) =>
            Math.Abs(card.Bounds.Height - height) < 1 &&
            (height == 40 ? !card.IsExpanded && card.Height == 40 : card.IsExpanded && double.IsNaN(card.Height));
        void Change(MyCard card, bool expand, double end)
        {
            var frames = new List<double>();
            void Changed(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == Visual.BoundsProperty) frames.Add(card.Bounds.Height);
            }
            probe.Measures = probe.Arranges = 0;
            card.PropertyChanged += Changed;
            var timer = Stopwatch.StartNew();
            card.Expand(expand);
            if (!motion) require(expand ? double.IsNaN(card.Height) : card.Height == 40, "disabled motion was delayed");
            bool shot = false;
            Wait(() =>
            {
                if (motion && !shot && card == large && card.Bounds.Height is > 80 and < 520)
                {
                    shot = true;
                    capture(expand ? "card-opening" : "card-closing");
                }
                return Settled(card, end);
            }, expand ? "open" : "close");
            card.PropertyChanged -= Changed;
            if (motion) require(frames.Distinct().Count() > 1, "card jumped directly to destination");
            require(frames.Zip(frames.Skip(1)).All(pair => expand ? pair.First <= pair.Second : pair.First >= pair.Second),
                "card moved backwards");
            if (card == large)
                require(probe.Measures <= 3 && probe.Arranges <= 3, "content layout was repeated on every frame");
            Console.WriteLine($"Card {scale}x → {end}, {frames.Count} frames, {timer.ElapsedMilliseconds} ms, long-list layouts={probe.Measures}/{probe.Arranges}, parent writes={parentWrites}");
        }
        void Wait(Func<bool> ready, string label)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 3500) pump(5);
            require(ready(), $"Card {scale}x {label}");
        }
    }
}
