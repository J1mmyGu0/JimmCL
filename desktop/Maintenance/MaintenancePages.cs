using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace JimmCL.Desktop.Maintenance;

public sealed partial class MaintenancePages(DesktopContext context)
{
    private string T(string zh, string en, string tw) => context.T(zh, en, tw);

    private static TextBlock Label(string text, double size = 13, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static WrapPanel Row(params Control[] children)
    {
        var row = new WrapPanel();
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static MyCard CardShell(Control content) => new()
    {
        Padding = new Thickness(15),
        Margin = new Thickness(0, 0, 0, 15),
        Child = content
    };

    private static MyCard Card(string title, params Control[] children)
    {
        var content = new StackPanel { Spacing = 8 };
        if (!string.IsNullOrWhiteSpace(title))
            content.Children.Add(Label(title, 14, true));
        foreach (var child in children) content.Children.Add(child);
        return CardShell(content);
    }

    private static ScrollViewer Page(Control content) => new()
    {
        Content = new Border
        {
            Padding = new Thickness(25, 25, 25, 10),
            Child = content
        },
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    private TextBox Input(string hint, double width = double.NaN, string value = "") => new()
    {
        PlaceholderText = hint,
        Text = value,
        Width = width
    };

    private Button ActionButton(string title, Func<Task> action, Action<string> report, List<Button> group)
    {
        var button = new Button
        {
            Content = title,
            Margin = new Thickness(0, 0, 10, 8),
            MinHeight = 35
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
            Margin = new Thickness(0, 0, 10, 8),
            MinHeight = 35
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
        importStatus.IsVisible = false;
        backupStatus.IsVisible = false;
        portableStatus.IsVisible = false;

        void ImportReport(string message)
        {
            importStatus.Text = message;
            importStatus.IsVisible = true;
            context.Status(FirstLine(message));
        }
        void BackupReport(string message)
        {
            backupStatus.Text = message;
            backupStatus.IsVisible = true;
            context.Status(FirstLine(message));
        }
        void PortableReport(string message)
        {
            portableStatus.Text = message;
            portableStatus.IsVisible = true;
            context.Status(FirstLine(message));
        }

        var sourceBox = Input(
            T("旧版 PCL 或 JimmCL 数据文件夹", "Legacy PCL or JimmCL data folder", "舊版 PCL 或 JimmCL 資料夾"),
            360, LegacyMigration.DefaultSource(context));
        sourceBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        sourceBox.Width = double.NaN;
        var preserve = new CheckBox
        {
            Content = Label(T("保留当前 JimmCL 设置（只补充默认值，已有媒体文件不覆盖）",
                "Preserve current JimmCL settings (fill defaults only; keep existing media)",
                "保留目前 JimmCL 設定（只補充預設值，既有媒體檔案不覆蓋）"), 13),
            IsChecked = true,
            Margin = new Thickness(0, 4, 0, 0)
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
            T("从 PCL 导入", "Import from PCL", "從 PCL 匯入"),
            Label(T("导入 PCL 的外观、媒体和游戏文件夹路径，保留 JimmCL 已有设置。账号和登录令牌不会导入。",
                "Import appearance, media and game folder paths from PCL. Existing JimmCL settings are preserved. Accounts and sign-in tokens are excluded.",
                "匯入 PCL 的外觀、媒體和遊戲資料夾路徑，保留 JimmCL 既有設定。帳號和登入權杖不會匯入。"), 13),
            sourceBox,
            preserve,
            Row(ActionButton(T("选择文件夹", "Browse", "選擇資料夾"), ChooseSource, ImportReport, buttons),
                ActionButton(T("预览迁移", "Preview import", "預覽遷移"), PreviewImport, ImportReport, buttons),
                ActionButton(T("开始迁移", "Import", "開始遷移"), RunImport, ImportReport, buttons)),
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

        var cards = new StackPanel();
        cards.Children.Add(importCard);
        cards.Children.Add(backupCard);
        cards.Children.Add(portableCard);
        return Page(cards);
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

        var listPanel = new StackPanel();
        var detailPanel = new StackPanel();
        var contentStack = new StackPanel();
        var scroll = Page(contentStack);

        var search = Input(T("搜索帮助", "Search help", "搜尋說明"));
        search.HorizontalAlignment = HorizontalAlignment.Stretch;
        search.Margin = new Thickness(0, 0, 0, 15);

        var searchTitle = Label(" ", 14, true);
        var searchBody = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var searchContent = new StackPanel();
        searchContent.Children.Add(searchTitle);
        searchContent.Children.Add(searchBody);
        var searchCard = CardShell(searchContent);
        searchCard.IsVisible = false;

        var notice = Label("", 13);
        notice.Opacity = 0.8;
        notice.Margin = new Thickness(0, 0, 0, 15);
        notice.IsVisible = false;
        if (!catalog.BundledArchiveAvailable)
        {
            notice.Text = T("内置帮助包（Help.zip）不可用，已显示本地指南、参考与自定义帮助。",
                "The built-in Help.zip is unavailable; local guides, references and custom help are shown.",
                "內建說明包（Help.zip）無法使用，已顯示本機指南、參考與自訂說明。");
            notice.IsVisible = true;
        }
        else if (catalog.Warnings > 0)
        {
            notice.Text = T($"部分帮助文件无法读取，已跳过 {catalog.Warnings} 项。",
                $"{catalog.Warnings} help files could not be read and were skipped.",
                $"部分說明檔案無法讀取，已略過 {catalog.Warnings} 項。");
            notice.IsVisible = true;
        }

        string guide = T("指南", "Guides", "指南");
        string other = T("其他", "Other", "其他");
        var expanded = new HashSet<string>(StringComparer.Ordinal) { guide };
        var categories = new List<(string Name, List<HelpItem> Items)>();
        foreach (var item in catalog.Items)
        {
            var types = item.Types.Count > 0 ? item.Types : new List<string> { other };
            foreach (string type in types)
            {
                if (string.IsNullOrWhiteSpace(type)) continue;
                int index = categories.FindIndex(category => category.Name == type);
                if (index < 0) categories.Add((type, new List<HelpItem> { item }));
                else if (!categories[index].Items.Contains(item)) categories[index].Items.Add(item);
            }
        }
        int guideIndex = categories.FindIndex(category => category.Name == guide);
        if (guideIndex > 0)
        {
            var category = categories[guideIndex];
            categories.RemoveAt(guideIndex);
            categories.Insert(0, category);
        }

        void Report(string message)
        {
            notice.Text = message;
            notice.IsVisible = search.IsVisible;
            context.Status(message);
        }

        Button EntryButton(HelpItem entry)
        {
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock
            {
                Text = entry.Title,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(entry.Description))
            {
                text.Children.Add(new TextBlock
                {
                    Text = entry.Description,
                    FontSize = 13,
                    Opacity = 0.72,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            var button = new Button
            {
                Content = text,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 4),
                Margin = new Thickness(0, 2, 0, 0),
                MinHeight = 42,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            button.Click += (_, _) => Activate(entry);
            return button;
        }

        MyCard BuildCategoryCard(string name, List<HelpItem> items)
        {
            var body = new StackPanel { Margin = new Thickness(15,0,15,15) };
            var card = MyCard.Collapsible(name,body,populate: () =>
            {
                foreach (var item in items) body.Children.Add(EntryButton(item));
            });
            card.Expand(expanded.Contains(name));
            card.ExpansionChanged += open =>
            {
                if (open) expanded.Add(name);
                else expanded.Remove(name);
            };
            card.Margin = new Thickness(0,0,0,15);
            return card;
        }

        void ApplySearch()
        {
            string query = search.Text?.Trim() ?? "";
            if (query.Length == 0)
            {
                searchCard.IsVisible = false;
                listPanel.IsVisible = search.IsVisible;
                return;
            }
            listPanel.IsVisible = false;
            searchCard.IsVisible = search.IsVisible;
            string[] terms = query.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var filtered = catalog.Items.Where(item =>
                item.ShowInSearch &&
                terms.All(term => item.SearchBlob.Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();
            searchBody.Children.Clear();
            if (filtered.Count == 0)
            {
                searchTitle.Text = T("无搜索结果", "No results", "沒有搜尋結果");
                searchBody.IsVisible = false;
                return;
            }
            searchTitle.Text = T("搜索结果", "Search results", "搜尋結果");
            searchBody.IsVisible = true;
            foreach (var entry in filtered) searchBody.Children.Add(EntryButton(entry));
        }

        void ShowList()
        {
            detailPanel.IsVisible = false;
            detailPanel.Children.Clear();
            search.IsVisible = true;
            notice.IsVisible = !string.IsNullOrWhiteSpace(notice.Text);
            ApplySearch();
            scroll.Offset = new Vector(0, 0);
        }

        void OpenDetail(HelpItem entry)
        {
            detailPanel.Children.Clear();
            search.IsVisible = false;
            notice.IsVisible = false;
            searchCard.IsVisible = false;
            listPanel.IsVisible = false;
            detailPanel.IsVisible = true;
            var back = SimpleButton(T("返回帮助列表", "Back to help", "返回說明列表"), ShowList);
            back.Margin = new Thickness(0, 0, 0, 15);
            detailPanel.Children.Add(back);
            if (entry.IsEvent)
            {
                var eventBody = new StackPanel { Spacing = 8 };
                eventBody.Children.Add(Label(entry.Title, 14, true));
                if (!string.IsNullOrWhiteSpace(entry.Description))
                    eventBody.Children.Add(Label(entry.Description, 13));
                eventBody.Children.Add(Label(T("这是一个快捷操作条目。点击下方按钮执行安全操作。",
                    "This is a shortcut entry. Use the button below to perform its safe action.",
                    "這是一個快捷操作項目。點擊下方按鈕執行安全操作。"), 13));
                if (entry.EventType == "打开网页" && !string.IsNullOrWhiteSpace(entry.EventData))
                {
                    var urlButton = new Button
                    {
                        Content = T("打开链接", "Open link", "開啟連結"),
                        MinHeight = 35,
                        HorizontalAlignment = HorizontalAlignment.Left
                    };
                    string url = entry.EventData;
                    urlButton.Click += (_, _) => OpenWeb(url);
                    eventBody.Children.Add(urlButton);
                }
                else
                {
                    eventBody.Children.Add(Label(UnavailableActionText(), 13));
                }
                detailPanel.Children.Add(CardShell(eventBody));
            }
            else
            {
                detailPanel.Children.Add(HelpRenderer.Render(entry, catalog, context, OpenDetail, Report));
            }
            scroll.Offset = new Vector(0, 0);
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
                    _ = CopyTextAsync(entry.EventData, scroll);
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

        foreach (var category in categories)
            listPanel.Children.Add(BuildCategoryCard(category.Name, category.Items));
        contentStack.Children.Add(search);
        contentStack.Children.Add(notice);
        contentStack.Children.Add(searchCard);
        contentStack.Children.Add(listPanel);
        contentStack.Children.Add(detailPanel);
        detailPanel.IsVisible = false;
        search.TextChanged += (_, _) => ApplySearch();
        ApplySearch();
        return scroll;
    }

    private string UnavailableActionText() => T("此操作在桌面版帮助中不可用。",
        "This action is unavailable in desktop help.", "此操作在桌面版說明中不可用。");
}
