using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class ConfigStorageUiChecks
{
    public static void Run(Action<bool, string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-config-ui-");
        MainWindow? window = null;
        try
        {
            File.WriteAllBytes(Path.Combine(root.FullName, "launcher-consent.v1"), [1]);
            var settings = new DesktopSettings
            {
                Language = "zh-CN", Theme = 42, UpdateMode = 2, Animations = false,
                ShowStartupLogo = false, Root = Path.Combine(root.FullName, "game"),
            };
            window = new MainWindow(root.FullName, settings, storageMode: ConfigStorageMode.User,
                storageModeLocked: true) { Width = 1000, Height = 700 };
            window.Show();
            void Pump()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            for (int i = 0; i < 12; i++) { Pump(); Thread.Sleep(4); }
            window.OpenPage("system");
            ComboBox? storage = null;
            var timer = Stopwatch.StartNew();
            while (storage == null && timer.ElapsedMilliseconds < 4000)
            {
                Pump();
                storage = window.GetVisualDescendants().OfType<ComboBox>()
                    .FirstOrDefault(box => box.Name == "ComboStorageMode");
                if (storage == null) Thread.Sleep(5);
            }
            require(storage != null, "Settings → Other must expose the config directory selector");
            require(storage!.ItemCount == 3 && storage.SelectedIndex == 1,
                "the config directory selector must list three modes and select current-user mode by default");
            require(!storage.IsEnabled,
                "an explicit --data-dir/isolation session must lock the storage-location selector");
            require(storage.Items[0]?.ToString() == "可执行文件旁（便携）" &&
                storage.Items[1]?.ToString() == "当前用户共享" &&
                storage.Items[2]?.ToString() == "本机所有用户共享",
                "the three config directory choices must be clearly labelled");
        }
        finally
        {
            window?.Close();
            try { root.Delete(true); } catch (IOException) { }
        }
    }
}
