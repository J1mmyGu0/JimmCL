#if !JIMMCL_ONLINE_ONLY
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    bool CanDropProvider => !importingDroppedFiles && CanConfigureProvider;
    bool CanConfigureProvider => accepted && !disposed && operation == null &&
        !isLaunching && !navigating && !changingPage && OverlayHost.Children.Count == 1 && !ctx.Accounts.IndependentClient;

    // Browser drags may expose a link, text and a virtual .url simultaneously.
    // Only the exact HTTPS service can be configured. Never open a dropped URI.
    static bool IsLittleSkinAddress(string? value)
    {
        const string prefix = "authlib-injector:yggdrasil-server:";
        if (value is not { Length: > 0 and <= 512 }) return false;
        var text = value.Trim();
        if (text.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
            text = System.Net.WebUtility.UrlDecode(text[prefix.Length..]);
        return text.Equals(ExternalLogin.LittleSkin.Server,StringComparison.OrdinalIgnoreCase) ||
            text.Equals(ExternalLogin.LittleSkin.Server.TrimEnd('/'),StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsLittleSkinDrop(IDataTransfer transfer)
    {
        if (IsLittleSkinAddress(transfer.TryGetText())) return true;
        string? Read(string format, Encoding encoding)
        {
            var bytes = transfer.TryGetValue(DataFormat.CreateBytesPlatformFormat(format));
            return bytes is { Length: > 0 and <= 4096 } ? encoding.GetString(bytes).TrimEnd('\0') : null;
        }
        if (OperatingSystem.IsWindows() &&
            (IsLittleSkinAddress(Read("UniformResourceLocatorW", Encoding.Unicode)) ||
             IsLittleSkinAddress(Read("UniformResourceLocator", Encoding.UTF8)))) return true;
        return IsLittleSkinAddress(Read("text/uri-list", Encoding.UTF8)) ||
            IsLittleSkinAddress(Read("text/x-moz-url", Encoding.Unicode)?.Split('\n',2)[0]);
    }

    // A virtual file's stream can be opened only once. Do this only on Drop,
    // never during DragOver, and never interpret a title or path as a server.
    static async Task<bool> IsLittleSkinShortcutAsync(IStorageFile shortcut, CancellationToken ct)
    {
        using var stream = await shortcut.OpenReadAsync();
        var bytes = new byte[8193];
        int count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken: ct);
        if (count == bytes.Length) return false;
        using var reader = new StreamReader(new MemoryStream(bytes,0,count), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        bool section = false;
        string? target = null;
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.StartsWith('[')) section = line.Equals("[InternetShortcut]",StringComparison.OrdinalIgnoreCase);
            if (!section || !line.StartsWith("URL=",StringComparison.OrdinalIgnoreCase)) continue;
            if (target != null) return false;
            target = line[4..].TrimEnd('\0');
        }
        return IsLittleSkinAddress(target);
    }

    async Task DropProviderAsync(IStorageFile? shortcut)
    {
        string id = ctx.Version, root = ctx.Root;
        importingDroppedFiles = true;
        try
        {
            if (shortcut != null && !await IsLittleSkinShortcutAsync(shortcut, closing.Token))
            {
                Report(T("未识别到认证地址，请拖入外置登录卡片。","Drag the external sign-in card with its authentication URL.",
                    "未辨識到認證網址，請拖入外部登入卡片。"));
                return;
            }
            if (id == ctx.Version && root == ctx.Root && CanConfigureProvider) await DropLittleSkinAsync();
        }
        catch (Exception)
        {
            if (!disposed) Report(T("无法设置外置登录。","Could not set up external sign-in.","無法設定外部登入。"),HintKind.Red);
        }
        finally { importingDroppedFiles = false; }
    }

    async Task DropLittleSkinAsync()
    {
        var id = ctx.Version;
        var root = ctx.Root;
        if (id.Length > 0 && Game.IsInstalled(id))
        {
            var instance = ctx.For(id);
            if (instance.LoginProvider is { } original && original.Server != ExternalLogin.LittleSkin.Server)
            {
                if (!await ctx.ConfirmAsync(T($"将 {id} 的外置登录改为以下认证地址？",
                    $"Change the sign-in address for {id} to the following URL?", $"將 {id} 的外部登入改為以下認證網址？") +
                    "\n" + ExternalLogin.LittleSkin.Server)) return;
                if (disposed || operation != null || id != ctx.Version || root != ctx.Root ||
                    !ReferenceEquals(instance,ctx.For(id)) || original != instance.LoginProvider) return;
            }
            instance.LoginProvider = ExternalLogin.LittleSkin;
            instance.LoginMode = VersionLoginMode.External;
            ctx.Save();
        }
        else
        {
            S.LastProvider = ExternalLogin.LittleSkin;
            ctx.Accounts.SelectProvider();
        }
        cached.Remove("home");
        await Navigate("home");
        if (page.Content is SplitPage home && current == "home")
        {
            home.SetCollapsed(false);
            if (id.Length != 0 && ctx.Accounts.ProviderFor(id) == ExternalLogin.LittleSkin)
                EnqueueHint(T($"已为 {id} 设置外置登录。",$"External sign-in is set up for {id}.",
                    $"已為 {id} 設定外部登入。"), HintKind.Green);
        }
    }

    ExternalLogin ReadProvider(string? api)
    {
        Uri server;
        try { server = YggdrasilClient.Server(api ?? ""); }
        catch (ArgumentException)
        {
            throw new ArgumentException(T("请填写完整的 HTTPS 认证地址，不包含账号、查询参数或片段。",
                "Enter an HTTPS API URL without credentials, a query or a fragment.",
                "請填寫完整的 HTTPS 認證網址，不包含帳號、查詢參數或片段。"));
        }
        return new(server.AbsoluteUri);
    }

    Control ProviderOptions(InstanceSettings instance)
    {
        var saved = instance.LoginProvider;
        var mode = VersionSelect(saved == null || instance.SwitchableProvider ? 0 : 1,
            T("跟随启动页","Use the Play tab","跟隨啟動頁"),
            T("固定外置登录","Require external sign-in","固定外部登入"));
        mode.Name = "VersionLoginMode";
        var api = Field(saved?.Server ?? "", "https://…/api/yggdrasil/");
        api.Name = "VersionProviderServer";
        var address = Setting(T("认证地址","Sign-in URL","認證網址"),api);
        address.IsVisible = mode.SelectedIndex == 1;
        mode.SelectionChanged += (_,_) => address.IsVisible = mode.SelectedIndex == 1;
        var save = Click(T("保存登录方式","Save sign-in method","儲存登入方式"),() =>
        {
            instance.LoginProvider = mode.SelectedIndex == 1 ? ReadProvider(api.Text) : null;
            instance.LoginMode = instance.LoginProvider == null ? VersionLoginMode.Legacy : VersionLoginMode.Fixed;
            ctx.Save();
            cached.Remove("home");
            Report(T("已保存这个版本的登录方式。","Sign-in settings saved for this version.","已儲存此版本的登入方式。"),HintKind.Green);
        });
        save.Name = "SaveVersionProvider";
        save.Classes.Add("primary");
        return Options(T("登录方式","Sign-in method","登入方式"),
            Setting(T("此版本使用","For this version","此版本使用"),mode),address,save);
    }

    async Task<int?> ChooseCharacter(IReadOnlyList<string> names)
    {
        var items = names.Select(name => new RadioButton { Content = name, GroupName = "YggdrasilProfile" }).ToArray();
        var choices = Column(items);
        choices.Spacing = 0;
        if (!await PromptAsync("",T("选择使用的角色","Choose a character","選擇使用的角色"),T("确定","OK","確定"),[],
                content: choices)) return null;
        int index = Array.FindIndex(items,r => r.IsChecked == true);
        return index < 0 ? null : index;
    }

    async Task ChangeProviderCharacter(GameAccount active,CancellationToken ct)
    {
        async Task<string?> Password()
        {
            var password = Field("",T("密码","Password","密碼"));
            password.Name = "ProviderReauth";
            password.PasswordChar = '●';
            try
            {
                return await PromptAsync("",T("验证账号密码","Verify your password","驗證帳號密碼"),
                    T("继续","Continue","繼續"),[],content:password) ? password.Text : null;
            }
            finally { password.Text = ""; }
        }
        bool multiple = false;
        Task<int?> Select(IReadOnlyList<string> names)
        {
            multiple = true;
            return ChooseCharacter(names);
        }
        if (!await ctx.Accounts.ReselectAsync(active,Password,Select,ct)) return;
        ShowHome();
        var name = ctx.Account.Name;
        if (active.Uuid != ctx.Account.Uuid)
            EnqueueHint(T($"已切换至角色 {name}。",$"Switched to {name}.",$"已切換至角色 {name}。"),HintKind.Green);
        else if (!multiple)
            EnqueueHint(T("当前账号只有一个可用角色。","This account has only one available character.",
                "目前帳號只有一個可用角色。"),HintKind.Blue);
    }

    Control ProviderIdentity(GameAccount active)
    {
        Button ActionIcon(string id,string glyph,string label,Func<Task> action)
        {
            var button = ActionButton(label,action);
            button.Name = id;
            button.Classes.Add("flat");
            button.Content = Glyph(glyph,15);
            button.Foreground = Blue;
            button.Width = button.Height = 28;
            ToolTip.SetTip(button,label);
            AutomationProperties.SetName(button,label);
            return button;
        }
        var edit = ActionIcon("ProviderEditCharacter","BtnEdit",T("更换角色","Change character","更換角色"),
            () => Run(ct => ChangeProviderCharacter(active,ct),silent:true));
        var signOut = ActionIcon("ProviderSignOut","BtnExit",T("切换账号","Switch account","切換帳號"),async () =>
        {
            if (operation != null || !ReferenceEquals(active,ctx.Account)) return;
            await ctx.Accounts.SignOut();
            ShowHome();
        });
        var name = Text(active.Name,14);
        name.Name = "ProviderCharacter";
        var labels = Column(name);
        labels.Spacing = 2;
        if (!Hidden("mail") && !string.IsNullOrEmpty(active.ServiceUsername))
        {
            var account = Text(active.ServiceUsername,12);
            account.Foreground = Ink("#888888");
            labels.Children.Add(account);
        }
        foreach (var label in labels.Children.OfType<TextBlock>())
        {
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        var info = new Grid { ColumnDefinitions = new("42,*,42"), Background = Brushes.Transparent };
        Cell(info,edit,0);
        Cell(info,labels,0,1);
        Cell(info,signOut,0,2);
        ToolTip.SetTip(labels,active.AuthServer);
        // Keep keyboard access when the pointer is outside the account panel.
        var identity = Column(ProfilePortrait(),info);
        identity.Background = Brushes.Transparent;
        var track = new TitleTrack();
        var scale = new ScaleTransform(.65,.65);
        edit.RenderTransform = signOut.RenderTransform = scale;
        edit.Opacity = signOut.Opacity = 0;
        void Reveal()
        {
            bool show = identity.IsPointerOver || identity.IsKeyboardFocusWithin;
            double start = edit.Opacity;
            double duration = show ? 140 : 120;
            track.Run(identity,TabMotion,duration,ms =>
            {
                var t = TitleMix(start,show ? 1 : 0,TabSlideEase.Ease(ms/duration));
                edit.Opacity = signOut.Opacity = t;
                scale.ScaleX = scale.ScaleY = .65 + .35*t;
            });
        }
        identity.PropertyChanged += (_,e) =>
        {
            if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) Reveal();
        };
        return identity;
    }

    Control ProviderLogin(bool locked, bool showTitle = true)
    {
        if (ctx.Account is { AuthServer: not null } active) return ProviderIdentity(active);
        // Never substitute the global address for a missing version-specific one.
        var provider = locked ? ctx.Accounts.VersionProvider : S.LastProvider;
        var api = Field(provider?.Server ?? "",T("认证地址（HTTPS）","Sign-in URL (HTTPS)","認證網址（HTTPS）"));
        api.Name = "ProviderServer";
        api.IsReadOnly = locked;
        api.TextWrapping = TextWrapping.Wrap;
        var username = Field("", T("账号","Account","帳號"));
        username.Name = "ProviderUsername";
        var password = Field("", T("密码","Password","密碼"));
        password.Name = "ProviderPassword";
        password.PasswordChar = '●';
        password.DetachedFromVisualTree += (_,_) => password.Text = "";
        api.PropertyChanged += (_,e) => { if (e.Property == TextBox.TextProperty) password.Text = ""; };
        CancellationTokenSource? pending = null;
        var cancel = Click(T("取消登录","Cancel sign-in","取消登入"),() => pending?.Cancel());
        cancel.Name = "ProviderCancel";
        cancel.IsVisible = false;
        cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
        Button submit = null!;
        submit = ActionButton(T("登录","Sign in","登入"),() => Run(Submit,silent:true),true);
        cancel.DetachedFromVisualTree += (_,_) => pending?.Cancel();
        async Task Submit(CancellationToken ct)
        {
            try
            {
                var target = ReadProvider(api.Text);
                var user = username.Text?.Trim() ?? "";
                var secret = password.Text ?? "";
                password.Text = "";
                if (user.Length == 0 || secret.Length == 0)
                    throw new ArgumentException(T("请输入外置账号和密码。","Enter your provider account and password.","請輸入外部帳號和密碼。"));
                if (target.Server != ExternalLogin.LittleSkin.Server && !await ctx.ConfirmAsync(T("请仅使用此服务的账号和密码。","Use only your credentials for this provider.",
                    "請僅使用此服務的帳號和密碼。") + "\n" + target.Server,
                    T("外置登录","External sign-in","外部登入"),T("登录","Sign in","登入"))) return;
                if (TopLevel.GetTopLevel(api) != this) return;
                pending = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cancel.IsVisible = true;
                submit.IsVisible = false;
                api.IsEnabled = username.IsEnabled = password.IsEnabled = false;
                if (!await ctx.Accounts.SignInServiceAsync(target,user,secret,ChooseCharacter,pending.Token)) return;
                pending.Dispose();
                pending = null;
                ShowHome();
                EnqueueHint(T("外置登录成功！","Signed in successfully.","外部登入成功！"), HintKind.Green);
            }
            finally
            {
                pending?.Dispose();
                pending = null;
                cancel.IsVisible = false;
                submit.IsVisible = true;
                api.IsEnabled = username.IsEnabled = password.IsEnabled = true;
                password.Text = "";
            }
        }
        submit.Name = "ProviderSubmit";
        password.KeyDown += (_,e) =>
        {
            if (e.Key != Key.Enter || !submit.IsEnabled) return;
            e.Handled = true;
            submit.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };
        var controls = Column(api,username,password,submit,cancel);
        controls.Spacing = 7;
        if (showTitle && !locked) controls.Children.Insert(0,Text(T("外置登录","External sign-in","外部登入"),17));
        submit.HorizontalAlignment = HorizontalAlignment.Stretch;
        return new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
}
#endif
