using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace JimmCL.Desktop.Clients;

internal static class UiKit
{
    public static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#2F7DD3"));
    public static readonly IBrush Danger = new SolidColorBrush(Color.Parse("#C94444"));
    public static readonly IBrush Success = new SolidColorBrush(Color.Parse("#2E8B57"));
    public static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#B87916"));
    public static readonly IBrush CardBorder = new SolidColorBrush(Color.Parse("#33808080"));
    public static readonly IBrush SoftBorder = new SolidColorBrush(Color.Parse("#22808080"));
    public static readonly IBrush CardFill = new SolidColorBrush(Color.Parse("#0C808080"));
    public static readonly IBrush TagFill = new SolidColorBrush(Color.Parse("#1A808080"));

    public static StackPanel Stack(double spacing = 8, Thickness? margin = null) =>
        new() { Spacing = spacing, Margin = margin ?? default };

    public static WrapPanel Wrap(Thickness? margin = null) =>
        new() { Orientation = Orientation.Horizontal, Margin = margin ?? default };

    public static Border Card(Control content, string? title = null, double bottomMargin = 12)
    {
        var body = new StackPanel { Spacing = 8 };
        if (!string.IsNullOrWhiteSpace(title))
            body.Children.Add(new TextBlock
            {
                Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
        body.Children.Add(content);
        return new Border
        {
            Child = body,
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, bottomMargin),
            CornerRadius = new CornerRadius(8),
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            Background = CardFill
        };
    }

    public static Border RowCard(Control child)
    {
        return new Border
        {
            Child = child,
            Padding = new Thickness(10, 8),
            Margin = new Thickness(0, 0, 0, 6),
            CornerRadius = new CornerRadius(6),
            BorderBrush = SoftBorder,
            BorderThickness = new Thickness(1),
            Background = Brushes.Transparent
        };
    }

    public static TextBlock Body(string text, bool strong = false, double size = 13)
    {
        return new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = size,
            FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal
        };
    }

    public static TextBlock Muted(string text, double size = 12)
    {
        return new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = size,
            Opacity = 0.72
        };
    }

    public static Button Button(string text, bool primary = false, bool danger = false)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 6, 6),
            VerticalAlignment = VerticalAlignment.Center
        };
        if (primary)
        {
            button.Background = Accent;
            button.Foreground = Brushes.White;
        }
        else if (danger)
        {
            button.Background = Danger;
            button.Foreground = Brushes.White;
        }
        return button;
    }

    public static Border Tag(string text)
    {
        return new Border
        {
            Child = new TextBlock { Text = text, FontSize = 11, Opacity = 0.85 },
            Background = TagFill,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2),
            Margin = new Thickness(0, 0, 4, 4)
        };
    }

    public static string Category(DesktopContext context, string category)
    {
        return category.Trim().ToLowerInvariant() switch
        {
            "utility" => context.T("实用", "Utility", "實用"),
            "game-mechanics" => context.T("游戏机制", "Game mechanics", "遊戲機制"),
            "technology" => context.T("科技", "Technology", "科技"),
            "adventure" => context.T("冒险", "Adventure", "冒險"),
            "equipment" => context.T("装备与工具", "Equipment", "裝備與工具"),
            "decoration" => context.T("装饰", "Decoration", "裝飾"),
            "storage" => context.T("仓储", "Storage", "倉儲"),
            "food" => context.T("食物与烹饪", "Food", "食物與烹飪"),
            "social" => context.T("社交", "Social", "社交"),
            "worldgen" => context.T("世界生成", "World generation", "世界生成"),
            "library" => context.T("支持库", "Library", "支援庫"),
            "management" => context.T("管理", "Management", "管理"),
            "transportation" => context.T("运输", "Transportation", "運輸"),
            "magic" => context.T("魔法", "Magic", "魔法"),
            "mobs" => context.T("生物", "Mobs", "生物"),
            "optimization" => context.T("性能优化", "Optimization", "效能最佳化"),
            _ => category
        };
    }

    public static string Count(DesktopContext context, long count)
    {
        if (string.Equals(context.Language, "en-US", StringComparison.OrdinalIgnoreCase))
            return count.ToString("N0", CultureInfo.InvariantCulture);
        if (count > 100_000_000)
            return Math.Round(count / 100_000_000.0, 2).ToString("0.##", CultureInfo.InvariantCulture) +
                " " + context.T("亿", "", "億");
        if (count > 100_000)
            return Math.Floor(count / 10_000.0).ToString("0", CultureInfo.InvariantCulture) +
                " " + context.T("万", "", "萬");
        return count.ToString(CultureInfo.InvariantCulture);
    }

    public static string Size(long bytes)
    {
        if (bytes < 0) return "";
        if (bytes >= 1024L * 1024 * 1024)
            return (bytes / (1024.0 * 1024 * 1024)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        if (bytes >= 1024L * 1024)
            return (bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= 1024)
            return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        return bytes.ToString(CultureInfo.InvariantCulture) + " B";
    }

    public static string Speed(long bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return "";
        return Size(bytesPerSecond) + "/s";
    }

    public static bool IsSafeHttpLink(string? value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }

    public static void OpenUrl(string? value)
    {
        if (!IsSafeHttpLink(value)) return;
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(value!) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    public static void OpenExplorer(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            bool isFile = File.Exists(path);
            if (!isFile && !Directory.Exists(path)) Directory.CreateDirectory(path);
            if (OperatingSystem.IsWindows())
            {
                var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                info.Arguments = isFile ? "/select,\"" + path + "\"" : "\"" + path + "\"";
                using Process? process = Process.Start(info);
            }
            else if (OperatingSystem.IsMacOS())
            {
                var info = new ProcessStartInfo("open") { UseShellExecute = false };
                if (isFile) info.ArgumentList.Add("-R");
                info.ArgumentList.Add(isFile ? path : Path.GetFullPath(path));
                using Process? process = Process.Start(info);
            }
            else
            {
                string target = isFile ? Path.GetDirectoryName(path) ?? path : path;
                var info = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
                info.ArgumentList.Add(target);
                using Process? process = Process.Start(info);
            }
        }
        catch
        {
        }
    }

    public static Bitmap? TryBitmap(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            return new Bitmap(path);
        }
        catch
        {
            return null;
        }
    }

    public static ScrollViewer Scroll(Control content)
    {
        return new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }
}

