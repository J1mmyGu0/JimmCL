using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace JimmCL.Desktop;

// Adapted from PCL-Community/PCL-CE TaskManagerHost.cs, PageSpeedLeft.axaml(.cs),
// PageSpeedLeftViewModel.cs and PageSpeedRight.axaml(.cs) (Apache-2.0; see NOTICE.md for changes),
// with the layout/behavior of JimmCL WPF Pages/PageSpeedLeft and Pages/PageSpeedRight.
// Share the original 300 ms watcher between the transfer and the multiplayer card.
public sealed partial class MainWindow
{
    private const string TaskCancelIconData =
        "M2,0 L0,2 8,10 0,18 2,20 10,12 18,20 20,18 12,10 20,2 18,0 10,8 2,0Z";

    private ExtraButton? taskExtraButton;
    private Game.TaskTransfer? extraTransfer;
    private Control? taskManagerView;
    private StackPanel? taskCards;
    private MyCard? taskNetworkCard;
    private Func<(int Rooms, int Servers, int Tunnels)>? refreshNetworkCard;
    private (int Rooms, int Servers, int Tunnels)? taskNetworkSummary;
    private Action? refreshOnlineTasks;
    private TaskCounter? progressCounter, speedCounter, fileCounter;
    private MyCard? taskDownloadCard;
    private TextBlock? taskCardProgress, taskCardStatus;
    private Button? taskCardCancel;
    private CancellationTokenSource? taskCardOperation;
    private double taskLastSpeed;
    private long taskSpeedTimestamp;

    private sealed class TaskCounter(TextBlock title, TextBlock value)
    {
        string caption = "";

        internal void RefreshLabel()
        {
            title.Text = title.GetValue(SidebarCollapsedProperty) ? caption.Replace(' ','\n') : caption;
        }

        internal void Show(string label, string text)
        {
            if (caption == label && value.Text == text) return;
            if (caption != label)
            {
                caption = label;
                RefreshLabel();
            }
            value.Text = text;
            ToolTip.SetTip(value,label + " · " + text);
        }
    }

    private bool IsTaskManagerOpen() =>
        taskManagerView != null && ReferenceEquals(page.Content, taskManagerView);

    private void OpenTaskManager()
    {
        if (disposed || !accepted || changingPage || IsTaskManagerOpen()) return;
        var view = BuildTaskManager();
        taskManagerView = view;
        SyncTaskPage();
        // Update the floating button when the page actually changes, even
        // when no transfer reports arrive during the navigation animation.
        view.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(RefreshTasks);
        view.DetachedFromVisualTree += (_, _) => Dispatcher.UIThread.Post(RefreshTasks);
        ShowDetail(T("任务管理", "Tasks", "工作管理"),view);
    }

