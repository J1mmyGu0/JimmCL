namespace JimmCL.Desktop.Social;

internal enum RadminLinkProblem { MissingClient, WaitingForAdapter, ConnectionLost, PortUnavailable, ClientUnavailable }

internal static class RadminConnectionText
{
    internal static string Message(DesktopContext ctx,RadminLinkProblem reason) => reason switch
    {
        RadminLinkProblem.MissingClient => ctx.T(
            "未找到 Radmin LAN。请点「设置连接」安装并加入与朋友相同的网络。",
            "Radmin LAN was not found. Select Set up to install it and join the same network as your friends.",
            "找不到 Radmin LAN。請點「設定連線」安裝並加入與朋友相同的網路。"),
        RadminLinkProblem.WaitingForAdapter => ctx.T(
            "等待 Radmin LAN 网卡就绪。请打开小蓝盾并检查电脑的网络连接；JimmCL 会自动重试。",
            "Waiting for the Radmin LAN adapter. Open Radmin LAN and check your internet connection. JimmCL retries automatically.",
            "等候 Radmin LAN 網路卡就緒。請開啟小藍盾並檢查電腦的網路連線；JimmCL 會自動重試。"),
        RadminLinkProblem.ConnectionLost => ctx.T(
            "Radmin LAN 或电脑网络连接已断开。恢复连接后将自动重连，也可以点「重试连接」。",
            "The Radmin LAN or internet connection was lost. JimmCL reconnects when it returns, or select Retry connection.",
            "Radmin LAN 或電腦網路連線已中斷。恢復連線後會自動重新連線，也可以點「重試連線」。"),
        RadminLinkProblem.PortUnavailable => ctx.T(
            "无法使用 Radmin LAN 的网络端口 45457。请关闭其他正在运行的启动器，再重试连接。",
            "Radmin LAN port 45457 is unavailable. Close other running launchers and retry the connection.",
            "無法使用 Radmin LAN 的網路連接埠 45457。請關閉其他執行中的啟動器，再重試連線。"),
        _ => ctx.T(
            "暂时无法读取或启动 Radmin LAN。请检查小蓝盾是否正常运行；JimmCL 会自动重试。",
            "Radmin LAN could not be checked or started. Check that it is running. JimmCL retries automatically.",
            "暫時無法讀取或啟動 Radmin LAN。請檢查小藍盾是否正常執行；JimmCL 會自動重試。")
    };
}
