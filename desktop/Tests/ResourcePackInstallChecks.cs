using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;

internal static class ResourcePackInstallChecks
{
    private sealed class HalfRead(byte[] data, Task resume) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == 0) buffer = buffer[..Math.Min(buffer.Length, (int)Length / 2)];
            else if (Position < Length) await resume.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class Offline : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Data = [];
        public TaskCompletionSource? Hold;
        public bool Corrupt;
        public int Requests;

        internal ResourceFile Pack(string id, string game, int day)
        {
            using var bytes = new MemoryStream();
            using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, true))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("pack.mcmeta").Open()))
                    writer.Write($$$"""{"pack":{"pack_format":34,"description":"{{{id}}}"}}""");
                using var shader = new StreamWriter(archive.CreateEntry("shaders/fixture.fsh").Open());
                shader.Write("void main() {}");
            }
            var data = Data[id] = bytes.ToArray();
            return new(id, "v" + day, id + ".zip", "https://pack.invalid/" + id, data.Length,
                Convert.ToHexString(SHA512.HashData(data)), [game], ["iris"], $"2026-01-{day:00}", "release", []);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (request.RequestUri?.Host != "pack.invalid") throw new InvalidOperationException("Unexpected pack request");
            var bytes = Data[request.RequestUri.AbsolutePath.TrimStart('/')].ToArray();
            Interlocked.Increment(ref Requests);
            if (Corrupt) bytes[0] ^= 1;
            HttpContent content = Hold is { } gate ? new StreamContent(new HalfRead(bytes, gate.Task)) : new ByteArrayContent(bytes);
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }
    }

    internal static void Run(MainWindow w, double scale, bool motion, Action<string> capture,
        Action<int> pump, Action<Button> click, Action<bool,string> require)
    {
        var offline = new Offline();
        var file = offline.Pack("Daylight", "1.21.1", 2);
        var older = offline.Pack("Sunrise", "1.20.1", 1);
        require(ResourceQuickInstall.ValidPack(file) && !ResourceQuickInstall.ValidPack(file with { Hash = "" }) &&
            !ResourceQuickInstall.ValidPack(file with { Name = "../outside.zip" }) &&
            !ResourceQuickInstall.ValidPack(file with { Url = "http://pack.invalid/pack.zip" }), "pack metadata validation");
        var transfer = new TaskTransfer(_ => { });
        transfer.BeginBatch(1, waitForCommit: true);
        transfer.FileProgress(file.Size, file.Size);
        require(transfer.Fraction == .99 && transfer.Snapshot().Remaining == 1, "verification and commit are still pending after transfer");
        transfer.CompleteFile();
        require(transfer.Fraction == 1 && transfer.Snapshot().Remaining == 0, "commit releases final progress");
        var data = Directory.CreateTempSubdirectory("jimmcl-ui-pack-");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var owner = (DesktopContext)typeof(MainWindow).GetField("ctx", flags)!.GetValue(w)!;
        var theme = owner.Settings.CommunityTheme;
        var rounded = owner.Settings.RoundedLayout;
        var reload = typeof(MainWindow).GetMethod("ReloadSetup", flags)!;
        IEnumerable<T> Shown<T>() where T : Control => w.GetVisualDescendants().OfType<T>().Where(x => x.IsEffectivelyVisible);
        void Wait(Func<bool> condition, string step)
        {
            var timer = Stopwatch.StartNew();
            while (!condition() && timer.ElapsedMilliseconds < 5000) pump(20);
            require(condition(), $"pack {scale}x {step}");
        }
        void Settle() => pump(motion ? 530 : 40);
        void ClearHints() => typeof(MainWindow).GetMethod("ClearHints", flags)!.Invoke(w, null);
        Button Button(string name) => Shown<Button>().Single(b => b.Name == name);
        Button Action(string label) => Shown<Button>().Single(b => b.IsEffectivelyEnabled && b.Classes.Contains("dialogAction") &&
            b.Content as string == label);
        bool Prompt() => Shown<SelectableTextBlock>().Any(t => t.Name == "PackTargetPath");
        string Preview() => Shown<SelectableTextBlock>().Single(t => t.Name == "PackTargetPath").Text!;
        bool Hint(string contains) => Shown<TextBlock>().Any(t => t.Text?.Contains(contains) == true &&
            t.GetVisualAncestors().OfType<Control>().Any(c => c.Name == "PanHint"));
        try
        {
            if (motion)
            {
                owner.Settings.CommunityTheme = MainWindow.BuiltInAppearance(true, true, 18);
                owner.Settings.RoundedLayout = true;
                reload.Invoke(w, null);
                Settle();
            }
            string root = data.CreateSubdirectory("game").FullName;
            string custom = data.CreateSubdirectory("custom").FullName;
            var settings = new DesktopSettings
            {
                Root = root, Version = "Day", Language = "zh-CN", DownloadNameFormat = 4,
                LegacyFoldersScanned = true, Animations = motion, UpdateMode = 2
            };
            using var ctx = new DesktopContext(w, data.FullName, settings, offline);
            foreach (var (id, game, isolation) in new[] { ("Day", "1.21.1", true), ("Dawn", "1.20.1", false) })
            {
                ctx.For(id).Isolate = isolation;
                var dir = Directory.CreateDirectory(Path.Combine(root, "versions", id));
                File.WriteAllText(Path.Combine(dir.FullName, id + ".json"), $$"""{"id":"{{id}}","clientVersion":"{{game}}","libraries":[]}""");
            }
            string isolate = ctx.Instance;
            string? picked = null, savePath = null, suggested = null;
            bool failLookup = false;
            TaskCompletionSource<List<ResourceFile>>? delayedVersions = null;
            bool unusable = false;
            int lookups = 0;
            var pages = new ResourcePages(ctx, (q, _, _) =>
                Task.FromResult(new HitPage([new(q.Kind, Source.Modrinth, "day", q.Kind == Kind.Shader ? "晨曦光影" : "晨曦材质",
                    "Fixture", "日出时的光线与色彩", 100, "", "", 12)], false, [])),
                (_, _) =>
                {
                    lookups++;
                    if (failLookup) throw new IOException("测试版本查询失败");
                    if (unusable) return Task.FromResult(new List<ResourceFile> { file with { Hash = "" } });
                    if (delayedVersions != null) return delayedVersions.Task;
                    return Task.FromResult(new List<ResourceFile> { older, file });
                }, () => Task.FromResult(picked), (_, name) => { suggested = name; return Task.FromResult(savePath); });
            bool Ready() => Shown<Button>().Any(b => b.Name == "ResourceQuickAction" && b.IsEffectivelyEnabled);
            void Open()
            {
                Wait(Ready, "list button");
                click(Button("ResourceQuickAction"));
                Wait(Prompt, "open destination");
                Settle();
            }
            void Finish(string action = "取消")
            {
                click(Action(action));
                Wait(() => !Prompt(), "dismiss destination");
                Settle();
            }
            var view = pages.Shaders();
            w.ShowDetail("光影包下载", view);
            Wait(Ready, "shader page"); Settle();
            failLookup = true;
            click(Button("ResourceQuickAction"));
            Wait(() => Ready() && Hint("测试版本查询失败"), "lookup errors appear in hints");
            failLookup = false;
            ClearHints();
            delayedVersions = new(TaskCreationOptions.RunContinuationsAsynchronously);
            click(Button("ResourceQuickAction"));
            Wait(() => Hint("正在读取可用版本") && !Ready(), "immediate lookup feedback prevents repeated requests");
            delayedVersions.SetResult([older, file]);
            delayedVersions = null;
            Wait(Prompt, "destination after lookup");
            Settle();
            require(!Hint("正在读取可用版本"), "the destination replaces the lookup hint");
            string first = Path.Combine(isolate, "shaderpacks", file.Name);
            string shared = Path.Combine(root, "shaderpacks", older.Name);
            require(Preview() == first && lookups == 2, "retry lookup and match current isolated target");
            capture("pack-shader-target");
            var target = Shown<ComboBox>().Single(b => b.Name == "PackTargetVersion");
            target.SelectedIndex = 1;
            Wait(() => Preview() == shared, "shared target selects compatible file");
            click(Button("PackTargetBrowse"));
            require(Preview() == shared, "canceling folder picker keeps the selection");
            picked = custom;
            click(Button("PackTargetBrowse"));
            require(Preview() == Path.Combine(custom, older.Name), "choosing a folder keeps the previously selected file");
            picked = null;
            Finish();
            require(!Directory.Exists(Path.GetDirectoryName(shared)) && !Directory.Exists(Path.GetDirectoryName(first)) &&
                offline.Requests == 0 && settings.Version == "Day", "cancel has no download, directory or launcher selection side effects");
            Open();
            offline.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Finish("安装");
            Wait(() => offline.Requests == 1 && w.IsGameOrDownloadBusy, "active download before cancellation");
            ((CancellationTokenSource)typeof(MainWindow).GetField("operation", flags)!.GetValue(w)!).Cancel();
            Wait(() => !w.IsGameOrDownloadBusy && Ready() && Hint("已取消"), "cancel active download");
            require(!Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(first)!).Any(), "active cancellation cleaned all staged files");
            ClearHints();
            Open();
            Shown<ComboBox>().Single(b => b.Name == "PackTargetVersion").SelectedIndex = 1;
            offline.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Finish("安装");
            Wait(() => offline.Requests == 2 && Shown<Button>().Any(b => b.Name == "BtnExtraDownload") &&
                w.TaskProgress().Fraction is > .4 and < .6 && Hint("正在安装 " + older.Name), "floating task progress and active hint");
            pump(motion ? 1150 : 50);
            require(!view.GetVisualDescendants().OfType<ProgressBar>().Any(x => x.IsEffectivelyVisible) &&
                !view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("正在安装") == true),
                "no inline progress bar or task status");
            capture("pack-shader-task");
            offline.Hold.SetResult();
            offline.Hold = null;
            Wait(() => Ready() && Hint("已安装 " + older.Name) && File.Exists(shared), "download and hint");
            Settle();
            require(!Hint("正在安装 "), "completion replaces the active hint");
            capture("pack-shader-complete");
            require(File.ReadAllBytes(shared).SequenceEqual(offline.Data[older.Id]) && !File.Exists(first) &&
                settings.Version == "Day" && Button("ResourceQuickAction").Content as string == "已安装",
                "confirmed shared target, checksum and matching version, not a newer incompatible release");
            Open();
            require(Preview() == shared, "remember chosen destination within this session");
            Finish("安装");
            Wait(Ready, "duplicate inspection complete");
            require(offline.Requests == 2, "no repeat download of identical pack");
            Open();
            Shown<ComboBox>().Single(b => b.Name == "PackTargetFile").SelectedIndex = 0;
            require(Preview() == Path.Combine(root, "shaderpacks", file.Name) &&
                Shown<TextBlock>().Any(t => t.Text == "该文件未标明支持此 Minecraft 版本。"), "version mismatch advisory");
            Finish("安装");
            Wait(() => Shown<TextBlock>().Any(t => t.Text == "替换并备份旧版？"), "known old file needs a replacement confirmation");
            Settle();
            click(Action("取消"));
            Wait(Ready, "cancel pack replacement");
            require(offline.Requests == 2 && File.Exists(shared), "declined update preserves the installed version");
            w.Back();
            Wait(() => !view.IsAttachedToVisualTree(), "leave shader page");
            Settle();

            settings.DownloadNameFormat = 0;
            ClearHints();
            var list = pages.ResourcePacks();
            w.ShowDetail("资源包下载", list);
            Wait(Ready, "resource pack page"); Settle();
            Open();
            string translated = "【晨曦材质】" + file.Name;
            string isolated = Path.Combine(isolate, "resourcepacks", translated);
            require(Preview() == isolated, "independent target, Chinese filename and resourcepacks directory");
            picked = custom;
            click(Button("PackTargetBrowse"));
            string chosen = Path.Combine(custom, translated);
            Wait(() => Preview() == chosen, "custom path is the exact directory");
            Settle();
            capture("pack-resource-custom");
            offline.Corrupt = true;
            Finish("安装");
            Wait(() => Ready() && Hint("文件校验失败"), "failed checksum with retry");
            require(!Directory.EnumerateFileSystemEntries(custom).Any(), "failed transfer leaves no partial archive");
            offline.Corrupt = false;
            Open();
            click(Button("PackTargetBrowse"));
            Finish("安装");
            Wait(() => Ready() && File.Exists(chosen) && Button("ResourceQuickAction").Content as string == "已安装", "custom install and state");
            require(!File.Exists(isolated) && File.ReadAllBytes(chosen).SequenceEqual(offline.Data[file.Id]), "no extra resourcepacks subfolder");
            int beforeEnable = offline.Requests;
            File.Move(chosen, chosen + ".disabled");
            Open();
            Finish("安装");
            Wait(() => File.Exists(chosen) && Ready(), "enable disabled resource pack");
            require(offline.Requests == beforeEnable && !File.Exists(chosen + ".disabled"), "enable reuses an existing verified ZIP");
            ClearHints();
            var row = list.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "晨曦材质")
                .GetVisualAncestors().OfType<Button>().First();
            click(row);
            Wait(() => Shown<Button>().Any(b => b.Name == "ResourcePackInstall"), "detail actions");
            Settle();
            var detail = Button("ResourcePackInstall");
            var selected = (ResourceFile)detail.Tag!;
            click(detail);
            Wait(Prompt, "specific file install"); Settle();
            var destination = Shown<ComboBox>().Single(b => b.Name == "PackTargetVersion");
            destination.SelectedIndex = 0;
            require(Preview() == Path.Combine(isolate, "resourcepacks", "【晨曦材质】" + selected.Name) &&
                !Shown<ComboBox>().Any(b => b.Name == "PackTargetFile"), "detail installation pins the selected file");
            Settle();
            capture("pack-resource-detail");
            offline.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Finish("安装");
            Wait(() => w.IsGameOrDownloadBusy, "running detail download");
            settings.Version = "Dawn";
            offline.Hold.SetResult();
            offline.Hold = null;
            Wait(() => File.Exists(isolated) && !w.IsGameOrDownloadBusy, "isolated detail install");
            require(!File.Exists(Path.Combine(root, "resourcepacks", translated)), "switching version does not redirect the running task");
            settings.Version = "Day";
            int requests = offline.Requests;
            savePath = Path.Combine(custom, "bad.jar");
            click(Button("ResourcePackSaveAs"));
            Wait(() => Hint("请保留文件扩展名"), "save extension check");
            require(!File.Exists(savePath) && requests == offline.Requests, "invalid save filename rejected");
            savePath = Path.Combine(custom, "Custom.zip");
            click(Button("ResourcePackSaveAs"));
            Wait(() => File.Exists(savePath) && !w.IsGameOrDownloadBusy, "save as");
            require(suggested == translated && File.ReadAllBytes(savePath).SequenceEqual(offline.Data[file.Id]), "save as retains suggested filename and validates data");
            w.Back();
            Wait(() => list.IsAttachedToVisualTree() && Ready(), "restore resource list");
            Settle();
            w.Back();
            Wait(() => !list.IsAttachedToVisualTree(), "return from resources"); Settle();

            settings.Root = data.CreateSubdirectory("fallback").FullName;
            settings.Version = "";
            settings.DownloadNameFormat = 4;
            var fallback = pages.ResourcePacks();
            w.ShowDetail("资源包下载", fallback);
            Wait(Ready, "root fallback"); Settle(); Open();
            require(Preview() == Path.Combine(settings.Root, "resourcepacks", file.Name), "without instances use the current game folder");
            // The game folder can disappear while the confirmation is open.
            Directory.Delete(settings.Root);
            requests = offline.Requests;
            Finish("安装");
            Wait(() => Hint("目标目录已变更") && Ready(), "unavailable game root");
            require(!Directory.Exists(settings.Root) && requests == offline.Requests, "never recreate a vanished game root");
            w.Back();
            Wait(() => !fallback.IsAttachedToVisualTree(), "leave fallback"); Settle();
            unusable = true;
            var invalid = pages.Shaders();
            w.ShowDetail("光影包下载", invalid);
            Wait(Ready, "invalid ZIP fixture"); Settle();
            click(Button("ResourceQuickAction"));
            Wait(() => !Ready() && Button("ResourceQuickAction").Content as string == "无可用 ZIP", "invalid ZIP has a stable explanation");
            click(invalid.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "晨曦光影")
                .GetVisualAncestors().OfType<Button>().First());
            Wait(() => Shown<Button>().Any(b => b.Name == "ResourcePackInstall"), "unusable detail file");
            require(!Button("ResourcePackInstall").IsEffectivelyEnabled && Button("ResourcePackSaveAs").IsEffectivelyEnabled,
                "invalid detail file cannot be installed but retains Save As");
            Settle(); w.Back();
            Wait(() => invalid.IsAttachedToVisualTree(), "invalid detail back"); Settle(); w.Back();
            Wait(() => !invalid.IsAttachedToVisualTree(), "invalid list back"); Settle();
        }
        finally
        {
            offline.Hold?.TrySetCanceled();
            if (motion)
            {
                owner.Settings.CommunityTheme = theme;
                owner.Settings.RoundedLayout = rounded;
                reload.Invoke(w, null);
            }
            data.Delete(true);
        }
    }
}
