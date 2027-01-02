using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal static class ExternalLoginChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-provider-");
        try
        {
            var settings = new DesktopSettings { Root = dir.FullName, Language = "zh-CN" };
            using var context = new DesktopContext(null!,dir.FullName,settings);
            Task.Run(() => YggdrasilChecks.Run(context,check)).GetAwaiter().GetResult();
        }
        finally { dir.Delete(true); }
#if !JIMMCL_ONLINE_ONLY
        CheckWindow(check);
#endif
    }

#if !JIMMCL_ONLINE_ONLY
    sealed class Provider : HttpMessageHandler
    {
        public int Requests;
        public bool Hold;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if (request.RequestUri?.AbsolutePath.EndsWith("/authserver/authenticate",StringComparison.Ordinal) == true ||
                request.RequestUri?.AbsolutePath.EndsWith("/authserver/refresh",StringComparison.Ordinal) == true) Requests++;
            if (request.Method == HttpMethod.Post &&
                request.RequestUri?.AbsoluteUri == ExternalLogin.LittleSkin.Server + "authserver/authenticate")
            {
                using var login = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                {
                    clientToken = login.RootElement.GetProperty("clientToken").GetString(),
                    accessToken = "fixture-dropped-role",
                    selectedProfile = new { name = "River", id = "0123456789abcdef0123456789abcdef" }
                }) };
            }
            if (request.RequestUri?.Host != "fixture.invalid") return new(HttpStatusCode.NotFound);
            if (request.Method == HttpMethod.Get)
            {
                if (request.RequestUri.AbsolutePath == "/avatar.png")
                    return new(HttpStatusCode.OK) { Content = new ByteArrayContent(File.ReadAllBytes(
                        Path.Combine(AppContext.BaseDirectory,"Images","Skins","Alex.png"))) };
                const string id = "abcabc1234567890abcabc1234567890";
                if (request.RequestUri.AbsolutePath != "/api/sessionserver/session/minecraft/profile/" + id)
                    return new(HttpStatusCode.NotFound);
                var texture = new { textures = new { SKIN = new { url = "https://fixture.invalid/avatar.png" } } };
                var data = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(texture));
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                    { id, name = "星屿", properties = new[] { new { name = "textures", value = data } } }) };
            }
            if (Hold) await Task.Delay(Timeout.Infinite,ct);
            using var content = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            var body = content.RootElement;
            var token = body.GetProperty("clientToken").GetString();
            var alice = new { name = "Alex", id = "00112233445566778899aabbccddeeff" };
            var two = new { name = "Steve", id = "102132435465768798a9bacbdcedfe0f" };
            var profiles = new[] { alice, two, new { name = "星屿", id = "abcabc1234567890abcabc1234567890" },
                new { name = "SkyWalker", id = "32415263748596a7b8c9d0e1f2a3b4c5" },
                new { name = "晨曦", id = "12345678abcdef12345678abcdef1234" },
                new { name = "River", id = "0123456789abcdef0123456789abcdef" } };
            if (request.RequestUri.AbsoluteUri == "https://fixture.invalid/api/authserver/authenticate")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                    clientToken = token, accessToken = "fixture-unbound", availableProfiles = profiles }) };
            if (request.RequestUri.AbsoluteUri == "https://fixture.invalid/api/authserver/refresh")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                    clientToken = token, accessToken = "fixture-bound", selectedProfile = body.GetProperty("selectedProfile").Clone() }) };
            return new(HttpStatusCode.BadRequest);
        }
    }

    // Avalonia storage types are not user-implementable. Build the actual Win32
    // virtual file that Chrome supplies with text/plain, without using the desktop.
    static IStorageFile BrowserShortcut(string content)
    {
        var type = Assembly.Load("Avalonia.Win32").GetType("Avalonia.Win32.OleVirtualFileData",true)!;
        object New(string name, params object?[] args) => Activator.CreateInstance(
            type.GetNestedType(name,BindingFlags.Public | BindingFlags.NonPublic)!,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,null,args,null)!;
        return (IStorageFile)New("VirtualStorageFile",New("Descriptor","Yggdrasil 外置登录 推荐 --- .url",null),
            Encoding.UTF8.GetBytes(content),New("Operation",null,1));
    }

    static void CheckWindow(Action<bool,string> check)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-provider-window-");
        var glass = MainWindow.BuiltInAppearance(true,true,18);
        var settings = new DesktopSettings { Language = "zh-CN", Root = Path.Combine(dir.FullName,"game"),
            Version = "Test-1", Animations = false, ShowStartupLogo = false, UpdateMode = 2,
            UpdateRelease = false, UpdateSnapshot = false, RoundedLayout = true,
            CommunityTheme = glass, WindowShape = glass.WindowShape!, HomeCards = [new("playtime"),new("launches")] };
        var path = Directory.CreateDirectory(Path.Combine(settings.Root,"versions","Test-1")).FullName;
        File.WriteAllText(Path.Combine(path,"Test-1.json"),"""{"id":"Test-1","type":"release","libraries":[]}""");
        File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
        var handler = new Provider();
        var window = new MainWindow(dir.FullName,settings,handler) { Width = 831, Height = 555 };
        var context = (DesktopContext)typeof(MainWindow).GetField("ctx",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
        context.Accounts.ProviderFixture = context.Http;
        IEnumerable<T> Visible<T>() where T:Control =>
            window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        T Find<T>(string name) where T:Control => Visible<T>().Single(c => c.Name == name);
        void CheckGenericCopy(string? heading = null)
        {
            var labels = Visible<TextBlock>().Select(t => t.Text)
                .Concat(Visible<Button>().Select(b => b.Content as string))
                .Concat(Visible<Button>().Select(b => AutomationProperties.GetName(b))).OfType<string>();
            check(!labels.Any(label => label.Contains("LittleSkin") || label.Contains("注册") || label.Contains("註冊") ||
                label.Contains("Register") || label.Contains("Registration URL")) &&
                !Visible<Button>().Any(b => b.Name == "VersionLittleSkin"),
                "external sign-in has no provider branding, presets or registration controls");
            if (heading != null)
                check(Visible<TextBlock>().Count(t => t.Text == heading) == 1,"single external sign-in heading: " + heading);
        }
        void CheckSignedOut()
        {
            check(context.Account.Type == "signed-out","missing service cannot reuse another profile");
            try
            {
                context.Accounts.ResolveLaunchAsync(settings.Version,default).GetAwaiter().GetResult();
                throw new Exception("launched without the configured provider");
            }
            catch (InvalidOperationException) { }
        }
        void Pump(int ms = 65)
        {
            var time = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(4);
            } while (time.ElapsedMilliseconds < ms);
        }
        void Wait(Func<bool> ready,string description)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 4000) Pump(15);
            check(ready(),description);
        }
        void Click(Button b)
        {
            b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        void Tap(string name)
        {
            var button = Find<Button>(name);
            Point Center() => button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;
            check(button.IsEffectivelyEnabled && button.IsHitTestVisible, "sign-in button enabled: " + name);
            window.MouseMove(Center()); Pump(35);
            var point = Center();
            window.MouseDown(point,MouseButton.Left);
            window.MouseUp(point,MouseButton.Left);
            window.MouseMove(new Point(500,100)); Pump();
        }
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: > 0 } folder) return;
            Directory.CreateDirectory(folder);
            using var shot = window.CaptureRenderedFrame()!;
            using var file = File.Create(Path.Combine(folder,"provider-"+name+".png"));
            shot.Save(file,new PngBitmapEncoderOptions());
        }
        try
        {
            window.SetRenderScaling(1.5);
            window.Show();
            Pump(220);
            Wait(() => Visible<Button>().Any(b => b.Name == "ExternalLoginTab"),"provider is on Play");
            Click(Find<Button>("ExternalLoginTab"));
            var server = Find<TextBox>("ProviderServer");
            var secret = Find<TextBox>("ProviderPassword");
            check(server.Text == "" && !server.IsReadOnly && secret.PasswordChar != default &&
                settings.LastProvider == null && context.Accounts.SelectedProvider is { Server: "" },
                "new external sign-in starts blank and masks the password");
            CheckGenericCopy("外置登录");
            CheckSignedOut();
            Capture("home");
            window.MouseMove(new Point(540,220)); Pump(125);
            Find<TextBox>("ProviderUsername").Text = "player@example.invalid";
            secret.Text = "fixture-secret";
            Click(Find<Button>("ProviderSubmit"));
            check(handler.Requests == 0 && secret.Text == "" && settings.LastProvider == null &&
                !Visible<Button>().Any(b => b.Classes.Contains("dialogAction")),
                "a blank server never submits credentials or substitutes an endpoint");
            secret.Text = "fixture-secret";
            server.Text = "http://fixture.invalid/api";
            check(secret.Text == "", "changing the destination clears the password");
            Find<TextBox>("ProviderUsername").Text = "player@example.invalid";
            server.Text = "https://fixture.invalid/api";
            secret.Text = "fixture-secret";
            Click(Find<Button>("ProviderSubmit"));
            Button Confirm() => Visible<Button>().Single(b => b.Classes.Contains("dialogAction") && b.Classes.Contains("highlight"));
            check(handler.Requests == 0 && Visible<TextBlock>().Any(t => t.Text?.Contains("https://fixture.invalid/api/") == true),
                "first custom sign-in asks about the actual destination before sending credentials");
            Click(Confirm());
            void WaitPicker()
            {
                Wait(() => Visible<RadioButton>().Count(b => b.GroupName == "YggdrasilProfile") == 6,"provider character picker");
                check(!Confirm().IsEnabled && Confirm().Content as string == "确定" &&
                    Visible<TextBlock>().Any(t => t.Text == "选择使用的角色"),
                    "explicit choice required before confirmation");
            }
            WaitPicker();
            Visible<RadioButton>().Single(b => b.Content as string == "Steve").IsChecked = true;
            Pump();
            check(Confirm().IsEnabled,"picking a character enables OK");
            Click(Confirm());
            Wait(() => Visible<TextBlock>().Any(t => t.Name == "ProviderCharacter" && t.Text == "Steve"),"selected character on Play");
            check(handler.Requests == 2 && context.GetAccountAsync(default).GetAwaiter().GetResult() is
                { Type: "mojang", Name: "Steve", AccessToken: "fixture-bound", AuthServer: "https://fixture.invalid/api/" },
                "bound service session reaches the launcher");
            var remembered = new ExternalLogin("https://fixture.invalid/api/");
            check(settings.LastProvider == remembered && Visible<StackPanel>().Any(t => ToolTip.GetTip(t) as string == remembered.Server),
                "signed-in account includes the saved endpoint in its tooltip");
            void Pencil()
            {
                var label = Find<TextBlock>("ProviderCharacter");
                window.MouseMove(label.TranslatePoint(new Point(2,2),window)!.Value);
                Pump();
                var edit = Find<Button>("ProviderEditCharacter");
                var logout = Find<Button>("ProviderSignOut");
                check(edit.Opacity == 1 && logout.Opacity == 1 &&
                    edit.TranslatePoint(default,window)!.Value.X < label.TranslatePoint(default,window)!.Value.X &&
                    logout.TranslatePoint(default,window)!.Value.X > label.TranslatePoint(default,window)!.Value.X,
                    "hover shows the role pencil to the left and account switch to the right");
                Click(edit);
                if (Visible<TextBox>().FirstOrDefault(b => b.Name == "ProviderReauth") is { } password)
                {
                    password.Text = "fixture-secret";
                    Click(Confirm());
                }
                WaitPicker();
            }
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") != null) Pump(4900);
            Pencil();
            Capture("choose");
            Click(Visible<Button>().Single(b => b.Classes.Contains("dialogAction") && !b.Classes.Contains("highlight")));
            check(context.Account.Name == "Steve" && handler.Requests == 3,"canceling the pencil keeps the active role");
            Pencil();
            Visible<RadioButton>().Single(b => b.Content as string == "星屿").IsChecked = true;
            Pump();
            Capture("picked");
            Click(Confirm());
            Wait(() => Visible<TextBlock>().Any(t => t.Name == "ProviderCharacter" && t.Text == "星屿"),"pencil changes the visible role");
            check(context.Account.Name == "星屿" && context.Account.Uuid == "abcabc1234567890abcabc1234567890" && handler.Requests == 5,
                "new role and UUID reach the active session");
            var character = Find<TextBlock>("ProviderCharacter");
            window.MouseMove(character.TranslatePoint(new Point(2,2),window)!.Value);
            Pump();
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") != null) Pump(4200);
            Capture("signed-in");
            Pencil();
            Visible<RadioButton>().Single(b => b.Content as string == "Steve").IsChecked = true;
            Click(Confirm());
            Wait(() => context.Account.Name == "Steve" && handler.Requests == 7,"switch back to the original character");
            int afterPencil = handler.Requests;
            settings.LastProvider = null;
            CheckSignedOut();
            settings.LastProvider = remembered;
            var instance = context.For(settings.Version);
            instance.LoginProvider = settings.LastProvider;
            settings.PreferProvider = false;
            check(context.Accounts.ResolveLaunchAsync("Other",default).GetAwaiter().GetResult().Type == "legacy" &&
                context.Accounts.ResolveLaunchAsync(settings.Version,default).GetAwaiter().GetResult().Name == "Steve",
                "launch resolves the target version, not the currently displayed version");
            context.Accounts.IndependentClient = true;
            check(context.Accounts.SelectedProvider == null && context.Account.Type == "legacy",
                "independent clients ignore a previous Java provider");
            context.Accounts.IndependentClient = false;
            check(context.Account.AuthServer == instance.LoginProvider!.Server,"return to Java restores its service");
            instance.LoginProvider = null;
            settings.PreferProvider = true;
            string json = File.ReadAllText(Path.Combine(dir.FullName,"desktop.json"));
            check(!json.Contains("fixture-secret") && !json.Contains("player@example.invalid") && !json.Contains("fixture-bound") &&
                !json.Contains("fixture-unbound"),"credentials must stay out of settings");
            var old = JsonSerializer.Deserialize<ExternalLogin>(
                """{"Server":"https://fixture.invalid/api/","Name":"LittleSkin","Register":"https://fixture.invalid/register"}""");
            check(old == remembered && !JsonSerializer.Serialize(old).Contains("Register") &&
                !JsonSerializer.Serialize(old).Contains("LittleSkin"),"legacy settings retain only the real sign-in URL");
            window.OpenPage("profile"); Pump();
            check(Find<TextBlock>("ProfilePlayerName").Text == "Steve" && Find<TextBlock>("ProfileAccountType").Text == "外置",
                "Me shows the current external character");
            void OpenProviderSettings()
            {
                window.OpenPage("instance"); Pump();
                Click(Visible<Button>().First(b => b.Classes.Contains("side") && (AutomationProperties.GetName(b) == "设置" ||
                    b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "设置"))));
                var mode = Find<ComboBox>("VersionLoginMode");
                check(mode.SelectedIndex == 0,"an unfixed version follows the Play tab");
                mode.SelectedIndex = 1; Pump();
            }
            OpenProviderSettings();
            var save = Find<Button>("SaveVersionProvider");
            var versionUrl = Find<TextBox>("VersionProviderServer");
            CheckGenericCopy();
            check(versionUrl.Text == "","new version bindings have no preset");
            Click(save);
            check(instance.LoginProvider == null && context.Account.Name == "Steve" && settings.LastProvider == remembered,
                "an empty version URL cannot replace the working provider");
            var locked = new ExternalLogin("https://version.invalid/service/");
            versionUrl.Text = locked.Server.TrimEnd('/');
            save.GetVisualAncestors().OfType<MyCard>().First().BringIntoView(); Pump(150);
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") != null) Pump(2750);
            Capture("settings");
            Click(save);
            check(instance.LoginProvider == locked && settings.LastProvider == remembered,
                "manual per-version URL is normalized without changing the global provider");
            CheckSignedOut();
            window.ShowHome(); Pump();
            check(!Visible<Button>().Any(b => b.Name == "ExternalLoginTab") && Find<Button>("ProviderSubmit").IsEnabled &&
                Find<TextBox>("ProviderServer").IsReadOnly && Find<TextBox>("ProviderServer").Text == locked.Server,
                "a version lock shows just its own sign-in form");
            CheckGenericCopy("外置登录");
            window.OpenPage("accounts"); Pump();
            CheckGenericCopy("外置登录");
            check(Find<TextBox>("ProviderServer").Text == locked.Server,"account settings show the locked destination");
            instance.LoginProvider = new ExternalLogin("");
            window.ShowHome(); Pump();
            check(Find<TextBox>("ProviderServer").Text == "" && Find<TextBox>("ProviderServer").IsReadOnly,
                "malformed legacy binding does not prefill the global address");
            CheckSignedOut();
            instance = settings.Instances[path] = new InstanceSettings();
            window.ShowHome(); Pump();
            Click(Find<Button>("ProviderSignOut"));
            check(context.Account.Type == "signed-out" && handler.Requests == afterPencil,"sign out clears only the local session");
            Find<TextBox>("ProviderServer").Text = "http://fixture.invalid/api";
            Find<TextBox>("ProviderUsername").Text = "player@example.invalid";
            secret = Find<TextBox>("ProviderPassword");
            secret.Text = "fixture-secret";
            Click(Find<Button>("ProviderSubmit"));
            check(handler.Requests == afterPencil && secret.Text == "", "invalid endpoint was rejected before sending credentials");
            Click(Visible<Button>().First(b => AutomationProperties.GetName(b) == "离线"));
            check(context.Account.Type == "legacy" && context.Accounts.SelectedProvider == null,"can leave external mode");
            Click(Find<Button>("BtnToggleSidebar"));
            Click(Find<Button>("CompactLoginMode"));
            Click(Find<Button>("CompactProvider"));
            check(AutomationProperties.GetName(Find<Button>("CompactLoginMode")) == "外置登录" &&
                !Visible<Border>().Any(b => b.Name == "CompactLoginMenu"),"compact provider choice closes the menu");
            Click(Find<Button>("CompactProviderLogin"));
            check(Find<TextBox>("ProviderServer").Text == "https://fixture.invalid/api/" &&
                Find<TextBox>("ProviderPassword").Text == "","expanding restores only the last successful provider URL");
            handler.Hold = true;
            Find<TextBox>("ProviderUsername").Text = "player@example.invalid";
            Find<TextBox>("ProviderPassword").Text = "fixture-secret";
            Click(Find<Button>("ProviderSubmit"));
            Click(Confirm());
            Wait(() => handler.Requests == afterPencil + 1,"delayed sign-in reached transport");
            Click(Find<Button>("ProviderCancel"));
            Wait(() => Visible<Button>().Any(b => b.Name == "ProviderSubmit" && b.IsEnabled),"cancel releases the login form");
            check(context.Account.Type == "signed-out","canceled login did not select an account");
            handler.Hold = false;
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") != null) Pump(5500);
            window.Width = 810; window.Height = 470;
            foreach (var language in new[] { "zh-TW", "en-US", "zh-CN" })
            {
                settings.Language = language;
                window.ShowHome(); Pump(140);
                CheckGenericCopy(context.T("外置登录","External sign-in","外部登入"));
                var tab = Find<Button>("ExternalLoginTab");
                var toggle = Find<Button>("BtnToggleSidebar");
                window.MouseMove(tab.TranslatePoint(new Point(16,13),window)!.Value);
                Pump();
                var right = Visible<Button>().Where(b => b.Name is "MicrosoftLoginTab" or "OfflineLoginTab" or "ExternalLoginTab")
                    .Max(b => b.TranslatePoint(new Point(b.Bounds.Width,0),window)!.Value.X);
                var edge = toggle.TranslatePoint(default,window)!.Value;
                check(right + 6 <= edge.X && tab.Bounds.Width >= 66 &&
                    toggle.Bounds is { Width: 28,Height: 24 } && toggle.Content is PathIcon { Width: 11, Height: 11 },
                    $"external login and collapse controls fit {language} ({right} / {edge.X})");
                Capture(language);
                window.MouseMove(new Point(500,100)); Pump();
            }
            const string prefix = "authlib-injector:yggdrasil-server:";
            const string link = "https://littleskin.cn/api/yggdrasil";
            foreach (string value in new[] { prefix+"http://littleskin.cn/api/yggdrasil", prefix+link+"?token=bad",
                prefix+"https://littleskin.cn.invalid/api/yggdrasil",prefix+Uri.EscapeDataString(Uri.EscapeDataString(link)),
                "unrelated", link+"\nhttps://fixture.invalid",prefix+"https://attacker@littleskin.cn/api/yggdrasil" })
            {
                using var invalid = new DataTransfer();
                invalid.Add(DataTransferItem.CreateText(value));
                check(!MainWindow.IsLittleSkinDrop(invalid),"only the exact LittleSkin service can be dropped");
            }
            Tap("OfflineLoginTab");
            Click(Find<Button>("BtnToggleSidebar"));
            check(context.Account.Type == "legacy" && AutomationProperties.GetName(Find<Button>("CompactLoginMode")) == "离线",
                "the dropped link starts from the collapsed offline login");
            using var data = new DataTransfer();
            string encoded = prefix + Uri.EscapeDataString(link);
            foreach (var (format, value, encoding) in new[] {
                ("UniformResourceLocatorW",encoded+"\0",Encoding.Unicode),
                ("UniformResourceLocator",link+"\0",Encoding.UTF8),
                ("text/uri-list",encoded+"\r\n",Encoding.UTF8),
                ("text/x-moz-url",encoded+"\nYggdrasil",Encoding.Unicode) })
            {
                if (!OperatingSystem.IsWindows() && format.StartsWith("Uniform")) continue;
                using var linkData = new DataTransfer();
                linkData.Add(DataTransferItem.Create(DataFormat.CreateBytesPlatformFormat(format),encoding.GetBytes(value)));
                check(MainWindow.IsLittleSkinDrop(linkData),"read a browser link without plain text: "+format);
            }
            using var card = OperatingSystem.IsWindows() ? BrowserShortcut("[InternetShortcut]\r\nURL=https://littleskin.cn/user\r\n") : null;
            if (card != null) data.Add(DataTransferItem.CreateFile(card));
            data.Add(DataTransferItem.CreateText(encoded+"\r\n"));
            check(MainWindow.IsLittleSkinDrop(data),"recognize the browser's encoded authlib-injector URI");
            var enter = new DragEventArgs(DragDrop.DragEnterEvent,data,window,new Point(150,150),KeyModifiers.None);
            window.RaiseEvent(enter); Pump();
            check(enter.DragEffects == DragDropEffects.Copy && Find<Border>("FileDropOverlay").Child is TextBlock text &&
                text.Text == "松开以设置外置登录\n" + link + "/",$"authlib drag overlay ({enter.DragEffects}, handled={enter.Handled})");
            var over = new DragEventArgs(DragDrop.DragOverEvent,data,window,new Point(160,140),KeyModifiers.None)
                { DragEffects = DragDropEffects.Link };
            window.RaiseEvent(over); Pump();
            check(over.Handled && over.DragEffects == DragDropEffects.Link &&
                Find<Border>("FileDropOverlay").Child is TextBlock banner && banner.Text!.Contains(link),
                "link-only browser sources retain the provider overlay over a virtual shortcut");
            CheckGenericCopy();
            Capture("drag");
            window.RaiseEvent(new DragEventArgs(DragDrop.DropEvent,data,window,new Point(150,150),KeyModifiers.None));
            Pump(180);
            check(instance.LoginProvider == ExternalLogin.LittleSkin && handler.Requests == afterPencil + 1 &&
                Find<TextBox>("ProviderServer").Text == link + "/" && Find<TextBox>("ProviderServer").IsReadOnly &&
                settings.LastProvider == remembered &&
                Find<TextBox>("ProviderUsername").Text == "" && Find<TextBox>("ProviderPassword").Text == "" &&
                context.Account.Type == "signed-out" && !Visible<Border>().Any(b => b.Name == "FileDropOverlay") &&
                !Visible<TextBlock>().Any(t => t.Text == "文件安装结果"),
                "drop binds only the target version, expands Play and never submits credentials");
            CheckGenericCopy();
            Capture("dropped");
            void CheckSavedMode(bool external)
            {
                using var reopened = new DesktopContext(null!,dir.FullName,null,new Provider());
                check(reopened.For(settings.Version).LoginProvider == ExternalLogin.LittleSkin &&
                    reopened.For(settings.Version).LoginMode == (external ? VersionLoginMode.External : VersionLoginMode.Standard) &&
                    reopened.Accounts.SelectedProvider == (external ? ExternalLogin.LittleSkin : null) &&
                    context.Accounts.SelectedProvider == reopened.Accounts.SelectedProvider &&
                    reopened.Accounts.VersionProvider == ExternalLogin.LittleSkin && !reopened.Accounts.ProviderLocked &&
                    reopened.Account.Type == (external ? "signed-out" : context.Account.Type) &&
                    reopened.Settings.LastProvider == remembered && settings.LastProvider == remembered &&
                    reopened.Accounts.ProviderFor("Other") == null && context.Accounts.ProviderFor("Other") == null,
                    "reopening preserves the selected mode and the version-local provider without affecting other versions");
            }
            CheckSavedMode(true);
            // A display profile suffices to exercise the Microsoft tab. No vault
            // or sign-in operation is involved, and the portrait is cached locally.
            settings.Microsoft = true;
            settings.ProfileIssuer = Accounts.Client;
            settings.ProfileName = "FixtureMS";
            settings.ProfileUuid = "00112233445566778899aabbccddeeff";
            string texture = new('a',32);
            settings.ProfileSkin = "https://textures.minecraft.net/texture/" + texture;
            Directory.CreateDirectory(Path.Combine(dir.FullName,"avatars"));
            File.Copy(Path.Combine(AppContext.BaseDirectory,"Images","Skins","Alex.png"),
                Path.Combine(dir.FullName,"avatars",texture + ".png"));
            void SelectLogin(string mode,bool compact)
            {
                if (compact)
                {
                    Tap("CompactLoginMode");
                    Tap("Compact" + mode);
                    string label = mode switch { "Microsoft" => "正版", "Offline" => "离线", _ => "外置登录" };
                    check(AutomationProperties.GetName(Find<Button>("CompactLoginMode")) == label &&
                        !Visible<Border>().Any(b => b.Name == "CompactLoginMenu"), "compact sign-in changed to " + mode);
                }
                else
                {
                    string name = (mode == "Provider" ? "External" : mode) + "LoginTab";
                    Tap(name);
                    check(Find<Button>(name).Classes.Contains("current"), "expanded sign-in changed to " + mode);
                }
                CheckSavedMode(mode == "Provider");
            }
            void CheckOffline()
            {
                check(context.Account.Type == "legacy" && context.Accounts.ForLaunch(settings.Version).Type == "legacy",
                    "offline is selected before resolving the launch");
                var account = context.Accounts.ResolveLaunchAsync(settings.Version,default).GetAwaiter().GetResult();
                check(account is { Type: "legacy", AuthServer: null } && account.Name == settings.OfflineName &&
                    context.Account == account && context.Accounts.ForLaunch(settings.Version) == account,
                    "switching to offline also removes the provider from launch authentication");
            }
            foreach (bool compact in new[] { false,true })
            {
                if (compact) Click(Find<Button>("BtnToggleSidebar"));
                SelectLogin("Microsoft",compact);
                check(context.Account is { Type: "msa", Name: "FixtureMS", AuthServer: null } &&
                    context.Accounts.ForLaunch(settings.Version) == context.Account,
                    "switching to Microsoft selects its own profile without a provider");
                SelectLogin("Offline",compact);
                CheckOffline();
                SelectLogin("Provider",compact);
                CheckSignedOut();
                if (compact) Tap("CompactProviderLogin");
                var restored = Find<TextBox>("ProviderServer");
                check(restored.IsReadOnly && restored.Text == link + "/" && Find<TextBox>("ProviderPassword").Text == "" &&
                    handler.Requests == afterPencil + 1, "reselecting the dropped provider restores only its own URL");
                CheckGenericCopy();
            }
            Capture("reselected");
            if (OperatingSystem.IsWindows())
            {
                instance.LoginProvider = null;
                foreach (var content in new[] {
                    "[InternetShortcut]\r\nURL=https://littleskin.cn.invalid/api/yggdrasil\r\n",
                    "[InternetShortcut]\r\nURL="+link+"\r\nURL=https://fixture.invalid/",
                    "[InternetShortcut]\r\nURL="+link+"\r\n"+new string('x',8192),
                    "[InternetShortcut]\r\nURL="+encoded+"\r\n" })
                {
                    using var onlyFile = new DataTransfer();
                    using var file = BrowserShortcut(content);
                    onlyFile.Add(DataTransferItem.CreateFile(file));
                    window.RaiseEvent(new DragEventArgs(DragDrop.DragEnterEvent,onlyFile,window,default,KeyModifiers.None));
                    window.RaiseEvent(new DragEventArgs(DragDrop.DragOverEvent,onlyFile,window,default,KeyModifiers.None));
                    check(Find<Border>("FileDropOverlay").Child is TextBlock status && status.Text == "松开以检查外置登录地址",
                        "a virtual .url alone is not an installer or a trusted provider");
                    window.RaiseEvent(new DragEventArgs(DragDrop.DropEvent,onlyFile,window,default,KeyModifiers.None));
                    Pump(160);
                    bool recognized = content.Contains(encoded);
                    check((instance.LoginProvider == ExternalLogin.LittleSkin) == recognized &&
                        handler.Requests == afterPencil + 1 && !Visible<TextBlock>().Any(t => t.Text == "文件安装结果"),
                        "only an unambiguous, bounded HTTPS shortcut can select a provider");
                }
            }
            var custom = new ExternalLogin("https://fixture.invalid/api/");
            instance.LoginProvider = custom;
            instance.LoginMode = VersionLoginMode.Fixed;
            using var plain = new DataTransfer();
            plain.Add(DataTransferItem.CreateText(encoded));
            window.RaiseEvent(new DragEventArgs(DragDrop.DropEvent,plain,window,new Point(150,150),KeyModifiers.None));
            Pump();
            CheckGenericCopy();
            check(Visible<TextBlock>().Any(t => t.Text?.Contains(link + "/") == true),
                "replacement confirmation shows the exact HTTPS destination");
            Click(Visible<Button>().Single(b => b.Classes.Contains("dialogAction") && !b.Classes.Contains("highlight")));
            check(instance.LoginProvider == custom && context.Accounts.ProviderLocked && handler.Requests == afterPencil + 1,
                "declining a provider replacement keeps the old binding");

            // Old previews persisted only the endpoint. Keep it selected until
            // the user explicitly changes modes, without forcing another drop.
            instance = settings.Instances[path] = JsonSerializer.Deserialize<InstanceSettings>(
                """{"LoginProvider":{"Server":"https://littleskin.cn/api/yggdrasil/"}}""")!;
            window.ShowHome(); Pump();
            check(!context.Accounts.ProviderLocked && Find<Button>("ExternalLoginTab").Classes.Contains("current") &&
                Find<TextBox>("ProviderServer").IsReadOnly && Find<TextBox>("ProviderServer").Text == link + "/",
                "a legacy drop still selects its own read-only address and allows switching");
            SelectLogin("Offline",false);
            CheckOffline();
            window.ShowHome(); Pump();
            check(Find<Button>("OfflineLoginTab").Classes.Contains("current"), "returning home respects the offline choice");
            SelectLogin("Provider",false);
            CheckSignedOut();
            Find<TextBox>("ProviderUsername").Text = "fixture@example.invalid";
            Find<TextBox>("ProviderPassword").Text = "fixture-secret";
            Click(Find<Button>("ProviderSubmit"));
            Wait(() => Visible<TextBlock>().Any(t => t.Name == "ProviderCharacter" && t.Text == "River"),
                "the local test service signed in the dropped profile");
            var role = context.Accounts.ResolveLaunchAsync(settings.Version,default).GetAwaiter().GetResult();
            check(role is { Type: "mojang", Name: "River", AccessToken: "fixture-dropped-role" } &&
                role.AuthServer == link + "/" && role == context.Account && handler.Requests == afterPencil + 2,
                "the version launches with the authenticated external role");
            SelectLogin("Offline",false);
            CheckOffline();
            SelectLogin("Provider",false);
            check(context.Accounts.ResolveLaunchAsync(settings.Version,default).GetAwaiter().GetResult() == role &&
                handler.Requests == afterPencil + 2 && settings.LastProvider == remembered,
                "switching back restores the role without a second login or changing the global address");

            OpenProviderSettings();
            check(Find<TextBox>("VersionProviderServer").Text == link + "/","manual pin keeps the remembered URL");
            Click(Find<Button>("SaveVersionProvider"));
            window.ShowHome(); Pump();
            check(context.Accounts.ProviderLocked && !Visible<Button>().Any(b => b.Name == "ExternalLoginTab") &&
                LocalState.Load(dir.FullName).Instances[path].LoginMode == VersionLoginMode.Fixed &&
                context.Account == role, "manually pinning the same address remains mandatory on Play");
            window.RaiseEvent(new DragEventArgs(DragDrop.DropEvent,plain,window,new Point(150,150),KeyModifiers.None));
            Pump(180);
            CheckSavedMode(true);
            check(Find<Button>("ExternalLoginTab").Classes.Contains("current") && context.Account == role &&
                handler.Requests == afterPencil + 2, "another explicit drop enables switching without signing in again");
            SelectLogin("Offline",false);
            CheckOffline();
        }
        finally { window.Close(); Pump(); dir.Delete(true); }
    }
#endif
}
