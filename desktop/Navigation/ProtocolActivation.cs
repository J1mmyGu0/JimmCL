using Avalonia.Controls;
using JimmCL.Desktop.Platform;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal bool CanApplyProtocol => accepted && !disposed && windowReady.Task.IsCompleted &&
        !navigating && !changingPage && OverlayHost.Children.Count <= 1;
    internal CancellationToken ProtocolClosing => closing.Token;

    internal void ActivateFromProtocol()
    {
        if (disposed) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ShowInTaskbar = true;
        Activate();
    }

    internal async Task ApplyProtocolAsync(JimmProtocolRequest request)
    {
        if (disposed) return;
        // The detached window owns the network page. Navigating the main window
        // to "friends" in this state would silently open the next social page.
        if (request is { Valid:true, PageId:"friends" } && FriendsWindow is { } network)
        {
            if (!network.IsVisible) network.Show();
            if (network.WindowState == WindowState.Minimized) network.WindowState = WindowState.Normal;
            network.Activate();
            return;
        }
        ActivateFromProtocol();
        if (!request.Valid)
        {
            Report(T("无法识别的 JimmCL 链接。", "Unrecognized JimmCL link.", "無法辨識的 JimmCL 連結。"), HintKind.Red);
            return;
        }
        if (request.OpenOnly || request.PageId is null) return;
        if (request.PageId is "wardrobe" or "capes")
        {
            bool capes = request.PageId == "capes";
            if (!Skins.WardrobeView.TrySelectTab(page.Content as Control, capes))
                await OpenWardrobeAt(capes);
            return;
        }
        if (Where(request.PageId) < 0)
        {
            Report(T("此页面已隐藏，请在个性化设置中启用。", "This page is hidden. Enable it in Personalization.",
                "此頁面已隱藏，請在個人化設定中啟用。"), HintKind.Red);
            return;
        }
        // A declined resource prompt must not leave a pending search which
        // would start later when the user opens this page manually.
        if (request.SearchQuery is not null && !await AcceptTerms(true)) return;
        if (request.SearchQuery is not null && !resources.SearchOnNextOpen(request.PageId, request.SearchQuery))
        {
            Report(T("无法识别的 JimmCL 链接。", "Unrecognized JimmCL link.", "無法辨識的 JimmCL 連結。"), HintKind.Red);
            return;
        }
        // Search pages are cached. Recreate even a previously visited inactive page
        // so its Loaded handler consumes the new search rather than stale content.
        if (request.SearchQuery is not null) cached.Remove(request.PageId);
        await Navigate(request.PageId);
    }
}
