using Avalonia;
using Avalonia.Controls;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal static Control CurseForgeSettings(DesktopContext app, HttpMessageHandler? testHandler = null)
    {
        string L(string zh, string en, string tw) => app.T(zh, en, tw);
        if (app.CurseForgeFromEnvironment)
            return SetupCard("CurseForge", Text(L("正在使用环境变量中的 API 密钥。", "Using an API key from the environment.",
                "正在使用環境變數中的 API 金鑰。")));

        bool Configured() => app.HasStoredCurseForgeKey || app.CurseForgeKey.Length > 0;
        var input = Field("", L("输入 API 密钥", "Enter API key", "輸入 API 金鑰"));
        input.Name = "CurseForgeKey";
        input.MinWidth = 0;
        input.PasswordChar = '●';
        input.IsUndoEnabled = false;
        input.MaxLength = 1024;
        var save = new Button { Content = L("验证并保存", "Verify and save", "驗證並儲存"), Margin = new Thickness(8,0) };
        save.Classes.Add("primary");
        var clear = new Button { Content = L("清除", "Clear", "清除") };
        var status = Text(Configured()
            ? L("已配置。输入新密钥可替换。", "Configured. Enter a new key to replace it.", "已設定。輸入新金鑰可替換。")
            : L("可选，用于搜索和下载 CurseForge 资源。密钥仅保存在本机。",
                "Optional for CurseForge resources. Keys are stored only on this device.",
                "選填，用於搜尋和下載 CurseForge 資源。金鑰只儲存在本機。"));
        status.Foreground = D.Grey;
        var card = SetupCard("CurseForge", Column(status, D.Line("*,Auto,Auto", input, save, clear)));
        CancellationTokenSource? pending = null;

        void RefreshButtons()
        {
            input.IsEnabled = pending == null;
            save.IsEnabled = pending == null && !string.IsNullOrWhiteSpace(input.Text);
            clear.IsEnabled = pending == null && Configured();
        }

        async Task ChangeAsync(bool remove)
        {
            if (pending != null) return;
            using var request = new CancellationTokenSource();
            pending = request;
            RefreshButtons();
            try
            {
                if (remove)
                {
                    if (!await app.ConfirmAsync(L("清除本机保存的 CurseForge 密钥？", "Remove the CurseForge key from this device?",
                        "清除本機儲存的 CurseForge 金鑰？")) || request.IsCancellationRequested) return;
                    await app.ClearCurseForgeKeyAsync();
                    input.Text = "";
                    status.Text = L("密钥已清除。", "Key removed.", "金鑰已清除。");
                    return;
                }

                string candidate = input.Text?.Trim() ?? "";
                input.Text = "";
                status.Text = L("正在验证…", "Verifying…", "正在驗證…");
                var result = await Catalog.ValidateCurseForgeKeyAsync(candidate, request.Token, testHandler);
                if (request.IsCancellationRequested) return;
                status.Text = result switch
                {
                    CatalogKeyStatus.Valid => await app.StoreCurseForgeKeyAsync(candidate)
                        ? L("验证通过，已安全保存在本机。", "Verified and saved securely on this device.", "驗證通過，已安全儲存在本機。")
                        : L("无法保存，仅本次启动有效。", "Could not save. Active for this session only.", "無法儲存，僅本次啟動有效。"),
                    CatalogKeyStatus.Invalid => L("密钥无效，请检查后重试。", "Invalid key. Check it and try again.", "金鑰無效，請檢查後重試。"),
                    CatalogKeyStatus.RateLimited => L("请求过于频繁，请稍后重试。", "Too many requests. Try again later.", "請求過於頻繁，請稍後重試。"),
                    _ => L("暂时无法验证，请稍后重试。", "Unable to verify. Try again later.", "暫時無法驗證，請稍後重試。")
                };
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception)
            {
                status.Text = L("无法更新本机密钥，请检查系统凭据存储。", "Cannot update the key. Check your system credential store.",
                    "無法更新本機金鑰，請檢查系統憑證儲存區。");
            }
            finally
            {
                pending = null;
                RefreshButtons();
            }
        }

        input.TextChanged += (_, _) => RefreshButtons();
        save.Click += async (_, _) => await ChangeAsync(false);
        clear.Click += async (_, _) => await ChangeAsync(true);
        card.DetachedFromVisualTree += (_, _) => { pending?.Cancel(); input.Text = ""; };
        RefreshButtons();
        return card;
    }
}
