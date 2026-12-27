using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class ExtraChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture,
        Action<int> pump, Action<Button> click, Action<bool,string> require)
    {
        void Wait(Func<bool> ready, string message)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.ElapsedMilliseconds < 3500) pump(12);
            require(ready(), $"Extra button at {scale}x: {message}");
        }
        var extras = w.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("extra")).ToList();
        var button = extras.Single(b => b.Name == "BtnExtraDownload");
        require(extras.Count == 3 && extras.All(b => b.StyleKey == typeof(Button)),
            "all floating buttons must match the shared Button styles");
        var completion = new TaskCompletionSource();
        var operation = w.Run(_ => completion.Task);
        try
        {
            // Same byte reports as Horizon, with no file or HTTP operations.
            var transfer = w.TaskProgress();
            transfer.BeginBatch(1);
            transfer.FileProgress(2048,4096);
            w.RefreshTasks();
            pump(motion ? 325 : 30);
            Border Layer(string name) => button.GetVisualDescendants().OfType<Border>().Single(b => b.Name == name);
            var face = Layer("PanColor");
            var fill = Layer("PanProgress");
            var wave = Layer("Ribble");
            if (motion)
            {
                require(wave.IsVisible && wave.RenderTransform is ScaleTransform { ScaleX: > 1 },
                    "missing new-transfer ripple");
                capture("extra-ripple");
                pump(740);
            }
            Color Palette(int index) => (Color)Application.Current!.Resources[$"ColorObject{index}"]!;
            bool ColorIs(int index) => face.Background is ISolidColorBrush brush && brush.Color == Palette(index);
            require(button.IsEffectivelyVisible && !wave.IsVisible && !operation.IsCompleted &&
                button.Bounds.Size == new Size(40,50) && face.Bounds.Size == new Size(40,40) &&
                face.CornerRadius == new CornerRadius(20) && face.BoxShadow.Count == 1 && ColorIs(3),
                "task icon must have a 40 DIP blue circular surface and shadow");
            require(fill.IsVisible && fill.Clip is RectangleGeometry { Rect: { Y: 20, Height: 20 } },
                "single-file byte progress must fill the bottom half");
            capture("extra-download");
            transfer.BeginBatch(0);
            w.RefreshTasks();
            require(!fill.IsVisible, "unknown batch retained the previous fill");
            transfer.BeginBatch(4);
            transfer.CompleteFile();
            w.RefreshTasks();
            require(fill.IsVisible && fill.Clip is RectangleGeometry { Rect: { Y: 30, Height: 10 } } &&
                !wave.IsVisible, "file progress must not retrigger the transfer ripple");
            var center = face.TranslatePoint(new Point(20,20),w)!.Value;
            w.MouseMove(center);
            Wait(() => ColorIs(4), "hover tint");
            w.MouseDown(center,MouseButton.Left);
            pump(motion ? 120 : 24);
            require(button.Content is Grid { RenderTransform: ScaleTransform { ScaleX: < .96 } },
                "press should animate only the inner circle");
            capture("extra-press");
            w.MouseUp(center,MouseButton.Left);
            w.MouseMove(new Point(70,100));
            Wait(() => !button.IsEffectivelyVisible && w.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.IsEffectivelyVisible && t.Text == "总进度"), "open task manager");
            pump(motion ? 550 : 25);
            click(w.GetVisualDescendants().OfType<Button>().First(b =>
                b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "返回"));
            Wait(() => button.IsEffectivelyVisible && button.IsHitTestVisible, "return to active download");
            pump(motion ? 625 : 25);
            require(!operation.IsCompleted && fill.IsVisible && !wave.IsVisible,
                "task manager navigation restarted a transfer or lost progress");
        }
        finally { completion.TrySetResult(); }
        Wait(() => operation.IsCompletedSuccessfully && !button.IsEffectivelyVisible, "completed task did not collapse");
    }
}
