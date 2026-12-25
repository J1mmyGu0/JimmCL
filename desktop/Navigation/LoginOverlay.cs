using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Motion;

namespace JimmCL.Desktop;

// Migrated from the same-source WPF and CE implementations:
// - WPF/Pages/PageLaunch/MyMsgLogin.xaml(.vb): card size/colors, three-button layout,
//   selectable caption, entrance rotation/translation/fade, 2000 ms auto open/copy and cancel.
// - CE/PCL.Launcher/UI/Dialogs/MyMsgLogin.cs and ViewModels/Launch/MyMsgLoginViewModel.cs:
//   SelectableTextBlock caption, clipboard writer, cancel/finish cleanup, 200 ms bring-to-front.
// - Port/Navigation/Overlays.cs PromptAsync: OverlayHost veil, disabling the previous layer,
//   and closing-token registration/cleanup pattern.
// Port changes: this file owns only the UI/open/copy/cancel bridge; the caller owns login
// polling and disposing the returned handle. CE dialog/button/localization types are replaced
// with Port helpers and T(...) for all three languages. The device code is never logged or
// included in error text.
public sealed partial class MainWindow
{
    // Avalonia transitions expect Avalonia's Easing type; bridge the adapted
    // CE/WPF easing implementations without changing their curves.
    private sealed class MotionEasing(JimmCL.Desktop.Motion.IEasing inner) : Avalonia.Animation.Easings.Easing
    {
        public override double Ease(double progress) => inner.Ease(progress);
    }

