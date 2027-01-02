using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Skins;

internal static class ProviderPortraitChecks
{
    internal static void Run(Action<bool,string> check)
    {
#if JIMMCL_ONLINE_ONLY
        check(typeof(MainWindow).Assembly.GetType("JimmCL.Desktop.ProviderPortrait") == null,
            "online edition excludes external portrait downloads");
#else
        Task.Run(() => CheckRequests(check)).GetAwaiter().GetResult();
        CheckSession(check);
#endif
    }

#if !JIMMCL_ONLINE_ONLY
    const string Origin = "https://fixture.invalid:8443";
    const string Server = Origin+"/api/yggdrasil/";
    const string Id = "00112233445566778899aabbccddeeff";
    const string Other = "102132435465768798a9bacbdcedfe0f";
    const string Profile = Server+"sessionserver/session/minecraft/profile/"+Id;
    const string Skin = Origin+"/textures/face.png";
    static byte[] Png(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Images","Skins",name+".png"));
    static HttpResponseMessage ImageReply(string name) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Png(name)) };
    static HttpResponseMessage Metadata(string url = Skin,string id = Id,string profileId = Id)
    {
        string value = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new
        {
            profileId, profileName = "Player", textures = new { SKIN = new { url } }
        }));
        return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
        {
            id, name = "Player", properties = new[] { new { name = "textures",value } }
        }) };
    }

    sealed class Handler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) => respond(request,ct);
    }

    static async Task CheckRequests(Action<bool,string> check)
    {
        var calls = new List<string>();
        bool anonymous = true;
        Func<HttpResponseMessage> first = () => Metadata(), second = () => ImageReply("Alex");
        using var http = new HttpClient(new Handler((request,_) =>
        {
            anonymous &= request.Method == HttpMethod.Get && request.Content == null &&
                request.Headers.Authorization == null && !request.Headers.Contains("Cookie") && request.Headers.Referrer == null;
            calls.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(calls.Count == 1 ? first() : second());
        }));
        async Task<ProviderPortrait?> Read(string server = Server)
        {
            calls.Clear();
            return await ProviderPortrait.FetchAsync(http,server,Id,"Player",default);
        }
        var portrait = await Read();
        var expected = MainWindow.PortraitPixels(SkinImage.Decode(Png("Alex")))!.Value;
        check(portrait != null && portrait.Face.Pixels.SequenceEqual(expected.Face.Pixels) &&
            calls.SequenceEqual(new[] { Profile,Skin }) && anonymous,"anonymous profile and real face from the same HTTPS origin");
        check(await Read("http://fixture.invalid/") == null && calls.Count == 0,"insecure provider rejected before I/O");
        foreach (var url in new[] { "http://fixture.invalid:8443/a", "https://other.invalid/a", "https://fixture.invalid/a",
            "https://fixture.invalid.evil.invalid:8443/a", "https://user@fixture.invalid:8443/a",
            "https://@fixture.invalid:8443/a", Skin+"?key=bad", Skin+"#fragment", "/textures/face.png" })
        {
            first = () => Metadata(url);
            check(await Read() == null && calls.SequenceEqual(new[] { Profile }),"unsafe texture URL never requested: "+url);
        }
        static HttpResponseMessage Redirect() => new(HttpStatusCode.Found) { Headers = { Location = new Uri(Skin) } };
        foreach (var invalid in new Func<HttpResponseMessage>[] { Redirect, () => Metadata(id:Other), () => Metadata(profileId:Other),
            () => new(HttpStatusCode.OK) { Content = new StringContent("{}") },
            () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[65537]) } })
        {
            first = invalid;
            check(await Read() == null && calls.Count == 1,"redirect, wrong profile or malformed metadata stops at profile");
        }
        first = () => Metadata();
        foreach (var invalid in new Func<HttpResponseMessage>[] { Redirect,
            () => new(HttpStatusCode.OK) { Content = new StringContent("invalid PNG") },
            () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[SkinImage.MaxFileBytes+1]) },
            () => throw new HttpRequestException() })
        {
            second = invalid;
            check(await Read() == null && calls.Count == 2,"invalid or redirected texture falls back without a third request");
        }
    }

    static void CheckSession(Action<bool,string> check)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-portrait-");
        var settings = new DesktopSettings { Root = Path.Combine(dir.FullName,"game"), UpdateMode = 2, Animations = false };
        var late = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        int downloads = 0;
        CancellationToken firstRequest = default;
        var handler = new Handler(async (request,ct) =>
        {
            if (request.RequestUri?.AbsoluteUri == Server+"authserver/authenticate")
            {
                using var post = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
                string? clientToken = post.RootElement.GetProperty("clientToken").GetString();
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                    { clientToken,accessToken = "fixture",selectedProfile = new { id = Id,name = "Player" } }) };
            }
            if (request.RequestUri?.AbsoluteUri == Profile) return Metadata();
            if (request.RequestUri?.AbsoluteUri != Skin) return new(HttpStatusCode.NotFound);
            if (Interlocked.Increment(ref downloads) == 1) { firstRequest = ct; return await late.Task; }
            return downloads == 2 ? ImageReply("Alex") : new(HttpStatusCode.NotFound);
        });
        var owner = new MainWindow(dir.FullName,settings,handler);
        var context = (DesktopContext)typeof(MainWindow).GetField("ctx",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(owner)!;
        context.Accounts.ProviderFixture = context.Http;
        var portrait = owner.ProfilePortrait();
        var face = portrait.GetVisualDescendants().OfType<Image>().Single(i => i.Name == "MyProfileFace");
        var host = new Window { Content = portrait, Width = 100, Height = 100 };
        void Wait(Func<bool> ready,string reason)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.ElapsedMilliseconds < 3000)
            {
                Dispatcher.UIThread.RunJobs();
                host.UpdateLayout();
                Thread.Sleep(4);
            }
            check(ready(),reason);
        }
        void Login()
        {
            var session = context.Accounts.SignInServiceAsync(new(Server),"fixture","fixture",
                _ => Task.FromResult<int?>(0),default);
            Wait(() => session.IsCompleted,"fixture sign-in completes");
            check(session.GetAwaiter().GetResult(),"fixture selected profile");
        }
        bool Matches(string name)
        {
            if (face.Source is not Bitmap image) return false;
            using var copy = new MemoryStream();
            image.Save(copy,new PngBitmapEncoderOptions());
            return MainWindow.PortraitPixels(SkinImage.Decode(Png(name)))!.Value.Face.Pixels
                .SequenceEqual(SkinImage.Decode(copy.ToArray()).Pixels);
        }
        try
        {
            Login();
            host.Show();
            Wait(() => downloads == 1 && Matches("Steve"),"pending external portrait uses Steve");
            host.Content = null;
            Wait(() => face.Source == null && firstRequest.IsCancellationRequested,"detaching clears and cancels the old portrait");
            host.Content = portrait;
            Wait(() => downloads == 2 && Matches("Alex"),"remounted profile shows the selected external face");
            late.SetResult(ImageReply("Steve"));
            Dispatcher.UIThread.RunJobs();
            host.Content = null;
            Wait(() => face.Source == null,"detaching clears a previously painted face");
            host.Content = portrait;
            Wait(() => downloads == 2 && Matches("Alex"),"a remount reuses only this session's pixels");
            Login();
            Wait(() => downloads == 3 && Matches("Steve"),"a new session for the same UUID cannot inherit the old face");
        }
        finally
        {
            late.TrySetCanceled();
            host.Close();
            owner.Close();
            dir.Delete(true);
        }
    }
#endif
}
