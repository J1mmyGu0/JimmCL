using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Control AccountPage()
    {
        var name = Field(S.OfflineName,"Player");
        var server = Field("https://littleskin.cn/api/yggdrasil/");
        var username = Field("",T("外置账号","Provider account","外部帳號"));
        var password = Field("",T("外置账号密码","Provider password","外部帳號密碼"));
        password.PasswordChar = '●';
        var code = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 17, IsVisible = false };
        async Task Login(CancellationToken token)
        {
            try
            {
                await ctx.Accounts.ResolveAsync(token,(url, challenge) =>
                {
                    code.Text = T("在微软网页输入代码","Enter this code on the Microsoft page","在微軟網頁輸入代碼")
                        + "   " + challenge + "\n" + url;
                    code.IsVisible = true;
                    ctx.Open(url.AbsoluteUri);
                    return Task.CompletedTask;
                });
                ShowHome();
            }
            finally { code.Text = ""; code.IsVisible = false; }
        }
        async Task ThirdParty(CancellationToken token)
        {
            var url = new Uri((server.Text ?? "").Trim().TrimEnd('/') + "/", UriKind.Absolute);
            if (url.Scheme != "https" || url.UserInfo.Length > 0 || url.Query.Length > 0 || url.Fragment.Length > 0)
                throw new ArgumentException("HTTPS");
            if (!await ctx.ConfirmAsync(T("将外置账号登录到以下服务。请仅使用该服务的账号和密码。",
                "Sign in with credentials for this provider only.", "將外部帳號登入以下服務。請僅使用該服務的帳號和密碼。")
                + "\n" + url.AbsoluteUri)) return;
            try { await ctx.Accounts.SignInServiceAsync(url,username.Text?.Trim() ?? "",password.Text ?? "",token); }
            finally { password.Text = ""; }
            ShowHome();
        }
        return Scroll(Card(Text("Microsoft · " + (S.ProfileName.Length == 0 ? "Minecraft" : S.ProfileName),19),
                Text(T("登录后可使用已购买的 Minecraft Java 版。","Sign in with a Microsoft account that owns Java Edition.","登入後可使用已購買的 Minecraft Java 版。")),
                Row(ActionButton(T("微软登录","Sign in with Microsoft","微軟登入"),() => Run(Login),true),
                    ActionButton(T("退出账号","Sign out","登出帳號"),async () =>
                    {
                        await ctx.Accounts.SignOut(); cached.Clear(); RefreshPage();
                    })),code),
            Card(Text(T("离线账号","Offline profile","離線帳號"),18),
                Row(name,Click(T("使用离线账号","Use offline profile","使用離線帳號"),() =>
                {
                    ctx.Accounts.UseOffline(name.Text?.Trim() ?? "");
                    ShowHome();
                }))),
            Card(Text(T("外置登录","Third-party sign-in","外部登入"),18),Text("Yggdrasil API"),server,username,password,
                ActionButton(T("登录","Sign in","登入"),() => Run(ThirdParty))));
    }

    Control About() => AboutPage();
}
