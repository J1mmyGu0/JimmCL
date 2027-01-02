using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
        readonly Button copy;
        bool copying;
        int copyFeedback;
        readonly Control? previousFocus;
        readonly string label;
        CancellationTokenSource? loadCts;
        int index;
        int revision;
        readonly ImageEntrance entrance = new();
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

            // Mask the window chrome completely, including its own close glyph.
            var dimmer = new Border { Background = Ink("#0B0F18") };
            dimmer.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) Close();
            };
            Children.Add(dimmer);

            previous = IconButton("GalleryViewerPrevious", T("上一张", "Previous", "上一張"),
                "M13.5,3 L6.5,10 13.5,17", () => Step(-1));
            next = IconButton("GalleryViewerNext", T("下一张", "Next", "下一張"),
                "M6.5,3 L13.5,10 6.5,17", () => Step(1));
            ToolTip.SetPlacement(previous, PlacementMode.Right);
            ToolTip.SetPlacement(next, PlacementMode.Left);
            previous.HorizontalAlignment = HorizontalAlignment.Left;
            next.HorizontalAlignment = HorizontalAlignment.Right;

            var stage = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            stage.Children.Add(image);
            stage.Children.Add(loading);
            stage.Children.Add(error);

            close = IconButton("GalleryViewerClose", T("关闭", "Close", "關閉"),
                "M4,4 L16,16 M16,4 L4,16", Close, 36);
            ToolTip.SetPlacement(close, PlacementMode.Left);
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            top.Children.Add(counter);
            Grid.SetColumn(close, 1);
            top.Children.Add(close);

            copy = ViewerButton("GalleryViewerCopy", T("复制", "Copy", "複製"), () => _ = CopyAsync(), 34);
            copy.MinWidth = 78;
            copy.Padding = new Thickness(12, 0);
            folder = ViewerButton("GalleryViewerFolder", T("在文件夹中显示", "Show in folder", "在資料夾中顯示"), ShowInFolder, 34);
            folder.Padding = new Thickness(14, 0);
            folder.HorizontalAlignment = HorizontalAlignment.Right;
            var info = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(filename);
            info.Children.Add(details);
            var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            footer.Children.Add(info);
            var actions = Line(8,copy,folder);
            Grid.SetColumn(actions, 1);
            footer.Children.Add(actions);

            var content = new Grid
            {
                RowDefinitions = new RowDefinitions("40,*,40"),
                Margin = new Thickness(20, 12)
            };
            content.Children.Add(top);
            Grid.SetRow(stage, 1);
            content.Children.Add(stage);
            Grid.SetRow(footer, 2);
            content.Children.Add(footer);
            Children.Add(content);
            // Center against the entire viewer regardless of filename or footer height.
            previous.Margin = next.Margin = new Thickness(20, 0);
            Children.Add(previous);
            Children.Add(next);
        }

        static Button IconButton(string name, string label, string path, Action click, int size = 42)
        {
            var button = ViewerButton(name, label, click, size);
            button.Width = size;
            button.Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(path), Width = 20, Height = 20, Stretch = Stretch.None,
                Stroke = Brushes.White, StrokeThickness = 2, StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round, IsHitTestVisible = false, UseLayoutRounding = false
            };
            ToolTip.SetShowDelay(button, 550);
            ToolTip.SetTip(button, label);
            return button;
        }

        static Button ViewerButton(string name, string label, Action click, int size)
        {
            var button = new Button
            {
                Name = name, Content = label, Classes = { "galleryViewerAction" },
                Height = size, CornerRadius = new CornerRadius(size / 2.0), Padding = default,
                Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(button, label);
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

        void ShowCurrent(int direction = 1)
        {
            loadCts?.Cancel();
            loadCts?.Dispose();
            loadCts = null;
            entrance.Clear(image);
            var item = items[index];
            copy.IsEnabled = false;
            copy.Content = T("复制", "Copy", "複製");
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
            _ = LoadAsync(item, wanted, direction, cts.Token);
        }

        async Task LoadAsync(ScreenshotItem item, int wanted, int direction, CancellationToken ct)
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
                entrance.Show(image, bitmap, 32 * direction, replay: true);
                copy.IsEnabled = !copying;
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

        void Step(int delta)
        {
            if (items.Count <= 1) return;
            index = (index + delta + items.Count) % items.Count;
            ShowCurrent(delta);
        }

        void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (closed) return;
            if (e.Key == Key.C && e.KeyModifiers == (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control))
            {
                e.Handled = true;
                _ = CopyAsync();
            }
            else if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            else if (e.Key == Key.Left) { e.Handled = true; Step(-1); }
            else if (e.Key == Key.Right) { e.Handled = true; Step(1); }
        }

        async Task CopyAsync()
        {
            if (closed || copying || !copy.IsEnabled || loadCts == null) return;
            var token = loadCts.Token;
            var path = items[index].Path;
            int ticket = ++copyFeedback;
            copy.IsEnabled = false;
            copying = true;
            try
            {
                var clipboard = owner.Clipboard ?? throw new InvalidOperationException();
                // Keep a separate, full-resolution bitmap for delayed clipboard reads.
                // The scaled viewer image is disposed immediately on navigation.
                var bitmap = await Task.Run(() => ScreenshotImages.Decode(path, int.MaxValue, token), token);
                if (bitmap == null) throw new InvalidDataException();
                if (token.IsCancellationRequested) { bitmap.Dispose(); return; }
                await clipboard.SetBitmapAsync(bitmap);
                if (!token.IsCancellationRequested) copy.Content = T("已复制", "Copied", "已複製");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception)
            {
                if (!token.IsCancellationRequested) copy.Content = T("复制失败", "Failed", "複製失敗");
            }
            finally
            {
                copying = false;
                copy.IsEnabled = !closed && image.IsVisible;
            }
            if (token.IsCancellationRequested) return;
            await Task.Delay(1700);
            if (ticket == copyFeedback && !token.IsCancellationRequested) copy.Content = T("复制", "Copy", "複製");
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
            entrance.Clear(image);
            var layers = owner.OverlayHost.Children;
            bool top = layers.Count > 0 && ReferenceEquals(layers[^1], this);
            if (!layers.Remove(this)) return;
            if (top && layers.Count > 0) layers[^1].IsEnabled = true;
            if (!owner.disposed && previousFocus?.IsEffectivelyEnabled == true &&
                TopLevel.GetTopLevel(previousFocus) == owner) previousFocus.Focus();
        }
    }
}
