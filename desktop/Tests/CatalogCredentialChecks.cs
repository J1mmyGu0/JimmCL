using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class CatalogCredentialChecks
{
    sealed class FakeApi : HttpMessageHandler
    {
        internal bool Accept;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(Accept ? HttpStatusCode.OK : HttpStatusCode.Forbidden)
            {
                Content = new StringContent("""{"data":[{"gameId":432,"classId":6,"id":1,"name":"Demo"}]}""")
            });
    }

    public static void Run(Action<bool,string> require)
    {
        // Use an isolated Windows vault. Unix keyrings are shared across data directories.
        if (!OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("jimmcl-catalog-");
        var settings = new DesktopSettings { Root = folder.FullName, Language = "zh-CN", UpdateMode = 2 };
        var owner = new MainWindow(folder.FullName, settings);
        using var app = new DesktopContext(owner, folder.FullName, settings);
        using var api = new FakeApi();
        var card = MainWindow.CurseForgeSettings(app, api);
        var host = new Window { Content = card, Width = 520, Height = 156 };
        try
        {
            host.Show();
            void Tick()
            {
                Dispatcher.UIThread.RunJobs();
                host.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            Tick();
            var input = card.GetVisualDescendants().OfType<TextBox>().Single();
            Button Find(string label) => card.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label);
            var save = Find("验证并保存");
            var clear = Find("清除");
            require(input.PasswordChar != default && !input.IsUndoEnabled && input.Bounds.Width > 120 &&
                !clear.IsEnabled && !save.IsEnabled, "initial masked key field and disabled actions");
            void Submit(string value)
            {
                input.Text = value;
                Tick();
                require(save.IsEnabled, "verify action enabled");
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; !input.IsEnabled && i < 200; i++) { Tick(); Thread.Sleep(5); }
                Tick();
                require(input.IsEnabled && string.IsNullOrEmpty(input.Text) && !save.IsEnabled, "input cleared after verification");
            }
            string key = Guid.NewGuid().ToString("N");
            Submit(key);
            require(!app.HasStoredCurseForgeKey && !clear.IsEnabled && app.CurseForgeKey == "", "rejected candidate saved");
            api.Accept = true;
            Submit(" " + key + " ");
            require(app.HasStoredCurseForgeKey && app.CurseForgeKey == key && clear.IsEnabled, "valid candidate not saved");
            api.Accept = false;
            Submit(Guid.NewGuid().ToString("N"));
            require(app.CurseForgeKey == key, "rejected replacement changed the active key");
            app.Save();
            require(folder.GetFiles().All(file => File.ReadAllBytes(file.FullName).AsSpan().IndexOf(Encoding.UTF8.GetBytes(key)) < 0),
                "plaintext credential in launcher data");
            using var next = new DesktopContext(owner, folder.FullName, settings);
            next.LoadCatalogKeysAsync().GetAwaiter().GetResult();
            require(next.CurseForgeKey == key, "encrypted key did not survive restart");
            next.ClearCurseForgeKeyAsync().GetAwaiter().GetResult();
            next.LoadCatalogKeysAsync().GetAwaiter().GetResult();
            require(!next.HasStoredCurseForgeKey && next.CurseForgeKey == "" &&
                !File.Exists(Path.Combine(folder.FullName, "vault-catalog-curseforge.bin")), "clear left persisted data");
            input.Text = key;
            host.Content = null;
            Tick();
            require(string.IsNullOrEmpty(input.Text), "unsaved key retained after navigation");
        }
        finally
        {
            host.Close();
            owner.Close();
            folder.Delete(true);
        }
    }
}
