using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Platform;

internal static class MicrosoftLoginChecks
{
    const string FirstId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    const string SecondId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    const string FirstSkin = "11111111111111111111111111111111";
    const string SecondSkin = "22222222222222222222222222222222";

    public static void Run(Action<bool, string> require)
    {
        var folder = Directory.CreateTempSubdirectory("jimmcl-microsoft-");
        string root = folder.FullName;
        string legacyKey = "msa-" + Accounts.Client;
        string secondKey = legacyKey + "-" + SecondId;
        var vault = new CredentialVault(root);
        var settings = new DesktopSettings
        {
            Language = "zh-CN", UpdateMode = 2, Root = root, PreferMicrosoft = true, Microsoft = true,
            ProfileIssuer = Accounts.Client, ProfileName = "LegacyUser",
            ProfileSkin = "http://textures.minecraft.net/texture/" + FirstSkin,
            MicrosoftProfiles = [new(Accounts.Client, SecondId, "SecondUser"), new("another-client", "", "HiddenUser")]
        };
        MainWindow? window = null;
        try
        {
            require(vault.SaveAsync(legacyKey, "legacy-fixture").GetAwaiter().GetResult() &&
                vault.SaveAsync(secondKey, "second-fixture").GetAwaiter().GetResult(), "fixture vault unavailable");
            File.WriteAllText(Path.Combine(root, "launcher-consent.v1"), "1");
            File.WriteAllText(Path.Combine(root, "launcher-consent.v2"), "1");
            var api = new FakeLogin(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "Skins", "Alex.png")));
            window = new MainWindow(root, settings, api);
            window.Show();
            IEnumerable<T> Visible<T>() where T : Control =>
                window.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);
            bool Has(string text) => Visible<TextBlock>().Any(label => label.Text == text);
            Button FindButton(string name) => Visible<Button>().Single(button =>
                button.Name == name || AutomationProperties.GetName(button) == name);
            ComboBox AccountsMenu() => Visible<ComboBox>().Single(combo => combo.Name == "ComboAccounts");
            void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Wait(Func<bool> done, string failure)
            {
                var watch = Stopwatch.StartNew();
                while (!done() && watch.Elapsed < TimeSpan.FromSeconds(5))
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(5);
                }
                require(done(), failure);
            }
            bool SkinCached(string hash) => File.Exists(Path.Combine(root, "avatars", hash + ".png"));

            Wait(() => Has("LegacyUser") && SkinCached(FirstSkin), "legacy HTTP texture did not load over HTTPS");
            Click(FindButton("切换账号"));
            Wait(() => Visible<ComboBox>().Any(combo => combo.Name == "ComboAccounts"), "switch did not reopen sign-in");
            var options = AccountsMenu();
            require(options.Items.Cast<object>().Select(item => item.ToString()).SequenceEqual(
                ["添加新账号", "LegacyUser", "SecondUser"]), "switch lost the legacy account or mixed issuers");
            var arrow = options.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(path => path.Name == "DropDownGlyph");
            Wait(() => arrow.Bounds.Width > 0,"account dropdown arrow did not lay out");
            var arrowBounds = arrow.Bounds;
            options.IsDropDownOpen = true;
            Wait(() => arrow.RenderTransform?.Value.M11 < -.99,"account dropdown arrow did not flip");
            require(arrow.RenderTransformOrigin == RelativePoint.Center && arrow.Bounds == arrowBounds,
                "account dropdown arrow rotates around a fixed center");
            if (Environment.GetEnvironmentVariable("JIMMCL_SOCIAL_CAPTURE") is { Length: > 0 } capture)
            {
                Directory.CreateDirectory(capture);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var frame = window.CaptureRenderedFrame()!;
                using var file = File.Create(Path.Combine(capture,"account-picker.png"));
                frame.Save(file,new PngBitmapEncoderOptions());
            }
            options.IsDropDownOpen = false;
            options.SelectedIndex = 1;
            var login = FindButton("BtnLogin");
            Click(login);
            Wait(() => Equals(login.Content, "5%"), "sign-in button did not show progress");
            require(!login.IsEnabled && !options.IsEnabled, "credentials remained editable during sign-in");
            api.ReleaseFirst.TrySetResult();
            Wait(() => Has("LegacyRenamed") && Has("登录成功！"), "successful saved-account login did not refresh or notify");
            Click(FindButton("切换账号"));
            Wait(() => Visible<ComboBox>().Any(combo => combo.Name == "ComboAccounts"), "could not switch from first account");
            options = AccountsMenu();
            require(options.Items.Cast<object>().Select(item => item.ToString()).Contains("LegacyRenamed"),
                "updated account name was not saved");
            options.SelectedIndex = 2;
            Click(FindButton("BtnLogin"));
            Wait(() => Has("SecondUser") && SkinCached(SecondSkin), "second account or UUID skin fallback did not appear");
            require(api.UsedPublicProfile && vault.ReadAsync(legacyKey).GetAwaiter().GetResult() == "legacy-fixture" &&
                vault.ReadAsync(secondKey).GetAwaiter().GetResult() == "second-fixture", "switch changed stored credentials");
            Click(FindButton("切换账号"));
            Wait(() => Visible<ComboBox>().Any(combo => combo.Name == "ComboAccounts"), "could not switch from second account");
            var restored = LocalState.Load(root);
            using var fresh = new DesktopContext(window,folder.CreateSubdirectory("new-sign-in").FullName,
                new DesktopSettings { Language = "zh-CN", UpdateMode = 2 },api);
            bool presented = false;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var signIn = fresh.Accounts.ResolveAsync(deadline.Token,(url,code) =>
            {
                presented = url.Host == "www.microsoft.com" && code == "FIXTURE";
                return Task.CompletedTask;
            });
            Wait(() => signIn.IsCompleted,"fresh device sign-in did not finish");
            var signedIn = signIn.GetAwaiter().GetResult();
            require(presented && api.UsedDeviceCode && signedIn is { Name: "LegacyRenamed", Type: "msa" } &&
                signedIn.ClientId == Accounts.Client && fresh.Accounts.HasProfile,
                "device code, Minecraft account and local issuer all match the selected client");
            require(restored.MicrosoftProfiles.Count(profile => profile.Issuer == Accounts.Client) == 2 &&
                restored.MicrosoftProfiles.Any(profile => profile.Name == "LegacyRenamed"), "account list did not persist");
            require(!File.ReadAllText(Path.Combine(root, "desktop.json")).Contains("-fixture", StringComparison.Ordinal),
                "a credential appeared in the settings");
        }
        finally
        {
            settings.Animations = false;
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            folder.Delete(true);
        }
    }

    sealed class FakeLogin(byte[] skin) : HttpMessageHandler
    {
        internal TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool UsedPublicProfile { get; private set; }
        internal bool UsedDeviceCode { get; private set; }
        bool second;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var address = request.RequestUri!;
            switch (address.Host)
            {
                case "login.microsoftonline.com" when address.AbsolutePath.EndsWith("/devicecode", StringComparison.Ordinal):
                    var deviceForm = await request.Content!.ReadAsStringAsync(ct);
                    if (!deviceForm.Contains("client_id=" + Accounts.Client,StringComparison.Ordinal))
                        throw new InvalidOperationException("Wrong OAuth application for new sign-in");
                    return Json(new { verification_uri = "https://www.microsoft.com/devicelogin",
                        user_code = "FIXTURE", device_code = "fixture-device", interval = 2, expires_in = 900 });
                case "login.microsoftonline.com" when address.AbsolutePath.EndsWith("/token", StringComparison.Ordinal):
                    string body = await request.Content!.ReadAsStringAsync(ct);
                    if (!body.Contains("client_id=" + Accounts.Client,StringComparison.Ordinal))
                        throw new InvalidOperationException("Wrong OAuth application for saved profile");
                    if (body.Contains("device_code=fixture-device",StringComparison.Ordinal))
                    {
                        UsedDeviceCode = true;
                        second = false;
                        return Json(new { access_token = "oauth-test", refresh_token = "fresh-fixture" });
                    }
                    second = body.Contains("refresh_token=second-fixture", StringComparison.Ordinal);
                    if (!second && !body.Contains("refresh_token=legacy-fixture", StringComparison.Ordinal))
                        throw new InvalidOperationException("Wrong saved credential");
                    if (!second) await ReleaseFirst.Task.WaitAsync(ct);
                    return Json(new { access_token = "oauth-test" });
                case "user.auth.xboxlive.com":
                    return Json(new { Token = "xbox-test" });
                case "xsts.auth.xboxlive.com":
                    return Json(new { Token = "xsts-test", DisplayClaims = new { xui = new[] { new { uhs = "fixture" } } } });
                case "api.minecraftservices.com" when request.Method == HttpMethod.Post:
                    return Json(new { access_token = "minecraft-test" });
                case "api.minecraftservices.com":
                    return second ? Json(new { id = SecondId, name = "SecondUser" }) :
                        Json(new { id = FirstId, name = "LegacyRenamed", skins = new[] {
                            new { state = "ACTIVE", url = "http://textures.minecraft.net/texture/" + FirstSkin } } });
                case "sessionserver.mojang.com" when address.Segments.Last() == SecondId:
                    UsedPublicProfile = true;
                    string textures = JsonSerializer.Serialize(new { textures = new { SKIN = new {
                        url = "http://textures.minecraft.net/texture/" + SecondSkin } } });
                    return Json(new { properties = new[] { new { name = "textures",
                        value = Convert.ToBase64String(Encoding.UTF8.GetBytes(textures)) } } });
                case "textures.minecraft.net" when address.Scheme == "https":
                    return new(HttpStatusCode.OK) { Content = new ByteArrayContent(skin) };
                default:
                    return new(HttpStatusCode.NotFound);
            }
        }

        static HttpResponseMessage Json<T>(T content) => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(content, options: new JsonSerializerOptions())
        };
    }
}
