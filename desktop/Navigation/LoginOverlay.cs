using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace JimmCL.Desktop;

// Migrated from the same-source WPF and CE implementations:
// - WPF/Pages/PageLaunch/MyMsgLogin.xaml(.vb): card size/colors, three-button layout,
//   selectable caption, entrance rotation/translation/fade, 2000 ms auto open and cancel.
// - CE/PCL.Launcher/UI/Dialogs/MyMsgLogin.cs and ViewModels/Launch/MyMsgLoginViewModel.cs:
//   SelectableTextBlock caption, clipboard writer, cancel/finish cleanup, 200 ms bring-to-front.
// - Port/Navigation/ClassicDialog.cs: shared card, modal focus, entrance/exit motion,
//   and closing-token registration/cleanup pattern.
// Port changes: this file owns only the UI/open/copy/cancel bridge; the caller owns login
// polling and disposing the returned handle. CE dialog/button/localization types are replaced
// with Port helpers and T(...) for all three languages. The device code is never logged or
// included in error text.
public sealed partial class MainWindow
{
    private int loginRevision;
    private Action? dismissLogin;

    internal sealed class LoginOverlayHandle(Action dispose, Task closed) : IDisposable
    {
        private int disposed;
        public Task Closed { get; } = closed;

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
    internal LoginOverlayHandle ShowLoginOverlay(Uri url, string code, Action cancel)
    {
        if (disposed || closing.IsCancellationRequested)
            return new LoginOverlayHandle(() => { }, Task.CompletedTask);

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int revision = ++loginRevision;
        dismissLogin?.Invoke();
        var website = url.AbsoluteUri;
        // A virtual-screen test must never open a browser or touch the OS clipboard.
        bool interactive = url.Scheme == Uri.UriSchemeHttps &&
            url.IdnHost is "microsoft.com" or "www.microsoft.com" or "login.microsoftonline.com" or "microsoft.com.cn";
        var finished = 0;
        var cancelInvoked = 0;
        var closingRegistration = default(CancellationTokenRegistration);

        string Caption(bool? copied)
        {
            var result = copied switch
            {
                true => T("（已自动复制）", " (copied automatically)", "（已自動複製）"),
                false => T("（自动复制失败，请手动复制）", " (copy it manually)", "（自動複製失敗，請手動複製）"),
                _ => ""
            };
            return T(
                $"登录网页将自动开启，请在网页中输入 {code}{result}。\n\n" +
                $"如果网络环境不佳，网页可能一直加载不出来，届时请使用加速器或 VPN 改善网络环境。\n" +
                $"你也可以用其他设备打开 {website} 并输入上述代码。",
                $"The sign-in webpage will open automatically. Enter {code} on the page{result}.\n\n" +
                $"If the page does not load because of network problems, use an accelerator or VPN to improve your connection.\n" +
                $"You can also open {website} on another device and enter the code above.",
                $"登入網頁將自動開啟，請在網頁中輸入 {code}{result}。\n\n" +
                $"如果網路環境不佳，網頁可能一直載入不出來，屆時請使用加速器或 VPN 改善網路環境。\n" +
                $"你也可以用其他裝置開啟 {website} 並輸入上述代碼。");
        }
        var caption = DialogCaption(Caption(null));
        var reopenButton = DialogButton(T("重新打开网页", "Reopen webpage", "重新開啟網頁"));
        var copyButton = DialogButton(T("复制代码", "Copy code", "複製代碼"));
        var cancelButton = DialogButton(T("取消", "Cancel", "取消"));
        var dialog = new ClassicDialog(this,T("登录 Minecraft", "Minecraft Login", "登入 Minecraft"),
            caption,false,reopenButton,copyButton,cancelButton);

        var copy = new DeviceCodeCopy(
            () => interactive && revision == loginRevision && Volatile.Read(ref finished) == 0 &&
                !disposed && !closing.IsCancellationRequested && operation?.IsCancellationRequested != true,
            () => DeviceCodeCopy.WriteAsync(this, code),
            copied => caption.Text = Caption(copied),
            () => ctx.Open(website));

        void Finish(bool invokeCancel)
        {
            if (Interlocked.Exchange(ref finished, 1) != 0) return;
            if (invokeCancel && Interlocked.Exchange(ref cancelInvoked, 1) == 0)
            {
                try { cancel(); }
                catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
            }
            if (!disposed && interactive && !invokeCancel && revision == loginRevision)
                _ = BringToFrontAsync();
            if (Dispatcher.UIThread.CheckAccess()) _ = BeginExitAsync();
            else Dispatcher.UIThread.Post(() => _ = BeginExitAsync());
        }

        async Task BeginExitAsync()
        {
            RemoveHandler(KeyDownEvent, OnKeyDown);
            closingRegistration.Unregister();
            try
            {
                if (revision == loginRevision) await dialog.ExitAsync();
            }
            finally { CleanupUi(); }
        }

        void CleanupUi()
        {
            if (revision == loginRevision) dismissLogin = null;
            try { dialog.Remove(); }
            finally { closed.TrySetResult(); }
        }

        async Task BringToFrontAsync()
        {
            try
            {
                await Task.Delay(200);
                if (disposed) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (disposed || revision != loginRevision) return;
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

        void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (!dialog.IsTop || e.Key != Key.Escape || Volatile.Read(ref finished) != 0) return;
            e.Handled = true;
            Finish(true);
        }

        reopenButton.Click += async (_, _) => await copy.OpenAsync();
        copyButton.Click += async (_, _) => await copy.CopyAsync();
        cancelButton.Click += (_, _) =>
        {
            if (Volatile.Read(ref finished) == 0)
                Finish(true);
        };

        try
        {
            dialog.Show(reopenButton);
            dismissLogin = () => { Finish(false); CleanupUi(); };
            AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            closingRegistration = closing.Token.Register(() => Finish(false));
            if (Volatile.Read(ref finished) != 0)
            {
                closingRegistration.Unregister();
                return new LoginOverlayHandle(() => { }, closed.Task);
            }
            if (interactive && Volatile.Read(ref finished) == 0) _ = copy.StartAsync(2000);
            return new LoginOverlayHandle(() => Finish(false), closed.Task);
        }
        catch
        {
            Finish(false);
            throw;
        }
    }
}
