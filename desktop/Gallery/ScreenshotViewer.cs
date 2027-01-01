using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using JimmCL.Desktop.Gallery;
using NumericText = JimmCL.Desktop.ResourcesUi.NumericText;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    sealed class ScreenshotViewer : Grid
    {
        readonly MainWindow owner;
        readonly List<ScreenshotItem> items;
        readonly Image image = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, IsVisible = false };
        readonly TextBlock loading = new() { Foreground = Brushes.White, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        readonly TextBlock error = new() { Foreground = Brushes.White, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, IsVisible = false };
        readonly TextBlock counter = new() { Foreground = Brushes.White, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock filename = new() { Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock details = new() { Foreground = Brushes.White, Opacity = .76, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Button previous;
        readonly Button next;
        readonly Button close;
        readonly Button folder;
        readonly Control? previousFocus;
        readonly string label;
        CancellationTokenSource? loadCts;
        int index;
        int revision;
        bool closed;

        string T(string zh, string en, string tw) => owner.T(zh, en, tw);

        public ScreenshotViewer(MainWindow owner, List<ScreenshotItem> items, int index, string label)
        {
            this.owner = owner;
            this.items = items;
            this.index = index;
            this.label = label;
            Name = "GalleryViewer";
            image.Name = "GalleryViewerImage";
            loading.Name = "GalleryViewerLoading";
            error.Name = "GalleryViewerError";
            counter.Name = "GalleryViewerCounter";
            previousFocus = owner.FocusManager?.GetFocusedElement() as Control;
            Focusable = true;
            IsTabStop = false;
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            KeyDown += OnKeyDown;

            var dimmer = new Border { Background = new SolidColorBrush(Color.Parse("#E6000000")) };
            dimmer.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) Close();
            };
            Children.Add(dimmer);

            previous = DarkButton("‹", () => Step(-1));
            next = DarkButton("›", () => Step(1));
            AutomationProperties.SetName(previous, T("上一张", "Previous", "上一張"));
            AutomationProperties.SetName(next, T("下一张", "Next", "下一張"));
            ToolTip.SetTip(previous, T("上一张", "Previous", "上一張"));
            ToolTip.SetTip(next, T("下一张", "Next", "下一張"));
            previous.Width = next.Width = 46;
            previous.Height = next.Height = 46;
            previous.CornerRadius = next.CornerRadius = new CornerRadius(23);
            previous.FontSize = next.FontSize = 30;
            previous.Padding = next.Padding = default;
            previous.HorizontalAlignment = HorizontalAlignment.Left;
            next.HorizontalAlignment = HorizontalAlignment.Right;
            previous.VerticalAlignment = next.VerticalAlignment = VerticalAlignment.Center;
            previous.Margin = new Thickness(10, 0, 0, 0);
            next.Margin = new Thickness(0, 0, 10, 0);

            var stage = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            stage.Children.Add(image);
            stage.Children.Add(loading);
            stage.Children.Add(error);
            stage.Children.Add(previous);
            stage.Children.Add(next);

            close = DarkButton(T("关闭", "Close", "關閉"), Close);
            close.Padding = new Thickness(14, 0);
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            top.Children.Add(counter);
            Grid.SetColumn(close, 1);
            top.Children.Add(close);

            folder = DarkButton(T("在文件夹中显示", "Show in folder", "在資料夾中顯示"), ShowInFolder);
            folder.Padding = new Thickness(14, 0);
            folder.HorizontalAlignment = HorizontalAlignment.Right;
            var info = new StackPanel { Spacing = 3 };
            info.Children.Add(filename);
            info.Children.Add(details);
            var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            footer.Children.Add(info);
            Grid.SetColumn(folder, 1);
            footer.Children.Add(folder);

            var content = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                Margin = new Thickness(24, 16, 24, 18)
            };
            content.Children.Add(top);
            Grid.SetRow(stage, 1);
            content.Children.Add(stage);
            Grid.SetRow(footer, 2);
            content.Children.Add(footer);
            Children.Add(content);
        }

        static Button DarkButton(string label, Action click)
        {
            var button = new Button
            {
                Content = label, MinHeight = 32, Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.Parse("#33FFFFFF")), BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(5), HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            button.Click += (_, _) => click();
            return button;
        }

        public void Show()
        {
            var layers = owner.OverlayHost.Children;
            if (layers.Count > 0) layers[^1].IsEnabled = false;
            layers.Add(this);
            Focus();
            ShowCurrent();
        }

        void ShowCurrent()
        {
            loadCts?.Cancel();
            loadCts?.Dispose();
            loadCts = null;
            DisposeImage();
            var item = items[index];
            counter.Text = string.Format(CultureInfo.CurrentCulture, "{0} / {1}", index + 1, items.Count);
            filename.Text = item.FileName;
            NumericText.UseLegibleBoldFace(filename);
            details.Text = $"{label} · {item.TakenUtc.ToLocalTime():yyyy/MM/dd HH:mm}";
            ToolTip.SetTip(filename, item.Path);
            previous.IsVisible = next.IsVisible = items.Count > 1;
            loading.Text = T("正在加载图片…", "Loading image…", "正在載入圖片…");
            loading.IsVisible = true;
            error.IsVisible = false;
            image.IsVisible = false;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(owner.closing.Token);
            loadCts = cts;
            int wanted = ++revision;
            _ = LoadAsync(item, wanted, cts.Token);
        }

        async Task LoadAsync(ScreenshotItem item, int wanted, CancellationToken ct)
        {
            try
            {
                int edge = Math.Clamp((int)Math.Ceiling(Math.Max(owner.Bounds.Width, owner.Bounds.Height) * 2), 1600, 4096);
                var bitmap = await Task.Run(() => ScreenshotImages.Decode(item.Path, edge, ct), ct);
                if (ct.IsCancellationRequested || closed || wanted != revision)
                {
                    bitmap?.Dispose();
                    return;
                }
                loading.IsVisible = false;
                if (bitmap == null)
                {
                    error.Text = T("图片无法读取、格式不受支持或已被移动。", "The image could not be read, is unsupported, or has been moved.", "圖片無法讀取、格式不受支援或已被移動。");
                    error.IsVisible = true;
                    return;
                }
                image.Source = bitmap;
                image.IsVisible = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                if (ct.IsCancellationRequested || closed || wanted != revision) return;
                loading.IsVisible = false;
                error.Text = T("图片无法读取、格式不受支持或已被移动。", "The image could not be read, is unsupported, or has been moved.", "圖片無法讀取、格式不受支援或已被移動。");
                error.IsVisible = true;
            }
        }

        void DisposeImage()
        {
            var old = image.Source as Bitmap;
            image.Source = null;
            image.IsVisible = false;
            old?.Dispose();
        }

        void Step(int delta)
        {
            if (items.Count <= 1) return;
            index = (index + delta + items.Count) % items.Count;
            ShowCurrent();
        }

        void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (closed) return;
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            else if (e.Key == Key.Left) { e.Handled = true; Step(-1); }
            else if (e.Key == Key.Right) { e.Handled = true; Step(1); }
        }

        void ShowInFolder()
        {
            string? folder = Path.GetDirectoryName(items[index].Path);
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) owner.ctx.Open(folder);
        }

        void Close()
        {
            if (closed) return;
            closed = true;
            loadCts?.Cancel();
            loadCts?.Dispose();
            loadCts = null;
            DisposeImage();
            var layers = owner.OverlayHost.Children;
            bool top = layers.Count > 0 && ReferenceEquals(layers[^1], this);
            if (!layers.Remove(this)) return;
            if (top && layers.Count > 0) layers[^1].IsEnabled = true;
            if (!owner.disposed && previousFocus?.IsEffectivelyEnabled == true &&
                TopLevel.GetTopLevel(previousFocus) == owner) previousFocus.Focus();
        }
    }
}
