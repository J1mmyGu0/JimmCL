using Avalonia;
using Avalonia.Controls;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private LoliaAccount? account;
    private bool savedSession, signingOut;
    private int sessionRevision;
    internal sealed record LoliaStorage(Func<Task<bool>> Exists, Func<Task<string?>> Read, Func<Task> Forget);
    private LoliaStorage? storage;
    internal LoliaStorage Sessions
    {
        get => storage ??= new(
            // Windows uses a DPAPI blob. The list does not need to decrypt it.
            async () => OperatingSystem.IsWindows()
                ? File.Exists(Path.Combine(context.Data, "vault-" + LoliaAccount.VaultKey + ".bin"))
                : !string.IsNullOrEmpty(await context.Vault.ReadAsync(LoliaAccount.VaultKey)),
            () => context.Vault.ReadAsync(LoliaAccount.VaultKey),
            () => context.Vault.DeleteAsync(LoliaAccount.VaultKey));
        set => storage = value;
    }
    private CancellationTokenSource? signingIn;
    private CancellationTokenSource? tunnelStop;
    private Task? tunnelTask;
    private string? activeTunnelId;
    private string deviceCode = "";
    private string deviceNotice = "";
    private DeviceCodeCopy? deviceCopy;
    private string tunnelAddress = "";
    private string tunnelMessage = "";

    private void RefreshLogout(Button button) => RefreshLogout(button, account != null, savedSession, signingOut);

    internal static void RefreshLogout(Button button, bool loggedIn, bool savedSession, bool signingOut)
    {
        button.IsVisible = loggedIn || savedSession;
        button.IsEnabled = !signingOut;
    }

    // Like SavedSession.Exists in PageLinkServers, the list checks local storage only.
    // A delayed platform lookup must not resurrect a session after logout.
    internal async Task CheckLoliaSessionAsync()
    {
        if (disposed || signingOut || signingIn != null || account != null) return;
        int revision = ++sessionRevision;
        try
        {
            bool found = await Sessions.Exists();
            if (disposed || revision != sessionRevision) return;
            savedSession = found;
            updateServer?.Invoke();
        }
        catch (Exception ex) { if (revision == sessionRevision) Status(ex.Message); }
    }

    private async Task ForgetSessionAsync()
    {
        try
        {
            await Sessions.Forget();
            savedSession = false;
        }
        catch (Exception)
        {
            savedSession = true;
            Status(T("无法删除本机的 Lolia 登录信息，请再次点击退出登录。",
                "Could not remove the saved Lolia session. Please sign out again.",
                "無法刪除本機的 Lolia 登入資訊，請再次點擊登出。"));
        }
    }

    private async Task LogoutAsync()
    {
        if (signingOut || (account == null && !savedSession)) return;
        signingOut = true;
        updateServer?.Invoke();
        try
        {
            if (tunnelStop != null && !await context.ConfirmAsync(T(
                "退出账号会停止当前账号的所有 Lolia 映射，游戏服务器将继续运行。",
                "Signing out will stop all Lolia tunnels. Your game servers will keep running.",
                "登出會停止目前帳號的所有 Lolia 映射，遊戲伺服器將繼續執行。"))) return;
            sessionRevision++;
            signingIn?.Cancel();
            account = null;
            deviceCode = deviceNotice = "";
            deviceCopy = null;
            var stopping = tunnelTask;
            tunnelStop?.Cancel();
            updateServer?.Invoke();
            await ForgetSessionAsync();
            if (stopping != null) await stopping;
        }
        finally
        {
            signingOut = false;
            updateServer?.Invoke();
        }
    }

    private async Task SignInAsync(bool restore, Control? owner = null)
    {
        if (account != null && account.SessionExpiryUtc <= DateTime.UtcNow) account = null;
        if (signingOut || signingIn != null || account != null) return;
        sessionRevision++;
        using var login = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        signingIn = login;
        deviceNotice = restore
            ? T("正在恢复 Lolia 登录……","Restoring Lolia session…","正在恢復 Lolia 登入……")
            : T("正在请求设备码……","Requesting a device code…","正在請求裝置碼……");
        updateServer?.Invoke();
        void Detached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (signingIn == login && account == null) login.Cancel();
        }
        if (owner != null) owner.DetachedFromVisualTree += Detached;
        try
        {
            if (restore)
            {
                string? saved = await Sessions.Read().WaitAsync(login.Token);
                login.Token.ThrowIfCancellationRequested();
                savedSession = !string.IsNullOrWhiteSpace(saved);
                if (!savedSession) return;
                updateServer?.Invoke();
                var restored = await LoliaAccount.RestoreAsync(saved, login.Token);
                login.Token.ThrowIfCancellationRequested();
                account = restored;
                return;
            }
            var progress = new Progress<string>(code =>
            {
                if (signingIn != login || login.IsCancellationRequested || account != null ||
                    string.IsNullOrWhiteSpace(code) || deviceCode == code) return;
                deviceCode = code;
                deviceNotice = "";
                var copy = new DeviceCodeCopy(
                    () => signingIn == login && !login.IsCancellationRequested && account == null && deviceCode == code,
                    () => DeviceCodeCopy.WriteAsync(context.Window, code),
                    copied =>
                    {
                        deviceNotice = copied
                            ? T("设备码已复制。请在 Lolia 官网粘贴并核对，请勿发给他人。",
                                "Device code copied. Paste and verify it on Lolia's website. Do not share it.",
                                "裝置碼已複製。請在 Lolia 官網貼上並核對，請勿傳給他人。")
                            : T("自动复制失败，请手动复制设备码并在 Lolia 官网核对。",
                                "Copy the device code manually and verify it on Lolia's website.",
                                "自動複製失敗，請手動複製裝置碼並在 Lolia 官網核對。");
                        updateServer?.Invoke();
                    },
                    () => Open("https://dash.lolia.link/oauth/device"));
                deviceCopy = copy;
                updateServer?.Invoke();
                _ = copy.StartAsync();
            });
            var authorized = await LoliaAccount.LoginAsync(progress, login.Token);
            login.Token.ThrowIfCancellationRequested();
            account = authorized;
            bool savedLogin = await context.Vault.SaveAsync(LoliaAccount.VaultKey, authorized.ForVault());
            login.Token.ThrowIfCancellationRequested();
            savedSession = savedLogin;
            if (!savedLogin)
                Status(T("登录仅在本次运行期间有效", "Signed in for this session only", "登入僅在本次執行期間有效"));
        }
        catch (UnauthorizedAccessException)
        {
            if (login.IsCancellationRequested) return;
            await ForgetSessionAsync();
            if (savedSession) return;
            Status(T("Lolia 授权已过期，请重新登录", "Your Lolia login expired. Sign in again.", "Lolia 授權已過期，請重新登入"));
        }
        finally
        {
            if (owner != null) owner.DetachedFromVisualTree -= Detached;
            signingIn = null;
            deviceCode = "";
            deviceNotice = "";
            deviceCopy = null;
            updateServer?.Invoke();
        }
    }

    private (Control View, Action Refresh) LoliaControls(Profile server)
    {
        var label = Text("");
        label.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        var notice = Text("");
        var address = Edit();
        address.IsReadOnly = true;
        address.BorderThickness = new Avalonia.Thickness(0);
        address.Foreground = Blue;
        var device = Edit();
        device.IsReadOnly = true;
        device.IsUndoEnabled = false;
        var copyCode = Link(ButtonFor(T("复制设备码", "Copy device code", "複製裝置碼"),
            () => deviceCopy?.CopyAsync() ?? Task.CompletedTask));
        var verify = Link(ButtonFor(T("打开授权页", "Authorize", "開啟授權頁"),
            () => deviceCopy?.OpenAsync() ?? Task.CompletedTask));
        var codeLine = Line("78,*,Auto,Auto", 10, Text(T("设备码", "Code", "裝置碼")), device, copyCode, verify);
        var auth = Sized(ButtonFor(T("登录 Lolia", "Sign in to Lolia", "登入 Lolia"), () => SignInAsync(savedSession, device)), 124, Blue);
        var cancel = Sized(ActionButton(T("取消", "Cancel", "取消"), () => signingIn?.Cancel()), 124);
        var picker = Select([]);
        List<LoliaAccount.Tunnel> tunnels = [];
        LoliaAccount? loadedFor = null;
        bool loading = false;
        var logout = Link(ButtonFor(T("退出登录", "Sign out", "登出"), LogoutAsync), 18);
        logout.Name = "BtnLoliaLogout";
        auth.Name = "BtnLoliaAccount";
        var manage = Link(ActionButton(T("管理隧道", "Manage tunnels", "管理隧道"), () => Open("https://dash.lolia.link/dash/tunnel")), 18);
        async Task Reload()
        {
            if (account is not { } user || loading) return;
            loading = true;
            loadedFor = user;
            try
            {
                var results = await user.ListAsync(server.Port, closing.Token);
                if (account != user) return;
                tunnels = results;
                picker.ItemsSource = tunnels.Select(t => t.Label).ToArray();
                picker.SelectedIndex = tunnels.Count == 0 ? -1 : 0;
                if (tunnels.Count == 0) Status(T("没有匹配本机端口的 TCP 隧道", "No TCP tunnel matches the local port", "沒有符合本機連接埠的 TCP 隧道"));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Status(ex.Message); }
            finally { loading = false; }
        }
        var refresh = ReloadButton(Reload);
        var controls = Line("80,*,Auto", 8, Text(T("TCP 隧道", "TCP tunnel", "TCP 隧道")), picker, refresh);
        var connect = Sized(ButtonFor(T("启动映射", "Start forwarding", "啟動映射"), async () =>
        {
            if (signingOut || account == null || loadedFor != account || picker.SelectedIndex < 0 || tunnelStop != null) return;
            var selected = tunnels[picker.SelectedIndex];
            if (!await context.ConfirmAsync(T("将服务器公开至 Lolia 隧道？建议开启白名单。",
                "Expose this server through Lolia? A whitelist is recommended.", "將伺服器公開至 Lolia 隧道？建議開啟白名單。"))) return;
            if (signingOut || !store.IsReady(server) || account == null || loadedFor != account || tunnelStop != null) return;
            tunnelTask = RunTunnelAsync(server, account, selected);
        }), 124, Blue);
        var disconnect = Sized(ActionButton(T("停止映射", "Stop forwarding", "停止映射"), () => tunnelStop?.Cancel()), 124, Red);
        var copy = Sized(Copy(T("复制公网地址", "Copy public IP", "複製公網位址"), address, () => address.Text), 124);
        var warning = Text(T("映射会公开此服务器的游戏端口，流量计入你的 Lolia 账号。好友可用公网地址直接加入。",
            "Forwarding exposes the game port and uses your Lolia traffic allowance. Friends can connect via the public address.",
            "映射會公開此伺服器的遊戲連接埠，流量計入你的 Lolia 帳號。好友可用公網位址直接加入。"));
        warning.Foreground = Muted;
        var card = Card(T("Lolia 公网映射", "Lolia forwarding", "Lolia 公網映射"),
            Column(4, Line("*,Auto,Auto", 13, label, manage, logout), warning), codeLine, controls, notice, address,
            Row(connect, disconnect, copy, auth, cancel));
        card.AttachedToVisualTree += async (_, _) =>
        {
            try { await SignInAsync(true); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Status(ex.Message); }
        };
        void Refresh()
        {
            if (loadedFor != account)
            {
                picker.ItemsSource = null;
                tunnels.Clear();
                loadedFor = null;
                if (account != null) _ = Reload();
            }
            bool active = activeTunnelId == server.Id;
            auth.IsVisible = account == null && signingIn == null && !signingOut;
            auth.Content = savedSession ? T("重试登录","Retry sign-in","重試登入") : T("登录 Lolia","Sign in to Lolia","登入 Lolia");
            cancel.IsVisible = signingIn != null && !signingOut;
            RefreshLogout(logout);
            controls.IsVisible = account != null;
            codeLine.IsVisible = deviceCode.Length > 0;
            if (device.Text != deviceCode) device.Text = deviceCode;
            string visibleAddress = active ? tunnelAddress : "";
            if (address.Text != visibleAddress) address.Text = visibleAddress;
            address.IsVisible = copy.IsVisible = active && tunnelAddress.Length > 0;
            picker.IsEnabled = refresh.IsEnabled = !active && !loading;
            connect.IsVisible = account != null && !active;
            connect.IsEnabled = !signingOut && store.IsReady(server) && picker.SelectedIndex >= 0 && tunnelStop == null && !loading;
            disconnect.IsVisible = active;
            label.Text = account == null ? T("未登录 Lolia", "Not signed in to Lolia", "未登入 Lolia") :
                T("当前账号", "Account", "目前帳號") + " · " + account.UserName;
            notice.Text = active ? tunnelMessage : deviceNotice.Length > 0 ? deviceNotice :
                !store.IsReady(server) && account != null ? T("服务器启动完成后即可开启映射。", "Start the server before forwarding.", "伺服器啟動完成後即可開啟映射。") :
                account == null || tunnels.Count == 0 ? T($"配置 TCP 隧道指向 127.0.0.1:{server.Port}，关闭代理协议。",
                    $"Forward TCP to 127.0.0.1:{server.Port} and turn off the proxy protocol.",
                    $"設定 TCP 隧道指向 127.0.0.1:{server.Port}，關閉代理協定。") : "";
            notice.IsVisible = notice.Text.Length > 0;
        }
        return (card, Refresh);
    }

    private async Task RunTunnelAsync(Profile server, LoliaAccount user, LoliaAccount.Tunnel selected)
    {
        var operation = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        tunnelStop = operation;
        activeTunnelId = server.Id;
        tunnelMessage = T("正在连接…", "Connecting…", "正在連線…");
        try
        {
            var raw = await user.ConfigAsync(selected, operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            if (!store.IsReady(server)) throw new InvalidOperationException(WaitForServer);
            string config = LoliaTunnel.BuildConfig(raw, server.Port, selected.RemotePort);
            var progress = new Progress<string>(value =>
            {
                if (tunnelStop != operation) return;
                switch (value)
                {
                    case "online":
                        tunnelAddress = selected.PublicAddress;
                        tunnelMessage = T("映射已开启", "Forwarding active", "映射已開啟");
                        break;
                    case "reconnecting":
                        tunnelAddress = "";
                        tunnelMessage = T("正在重新连接", "Reconnecting", "正在重新連線");
                        break;
                    default:
                        if (value.StartsWith("address=", StringComparison.Ordinal)) tunnelAddress = value[8..];
                        break;
                }
            });
            await LoliaWorker.RunAsync(config, selected.RemotePort, progress, operation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception ex) { Status(ex.Message); }
        finally
        {
            void Clear()
            {
                tunnelStop = null;
                operation.Dispose();
                activeTunnelId = null;
                tunnelAddress = tunnelMessage = "";
                updateServer?.Invoke();
            }
            if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) Clear();
            else Avalonia.Threading.Dispatcher.UIThread.Post(Clear);
        }
    }
}
