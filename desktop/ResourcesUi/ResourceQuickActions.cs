using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static JimmCL.Desktop.ResourcesUi.ResourceQuickInstall;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    // A page of results shares one background directory scan. Do not hit every
    // version endpoint on first use when there are no installed mods to match.
    private readonly SemaphoreSlim quickRequests = new(3);
    private sealed record QuickSnapshot(Target? Target, FileInfo[] Files);
    private sealed class QuickList
    {
        private event Action? refresh;
        public Task<QuickSnapshot>? Snapshot;
        public void Attach(Action action)
        {
            if (refresh == null) Snapshot = null;
            refresh += action;
            action();
        }
        public void Detach(Action action) => refresh -= action;
        public void Invalidate()
        {
            Snapshot = null;
            refresh?.Invoke();
        }
    }

    private Task<QuickSnapshot> ReadQuick(DesktopContext.InstanceLocation location, Kind kind)
    {
        var last = LastPack(kind, location);
        return Task.Run(() =>
        {
            var target = last?.Target ?? Locate(location, kind);
            return new QuickSnapshot(target, target == null ? [] : Scan(target));
        });
    }

    private Button? QuickAction(Project project, Work work)
    {
        if (project.Kind is not (Kind.Mod or Kind.Resourcepack or Kind.Shader)) return null;
        bool pack = project.Kind is Kind.Shader or Kind.Resourcepack;
        var button = new Button
        {
            Name = "ResourceQuickAction", Tag = project, Height = 35, MinWidth = 86,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0), Padding = new Thickness(10, 0)
        };
        var installer = new ResourceQuickInstall(context, versionProvider ?? catalog.Versions,
            searchProvider == null ? catalog.ProjectForVersion : (_, id, _) => throw new InvalidDataException(id));
        List<ResourceFile>? versions = null;
        CancellationTokenSource? pending = null;
        Mode? displayed = null;
        Target? target = null;
        bool MissingPack() => pack && versions != null && !versions.Any(ValidPack);

        void Show(string caption, string tip, bool enabled = true, bool primary = false)
        {
            button.Content = caption;
            button.IsEnabled = enabled;
            button.Classes.Set("primary", primary);
            ToolTip.SetTip(button, tip);
        }
        void ShowMode(Mode mode, string tip)
        {
            displayed = mode;
            Show(mode switch
            {
                Mode.Enable => T("已禁用", "Disabled", "已停用"),
                Mode.Installed => T("已安装", "Installed", "已安裝"),
                Mode.Update => T("更新", "Update", "更新"),
                _ => T("安装", "Install", "安裝")
            }, tip, primary: mode is Mode.Install or Mode.Update);
        }

        async Task<List<ResourceFile>> GetVersions(CancellationToken ct)
        {
            await quickRequests.WaitAsync(ct);
            try
            {
                return versions ??= versionProvider == null
                    ? await Task.Run(() => catalog.Versions(project, ct), ct)
                    : await versionProvider(project, ct);
            }
            finally { quickRequests.Release(); }
        }
        async Task<Choice> InspectFiles(Target destination, FileInfo[] files, CancellationToken ct)
        {
            var releases = await GetVersions(ct);
            if (pack)
            {
                releases = releases.Where(ValidPack).ToList();
                if (!releases.Any(f => f.Supports(destination.Game, ""))) destination = destination with { Game = "" };
            }
            return await Task.Run(() => installer.Inspect(destination, files, project, releases, ct), ct);
        }

        async void Refresh()
        {
            pending?.Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            displayed = null;
            Show("…", project.Name, false);
            try
            {
                if (MissingPack()) { Show(NoPackLabel, NoPackFile, false); return; }
                var location = context.CaptureInstance();
                var local = await (work.Quick.Snapshot ??= ReadQuick(location, project.Kind));
                request.Token.ThrowIfCancellationRequested();
                target = local.Target;
                if (target == null)
                {
                    if (pack) { ShowMode(Mode.Install, project.Name); return; }
                    Show(T("安装", "Install", "安裝"), T("请先选择兼容的游戏实例", "Select a compatible game instance first",
                        "請先選擇相容的遊戲實例"), false);
                    return;
                }
                if (local.Files.Length == 0)
                {
                    ShowMode(Mode.Install, target.Folder);
                    return;
                }
                var choice = await InspectFiles(target, local.Files, request.Token);
                request.Token.ThrowIfCancellationRequested();
                string tip = pack ? target.Folder : choice.Mode switch
                {
                    Mode.Enable => T("点击启用", "Click to enable", "點擊啟用"),
                    Mode.Installed when choice.Older.Length > 0 => T("点击降级", "Click to downgrade", "點擊降級"),
                    _ => target.Folder
                };
                ShowMode(choice.Mode, choice.Best.Name + "\n" + tip);
            }
            catch (Exception) when (request.IsCancellationRequested) { }
            catch (InvalidDataException) when (MissingPack()) { Show(NoPackLabel, NoPackFile, false); }
            catch (InvalidDataException ex) when (!pack) { Show(T("不兼容", "Incompatible", "不相容"), ex.Message, false); }
            catch (Exception ex) { versions = null; Show(T("重试", "Retry", "重試"), work.Describe(ex)); }
            finally { if (pending == request) pending = null; }
        }

        button.AttachedToVisualTree += (_, _) => work.Quick.Attach(Refresh);
        button.DetachedFromVisualTree += (_, _) =>
        {
            work.Quick.Detach(Refresh);
            pending?.Cancel();
        };
        button.Click += (_, _) => work.Run(async ct =>
        {
            if (displayed == null && !pack) { work.Quick.Invalidate(); return; }
            var location = context.CaptureInstance();
            button.IsEnabled = false;
            try
            {
                if (pack)
                {
                    var releases = await PackCheck(T("正在读取可用版本…", "Loading available versions…", "正在讀取可用版本…"),
                        GetVersions(ct));
                    ct.ThrowIfCancellationRequested();
                    await InstallPack(project, releases, null, work, ct, () => versions = null);
                    return;
                }
                var local = await ReadQuick(location, project.Kind);
                ct.ThrowIfCancellationRequested();
                if (local.Target is not { } destination || destination != target) return;
                var choice = await InspectFiles(destination, local.Files, ct);
                ct.ThrowIfCancellationRequested();
                // A different action (e.g. update instead of install) requires a fresh click.
                if (choice.Mode != displayed) return;
                var file = choice.Best;
                if (choice.Mode == Mode.Installed)
                {
                    if (choice.Older.Length == 0)
                    {
                        context.Status(T("已安装，没有可降级的版本。", "Already installed. No older compatible version.",
                            "已安裝，沒有可降級的版本。"));
                        return;
                    }
                    if (await ChooseOlder(project, choice) is not { } older) return;
                    file = older;
                }
                int format = context.Language.StartsWith("zh", StringComparison.Ordinal) ? context.Settings.DownloadNameFormat : 4;
                var root = new Change(file with { Name = DownloadName(project, file, format) }, choice.Current, choice.Mode == Mode.Enable);
                var changes = await Task.Run(() => installer.Plan(destination, local.Files, project, root, ct), ct);
                ct.ThrowIfCancellationRequested();
                if (changes.Count > 1)
                {
                    var list = changes.Skip(1).Select(c => (c.Enable ? T("启用 ", "Enable ", "啟用 ") : "+ ") + c.Name);
                    if (!await context.ConfirmAsync(root.Name + "\n\n" + string.Join("\n", list),
                        T("同时安装所需前置", "Install required dependencies", "同時安裝所需前置"),
                        T("继续", "Continue", "繼續"))) return;
                }
                ct.ThrowIfCancellationRequested();
                if (location != context.CaptureInstance()) return;
                // A confirmed task can outlive the list, e.g. when viewing task progress.
                await context.Window.Run(async job =>
                {
                    var transfer = context.Window.TaskProgress();
                    context.Status(T("正在安装 ", "Installing ", "正在安裝 ") + root.Name);
                    try { await Task.Run(() => installer.Apply(destination, local.Files, changes, job, transfer), job); }
                    catch (Exception ex) when (!job.IsCancellationRequested)
                    { throw new IOException(work.Describe(ex), ex); }
                    context.Status((root.Enable ? T("已启用 ", "Enabled ", "已啟用 ") : T("已安装 ", "Installed ", "已安裝 ")) +
                        root.Name, HintKind.Green);
                });
            }
            catch
            {
                if (pack) versions = null;
                throw;
            }
            finally { work.Quick.Invalidate(); }
        });
        return button;
    }

    private async Task<ResourceFile?> ChooseOlder(Project project, Choice choice)
    {
        var options = new ComboBox
        {
            Name = "ResourceDowngrade", MinWidth = 280, MaxWidth = 500,
            ItemsSource = choice.Older.Select(f => f.Name + " · " + f.Published.Split('T')[0]).ToArray()
        };
        options.SelectedIndex = 0;
        var body = Column(Label(project.Name), Label(choice.Current!.Name, 13), options);
        return await context.Window.PromptAsync("", T("选择旧版本", "Choose an older version", "選擇舊版本"),
            T("降级", "Downgrade", "降級"), [], content: body) && options.SelectedIndex >= 0
            ? choice.Older[options.SelectedIndex] : null;
    }
}
