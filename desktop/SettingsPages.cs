using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    async Task LoginMicrosoftAsync(SavedMicrosoftProfile? saved = null, Action<int>? progress = null)
    {
        await Run(async token =>
        {
            LoginOverlayHandle? dialog = null;
            try
            {
                await ctx.Accounts.ResolveAsync(token, (url, challenge) =>
                {
                    token.ThrowIfCancellationRequested();
                    dialog = ShowLoginOverlay(url, challenge, () => operation?.Cancel());
                    return Task.CompletedTask;
                }, saved, percent =>
                {
                    if (percent == 25) dialog?.Dispose();
                    progress?.Invoke(percent);
                });
            }
            finally
            {
                if (dialog != null)
                {
                    dialog.Dispose();
                    await dialog.Closed;
                }
            }
            cached.Remove("home");
            ShowHome();
            EnqueueHint(T("登录成功！","Signed in successfully.","登入成功！"), HintKind.Green);
        }, silent: true);
    }
    Control AccountPage()
    {
        var microsoft = Card(Text("Microsoft · " + (!ctx.Accounts.HasProfile || S.ProfileName.Length == 0 ? "Minecraft" : S.ProfileName),19),
                Text(T("登录后可使用已购买的 Minecraft Java 版。","Sign in with a Microsoft account that owns Java Edition.","登入後可使用已購買的 Minecraft Java 版。")),
                Row(ActionButton(T("微软登录","Sign in with Microsoft","微軟登入"),() => LoginMicrosoftAsync(),true),
                    ActionButton(T("退出账号","Sign out","登出帳號"),async () =>
                    {
                        await ctx.Accounts.SignOut(microsoft:true); cached.Clear(); RefreshPage();
                    })));
#if JIMMCL_ONLINE_ONLY
        return Scroll(microsoft);
#else
        var name = Field(S.OfflineName,"Player");
        var offline = Card(Text(T("离线账号","Offline profile","離線帳號"),18),
            Row(name,Click(T("使用离线账号","Use offline profile","使用離線帳號"),() =>
            {
                ctx.Accounts.UseOffline(name.Text?.Trim() ?? "");
                ShowHome();
            })));
        if (ctx.Accounts.IndependentClient) return Scroll(microsoft,offline);
        var provider = Card(Text(T("外置登录","External sign-in","外部登入"),18),
            ProviderLogin(ctx.Accounts.VersionProvider != null,showTitle:false));
        return Scroll(microsoft,offline,provider);
#endif
    }

    Control About() => AboutPage();
}
