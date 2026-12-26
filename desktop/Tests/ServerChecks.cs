using System.Diagnostics;
using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Multiplayer;

internal static class ServerChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture,
        Action<int> pump, Action<Button> click, Action<bool,string> require)
    {
        // Use the real form, detail history and management page. Never bind a
        // port, fetch a version, write an EULA, download a JAR or start Java.
        var pages = (MultiplayerPages)typeof(MainWindow).GetField("network",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        // No platform keychain calls, even on macOS / Linux where storage is
        // outside the test profile. The fake contains no token to restore.
        var probe = new Button();
        MultiplayerPages.RefreshLogout(probe,true,false,false);
        require(probe.IsVisible && probe.IsEnabled,"session-only account can sign out");
        MultiplayerPages.RefreshLogout(probe,true,true,true);
        require(probe.IsVisible && !probe.IsEnabled,"active logout is locked");
        bool saved = false, fail = false;
        int deletes = 0, reads = 0;
        var restore = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forgotten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool>? lookup = null;
        pages.Sessions = new(() => lookup?.Task ?? Task.FromResult(saved),
            () => { reads++; return restore.Task; }, async () =>
            {
                deletes++;
                await forgotten.Task;
                if (fail) throw new IOException("offline test");
                saved = false;
            });
        w.OpenPage("servers");
        Wait(() => Has("我的服务器"),"list");
        pump(motion ? 460 : 16);
        require(ButtonFor("退出 Lolia") == null && reads == 0,"signed-out server list");
        saved = true;
        _ = pages.CheckLoliaSessionAsync();
        Wait(() => ButtonFor("退出 Lolia") is { IsEnabled:true, Width:140, Height:35 },"saved session");
        pump(40);
        capture("server-saved-session");
        require(reads == 0,"server list tried to restore the account");
        lookup = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayedLookup = pages.CheckLoliaSessionAsync();
        var logout = ButtonFor("退出 Lolia")!;
        click(logout);
        require(deletes == 1 && !logout.IsEnabled,"logout must prevent duplicate clicks");
        forgotten.SetResult();
        Wait(() => !logout.IsVisible,"logout completed");
        lookup.SetResult(true);
        Wait(() => delayedLookup.IsCompletedSuccessfully,"delayed session lookup");
        require(!logout.IsVisible && !saved,"late lookup resurrected cleared session");
        lookup = null;
        saved = fail = true;
        _ = pages.CheckLoliaSessionAsync();
        logout.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => logout.IsEnabled && logout.IsVisible && deletes == 2,"failed logout remains retryable");
        fail = false;
        foreach (var scenario in new[] { "direct", "covered", "cancel" })
        {
            using var finish = new ManualResetEventSlim();
            int starts = 0;
            Action<string>? delayed = null;
            var fake = new MultiplayerPages.ServerInstall(() => 25565, _ => ["1.21.1"],
                (item,_,report,token) =>
                {
                    item.Id = Guid.NewGuid().ToString("N");
                    item.UseLolia = scenario == "direct";
                    delayed = report;
                    report("100%");
                    if (!finish.Wait(8000,token)) throw new TimeoutException();
                    return item;
                },
                _ => { starts++; return Task.CompletedTask; });
            var editor = pages.ServerDetails(null,fake);
            w.ShowDetail("新建服务器",editor);
            Wait(() => w.IsCurrentDetail(editor,out var switching) && !switching &&
                ButtonFor("创建并启动") is { IsEnabled:true },"form");
            var submit = ButtonFor("创建并启动")!;
            editor.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => Has("100%"),"progress");
            require(!submit.IsEnabled && starts == 0,"server started before installer completion");
            if (scenario == "cancel")
            {
                ButtonFor("取消创建")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => submit.IsEnabled && Has("已取消创建"),"cancellation");
                require(starts == 0,"cancelled server started");
            }
            else
            {
                // A detail covers the editor just like the task manager.
                var cover = new TextBlock { Text = "覆盖页" };
                if (scenario == "covered")
                {
                    w.ShowDetail("任务管理",cover);
                    Wait(() => w.IsCurrentDetail(cover,out var switching) && !switching,"cover");
                }
                finish.Set();
                Wait(() => starts == 1,"automatic startup");
                delayed!("迟到的进度");
                pump(20);
                require(!submit.IsEnabled && !editor.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text is "100%" or "迟到的进度"),"stale completed form");
                if (scenario == "covered")
                {
                    require(w.IsCurrentDetail(cover,out _),"completion hijacked another detail");
                    w.Back();
                }
                Wait(() => Has("控制台") && Has("服务器管理 - 我的服务器"),"management");
                pump(motion ? 530 : 16);
                require(!editor.IsAttachedToVisualTree() && starts == 1 && ButtonFor("保存设置") != null,
                    "server completion did not replace the form exactly once");
                capture(scenario == "direct" ? "server-lolia-restore" : "server-management");
                if (scenario == "direct")
                {
                    Wait(() => reads == 1 && ButtonFor("退出登录") != null && ButtonFor("取消") != null,
                        "logout and cancel visible while restoring");
                    ButtonFor("取消")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Wait(() => ButtonFor("重试登录") != null && ButtonFor("退出登录") != null,
                        "cancel did not preserve the stored session");
                    ButtonFor("重试登录")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Wait(() => reads == 2 && ButtonFor("取消") != null,"saved session retry");
                    ButtonFor("退出登录")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Wait(() => ButtonFor("退出登录") == null && ButtonFor("登录 Lolia") != null,
                        "detail sign-out");
                    restore.SetResult(null);
                    pump(40);
                    require(!saved && deletes == 3 && ButtonFor("退出登录") == null,"detail logout during restore");
                }
            }
            click(ButtonFor("返回")!);
            Wait(() => Has("我的服务器") && !editor.IsAttachedToVisualTree(),"back to list");
            pump(motion ? 430 : 16);
            require(ButtonFor("创建并启动") == null,"Back resurrected the submitted form");
        }
        w.ShowHome();
        Wait(() => ButtonFor("启动游戏") != null,"back to home");
        pump(motion ? 450 : 16);

        Button? ButtonFor(string text) => w.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && (b.Content as string == text || AutomationProperties.GetName(b) == text));
        bool Has(string text) => w.GetVisualDescendants().OfType<TextBlock>()
            .Any(t => t.IsEffectivelyVisible && t.Text == text);
        void Wait(Func<bool> ready, string label)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.ElapsedMilliseconds < 3500) pump(10);
            require(ready(),$"server {scale}x {label}");
        }
    }
}
