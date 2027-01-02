using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.ResourcesUi;
using JimmCL.Desktop.Game;

internal static class InstallerPageChecks
{
    sealed class Mock(byte[] data) : HttpMessageHandler
    {
        internal int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (request.RequestUri?.Host != "installer.invalid" || request.RequestUri.Scheme != "https")
                throw new InvalidOperationException();
            Requests++;
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(
                request.RequestUri.AbsolutePath == "/bad" ? new byte[70000] : data) });
        }
    }
    // Explicit network check only. Save one sample per page with the real
    // catalog and transfer service. Never execute, install or retain a jar.
    internal static async Task<int> Live(string[] pages)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-live-");
        try
        {
            using var ctx = new DesktopContext(null!,root.FullName,new DesktopSettings { Root = root.FullName, UpdateMode = 2 });
            int failed = 0;
            if (pages.Length == 0) pages = InstallerCatalog.Pages;
            if (pages.Except(InstallerCatalog.Pages).Any()) return 2;
            pages = pages.Distinct().ToArray();
            await Parallel.ForEachAsync(pages,new ParallelOptions { MaxDegreeOfParallelism = 3 },async (page,_) =>
            {
                try
                {
                    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(85));
                    var catalog = new InstallerCatalog(ctx);
                    var ct = limit.Token;
                    var groups = await catalog.LoadAsync(page,ct);
                    var items = page == "forge" ? await catalog.ForgeRowsAsync(groups.Single(g => g.LazyKey == "1.20.1").LazyKey!,ct)
                        : groups.SelectMany(g => g.Items).ToArray();
                    var item = page == "optifine" ? items.First(i => i.FileName.StartsWith("OptiFine_",StringComparison.Ordinal))
                        : items.First(i => i.FileName.Length > 0);
                    Console.WriteLine($"LIST {page} {groups.Length} groups, sample {item.FileName}");
                    var path = Path.Combine(root.CreateSubdirectory(page).FullName,ResourceFiles.Leaf(item.FileName));
                    await catalog.SaveAsync(item,path,new TaskTransfer(_ => {}),ct);
                    using var zip = ZipFile.OpenRead(path);
                    if (zip.GetEntry("META-INF/MANIFEST.MF") == null) throw new InvalidDataException();
                    Console.WriteLine($"PASS {page} {new FileInfo(path).Length} bytes, hash bits {(item.Hash?.Length ?? 0)*4}");
                }
                catch (Exception e)
                {
                    Interlocked.Increment(ref failed);
                    var cause = e.GetBaseException();
                    Console.WriteLine($"FAIL {page} {cause.GetType().Name} {(cause as HttpRequestException)?.StatusCode}");
                }
            });
            return failed == 0 ? 0 : 1;
        }
        finally { root.Delete(true); }
    }

    internal static void Files(Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-installer-");
        try
        {
            string game = root.CreateSubdirectory("game").FullName;
            string world = Directory.CreateDirectory(Path.Combine(game,"saves","存档 A")).FullName;
            File.WriteAllText(Path.Combine(world,"level.dat"),"test");
            List<string> args = ["--port","--demo","--quickPlayRealms=123","--server=example.org","--quickPlayMultiplayer","localhost","--server","localhost","--port","1234","--quickPlaySingleplayer","other"];
            GameEngine.SelectLocalWorld(args,game,"存档 A");
            require(args.Count == 3 && args[0] == "--demo" && args[1] == "--quickPlaySingleplayer",
                "singleplayer quick play replaces automatic server join and duplicates");
            try { GameEngine.SelectLocalWorld(args,game,"../escape"); require(false,"reject relative worlds"); }
            catch (InvalidDataException) { }
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory,ZipArchiveMode.Create,true))
            using (var entry = zip.CreateEntry("fixture.class",CompressionLevel.NoCompression).Open()) entry.Write(new byte[70000]);
            var data = memory.ToArray();
            var handler = new Mock(data);
            using var ctx = new DesktopContext(null!,root.FullName,new DesktopSettings { Root = game, UpdateMode = 2 },handler);
            var catalog = new InstallerCatalog(ctx);
            var path = Path.Combine(root.FullName,"fixture.jar");
            var transfer = new TaskTransfer(_ => {});
            var test = new InstallerItem("Test","", "fixture.jar",["https://installer.invalid/bad","https://installer.invalid/good"],
                Hash:Convert.ToHexString(SHA256.HashData(data)),Size:data.Length);
            void Save(InstallerItem item,CancellationToken ct=default) =>
                Task.Run(() => catalog.SaveAsync(item,path,transfer,ct),ct).GetAwaiter().GetResult();
            Save(test);
            require(handler.Requests == 2 && File.ReadAllBytes(path).SequenceEqual(data) && transfer.Fraction == 1,
                "bad archive falls back to checked source, existing task completes after publish");
            File.WriteAllText(path,"old");
            foreach (var invalid in new[] { test with { Hash = new string('0',64) },test with { Urls = ["http://installer.invalid/"] },
                         test with { FileName = "../bad.jar" },test with { FileName = "bad.exe" },
                         test with { Urls = ["https://installer.invalid/bad"], Hash = null, Size = 0 } })
            {
                bool rejected = false;
                try { Save(invalid); } catch (Exception ex) when (ex is IOException or InvalidDataException) { rejected = true; }
                require(rejected && File.ReadAllText(path) == "old","invalid data never replaces an existing file");
            }
            try { Save(test,new CancellationToken(true)); require(false,"cancellation"); } catch (OperationCanceledException) { }
            require(!Directory.EnumerateFiles(root.FullName,".jimmcl-*").Any() && File.ReadAllText(path) == "old","no temporary files");
        }
        finally { root.Delete(true); }
    }

    public static void Run(MainWindow w,double scale,bool motion,Action<string> capture,Action<int> pump,
        Action<Button> click,Action<bool,string> require)
    {
        const BindingFlags flags = BindingFlags.Instance|BindingFlags.NonPublic;
        var owner = (DesktopContext)typeof(MainWindow).GetField("ctx",flags)!.GetValue(w)!;
        var reload = typeof(MainWindow).GetMethod("ReloadSetup",flags)!;
        var settings = owner.Settings;
        var theme = settings.CommunityTheme;
        var rounded = settings.RoundedLayout;
        string consent = Path.Combine(owner.Data,"resources-consent.v1");
        bool accepted = File.Exists(consent);
        if (!accepted) File.WriteAllBytes(consent,[1]);
        int lazy = 0, requests = 0;
        string? picked = null;
        CancellationToken previous = default;
        IEnumerable<T> Visible<T>() where T:Control => w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        Button? Find(string id) => Visible<Button>().FirstOrDefault(c => c.Name == id);
        void Wait(Func<bool> test,string label)
        {
            var watch = Stopwatch.StartNew();
            while (!test() && watch.ElapsedMilliseconds < 5000) pump(14);
            require(test(),label);
        }
        void Rest() => pump(motion ? 540 : 40);
        InstallerItem Item(string title,string icon,string file) => new(title,"稳定版",file,["https://installer.invalid/file"],
            "https://installer.invalid/info",Icon:"Blocks/"+icon);
        w.InstallerListFixture = (page,token) =>
        {
            requests++;
            previous = token;
            InstallerGroup group = page switch
            {
                "fabric" or "legacyfabric" => new("",[Item("1.1.0","Fabric","fabric.jar"),Item("1.0.0","Fabric","old.jar")]),
                "labymod" => new("",[Item("4.3.1 稳定版","LabyMod","labymod.jar"),Item("4.3.2 快照版","LabyMod","preview.jar")]),
                "forge" => new("1.20.1",[],"1.20.1"),
                "neoforge" => new("1.21.1",Enumerable.Range(0,320).Reverse().Select(n =>
                    Item($"21.1.{n}","NeoForge",$"neoforge-{n}.jar")).ToArray()),
                "cleanroom" => new("1.12.2",[Item("0.5.12","Cleanroom","cleanroom.jar")]),
                "liteloader" => new("1.12",[Item("1.12.2","Egg","liteloader.jar")]),
                _ => new("1.20",[Item("1.20.1 I6","GrassPath","optifine.jar")])
            };
            return Task.FromResult(new[] { group });
        };
        w.InstallerRowsFixture = (key,ct) =>
        {
            lazy++;
            return Task.FromResult(new[] { Item("47.4.9","Anvil","forge.jar") with { Info = "推荐版" },
                new InstallerItem("全部版本 (2)","","",[]),Item("47.4.10","Anvil","new.jar"),Item("47.4.9","Anvil","forge.jar") });
        };
        w.InstallerSaveFixture = name => { picked = name; return Task.FromResult<string?>(null); };
        try
        {
            if (scale > 1)
            {
                settings.RoundedLayout = true;
                settings.CommunityTheme = MainWindow.BuiltInAppearance(true,true,18);
                reload.Invoke(w,null);
                Rest();
            }
            foreach (string page in InstallerCatalog.Pages)
            {
                int count = requests;
                if (count == 0) w.OpenPage(page);
                else
                {
                    var tab = Find("NavigationItem_" + page)!;
                    tab.BringIntoView();
                    pump(100);
                    click(tab);
                }
                Wait(() => requests > count && Visible<ScrollViewer>().Any(c => c.Name == "InstallerPage_"+page),"open "+page);
                Rest();
                require(Find("InstallerWebsite") != null && Find("InstallerRefresh") != null &&
                    Find("NavigationItem_"+page)!.Classes.Contains("current"),"selected loader "+page);
                if (page == "forge") require(lazy == 0,"Forge groups load on expansion only");
                if (Visible<MyCard>().FirstOrDefault(c => c.Name == "InstallerGroup") is { } group)
                {
                    click(group.GetVisualDescendants().OfType<Button>().First());
                    Wait(() => group.IsExpanded && Find("InstallerSave") != null,"expand "+page);
                    Rest();
                }
                var row = Find("InstallerSave")!;
                require(row.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null), "row icon " + page);
                w.MouseMove(row.TranslatePoint(new Point(80,12),w)!.Value);
                pump(125);
                if (page == "forge")
                {
                    var menu = Find("NavigationItem_liteloader")!.GetVisualAncestors().OfType<ScrollViewer>().First();
                    menu.ScrollToEnd();
                    pump(80);
                }
                capture("installer-"+page);
                picked = null;
                click(row);
                Wait(() => picked?.EndsWith(".jar") == true,"save suggestion "+page);
                require(!w.IsGameOrDownloadBusy,"cancel file picker has no effect");
                if (page == "neoforge")
                {
                    var scroll = Visible<ScrollViewer>().First(c => c.Name == "InstallerPage_neoforge");
                    require(Visible<Button>().Count(c => c.Name == "InstallerSave") < 90 && scroll.Extent.Height > 10000,
                        "long loader lists only construct visible rows");
                    scroll.ScrollToEnd();
                    Rest();
                    // Recycling may attach rows in reverse order after a jump.
                    var finalRow = Visible<Button>().Single(c => c.Name == "InstallerSave" &&
                        Avalonia.Automation.AutomationProperties.GetName(c) == "21.1.0");
                    capture("installer-neoforge-end");
                    picked = null;
                    click(finalRow);
                    Wait(() => picked == "neoforge-0.jar","save final NeoForge build after scroll");
                }
                if (page == "forge")
                {
                    var old = previous;
                    click(Find("InstallerRefresh")!);
                    Wait(() => old.IsCancellationRequested && requests > count+1,"refresh cancels stale list");
                    Rest();
                    require(lazy == 1,"refresh does not automatically expand every Forge group");
                }
            }
        }
        finally
        {
            w.ShowHome(); Rest();
            w.InstallerRowsFixture = null;
            w.InstallerListFixture = null;
            w.InstallerSaveFixture = null;
            if (!accepted) File.Delete(consent);
            if (scale > 1)
            {
                settings.RoundedLayout = rounded;
                settings.CommunityTheme = theme;
                reload.Invoke(w,null);
                Rest();
            }
        }
    }
}
