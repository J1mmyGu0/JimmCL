using JimmCL.Desktop;
using JimmCL.Desktop.Multiplayer.Engine;

internal static class TerracottaReadinessChecks
{
    // Run explicitly against the official worker. There is no world or guest
    // in this fixture. The worker should wait for LAN and release its session.
    internal static void Run(Action<bool,string> check)
    {
        var data = Directory.CreateTempSubdirectory("terracotta-readiness-");
        var settings = LocalState.Load(data.FullName);
        settings.Animations = false;
        settings.UpdateMode = 2;
        var window = new MainWindow(data.FullName,settings);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var state = TerracottaIntegration.HostAsync("JimmCLTest",cancellation:timeout.Token).GetAwaiter().GetResult();
                    check(state.State is "host-scanning" or "host-starting" or "host-ok","real Terracotta accepts host request");
                }
                finally { TerracottaIntegration.LeaveAsync().GetAwaiter().GetResult(); }
                var idle = TerracottaIntegration.PollAsync().GetAwaiter().GetResult();
                check(idle.State == "waiting","real Terracotta returns to idle after closing own worker");
            }
        }
        finally
        {
            window.Close();
            data.Delete(true);
        }
    }
}
