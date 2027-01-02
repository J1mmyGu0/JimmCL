using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class StartupSettingsChecks
{
    public static void Run(Action<bool, string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-startup-");
        string data = dir.FullName, file = Path.Combine(data, "desktop.json");
        try
        {
            File.WriteAllText(file, """
                {"Root":null,"Folders":null,"Version":null,"HiddenPages":null,"OfflineNames":[null,"Demo"],
                "OfflineName":null,"ProfileName":null,"Background":null,"Theme":0,"MemoryMb":8192,
                "Instances":{"a":null,"b":{"Name":null,"Isolate":true}}}
                """);
            var s = LocalState.Load(data);
            require(s.Root == Path.Combine(data, ".minecraft") && s.Folders.SequenceEqual([s.Root]) &&
                s.Version == "" && s.HiddenPages.Count == 0 && s.OfflineNames.SequenceEqual(["Demo"]) &&
                s.OfflineName == "Player" && s.ProfileName == "" && s.Background == "" &&
                s.Instances["a"] != null && s.Instances["b"] is { Name:"", Isolate:true } &&
                s.Theme == 0 && s.MemoryMb == 8192, "null preferences should not reset unrelated fields");

            File.WriteAllText(file, JsonSerializer.Serialize(new
            {
                Root = data + "\0bad", Folders = new[] { data, null, "broken\0folder" }, Instances = (object?)null
            }));
            s = LocalState.Load(data);
            require(s.Folders.SequenceEqual([data, Path.Combine(data, ".minecraft")]) && s.Instances.Count == 0,
                "invalid game paths or null instance map survived startup");

            File.WriteAllText(file, "{broken");
            s = LocalState.Load(data);
            require(s.AutoMemory && File.ReadAllText(dir.GetFiles("*.invalid").Single().FullName) == "{broken",
                "corrupt preferences should be archived intact");

            Directory.CreateDirectory(file);
            s = LocalState.Load(data);
            Directory.Delete(file);
            File.WriteAllText(file, """{"MemoryMb":6144}""");
            bool prevented = false;
            try { LocalState.Save(data, s); }
            catch (IOException) { prevented = true; }
            require(prevented && LocalState.Load(data).MemoryMb == 6144, "unreadable preferences must not be overwritten");

            // A file in place of a mountpoint fails directory creation even on elevated CI.
            string volume = Path.Combine(data, "volume");
            File.WriteAllText(volume, "offline");
            string root = Path.Combine(volume, ".minecraft");
            using (var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown })
            {
                App.StartDesktop(lifetime, Path.Combine(volume, "Desktop"));
                var problem = lifetime.MainWindow;
                require(problem?.Content is TextBlock message && message.Text?.Contains("JimmCL/Desktop") == true,
                    "data folder errors must be visible when opened without a terminal");
                problem!.Show();
                try { require(problem.IsVisible && File.ReadAllText(volume) == "offline", "startup replaced a conflicting file"); }
                finally { problem.Close(); }
            }
            File.WriteAllText(file, JsonSerializer.Serialize(new
            {
                Root = root, Version = "keep", Language = "zh-CN", Animations = false, UpdateMode = 2
            }));
            File.WriteAllBytes(Path.Combine(data, MainWindow.LauncherConsentFileName), [1]);
            var window = new MainWindow(data);
            try
            {
                window.Show();
                var timer = Stopwatch.StartNew();
                bool Unavailable() => window.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.IsEffectivelyVisible && t.Text == "游戏文件夹不可用");
                while (!Unavailable() && timer.ElapsedMilliseconds < 3000)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(5);
                }
                require(Unavailable(), "inaccessible game volume blocked the home screen");
            }
            finally { window.Close(); }
            s = LocalState.Load(data);
            require(s.Root == root && s.Version == "keep" && File.ReadAllText(volume) == "offline",
                "startup changed the offline game location or version");
        }
        finally { dir.Delete(true); }
    }
}
