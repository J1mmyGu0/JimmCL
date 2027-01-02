using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Use the same queue as other launcher prompts. A crash should not replace
    // an existing prompt or interrupt a download.
    internal async Task<bool> InspectGameExitAsync(CrashSession session,int exitCode,bool startup)
    {
        if (disposed) return false;
        try
        {
            var report = await session.InspectAsync(exitCode,startup,ctx.Data,ctx.Language,closing.Token);
            if (report == null || disposed) return false;
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            await ShowCrashAsync(report);
            return true;
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { return false; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!disposed) Report(T("无法读取游戏崩溃信息","Could not read game crash information","無法讀取遊戲當機資訊"),HintKind.Red);
            return false;
        }
    }

    internal async Task ObserveHorizonAsync(Process process,CrashSession session)
    {
        try
        {
            await process.WaitForExitAsync(closing.Token);
            if (!disposed) await InspectGameExitAsync(session,process.ExitCode,false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    internal async Task ShowCrashAsync(CrashReport report)
    {
        var finding = report.Finding;
        var heading = Text(finding.Title,17);
        heading.Name = "CrashFinding";
        var cause = DialogCaption(finding.Cause);
        var next = DialogCaption(finding.Advice);
        var more = new StackPanel { IsVisible = false, Spacing = 7 };
        if (finding.Specific) more.Children.Add(DialogCaption(T("判断依据","Evidence","判斷依據") + "   " + finding.Evidence));
        var copy = ActionButton(T("复制报告","Copy report","複製報告"),async () =>
        {
            if (Clipboard == null) return;
            await Clipboard.SetTextAsync(report.Text);
            Report(T("已复制简报","Report copied","已複製簡報"),HintKind.Green);
        });
        var actions = Row(copy);
        if (report.FilePath is { } path)
            actions.Children.Add(Click(T("定位报告文件","Show report file","顯示報告檔案"),() => ctx.RevealFile(path)));
        more.Children.Add(actions);
        var toggle = new Button { Name = "CrashDetails", HorizontalAlignment = HorizontalAlignment.Left,
            Content = T("查看报告","View report","查看報告"), Padding = new Thickness(0), MinHeight = 23 };
        toggle.Classes.Add("link");
        toggle.Click += (_,_) =>
        {
            more.IsVisible = !more.IsVisible;
            toggle.Content = more.IsVisible ? T("收起报告","Hide report","收起報告") : T("查看报告","View report","查看報告");
        };
        var detail = Text(report.Context,12);
        detail.Opacity = .72;
        var body = Column(heading,cause,next,detail,toggle,more);
        body.MaxWidth = 448;
        body.MinWidth = 320;
        await PromptAsync("",T("Minecraft 异常退出","Minecraft closed unexpectedly","Minecraft 異常結束"),
            T("知道了","OK","知道了"),[],singleButton:true,content:body);
    }
}
