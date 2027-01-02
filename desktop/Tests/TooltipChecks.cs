using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop.Navigation;

internal static class TooltipChecks
{
    public static void Run(Action<bool, string> require)
    {
        void Pump(int ms)
        {
            var until = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(4);
            } while (until.ElapsedMilliseconds < ms);
        }
        (Window Window, ToolTip Tip) Open(object content, double fontSize = 12.5)
        {
            var tip = new ToolTip { Content = content, FontSize = fontSize };
            var window = new Window { Content = new Canvas { Children = { tip } }, Width = 800, Height = 300 };
            window.SetRenderScaling(1.75);
            window.Show();
            Pump(60);
            return (window, tip);
        }
        // This was the reproducible trailing-glyph failure before the shared
        // tooltip template: at 1.75x the popup is 115/1.75 DIP wide, then the
        // Win32 popup resize floors the width and Fluent's Wrap template moves
        // the final glyph to a second, clipped line.
        foreach (string sample in new[] { "詳細設定", "版本选择", "开始下载" })
        {
            var (window, tip) = Open(sample, 11.8);
            var text = tip.GetVisualDescendants().OfType<TooltipText>().Single();
            require(text.Text == sample && text.TextWrapping == TextWrapping.NoWrap &&
                    text.TextLayout.TextLines.Count == 1,
                $"short tooltip '{sample}' uses the shared no-wrap template");
            double desired = tip.DesiredSize.Width;
            double truncated = Math.Floor(desired * 1.75) / 1.75;
            require(truncated < desired, $"short tooltip '{sample}' has a real subpixel width truncation at 1.75x");
            tip.Width = truncated;
            Pump(60);
            require(text.TextWrapping == TextWrapping.NoWrap && text.Text == sample &&
                    text.TextLayout.TextLines.Count == 1,
                $"short tooltip '{sample}' keeps its final glyph on the only visible line after fractional width truncation");
            window.Close();
        }

        const string longText = "This tooltip is deliberately long enough to wrap onto several lines at the Fluent tooltip's maximum width, and it must keep every trailing word visible.";
        var (longWindow, longTip) = Open(longText);
        var longBlock = longTip.GetVisualDescendants().OfType<TooltipText>().Single();
        require(longBlock.Text == longText && longBlock.TextWrapping == TextWrapping.Wrap &&
                longBlock.TextLayout.TextLines.Count > 1,
            "long string tooltips still use wrapping instead of stretching across the screen");
        int lines = longBlock.TextLayout.TextLines.Count;
        int glyphs = longBlock.TextLayout.TextLines.Sum(line => line.Length);
        double naturalWidth = longTip.DesiredSize.Width;
        longTip.Width = Math.Floor(naturalWidth * 1.75) / 1.75;
        Pump(60);
        require(longBlock.TextWrapping == TextWrapping.Wrap &&
                longBlock.TextLayout.TextLines.Count == lines &&
                longBlock.TextLayout.TextLines.Sum(line => line.Length) == glyphs,
            "wrapped tooltips keep all lines and the last word after fractional popup width truncation");
        longWindow.Close();

        var versionTip = new TextBlock { Text = "26.2", TextWrapping = TextWrapping.NoWrap };
        var (existingWindow, existingTooltip) = Open(versionTip);
        require(ReferenceEquals(existingTooltip.Content, versionTip) &&
                existingTooltip.GetVisualDescendants().OfType<TextBlock>().Contains(versionTip) &&
                versionTip.TextWrapping == TextWrapping.NoWrap,
            "already-customized TextBlock tooltip content is passed through unchanged");
        existingWindow.Close();

        var (dynamicWindow, dynamicTip) = Open("Refresh");
        dynamicTip.Content = "Settings";
        Pump(60);
        var dynamicBlock = dynamicTip.GetVisualDescendants().OfType<TooltipText>().Single();
        require(dynamicBlock.Text == "Settings" && dynamicBlock.TextWrapping == TextWrapping.NoWrap,
            "changing a ToolTip's string content updates the adaptive text block");
        dynamicWindow.Close();

        var button = new Button { Content = "Hover me" };
        ToolTip.SetTip(button, "Settings");
        var valueWindow = new Window { Content = button, Width = 300, Height = 100 };
        valueWindow.Show();
        Pump(30);
        require(ToolTip.GetTip(button) as string == "Settings",
            "the global content template leaves the original ToolTip.Tip string value intact");
        valueWindow.Close();
    }
}
