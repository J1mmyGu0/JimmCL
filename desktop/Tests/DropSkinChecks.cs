using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;
using JimmCL.Desktop.Skins;
using JimmCL.Desktop.Social;
using SkiaSharp;

internal static class DropSkinChecks
{
    const string Uuid = "fedcba9876543210fedcba9876543210";
    const string OldUrl = "https://textures.minecraft.net/texture/11111111111111111111111111111111";
    const string NewUrl = "https://textures.minecraft.net/texture/22222222222222222222222222222222";

    static byte[] Png(SKColor color, int width = 64)
    {
        using var image = new SKBitmap(width, width);
        image.Erase(color);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
    static string Jar(string root, string name, string manifest, string data)
    {
        string path = Path.Combine(root, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var text = new StreamWriter(zip.CreateEntry(manifest).Open());
        text.Write(data);
        return path;
    }
    static void Pump(MainWindow w, int milliseconds = 25)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(3);
        } while (timer.ElapsedMilliseconds < milliseconds);
    }
    static void Wait(MainWindow w, Func<bool> done, string message)
    {
        var timer = Stopwatch.StartNew();
        while (!done() && timer.ElapsedMilliseconds < 6000) Pump(w);
        if (!done()) throw new InvalidOperationException(message);
    }
    static T Complete<T>(MainWindow w, Task<T> task)
    { Wait(w, () => task.IsCompleted, "drop/skin task timed out"); return task.GetAwaiter().GetResult(); }
    static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static IEnumerable<T> Visible<T>(MainWindow w) where T : Control =>
        w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
    static DesktopSettings Settings(string root) => new()
    {
        Root = Path.Combine(root, "game"), Language = "en-US", ShowStartupLogo = false, Animations = false,
        UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false, HomeCards = []
    };
    static DesktopContext Context(MainWindow w) => (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    public static void Run(Action<bool, string> require)
    {
        var directory = Directory.CreateTempSubdirectory("jimmcl-drop-skins-");
        string root = directory.FullName;
        var red = Png(SKColors.Red); var blue = Png(SKColors.Blue);
        string fabric = Jar(root, "fabric.jar", "fabric.mod.json", """{"schemaVersion":1,"id":"test","version":"1.0","depends":{"minecraft":"1.20.1"}}""");
        string invalid = Jar(root, "ordinary.jar", "META-INF/MANIFEST.MF", "Main-Class: example.Program");
        string pack = Jar(root, "pack.mrpack", "modrinth.index.json", """{"game":"minecraft","formatVersion":1,"name":"Fixture","dependencies":{"minecraft":"1.20.1"},"files":[]}""");
        string ordinaryZip = Jar(root, "ordinary.zip", "notes.txt", "not a pack");
        string fakePack = Jar(root, "fake.zip", "manifest.json", "{}");
        string wrappedPack = Path.Combine(root, "launcher-pack.zip");
        using (var wrapper = ZipFile.Open(wrappedPack, ZipArchiveMode.Create))
        using (var entry = wrapper.CreateEntry("modpack.mrpack").Open()) entry.Write(File.ReadAllBytes(pack));
        string skin = Path.Combine(root, "skin.png"); File.WriteAllBytes(skin, blue);
        string notSkin = Path.Combine(root, "image.png"); File.WriteAllBytes(notSkin, Png(SKColors.Red, 32));
        void Reject(string file, string message)
        {
            try { DroppedFiles.Inspect(file); require(false, message); }
            catch (InvalidDataException) { require(true, message); }
        }
        try
        {
            var mod = DroppedFiles.Inspect(fabric);
            require(mod.Kind == DroppedFileKind.Mod && mod.Loaders.SequenceEqual(["fabric"]), "identify Fabric metadata");
            require(DroppedFiles.Compatible(mod, "Fabric", "1.20.1"), "accept the matching mod target");
            require(!DroppedFiles.Compatible(mod, "Forge", "1.20.1") && !DroppedFiles.Compatible(mod, "Fabric", "1.21"), "reject definite loader/version mismatches");
            require(DroppedFiles.Inspect(pack).Kind == DroppedFileKind.Pack, "identify modpack manifest");
            require(DroppedFiles.Inspect(wrappedPack).Kind == DroppedFileKind.Pack, "recognize the installer's one-level exported pack wrapper");
            string largeIndex = Jar(root, "large.mrpack", "modrinth.index.json",
                """{"game":"minecraft","formatVersion":1,"dependencies":{"minecraft":"1.20.1"},"files":[]}""" + new string(' ', 1 << 20));
            require(DroppedFiles.Inspect(largeIndex).Kind == DroppedFileKind.Pack,
                "dragging a large manifest uses the normal pack importer's limit");
            require(DroppedFiles.Inspect(skin).Kind == DroppedFileKind.Skin, "identify Java skin layout");
            Reject(invalid, "plain executable JAR is not a mod"); Reject(ordinaryZip, "ordinary ZIP is not a modpack");
            Reject(fakePack, "a manifest filename alone is insufficient"); Reject(notSkin, "ordinary PNG is not a Java skin");
            string copies = Path.Combine(root, "copies"); Directory.CreateDirectory(copies);
            // These file-only cases run before a window exists. Do not block
            // the UI dispatcher on an asynchronous FileStream disposal.
            bool Copy(Func<string,Task<bool>> overwrite) =>
                Task.Run(() => DroppedFiles.CopyModAsync(fabric,copies,overwrite,default))
                    .WaitAsync(TimeSpan.FromSeconds(12)).GetAwaiter().GetResult();
            bool copied = Copy(_ => Task.FromResult(false));
            require(copied && File.ReadAllBytes(fabric).SequenceEqual(File.ReadAllBytes(Path.Combine(copies, "fabric.jar"))), "copy mod without altering source");
            require(!Copy(_ => Task.FromResult(false)), "declined duplicate preserves old file");
            require(Copy(_ => Task.FromResult(true)) &&
                Directory.GetFiles(Path.Combine(copies, ".jimmcl-backups")).Length == 1, "confirmed duplicate preserves backup");
            try
            {
                Copy(path => { File.WriteAllText(path, "changed concurrently"); return Task.FromResult(true); });
                require(false, "concurrent target modification rejected");
            }
            catch (IOException) { require(File.ReadAllText(Path.Combine(copies, "fabric.jar")) == "changed concurrently", "never overwrite a target changed during confirmation"); }

            CheckDropUi(root, fabric, invalid, pack, skin, require);
            CheckAvatar(root, red, blue, require);
        }
        finally { directory.Delete(true); }
    }

    static void CheckDropUi(string root, string fabric, string invalid, string pack, string skin, Action<bool, string> require)
    {
        string data = Path.Combine(root, "drop-ui"); Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, MainWindow.LauncherConsentFileName), "ok");
        File.WriteAllText(Path.Combine(data, "resources-consent.v1"), "ok");
        var settings = Settings(data);
        string version = Path.Combine(settings.Root, "versions", "Fabric"); Directory.CreateDirectory(version);
        File.WriteAllText(Path.Combine(version, "Fabric.json"), """{"id":"Fabric","clientVersion":"1.20.1","mainClass":"net.fabricmc.loader.impl.launch.knot.KnotClient","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"}]}""");
        settings.Instances[version] = new() { Isolate = true };
        var w = new MainWindow(data, settings, new SkinHandler([], []));
        try
        {
            w.Show(); Pump(w, 200);
            using var dragged = new DataTransfer();
            // Avalonia marks storage interfaces as non-implementable; use its
            // real local-file adapter without opening a native file picker.
            var storageType = typeof(IStorageFile).Assembly.GetType("Avalonia.Platform.Storage.FileIO.BclStorageFile")!;
            var storage = (IStorageFile)Activator.CreateInstance(storageType, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, [new FileInfo(fabric)], null)!;
            dragged.Add(DataTransferItem.CreateFile(storage));
            var enter = new DragEventArgs(DragDrop.DragEnterEvent, dragged, w, new Point(100, 100), KeyModifiers.None);
            w.RaiseEvent(enter);
            require(enter.DragEffects == DragDropEffects.Copy && Visible<Border>(w).Any(c => c.Name == "FileDropOverlay"),
                $"file drag enters with a copy cursor and visible overlay (effect {enter.DragEffects}; accepted {typeof(MainWindow).GetField("accepted", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)}; overlays {((Grid)typeof(MainWindow).GetField("OverlayHost", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!).Children.Count}; files {dragged.TryGetFiles()?.Length})");
            w.RaiseEvent(new DragEventArgs(DragDrop.DragLeaveEvent, dragged, w, default, KeyModifiers.None));
            require(!Visible<Border>(w).Any(c => c.Name == "FileDropOverlay"), "leaving the window cancels the overlay");
            dragged.Add(DataTransferItem.CreateText("https://littleskin.cn/api/yggdrasil/"));
            var mixed = new DragEventArgs(DragDrop.DragEnterEvent,dragged,w,new Point(100,100),KeyModifiers.None);
            w.RaiseEvent(mixed);
            require(Visible<Border>(w).Single(c => c.Name == "FileDropOverlay").Child is TextBlock prompt &&
                prompt.Text!.Contains("Drop modpacks"), "a real local file keeps the installer even alongside a web link");
            w.RaiseEvent(new DragEventArgs(DragDrop.DragLeaveEvent,dragged,w,default,KeyModifiers.None));
            settings.Version = ""; // home can automatically select the first installed version
            var work = w.ImportDroppedPathsAsync([fabric, invalid, pack, skin]);
            Wait(w, () => Visible<ComboBox>(w).Any(c => c.Name == "DroppedModTarget"), "missing mod target dialog");
            Press(Visible<Button>(w).Single(b => b.Content as string == "Install"));
            Wait(w, () => Visible<TextBlock>(w).Any(c => c.Text?.Contains("Create isolated instance") == true), "missing modpack installation confirmation");
            Press(Visible<Button>(w).Single(b => b.Content as string == "Cancel"));
            Wait(w, () => Visible<ComboBox>(w).Any(c => c.Name == "DroppedSkinModel"), "missing skin preview dialog");
            var model = Visible<ComboBox>(w).Single(c => c.Name == "DroppedSkinModel");
            var preview = Visible<Image>(w).Single(c => c.Name == "DroppedSkinPreview");
            var classic = preview.Source; model.SelectedIndex = 1;
            require(!ReferenceEquals(classic, preview.Source), "skin model selection updates the real preview");
            Press(Visible<Button>(w).Single(b => b.Content as string == "Apply skin"));
            Wait(w, () => Visible<TextBlock>(w).Any(c => c.Name == "FileDropResults"), "missing per-file batch results");
            string summary = Visible<TextBlock>(w).Single(c => c.Name == "FileDropResults").Text!;
            require(summary.Contains("ordinary.jar") && summary.Contains("pack.mrpack") && summary.Contains("Canceled or skipped"), "batch summary preserves rejected files and canceled pack");
            Press(Visible<Button>(w).Single(b => b.Content as string == "Done"));
            var results = Complete(w, work);
            require(results.Count == 4 && results.Count(r => r.Installed) == 2, "mixed batch installs valid files and continues past errors/cancellation");
            require(File.Exists(Path.Combine(version, "mods", "fabric.jar")), "mod uses chosen isolated instance");
            require(File.ReadAllBytes(settings.OfflineSkinPath).SequenceEqual(File.ReadAllBytes(skin)), "confirmed skin is copied to wardrobe and applied offline");
            require(!Directory.Exists(Path.Combine(settings.Root, "versions", "Fixture")), "canceling pack creates no instance");
            require(!Visible<Border>(w).Any(c => c.Name == "FileDropOverlay"), "drop overlay hidden after completion");
            CheckSinglePack(w, settings, pack, root, require);
            var hold = new TaskCompletionSource();
            var busy = w.Run(_ => hold.Task);
            var rejected = Complete(w, w.ImportDroppedPathsAsync([fabric]));
            Pump(w, 80);
            var feedback = (TextBlock)typeof(MainWindow).GetField("status", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
            require(rejected.Count == 0 && feedback.Text?.Contains("Finish the current task") == true, "busy drop has explicit feedback");
            hold.SetResult(); Wait(w, () => busy.IsCompleted, "busy fixture did not finish");
        }
        finally { w.Close(); Pump(w); }
    }