internal sealed class OperationPanel
{
    private readonly DesktopContext context;
    private readonly TextBlock label = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly ProgressBar bar = new() { Minimum = 0, Maximum = 100, Height = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button cancel;

    public StackPanel Root { get; }
    public event Action? CancelRequested;

    public OperationPanel(DesktopContext context)
    {
        this.context = context;
        cancel = new Button
        {
            Content = context.T("取消", "Cancel", "取消"),
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        cancel.Click += (_, _) => CancelRequested?.Invoke();
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(bar);
        Grid.SetColumn(cancel, 1);
        row.Children.Add(cancel);
        Root = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(16, 0, 16, 8),
            IsVisible = false,
            Children =
            {
                new Border
                {
                    Child = new StackPanel { Spacing = 5, Children = { label, row } },
                    Padding = new Thickness(12, 8),
                    BorderBrush = UiKit.CardBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Background = UiKit.CardFill
                }
            }
        };
    }

    public void Show(string message)
    {
        Root.IsVisible = true;
        label.Text = message;
        bar.Value = 0;
        bar.IsIndeterminate = false;
        cancel.IsEnabled = true;
        cancel.Content = context.T("取消", "Cancel", "取消");
    }

    public void SetMessage(string message)
    {
        if (!string.IsNullOrWhiteSpace(message)) label.Text = message;
    }

    public void SetPercent(double? fraction)
    {
        if (fraction is null || double.IsNaN(fraction.Value)) return;
        bar.IsIndeterminate = false;
        bar.Value = Math.Clamp(fraction.Value * 100.0, 0, 100);
    }

    public void SetIndeterminate(bool value)
    {
        bar.IsIndeterminate = value;
    }

    public void ShowCancelling()
    {
        cancel.IsEnabled = false;
        label.Text = context.T("正在取消……", "Cancelling...", "正在取消……");
    }

    public void Hide()
    {
        Root.IsVisible = false;
        bar.IsIndeterminate = false;
        cancel.IsEnabled = true;
    }
}

internal sealed class InputOverlay
{
    private readonly TextBlock title = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox box = new();
    private readonly Grid panel = new() { Background = new SolidColorBrush(Color.Parse("#66000000")), IsVisible = false };
    private TaskCompletionSource<string?>? completion;

    public Control Panel => panel;

    public InputOverlay(DesktopContext context)
    {
        var save = UiKit.Button(context.T("确定", "OK", "確定"), primary: true);
        var cancel = UiKit.Button(context.T("取消", "Cancel", "取消"));
        save.Click += (_, _) => Finish(box.Text?.Trim());
        cancel.Click += (_, _) => Finish(null);
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(save);
        actions.Children.Add(cancel);
        var card = new Border
        {
            Width = 380,
            MaxWidth = 380,
            Padding = new Thickness(18),
            CornerRadius = new CornerRadius(8),
            BorderBrush = UiKit.CardBorder,
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.Parse("#F0F0F0")),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Spacing = 10, Children = { title, box, actions } }
        };
        panel.Children.Add(card);
    }

    public Task<string?> ShowAsync(string titleText, string initial)
    {
        completion?.TrySetResult(null);
        var next = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        completion = next;
        title.Text = titleText;
        box.Text = initial ?? "";
        panel.IsVisible = true;
        try { box.Focus(); } catch { }
        return next.Task;
    }

    private void Finish(string? value)
    {
        panel.IsVisible = false;
        TaskCompletionSource<string?>? pending = completion;
        completion = null;
        pending?.TrySetResult(value);
    }
}
