using Avalonia.Controls;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.Clients;

public class ClientPages(DesktopContext context)
{
    internal ClientPreferences Preferences => ClientPreferences.For(context);
    internal HorizonStore Store { get; } = new(context);
    internal LunarService LunarClient { get; } = new(context);
    public Control Horizon() => new HorizonPage(context).Build();
    public Control HorizonMods() => new HorizonPage(context).Build(1);
    internal Control InstalledHorizonMods() => new HorizonPage(context).Build(2);
    public Control Lunar() => new LunarPage(context).Build();
    internal Control LunarMods(LunarProfile profile) => new LunarPage(context).Build(profile);
    internal void SelectJava() => Preferences.Select();
    internal static string BuildTitle(string name) => name.StartsWith("Horizon · ",StringComparison.OrdinalIgnoreCase)
        ? name : "Horizon · " + name;

    internal (string Kind, string Name, string Detail)? Selected()
    {
        try
        {
            if (Preferences.HorizonSelectedTag.Length != 0 &&
                Store.GetInstalledBuild(Preferences.HorizonSelectedTag) is { } build)
                return ("horizon", BuildTitle(build.Name), "Horizon · Minecraft " + build.MinecraftVersion +
                    (build.Tag == build.BuildTag ? "" : " · " + build.BuildTag));
            if (Preferences.LunarSelectedProfileId is { } id &&
                LunarClient.ReadProfiles().FirstOrDefault(p => p.Id == id) is { } lunar)
                return ("lunar", "Lunar · " + lunar.Name, "Lunar Client · Minecraft " + lunar.GameVersion);
        }
        catch (Exception ex) { context.Status(ex.Message); }
        return null;
    }

    internal async Task LaunchSelectedAsync(string kind, CancellationToken ct = default, LaunchRun? run = null)
    {
        if (kind == "horizon")
        {
            await new HorizonPage(context).LaunchSelectedAsync(ct, run);
            return;
        }
        if (kind == "lunar" && Preferences.LunarSelectedProfileId is { } id &&
            (await Task.Run(LunarClient.ReadProfiles, ct)).Any(p => p.Id == id))
        {
            var exe = LunarClient.FindLauncher(Preferences.LunarLauncherPath) ??
                throw new InvalidOperationException(context.T("请在下载页定位 Lunar 启动器。", "Locate the Lunar launcher in Downloads.", "請在下載頁定位 Lunar 啟動器。"));
            if (LaunchPolicy.OnlineOnly)
            {
                run?.Complete(LaunchStepId.Java);
                run?.Start(LaunchStepId.Login);
                var account = await context.GetAccountAsync(ct);
                LaunchPolicy.RequireOnline(account);
                run?.Complete(LaunchStepId.Login);
            }
            ct.ThrowIfCancellationRequested();
            LunarClient.StartProfile(exe, id);
            context.Status(context.T("已启动 Lunar Client。", "Lunar Client started.", "已啟動 Lunar Client。"));
            return;
        }
        throw new InvalidOperationException(context.T("请重新选择游戏版本。", "Select the game version again.", "請重新選擇遊戲版本。"));
    }
}
