using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using JimmCL.Desktop.Utility;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Local adaptation of Simple Mainpage 0.1.4 by MFn233 (MFn233/PCL-Mainpage).
    // Everything here is built from native controls and local launcher actions.
    Control SimpleWelcome(Control shortcuts)
    {
        var welcome = new TextBlock
        {
            Text = T("欢迎使用 Simple Mainpage!", "Welcome to Simple Mainpage!", "歡迎使用 Simple Mainpage!"),
            FontSize = 20, Foreground = Blue, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        var message = Text("", 13.5);
        message.Name = "SimpleMessage";
        message.TextAlignment = TextAlignment.Center;
        message.Margin = new Thickness(5, 0);
        var messages = ctx.Language == "en-US" ? Array.Empty<string>() : UtilityPages.GetCaveMessages();
        int last = -1;
        var calendar = SimpleCalendar(out var today);
        void Refresh()
        {
            today();
            if (messages.Length == 0) { message.Text = RandomLaunchHint(); return; }
            int next = Random.Shared.Next(messages.Length);
            if (next == last) next = (next + 1) % messages.Length;
            last = next;
            message.Text = messages[next].Replace("\\n", Environment.NewLine);
        }
        Refresh();

        Button Dock(string name, string glyph, string title, Action action)
        {
            var icon = Glyph(glyph, 15);
            var caption = D.Caption(title);
            icon.Foreground = caption.Foreground = Blue;
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7,
                HorizontalAlignment = HorizontalAlignment.Center, Children = { icon, caption } };
            var button = D.Surface(line, action);
            button.Height = 35;
            button.Name = name;
            HomeTip(button, title);
            return button;
        }
        var aboutTitle = T("关于本页", "About this page", "關於本頁");
        var about = Dock("SimpleInfo", "ItemAbout", aboutTitle, () =>
            _ = PromptAsync(T("原版简单主页由 MFn233 创作。JimmCL 的本地版本可离线使用。",
                "MFn233 created the original Simple Mainpage. This JimmCL adaptation works offline.",
                "原版簡單首頁由 MFn233 創作。JimmCL 的本機版本可離線使用。"),
                aboutTitle, T("我知道了", "OK", "我知道了"), [], singleButton: true));
        var refresh = Dock("SimpleRefresh", "IconButtonRefresh", T("刷新主页", "Refresh", "重新整理首頁"), Refresh);
        var root = new StackPanel { Name = "SimpleWelcome", Spacing = 10, Children =
        {
            welcome, calendar, message, D.Line("*,*", about, refresh),
            new Border { Height = 1, Background = Ink("#E5E9F2") }, shortcuts
        } };

        void Page(StackPanel body, string group, string key, string icon, string title, string info)
        {
            if (Hidden(group) || Hidden(key)) return;
            var button = D.Item("Blocks/" + icon, title, info, () => OpenPage(key));
            button.Name = "SimplePage_" + key;
            HomeTip(button, title);
            body.Children.Add(button);
        }
        void Group(string name, StackPanel body)
        {
            if (body.Children.Count > 0) root.Children.Add(MyCard.Collapsible(name, body));
        }

        var tools = D.Content();
        Page(tools, "top-help", "tools", "Anvil", T("百宝箱", "Toolbox", "百寶箱"),
            T("今日人品、内存优化与清理游戏垃圾", "Daily fortune, memory and game cleanup", "今日人品、記憶體最佳化與清理遊戲垃圾"));
        Page(tools, "top-settings", "settings", "RedstoneBlock", T("启动设置", "Launch settings", "啟動設定"),
            T("Java 与内存分配", "Java and memory allocation", "Java 與記憶體配置"));
        Group(T("启动器工具", "Launcher tools", "啟動器工具"), tools);

        var downloads = D.Content();
        Page(downloads, "top-settings", "system", "CommandBlock", T("下载设置", "Download settings", "下載設定"),
            T("选择下载源与调整限速", "Choose sources and speed limits", "選擇下載來源與調整限速"));
        Group(T("下载器", "Downloads", "下載器"), downloads);

        var pages = D.Content();
        Page(pages, "top-help", "help", "Grass", T("帮助", "Help", "說明"),
            T("浏览启动器教程", "Browse launcher guides", "瀏覽啟動器教學"));
        Page(pages, "top-settings", "appearance", "GoldBlock", T("个性化", "Personalization", "個人化"),
            T("主题与主页设置", "Themes and home settings", "佈景主題與首頁設定"));
        Group(T("其它页面", "Other pages", "其他頁面"), pages);

        var credits = D.Content();
        credits.Children.Add(D.Caption("Simple Mainpage  ·  MFn233", 13, true));
        Page(credits, "top-settings", "updates", "RedstoneLampOn", T("软件更新", "Updates", "軟體更新"),
            T("查看 JimmCL 版本", "View the JimmCL version", "檢視 JimmCL 版本"));
        Page(credits, "top-help", "about", "Egg", T("关于与鸣谢", "About & credits", "關於與鳴謝"),
            T("开发者与贡献者", "Developers and contributors", "開發者與貢獻者"));
        Group(T("关于", "About", "關於"), credits);
        return root;
    }

    Control SimpleCalendar(out Action today)
    {
        var culture = CultureInfo.GetCultureInfo(ctx.Language);
        var format = culture.DateTimeFormat;
        var title = D.Caption("", 14);
        title.Foreground = Blue;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var days = new Grid { ColumnDefinitions = new("*,*,*,*,*,*,*"), RowDefinitions = new("23,23,23,23,23,23,23") };
        var month = DateTime.Today;
        void Show(DateTime date)
        {
            month = new DateTime(date.Year, date.Month, 1);
            title.Text = month.ToString("Y", culture);
            days.Children.Clear();
            void Cell(int index, string text, bool current = false)
            {
                var label = D.Caption(text, 12, index < 7);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                if (current) label.Foreground = Brushes.White;
                var cell = new Border { Child = label, Width = 23, Height = 23, CornerRadius = new(12),
                    Background = current ? Blue : null, HorizontalAlignment = HorizontalAlignment.Center };
                Grid.SetColumn(cell, index % 7);
                Grid.SetRow(cell, index / 7);
                days.Children.Add(cell);
            }
            int first = (int)format.FirstDayOfWeek;
            for (int i = 0; i < 7; i++) Cell(i, format.ShortestDayNames[(first + i) % 7]);
            int offset = ((int)month.DayOfWeek - first + 7) % 7;
            for (int i = 0; i < DateTime.DaysInMonth(month.Year, month.Month); i++)
                Cell(7 + offset + i, (i + 1).ToString(culture), month.AddDays(i) == DateTime.Today);
        }
        Button Arrow(int step, string label)
        {
            var arrow = D.Glyph(step < 0 ? "M7 0 L1 6 L7 12" : "M1 0 L7 6 L1 12", 6, 11);
            arrow.Stroke = Blue;
            var button = D.Surface(arrow, () =>
            {
                if (month.Year == 1 && month.Month == 1 && step < 0 ||
                    month.Year == 9999 && month.Month == 12 && step > 0) return;
                Show(month.AddMonths(step));
            });
            HomeTip(button, label);
            return button;
        }
        today = () => Show(DateTime.Today);
        var reset = D.Surface(title, today);
        HomeTip(reset, T("回到今天", "Go to today", "回到今天"));
        var header = D.Line("28,*,28", Arrow(-1, T("上个月", "Previous month", "上個月")),
            reset, Arrow(1, T("下个月", "Next month", "下個月")));
        header.Height = 28;
        return new StackPanel { Name = "SimpleCalendar", MaxWidth = 252, Spacing = 2, Children = { header, days } };
    }
}
