using System.Diagnostics;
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

    // Source: WPF Pages/PageOther/PageDataMigration.vb (single card, three buttons, spacing and wording).
    // Port changes: uses LegacyMigration for real preview/import, always preserves current settings,
    // The optional game move is explicitly confirmed separately from preference import.
    public Control Migration()
    {
        var buttons = new List<Button>();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };

        void ImportReport(string message)
        {
            status.Text = message;
            status.IsVisible = true;
            context.Status(FirstLine(message));
        }

        var sourceBox = Input(
            T("原 PCL 文件夹", "Original PCL folder", "原 PCL 資料夾"),
            double.NaN, LegacyMigration.DefaultSource(context));
        sourceBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        sourceBox.MinHeight = 28;

        var moveGame = new CheckBox
        {
            Content = T("将原 PCL 的 .minecraft 移动到 JimmCL/Minecraft",
                "Move the original .minecraft to JimmCL/Minecraft", "將原 PCL 的 .minecraft 移動至 JimmCL/Minecraft"),
            Margin = new Thickness(0,12,0,0)
        };

        async Task PreviewImport()
        {
            string source = sourceBox.Text ?? "";
            var plan = await Task.Run(() => LegacyMigration.Scan(source, context));
            _ = LegacyMigration.ApplyPreferences(context, plan.Preferences, preserveExisting: true, apply: false);
            var copy = LegacyMigration.ApplyCopies(plan, preview: true);
            string summary = BuildImportSummary(plan, copy, preview: true);
            if (moveGame.IsChecked == true)
                summary += "\n" + await context.Window.MoveGameDirectory(plan,true);
            ImportReport(summary);
        }

        async Task RunImport()
        {
            string source = sourceBox.Text ?? "";
            var plan = await Task.Run(() => LegacyMigration.Scan(source, context));
            _ = LegacyMigration.ApplyPreferences(context, plan.Preferences, preserveExisting: true, apply: false);
            bool moving = moveGame.IsChecked == true;
            var previewCopy = LegacyMigration.ApplyCopies(plan, preview: true);
            string question = T("确认导入以下旧版数据？原有文件会保留，账号、令牌、同意记录和命令不会被导入，旧版目录不会被修改。",
                "Import the following legacy data? Existing files are preserved, accounts, tokens, consent records and commands are excluded, and the legacy folder is not modified.",
                "確認匯入以下舊版資料？原有檔案會保留，帳號、權杖、同意記錄和命令不會被匯入，舊版目錄不會被修改。");
            string details = BuildImportSummary(plan, previewCopy, preview: true);
            if (!await context.ConfirmAsync(question + "\n" + plan.Source + "\n→ " + plan.Data + "\n" + details))
                return;
            string moved = moving ? await context.Window.MoveGameDirectory(plan,false) : "";
            var copy = await Task.Run(() => LegacyMigration.ApplyCopies(plan, preview: false));
            var changes = LegacyMigration.ApplyPreferences(context, plan.Preferences, preserveExisting: true, apply: true);
            if (copy.Copied > 0 && plan.Preferences.Background is { } background &&
                changes.Applied.Contains("Background") && string.IsNullOrWhiteSpace(context.Settings.Background))
            {
                context.Settings.Background = background;
                changes.SaveNeeded = true;
            }
            context.Save();
            ImportReport(BuildImportSummary(plan, copy, preview: false) + (moved.Length > 0 ? "\n"+moved : ""));
        }

        async Task ChooseSource()
        {
            if (await context.ChooseFolderAsync() is { } folder) sourceBox.Text = folder;
        }

        var browse = ActionButton(T("选择文件夹", "Browse", "選擇資料夾"), ChooseSource, ImportReport, buttons);
        var preview = ActionButton(T("预览迁移", "Preview import", "預覽遷移"), PreviewImport, ImportReport, buttons);
        var run = ActionButton(T("开始迁移", "Import", "開始遷移"), RunImport, ImportReport, buttons);
        foreach (var button in new[] { browse, preview, run })
        {
            button.Width = 130;
            button.Height = 35;
        }
        var actions = Row(browse, preview, run);
        actions.Margin = new Thickness(0, 15, 0, 10);

        var card = new MyCard
        {
            Margin = new Thickness(0, 0, 0, 15),
            Child = new Grid
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = T("从 PCL 导入", "Import from PCL", "從 PCL 匯入"),
                        FontSize = 13,
                        FontWeight = FontWeight.Bold,
                        Margin = new Thickness(15, 12, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Top,
                        IsHitTestVisible = false
                    },
                    new StackPanel
                    {
                        Margin = new Thickness(25, 40, 25, 20),
                        Children =
                        {
                            new TextBlock
                            {
                                Text = T(
                                    "导入 PCL 的外观、媒体和游戏文件夹路径，保留 JimmCL 已有设置。账号和登录令牌不会导入。",
                                    "Import appearance, media and game folder paths from PCL. Existing JimmCL settings are preserved. Accounts and sign-in tokens are excluded.",
                                    "匯入 PCL 的外觀、媒體和遊戲資料夾路徑，保留 JimmCL 既有設定。帳號和登入權杖不會匯入。"),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 0, 0, 15)
                            },
                            sourceBox,
                            moveGame,
                            actions,
                            status
                        }
                    }
                }
            }
        };
        card.VerticalAlignment = VerticalAlignment.Top;
        return Page(card);
    }

    private string BuildImportSummary(ImportPlan plan, CopyResult copy, bool preview)
    {
        var lines = new List<string>
        {
            preview
                ? T($"可导入：{copy.Copied}；保留已有文件：{copy.Preserved}；跳过：{copy.Rejected}",
                    $"Preview: {copy.Copied}; preserved: {copy.Preserved}; skipped: {copy.Rejected}",
                    $"可匯入：{copy.Copied}；保留既有檔案：{copy.Preserved}；略過：{copy.Rejected}")
                : T($"已导入：{copy.Copied}；保留已有文件：{copy.Preserved}；跳过：{copy.Rejected}",
                    $"Imported: {copy.Copied}; preserved: {copy.Preserved}; skipped: {copy.Rejected}",
                    $"已匯入：{copy.Copied}；保留既有檔案：{copy.Preserved}；略過：{copy.Rejected}")
        };
        if (plan.Preferences.Notes.Contains("themeFallback"))
            lines.Add(T("旧主题不受支持，已回退为星蓝主题（42）。",
                "The legacy theme is unsupported and falls back to Star Blue (42).",
                "舊主題不受支援，已回退為星藍主題（42）。"));
        if (copy.Errors.Count > 0)
            lines.Add(string.Join('\n', copy.Errors.Take(4)));
        return string.Join('\n', lines);
    }

    private static string FirstLine(string message)
    {
        int end = message.IndexOfAny(['\r', '\n']);
        return end >= 0 ? message[..end] : message;
    }

    public Control Help()
    {
        HelpCatalog catalog = null!;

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

        string guide = T("指南", "Guides", "指南");
        string other = T("其他", "Other", "其他");
        var expanded = new HashSet<string>(StringComparer.Ordinal) { guide };
        var categories = new List<(string Name, List<HelpItem> Items)>();

        var loader = new MyLoading
        {
            Text = T("正在加载帮助", "Loading help", "正在載入說明"),
            TextError = T("帮助加载失败，点击重试", "Could not load help. Click to retry.", "載入說明失敗，點擊重試。"),
            Running = false
        };
        var loaderCard = loader.CreateCard();
        loaderCard.IsVisible = false;
        var host = new Grid();
        host.Children.Add(scroll);
        host.Children.Add(loaderCard);
        scroll.IsVisible = false;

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
            if (catalog is null) return;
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

        void BuildContent()
        {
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

            categories.Clear();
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
            foreach (var category in categories)
                listPanel.Children.Add(BuildCategoryCard(category.Name, category.Items));
            ApplySearch();
        }

        bool attached = false, loading = false, delayed = false, failed = false, built = false;
        int generation = 0;

        bool Attached() => attached && TopLevel.GetTopLevel(scroll) != null;

        void Sync()
        {
            if (!Attached()) return;
            if (catalog is not null)
            {
                if (!built)
                {
                    BuildContent();
                    built = true;
                }
                loader.Running = false;
                loader.IsError = false;
                loaderCard.IsVisible = false;
                scroll.IsVisible = true;
            }
            else if (failed)
            {
                loader.Running = false;
                loader.IsError = true;
                loaderCard.IsVisible = true;
                scroll.IsVisible = false;
            }
            else
            {
                loader.Running = loading && delayed;
                loader.IsError = false;
                loaderCard.IsVisible = loading && delayed;
                scroll.IsVisible = false;
            }
        }

        async Task LoadAsync(int attempt)
        {
            HelpCatalog loaded;
            try
            {
                loaded = await Task.Run(() => HelpCatalog.Load(context));
            }
            catch (Exception)
            {
                if (attempt != generation) return;
                loading = false;
                failed = true;
                Sync();
                return;
            }
            if (attempt != generation) return;
            catalog = loaded;
            loading = false;
            failed = false;
            Sync();
        }

        async Task DelayAsync(int attempt)
        {
            await Task.Delay(400);
            if (attempt != generation || !loading) return;
            delayed = true;
            Sync();
        }

        void StartLoad()
        {
            if (loading) return;
            int attempt = ++generation;
            catalog = null!;
            built = false;
            loading = true;
            failed = false;
            delayed = false;
            _ = LoadAsync(attempt);
            _ = DelayAsync(attempt);
            Sync();
        }

        contentStack.Children.Add(search);
        contentStack.Children.Add(notice);
        contentStack.Children.Add(searchCard);
        contentStack.Children.Add(listPanel);
        contentStack.Children.Add(detailPanel);
        detailPanel.IsVisible = false;
        search.TextChanged += (_, _) => ApplySearch();
        loaderCard.PointerPressed += (_, _) =>
        {
            if (failed && !loading) StartLoad();
        };
        scroll.AttachedToVisualTree += (_, _) =>
        {
            attached = true;
            Sync();
        };
        scroll.DetachedFromVisualTree += (_, _) => attached = false;
        StartLoad();
        return host;
    }

    private string UnavailableActionText() => T("此操作在桌面版帮助中不可用。",
        "This action is unavailable in desktop help.", "此操作在桌面版說明中不可用。");
}
