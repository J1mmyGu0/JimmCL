using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Maintenance;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Shown on the instance export page. The same card doubles as the manual
    // backup/rollback center; automatic backup and crash detection happen on launch.
    internal Control BuildInstanceBackupCard(string id, string instanceDir)
    {
        var contents = new StackPanel { Spacing = 8 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = .75 };
        var actions = new WrapPanel();
        contents.Children.Add(new TextBlock { Text = T("存档与配置备份", "Saves & config backup", "存檔與設定備份"), FontSize = 16, FontWeight = FontWeight.SemiBold });
        contents.Children.Add(status);
        contents.Children.Add(actions);

        Button Make(string text, Func<Task> action)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 6), MinHeight = 32, Padding = new Thickness(14, 5) };
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try { await action(); }
                catch (Exception ex) { Report(ex.Message, HintKind.Red); }
                finally { button.IsEnabled = true; Refresh(); }
            };
            actions.Children.Add(button);
            return button;
        }

        async Task<bool> Confirm(string message, string title, string ok) => await ctx.ConfirmAsync(message, title, ok);

        async Task BackupNow()
        {
            InstanceBackupInfo? info = null;
            await Run(async ct => { info = await Task.Run(() => InstanceBackups.CreateBackup(ctx, id, instanceDir, false, ct), ct); });
            if (info == null) Report(T("没有找到可备份的存档或配置。", "No saves or config were found to back up.", "找不到可備份的存檔或設定。"), HintKind.Red);
            else Report(T("备份完成：", "Backup saved: ", "備份完成：") + Path.GetFileName(info.Archive), HintKind.Green);
        }

        async Task Restore(InstanceBackupInfo backup, string title)
        {
            long restored = -1;
            await Run(async ct => { restored = await Task.Run(() => InstanceBackups.RestoreAsync(ctx, id, instanceDir, backup, ct), ct); });
            if (restored >= 0)
            {
                InstanceBackups.DismissCrash(ctx, id);
                Report(T($"已回滚 {restored} 个文件", $"Restored {restored} files", $"已還原 {restored} 個檔案"), HintKind.Green);
            }
        }

        async Task RestoreLatest()
        {
            if (InstanceBackups.Latest(ctx, id) is not { } latest)
            {
                Report(T("还没有可用备份。", "No backups yet.", "還沒有可用備份。"), HintKind.Red);
                return;
            }
            if (!await Confirm(T("将用备份覆盖当前 saves、config 和 options 文件，并先自动保存当前状态。",
                    "This will overwrite current saves, config and options files after saving a safety snapshot.",
                    "將用備份覆蓋目前 saves、config 與 options 檔案，並先自動儲存目前狀態。") +
                "\n" + Path.GetFileName(latest.Archive), T("回滚备份", "Restore backup", "還原備份"), T("回滚", "Restore", "還原"))) return;
            await Restore(latest, T("回滚备份", "Restore backup", "還原備份"));
        }

        async Task RestoreCrash(InstanceBackupInfo crash)
        {
            if (!await Confirm(T("将用崩溃前的自动备份覆盖当前存档与配置，并先保存当前状态？",
                    "Overwrite current saves and config with the pre-crash backup after saving a safety snapshot?",
                    "將用崩潰前的自動備份覆蓋目前存檔與設定，並先儲存目前狀態？"),
                T("崩溃恢复", "Crash recovery", "崩潰復原"), T("回滚", "Roll back", "還原"))) return;
            await Restore(crash, T("崩溃恢复", "Crash recovery", "崩潰復原"));
        }

        void Refresh()
        {
            actions.Children.Clear();
            var crash = InstanceBackups.PendingCrash(ctx, id, instanceDir);
            if (crash != null)
            {
                status.Text = T("检测到上次游戏异常退出，可一键回滚到启动前备份。", "Previous game session ended abnormally. You can roll back to the pre-launch backup.",
                    "偵測到上次遊戲異常結束，可一鍵還原到啟動前備份。");
                status.Foreground = new SolidColorBrush(Color.Parse("#D9534F"));
                Make(T("一键回滚到崩溃前备份", "Roll back to pre-crash backup", "一鍵還原到崩潰前備份"), () => RestoreCrash(crash));
            }
            else
            {
                status.Foreground = null;
                var latest = InstanceBackups.Latest(ctx, id);
                status.Text = latest == null
                    ? T("启动游戏前会自动备份 saves、config 和 options 文件（最多保留 5 份）。",
                        "Saves, config and options are backed up automatically before launch (latest 5 kept).",
                        "啟動遊戲前會自動備份 saves、config 與 options（最多保留 5 份）。")
                    : T("启动游戏前会自动备份；最近备份：", "Automatic backup before launch; latest: ", "啟動遊戲前會自動備份；最近備份：") +
                        latest.Created.ToString("yyyy-MM-dd HH:mm:ss") + (latest.Automatic ? T("（自动）", " (auto)", "（自動）") : T("（手动）", " (manual)", "（手動）"));
            }
            Make(T("立即备份", "Back up now", "立即備份"), BackupNow);
            Make(T("回滚到最近备份", "Restore latest backup", "還原最近備份"), RestoreLatest);
        }
        Refresh();
        return D.Card(contents, new Thickness(22, 16, 22, 16));
    }
}