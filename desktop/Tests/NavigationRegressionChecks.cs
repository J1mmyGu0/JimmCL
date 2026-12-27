using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class NavigationRegressionChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        static FieldInfo Field(object owner, string name) =>
            owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Wait(Func<bool> done, string label)
        {
            var watch = Stopwatch.StartNew();
            while (!done() && watch.ElapsedMilliseconds < 4000) pump(5);
            require(done(), $"Navigation {scale}x {label}");
        }
        void Settle() => pump(motion ? 650 : 35);
        IEnumerable<TextBlock> Texts() => w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible);
        TextBlock? Read(string name) => Texts().FirstOrDefault(t => t.Name == name);
        var network = Field(w, "network").GetValue(w)!;
        var room = Field(network, "entering");
        var server = Field(network, "creating");
        var label = Field(network, "roomProgress");
        var previous = label.GetValue(network);
        require(room.GetValue(network) == null && server.GetValue(network) == null, "isolated online tasks");
        using var fakeRoom = new CancellationTokenSource();
        using var fakeServer = new CancellationTokenSource();
        try
        {
            w.OpenPage("online-tasks");
            Wait(() => Read("LabProgress")?.Text == "0", "empty room");
            Settle();
            var count = Read("LabProgress")!;
            room.SetValue(network, fakeRoom);
            server.SetValue(network, fakeServer);
            label.SetValue(network, "fixture-A");
            // Drive the same callback as the 300ms window timer in headless mode.
            w.RefreshTasks();
            Wait(() => count.Text == "1" && Read("LabSpeed")?.Text == "1" && Read("LabFile")?.Text == "0",
                "shared watcher updates task counters");
            label.SetValue(network, "fixture-B");
            w.RefreshTasks();
            Wait(() => Texts().Any(t => t.Text == "fixture-B"), "same count updates task description");
            w.ShowHome();
            Wait(() => !count.IsAttachedToVisualTree(), "detached counters");
            Settle();
            room.SetValue(network, null);
            server.SetValue(network, null);
            w.RefreshTasks();
            pump(350);
            require(count.Text == "1" && Field(w, "refreshOnlineTasks").GetValue(w) == null, "detached watcher released");
        }
        finally
        {
            room.SetValue(network, null);
            server.SetValue(network, null);
            label.SetValue(network, previous);
            w.RefreshTasks();
        }

        var list = new Border();
        var detail = new Border();
        var host = new Grid { Children = { list, detail } };
        var transition = new InstallTransition(host);
        w.ShowDetail("Fixture", host);
        Wait(() => host.IsAttachedToVisualTree(), "mount install host");
        Settle();
        transition.Switch(list, detail, false);
        if (motion)
        {
            Wait(() => list.Opacity is > 0 and < 1, "forward frame");
            var x = ((TranslateTransform)list.RenderTransform!).X;
            var opacity = list.Opacity;
            transition.Switch(detail, list, true);
            require(list.Opacity == opacity && ((TranslateTransform)list.RenderTransform!).X == x, "reverse preserves frame");
            var next = new Border();
            host.Children.Add(next);
            transition.Switch(list, next, false);
            require(!host.Children.Contains(detail) && list.Opacity == opacity, "rapid alternate detail");
            transition.Reset();
            Settle();
            require(host.Children.Count == 1 && list.Opacity == 1 && list.RenderTransform == null && list.IsHitTestVisible,
                "reset discards pending frames");
            host.Children.Add(detail);
            transition.Switch(list, detail, false);
        }
        Settle();
        require(!list.IsVisible && detail.IsHitTestVisible && detail.Opacity == 1, "detail completed");
        transition.Switch(detail, list, true);
        Settle();
        require(host.Children.Count == 1 && list.IsVisible && list.IsHitTestVisible && list.RenderTransform == null,
            "reverse completed");
        w.Back();
        Wait(() => !host.IsAttachedToVisualTree(), "install host closed");
        Settle();
    }
}
