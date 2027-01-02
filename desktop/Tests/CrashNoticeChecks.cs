using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal static class CrashNoticeChecks
{
    internal static void Run(MainWindow w,double scale,bool motion,Action<string> capture,Action<int> pump,
        Action<Button> click,Action<bool,string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(w)!;
        var root = Directory.CreateTempSubdirectory("jimmcl-exit-");
        try
        {
            if (motion)
            {
                ctx.Settings.RoundedLayout = true;
                ctx.Settings.CommunityTheme = MainWindow.BuiltInAppearance(true,true,18);
                typeof(MainWindow).GetMethod("ReloadSetup",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(w,null);
                pump(650);
            }
            var started = DateTime.UtcNow.AddSeconds(-1);
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                WorkingDirectory = root.FullName
            };
            if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(typeof(CrashNoticeChecks).Assembly.Location);
            start.ArgumentList.Add("--crash-fixture");
            using var process = Process.Start(start)!;
            string path = Path.Combine(root.FullName,"JimmCL-launch.log");
            File.WriteAllText(path,process.StandardError.ReadToEnd());
            require(process.WaitForExit(6000),"crash fixture exit");
            int code = 0;
            try { GameEngine.WaitForGameWindowAsync(process,default,true).GetAwaiter().GetResult(); }
            catch (GameWindowExit e) { code = e.ExitCode; }
            require(code == 23,"early game exit code");
            var session = new CrashSession(root.FullName,started,process.Id,path,Task.CompletedTask,"26.3","Fabric");
            var normal = w.InspectGameExitAsync(session,0,false);
            Wait(() => normal.IsCompletedSuccessfully);
            require(!normal.Result && !Visible<TextBlock>().Any(t => t.Name == "CrashFinding"),"no dialog on ordinary exit");
            var dialog = w.InspectGameExitAsync(session,code,true);
            Wait(() => Visible<TextBlock>().Any(t => t.Name == "CrashFinding" && t.Text == "Java 内存耗尽"));
            pump(motion ? 570 : 32);
            capture("crash-notice");
            click(Visible<Button>().Single(b => b.Name == "CrashDetails"));
            Wait(() => Visible<Button>().Any(b => b.Content as string == "复制报告"));
            pump(60);
            capture("crash-details");
            var report = Directory.GetFiles(Path.Combine(ctx.Data,"CrashReports"),"*.txt").Single();
            string text = File.ReadAllText(report);
            require(text.Contains("OutOfMemoryError") && text.Contains("退出码 23") && !text.Contains("PRIVATE_FIXTURE"),
                "brief report contains the diagnostic marker without raw output");
            click(Visible<Button>().Single(b => b.Content as string == "知道了"));
            Wait(() => dialog.IsCompletedSuccessfully);
            require(dialog.Result,"crash acknowledgement");
        }
        finally { root.Delete(true); }

        IEnumerable<T> Visible<T>() where T:Control => w.GetVisualDescendants().OfType<T>().Where(t => t.IsEffectivelyVisible);
        void Wait(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.ElapsedMilliseconds < 5000) pump(15);
            require(ready(),$"crash UI {scale}x");
        }
    }
}
