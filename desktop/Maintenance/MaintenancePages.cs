using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Animation;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;
using Avalonia.Controls.Primitives;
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

        var listPanel = new StackPanel { Name = "PanList" };
        var contentStack = new StackPanel();
        var scroll = Page(contentStack);

        var search = new TextBox
        {
            Name = "SearchBox", PlaceholderText = T("搜索帮助", "Search help", "搜尋說明"),
            MaxLength = 50, Height = 40, FontSize = 13.5, Padding = new Thickness(32,0,40,0),
            Background = Brushes.Transparent, BorderThickness = default,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var glass = new PathIcon
        {
            Data = Geometry.Parse(ModGlyphs.Search), Width = 14, Height = 14, IsHitTestVisible = false,
            Margin = new Thickness(14,0,0,0), HorizontalAlignment = HorizontalAlignment.Left
        };
        var clear = D.Surface(new PathIcon { Data = Geometry.Parse(ModGlyphs.Clear), Width = 12, Height = 12 },
            () => { search.Clear(); search.Focus(); });
        clear.Name = "BtnClear";
        clear.Width = clear.Height = 24;
        clear.CornerRadius = new CornerRadius(12);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.HorizontalContentAlignment = HorizontalAlignment.Center;
        clear.Margin = new Thickness(0,0,10,0);
        clear.IsHitTestVisible = clear.IsTabStop = false;
        clear.Opacity = 0;
        if (context.Settings.Animations) clear.Transitions = [new DoubleTransition
            { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(90) }];
        var box = D.Card(new Grid { Children = { search, glass, clear } },default(Thickness));
        box.Margin = new Thickness(0,0,0,15);
        var searchTitle = Label(" ", 14, true);
        var searchBody = new StackPanel { Name = "PanSearchList", Margin = new Thickness(20,0,18,18) };
        searchTitle.Margin = new Thickness(15,0);
        searchTitle.Height = searchTitle.LineHeight = 40;
        var searchCard = D.Card(new StackPanel { Children = { searchTitle,searchBody } },default(Thickness));
        searchCard.Name = "PanSearch";
        searchCard.Margin = new Thickness(0,0,0,15);
        var results = new StackPanel { IsVisible = false, Children = { searchCard } };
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
            var button = HelpRenderer.EntryButton(entry,catalog,context,OpenDetail,Report);
            string block = !entry.IsEvent ? "Grass" : entry.EventType == "弹出窗口" ? "GrassPath" : "CommandBlock";
            var logo = D.Icon("Blocks/" + block, 32);
            logo.HorizontalAlignment = HorizontalAlignment.Center;
            logo.VerticalAlignment = VerticalAlignment.Center;
            var title = new TextBlock
            {
                Text = entry.Title, FontSize = 14, FontWeight = FontWeight.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
            };
            var info = new TextBlock
            {
                Text = entry.Description, FontSize = 12, FontWeight = FontWeight.Normal,
                Opacity = 0.65, IsVisible = !string.IsNullOrWhiteSpace(entry.Description),
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
            };
            var labels = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4,0,0,0),
                Children = { title, info }
            };
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("38,*"),
                Margin = new Thickness(2,0,8,0),
                Children = { logo, labels }
            };
            Grid.SetColumn(labels,1);
            button.Content = row;
            button.Height = 42;
            button.Padding = default;
            button.BorderThickness = default;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var normal = Brushes.Transparent;
            var hover = new SolidColorBrush(Color.FromArgb(24,128,128,128));
            button.Background = normal;
            button.PointerEntered += (_,_) => button.Background = hover;
            button.PointerExited += (_,_) => button.Background = normal;
            return button;
        }

        void OpenDetail(HelpItem entry)
        {
            var detail = Page(HelpRenderer.Render(entry,catalog,context,OpenDetail,Report));
            detail.Name = "PanHelpDetail";
            context.Window.ShowDetail(entry.Title,detail);
        }
        MyCard BuildCategoryCard(string name, List<HelpItem> items)
        {
            var body = new StackPanel { Margin = new Thickness(20,0,18,15) };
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

        bool searching = false;
        int fade = 0;
        void ShowResults(bool show, bool immediate = false)
        {
            if (show == searching && !immediate) return;
            searching = show;
            int ticket = ++fade;
            var incoming = show ? results : listPanel;
            var outgoing = show ? listPanel : results;
            if (immediate || !context.Settings.Animations || TopLevel.GetTopLevel(scroll) is not { } clock)
            {
                incoming.IsVisible = true;
                outgoing.IsVisible = false;
                incoming.Opacity = outgoing.Opacity = 1;
                return;
            }
            // PageOtherHelp.SearchRun: fade out for 100 ms, wait 30 ms, then
            // fade in over 150 ms. A reversal continues from the visible frame.
            long start = Stopwatch.GetTimestamp();
            double from = outgoing.Opacity, to = incoming.IsVisible ? incoming.Opacity : 0;
            double wait = outgoing.IsVisible ? 100 : 0;
            void Frame(TimeSpan _)
            {
                if (ticket != fade) return;
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (elapsed < wait) outgoing.Opacity = from * (1 - elapsed / wait);
                else
                {
                    outgoing.IsVisible = false;
                    incoming.IsVisible = true;
                    double progress = Math.Clamp((elapsed - wait - 30) / 150,0,1);
                    incoming.Opacity = to + (1 - to) * progress;
                    if (progress == 1) return;
                }
                clock.RequestAnimationFrame(Frame);
            }
            Frame(default);
        }

        void ApplySearch()
        {
            string query = search.Text?.Trim() ?? "";
            bool hasText = query.Length > 0;
            clear.IsHitTestVisible = clear.IsTabStop = hasText;
            clear.Opacity = hasText ? 1 : 0;
            if (catalog is null) return;
            ShowResults(hasText);
            if (!hasText) return;
            searchBody.Children.Clear();
            foreach (var entry in HelpSearch.Find(catalog.Items,query)) searchBody.Children.Add(EntryButton(entry));
            searchBody.IsVisible = searchBody.Children.Count > 0;
            searchTitle.Text = searchBody.IsVisible ? T("搜索结果","Search results","搜尋結果") :
                T("无搜索结果","No results","沒有搜尋結果");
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

        contentStack.Children.Add(box);
        contentStack.Children.Add(notice);
        contentStack.Children.Add(results);
        contentStack.Children.Add(listPanel);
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
        scroll.DetachedFromVisualTree += (_, _) =>
        {
            attached = false;
            ShowResults(searching,immediate:true);
        };
        StartLoad();
        return host;
    }

}
