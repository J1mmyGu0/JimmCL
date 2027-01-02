using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal sealed class FakeVersionRepair(string key, Func<VersionRepairContext, bool> inspect) : IVersionRepair
{
    public string Key => key;
    public int InspectCalls { get; private set; }
    public int RepairCalls { get; private set; }

    public bool CanRepair(VersionRepairContext context)
    {
        InspectCalls++;
        return inspect(context);
    }

    public Task<VersionRepairResult> RepairAsync(VersionRepairContext context,
        IProgress<string>? progress, CancellationToken ct)
    {
        RepairCalls++;
        return Task.FromResult(new VersionRepairResult(VersionRepairStatus.Repaired, "fake-backup"));
    }
}

internal static class VersionRepairChecks
{
    private static readonly string H40 = new('a', 40);

    private static string Sha1Hex(byte[] bytes) => Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant();

    private static JsonObject Index(string id, string? sha = null, string? url = null,
        bool includeTopId = true, bool includeMainClass = false)
    {
        string hash = sha ?? H40;
        string entryUrl = url ?? $"https://piston-meta.mojang.com/v1/packages/{hash}/{id}.json";
        var root = new JsonObject
        {
            ["latest"] = new JsonObject { ["release"] = id, ["snapshot"] = "26.4.1" },
            ["versions"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = id, ["type"] = "release", ["url"] = entryUrl, ["sha1"] = hash
                },
                new JsonObject
                {
                    ["id"] = "1.20.1", ["type"] = "release",
                    ["url"] = $"https://piston-meta.mojang.com/v1/packages/{H40}/1.20.1.json", ["sha1"] = H40
                })
        };
        if (includeTopId) root["id"] = id;
        if (includeMainClass) root["mainClass"] = "fixture.Main";
        return root;
    }

    private static byte[] OfficialBytes(string id) => Encoding.UTF8.GetBytes(
        "{\"id\":\"" + id + "\",\"type\":\"release\",\"mainClass\":\"fixture.Main\"," +
        "\"libraries\":[{\"name\":\"fixture:library:1\"}],\"arguments\":{\"game\":[]}}");

    private static JsonObject OfficialManifest(string id, string sha) => new()
    {
        ["latest"] = new JsonObject { ["release"] = id, ["snapshot"] = id },
        ["versions"] = new JsonArray(new JsonObject
        {
            ["id"] = id, ["type"] = "release",
            ["url"] = $"https://piston-meta.mojang.com/v1/packages/{sha}/{id}.json", ["sha1"] = sha
        })
    };

    private static string Write(string root, string id, string json)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "versions", id)).FullName;
        string path = Path.Combine(folder, id + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    public static void Run(Action<bool, string> require)
    {
        Task.Run(async () =>
        {
            var temp = Directory.CreateTempSubdirectory("jimmcl-version-repair-");
            try
            {
                // Strict, local recognition: only the complete manifest-index shape.
                require(VersionManifestRepairer.IsVersionManifestIndex(Index("26.2"), "26.2"),
                    "complete manifest-shaped version JSON is recognized");
                require(VersionManifestRepairer.IsVersionManifestIndex(Index("26.2", includeTopId: false), "26.2"),
                    "manifest-shaped file without optional top-level id is recognized");
                require(!VersionManifestRepairer.IsVersionManifestIndex(Index("26.2"), "1.20.1"),
                    "manifest with a different top-level id is not recognized");
                require(!VersionManifestRepairer.IsVersionManifestIndex(Index("26.2", includeMainClass: true), "26.2"),
                    "a version config with mainClass is never treated as a repairable manifest");
                require(!VersionManifestRepairer.IsVersionManifestIndex(Index("26.2", sha: "abc"), "26.2"),
                    "manifest with an invalid sha1 is not recognized");
                require(!VersionManifestRepairer.IsVersionManifestIndex(
                        Index("26.2", url: "http://piston-meta.mojang.com/v1/packages/" + H40 + "/26.2.json"), "26.2"),
                    "manifest with a non-HTTPS package URL is not recognized");
                require(!VersionManifestRepairer.IsVersionManifestIndex(
                        Index("26.2", url: "https://example.invalid/v1/packages/" + H40 + "/26.2.json"), "26.2"),
                    "manifest with a foreign package host is not recognized");
                require(!VersionManifestRepairer.IsVersionManifestIndex(
                        new JsonObject { ["latest"] = new JsonObject { ["release"] = "26.2" }, ["versions"] = new JsonArray() }, "26.2"),
                    "manifest with an empty versions array is not recognized");

                // The registry is the extension point: every invalid row is offered to
                // each provider, and the first matching provider supplies a stable key.
                string extensionRoot = Directory.CreateDirectory(Path.Combine(temp.FullName, "extension")).FullName;
                Write(extensionRoot, "broken", """{"id":"broken"}""");
                Write(extensionRoot, "valid", """{"id":"valid","mainClass":"fixture.Main"}""");
                var throwing = new FakeVersionRepair("throws", _ => throw new IOException("inspection fixture"));
                var first = new FakeVersionRepair("first", _ => true);
                var second = new FakeVersionRepair("second", _ => true);
                var registry = new VersionRepairRegistry(throwing, first, second);
                var extensionIndex = new GameEngine.InstalledVersions(registry);
                var extensionRows = extensionIndex.Scan(extensionRoot, true, default);
                require(extensionRows.Single(row => row.Id == "broken").RepairKey == "first",
                    "an extension provider can identify an invalid row; throwing providers are skipped");
                var validRow = extensionRows.Single(row => row.Id == "valid");
                int beforeValidIdentify = first.InspectCalls;
                require(extensionIndex.Scan(extensionRoot, false, default).Single(row => row.Id == "valid").RepairKey is null &&
                        registry.Identify(extensionRoot, validRow) is null && first.InspectCalls == beforeValidIdentify,
                    "valid rows are never offered to repair providers");
                var brokenRow = extensionRows.Single(row => row.Id == "broken");
                var fakeResult = await registry.RunAsync("first", VersionRepairRegistry.Context(extensionRoot, brokenRow),
                    null, default).ConfigureAwait(false);
                require(fakeResult.Status == VersionRepairStatus.Repaired && first.RepairCalls == 1 &&
                        second.RepairCalls == 0 && (await registry.RunAsync("missing",
                            VersionRepairRegistry.Context(extensionRoot, brokenRow), null, default)
                            .ConfigureAwait(false)).Status == VersionRepairStatus.NotApplicable,
                    "registered providers run by key while unknown keys do nothing");
                require(first.InspectCalls > 0 && second.InspectCalls == 0,
                    "only the first matching provider is selected");

                // Successful repair, derived instance recovery, and non-overwriting backups.
                string root = Directory.CreateDirectory(Path.Combine(temp.FullName, "success")).FullName;
                var originalJson = Index("26.2").ToJsonString();
                string target = Write(root, "26.2", originalJson);
                string jar = Path.Combine(Path.GetDirectoryName(target)!, "26.2.jar");
                byte[] jarBytes = [1, 2, 3, 4];
                File.WriteAllBytes(jar, jarBytes);
                Write(root, "child", """{"inheritsFrom":"26.2","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"}]}""");
                Write(root, "unrelated", """{"id":"unrelated"}""");
                byte[] originalBytes = File.ReadAllBytes(target);
                byte[] official = OfficialBytes("26.2");
                string officialSha = Sha1Hex(official);
                int downloads = 0;
                var provider = new VersionManifestRepairer(
                    _ => Task.FromResult(OfficialManifest("26.2", officialSha)),
                    async (download, destination, progress, ct) =>
                    {
                        downloads++;
                        require(download.Sha1 == officialSha &&
                                download.Url.Host == "piston-meta.mojang.com", "repair uses the verified official entry");
                        await File.WriteAllBytesAsync(destination, official, ct).ConfigureAwait(false);
                    });
                var manifestRegistry = new VersionRepairRegistry(provider);
                var index = new GameEngine.InstalledVersions(manifestRegistry);
                var rows = index.Scan(root, true, default);
                var corrupt = rows.Single(row => row.Id == "26.2");
                var ordinary = rows.Single(row => row.Id == "unrelated");
                var child = rows.Single(row => row.Id == "child");
                require(corrupt.Invalid && corrupt.HasMainClass == false &&
                        corrupt.RepairKey == VersionManifestRepairer.KeyValue &&
                        ordinary.Invalid && ordinary.RepairKey is null &&
                        child.Invalid && child.RepairKey is null,
                    "only the manifest-shaped invalid base version is marked repairable");
                var repairContext = VersionRepairRegistry.Context(root, corrupt);
                var result = await manifestRegistry.RunAsync(corrupt.RepairKey, repairContext, null, default)
                    .ConfigureAwait(false);
                require(result.Status == VersionRepairStatus.Repaired && downloads == 1 &&
                        !string.IsNullOrEmpty(result.BackupPath) && File.Exists(result.BackupPath) &&
                        File.ReadAllBytes(result.BackupPath!).SequenceEqual(originalBytes) &&
                        result.BackupPath!.StartsWith(Path.Combine(root, ".jimmcl-repair-backups"), StringComparison.Ordinal) &&
                        !result.BackupPath.StartsWith(Path.Combine(root, "versions"), StringComparison.Ordinal),
                    "successful repair writes a byte-identical backup outside versions and returns its path");
                require(File.ReadAllBytes(target).SequenceEqual(official) && File.ReadAllBytes(jar).SequenceEqual(jarBytes),
                    "repair replaces only the version JSON and leaves the JAR intact");
                var after = new GameEngine.InstalledVersions(manifestRegistry).Scan(root, true, default);
                require(after.Single(row => row.Id == "26.2") is { Invalid: false, HasMainClass: true, RepairKey: null } &&
                        after.Single(row => row.Id == "child") is { Invalid: false } &&
                        after.Single(row => row.Id == "unrelated") is { Invalid: true, RepairKey: null },
                    "rescan moves the repaired base and its derived instance to valid, leaving unrelated errors untouched");
                string firstBackup = result.BackupPath!;
                Write(root, "26.2", originalJson);
                var again = await manifestRegistry.RunAsync(VersionManifestRepairer.KeyValue,
                    repairContext, null, default).ConfigureAwait(false);
                require(again.Status == VersionRepairStatus.Repaired && again.BackupPath != firstBackup &&
                        File.ReadAllBytes(firstBackup).SequenceEqual(originalBytes) &&
                        Directory.GetFiles(Path.GetDirectoryName(firstBackup)!).Length == 2,
                    "a repeated repair creates a new backup without overwriting the previous evidence");

                // Failure paths must leave the original bytes in place and create no backup.
                async Task<(VersionRepairResult Result, byte[] Target, int Downloads)> Attempt(
                    string name, Func<JsonObject> manifest, Func<VersionRepairDownload, string,
                        IProgress<string>?, CancellationToken, Task>? download = null,
                    Action<string>? afterDownload = null)
                {
                    string root = Directory.CreateDirectory(Path.Combine(temp.FullName, name)).FullName;
                    string target = Write(root, "26.2", Index("26.2").ToJsonString());
                    byte[] original = File.ReadAllBytes(target);
                    byte[] officialBytes = OfficialBytes("26.2");
                    int calls = 0;
                    var provider = new VersionManifestRepairer(_ => Task.FromResult(manifest()),
                        async (source, destination, progress, ct) =>
                        {
                            calls++;
                            if (download != null) await download(source, destination, progress, ct).ConfigureAwait(false);
                            else await File.WriteAllBytesAsync(destination, officialBytes, ct).ConfigureAwait(false);
                            afterDownload?.Invoke(target);
                        });
                    var registry = new VersionRepairRegistry(provider);
                    var scan = new GameEngine.InstalledVersions(registry).Scan(root, true, default).Single(row => row.Id == "26.2");
                    var result = await registry.RunAsync(scan.RepairKey, VersionRepairRegistry.Context(root, scan),
                        null, default).ConfigureAwait(false);
                    return (result, File.ReadAllBytes(target), calls);
                }

                var missing = await Attempt("missing", () => OfficialManifest("1.20.1", H40));
                require(missing.Result.Status == VersionRepairStatus.SourceInvalid && missing.Target.SequenceEqual(originalBytes) &&
                        missing.Downloads == 0, "official manifest without the requested id does not modify the file");
                var mismatch = await Attempt("mismatch", () => OfficialManifest("26.2", new string('f', 40)));
                require(mismatch.Result.Status == VersionRepairStatus.SourceInvalid &&
                        mismatch.Target.SequenceEqual(originalBytes) && mismatch.Downloads == 1,
                    "official SHA-1 mismatch does not modify or back up the version JSON");
                var invalidOfficial = Encoding.UTF8.GetBytes("""{"id":"26.2","type":"release","libraries":[]}""");
                var invalid = await Attempt("invalid-official", () => OfficialManifest("26.2", Sha1Hex(invalidOfficial)),
                    async (_, destination, _, ct) => await File.WriteAllBytesAsync(destination, invalidOfficial, ct).ConfigureAwait(false));
                require(invalid.Result.Status == VersionRepairStatus.SourceInvalid &&
                        invalid.Target.SequenceEqual(originalBytes) && invalid.Result.BackupPath is null,
                    "a downloaded JSON without mainClass is rejected without changing the target");
                byte[] changed = Encoding.UTF8.GetBytes("""{"id":"26.2","mainClass":"newer.Main","libraries":[{"name":"newer:lib:1"}]}""");
                var changedResult = await Attempt("changed", () => OfficialManifest("26.2", officialSha),
                    afterDownload: target => File.WriteAllBytes(target, changed));
                require(changedResult.Result.Status == VersionRepairStatus.FileChanged &&
                        changedResult.Target.SequenceEqual(changed) && changedResult.Result.BackupPath is null,
                    "a target changed while the official JSON downloads is left untouched");
                var unavailable = await Attempt("unavailable", () => throw new HttpRequestException("offline fixture"));
                require(unavailable.Result.Status == VersionRepairStatus.SourceUnavailable &&
                        unavailable.Target.SequenceEqual(originalBytes),
                    "an unavailable official manifest is reported without modifying the target");
                string cancelRoot = Directory.CreateDirectory(Path.Combine(temp.FullName, "cancel")).FullName;
                Write(cancelRoot, "26.2", Index("26.2").ToJsonString());
                var cancelScan = new GameEngine.InstalledVersions().Scan(cancelRoot, true, default).Single(row => row.Id == "26.2");
                using var canceled = new CancellationTokenSource();
                canceled.Cancel();
                bool wasCanceled = false;
                try
                {
                    await VersionRepairRegistry.Default.RunAsync(cancelScan.RepairKey,
                        VersionRepairRegistry.Context(cancelRoot, cancelScan), null, canceled.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { wasCanceled = true; }
                require(wasCanceled && !Directory.Exists(Path.Combine(cancelRoot, ".jimmcl-repair-backups")),
                    "cancellation before repair leaves no backup and no changed version");
            }
            finally
            {
                try { temp.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }).GetAwaiter().GetResult();
    }

    public static void RunWindow(Action<bool, string> require)
    {
        var temp = Directory.CreateTempSubdirectory("jimmcl-version-repair-ui-");
        MainWindow? window = null;
        try
        {
            string root = Path.Combine(temp.FullName, "game");
            Directory.CreateDirectory(root);
            string originalJson = Index("26.2").ToJsonString();
            string target = Write(root, "26.2", originalJson);
            byte[] originalBytes = File.ReadAllBytes(target);
            Write(root, "child", """{"inheritsFrom":"26.2","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"}]}""");
            Write(root, "broken", """{"id":"broken"}""");
            var settings = new DesktopSettings
            {
                Language = "zh-CN", Root = root, Folders = [root], Version = "26.2",
                Animations = false, ShowStartupLogo = false,
                UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false
            };
            File.WriteAllBytes(Path.Combine(temp.FullName, MainWindow.LauncherConsentFileName), [1]);
            window = new MainWindow(temp.FullName, settings);
            window.SetRenderScaling(1);

            void Pump(int ms)
            {
                var timer = Stopwatch.StartNew();
                do
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(3);
                } while (timer.ElapsedMilliseconds < ms);
            }
            IEnumerable<T> Visible<T>() where T : Control =>
                window.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);
            void Wait(Func<bool> ready, string message)
            {
                var watch = Stopwatch.StartNew();
                while (!ready() && watch.ElapsedMilliseconds < 5000) Pump(10);
                require(ready(), $"Version repair UI: {message}");
            }
            Grid Row(string title) => Visible<Grid>().First(row => row.Name == "VersionRow" &&
                row.GetVisualDescendants().OfType<Button>().Any(button =>
                    AutomationProperties.GetName(button) == title));
            Button[] RowButtons(string title) => Row(title).GetVisualDescendants().OfType<StackPanel>()
                .Single(stack => stack.Name == "ButtonStack").Children.OfType<Button>().ToArray();
            void ClickButton(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            window.Show();
            Pump(180);
            window.OpenPage("instances");
            Wait(() => Visible<ItemsControl>().Any(list => list.Name == "VersionRows"), "invalid version list mounts");
            Wait(() => Visible<Grid>().Count(row => row.Name == "VersionRow") >= 3, "all invalid rows are realized");

            string[] invalidActions = ["收藏", "删除版本", "打开文件夹"];
            require(RowButtons("26.2").Select(AutomationProperties.GetName).SequenceEqual(
                        invalidActions.Concat(["修复"])),
                "repairable invalid row keeps its three existing actions and appends the fourth repair action");
            require(RowButtons("broken").Select(AutomationProperties.GetName).SequenceEqual(invalidActions) &&
                    RowButtons("child").Select(AutomationProperties.GetName).SequenceEqual(invalidActions),
                "unrepairable invalid rows keep only the existing three actions");
            var repair = RowButtons("26.2").Single(button => AutomationProperties.GetName(button) == "修复");
            require(ToolTip.GetTip(repair) as string == "修复" && repair.Width == 25 && repair.Height == 25 &&
                    repair.Content is Viewbox { Child: Avalonia.Controls.Shapes.Path { Data: not null, StrokeThickness: > 0 } },
                "the fourth action uses a wrench glyph in the existing inline size and the localized repair tooltip");
            require(RowButtons("26.2").Take(3).All(button => button.Width == 25 && button.Height == 25),
                "new repair action does not resize or replace the existing row actions");

            // Hover/focus reveal still drives every button in the stack, including the fourth.
            var titleText = Row("26.2").GetVisualDescendants().OfType<TextBlock>().First(block => block.Text == "26.2");
            window.MouseMove(titleText.TranslatePoint(new Point(8, 8), window)!.Value);
            Pump(240);
            var stack = Row("26.2").GetVisualDescendants().OfType<StackPanel>().Single(x => x.Name == "ButtonStack");
            require(stack.Opacity > .99 && stack.IsHitTestVisible,
                "the fourth repair button appears in the existing row action reveal");
            window.MouseMove(new Point(2, 2));
            Pump(80);

            int fixtureCalls = 0;
            string? backupPath = null;
            window.VersionRepairFixture = async (id, ct) =>
            {
                fixtureCalls++;
                backupPath = Path.Combine(temp.FullName, "fixture-backup-" + id + ".json");
                await File.WriteAllBytesAsync(backupPath, originalBytes, ct);
                await File.WriteAllBytesAsync(Path.Combine(root, "versions", id, id + ".json"), OfficialBytes(id), ct);
                return backupPath;
            };
            const string warning = "我们将按照预设错误类型进行修复，建议修复前先备份，以防是未知的需要特殊修复步骤的版本，若要继续进行修复请点击继续按钮，若要退出修复请点击取消";

            ClickButton(repair);
            Wait(() => Visible<TextBlock>().Any(block => block.Text == warning), "the preset warning dialog is visible");
            require(Visible<Button>().Any(button => button.Content as string == "继续") &&
                    Visible<Button>().Any(button => button.Content as string == "取消") &&
                    Visible<TextBlock>().Any(block => block.Text == "修复版本"),
                "warning dialog has the exact copy, title and Continue/Cancel buttons");
            ClickButton(Visible<Button>().First(button => button.Content as string == "取消"));
            Pump(100);
            Wait(() => repair.IsEffectivelyEnabled, "cancel ends the repair operation");
            require(fixtureCalls == 0 && File.ReadAllBytes(target).SequenceEqual(originalBytes),
                "canceling the confirmation sends no repair, writes nothing and makes no backup");

            ClickButton(repair);
            Wait(() => Visible<Button>().Any(button => button.Content as string == "继续"), "second repair confirms");
            ClickButton(Visible<Button>().First(button => button.Content as string == "继续"));
            Wait(() => fixtureCalls == 1 && File.ReadAllBytes(target).SequenceEqual(OfficialBytes("26.2")),
                "Confirm invokes the repair fixture and replaces the metadata");
            string backup = backupPath!;
            Wait(() => Visible<TextBlock>().Any(block => block.Text?.Contains(backup) == true),
                "success shows the backup path");
            Wait(() => Visible<Button>().All(button => AutomationProperties.GetName(button) != "修复"),
                "the refreshed list removes the repair action from the repaired row");
            var after = new GameEngine.InstalledVersions().Scan(root, true, default);
            require(after.Single(row => row.Id == "26.2") is { Invalid: false, RepairKey: null } &&
                    after.Single(row => row.Id == "child") is { Invalid: false } &&
                    after.Single(row => row.Id == "broken") is { Invalid: true, RepairKey: null } &&
                    File.Exists(backup) && File.ReadAllBytes(backup).SequenceEqual(originalBytes),
                "after UI refresh the base and derived rows are valid, unrelated errors remain, and the backup is intact");

            // An extension provider registered in the shared registry can make another
            // invalid-row error repairable without changing the row UI flow tested above.
            var extensionRoot = Directory.CreateDirectory(Path.Combine(temp.FullName, "extension-ui")).FullName;
            Write(extensionRoot, "other-error", """{"id":"other-error"}""");
            var extensionRegistry = new VersionRepairRegistry(new FakeVersionRepair("other-error-kind", _ => true));
            var extensionRow = new GameEngine.InstalledVersions(extensionRegistry)
                .Scan(extensionRoot, true, default).Single(row => row.Id == "other-error");
            require(extensionRow.RepairKey == "other-error-kind" &&
                    extensionRegistry.RunAsync(extensionRow.RepairKey,
                        VersionRepairRegistry.Context(extensionRoot, extensionRow), null, default)
                        .GetAwaiter().GetResult() is { Status: VersionRepairStatus.Repaired },
                "a future repair provider plugs into the same registry contract without a manifest-shaped error");
        }
        finally
        {
            try { window?.Close(); } catch (Exception) { }
            try { temp.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
