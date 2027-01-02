using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;

internal static class SaveDataPackChecks
{
    private sealed class Offline(byte[] body) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (request.RequestUri?.AbsoluteUri != "https://fixture.invalid/pack.zip")
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            Calls++;
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(body) });
        }
    }

    static byte[] Zip(string caption, bool valid = true)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            using (var stream = zip.CreateEntry("pack.mcmeta").Open())
                JsonSerializer.Serialize(stream, new { pack = new { pack_format = 26,
                    description = new { text = "§b" + caption, extra = new[] { new { text = "。" } } } } });
            if (valid) using (var stream = zip.CreateEntry("data/demo/function/test.mcfunction").Open()) stream.WriteByte(35);
            using var icon = zip.CreateEntry("pack.png").Open();
            icon.Write(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "Blocks",
                caption.Contains("鱼") ? "Egg.png" : "Grass.png")));
        }
        return bytes.ToArray();
    }

    internal static void Run(Action<bool,string> require)
    {
        var data = Directory.CreateTempSubdirectory("jimmcl-save-packs-");
        MainWindow? host = null;
        try
        {
            string root = data.FullName;
            string instance = data.CreateSubdirectory("game").FullName;
            string world = Directory.CreateDirectory(Path.Combine(instance, "saves", "林间小屋")).FullName;
            string marker = Path.Combine(world, "level.dat");
            File.WriteAllText(marker, "untouched");
            var store = new SaveDataPackStore(instance, world);
            List<LocalMod> Scan() => store.Scan("Error", default);
            void Reject(Action run, string why)
            {
                bool rejected = false;
                try { run(); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException) { rejected = true; }
                require(rejected, why);
            }
            void Import(string src, LocalMod? old = null, CancellationToken token = default) =>
                Task.Run(() => store.Import(src, old, token)).GetAwaiter().GetResult();
            require(Scan().Count == 0 && !Directory.Exists(store.Folder), "Opening an empty data pack page never mutates the world");
            Reject(() => new SaveDataPackStore(instance, root).Scan("", default), "Reject worlds outside this instance");
            var first = Zip("自动种植树苗");
            var second = Zip("添加新的鱼群");
            var archive = Path.Combine(root, "自然生长.zip");
            var invalid = Path.Combine(root, "invalid.zip");
            File.WriteAllBytes(archive, first);
            File.WriteAllBytes(invalid, Zip("not a data pack", false));
            Reject(() => Import(invalid), "A resource pack without a data directory cannot be installed");
            Reject(() => Import(archive, null, new CancellationToken(true)), "Cancelled data pack copy");
            require(!Directory.Exists(store.Folder) && !Directory.GetFiles(world, ".jimmcl-*").Any(), "Bad imports leave no partial files");
            Import(archive);
            var item = Scan().Single();
            string active = item.ArchivePath!;
            require(item.Description == "自动种植树苗。" && item.Version == "26" && item.IconEntries.Single() == "pack.png" &&
                item.Enabled && !item.PackError && File.ReadAllBytes(active).SequenceEqual(first), "Read ZIP data pack metadata, description and icon");
            File.WriteAllBytes(archive, second);
            Reject(() => Import(archive), "An existing pack requires explicit replacement");
            Reject(() => Import(invalid, item), "A malformed replacement preserves the previous file");
            string session = Path.Combine(world, "session.lock");
            using (var held = File.Open(session, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                Reject(() => Import(archive, item), "Do not overwrite a running save");
                Reject(() => store.Change(item, ModAction.Remove), "Do not remove from a running save");
            }
            require(File.ReadAllBytes(active).SequenceEqual(first), "Failed operations leave existing data packs intact");
            store.Change(item, ModAction.Disable);
            var disabled = Scan().Single();
            require(!disabled.Enabled && disabled.Name.EndsWith(".zip.disabled"), "Disable by renaming only");
            File.WriteAllBytes(active, first);
            Reject(() => store.Change(disabled, ModAction.Enable), "Enabling never overwrites an existing archive");
            File.Delete(active);
            var handler = new Offline(second);
            using var client = new HttpClient(handler);
            var file = new ResourceFile("id", "2", "小溪.zip", "https://fixture.invalid/pack.zip", second.Length,
                Convert.ToHexString(SHA1.HashData(second)), ["1.20.4"], ["datapack"], "", "release", []);
            void Update(ResourceFile f) => Task.Run(() => store.Download(client, f, disabled, default)).GetAwaiter().GetResult();
            disabled.Hash = Convert.ToHexString(SHA1.HashData(first)).ToLowerInvariant();
            Reject(() => Update(file with { Url = "http://fixture.invalid/pack.zip" }), "Reject plaintext updates");
            Reject(() => Update(file with { Name = "../pack.zip" }), "Reject escaping archive names before downloading");
            require(handler.Calls == 0, "Invalid update addresses do not send requests");
            Reject(() => Update(file with { Hash = new string('0',40) }), "Reject incorrect update checksums");
            Update(file);
            var updated = Scan().Single();
            string backup = Path.Combine(store.Folder, ".jimmcl-backups");
            require(!updated.Enabled && updated.Name == "小溪.zip.disabled" && updated.Description == "添加新的鱼群。" &&
                File.ReadAllBytes(Directory.GetFiles(backup, "*", SearchOption.AllDirectories).Single()).SequenceEqual(first),
                "Updates preserve disabled state and retain the original in backup");
            store.Change(updated, ModAction.Remove);
            require(Scan().Count == 0 && Directory.GetFiles(backup, "*", SearchOption.AllDirectories).Length == 2,
                "Deleted data packs are recoverable and backups never reappear as active packs");
            File.WriteAllBytes(active, first);
            File.WriteAllBytes(Path.Combine(store.Folder, "河流生物.zip.disabled"), second);
            File.WriteAllText(Path.Combine(store.Folder, "损坏的数据包.zip"), "not a zip");
            File.WriteAllText(Path.Combine(store.Folder, "ignored.txt"), "ignored");
            var all = Scan();
            var library = new DataPackLibrary(root);
            require(DataPackLibrary.ProjectUrl("https://modrinth.com/datapack/stream") != null &&
                DataPackLibrary.ProjectUrl("https://modrinth.com.invalid/datapack/stream") == null &&
                DataPackLibrary.ProjectUrl("https://modrinth.com/datapack/stream?session=private") == null &&
                DataPackLibrary.ProjectUrl("http://modrinth.com/datapack/stream") == null &&
                DataPackLibrary.ProjectUrl("https://localhost/data-pack/world") == null,
                "Only public HTTPS project pages can be shared");
            require(all.Count == 3 && all.Count(x => x.PackError) == 1 && File.ReadAllText(marker) == "untouched",
                "Broken archives remain identifiable without rewriting level.dat");
            var csv = SaveDataPackStore.Export([new LocalMod("=test.zip", "=test.zip") { Description = "@formula" }], true);
            require(csv.Contains("\"'=test.zip\"") && csv.Contains("\"'@formula\"") &&
                SaveDataPackStore.Export(all, false).Contains("河流生物.zip.disabled"), "TXT and spreadsheet-safe CSV inventory");

            File.WriteAllText(Path.Combine(root, "desktop.json"), """{"LegacyFoldersScanned":true}""");
            File.WriteAllBytes(Path.Combine(root, MainWindow.LauncherConsentFileName), [1]);
            File.WriteAllBytes(Path.Combine(root, "resources-consent.v1"), [1]);
            string lunar = Path.Combine(root, "lunarclient.fixture");
            File.WriteAllBytes(lunar, []);
            File.WriteAllBytes(Path.Combine(root,"clients-settings.json"), JsonSerializer.SerializeToUtf8Bytes(new { lunarLauncher = lunar }));
            var settings = LocalState.Load(root);
            settings.Root = instance;
            settings.Language = "zh-CN";
            settings.UpdateMode = 2;
            settings.UpdateRelease = settings.UpdateSnapshot = false;
            settings.PreferMicrosoft = false;
            settings.OfflineName = "Fixture";
            settings.Animations = true;
            settings.HomeCards = [];
            settings.RoundedLayout = true;
            settings.CommunityTheme = MainWindow.BuiltInAppearance(true, true, 18);
            settings.WindowShape = settings.CommunityTheme.WindowShape!;
            LocalState.Save(root, settings);
            var window = host = new MainWindow(root, settings, handler) { Width = 924, Height = 578 };
            void Pump(int milliseconds)
            {
                var timer = Stopwatch.StartNew();
                do
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(3);
                } while (timer.ElapsedMilliseconds < milliseconds);
            }
            void Wait(Func<bool> ready, string label)
            {
                var timer = Stopwatch.StartNew();
                do { Pump(16); } while (!ready() && timer.ElapsedMilliseconds < 4500);
                require(ready(), "Data pack UI " + label);
            }
            IEnumerable<T> Visible<T>() where T : Control =>
                window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            Button? Button(string label) => Visible<Button>().FirstOrDefault(x => x.Content as string == label);
            void Click(Button button)
            {
                var p = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseMove(p);
                window.MouseDown(p, MouseButton.Left);
                window.MouseUp(p, MouseButton.Left);
                window.MouseMove(new Point(392, 22));
                Pump(125);
            }
            window.SetRenderScaling(1.5);
            window.Show();
            Wait(() => Button("版本选择") != null, "home");
            Pump(450);
            window.ShowDetail("林间小屋 · 数据包", window.SaveDataPacks(world));
            Wait(() => Visible<LocalModRow>().Count() == 3 && Button("错误 (1)") != null, "list");
            Pump(550);
            var search = Visible<TextBox>().Single(x => x.Name == "DataPackSearch");
            search.Text = "鱼群";
            Wait(() => Visible<LocalModRow>().Count() == 1, "filters descriptions");
            Click(Button("全选")!);
            Wait(() => Visible<LocalModRow>().Single().Selected && Button("启用") != null, "select all visible");
            Pump(350);
            Click(Button("启用")!);
            Wait(() => File.Exists(Path.Combine(store.Folder, "河流生物.zip")) && Button("启用 (1)") != null, "enable selected");
            search.Clear();
            Wait(() => Visible<LocalModRow>().Count() == 3, "clear search");
            Click(Button("错误 (1)")!);
            Wait(() => Visible<LocalModRow>().Count() == 1, "error filter");
            Click(Button("全部 (3)")!);
            Wait(() => Visible<LocalModRow>().Count() == 3, "all packs");
            Click(Button("全选")!);
            Pump(400);
            require(Visible<LocalModRow>().All(row => row.Selected), "Data pack multi-selection");
            Click(Button("收藏")!);
            Wait(() => Button("已收藏 (2)") != null && Button("取消收藏") != null, "favorites skip damaged files");
            var persisted = Scan();
            library.Attach(store.Folder, persisted);
            require(persisted.Count(item => item.PackFavorite) == 2 &&
                !File.ReadAllText(Path.Combine(root, "datapack-library.json")).Contains(root),
                "Local favorites survive refresh without storing private paths");
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is { Length: > 0 } output)
            {
                Directory.CreateDirectory(output);
                using var frame = window.CaptureRenderedFrame()!;
                using var stream = File.Create(Path.Combine(output, "save-data-packs-150.png"));
                frame.Save(stream, new PngBitmapEncoderOptions());
            }
            Click(Button("删除")!);
            Wait(() => Button("取消") != null, "asks before removing multiple packs");
            Pump(300);
            Click(Button("取消")!);
            Pump(300);
            require(Scan().Count == 3, "Cancel removal retains both valid and invalid archives");

            var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
            var project = new Project(Kind.Datapack, Source.Modrinth, "stream", "溪流生态", "Fixture", "河流中的新鱼群", 1234,
                "https://modrinth.com/datapack/stream", "");
            var dedicated = new ResourcePages(ctx, (_, _, _) => Task.FromResult(new HitPage([project], false, [])),
                (_, _) => Task.FromResult(new List<ResourceFile> { file with { Version = "2027.1", Channel = "release",
                    Published = "2026-11-10T00:00:00Z" } })) { DataPackTarget = (ctx.CaptureInstance(), store) };
            Button? Row(string text) => Visible<TextBlock>().FirstOrDefault(x => x.Text == text)?
                .GetVisualAncestors().OfType<Button>().FirstOrDefault();
            var browse = dedicated.DataPacks();
            window.ShowDetail("下载数据包 · 林间小屋", browse);
            Wait(() => Row("溪流生态") != null, "offline data pack catalogue");
            Pump(440);
            Click(Row("溪流生态")!);
            Wait(() => Row("2027.1") != null, "file detail");
            Pump(440);
            int requests = handler.Calls;
            Click(Row("2027.1")!);
            Wait(() => Button("安装") != null && Visible<TextBlock>().Any(t =>
                t.Text?.Contains(Path.Combine(world, "datapacks", "小溪.zip")) == true), "confirmation specifies the target world");
            Pump(340);
            Click(Button("取消")!);
            Pump(320);
            require(handler.Calls == requests && Scan().Count == 3, "Declining a download leaves the save untouched");
            Click(Row("2027.1")!);
            Wait(() => Button("安装") != null, "retry");
            Pump(340);
            Click(Button("安装")!);
            Wait(() => !window.IsGameOrDownloadBusy && File.Exists(Path.Combine(store.Folder, "小溪.zip")), "scoped install");
            require(handler.Calls == requests + 1 && !Directory.Exists(Path.Combine(instance, "datapacks")),
                "One offline download installs into the intended save only");
            window.Back();
            Wait(() => browse.IsAttachedToVisualTree(), "return from file details");
            Pump(450);
            window.Back();
            Wait(() => Visible<LocalModRow>().Count() == 4, "return refreshes the save list");
            Pump(450);
            Click(Button("全选")!);
            Wait(() => Button("复制链接")?.IsEnabled == true, "known project can be shared");
            Click(Button("复制链接")!);
            var copy = window.Clipboard!.TryGetTextAsync();
            Wait(() => copy.IsCompleted, "local clipboard");
            require(copy.GetAwaiter().GetResult() == project.Url && handler.Calls == requests + 1,
                "Sharing copies a local link without account access or uploads");
            var restored = Scan();
            library.Attach(store.Folder, restored);
            require(restored.Single(x => x.Name == "小溪.zip") is { PackRelease: "2027.1", PackProject: "stream", PackAuthor: "Fixture" },
                "Installed data pack details include project, version and author");
            Click(Button("已收藏 (2)")!);
            Wait(() => Visible<LocalModRow>().Count() == 2, "favorites filter");
            Click(Button("取消收藏")!);
            Wait(() => !Visible<LocalModRow>().Any(), "remove selected favorites");
            window.Back();
            Wait(() => Button("版本选择") != null, "return to home");
            var target = typeof(MainWindow).GetField("importDataPackDrop",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            require(target.GetValue(window) == null && new ResourcePages(ctx).DataPackTarget == null,
                "Leaving the page clears drag routing and normal downloads have no world target");
        }
        finally
        {
            host?.Close();
            Dispatcher.UIThread.RunJobs();
            data.Delete(true);
        }
    }
}
