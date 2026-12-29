namespace JimmCL.Desktop.Game;

// This edition is selected at build time, never from a user's shared settings.
internal static class LaunchPolicy
{
#if JIMMCL_ONLINE_ONLY
    internal static bool OnlineOnly => true;
#else
    internal static bool OnlineOnly => false;
#endif

    internal static string Notice(DesktopContext context) => context.T(
        "请先登录拥有 Minecraft Java 版的微软账号。",
        "Sign in with a Microsoft account that owns Minecraft: Java Edition.",
        "請先登入擁有 Minecraft Java 版的微軟帳號。");

    // A cached display profile is not a login session. Check the resolved
    // account again at the common game launch boundary, including direct calls.
    internal static void RequireOnline(GameAccount account)
    {
        if (!OnlineOnly) return;
        if (account.Type != "msa" || account.AuthServer != null || string.IsNullOrWhiteSpace(account.Name) ||
            !Guid.TryParse(account.Uuid, out var id) || id == Guid.Empty ||
            string.IsNullOrWhiteSpace(account.AccessToken) || account.AccessToken.Trim() == "0")
            throw new InvalidOperationException("Microsoft sign-in is required.");
    }
}