    static void CheckSinglePack(MainWindow w, DesktopSettings settings, string pack, string root, Action<bool, string> require)
    {
        string previous = settings.Version;
        string versions = Path.Combine(settings.Root, "versions");
        Directory.CreateDirectory(Path.Combine(versions, "Fixture"));
        var marker = new TextBlock { Text = "Pack import origin" };
        w.ShowDetail("Import", marker);
        Pump(w, 100);
        string Confirmation()
        {
            TextBlock? Caption() => Visible<TextBlock>(w).FirstOrDefault(t => t.Text?.Contains("Create isolated instance") == true);
            Wait(w, () => Caption() != null, "missing normal pack confirmation");
            return Caption()!.Text!;
        }
        var ctx = Context(w);
        var regular = w.Run(ct => new Packs(ctx,new Catalog(ctx)).Install(pack, ct));
        var expected = Confirmation();
        Press(Visible<Button>(w).Single(b => b.Content as string == "Cancel"));
        Wait(w, () => regular.IsCompleted, "ordinary pack cancellation");

        var dropped = w.ImportDroppedPathsAsync([pack]);
        require(Confirmation() == expected && expected.Contains("Fixture (2) · Minecraft 1.20.1"),
            "single drop follows the ordinary pack confirmation, naming and version selection");
        Press(Visible<Button>(w).Single(b => b.Content as string == "Cancel"));
        require(Complete(w, dropped) is [{ Installed:false }] && !w.IsGameOrDownloadBusy &&
            Visible<TextBlock>(w).Contains(marker) && !Visible<TextBlock>(w).Any(c => c.Name == "FileDropResults") &&
            settings.Version == previous && !Directory.Exists(Path.Combine(versions,"Fixture (2)")),
            "canceling a single pack stays on the current page with no batch modal or task");

        // Fail in local extraction before any game or network access.
        var invalid = Path.Combine(root, "invalid-override.mrpack");
        File.Copy(pack, invalid);
        using (var zip = ZipFile.Open(invalid, ZipArchiveMode.Update)) zip.CreateEntry("overrides/unsupported.txt");
        var failed = w.ImportDroppedPathsAsync([invalid]);
        Confirmation();
        Press(Visible<Button>(w).Single(b => b.Content as string == "OK"));
        require(Complete(w, failed) is [{ Installed:false }] && !w.IsGameOrDownloadBusy &&
            Visible<TextBlock>(w).Any(t => t.Text?.Contains("unsupported.txt") == true) &&
            !Visible<TextBlock>(w).Any(c => c.Name == "FileDropResults") && settings.Version == previous &&
            !Directory.EnumerateDirectories(versions, ".jimmcl-*").Any(),
            "single pack errors use the native task hint and clean staging");
        w.Back();
        Pump(w, 100);
    }