    // Integration contract: call on the UI thread after changing status.Text and after
    // assigning/clearing MainWindow.operation in Run. Calls from other threads are posted.
    internal void RefreshTasks()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshTasks);
            return;
        }
        if (disposed) return;

        bool open = IsTaskManagerOpen();
        if (taskExtraButton != null)
        {
            bool active = operation != null && !quietOperation;
            var transfer = active ? taskTransfer : null;
            taskExtraButton.Show((active || network.HasTasks) && !open,S.Animations);
            if (!open)
            {
                taskExtraButton.SetProgress(transfer?.Fraction);
                if (transfer != null && transfer != extraTransfer) taskExtraButton.Ribble();
            }
            extraTransfer = transfer;
        }
        if (!open)
        {
            refreshOnlineTasks?.Invoke();
            if (taskManagerView != null && !changingPage) ClearTaskManager();
            return;
        }

        SyncTaskPage();
        if ((operation == null || quietOperation) && !network.HasTasks && !changingPage)
        {
            var view = taskManagerView;
            ClearTaskManager();
            if (view != null && ReferenceEquals(page.Content, view)) Back();
        }
    }

    private Grid BuildTaskSummary(out TaskCounter progress, out TaskCounter speed, out TaskCounter files)
    {
        var counters = new Grid
        {
            RowDefinitions = new RowDefinitions("1*,Auto,Auto,Auto,0.6*,Auto,Auto,Auto,0.6*,Auto,Auto,Auto,1*")
        };
        var resources = Application.Current!.Resources;
        var edge = (Color)resources["ColorObjectBg1"]!;
        var accent = (Color)resources["ColorObject3"]!;
        var lineBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0,.5,RelativeUnit.Relative),
            EndPoint = new RelativePoint(1,.5,RelativeUnit.Relative),
            GradientStops = [new(edge,0),new(accent,.02),new(accent,.98),new(edge,1)]
        };
        TaskCounter AddCounter(string name, int labelRow)
        {
            var label = new TextBlock
            {
                Name = "Title" + name, FontSize = 14, Foreground = Blue,
                TextAlignment = TextAlignment.Center
            };
            Grid.SetRow(label, labelRow);
            counters.Children.Add(label);
            var line = new Border { Height = 2, Margin = new Thickness(25, 7), Background = lineBrush };
            Grid.SetRow(line, labelRow + 1);
            counters.Children.Add(line);
            var value = new TextBlock
            {
                Name = "Lab" + name, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetRow(value, labelRow + 2);
            counters.Children.Add(value);
            var counter = new TaskCounter(label,value);
            OnSidebarMode(label,compact =>
            {
                counter.RefreshLabel();
                label.FontSize = compact ? 12 : 14;
                label.TextWrapping = compact ? TextWrapping.Wrap : TextWrapping.NoWrap;
                value.FontSize = compact ? 12 : 20;
                line.Margin = new Thickness(compact ? 12 : 25,7);
            });
            return counter;
        }
        progress = AddCounter("Progress", 1);
        speed = AddCounter("Speed", 5);
        files = AddCounter("File", 9);
        return counters;
    }

    private Control BuildTaskManager()
    {
        var counters = BuildTaskSummary(out progressCounter, out speedCounter, out fileCounter);
        taskCards = new StackPanel { Spacing = 15, Margin = new Thickness(25) };
        return new SplitPage(200, counters, new ScrollViewer { Content = taskCards }, scaleLeft:true,key:"tasks");
    }

    private void ShowNetworkCounts(TaskCounter rooms, TaskCounter servers, TaskCounter tunnels,
        (int Rooms, int Servers, int Tunnels) links)
    {
        rooms.Show(T("陶瓦房间", "Terracotta room", "陶瓦房間"), links.Rooms.ToString());
        servers.Show(T("服务器", "Server", "伺服器"), links.Servers.ToString());
        tunnels.Show(T("Lolia 公网映射", "Lolia forwarding", "Lolia 公網映射"), links.Tunnels.ToString());
    }

    // The separate online-tasks route has its own lifetime and never owns a download.
    internal Control BuildNetworkTasks(Multiplayer.MultiplayerPages owner)
    {
        var summary = BuildTaskSummary(out var rooms, out var servers, out var tunnels);
        var card = owner.Tasks(out var refresh);
        var empty = Text(T("当前没有正在运行的联机任务", "No active multiplayer tasks", "目前沒有執行中的連線工作"));
        var body = new StackPanel { Margin = new Thickness(25), Children = { card, empty } };
        var view = new SplitPage(200, summary, new ScrollViewer { Content = body }, scaleLeft:true,key:"tasks");
        (int Rooms, int Servers, int Tunnels)? lastCounts = null;
        void Update()
        {
            if (!owner.HasTasks && lastCounts is { } last && last == (0, 0, 0)) return;
            var counts = refresh();
            if (lastCounts is { } shown && shown == counts) return;
            lastCounts = counts;
            card.IsVisible = counts != default;
            empty.IsVisible = !card.IsVisible;
            ShowNetworkCounts(rooms, servers, tunnels, counts);
        }
        Action refreshView = Update;
        view.AttachedToVisualTree += (_, _) => { refreshOnlineTasks = refreshView; Update(); };
        view.DetachedFromVisualTree += (_, _) => { if (refreshOnlineTasks == refreshView) refreshOnlineTasks = null; };
        return view;
    }

    private void SyncTaskPage()
    {
        if (taskCards == null) return;
        (int Rooms, int Servers, int Tunnels) links = default;
        if (network.HasTasks)
        {
            if (taskNetworkCard == null)
            {
                taskNetworkCard = network.Tasks(out refreshNetworkCard);
                taskCards.Children.Insert(0, taskNetworkCard);
            }
            links = refreshNetworkCard!();
            taskNetworkCard.IsVisible = links != default;
        }
        else if (taskNetworkCard != null)
        {
            taskCards.Children.Remove(taskNetworkCard);
            taskNetworkCard = null;
            refreshNetworkCard = null;
            taskNetworkSummary = null;
        }

        if (operation != null && !quietOperation)
        {
            if (!ReferenceEquals(taskCardOperation, operation))
            {
                if (taskDownloadCard != null) taskCards.Children.Remove(taskDownloadCard);
                taskDownloadCard = BuildDownloadCard(operation);
                taskCards.Children.Add(taskDownloadCard);
                taskCardOperation = operation;
                taskLastSpeed = 0;
            }
            taskNetworkSummary = null;
            UpdateDownloadCard(operation);
        }
        else
        {
            if (taskDownloadCard != null) taskCards.Children.Remove(taskDownloadCard);
            taskDownloadCard = null;
            taskCardOperation = null;
            taskCardProgress = taskCardStatus = null;
            taskCardCancel = null;
            if (links == default) { taskNetworkSummary = null; return; }
            if (taskNetworkSummary is { } shown && shown == links) return;
            taskNetworkSummary = links;
            ShowNetworkCounts(progressCounter!, speedCounter!, fileCounter!, links);
        }
    }

    private MyCard BuildDownloadCard(CancellationTokenSource source)
    {
        var heading = Text(T("下载任务", "Download task", "下載任務"));
        heading.FontWeight = FontWeight.Bold;
        heading.Margin = new Thickness(15, 12, 35, 0);
        heading.VerticalAlignment = VerticalAlignment.Top;
        var icon = new PathIcon { Data = Geometry.Parse(TaskCancelIconData), Width = 11, Height = 11 };
        var cancelTitle = T("取消任务", "Cancel task", "取消任務");
        var cancelButton = Bare("flat", cancelTitle, icon);
        cancelButton.Name = "BtnCancel";
        cancelButton.Width = cancelButton.Height = 20;
        cancelButton.Margin = new Thickness(0, 10, 10, 0);
        cancelButton.CornerRadius = new CornerRadius(10);
        cancelButton.HorizontalAlignment = HorizontalAlignment.Right;
        cancelButton.VerticalAlignment = VerticalAlignment.Top;
        cancelButton.Foreground = (IBrush)Application.Current!.Resources["ColorBrush4"]!;
        ToolTip.SetTip(cancelButton, cancelTitle);
        cancelButton.Click += (_, _) => CancelTask(source, cancelButton);

        var row = new Grid
        {
            Margin = new Thickness(14, 40, 15, 10), Height = 26,
            ColumnDefinitions = new ColumnDefinitions("50,*")
        };
        taskCardProgress = new TextBlock
        {
            Foreground = Blue, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top
        };
        taskCardStatus = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Top, TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(taskCardStatus, 1);
        row.Children.Add(taskCardProgress);
        row.Children.Add(taskCardStatus);
        taskCardCancel = cancelButton;
        return new MyCard { Child = new Grid { Children = { heading, row, cancelButton } } };
    }

    private string CurrentTaskStatus()
    {
        string text = taskProgress ?? status.Text ?? "";
        if (text.Length == 0) return T("正在运行", "Running", "正在執行中");
        // Translate the engine's stage name only. Preserve all custom task names.
        int split = text.IndexOf(' ');
        if (split < 1) return text;
        string? stage = text[..split] switch
        {
            "Libraries" => T("支持库", "Libraries", "支援庫"),
            "Assets" => T("资源文件", "Assets", "資源檔案"),
            _ => null
        };
        if (stage == null) return text;
        var detail = text[(split + 1)..].TrimStart('·', ' ');
        return detail.Length > 0 && char.IsAsciiDigit(detail[0]) ? $"{stage} · {detail}" : text;
    }

    // Match MeloongCore.StringUtils.FormatByteSize, including the 1000-unit cutoff.
    private static string TaskRate(double bytes)
    {
        if (!double.IsFinite(bytes) || bytes < 0) return "—";
        if (bytes < 1000) return $"{(long)bytes} B/s";
        int unit = 0;
        while (bytes >= 1000 && unit < 3) { bytes /= 1024; unit++; }
        int digits = Math.Round(bytes).ToString(CultureInfo.InvariantCulture).Length;
        return $"{Math.Round(bytes, Math.Clamp(3 - digits, 0, 2))} {"BKMG"[unit]}/s";
    }

    private void UpdateDownloadCard(CancellationTokenSource source)
    {
        // Sample exactly once for both panes. A short hold bridges a single quiet
        // interval between files without carrying a stale speed into another task.
        var sample = taskTransfer?.Snapshot();
        double? fraction = sample?.Fraction;
        string percent = "—", shortPercent = "—", speed = "—";
        if (fraction is double progress && double.IsFinite(progress))
        {
            progress = Math.Clamp(progress, 0, 1);
            percent = progress > .999999 ? "100 %" :
                (Math.Floor(progress * 10000) / 100).ToString("0.00", CultureInfo.InvariantCulture) + " %";
            shortPercent = $"{Math.Floor(progress * 100)}%";
        }
        if (sample is { } transfer)
        {
            if (transfer.BytesPerSecond > 0 || Stopwatch.GetElapsedTime(taskSpeedTimestamp).TotalSeconds >= 1)
            {
                taskLastSpeed = transfer.BytesPerSecond;
                taskSpeedTimestamp = Stopwatch.GetTimestamp();
            }
            speed = TaskRate(taskLastSpeed);
        }
        progressCounter!.Show(T("总进度", "Total progress", "總進度"), percent);
        speedCounter!.Show(T("下载速度", "Download speed", "下載速度"), speed);
        fileCounter!.Show(T("剩余文件", "Files remaining", "剩餘檔案"), sample?.Remaining?.ToString() ?? "—");
        taskCardProgress!.Text = shortPercent;
        taskCardStatus!.Text = CurrentTaskStatus();
        taskCardCancel!.IsEnabled = !disposed && !source.IsCancellationRequested;
    }

    private void CancelTask(CancellationTokenSource source, Button button)
    {
        if (disposed || source.IsCancellationRequested || !ReferenceEquals(operation, source)) return;
        button.IsEnabled = false;
        try { source.Cancel(); }
        catch (ObjectDisposedException) { }
        RefreshTasks();
    }

    private void ClearTaskManager()
    {
        taskManagerView = null;
        taskCards = null;
        taskNetworkCard = taskDownloadCard = null;
        refreshNetworkCard = null;
        taskNetworkSummary = null;
        progressCounter = speedCounter = fileCounter = null;
        taskCardProgress = taskCardStatus = null;
        taskCardCancel = null;
        taskCardOperation = null;
    }
}
