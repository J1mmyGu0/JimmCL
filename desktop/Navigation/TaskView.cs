using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Shape = Avalonia.Controls.Shapes.Path;

namespace JimmCL.Desktop;

// Adapted from PCL-Community/PCL-CE TaskManagerHost.cs, PageSpeedLeft.axaml(.cs),
// PageSpeedLeftViewModel.cs and PageSpeedRight.axaml(.cs) (Apache-2.0; see NOTICE.md for changes),
// with the layout/behavior of JimmCL WPF Pages/PageSpeedLeft and Pages/PageSpeedRight.
// Port modifications: keep the single active MainWindow.operation, show its real status.Text
// instead of synthetic loader progress, expose RefreshTasks() for integration, retain
// network.Tasks(), and return when neither download nor multiplayer tasks remain.
public sealed partial class MainWindow
{
    private const string TaskCancelIconData =
        "M2,0 L0,2 8,10 0,18 2,20 10,12 18,20 20,18 12,10 20,2 18,0 10,8 2,0Z";

    private Button? taskExtraButton;
    private Control? taskManagerView;
    private StackPanel? taskDownloadList;
    private ContentControl? taskNetworkHost;
    private TextBlock? taskDownloadCount;
    private TextBlock? taskNetworkState;
    private TextBlock? taskDownloadState;
    private TextBlock? taskCardStatus;
    private Button? taskCardCancel;
    private CancellationTokenSource? taskCardOperation;

    private bool IsTaskManagerOpen() =>
        taskManagerView != null && ReferenceEquals(page.Content, taskManagerView);