    static void CheckAvatar(string root, byte[] oldPng, byte[] newPng, Action<bool, string> require)
    {
        string data = Path.Combine(root, "avatar-ui"); Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, MainWindow.LauncherConsentFileName), "ok");
        var settings = Settings(data);
        settings.Microsoft = true; settings.PreferMicrosoft = true; settings.ProfileIssuer = Accounts.Client;
        settings.ProfileUuid = Uuid; settings.ProfileName = "SkinFixture"; settings.ProfileSkin = OldUrl;
        var handler = new SkinHandler(oldPng, newPng);
        var w = new MainWindow(data, settings, handler);
        var ctx = Context(w);
        typeof(Accounts).GetField("session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ctx.Accounts,
            new GameAccount("SkinFixture", Uuid, "fixture-token"));
        Directory.CreateDirectory(Path.Combine(data, "avatars"));
        File.WriteAllBytes(Path.Combine(data, "avatars", "11111111111111111111111111111111.png"), oldPng);
        try
        {
            w.Show(); Pump(w, 220);
            var avatar = (Button)typeof(MainWindow).GetMethod("Avatar", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w, [true])!;
            w.ShowDetail("Avatar fixture", avatar); Pump(w, 180);
            var images = avatar.GetVisualDescendants().OfType<Image>().ToArray();
            require(images.Length == 2 && images[0].Source is Bitmap, "real avatar loaded before upload");
            var previous = images[0].Source;
            var client = new MinecraftSkinClient(ctx);
            string backup = Complete(w, client.ApplySkinAsync(newPng, true, "fixture-token", Uuid, "fixture", default, () => true));
            require(File.ReadAllBytes(Path.Combine(backup, "previous.png")).SequenceEqual(oldPng), "skin change retains the previous skin backup");
            require(handler.Uploads == 1 && handler.Slim, "upload uses the selected slim model");
            require(settings.ProfileSkin == NewUrl && ctx.CurrentAppliedSkin!.SequenceEqual(newPng), "successful response replaces stale profile URL and local pixels");
            require(!ReferenceEquals(previous, images[0].Source), "visible avatar refreshes immediately without navigating or restarting");
            require(ProfileFace.Read(ctx) == ProfileFace.FromPng(newPng), "local social avatar follows the uploaded skin");
            try
            {
                Complete(w, client.ApplyCurrentModelAsync(true, "fixture-token", Uuid, default, () => true));
                require(false, "a stale profile must not restore the pre-upload skin");
            }
            catch (SkinSyncException)
            {
                require(handler.Uploads == 1 && ctx.CurrentAppliedSkin!.SequenceEqual(newPng),
                    "model action waits for profile sync without uploading the stale PNG");
            }
            handler.RejectUpload = true;
            var goodPortrait = images[0].Source;
            try
            {
                Complete(w, client.ApplySkinAsync(oldPng, false, "fixture-token", Uuid, "fixture", default, () => true));
                require(false, "rejected skin upload must fail");
            }
            catch (HttpRequestException)
            {
                require(ctx.CurrentAppliedSkin!.SequenceEqual(newPng) && ReferenceEquals(images[0].Source, goodPortrait),
                    "failed upload leaves the existing portrait and local pixels intact");
            }
            handler.RejectUpload = false; handler.EmptyUpload = true;
            Complete(w, client.ApplySkinAsync(oldPng, false, "fixture-token", Uuid, "fixture", default, () => true));
            require(settings.ProfileSkin == "" && ctx.CurrentAppliedSkin!.SequenceEqual(oldPng) && !ReferenceEquals(images[0].Source, goodPortrait),
                "successful upload without a profile body still refreshes immediately and clears the stale URL");
            handler.EmptyUpload = false;
            Complete(w, client.ApplySkinAsync(newPng, true, "fixture-token", Uuid, "fixture", default, () => true));
            ctx.Accounts.SelectMode(false);
            require(ctx.CurrentAppliedSkin is null, "switching preferences to offline never reuses the Microsoft skin override");
            ctx.Accounts.SelectMode(true);
            require(ctx.CurrentAppliedSkin!.SequenceEqual(newPng), "switching back to the same signed-in profile preserves its just-applied skin");
            typeof(Accounts).GetField("session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ctx.Accounts,
                new GameAccount("SkinFixture", Uuid, "provider-token", "mojang") { AuthServer = "https://example.test/auth/" });
            require(ctx.CurrentAppliedSkin is null, "a third-party account with the same UUID does not inherit Microsoft pixels");
            typeof(Accounts).GetField("session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ctx.Accounts,
                new GameAccount("SkinFixture", Uuid, "fixture-token"));
            settings.ProfileSkin = OldUrl;
            require(ctx.CurrentAppliedSkin is null, "a refreshed server profile invalidates a different cached texture revision");
            settings.ProfileSkin = NewUrl;
            settings.ProfileUuid = "00000000000000000000000000000000";
            typeof(Accounts).GetField("session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ctx.Accounts,
                new GameAccount("OtherFixture", settings.ProfileUuid, "other-token"));
            require(ctx.CurrentAppliedSkin is null, "another account never inherits the previous account's local skin");
            var notify = ctx.NotifySkinAppliedAsync(oldPng, Uuid, OldUrl, () => false, false);
            Wait(w, () => notify.IsCompleted, "ignored avatar notification timed out");
            require(settings.ProfileSkin == NewUrl && ctx.CurrentAppliedSkin is null, "late upload result cannot change a newly selected account");
        }
        finally { w.Close(); Pump(w); }
    }

    sealed class SkinHandler(byte[] previous, byte[] replacement) : HttpMessageHandler
    {
        internal int Uploads;
        internal bool Slim;
        internal bool RejectUpload, EmptyUpload;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri!.AbsoluteUri;
            if (url == OldUrl) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(previous) };
            if (url == NewUrl) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(replacement) };
            bool upload = request.Method == HttpMethod.Post && url.EndsWith("/profile/skins");
            if (upload)
            {
                Uploads++;
                Slim = Encoding.UTF8.GetString(await request.Content!.ReadAsByteArrayAsync(ct)).Contains("slim");
                if (RejectUpload) return new(HttpStatusCode.BadRequest) { Content = new StringContent("Fixture rejection") };
                if (EmptyUpload) return new(HttpStatusCode.NoContent);
            }
            if (upload || url == "https://api.minecraftservices.com/minecraft/profile")
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
                { id = Uuid, name = "SkinFixture", skins = new[] { new { state = "ACTIVE", url = upload ? NewUrl : OldUrl, variant = upload ? "SLIM" : "CLASSIC" } } })) };
            return new(HttpStatusCode.NotFound) { Content = new StringContent("Offline fixture") };
        }
    }

}
