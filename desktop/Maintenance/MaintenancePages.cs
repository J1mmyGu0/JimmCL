using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace JimmCL.Desktop.Maintenance;

public sealed partial class MaintenancePages(DesktopContext context)
{
    private string T(string zh, string en, string tw) => context.T(zh, en, tw);

    private static TextBlock Label(string text, double size = 14, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel Column(params Control[] children)
    {
        var column = new StackPanel { Spacing = 9 };
        foreach (var child in children) column.Children.Add(child);
        return column;
    }

    private static WrapPanel Row(params Control[] children)
    {
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static Border Card(string title, params Control[] children)
    {
        return new Border
        {
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 88, 140, 200)),
            Child = Column(Label(title, 17, true), Column(children))
        };
    }

    private static ScrollViewer Page(Control content) => new()
    {
        Content = content,
        Padding = new Thickness(0, 0, 10, 12)
    };

    private TextBox Input(string hint, double width = double.NaN, string value = "") => new()
    {
        PlaceholderText = hint,
        Text = value,
        Width = width,
        Margin = new Thickness(0, 0, 6, 6)
    };

    private Button ActionButton(string title, Func<Task> action, Action<string> report, List<Button> group)
    {
        var button = new Button
        {
            Content = title,
            Margin = new Thickness(0, 0, 6, 6),
            MinHeight = 34
        };
        button.Click += async (_, _) =>
        {
            foreach (var item in group) item.IsEnabled = false;
            try
            {
                await action();
            }
            catch (MaintenanceException ex)
            {
                report(ex.Resolve(context));
            }
            catch (Exception ex)
            {
                report(ex.Message);
            }
            finally
            {
                foreach (var item in group) item.IsEnabled = true;
            }
        };
        group.Add(button);
        return button;
    }

