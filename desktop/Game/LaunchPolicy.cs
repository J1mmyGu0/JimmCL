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
        "此版本不支持离线启动，请先登录微软账号或第三方账号。",
        "Offline play is disabled in this edition. Sign in with Microsoft or a third-party account.",
        "此版本不支援離線啟動，請先登入微軟帳號或第三方帳號。");

    // A cached display profile is not a login session. Check the resolved
    // account again at the common game launch boundary, including direct calls.
    internal static void RequireOnline(GameAccount account)
    {
        if (!OnlineOnly) return;
        bool provider = account.Type == "mojang" &&
            Uri.TryCreate(account.AuthServer, UriKind.Absolute, out var service) &&
            service.Scheme == Uri.UriSchemeHttps && service.UserInfo.Length == 0 &&
            service.Query.Length == 0 && service.Fragment.Length == 0;
        bool microsoft = account.Type == "msa" && account.AuthServer == null;
        if ((!provider && !microsoft) || string.IsNullOrWhiteSpace(account.Name) ||
            !Guid.TryParse(account.Uuid, out var id) || id == Guid.Empty ||
            string.IsNullOrWhiteSpace(account.AccessToken) || account.AccessToken.Trim() == "0")
            throw new InvalidOperationException("An online game account is required.");
    }
}
