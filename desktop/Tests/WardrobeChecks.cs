using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Skins;
using SkiaSharp;

internal static class WardrobeChecks
{
    const string Profile = "20000000000000000000000000000001";
    static readonly string[] Names = ["蓝冰", "森林", "Copper", "星芒", "樱花", "极地", "薄荷"];

    // Local atlases with distinct front, lining and wing regions. The red lining
    // should never appear on the outward-facing model.
    static byte[] Atlas(int id)
    {
        using var bitmap = new SKBitmap(64, 32);
        bitmap.Erase(SKColors.Transparent);
        SKColor[] colors = [new(40,94,193), new(0,137,131), new(176,87,45),
            new(99,61,158), new(201,81,120), new(43,119,160), new(14,140,79)];
        var main = colors[id];
        var trim = new SKColor((byte)(main.Red/2),(byte)(main.Green/2),(byte)(main.Blue/2));
        var accent = id%2 == 0 ? new SKColor(166,240,255) : new SKColor(255,220,142);
        for (int y = 0; y < 17; y++)
        for (int x = 0; x < 12; x++)
        {
            int d = Math.Abs(x*2-11) + 2*Math.Abs(y-7);
            var color = y <= 1 || y >= 15 || x is 0 or 11 ? trim :
                d == 7 || d < 3 || y == 13 ? accent : main;
            bitmap.SetPixel(x,y,color);
            if (x < 10) bitmap.SetPixel(x+12,y,SKColors.Red);
        }
        for (int y = 0; y < 20; y++)
        for (int x = 0; x < 10; x++)
        {
            if (x < Math.Max(0,(y-9)/4) || x > Math.Min(9,5+(y+1)/2)) continue;
            bitmap.SetPixel(36+x,2+y,x == Math.Max(0,(y-9)/4) || x == 9 ? trim :
                (x+y+id)%7 < 2 ? accent : main);
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    sealed class Service : HttpMessageHandler
    {
        public int Profiles, CapeChanges, SkinChanges, SkinAttempts;
        public bool Fail, NoActiveSkin;
        public TaskCompletionSource? HoldUpload;
        public byte[] Skin = [], Uploaded = [];
        public string Variant = "classic";

        async Task<HttpResponseMessage> Upload(HttpRequestMessage request, CancellationToken ct)
        {
            SkinAttempts++;
            if (request.Method != HttpMethod.Post || request.Content is not MultipartFormDataContent form)
                return new(HttpStatusCode.BadRequest);
            HttpContent Part(string name) => form.Single(p => p.Headers.ContentDisposition?.Name?.Trim('"') == name);
            var variant = await Part("variant").ReadAsStringAsync(ct);
            Uploaded = await Part("file").ReadAsByteArrayAsync(ct);
            if (HoldUpload is { } gate) await gate.Task.WaitAsync(ct);
            if (Fail) return new(HttpStatusCode.ServiceUnavailable);
            Variant = variant;
            SkinChanges++;
            return new(HttpStatusCode.NoContent);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/minecraft/profile/skins") return Upload(request,ct);
            if (uri.AbsolutePath == "/minecraft/profile/capes/active")
            {
                if (Fail) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                CapeChanges++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }
            if (uri.AbsolutePath == "/texture/1111111111111111")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Skin) });
            if (uri.AbsolutePath == "/minecraft/profile")
            {
                Interlocked.Increment(ref Profiles);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new
                {
                    id = Profile, name = "Demo",
                    skins = new[] { new { state = NoActiveSkin ? "INACTIVE" : "ACTIVE", variant = Variant.ToUpperInvariant(),
                        url = "https://textures.minecraft.net/texture/1111111111111111" } },
                    capes = Names.Select((alias,i) => new { alias, id = i.ToString("x32"),
                        state = i == 0 ? "ACTIVE" : "INACTIVE", url = $"https://textures.minecraft.net/texture/{i:x32}" })
                }) });
            }
            if (uri.Host == "textures.minecraft.net" && uri.AbsolutePath.StartsWith("/texture/0000000"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new ByteArrayContent(Atlas(uri.AbsolutePath[^1] - '0')) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    internal static void Run(Action<bool,string> require)
    {
        var bitmap = SkinImage.RenderCape(SkinImage.Decode(Atlas(0)));
        var regions = new int[3];
        bool lining = false, clipped = false;
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            int i = 4 * (y * bitmap.Width + x);
            if (bitmap.Pixels[i+3] == 0) continue;
            regions[x < 116 ? 0 : x < 224 ? 1 : 2]++;
            lining |= bitmap.Pixels[i+2] > 0 && bitmap.Pixels[i] == 0;
            clipped |= x == 0 || y == 0 || x == bitmap.Width-1 || y == bitmap.Height-1;
        }
        require(!clipped && !lining && regions.All(count => count > 2500),
            $"cloak and both wings visible ({string.Join(',',regions)}), clipped={clipped}, lining={lining}");
        // A bright stripe in the first two U columns must appear on the two
        // outer edges, with the darker inner texels meeting across the spine.
        var atlas = new SkinTexture(64,32,new byte[64 * 32 * 4]);
        for (int y = 2; y < 22; y++)
        for (int x = 36; x < 46; x++)
        {
            int i = (y * 64 + x) * 4;
            atlas.Pixels[i] = x < 38 ? (byte)250 : (byte)60;
            atlas.Pixels[i+3] = 255;
        }
        var wings = SkinImage.RenderCape(atlas);
        foreach (int y in new[] { 50, 98, 145 })
        {
            int Tone(int x) => wings.Pixels[(y * wings.Width + x) * 4];
            int[] row = Enumerable.Range(0,wings.Width).Where(x => Tone(x) > 0).ToArray();
            require(row.Length > 60 && Tone(row[0]) > 200 && Tone(row[^1]) > 200 && Tone(222) is > 0 and < 100,
                "standing elytra mirror their outer edges and meet at the back");
        }
        Check(1,false,require);
        Check(1.5,true,require);
    }

    static void Check(double scale, bool animate, Action<bool,string> require)
    {
        var directory = Directory.CreateTempSubdirectory("jimmcl-wardrobe-");
        var settings = new DesktopSettings { Root = Path.Combine(directory.FullName,"game"), Language = "zh-CN",
            Theme = 42, Animations = animate, RoundedLayout = scale > 1, ShowStartupLogo = false, UpdateMode = 2, HomeCards = [],
            Microsoft = true, PreferMicrosoft = true, ProfileIssuer = Accounts.Client, ProfileUuid = Profile, ProfileName = "Demo" };
        File.WriteAllBytes(Path.Combine(directory.FullName,MainWindow.LauncherConsentFileName), [1]);
        var service = new Service();
        var window = new MainWindow(directory.FullName,settings,service) { Width = 831, Height = 555 };
        window.SetRenderScaling(scale);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",flags)!.GetValue(window)!;
        typeof(Accounts).GetField("session",flags)!.SetValue(ctx.Accounts,new GameAccount("Demo",Profile,"fixture"));
        typeof(Accounts).GetField("validUntil",flags)!.SetValue(ctx.Accounts,DateTimeOffset.UtcNow.AddHours(1));
        using (var skin = new SKBitmap(64,64))
        {
            skin.Erase(SKColors.CornflowerBlue);
            using var png = skin.Encode(SKEncodedImageFormat.Png,100);
            service.Skin = png.ToArray();
        }
        // A model-only change must preserve the account texture, even when the wardrobe contains a different PNG.
        var localSkin = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Images","Skins","Alex.png"));
        var store = new WardrobeStore(ctx);
        store.Save(localSkin,"Alex",true);
        var wardrobe = new SkinPages(ctx).Wardrobe();
        T Named<T>(string name) where T:Control => wardrobe.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        void Pump(int milliseconds = 15)
        {
            var timer = Stopwatch.StartNew();
            do { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(4); }
            while (timer.ElapsedMilliseconds < milliseconds);
        }
        void Wait(Func<bool> done,string message)
        {
            var timer = Stopwatch.StartNew();
            while (!done() && timer.ElapsedMilliseconds < 5000) Pump();
            require(done(),message);
        }
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: >0 } output) return;
            Directory.CreateDirectory(output);
            using var image = window.CaptureRenderedFrame()!;
            using var file = File.Create(Path.Combine(output,$"wardrobe-{scale*100:0}-{name}.png"));
            image.Save(file,new PngBitmapEncoderOptions());
        }
        void Switch(bool capes)
        {
            var button = Named<Button>(capes ? "WardrobeCapes" : "WardrobeSkins");
            var point = button.TranslatePoint(new Point(button.Bounds.Width/2,18),window)!.Value;
            var marker = (TranslateTransform)Named<Border>("WardrobeSelection").RenderTransform!;
            var page = Named<Border>("WardrobePage");
            bool entered = false, moved = false;
            void Track(object? sender, AvaloniaPropertyChangedEventArgs args)
            {
                if (args.Property == Visual.OpacityProperty && page.Opacity < 1 && page.RenderTransform is TranslateTransform) entered = true;
                if (args.Property == TranslateTransform.YProperty && marker.Y is >0 and <36) moved = true;
            }
            page.PropertyChanged += Track;
            marker.PropertyChanged += Track;
            window.MouseMove(point); window.MouseDown(point,MouseButton.Left); window.MouseUp(point,MouseButton.Left);
            require(button.Classes.Contains("current"),"wardrobe tab selected");
            Wait(() => page.Opacity == 1 && page.RenderTransform == null && marker.Y == (capes ? 36 : 0),"wardrobe motion settles");
            page.PropertyChanged -= Track;
            marker.PropertyChanged -= Track;
            require(entered == animate, "entire wardrobe page enters together only with motion enabled");
            require(moved == animate, "selection slides between wardrobe options only with motion enabled");
            Pump();
        }
        void Click(Button button)
        {
            button.BringIntoView(); Pump(30);
            var point = button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;
            window.MouseMove(point); window.MouseDown(point,MouseButton.Left); window.MouseUp(point,MouseButton.Left);
            Pump(animate ? 400 : 40);
        }
        void Confirm(bool accept)
        {
            Wait(() => window.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("dialogAction")),"account confirmation remains required");
            require(window.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text?.Contains("Demo") == true),"confirmation names the intended account");
            Click(window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("dialogAction") &&
                b.Content as string == (accept ? "确定" : "取消")));
        }
        List<string> History() => (List<string>)typeof(MainWindow).GetField("history",flags)!.GetValue(window)!;
        void CheckArmModel()
        {
            var model = Named<ComboBox>("WardrobeArmModel");
            var apply = Named<Button>("WardrobeApplyArmModel");
            var host = window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "PanHint");
            var right = model.TranslatePoint(new Point(model.Bounds.Width,model.Bounds.Height/2),window)!.Value;
            var left = apply.TranslatePoint(new Point(0,apply.Bounds.Height/2),window)!.Value;
            require(model.SelectedIndex == 0 && !apply.IsEffectivelyEnabled && apply.Content as string == "应用" &&
                left.X >= right.X && Math.Abs(left.Y-right.Y) < 2,"apply sits beside the model selector and requires an explicit model");

            void Submit(int index)
            {
                model.SelectedIndex = index;
                Pump();
                require(apply.IsEffectivelyEnabled,"an explicit arm model enables apply");
                int profiles = service.Profiles;
                Click(apply);
                require(!window.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("dialogAction")),
                    "model-only apply does not open a confirmation");
                Wait(() => service.Profiles > profiles && apply.IsEffectivelyEnabled && model.IsEffectivelyEnabled,
                    "one click checks the current account and releases the model controls");
                require(window.IsCurrentDetail(wardrobe,out _) && Named<Button>("WardrobeSkins").Classes.Contains("current"),
                    "model change stays on the skins tab");
            }
            void Change(int index,string variant,string message)
            {
                int hints = History().Count, attempts = service.SkinAttempts, changes = service.SkinChanges;
                Submit(index);
                require(service.SkinAttempts == attempts+1 && service.SkinChanges == changes+1 && service.Variant == variant &&
                    service.Uploaded.SequenceEqual(service.Skin) && !service.Uploaded.SequenceEqual(localSkin),
                    "model-only upload sends the active PNG byte for byte and the requested " + variant + " variant");
                Wait(() => host.Children.OfType<Border>().Any(b => b.Child is TextBlock t && t.Text == message &&
                    b.Opacity == 1 && b.RenderTransform is TranslateTransform { X: 0 }),"success hint slides into view");
                require(History().Count == hints+1 && History()[^1].EndsWith(message,StringComparison.Ordinal) &&
                    host.Children.OfType<Border>().Count(b => b.Child is TextBlock t && t.Text == message) == 1 &&
                    !wardrobe.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == message),
                    "each change produces a single bottom-right success hint");
            }
            Change(2,"slim","已切换为细手臂（Alex）");
            window.MouseMove(new Point(180,30));
            Pump(240);
            Capture("model");
            string Backup() => Directory.GetFiles(store.Folder,"previous.png",SearchOption.AllDirectories).Single();
            var backup = Backup();
            var metadata = File.ReadAllText(Path.Combine(Path.GetDirectoryName(backup)!,"restore.json"));
            require(File.ReadAllBytes(backup).SequenceEqual(service.Skin) &&
                System.Text.Json.Nodes.JsonNode.Parse(metadata)?["previousSkin"]?["variant"]?.ToString() == "CLASSIC",
                "backup preserves the original skin and model");
            Submit(2);
            require(service.SkinAttempts == 1 && backup == Backup() && History()[^1].Contains("当前已是细手臂"),
                "already active model skips backup and upload");
            service.Fail = true;
            Submit(1);
            require(service.SkinAttempts == 2 && service.SkinChanges == 1 && service.Variant == "slim",
                "failed model upload preserves the current variant and permits retry");
            service.Fail = false;
            Change(1,"classic","已切换为粗手臂（Steve）");
            service.NoActiveSkin = true;
            Submit(2);
            require(service.SkinAttempts == 3 && service.SkinChanges == 2,"inactive skin cannot be uploaded as the current skin");
            service.NoActiveSkin = false;
            model.SelectedIndex = 0;
            require(!apply.IsEffectivelyEnabled,"returning to automatic model disables apply");
        }
        int CheckGrid()
        {
            var grid = Named<UniformGrid>("WardrobeCapeList");
            var first = grid.Children[0].Bounds;
            double xGap = grid.Children[1].Bounds.Left-first.Right;
            double yGap = grid.Children[grid.Columns].Bounds.Top-first.Bottom;
            require(xGap >= 12 && Math.Abs(xGap-yGap) <= 1, $"even cape card gaps at {scale}x: {xGap}, {yGap}");
            return grid.Columns;
        }
        void CheckIndicator()
        {
            var frame = Named<Border>("FloatingSidebarFrame");
            var marker = Named<Border>("WardrobeSelection");
            var tab = Named<Button>("WardrobeCapes");
            double left = settings.RoundedLayout ? frame.TranslatePoint(default,window)!.Value.X : wardrobe.TranslatePoint(default,window)!.Value.X;
            require(frame.IsVisible == settings.RoundedLayout && Math.Abs(marker.TranslatePoint(default,window)!.Value.X - left) < 1,
                "selected wardrobe marker remains inside the sidebar clip");
            var icon = tab.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
            require(icon.TranslatePoint(default,window)!.Value.X > left + marker.Bounds.Width,"wardrobe icon clears the marker");
        }
        void Toggle()
        {
            var button = Named<Button>("BtnToggleSidebar");
            var point = button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;
            window.MouseMove(point); window.MouseDown(point,MouseButton.Left); window.MouseUp(point,MouseButton.Left);
            Pump(animate ? 420 : 40);
        }
        try
        {
            window.Show(); Pump(animate ? 800 : 160);
            window.ShowDetail("皮肤衣柜",wardrobe);
            Wait(() => window.IsCurrentDetail(wardrobe,out bool moving) && !moving,"wardrobe attached");
            Pump(animate ? 500 : 80);
            CheckArmModel();
            if (animate)
            {
                service.HoldUpload = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Named<ComboBox>("WardrobeArmModel").SelectedIndex = 2;
                Click(Named<Button>("WardrobeApplyArmModel"));
                Wait(() => service.SkinAttempts == 4,"delayed model request started");
                require(!Named<Button>("WardrobeApplyArmModel").IsEffectivelyEnabled,
                    "a pending model change cannot be submitted twice");
            }
            int profilesBeforeCapes = service.Profiles;
            Switch(true);
            service.HoldUpload?.TrySetResult();
            Wait(() => wardrobe.GetVisualDescendants().OfType<Image>().Count(i => i.Name == "WardrobeCapePreview" &&
                i.Source is Bitmap { PixelSize.Width: 336, PixelSize.Height: 196 }) == Names.Length,"all cape thumbnails rendered");
            Pump(90);
            require(!wardrobe.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible &&
                (t.Text?.Contains("当前皮肤") == true || t.Text?.Contains("登录 Microsoft") == true)),
                "loaded capes have no skin model or sign-in prompt");
            require(Named<Control>("WardrobeCapeHeader").Bounds.Height <= 64,"compact cape header");
            CheckIndicator();
            Capture("capes");
            int columns = CheckGrid();
            Toggle();
            CheckIndicator();
            Capture("compact");
            Toggle();
            window.Width = 1050; Pump(110);
            require(CheckGrid() > columns,"cape cards reflow on resize");
            Capture("wide");
            Switch(false); Switch(true);
            require(service.Profiles == profilesBeforeCapes+1,"returning to capes reuses the same account's loaded grid");
            // Use real pointer input, a populated scrollable page, and HTTP fixtures.
            window.Width = 831; Pump(80);
            var scroll = wardrobe.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var grid = Named<UniformGrid>("WardrobeCapeList");
            var tile = grid.Children[^1];
            var equip = tile.GetVisualDescendants().OfType<Button>().Single();
            Click(equip); var offset = scroll.Offset; Confirm(false);
            require(service.CapeChanges == 0 && ReferenceEquals(grid.Children[^1],tile),"cancel keeps cape and tile unchanged");
            Click(equip); offset = scroll.Offset; Confirm(true);
            Wait(() => service.CapeChanges == 1 && !equip.IsEnabled,"cape equipped in place");
            Pump(80);
            require(window.IsCurrentDetail(wardrobe,out _) && Named<Button>("WardrobeCapes").Classes.Contains("current") &&
                scroll.Offset == offset && ReferenceEquals(grid.Children[^1],tile),"equip retains original cape page, tiles and scroll");
            require(History().Count(h => h.EndsWith("披风已更换")) == 1,"equip emits exactly one success hint");
            Pump(240);
            Capture("equipped");
            var remove = wardrobe.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "取下披风");
            Click(remove); offset = scroll.Offset; Confirm(true);
            Wait(() => service.CapeChanges == 2 && !remove.IsEnabled,"cape removed in place");
            require(window.IsCurrentDetail(wardrobe,out _) && scroll.Offset == offset,"remove keeps cape page and scroll");
            require(History().Count(h => h.EndsWith("披风已取下")) == 1,"remove emits exactly one success hint");
            service.Fail = true;
            Click(equip); Confirm(true);
            Wait(() => wardrobe.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible &&
                t.Text?.Contains("无法更换披风") == true),"cape error remains visible");
            require(service.CapeChanges == 2 && window.IsCurrentDetail(wardrobe,out _),"failed equip preserves page and account state");
            service.Fail = false;
            require(WardrobeView.TrySelectTab(wardrobe,false),"protocol reuses the current wardrobe");
            Pump(animate ? 480 : 40);
            require(Named<Button>("WardrobeSkins").Classes.Contains("current"),"programmatic page switch returns to skins");
            Click(wardrobe.GetVisualDescendants().OfType<Button>().Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Alex")));
            var apply = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "更换皮肤");
            var detail = apply.GetVisualAncestors().OfType<ScrollViewer>().First();
            int avatarUpdates = 0;
            ctx.SkinChanged += () => avatarUpdates++;
            int hints = History().Count, uploads = service.SkinChanges;
            Click(apply); var detailOffset = detail.Offset; Confirm(true);
            Wait(() => service.SkinChanges == uploads+1 && apply.IsEnabled && avatarUpdates == 1,"skin upload updates account avatar in place");
            require(service.Uploaded.SequenceEqual(localSkin),"confirmed full skin change still replaces the texture");
            require(window.IsCurrentDetail(detail,out _) && detail.Offset == detailOffset && ctx.CurrentAppliedSkin != null,
                "skin application keeps its original detail page and scroll");
            require(History().Count == hints+1 && History()[^1].Contains("皮肤已应用"),"skin application emits only one success hint");
            Pump(240);
            Capture("applied");

        }
        finally { settings.Animations = false; window.Close(); Pump(); directory.Delete(true); }
    }
}
