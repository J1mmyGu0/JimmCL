using Avalonia.Controls;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private LoliaAccount? account;
    private CancellationTokenSource? signingIn;
    private CancellationTokenSource? tunnelStop;
    private Task? tunnelTask;
    private string? activeTunnelId;
    private string deviceCode = "";
    private string tunnelAddress = "";
    private string tunnelMessage = "";

    private (Control View, Action Refresh) RoomControls(Profile server)
    {
        var host = ButtonFor(T("创建陶瓦房间", "Host with Terracotta", "建立陶瓦房間"), () => StartRoomAsync(null, server));
        var leave = ButtonFor(T("关闭房间", "Close room", "關閉房間"), LeaveRoomAsync);
        var address = new TextBox { IsReadOnly = true };
        var copy = Copy(T("复制房间码", "Copy room code", "複製房間碼"), address, () => address.Text);
        var label = Text("");
        void Refresh()
        {
            bool belongs = hostId == server.Id;
            host.IsEnabled = store.IsReady(server) && !roomActive && entering == null;
            leave.IsVisible = belongs;
            var value = belongs ? room.Room : "";
            if (address.Text != value) address.Text = value;
            address.IsVisible = copy.IsVisible = !string.IsNullOrEmpty(value);
            label.Text = belongs ? roomError ?? DescribeRoom() : !store.IsReady(server) ? WaitForServer : "";
        }
        return (Card("Terracotta", Row(host, leave, copy), label, address), Refresh);
    }

    private async Task SignInAsync(bool restore)
    {
        if (signingIn != null || account != null) return;
        using var login = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        signingIn = login;
        try
        {
            if (restore)
            {
                string? saved = await context.Vault.ReadAsync(LoliaAccount.VaultKey);
                login.Token.ThrowIfCancellationRequested();
                if (saved == null) return;
                account = await LoliaAccount.RestoreAsync(saved, login.Token);
                return;
            }
            var progress = new Progress<string>(code =>
            {
                if (signingIn != login || login.IsCancellationRequested) return;
                deviceCode = code;
                updateServer?.Invoke();
                try { Open("https://dash.lolia.link/oauth/device"); }
                catch { Status("https://dash.lolia.link/oauth/device"); }
            });
            var authorized = await LoliaAccount.LoginAsync(progress, login.Token);
            login.Token.ThrowIfCancellationRequested();
            account = authorized;
            if (!await context.Vault.SaveAsync(LoliaAccount.VaultKey, authorized.ForVault()))
                Status(T("登录仅在本次运行期间有效", "Signed in for this session only", "登入僅在本次執行期間有效"));
        }
        catch (UnauthorizedAccessException)
        {
            await context.Vault.DeleteAsync(LoliaAccount.VaultKey);
            Status(T("Lolia 授权已过期，请重新登录", "Your Lolia login expired. Sign in again.", "Lolia 授權已過期，請重新登入"));
        }
        finally
        {
            signingIn = null;
            deviceCode = "";
            updateServer?.Invoke();
        }
    }

    private (Control View, Action Refresh) LoliaControls(Profile server)
    {
        var label = Text("");
        var address = new TextBox { IsReadOnly = true };
        var device = new TextBox { IsReadOnly = true };
        var copyCode = Copy(T("复制设备码", "Copy device code", "複製裝置碼"), device, () => deviceCode);
        var auth = ButtonFor(T("登录 Lolia", "Sign in to Lolia", "登入 Lolia"), () => SignInAsync(false));
        var cancel = ActionButton(T("取消登录", "Cancel sign-in", "取消登入"), () => signingIn?.Cancel());
        var picker = new ComboBox { MinWidth = 225, MaxWidth = 460 };
        List<LoliaAccount.Tunnel> tunnels = [];
        LoliaAccount? loadedFor = null;
        var logout = ButtonFor(T("退出 Lolia", "Sign out", "登出 Lolia"), async () =>
        {
            if (signingIn != null) return;
            tunnelStop?.Cancel();
            account = null;
            await context.Vault.DeleteAsync(LoliaAccount.VaultKey);
        });
        var refresh = ButtonFor(T("刷新隧道", "Refresh tunnels", "重新整理隧道"), async () =>
        {
            var user = account ?? throw new InvalidOperationException("Lolia");
            var results = await user.ListAsync(server.Port, closing.Token);
            if (account != user) return;
            loadedFor = user;
            tunnels = results;
            picker.ItemsSource = tunnels.Select(t => t.Label).ToArray();
            picker.SelectedIndex = tunnels.Count == 0 ? -1 : 0;
            if (tunnels.Count == 0) Status(T("没有匹配本机端口的 TCP 隧道", "No TCP tunnel matches the local port", "沒有符合本機連接埠的 TCP 隧道"));
        });
        var connect = ButtonFor(T("启动映射", "Start forwarding", "啟動映射"), async () =>
        {
            if (account == null || loadedFor != account || picker.SelectedIndex < 0 || tunnelStop != null) return;
            var selected = tunnels[picker.SelectedIndex];
            if (!await context.ConfirmAsync(T("将服务器公开至 Lolia 隧道？建议开启白名单。",
                "Expose this server through Lolia? A whitelist is recommended.", "將伺服器公開至 Lolia 隧道？建議開啟白名單。"))) return;
            if (!store.IsReady(server) || account == null || loadedFor != account || tunnelStop != null) return;
            tunnelTask = RunTunnelAsync(server, account, selected);
        });
        var disconnect = ActionButton(T("停止映射", "Stop forwarding", "停止映射"), () => tunnelStop?.Cancel());
        var controls = Row(picker, refresh, connect, disconnect);
        var copy = Copy(T("复制公网地址", "Copy public address", "複製公網位址"), address, () => address.Text);
        var card = Card("Lolia FRP", label, Row(auth, cancel, logout, copyCode), device,
            Text(T($"配置 TCP 隧道指向 127.0.0.1:{server.Port}，关闭代理协议。",
                $"Forward TCP to 127.0.0.1:{server.Port} and turn off the proxy protocol.",
                $"設定 TCP 隧道指向 127.0.0.1:{server.Port}，關閉代理協定。")),
            ActionButton(T("管理隧道", "Manage tunnels", "管理隧道"), () => Open("https://dash.lolia.link/dash/tunnel")),
            controls, address, copy);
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
            }
            bool active = activeTunnelId == server.Id;
            auth.IsVisible = account == null && signingIn == null;
            cancel.IsVisible = signingIn != null;
            logout.IsVisible = controls.IsVisible = account != null;
            device.IsVisible = copyCode.IsVisible = deviceCode.Length > 0;
            if (device.Text != deviceCode) device.Text = deviceCode;
            string visibleAddress = active ? tunnelAddress : "";
            if (address.Text != visibleAddress) address.Text = visibleAddress;
            address.IsVisible = copy.IsVisible = active && tunnelAddress.Length > 0;
            connect.IsEnabled = store.IsReady(server) && picker.SelectedIndex >= 0 && tunnelStop == null;
            disconnect.IsVisible = active;
            label.Text = (account?.UserName ?? "") + (active ? " · " + tunnelMessage : "");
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