    private Button SimpleButton(string title, Action action)
    {
        var button = new Button
        {
            Content = title,
            Margin = new Thickness(0, 0, 6, 6),
            MinHeight = 34
        };
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception ex) { context.Status(ex.Message); }
        };
        return button;
    }

    public Control Migration()
    {
        var buttons = new List<Button>();
        var importStatus = Label("");
        var backupStatus = Label("");
        var portableStatus = Label("");

        void ImportReport(string message)
        {
            importStatus.Text = message;
            context.Status(FirstLine(message));
        }
        void BackupReport(string message)
        {
            backupStatus.Text = message;
            context.Status(FirstLine(message));
        }
        void PortableReport(string message)
        {
            portableStatus.Text = message;
            context.Status(FirstLine(message));
        }

        var sourceBox = Input(
            T("旧版 PCL 或 JimmCL 数据文件夹", "Legacy PCL or JimmCL data folder", "舊版 PCL 或 JimmCL 資料夾"),
            360, LegacyMigration.DefaultSource(context));
        sourceBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        sourceBox.Width = double.NaN;
        var preserve = new CheckBox
        {
            Content = T("保留当前 JimmCL 设置（只补充默认值，已有媒体文件不覆盖）",
                "Preserve current JimmCL settings (fill defaults only; keep existing media)",
                "保留目前 JimmCL 設定（只補充預設值，既有媒體檔案不覆蓋）"),
            IsChecked = true
        };
        var importNote = Label(T(
            "会读取旧版界面偏好、字体、主题、内存、Java 路径、游戏目录和图片/音乐媒体。账号、令牌、密码、同意记录、命令和其他任意文件不会导入；旧版目录保持原样，不会移动或修改其中任何文件。",
            "Reads legacy interface preferences, fonts, theme, memory, Java path, game folder and picture/music media. Accounts, tokens, passwords, consent records, commands and arbitrary files are never imported. The legacy folder is left unchanged.",
            "會讀取舊版介面偏好、字型、主題、記憶體、Java 路徑、遊戲目錄和圖片/音樂媒體。帳號、權杖、密碼、同意記錄、命令和其他任意檔案不會匯入；舊版目錄保持原樣，不會移動或修改其中任何檔案。"), 13);
        importNote.Opacity = 0.85;

        async Task PreviewImport()
        {
            string source = sourceBox.Text ?? "";
            var plan = await Task.Run(() => LegacyMigration.Scan(source, context));
            var changes = LegacyMigration.ApplyPreferences(context, plan.Preferences, preserve.IsChecked == true, apply: false);
            var copy = LegacyMigration.ApplyCopies(plan, preview: true);
            ImportReport(BuildImportSummary(plan, changes, copy, preview: true));
        }

        async Task RunImport()
        {
            string source = sourceBox.Text ?? "";
            var plan = await Task.Run(() => LegacyMigration.Scan(source, context));
            bool keep = preserve.IsChecked == true;
            var previewChanges = LegacyMigration.ApplyPreferences(context, plan.Preferences, keep, apply: false);
            var previewCopy = LegacyMigration.ApplyCopies(plan, preview: true);
            string question = T("确认导入以下旧版数据？原有文件会保留，账号、令牌、同意记录和命令不会被导入，旧版目录不会被修改。",
                "Import the following legacy data? Existing files are preserved, accounts, tokens, consent records and commands are excluded, and the legacy folder is not modified.",
                "確認匯入以下舊版資料？原有檔案會保留，帳號、權杖、同意記錄和命令不會被匯入，舊版目錄不會被修改。");
            string details = BuildImportSummary(plan, previewChanges, previewCopy, preview: true);
            if (!await context.ConfirmAsync(question + "\n" + plan.Source + "\n→ " + plan.Data + "\n" + details))
                return;
            var copy = await Task.Run(() => LegacyMigration.ApplyCopies(plan, preview: false));
            var changes = LegacyMigration.ApplyPreferences(context, plan.Preferences, keep, apply: true);
            if (copy.Copied > 0 && plan.Preferences.Background is { } background &&
                changes.Applied.Contains("Background") && string.IsNullOrWhiteSpace(context.Settings.Background))
            {
                context.Settings.Background = background;
                changes.SaveNeeded = true;
            }
            context.Save();
            string summary = BuildImportSummary(plan, changes, copy, preview: false);
            ImportReport(summary);
            context.Refresh();
        }

        async Task ChooseSource()
        {
            if (await context.ChooseFolderAsync() is { } folder)
            {
                sourceBox.Text = folder;
                ImportReport(T("已选择旧版数据文件夹，可先预览再导入。",
                    "Legacy data folder selected. Preview before importing.",
                    "已選擇舊版資料夾，可先預覽再匯入。"));
            }
        }

        async Task CreateBackup()
        {
            if (await context.ChooseFolderAsync() is not { } folder) return;
            var result = await Task.Run(() => BackupPacks.CreateBackup(context, folder));
            BackupReport(T(
                $"已创建备份：{result.Path}（{result.Files} 个文件，{FormatSize(result.Bytes)}）",
                $"Backup created: {result.Path} ({result.Files} files, {FormatSize(result.Bytes)})",
                $"已建立備份：{result.Path}（{result.Files} 個檔案，{FormatSize(result.Bytes)}）"));
        }

        async Task RestoreBackup()
        {
            if (await context.ChooseFileAsync() is not { } file) return;
            var plan = await Task.Run(() => BackupPacks.Inspect(context, file));
            string kind = plan.Kind == "portable"
                ? T("便携包", "Portable pack", "可攜包")
                : T("备份", "Backup", "備份");
            string details = T(
                $"类型：{kind}；将恢复 {plan.Entries.Count} 个文件，共 {FormatSize(plan.TotalBytes)}。程序文件不会被恢复或覆盖。",
                $"Type: {kind}; {plan.Entries.Count} files ({FormatSize(plan.TotalBytes)}) will be restored. Executables are never restored or overwritten.",
                $"類型：{kind}；將還原 {plan.Entries.Count} 個檔案，共 {FormatSize(plan.TotalBytes)}。程式檔案不會被還原或覆蓋。");
            string question = T("确认恢复此备份？备份中的安全偏好与媒体会写入 JimmCL 数据目录，同名文件会被更新。",
                "Restore this backup? Safe preferences and media will be written to the JimmCL data folder and existing files with the same name will be updated.",
                "確認還原此備份？備份中的安全偏好與媒體會寫入 JimmCL 資料目錄，同名檔案會被更新。");
            if (!await context.ConfirmAsync(question + "\n" + plan.Archive + "\n" + details)) return;
            var result = await Task.Run(() => BackupPacks.Restore(context, plan));
            string summary = T(
                $"已恢复备份：{result.Restored} 个文件（{FormatSize(result.Bytes)}）。",
                $"Backup restored: {result.Restored} files ({FormatSize(result.Bytes)}).",
                $"已還原備份：{result.Restored} 個檔案（{FormatSize(result.Bytes)}）。");
            if (result.SettingsRestored)
                summary += "\n" + T("设置已恢复并保存。", "Settings restored and saved.", "設定已還原並儲存。");
            BackupReport(summary);
            context.Refresh();
        }

        async Task CreatePortable()
        {
            if (await context.ChooseFolderAsync() is not { } folder) return;
            var result = await Task.Run(() => BackupPacks.CreatePortablePack(context, folder));
            PortableReport(T(
                $"已生成便携包 {result.Path}（{FormatSize(result.Bytes)}）。解压后从 Launcher 文件夹启动 JimmCL。",
                $"Portable pack saved to {result.Path} ({FormatSize(result.Bytes)}). Extract it and start JimmCL from the Launcher folder.",
                $"已產生可攜包 {result.Path}（{FormatSize(result.Bytes)}）。解壓縮後從 Launcher 資料夾啟動 JimmCL。"));
        }

        var importCard = Card(
            T("从 PCL / 旧版 JimmCL 导入", "Import from PCL or legacy JimmCL", "從 PCL / 舊版 JimmCL 匯入"),
            Label(T("安全导入旧版用户偏好与媒体。", "Safely import legacy user preferences and media.",
                "安全匯入舊版用戶偏好與媒體。"), 13),
            sourceBox,
            Row(ActionButton(T("选择文件夹", "Choose folder", "選擇資料夾"), ChooseSource, ImportReport, buttons),
                ActionButton(T("预览导入", "Preview import", "預覽匯入"), PreviewImport, ImportReport, buttons),
                ActionButton(T("开始导入", "Import", "開始匯入"), RunImport, ImportReport, buttons)),
            preserve,
            importNote,
            importStatus);

        var backupCard = Card(
            T("备份与恢复", "Backup and restore", "備份與還原"),
            Label(T("备份偏好、图片、音乐和自定义帮助。选择便携包恢复时，只导入可迁移的偏好和媒体。",
                "Back up preferences, pictures, music and custom help. Restoring a portable pack imports only transferable preferences and media.",
                "備份偏好、圖片、音樂和自訂說明。選取可攜包還原時，只匯入可移轉的偏好和媒體。"), 13),
            Row(ActionButton(T("创建备份", "Create backup", "建立備份"), CreateBackup, BackupReport, buttons),
                ActionButton(T("恢复备份", "Restore backup", "還原備份"), RestoreBackup, BackupReport, buttons)),
            backupStatus);

        var portableCard = Card(
            T("便携包", "Portable pack", "可攜包"),
            Label(T("打包当前系统和处理器架构的完整 JimmCL、运行库、偏好、图片和音乐。换电脑后可在「备份与恢复」中选择原 ZIP 导入数据。",
                "Include JimmCL and its runtime for this operating system and processor, plus preferences, pictures and music. On another computer, choose the ZIP in Backup and restore to import your data.",
                "打包目前系統和處理器架構的完整 JimmCL、執行階段、偏好、圖片和音樂。換電腦後可在「備份與還原」選取原 ZIP 匯入資料。"), 13),
            Row(ActionButton(T("生成便携包", "Create portable pack", "產生可攜包"), CreatePortable, PortableReport, buttons)),
            portableStatus);

        var header = Column(
            Label(T("数据迁移与备份", "Data migration and backups", "資料遷移與備份"), 22, true),
            Label(T("导入旧版数据、备份用户内容，或生成仅包含当前 JimmCL 的便携包。",
                "Import legacy data, back up user content, or create a portable JimmCL package.",
                "匯入舊版資料、備份用戶內容，或產生僅包含目前 JimmCL 的可攜包。"), 13));

        return Page(Column(header, importCard, backupCard, portableCard));
    }

    private string BuildImportSummary(ImportPlan plan, PreferenceChanges changes, CopyResult copy, bool preview)
    {
        var builder = new StringBuilder();
        string head = preview
            ? T($"可导入：{changes.Applied.Count} 项偏好；复制 {copy.Copied} 个文件；保留已有 {copy.Preserved} 个；跳过 {copy.Rejected} 个。",
                $"Preview: {changes.Applied.Count} preferences; {copy.Copied} files to copy; {copy.Preserved} preserved; {copy.Rejected} skipped.",
                $"可匯入：{changes.Applied.Count} 項偏好；複製 {copy.Copied} 個檔案；保留既有 {copy.Preserved} 個；略過 {copy.Rejected} 個。")
            : T($"已导入：{changes.Applied.Count} 项偏好；复制 {copy.Copied} 个文件；保留已有 {copy.Preserved} 个；跳过 {copy.Rejected} 个。",
                $"Imported: {changes.Applied.Count} preferences; {copy.Copied} files copied; {copy.Preserved} preserved; {copy.Rejected} skipped.",
                $"已匯入：{changes.Applied.Count} 項偏好；複製 {copy.Copied} 個檔案；保留既有 {copy.Preserved} 個；略過 {copy.Rejected} 個。");
        builder.Append(head);
        var applied = changes.Applied.Distinct().Select(PreferenceName).ToArray();
        if (applied.Length > 0)
        {
            builder.Append('\n').Append(preview
                ? T("将应用设置：", "Settings to apply: ", "將套用設定：")
                : T("已应用设置：", "Applied settings: ", "已套用設定："));
            builder.Append(string.Join(T("、", ", ", "、"), applied));
        }
        var preserved = changes.Preserved.Distinct().Select(PreferenceName).ToArray();
        if (preserved.Length > 0)
        {
            builder.Append('\n').Append(T("保留当前设置：", "Preserved current settings: ", "保留目前設定："));
            builder.Append(string.Join(T("、", ", ", "、"), preserved));
        }
        if (plan.Copies.Count > 0)
        {
            builder.Append('\n').Append(T("文件：", "Files: ", "檔案："));
            builder.Append(string.Join(", ", plan.Copies.Take(8).Select(item => item.Relative)));
            if (plan.Copies.Count > 8) builder.Append(", … +").Append(plan.Copies.Count - 8);
        }
        if (plan.Preferences.Notes.Contains("themeFallback"))
            builder.Append('\n').Append(T("旧主题不受支持，已回退为星蓝主题（42）。",
                "The legacy theme is unsupported and falls back to Star Blue (42).",
                "舊主題不受支援，已回退為星藍主題（42）。"));
        if (plan.PreferenceKeys.Any(k => k == "__RootCandidate"))
            builder.Append('\n').Append(T("检测到旧版游戏目录路径；不会移动或修改其中的游戏文件。",
                "A legacy game folder path was detected; game files are never moved or modified.",
                "偵測到舊版遊戲目錄路徑；不會移動或修改其中的遊戲檔案。"));
        if (copy.Errors.Count > 0)
            builder.Append('\n').Append(string.Join('\n', copy.Errors.Take(4)));
        builder.Append('\n').Append(T("账号、令牌、密码、同意记录和命令不会导入，旧版数据保持不变。",
            "Accounts, tokens, passwords, consent records and commands are excluded; the legacy data is unchanged.",
            "帳號、權杖、密碼、同意記錄和命令不會匯入，舊版資料保持不變。"));
        if (!preview)
            builder.Append('\n').Append(T("已应用到当前配置；部分界面更改可能需要重新打开页面。",
                "Applied to the current configuration; some interface changes may require reopening a page.",
                "已套用到目前設定；部分介面變更可能需要重新開啟頁面。"));
        return builder.ToString();
    }

    private string PreferenceName(string key) => key switch
    {
        "Language" => T("界面语言", "Language", "介面語言"),
        "Region" => T("区域格式", "Region", "區域格式"),
        "Font" => T("全局字体", "Global font", "全域字型"),
        "MotdFont" => T("MOTD 字体", "MOTD font", "MOTD 字型"),
        "Theme" => T("主题", "Theme", "主題"),
        "MemoryMb" => T("内存", "Memory", "記憶體"),
        "Isolate" => T("版本隔离", "Instance isolation", "版本隔離"),
        "Root" => T("游戏目录", "Game folder", "遊戲目錄"),
        "JavaPath" => T("Java 路径", "Java path", "Java 路徑"),
        "Background" => T("背景图片", "Background", "背景圖片"),
        _ => key
    };

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024L * 1024) return (bytes / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        return (bytes / 1024d / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
    }

    private static string FirstLine(string message)
    {
        int end = message.IndexOfAny(['\r', '\n']);
        return end >= 0 ? message[..end] : message;
    }

    public Control Help()
    {
        var catalog = HelpCatalog.Load(context);

        var listPanel = new StackPanel { Spacing = 8 };
        var detailPanel = new StackPanel { Spacing = 10 };
        var content = new ContentControl
        {
            Content = listPanel,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        var search = Input(T("搜索教程、关键词或分类", "Search tutorials, keywords or categories",
            "搜尋教學、關鍵字或分類"), double.NaN);
        search.HorizontalAlignment = HorizontalAlignment.Stretch;
        var summary = Label("");
        var notice = Label("", 12);
        notice.Opacity = 0.85;
        if (!catalog.BundledArchiveAvailable)
            notice.Text = T("内置帮助包（Help.zip）不可用，已显示本地指南、参考与自定义帮助。",
                "The built-in Help.zip is unavailable; local guides, references and custom help are shown.",
                "內建說明包（Help.zip）無法使用，已顯示本機指南、參考與自訂說明。");
        else if (catalog.Warnings > 0)
            notice.Text = T($"部分帮助文件无法读取，已跳过 {catalog.Warnings} 项。",
                $"{catalog.Warnings} help files could not be read and were skipped.",
                $"部分說明檔案無法讀取，已略過 {catalog.Warnings} 項。");

        int limit = 60;
        const int pageSize = 60;

        void Report(string message)
        {
            notice.Text = message;
            context.Status(message);
        }

        void ShowList()
        {
            RenderList(false);
            content.Content = listPanel;
        }

        void OpenDetail(HelpItem entry)
        {
            detailPanel.Children.Clear();
            var body = new StackPanel { Spacing = 10 };
            var back = SimpleButton(T("返回帮助列表", "Back to help", "返回說明列表"), ShowList);
            body.Children.Add(back);
            body.Children.Add(Label(entry.Title, 21, true));
            if (!string.IsNullOrWhiteSpace(entry.Description))
                body.Children.Add(Label(entry.Description, 13));
            string badge = entry.IsReference
                ? T("本地英文参考（非外部网页）", "Local English reference (not a website)", "本機英文參考（非外部網頁）")
                : entry.BuiltIn
                    ? T("内置帮助", "Built-in help", "內建說明")
                    : T("用户自定义帮助", "User help", "用戶自訂說明");
            var badgeLabel = Label(badge, 12);
            badgeLabel.Opacity = 0.75;
            body.Children.Add(badgeLabel);
            if (entry.IsEvent)
            {
                body.Children.Add(Label(T("这是一个快捷操作条目。点击下方按钮执行安全操作。",
                    "This is a shortcut entry. Use the button below to perform its safe action.",
                    "這是一個快捷操作項目。點擊下方按鈕執行安全操作。"), 13));
                if (entry.EventType == "打开网页" && !string.IsNullOrWhiteSpace(entry.EventData))
                {
                    var urlButton = new Button
                    {
                        Content = T("打开链接", "Open link", "開啟連結"),
                        MinHeight = 34,
                        HorizontalAlignment = HorizontalAlignment.Left
                    };
                    string url = entry.EventData;
                    urlButton.Click += (_, _) => OpenWeb(url);
                    body.Children.Add(urlButton);
                }
                else
                {
                    body.Children.Add(Label(UnavailableActionText(), 13));
                }
            }
            else
            {
                body.Children.Add(HelpRenderer.Render(entry, catalog, context, OpenDetail, Report));
            }
            detailPanel.Children.Add(body);
            content.Content = detailPanel;
        }

        void OpenWeb(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string url = raw.Trim().Replace('\\', '/');
            if (catalog.TryGetReference(url, out var reference))
            {
                OpenDetail(reference);
                return;
            }
            string resolved = catalog.ResolveUrl(url);
            if (!Uri.TryCreate(resolved, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrWhiteSpace(uri.Host))
            {
                Report(T("帮助中的链接无效。", "The help link is invalid.", "說明中的連結無效。"));
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception)
            {
                Report(T("无法打开网页。", "Could not open the website.", "無法開啟網頁。"));
            }
        }

        void OpenHelpTarget(string target, int depth)
        {
            if (depth > 4) return;
            target = target.Trim();
            if (target.Length == 0) return;
            if (catalog.TryGetReference(target, out var reference))
            {
                OpenDetail(reference);
                return;
            }
            if (catalog.FindByPath(target) is { } found)
            {
                if (found.IsEvent) Activate(found, depth + 1);
                else OpenDetail(found);
                return;
            }
            Report(T("未找到帮助条目。", "The help entry was not found.", "找不到說明項目。"));
        }

        void Activate(HelpItem entry, int depth = 0)
        {
            if (!entry.IsEvent)
            {
                OpenDetail(entry);
                return;
            }
            switch (entry.EventType)
            {
                case "打开网页":
                    OpenWeb(entry.EventData);
                    break;
                case "打开帮助":
                    OpenHelpTarget(entry.EventData.Split('|', 2)[0], depth);
                    break;
                case "复制文本":
                    _ = CopyTextAsync(entry.EventData, content);
                    break;
                default:
                    Report(UnavailableActionText());
                    break;
            }
        }

        async Task CopyTextAsync(string text, Control anchor)
        {
            try
            {
                if (TopLevel.GetTopLevel(anchor)?.Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(text);
                    Report(T("已复制文本。", "Text copied.", "已複製文字。"));
                }
            }
            catch (Exception)
            {
                Report(T("无法复制文本。", "Could not copy text.", "無法複製文字。"));
            }
        }

        void RenderList(bool resetLimit)
        {
            if (resetLimit) limit = pageSize;
            string query = search.Text?.Trim() ?? "";
            string[] terms = query.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var filtered = catalog.Items.Where(item =>
            {
                if (terms.Length > 0 && !item.ShowInSearch) return false;
                if (terms.Length == 0) return true;
                string blob = item.SearchBlob;
                return terms.All(term => blob.Contains(term, StringComparison.OrdinalIgnoreCase));
            }).ToList();
            listPanel.Children.Clear();
            string other = T("其他", "Other", "其他");
            string guide = T("指南", "Guides", "指南");
            summary.Text = terms.Length > 0
                ? T($"找到 {filtered.Count} 个教程", $"{filtered.Count} tutorials found", $"找到 {filtered.Count} 個教學")
                : T($"共 {catalog.Items.Count} 个教程（内置 {catalog.BuiltInCount}，自定义 {catalog.UserCount}）",
                    $"{catalog.Items.Count} tutorials ({catalog.BuiltInCount} built-in, {catalog.UserCount} custom)",
                    $"共 {catalog.Items.Count} 個教學（內建 {catalog.BuiltInCount}，自訂 {catalog.UserCount}）");
            if (filtered.Count == 0)
            {
                listPanel.Children.Add(Label(T("没有找到匹配的教程，请尝试其他关键词。",
                    "No matching tutorials. Try another keyword.", "找不到符合的教學，請嘗試其他關鍵字。")));
                return;
            }
            var groups = filtered
                .GroupBy(item => item.Types.FirstOrDefault() ?? other)
                .Select(group => new
                {
                    Category = group.Key,
                    Items = group.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).ToList()
                })
                .OrderBy(group => group.Category.Equals(guide, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(group => group.Category, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            int shown = 0;
            bool more = false;
            foreach (var group in groups)
            {
                if (shown >= limit)
                {
                    more = true;
                    break;
                }
                listPanel.Children.Add(Label(group.Category, 16, true));
                foreach (var entry in group.Items)
                {
                    if (shown >= limit)
                    {
                        more = true;
                        break;
                    }
                    var text = new StackPanel { Spacing = 3 };
                    text.Children.Add(Label(entry.Title, 15, true));
                    if (!string.IsNullOrWhiteSpace(entry.Description))
                        text.Children.Add(Label(entry.Description, 12));
                    if (entry.IsEvent && entry.EventType.Length > 0)
                    {
                        var kind = Label(
                            entry.EventType == "打开网页" ? T("网页链接", "Web link", "網頁連結") :
                            entry.EventType == "打开帮助" ? T("帮助条目", "Help entry", "說明項目") :
                            entry.EventType == "复制文本" ? T("复制文本", "Copy text", "複製文字") :
                            T("快捷操作", "Shortcut", "快捷操作"), 11);
                        kind.Opacity = 0.7;
                        text.Children.Add(kind);
                    }
                    var button = new Button
                    {
                        Content = text,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(12, 9),
                        Margin = new Thickness(0, 0, 0, 2)
                    };
                    var captured = entry;
                    button.Click += (_, _) => Activate(captured);
                    listPanel.Children.Add(button);
                    shown++;
                }
            }
            if (more)
            {
                var moreButton = new Button
                {
                    Content = T("显示更多", "Show more", "顯示更多"),
                    MinHeight = 34,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                moreButton.Click += (_, _) =>
                {
                    limit += pageSize;
                    RenderList(false);
                };
                listPanel.Children.Add(moreButton);
            }
        }

        search.TextChanged += (_, _) =>
        {
            RenderList(true);
            content.Content = listPanel;
        };
        var header = Column(
            Label(T("帮助", "Help", "說明"), 22, true),
            Label(T("浏览内置教程和自定义帮助，支持按标题、关键词和分类搜索。",
                "Browse built-in tutorials and custom help. Search by title, keyword or category.",
                "瀏覽內建教學和自訂說明，支援依標題、關鍵字和分類搜尋。"), 13),
            Row(search, SimpleButton(T("刷新", "Refresh", "重新整理"), () =>
            {
                context.Status(T("正在刷新帮助……", "Refreshing help…", "正在重新整理說明……"));
                context.Refresh();
            })),
            summary,
            notice);
        RenderList(true);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(header, 0);
        grid.Children.Add(header);
        var scroll = new ScrollViewer
        {
            Content = content,
            Padding = new Thickness(0, 0, 10, 12)
        };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);
        return grid;
    }

    private string UnavailableActionText() => T("此操作在桌面版帮助中不可用。",
        "This action is unavailable in desktop help.", "此操作在桌面版說明中不可用。");
}
