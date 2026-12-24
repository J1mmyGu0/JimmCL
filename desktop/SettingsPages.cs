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
                Activate(ctx.Version);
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
            Activate(ctx.Version);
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
                    Activate(ctx.Version);
                }))),
            Card(Text(T("外置登录","Third-party sign-in","外部登入"),18),Text("Yggdrasil API"),server,username,password,
                ActionButton(T("登录","Sign in","登入"),() => Run(ThirdParty))));
    }

    Control Preferences()
    {
        var java = Field(ctx.JavaPath, T("自动选择 Java","Automatic Java selection","自動選擇 Java"));
        var installed = new ComboBox { MaxWidth = 470, MinWidth = 220 };
        installed.SelectionChanged += (_,_) => { if (installed.SelectedItem is string path) java.Text = path; };
        var releases = new ComboBox { ItemsSource = new[] { 8,16,17,21,25 }, SelectedIndex = 3 };
        var memory = Number(S.MemoryMb,512,1048576,256);
        var isolate = Check(T("隔离每个实例的游戏数据","Isolate game data by instance","隔離每個實例的遊戲資料"),S.Isolate);
        var hide = Check(T("游戏运行时隐藏启动器","Hide launcher during play","遊戲執行時隱藏啟動器"),S.HideDuringPlay);
        var curse = Field("", "CurseForge API");
        var builder = Field("", T("构筑者 API","Builder API","構築者 API"));
        curse.PasswordChar = builder.PasswordChar = '●';
        return Scroll(Card(Text(T("游戏启动","Launch","遊戲啟動"),20),isolate,hide,
                Row(Text(T("最大内存 MiB","Maximum memory (MiB)","記憶體上限 MiB")),memory)),
            Card(Text("Java",20),java,Row(Click(T("自动","Auto","自動"), () => java.Text = ""),
                ActionButton(T("浏览","Browse","瀏覽"),async () => java.Text = await ctx.ChooseFileAsync() ?? java.Text),
                ActionButton(T("查找 Java","Scan for Java","尋找 Java"),async () =>
                {
                    var found = await Task.Run(() => GameEngine.JavaCandidates().Distinct().ToArray());
                    installed.ItemsSource = found;
                    Report(string.Join(" · ","Java",found.Length));
                })),installed,
                Row(releases,ActionButton(T("安装 Java","Install Java","安裝 Java"), () => Run(async ct =>
                {
                    java.Text = await Game.EnsureJavaAsync((int)releases.SelectedItem!,new Progress<string>(ctx.Status),ct);
                })))),
            Card(Text(T("资源源配置","Resource providers","資源來源設定"),18),curse,builder,
                Text(T("留空保留已有配置。","Leave blank to keep existing settings.","留空以保留現有設定。"))),
            ActionButton(T("保存","Save","儲存"),async () =>
            {
                await ctx.StoreSourceAsync(false,curse.Text?.Trim() ?? "");
                await ctx.StoreSourceAsync(true,builder.Text?.Trim() ?? "");
                curse.Text = builder.Text = "";
                S.JavaPath = java.Text?.Trim() ?? ""; S.MemoryMb = (int)(memory.Value ?? 4096);
                S.Isolate = isolate.IsChecked == true; S.HideDuringPlay = hide.IsChecked == true;
                ctx.Save(); cached.Clear(); await Navigate("home");
            },true));
    }

    Control Appearance()
    {
        string[] languages = ["","zh-CN","zh-TW","en-US"];
        var language = new ComboBox { ItemsSource = new[] { T("跟随系统","System","跟隨系統"), "简体中文","繁體中文","English" },
            SelectedIndex = Math.Max(0,Array.IndexOf(languages,S.Language)) };
        var region = Field(S.Region,T("系统区域，例如 zh-CN","Region, e.g. en-US","系統地區，例如 zh-TW"));
        var font = Field(S.Font,T("系统字体","System font","系統字型"));
        var motdFont = Field(S.MotdFont,T("系统字体","System font","系統字型"));
        var background = Field(S.Background);
        var animations = Check(T("导航动画","Navigation animation","導覽動畫"),S.Animations);
        var compact = Check(T("紧凑导航","Compact navigation","精簡導覽"),S.Compact);
        var rooms = Check(T("显示联机房间","Show rooms","顯示連線房間"),!S.HideRooms);
        var servers = Check(T("显示服务器管理","Show servers","顯示伺服器管理"),!S.HideServers);
        var theme = new ComboBox { ItemsSource = new[] { T("星空蓝","Star blue","星空藍"), T("原版蓝","Original blue","原版藍") },
            SelectedIndex = S.Theme == 0 ? 1 : 0 };
        var apply = ActionButton(T("应用设置","Apply","套用設定"),async () =>
        {
            string locale = region.Text?.Trim() ?? "";
            if (locale != "") _ = CultureInfo.GetCultureInfo(locale);
            S.Language = languages[Math.Max(language.SelectedIndex,0)]; S.Region = locale;
            S.Font = font.Text?.Trim() ?? ""; S.MotdFont = motdFont.Text?.Trim() ?? "";
            S.Theme = theme.SelectedIndex == 1 ? 0 : 42; S.Background = background.Text ?? "";
            S.Animations = animations.IsChecked == true; S.Compact = compact.IsChecked == true;
            S.HideRooms = rooms.IsChecked != true; S.HideServers = servers.IsChecked != true;
            ctx.Save(); ApplyPresentation(); await Navigate("appearance");
        },true);
        return Scroll(Card(Text(T("语言与字体","Language and fonts","語言與字型"),20),Row(language,region),
                Text(T("启动器字体","Launcher font","啟動器字型")),font, Text("MOTD"),motdFont,
                Click(T("恢复默认字体","Reset fonts","還原預設字型"), () => font.Text = motdFont.Text = "")),
            Card(Text(T("主题与背景","Theme and background","主題與背景"),20), Row(theme,
                Click(T("获取 PCL 快照版","Get PCL Snapshot","取得 PCL 快照版"),() => ctx.Open("https://meloong.com/afd/a/LTCat"))),
                background, Row(ActionButton(T("选择背景","Choose image","選擇背景"),async () =>
                    background.Text = await ctx.ChooseFileAsync() ?? background.Text),
                    Click(T("清除背景","Clear","清除背景"),() => background.Text = ""))),
            Card(Text(T("导航","Navigation","導覽"),19),Row(animations,compact),Row(rooms,servers)),apply);
    }

    Control About()
    {
        const string github = "https://github.com/J1mmyGu0/JimmCL";
        return Scroll(Card(Text("Plain Craft Launcher · 龙腾猫跃",20),
            Text(T("JimmCL 是叶满径独立维护的 PCL 第三方改版。","JimmCL is an independent PCL derivative maintained by 叶满径.",
                "JimmCL 是叶满径獨立維護的 PCL 第三方改版。")),
            Row(Click(T("赞助原作者","Support the PCL author","贊助原作者"),() => ctx.Open("https://meloong.com/afd/a/LTCat")),
                Click("PCL",() => ctx.Open("https://github.com/Meloong-Git/PCL")))),
            Card(Text("Jimm Craft Launcher",21),Text("1.3.007-desktop   ·   PCL 2.99.1.1"),
                Text(RuntimeInformation.OSDescription + " · " + RuntimeInformation.ProcessArchitecture + " · " + RuntimeInformation.FrameworkDescription),
                Text(T("导航控件、部分动画及平台规则改编自 PCL 社区版，遵循 Apache 2.0 许可。",
                "Navigation, motion and platform rules adapted from PCL Community Edition under Apache 2.0.",
                "導覽控制項、部分動畫及平台規則改編自 PCL 社群版，遵循 Apache 2.0 授權。")),
                Row(Click("GitHub", () => ctx.Open(github)), Click("GitCode", () => ctx.Open("https://gitcode.com/J1mmyGu0/JimmCL")),
                    Click(T("反馈问题","Report issue","回報問題"), () => ctx.Open(github + "/issues")),
                    Click("PCL CE", () => ctx.Open("https://github.com/PCL-Community/PCL-CE")))));
    }
}
