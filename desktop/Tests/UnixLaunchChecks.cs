using System.Diagnostics;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.Game;

internal static class UnixLaunchChecks
{
    public static void Run(Action<bool,string> require)
    {
        CheckHorizonJavaHome(require);
        // The test runner stays alive and has no Minecraft window. Exercise the
        // Unix strategy even on Windows and bound a regression to the old 60 s wait.
        using var live = Process.GetCurrentProcess();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var clock = Stopwatch.StartNew();
        GameEngine.WaitForGameWindowAsync(live, deadline.Token, supportsWindowHandle: false)
            .GetAwaiter().GetResult();
        require(clock.ElapsedMilliseconds >= 1000 && !live.HasExited, "missing Unix JVM startup grace period");

        using var cancel = new CancellationTokenSource();
        var pending = GameEngine.WaitForGameWindowAsync(live, cancel.Token, supportsWindowHandle: false);
        cancel.Cancel();
        try { pending.GetAwaiter().GetResult(); }
        catch (OperationCanceledException ex) when (ex.CancellationToken == cancel.Token) { }
        require(pending.IsCanceled, "Unix JVM startup ignored cancellation");

        var start = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh",
            UseShellExecute = false, CreateNoWindow = true
        };
        if (OperatingSystem.IsWindows()) start.ArgumentList.Add("/d");
        start.ArgumentList.Add(OperatingSystem.IsWindows() ? "/c" : "-c");
        start.ArgumentList.Add("exit 23");
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not start exit fixture.");
        require(child.WaitForExit(5000), "exit fixture timed out");
        bool failed = false;
        try
        {
            GameEngine.WaitForGameWindowAsync(child, CancellationToken.None, supportsWindowHandle: false)
                .GetAwaiter().GetResult();
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("exit code 23")) { failed = true; }
        require(failed, "Unix JVM startup lost the process exit code");
    }

    private static void CheckHorizonJavaHome(Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-java-home-");
        try
        {
            string bundle = Path.Combine(root.FullName, "Runtime 25.jdk");
            string home = Path.Combine(bundle, "Contents", "Home");
            string bin = Directory.CreateDirectory(Path.Combine(home, "bin")).FullName;
            string java = Path.Combine(bin, "java");
            require(HorizonStore.UnixJavaHomeFromPath(bundle, true) is null, "accepted an incomplete Java bundle");
            File.WriteAllText(java, "");
            foreach (string path in new[] { bundle, home, bin, java })
                require(HorizonStore.UnixJavaHomeFromPath(path, true) == home, "wrong Horizon Java home for " + path);
            require(HorizonStore.UnixJavaHomeFromPath(java, false) == home, "Linux JRE unexpectedly required a JDK");
            if (!OperatingSystem.IsWindows())
            {
                string link = Path.Combine(root.FullName, "java");
                File.CreateSymbolicLink(link, java);
                require(HorizonStore.UnixJavaHomeFromPath(link, false) == home, "did not resolve PATH Java link");
            }
        }
        finally { root.Delete(recursive: true); }
    }
}