    private sealed class LoginOverlayHandle(Action dispose) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
                dispose();
        }
    }

    /// <summary>
    /// Shows the device-code login overlay without blocking. Cancelling from the overlay invokes
    /// <paramref name="cancel"/> once; disposing the returned handle only removes the overlay.
    /// </summary>
    internal IDisposable ShowLoginOverlay(Uri url, string code, Action cancel)
    {
        if (disposed || closing.IsCancellationRequested)
            return new LoginOverlayHandle(() => { });

        var website = url.AbsoluteUri;
        // A virtual-screen test must never open a browser or touch the OS clipboard.
        bool interactive = url.Scheme == Uri.UriSchemeHttps &&
            url.IdnHost is "microsoft.com" or "www.microsoft.com" or "login.microsoftonline.com" or "microsoft.com.cn";
        var previousFocus = FocusManager?.GetFocusedElement() as Control;
        var previous = OverlayHost.Children.Count > 0 ? OverlayHost.Children[^1] : null;
        var animate = S.Animations;
        var finished = 0;
        var cancelInvoked = 0;
        var closingRegistration = default(CancellationTokenRegistration);
        DispatcherTimer? timer = null;

        var heading = new TextBlock
        {
            Text = T("登录 Minecraft", "Minecraft Login", "登入 Minecraft"),
            FontSize = 23,
            Foreground = Blue,
            TextTrimming = TextTrimming.None,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(7, -1, 70, 9),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            UseLayoutRounding = false
        };
        var line = new Border
        {
            Height = 2,
            Background = Blue,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var caption = new SelectableTextBlock
        {
            Text = T(
                $"登录网页将自动开启，请在网页中输入 {code}（已自动复制）。\n\n" +
                $"如果网络环境不佳，网页可能一直加载不出来，届时请使用加速器或 VPN 改善网络环境。\n" +
                $"你也可以用其他设备打开 {website} 并输入上述代码。",
                $"The sign-in webpage will open automatically. Enter {code} on the page (copied automatically).\n\n" +
                $"If the page does not load because of network problems, use an accelerator or VPN to improve your connection.\n" +
                $"You can also open {website} on another device and enter the code above.",
                $"登入網頁將自動開啟，請在網頁中輸入 {code}（已自動複製）。\n\n" +
                $"如果網路環境不佳，網頁可能一直載入不出來，屆時請使用加速器或 VPN 改善網路環境。\n" +
                $"你也可以用其他裝置開啟 {website} 並輸入上述代碼。"),
            Padding = new Thickness(1),
            FontSize = 15,
            LineHeight = 18,
            FontWeight = FontWeight.Normal,
            Foreground = Ink("#FF5C5C5C"),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            VerticalAlignment = VerticalAlignment.Top
        };
        var captionScroll = new ScrollViewer
        {
            Content = caption,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 0, 17),
            Padding = new Thickness(7, 0, 15, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        Button MakeButton(string label)
        {
            return new Button
            {
                Content = label,
                Height = 31,
                Padding = new Thickness(12, 0),
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        var reopenButton = MakeButton(T("重新打开网页", "Reopen webpage", "重新開啟網頁"));
        var copyButton = MakeButton(T("复制代码", "Copy code", "複製代碼"));
        var cancelButton = MakeButton(T("取消", "Cancel", "取消"));
        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(150, 0, 8, 0),
            Children = { reopenButton, copyButton, cancelButton }
        };

        var main = new Grid
        {
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(22, 22, 22, 23),
            RowDefinitions = new("Auto,2,13,*,Auto")
        };
        Grid.SetRow(heading, 0);
        Grid.SetRow(line, 1);
        Grid.SetRow(captionScroll, 3);
        Grid.SetRow(buttonRow, 4);
        main.Children.Add(heading);
        main.Children.Add(line);
        main.Children.Add(captionScroll);
        main.Children.Add(buttonRow);

        var card = new Border
        {
            CornerRadius = new CornerRadius(7),
            Background = Ink("#FBFBFB"),
            BorderThickness = new Thickness(0),
            BoxShadow = BoxShadows.Parse("0 4 20 0 #CC343D4A"),
            Child = main
        };
        var rotate = new RotateTransform(animate ? -4 : 0);
        var translate = new TranslateTransform(0, animate ? 40 : 0);
        var root = new Grid
        {
            MinWidth = 400,
            Margin = new Thickness(25),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = true,
            RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            RenderTransform = new TransformGroup { Children = { rotate, translate } },
            Opacity = animate ? 0 : 1,
            Children = { card }
        };
        var veil = new Border
        {
            Background = Ink("#5A000000"),
            Child = root,
            Opacity = animate ? 0 : 1
        };

        void OpenWebsite()
        {
            if (Volatile.Read(ref finished) != 0) return;
            if (!interactive) return;
            try { ctx.Open(website); }
            catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
        }

        async Task CopyCodeAsync()
        {
            if (Volatile.Read(ref finished) != 0) return;
            try
            {
                if (!interactive) return;
                var clipboard = TopLevel.GetTopLevel(veil)?.Clipboard;
                if (clipboard is null) return;
                await clipboard.SetTextAsync(code);
            }
            catch (Exception ex)
            {
                // Never log the exception message or code itself.
                Debug.WriteLine(ex.GetType().Name);
            }
        }

        void Finish(bool invokeCancel)
        {
            if (Interlocked.Exchange(ref finished, 1) != 0) return;
            if (invokeCancel && Interlocked.Exchange(ref cancelInvoked, 1) == 0)
            {
                try { cancel(); }
                catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
            }
            if (!disposed && interactive && !invokeCancel)
                _ = BringToFrontAsync();
            if (Dispatcher.UIThread.CheckAccess())
                BeginExit(invokeCancel);
            else
                Dispatcher.UIThread.Post(() => BeginExit(invokeCancel));
        }

        void BeginExit(bool invokeCancel)
        {
            if (timer != null)
            {
                timer.Stop();
                timer.Tick -= OnAutoTick;
            }
            root.Loaded -= OnLoaded;
            RemoveHandler(KeyDownEvent, OnKeyDown);
            closingRegistration.Unregister();
            root.IsHitTestVisible = false;
            if (!animate || TopLevel.GetTopLevel(root) == null)
            {
                CleanupUi();
                return;
            }
            // WPF MyMsgLogin.Close: opacity 80 ms after 20 ms, Y -> 20 and
            // rotation -> 6 over 150 ms, then remove the dialog.
            root.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(80),
                    Delay = TimeSpan.FromMilliseconds(20)
                }
            };
            translate.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = TranslateTransform.YProperty,
                    Duration = TimeSpan.FromMilliseconds(150),
                    Easing = new MotionEasing(new FluentEaseOut(EasePower.Middle))
                }
            };
            rotate.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = RotateTransform.AngleProperty,
                    Duration = TimeSpan.FromMilliseconds(150),
                    Easing = new MotionEasing(new FluentEaseIn(EasePower.Weak))
                }
            };
            veil.Transitions = new Transitions
            {
                new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }
            };
            root.Opacity = 0;
            translate.Y = 20;
            rotate.Angle = 6;
            veil.Opacity = 0;
            _ = CompleteExitAsync();
            async Task CompleteExitAsync()
            {
                await Task.Delay(180);
                if (!disposed) CleanupUi();
            }
        }

        void CleanupUi()
        {
            try
            {
                if (previous != null) previous.IsEnabled = true;
            }
            finally
            {
                OverlayHost.Children.Remove(veil);
                if (!disposed)
                    try { previousFocus?.Focus(); }
                    catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
            }
        }

        async Task BringToFrontAsync()
        {
            try
            {
                await Task.Delay(200);
                if (disposed) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (disposed) return;
                    try
                    {
                        if (!IsVisible) return;
                        if (WindowState == WindowState.Minimized)
                            WindowState = WindowState.Normal;
                        Activate();
                    }
                    catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
                });
            }
            catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
        }

        void OnLoaded(object? sender, RoutedEventArgs e)
        {
            root.Loaded -= OnLoaded;
            if (Volatile.Read(ref finished) != 0) return;
            if (!animate)
            {
                translate.Y = 0;
                rotate.Angle = 0;
                root.Opacity = 1;
                veil.Opacity = 1;
                return;
            }
            veil.Transitions = new Transitions
            {
                new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }
            };
            root.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(120),
                    Delay = TimeSpan.FromMilliseconds(60)
                }
            };
            translate.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = TranslateTransform.YProperty,
                    Duration = TimeSpan.FromMilliseconds(300),
                    Delay = TimeSpan.FromMilliseconds(60),
                    Easing = new MotionEasing(new BackEaseWithPowerOut(EasePower.Weak))
                }
            };
            rotate.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = RotateTransform.AngleProperty,
                    Duration = TimeSpan.FromMilliseconds(300),
                    Delay = TimeSpan.FromMilliseconds(60),
                    Easing = new MotionEasing(new FluentEaseOut(EasePower.Weak))
                }
            };
            root.Opacity = 1;
            translate.Y = 0;
            rotate.Angle = 0;
            veil.Opacity = 1;
        }

        void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || Volatile.Read(ref finished) != 0) return;
            e.Handled = true;
            Finish(true);
        }

        void OnAutoTick(object? sender, EventArgs e)
        {
            if (timer != null)
            {
                timer.Stop();
                timer.Tick -= OnAutoTick;
            }
            if (Volatile.Read(ref finished) != 0) return;
            OpenWebsite();
            _ = CopyCodeAsync();
        }

        reopenButton.Click += (_, _) => OpenWebsite();
        copyButton.Click += (_, _) =>
        {
            if (Volatile.Read(ref finished) == 0)
                _ = CopyCodeAsync();
        };
        cancelButton.Click += (_, _) =>
        {
            if (Volatile.Read(ref finished) == 0)
                Finish(true);
        };

        try
        {
            OverlayHost.Children.Add(veil);
            if (previous != null) previous.IsEnabled = false;
            AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            if (animate)
                root.Loaded += OnLoaded;
            closingRegistration = closing.Token.Register(() => Finish(false));
            if (Volatile.Read(ref finished) != 0)
            {
                closingRegistration.Unregister();
                return new LoginOverlayHandle(() => { });
            }
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += OnAutoTick;
            if (Volatile.Read(ref finished) == 0)
            {
                if (interactive) timer.Start();
                reopenButton.Focus();
            }
            return new LoginOverlayHandle(() => Finish(false));
        }
        catch
        {
            Finish(false);
            throw;
        }
    }
}
