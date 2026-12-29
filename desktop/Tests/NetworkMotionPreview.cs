using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using JimmCL.Desktop;

internal static class NetworkMotionPreview
{
    // Optional native frame capture. Preserve presentation timestamps and
    // encode after closing so PNG compression cannot slow the animation.
    internal static void Capture(MainWindow main,DesktopSettings config,Button open,Action tick)
    {
        var directory = Environment.GetEnvironmentVariable("JIMMCL_NETWORK_FRAMES");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        var frames = new List<(long Time,Bitmap Image)>();
        var animated = config.Animations;
        try
        {
            config.Animations = true;
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var window = main.FriendsWindow!;
            var clock = Stopwatch.StartNew();
            bool closing = false;
            long previous = -100;
            void Sample(TimeSpan stamp)
            {
                if (window != main.FriendsWindow || !window.IsVisible) return;
                var time = clock.ElapsedMilliseconds;
                if (time - previous >= 12 && (time <= 700 || time >= 1400 || frames.Count == 0))
                {
                    if (window.GetLastRenderedFrame() is { } bitmap)
                    {
                        frames.Add((time,bitmap));
                        previous = time;
                    }
                }
                window.RequestAnimationFrame(Sample);
            }
            window.RequestAnimationFrame(Sample);
            while (window.IsVisible && clock.ElapsedMilliseconds < 3000)
            {
                tick();
                if (clock.ElapsedMilliseconds >= 1450 && !closing)
                {
                    closing = true;
                    window.Close();
                }
            }
            foreach (var frame in frames)
            {
                using var stream = File.Create(Path.Combine(directory,$"{frame.Time:D5}.png"));
                frame.Image.Save(stream,new PngBitmapEncoderOptions());
            }
        }
        finally
        {
            config.Animations = animated;
            foreach (var frame in frames) frame.Image.Dispose();
        }
    }
}