    private void OpenTaskManager()
    {
        if (disposed || !accepted || changingPage || IsTaskManagerOpen()) return;
        var view = BuildTaskManager();
        taskManagerView = view;
        SyncTaskPage();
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
            taskExtraButton.IsVisible = ((operation != null && !quietOperation) || network.HasTasks) && !open;
        if (!open)
        {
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

    private Control BuildTaskManager()
    {
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*") };
        var counters = new Grid
        {
            RowDefinitions = new RowDefinitions("1*,Auto,Auto,Auto,0.6*,Auto,Auto,Auto,0.6*,Auto,Auto,Auto,1*")
        };
        TextBlock AddCounter(string title, int labelRow)
        {
            var label = Text(title, 14);
            label.Foreground = Blue;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.TextAlignment = TextAlignment.Center;
            label.TextWrapping = TextWrapping.Wrap;
            Grid.SetRow(label, labelRow);
            counters.Children.Add(label);

            var line = new Border { Height = 2, Margin = new Thickness(25, 7), Background = Blue };
            Grid.SetRow(line, labelRow + 1);
            counters.Children.Add(line);

            var value = new TextBlock { Text = "0", FontSize = 20, VerticalAlignment = VerticalAlignment.Center };
            value.HorizontalAlignment = HorizontalAlignment.Center;
            value.TextAlignment = TextAlignment.Center;
            value.TextWrapping = TextWrapping.Wrap;
            Grid.SetRow(value, labelRow + 2);
            counters.Children.Add(value);
            return value;
        }
        taskDownloadCount = AddCounter(T("下载任务", "Downloads", "下載任務"), 1);
        taskNetworkState = AddCounter(T("联机任务", "Multiplayer", "連線工作"), 5);
        taskDownloadState = AddCounter(T("当前状态", "Status", "目前狀態"), 9);
        var summary = new Border
        {
            Background = Brushes.White,
            Padding = new Thickness(26, 0),
            Child = counters
        };
        root.Children.Add(summary);

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetColumn(right, 1);
        root.Children.Add(right);

        taskDownloadList = new StackPanel
        {
            Spacing = 15,
            Margin = new Thickness(25, 25, 25, 10),
            IsVisible = false
        };
        Grid.SetRow(taskDownloadList, 0);
        right.Children.Add(taskDownloadList);

        taskNetworkHost = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        Grid.SetRow(taskNetworkHost, 1);
        right.Children.Add(taskNetworkHost);
        return root;
    }

    private void SyncTaskPage()
    {
        if (taskDownloadList == null) return;

        if (taskDownloadCount != null)
            taskDownloadCount.Text = operation == null || quietOperation ? "0" : "1";
        if (taskNetworkState != null)
            taskNetworkState.Text = network.HasTasks
                ? T("进行中", "Active", "進行中")
                : T("无", "None", "無");
        if (taskDownloadState != null)
            taskDownloadState.Text = operation == null || quietOperation
                ? T("空闲", "Idle", "閒置")
                : operation.IsCancellationRequested
                    ? T("正在取消", "Canceling", "正在取消")
                    : T("进行中", "Running", "執行中");

        if (operation != null && !quietOperation)
        {
            if (!ReferenceEquals(taskCardOperation, operation) || taskDownloadList.Children.Count == 0)
            {
                taskDownloadList.Children.Clear();
                taskDownloadList.Children.Add(BuildDownloadCard(operation));
                taskCardOperation = operation;
            }
            taskDownloadList.IsVisible = true;
            UpdateDownloadCard(operation);
        }
        else
        {
            taskDownloadList.Children.Clear();
            taskDownloadList.IsVisible = false;
            taskCardOperation = null;
            taskCardStatus = null;
            taskCardCancel = null;
        }

        if (network.HasTasks)
        {
            if (taskNetworkHost != null && taskNetworkHost.Content == null)
                taskNetworkHost.Content = network.Tasks();
        }
        else if (taskNetworkHost != null && taskNetworkHost.Content != null)
        {
            taskNetworkHost.Content = null;
        }
    }

    private MyCard BuildDownloadCard(CancellationTokenSource source)
    {
        var heading = Text(T("下载任务", "Download task", "下載任務"), 13.5);
        heading.FontWeight = FontWeight.SemiBold;
        heading.Margin = new Thickness(15, 10, 15, 0);
        heading.VerticalAlignment = VerticalAlignment.Center;

        var icon = new Shape
        {
            Data = Geometry.Parse(TaskCancelIconData),
            Width = 10,
            Height = 10,
            Fill = Blue,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var cancelButton = Bare("flat", T("取消", "Cancel", "取消"), icon);
        cancelButton.Width = cancelButton.Height = 26;
        cancelButton.Margin = new Thickness(0, 5, 9, 0);
        cancelButton.HorizontalAlignment = HorizontalAlignment.Right;
        cancelButton.VerticalAlignment = VerticalAlignment.Center;
        cancelButton.Foreground = Blue;
        ToolTip.SetTip(cancelButton, T("取消任务", "Cancel task", "取消任務"));
        AutomationProperties.SetName(cancelButton, T("取消任务", "Cancel task", "取消任務"));
        cancelButton.Click += (_, _) => CancelTask(source, cancelButton);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(heading);
        Grid.SetColumn(cancelButton, 1);
        header.Children.Add(cancelButton);

        var statusText = new TextBlock
        {
            Text = CurrentTaskStatus(),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        var activity = new ProgressBar
        {
            IsIndeterminate = true,
            Height = 3,
            Margin = new Thickness(0, 8, 0, 0)
        };
        var body = new StackPanel { Margin = new Thickness(18, 4, 18, 16) };
        body.Children.Add(statusText);
        body.Children.Add(activity);

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto") };
        content.Children.Add(header);
        Grid.SetRow(body, 1);
        content.Children.Add(body);

        taskCardStatus = statusText;
        taskCardCancel = cancelButton;
        return new MyCard { Padding = new Thickness(0), Child = content };
    }

    private string CurrentTaskStatus()
    {
        string text = status.Text ?? "";
        return text.Length == 0 ? T("正在运行", "Running", "正在執行中") : text;
    }

    private void UpdateDownloadCard(CancellationTokenSource source)
    {
        if (taskCardStatus != null)
        {
            string text = CurrentTaskStatus();
            if (taskCardStatus.Text != text) taskCardStatus.Text = text;
        }
        if (taskCardCancel != null)
        {
            bool enabled = !disposed && !source.IsCancellationRequested;
            if (taskCardCancel.IsEnabled != enabled) taskCardCancel.IsEnabled = enabled;
        }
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
        if (taskNetworkHost != null) taskNetworkHost.Content = null;
        taskManagerView = null;
        taskDownloadList = null;
        taskNetworkHost = null;
        taskDownloadCount = null;
        taskNetworkState = null;
        taskDownloadState = null;
        taskCardStatus = null;
        taskCardCancel = null;
        taskCardOperation = null;
    }
}
