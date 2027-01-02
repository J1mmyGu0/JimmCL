using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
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

internal static class DroppedArchiveUiChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> require)
    {
        var temp = Directory.CreateTempSubdirectory("jimmcl-archive-ui-");
        MainWindow? host = null;
        try
        {
            string root = temp.CreateSubdirectory("game").FullName;
            var theme = MainWindow.BuiltInAppearance(true,true,18);
            var settings = new DesktopSettings
            {
                Root = root, Version = "Fabric", Language = "zh-CN", ShowStartupLogo = false, LegacyFoldersScanned = true,
                Animations = true, Theme = 42, LayoutRadius = 18, RoundedLayout = true, CommunityTheme = theme,
                WindowShape = theme.WindowShape!, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
                HomeCards = [new("shortcuts"),new("version"),new("playtime"),new("friends")]
            };
            foreach (string id in new[] { "Fabric", "Shared" })
            {
                string folder = Directory.CreateDirectory(Path.Combine(root,"versions",id)).FullName;
                string game = id == "Fabric" ? "26.4.1" : "1.12.2";
                File.WriteAllText(Path.Combine(folder,id+".json"),$$"""{"id":"{{id}}","clientVersion":"{{game}}","libraries":[]}""");
                settings.Instances[folder] = new() { Isolate = id == "Fabric" };
            }
            File.WriteAllText(Path.Combine(temp.FullName,MainWindow.LauncherConsentFileName),"ok");
            File.WriteAllText(Path.Combine(temp.FullName,"resources-consent.v1"),"ok");
            string Zip(string name, params (string Path, byte[] Content)[] entries)
            {
                string file = Path.Combine(temp.FullName,name);
                using var zip = ZipFile.Open(file,ZipArchiveMode.Create);
                foreach (var item in entries)
                {
                    using var entry = zip.CreateEntry(item.Path).Open();
                    entry.Write(item.Content);
                }
                return file;
            }
            byte[] metadata = """{"pack":{"min_format":[65,0],"max_format":[110,0],"description":"Test"}}"""u8.ToArray();
            var fixture = Environment.GetEnvironmentVariable("JIMMCL_TEST_RESOURCE_PACK");
            string source = string.IsNullOrWhiteSpace(fixture) ? Zip("§b[26.3]§6测试包.zip",
                ("pack.mcmeta",metadata),("assets/minecraft/lang/zh_cn.json","{}"u8.ToArray())) : fixture;
            static byte[] Hash(string file) { using var stream = File.OpenRead(file); return SHA256.HashData(stream); }
            var original = Hash(source);
            var w = host = new MainWindow(temp.FullName,settings,new Offline()) { Width = 831, Height = 555 };
            void Pump(int ms = 20)
            {
                var time = Stopwatch.StartNew();
                do
                {
                    Dispatcher.UIThread.RunJobs(); w.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(3);
                } while (time.ElapsedMilliseconds < ms);
            }
            IEnumerable<T> Shown<T>() where T : Control =>
                w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            void Wait(Func<bool> condition, string step)
            {
                var timer = Stopwatch.StartNew();
                while (!condition() && timer.ElapsedMilliseconds < 12000) Pump();
                if (!condition()) throw new InvalidOperationException(step+" / "+string.Join(" · ",
                    Shown<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)).TakeLast(10)));
            }
            bool Has(string text) => Shown<TextBlock>().Any(t => t.Text?.Contains(text) == true);
            bool Prompt() => Shown<SelectableTextBlock>().Any(t => t.Name == "PackTargetPath");
            string Preview() => Shown<SelectableTextBlock>().Single(t => t.Name == "PackTargetPath").Text!;
            void Click(string title)
            {
                Wait(() => Shown<Button>().Any(b => b.Content as string == title && b.Classes.Contains("dialogAction")),"button "+title);
                var btn = Shown<Button>().Single(b => b.Content as string == title && b.Classes.Contains("dialogAction"));
                btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            void Capture(string name)
            {
                if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: >0 } shots) return;
                Directory.CreateDirectory(shots);
                using var image = w.CaptureRenderedFrame()!;
                using var file = File.Create(Path.Combine(shots,name+".png"));
                image.Save(file,new PngBitmapEncoderOptions());
            }
            w.SetRenderScaling(1.5);
            w.Show(); Pump(180);
            var entrance = w.WaitForWindowEntranceAsync(default);
            Wait(() => entrance.IsCompleted,"window entrance");
            Pump(180);
            var dashboard = Shown<ScrollViewer>().Single(c => c.Name == "HomeDashboard");
            var margin = dashboard.TranslatePoint(new Point(16,150),w)!.Value;
            w.MouseMove(margin);
            w.MouseDown(margin,MouseButton.Right);
            w.MouseUp(margin,MouseButton.Right);
            Wait(() => dashboard.ContextMenu?.IsOpen == true,"glass home background menu");
            Pump(220);
            require(w.GlassFinish && dashboard.ContextMenu!.Items.Count == 1 &&
                dashboard.ContextMenu.Items[0] is MenuItem { Header: "添加卡片" } &&
                !w.OwnedWindows.Any(x => x.Name == "HomeCardWindow"), "glass menu waits for the single Add cards command");
            Capture("home-glass-add-menu");
            w.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            Wait(() => !dashboard.ContextMenu!.IsOpen, "escape closes menu");
            string instance = Path.Combine(root,"versions","Fabric");
            string folderName = Path.Combine(instance,"resourcepacks");
            string destination = Path.Combine(folderName,Path.GetFileName(source));
            var cancel = w.ImportDroppedPathsAsync([source]);
            Wait(Prompt,"recognized a resource pack");
            Pump(400);
            require(Has("安装资源包") && Preview() == folderName &&
                !Shown<TextBlock>().Single(t => t.Name == "DroppedArchiveNames").Text!.Contains('§'),
                "texture pack chooses the current isolated target and hides format codes on screen");
            string Hint(string name) => Shown<TextBlock>().Single(t => t.Name == name).Text!;
            var range = Hint("ResourcePackVersions");
            var message = Hint("ResourcePackCompatibility");
            Console.WriteLine($"Resource pack: {range} / {message}");
            require(message.Contains("26.4.1"),"compatibility uses the underlying Minecraft version");
            bool legacy = Environment.GetEnvironmentVariable("JIMMCL_TEST_OLD_PACK") == "1";
            if (legacy) require(range.Contains("格式 1 · 对应 Minecraft 1.6.1 – 1.8.9") && message.Contains("不兼容"),
                "the actual legacy format overrides conflicting text and warns without blocking");
            if (string.IsNullOrWhiteSpace(fixture)) require(range.Contains("65.0 – 110.0") && message.Contains("匹配"),
                "modern resource pack format range");
            var packName = Shown<TextBlock>().Single(t => t.Name == "DroppedArchiveNames");
            var fitLabel = Shown<TextBlock>().Single(t => t.Name == "ResourcePackCompatibility");
            require((!packName.Text!.Contains('2') || packName.FontFamily == Avalonia.Media.FontFamily.Default) &&
                fitLabel.FontFamily == Avalonia.Media.FontFamily.Default,
                "both file name and dynamic compatibility use a real bold face for 2");
            Capture("archive-resource-target");
            Shown<ComboBox>().Single(c => c.Name == "PackTargetVersion").SelectedIndex = 1;
            Wait(() => Preview() == Path.Combine(root,"resourcepacks"),"shared folder preview");
            Pump(160);
            string switched = Hint("ResourcePackCompatibility");
            Console.WriteLine($"Changed version: {switched}");
            require(switched.Contains("1.12.2") && !switched.Contains("26.4.1") &&
                (!legacy || switched.Contains("格式 3") && switched.Contains("不兼容")), "advice follows target changes without blocking");
            Capture("archive-version-switch");
            foreach (double scale in new[] { 1.0, 1.25, 1.5 })
            {
                w.SetRenderScaling(scale);
                fitLabel.Text = "1.8.9";
                Pump(30);
                require(fitLabel.FontFamily == w.FontFamily, "reused numeric label without 2 keeps the normal family");
                fitLabel.Text = "2";
                Pump(30);
                require(fitLabel.FontFamily == Avalonia.Media.FontFamily.Default,
                    "new bold digit 2 uses the real face at " + scale);
                fitLabel.FontWeight = Avalonia.Media.FontWeight.Normal;
                require(fitLabel.FontFamily == w.FontFamily, "regular 2 keeps normal family at " + scale);
                fitLabel.FontWeight = Avalonia.Media.FontWeight.SemiBold;
                fitLabel.Text = switched;
                Pump(40);
                require(fitLabel.FontFamily == Avalonia.Media.FontFamily.Default, "restoring bold reapplies the font");
                Capture("archive-digits-" + (int)(scale * 100));
            }
            Click("取消");
            Wait(() => cancel.IsCompleted,"cancelled before installation");
            require(cancel.Result is [{ Installed:false }] && !Directory.Exists(folderName) &&
                !Directory.Exists(Path.Combine(root,"resourcepacks")),"cancel leaves all game folders untouched");

            // Use Avalonia's local file adapter and the same routed event as an Explorer drop.
            using var dragged = new DataTransfer();
            var adapter = typeof(IStorageFile).Assembly.GetType("Avalonia.Platform.Storage.FileIO.BclStorageFile")!;
            var storage = (IStorageFile)Activator.CreateInstance(adapter, BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance,null,[new FileInfo(source)],null)!;
            dragged.Add(DataTransferItem.CreateFile(storage));
            var drop = new DragEventArgs(DragDrop.DropEvent, dragged, w, new Point(600,300),KeyModifiers.None);
            w.RaiseEvent(drop);
            Wait(Prompt,"Explorer drop opens the resource installer");
            require(drop.Handled && Preview() == folderName && !Has("整合包清单"),"correct installer for a local ZIP");
            Click("安装");
            Wait(() => !w.IsGameOrDownloadBusy && File.Exists(destination),"resource committed");
            Pump(375);
            require(Has("已安装资源包") && !Has("已取消或跳过") && !Has("文件安装结果") && original.SequenceEqual(Hash(source)) &&
                original.SequenceEqual(Hash(destination)) && settings.Version == "Fabric",
                "unmodified source, identical installed bytes and bottom hint without an extra result dialog");
            Capture("archive-resource-installed");
            Console.WriteLine($"Installed and rechecked {new FileInfo(destination).Length} bytes, SHA256 {Convert.ToHexString(original)}");

            settings.Animations = false;
            var duplicate = w.ImportDroppedPathsAsync([destination]);
            Wait(Prompt,"already installed");
            Click("安装");
            Wait(() => duplicate.IsCompleted, "skip identical input");
            require(duplicate.Result is [{Installed:false, Skipped:true}] && Has("无需重复安装") &&
                !Directory.Exists(Path.Combine(folderName,".jimmcl-backups")),"duplicate input is clearly explained");
            string noHeader = Zip("[1.12-1.21] 未知格式.zip",("assets/test/textures/icon.png","asset"u8.ToArray()));
            string badHeader = Zip("other-version.zip",("pack.mcmeta","{invalid"u8.ToArray()),
                ("assets/test/textures/other.png","asset"u8.ToArray()));
            var unknownFormats = w.ImportDroppedPathsAsync([noHeader,badHeader]);
            Wait(Prompt,"two texture packs with no usable format declaration");
            require(Has("缺少 pack.mcmeta") && Has("无法确定资源包格式") &&
                !Shown<TextBlock>().Any(t => t.Name == "ResourcePackCompatibility"),
                "no guessed versions in a batch without valid format metadata");
            Click("安装");
            Click("完成");
            Wait(() => unknownFormats.IsCompleted, "install textures with broken or absent metadata");
            require(unknownFormats.Result.Count(r => r.Installed) == 2 &&
                Hash(noHeader).SequenceEqual(Hash(Path.Combine(folderName,Path.GetFileName(noHeader)))) &&
                Hash(badHeader).SequenceEqual(Hash(Path.Combine(folderName,Path.GetFileName(badHeader)))),
                "unversioned packs still install intact as resources");
            string shader = Zip("textures.zip",("release/shaders/final.fsh","void main() {}"u8.ToArray()));
            string world = Zip("shaders.zip",("Valley/level.dat",InstanceSaveChecks.WorldData("Valley")),
                ("Valley/datapacks/example/pack.mcmeta",metadata));
            string unknown = Zip("other.zip",("readme.txt","text"u8.ToArray()));
            var multiple = w.ImportDroppedPathsAsync([world,shader,unknown]);
            Wait(() => Prompt() && Has("导入世界存档"),"world target");
            Click("导入");
            Wait(() => Prompt() && Has("安装光影包"),"shader target");
            Shown<ComboBox>().Single(c => c.Name == "PackTargetVersion").SelectedIndex = 1;
            Wait(() => Preview() == Path.Combine(root,"shaderpacks"),"target shaderpacks");
            Click("安装");
            Wait(() => Has("文件安装结果"),"batch summary");
            require(Has("已导入世界存档") && Has("已安装光影包") && Has("未识别出 Minecraft 资源") && !Has("整合包清单"),
                "each batch entry reports its own outcome");
            Click("完成");
            Wait(() => multiple.IsCompleted,"batch completed");
            string valley = Path.Combine(instance,"saves","Valley");
            using (var zip = ZipFile.OpenRead(Path.Combine(root,"shaderpacks","textures.zip")))
                require(zip.GetEntry("shaders/final.fsh") != null && File.Exists(Path.Combine(valley,"level.dat")) &&
                    multiple.Result.Count(r => r.Installed) == 2 && settings.Version == "Fabric",
                    "world and unwrapped shader installed in their selected isolated and shared folders");

            string dual = Zip("both.zip",("包/pack.mcmeta",metadata),("包/assets/demo/lang/en_us.json","{}"u8.ToArray()),
                ("包/data/demo/function/main.mcfunction","say hello"u8.ToArray()));
            var data = w.ImportDroppedPathsAsync([dual]);
            Wait(() => Has("选择安装方式"),"choose purpose for dual packs");
            require(!Shown<Button>().Single(b => b.Content as string == "下一步").IsEnabled,
                "dual-purpose packs have no implicit destination");
            Shown<RadioButton>().Single(r => r.Name == "DropAsData").IsChecked = true;
            Click("下一步");
            Wait(() => Prompt() && Has("安装数据包"),"choose version for a data pack");
            Click("选择存档");
            Wait(() => Shown<ComboBox>().Any(c => c.Name == "DroppedWorldTarget"),"choose one world");
            Click("安装");
            Wait(() => data.IsCompleted,"data installed");
            using (var zip = ZipFile.OpenRead(Path.Combine(valley,"datapacks","both.zip")))
                require(data.Result is [{Installed:true}] && zip.GetEntry("data/demo/function/main.mcfunction") != null &&
                    !File.Exists(Path.Combine(folderName,"both.zip")) && !Directory.Exists(Path.Combine(instance,"datapacks")),
                    "explicit data pack choice installs into the selected world only");

            var invalid = w.ImportDroppedPathsAsync([unknown]);
            Wait(() => invalid.IsCompleted,"ordinary zip");
            require(invalid.Result is [{ Installed:false }] && Has("未识别出 Minecraft 资源") && !Has("整合包清单"),
                "ordinary ZIP has a relevant explanation without modpack error");
        }
        finally
        {
            if (host != null) { host.Hide(); host.Close(); Dispatcher.UIThread.RunJobs(); }
            temp.Delete(true);
        }
    }
}
