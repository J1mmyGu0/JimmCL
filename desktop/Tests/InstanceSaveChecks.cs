using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class InstanceSaveChecks
{
    // Generate independent NBT samples in temporary directories. No real save
    // files, launch requests, OS clipboard or external map service are used.
    internal static byte[] WorldData(string title, bool modern = false, bool external = false, bool old = false, bool includeLock = true)
    {
        using var raw = new MemoryStream();
        void Byte(int n) => raw.WriteByte((byte)n);
        void Int(int n) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, n); raw.Write(b); }
        void Long(long n) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteInt64BigEndian(b, n); raw.Write(b); }
        void Str(string value)
        {
            byte[] text = value == "🐱" ? [0xed,0xa0,0xbd,0xed,0xb0,0xb1] : Encoding.UTF8.GetBytes(value);
            Byte(text.Length >> 8); Byte(text.Length); raw.Write(text);
        }
        void Tag(int n, string name) { Byte(n); Str(name); }
        Tag(10, ""); Tag(10, external ? "data" : "Data");
        if (external) { Tag(4, "seed"); Long(-99233445566); }
        else
        {
            if (!old)
            {
                Tag(3, "DataVersion"); Int(modern ? 4800 : 3955);
                Tag(10, "Version"); Tag(8, "Name"); Str(modern ? "26.1.2" : "1.21.1"); Byte(0);
            }
            Tag(8, "LevelName"); Str(title);
            Tag(3, "GameType"); Int(0);
            Tag(4, "Time"); Long(20 * 3661);
            Tag(4, "LastPlayed"); Long(1767139200000);
            Tag(1, "allowCommands"); Byte(0);
            if (modern)
            {
                Tag(10, "difficulty_settings"); Tag(8, "difficulty"); Str("easy");
                if (includeLock) { Tag(1, "locked"); Byte(0); }
                Tag(1, "hardcore"); Byte(0); Byte(0);
                Tag(10, "spawn"); Tag(11, "pos"); Int(3); Int(-13); Int(69); Int(220); Byte(0);
            }
            else
            {
                if (old) { Tag(4, "RandomSeed"); Long(13); }
                else { Tag(10, "WorldGenSettings"); Tag(4, "seed"); Long(-1234567890123); Byte(0); }
                Tag(1, "Difficulty"); Byte(2); Tag(1, "DifficultyLocked"); Byte(0);
                Tag(3, "SpawnX"); Int(10); Tag(3, "SpawnY"); Int(65); Tag(3, "SpawnZ"); Int(-9);
            }
            Tag(9, "mod:opaque"); Byte(10); Int(1); Tag(8, "note"); Str("retained-custom-data"); Byte(0);
        }
        Byte(0); Byte(0);
        return Zip(raw.ToArray());
    }
    static byte[] Zip(byte[] input)
    {
        using var stream = new MemoryStream();
        using (var zip = new GZipStream(stream, CompressionLevel.Fastest, true)) zip.Write(input);
        return stream.ToArray();
    }
    static string Create(string parent, string name, byte[] data)
    {
        var directory = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        File.WriteAllBytes(Path.Combine(directory, "level.dat"), data);
        return directory;
    }

    static void Storage(string root, Action<bool, string> require)
    {
        var store = new InstanceSaveStore(root);
        string saves = store.OpenRoot();
        var fixture = WorldData("远行者");
        var first = Create(saves, "first", fixture);
        var legacy = Create(saves, "legacy", WorldData("旧世界", old:true));
        var modern = Create(saves, "modern", WorldData("春日", true));
        var external = Directory.CreateDirectory(Path.Combine(modern, "data", "minecraft"));
        File.WriteAllBytes(Path.Combine(external.FullName, "world_gen_settings.dat"), WorldData("", external:true));
        var data = InstanceSaveData.Read(first, default);
        require(data.Title == "远行者" && data.Seed == -1234567890123 && data.Mode == 0 && data.Spawn == (10,65,-9) &&
            data.Ticks == 73220 && data.VersionId == 3955 && data.MapUrl() == "https://www.chunkbase.com/apps/seed-map#seed=-1234567890123&platform=java_1_21_1&dimension=overworld",
            "save legacy spawn, world-gen seed, version and seed-map link");
        var previous = InstanceSaveData.Read(legacy, default);
        require(previous.Seed == 13 && previous.MapUrl() == null && previous.VersionId == null, "pre-DataVersion save");
        var update = InstanceSaveData.Read(modern, default);
        require(update.Spawn == (-13,69,220) && update.Difficulty == 1 && update.Seed == -99233445566, "26.1 external settings");
        update.Apply(true, 0, true, default);
        var changed = InstanceSaveData.Read(modern, default);
        require(changed.Difficulty == 0 && changed.Cheats == true && changed.Locked == true && changed.Spawn == (-13,69,220),
            "26.1 variable-length string and flags edited");
        using (var stream = new GZipStream(File.OpenRead(changed.Source), CompressionMode.Decompress))
        using (var reader = new StreamReader(stream))
            require(reader.ReadToEnd().Contains("retained-custom-data"), "unrelated nested tags preserved byte for byte");
        data.Apply(true, 3, true, default);
        var copy = InstanceSaveData.Read(first, default);
        require(copy.Cheats == true && copy.Difficulty == 3 && copy.Locked == true &&
            File.ReadAllBytes(Path.Combine(first, "level.dat_old")).SequenceEqual(fixture), "edit saves a recoverable backup");
        static bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException) { return true; }
        }
        require(Rejected(() => data.Apply(true, 1, false, default)) && InstanceSaveData.Read(first, default).Difficulty == 3,
            "stale metadata cannot overwrite newer edits");
        var extra = Create(saves, "extra", WorldData("🐱", modern:true, includeLock:false));
        var custom = InstanceSaveData.Read(extra, default);
        require(custom.Locked == false && custom.Title == "🐱", "Java UTF-16 surrogate pairs and default lock");
        custom.Apply(null, 2, true, default);
        custom = InstanceSaveData.Read(extra, default);
        require(custom.Locked == true && custom.Difficulty == 2 && custom.Title == "🐱", "modern omitted lock created");
        var older = File.ReadAllBytes(Path.Combine(extra, "level.dat_old"));
        custom.Apply(null, 0, false, default);
        require(File.ReadAllBytes(Path.Combine(extra, "level.dat_old")).SequenceEqual(older) &&
            Directory.EnumerateFiles(Path.Combine(extra, ".jimmcl-backups")).Count() == 1, "second edit preserves older backup");
        File.WriteAllText(Path.Combine(extra, "icon.png"), "this is an invalid world icon, ignore it");
        var previousWorld = store.List(false, default).Single(x => x.Folder == extra);
        File.SetLastWriteTimeUtc(Path.Combine(extra, "level.dat"), previousWorld.Modified.AddMinutes(1));
        require(previousWorld.Icon == null && Rejected(() => store.Remove(extra, previousWorld)) && Directory.Exists(extra),
            "invalid icon ignored and a changed world cannot be removed from a stale row");
        using (var locked = File.Open(Path.Combine(first, "session.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            require(Rejected(() => store.Remove(first)) && Rejected(() => copy.Apply(false, null, null, default)), "reject a world in use");
        var removed = store.Remove(first);
        require(!Directory.Exists(first) && store.List(true, default).Single().Folder == removed, "reversible remove");
        Create(saves, "first", fixture);
        var restored = store.Restore(removed);
        require(restored != first && Directory.Exists(first) && InstanceSaveData.Read(restored, default).Difficulty == 3,
            "restore never overwrites an existing world");
        var clone = store.Import(first, default).GetAwaiter().GetResult();
        require(clone != first && InstanceSaveData.Read(clone, default).Title == "远行者", "duplicate paste uses a distinct folder");
        string Archive(string name, string extra)
        {
            string file = Path.Combine(root, name);
            using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
            using (var stream = archive.CreateEntry("map/level.dat").Open()) stream.Write(fixture);
            using (var stream = archive.CreateEntry(extra).Open()) stream.WriteByte(1);
            return file;
        }
        string good = Archive("map.zip", "map/foo.dat");
        string bad = Archive("bad.zip", "map/../escaped.dat");
        require(File.Exists(Path.Combine(store.Import(good, default).GetAwaiter().GetResult(), "foo.dat")) &&
            Rejected(() => store.Import(bad, default).GetAwaiter().GetResult()) &&
            Rejected(() => store.Import(first, new CancellationToken(true)).GetAwaiter().GetResult()) &&
            Rejected(() => store.Remove(modern + Path.DirectorySeparatorChar + "..")), "archive import, traversal and cancellation");
        var corrupt = Create(saves, "broken", Zip([10,0,0,10,0,4,68,97,116,97,7,0,1,65,127,255,255,255,0,0]));
        require(Rejected(() => InstanceSaveData.Read(corrupt, default)), "malformed NBT array length");
        var large = fixture.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(large.AsSpan(large.Length - 4), uint.MaxValue);
        File.WriteAllBytes(Path.Combine(corrupt, "level.dat"), large);
        require(Rejected(() => InstanceSaveData.Read(corrupt, default)), "oversized gzip envelope");
        File.WriteAllBytes(Path.Combine(corrupt, "level.dat_old"), fixture);
        var fallback = InstanceSaveData.Read(corrupt, default);
        require(fallback.Fallback && Rejected(() => fallback.Apply(true, 0, true, default)), "damaged saves only show backup data read-only");
    }

    internal static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool, string> require)
    {
        const BindingFlags binding = BindingFlags.NonPublic | BindingFlags.Instance;
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", binding)!.GetValue(w)!;
        var temp = Directory.CreateTempSubdirectory("jimmcl-save-checks-");
        string beforeRoot = ctx.Settings.Root, beforeId = ctx.Settings.Version;
        var theme = ctx.Settings.CommunityTheme;
        bool rounded = ctx.Settings.RoundedLayout;
        var reload = typeof(MainWindow).GetMethod("ReloadSetup", binding)!;
        string consent = Path.Combine(ctx.Data, "resources-consent.v1");
        bool hadConsent = File.Exists(consent);
        try
        {
            Task.Run(() => Storage(temp.CreateSubdirectory("storage").FullName, require)).GetAwaiter().GetResult();
            ctx.Settings.Root = temp.CreateSubdirectory("game").FullName;
            ctx.Settings.Version = "1.21.1";
            ctx.For(ctx.Version).Isolate = true;
            var instance = Directory.CreateDirectory(ctx.Instance).FullName;
            string json = Path.Combine(instance, "1.21.1.json");
            File.WriteAllText(json, """{"id":"1.21.1","type":"release","mainClass":"example.Main","arguments":{"game":[{"value":["--quickPlaySingleplayer","world"]}]},"libraries":[]}""");
            require(InstanceSaveStore.CanPlay(ctx.CaptureInstance()), "quick play uses instance arguments");
            string saves = Path.Combine(instance, "saves");
            var world = Create(saves, "山间小屋", WorldData("山间小屋"));
            Create(saves, "春日原野", WorldData("春日原野", true));
            Create(Path.Combine(ctx.Root, "saves"), "共享世界", WorldData("不可见"));
            if (motion)
            {
                ctx.Settings.CommunityTheme = MainWindow.BuiltInAppearance(true, true, 18);
                ctx.Settings.RoundedLayout = true;
                reload.Invoke(w, null);
                Settle();
            }
            var page = (Control)typeof(MainWindow).GetMethod("InstanceOptions", binding, [])!.Invoke(w, null)!;
            w.ShowDetail("版本设置 · 1.21.1", page);
            Wait(() => Has("游戏资源") && Has("存档"), "game resources navigation");
            Settle();
            click(Shown<TextBlock>().First(t => t.Text == "存档").GetVisualAncestors().OfType<Button>().First());
            Wait(() => Rows().Length == 2 && Has("山间小屋"), "isolated list");
            Settle();
            require(!Has("共享世界") && Shown<Button>().Count(b => b.Name == "LaunchSave") == 2, "isolated instance and quick play");
            var search = Shown<TextBox>().Single(t => t.Name == "SaveSearch");
            var sort = Shown<ComboBox>().Single(c => c.Name == "SaveSort");
            sort.SelectedIndex = 2;
            search.Text = "原野";
            Wait(() => Rows().Length == 1 && Has("春日原野"), "search and sort");
            search.Text = "山小屋";
            Wait(() => Rows().Length == 1 && Has("山间小屋"), "fuzzy search");
            search.Text = "";
            sort.SelectedIndex = 0;
            Wait(() => Rows().Length == 2, "clear search");
            Settle();
            var row = Rows().Single(r => (string?)r.Tag == world);
            w.MouseMove(row.TranslatePoint(new Point(20, 20), w)!.Value);
            Settle();
            capture("instance-saves");
            click(row.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SaveDetails"));
            Wait(() => Shown<Button>().Any(b => b.Name == "SaveApply") && Has("-1234567890123"), "NBT details");
            Settle();
            require(Shown<Button>().Any(b => b.Name == "SaveDataPacksTab") && Has("10, 65, -9"), "visible datapacks and spawn");
            capture("instance-save-info");
            var difficulty = Shown<ComboBox>().Single(c => c.Name == "SaveDifficulty");
            difficulty.SelectedIndex = 3;
            var apply = Shown<Button>().Single(b => b.Name == "SaveApply");
            var scroll = Shown<ScrollViewer>().Single(v => v.Name == "SaveInfo");
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            Settle();
            click(apply);
            Wait(() => Has("修改前会保留原始 level.dat 文件。"), "edit confirmation");
            Settle();
            click(Dialog("保存"));
            Wait(() => File.Exists(Path.Combine(world, "level.dat_old")) && !apply.IsAttachedToVisualTree(), "saved and reloaded");
            require(InstanceSaveData.Read(world, default).Difficulty == 3, "UI applies one field to the selected world");
            Wait(() => Shown<Button>().Any(b => b.Name == "SaveDataPacksTab"), "data pack entry");
            if (!hadConsent) File.WriteAllBytes(consent, [1]);
            Settle(); click(Shown<Button>().Single(b => b.Name == "SaveDataPacksTab"));
            Wait(() => Shown<TextBox>().Any(t => t.Name == "DataPackSearch"), "data packs for selected save");
            Settle();
            var refresh = Shown<Button>().Single(b => b.Name == "SaveDataPacksRefresh");
            w.MouseMove(refresh.TranslatePoint(new Point(12,12),w)!.Value);
            Settle();
            require(refresh.IsHitTestVisible && refresh.Opacity > .9, "data pack refresh appears on hover");
            click(refresh);
            Settle();
            capture("instance-data-packs");
            click(Shown<Button>().Single(b => b.Name == "SaveInfoTab"));
            Wait(() => Has("-1234567890123") && !Shown<TextBox>().Any(t => t.Name == "DataPackSearch"), "back to save details");
            Settle(); w.Back();
            Wait(() => Rows().Length == 2, "return to saves");
            Settle();
            row = Rows().Single(r => (string?)r.Tag == world);
            w.MouseMove(row.TranslatePoint(new Point(20,20), w)!.Value);
            Settle();
            click(row.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DeleteSave"));
            Wait(() => Has("删除存档"), "remove confirmation");
            Settle();
            click(Dialog("移至回收站"));
            Wait(() => !Directory.Exists(world) && Rows().Length == 1, "removed");
            click(Shown<Button>().Single(b => b.Name == "DeletedSaves"));
            Wait(() => Shown<Button>().Any(b => b.Name == "RestoreSave"), "removed saves list");
            Settle();
            capture("instance-save-trash");
            click(Shown<Button>().Single(b => b.Name == "RestoreSave"));
            Wait(() => Has("恢复存档"), "restore confirmation");
            Settle(); click(Dialog("恢复"));
            Wait(() => Directory.Exists(world) && Rows().Length == 0, "restored save");
            click(Shown<Button>().Single(b => b.Name == "DeletedSaves"));
            Wait(() => Rows().Length == 2, "restored save visible");
            Create(saves, "监视测试", WorldData("监视测试"));
            Wait(() => Rows().Length == 3, "directory watcher");
            var dropped = Create(temp.FullName, "拖入的世界", WorldData("拖入的世界"));
            var import = w.ImportDroppedPathsAsync([dropped]);
            Wait(() => import.IsCompleted, "drag and drop import");
            import.GetAwaiter().GetResult();
            Wait(() => Rows().Length == 4 && Has("拖入的世界"), "dropped save visible");
            require(Directory.Exists(dropped) && Directory.Exists(Path.Combine(saves, "拖入的世界")),
                "drop keeps the original save and places a copy in the correct instance");
            w.Back();
            Wait(() => !page.IsAttachedToVisualTree(), "return from instance saves");
            Settle();
            require(typeof(MainWindow).GetField("importSaveDrop",binding)!.GetValue(w) == null, "drop target disposed");
        }
        finally
        {
            if (!hadConsent) File.Delete(consent);
            ctx.Settings.Root = beforeRoot;
            ctx.Settings.Version = beforeId;
            if (motion)
            {
                ctx.Settings.CommunityTheme = theme;
                ctx.Settings.RoundedLayout = rounded;
                reload.Invoke(w, null);
            }
            temp.Delete(true);
        }
        IEnumerable<T> Shown<T>() where T : Control => w.GetVisualDescendants().OfType<T>().Where(t => t.IsEffectivelyVisible);
        Grid[] Rows() => Shown<Grid>().Where(g => g.Name == "SaveRow").ToArray();
        Button Dialog(string label) => Shown<Button>().Single(b => b.Classes.Contains("dialogAction") && b.Content as string == label);
        bool Has(string text) => Shown<TextBlock>().Any(t => t.Text == text);
        void Settle() => pump(motion ? 600 : 50);
        void Wait(Func<bool> condition, string step)
        {
            var timer = Stopwatch.StartNew();
            while (!condition() && timer.ElapsedMilliseconds < 5000) pump(20);
            if (!condition()) Console.WriteLine($"{step} failed: " + string.Join(" / ", Shown<TextBlock>().Select(t => t.Text).Take(25)));
            require(condition(), $"instance saves {scale}x {step}");
        }
    }
}
