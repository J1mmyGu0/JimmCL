using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Maintenance;

internal static class HelpChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        IEnumerable<T> Visible<T>() where T : Control =>
            w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        bool Has(string text) => Visible<TextBlock>().Any(t => t.Text == text);
        Button Button(string name) => Visible<Button>().First(b =>
            AutomationProperties.GetName(b) == name || b.Content as string == name);
        void Wait(Func<bool> test, string step)
        {
            var watch = Stopwatch.StartNew();
            while (!test() && watch.ElapsedMilliseconds < 4500) pump(5);
            require(test(), $"help {scale}x: {step}");
        }
        void Settle() => pump(motion ? 680 : 32);

        var matches = HelpSearch.Find([
            new() { Title = "Java", ShowInSearch = false },
            new() { Title = "Javax" }, new() { Title = "manual", Keywords = "Java" },
            new() { Title = "Java install", Description = "Windows" }], "jaVA").ToList();
        require(matches.Count == 3 && matches[0].Title == "manual" &&
            HelpSearch.Find(matches,"Windows java").First().Title == "Java install", "help keyword weighting and exact multiword rank");
        require(HelpSearch.Find(Enumerable.Repeat(new HelpItem { Title = "Minecraft" },8),"Minecaft").Count() == 5,
            "help fuzzy match cap");
        if (!motion) CheckCatalog(w,require);

        w.OpenPage("help");
        Wait(() => Has("资源安装指南"),"offline catalog loaded");
        Settle();
        var search = Visible<TextBox>().Single(c => c.Name == "SearchBox");
        require(search.Height == 40 && search.MaxLength == 50 && Button("资源安装指南").Height == 42 &&
            Button("资源安装指南").GetVisualDescendants().OfType<Image>().Any(i => i.Source != null),"native help search and rows");
        capture("help-guides");
        search.Text = "资源 安装指南";
        Wait(() => Has("搜索结果"),"search result");
        Settle();
        var result = Visible<StackPanel>().Single(c => c.Name == "PanSearchList");
        var guide = result.Children.OfType<Button>().First();
        require(AutomationProperties.GetName(guide) == "资源安装指南","exact guide first");
        capture("help-search");
        click(guide);
        Wait(() => Has("安装 Mod / 模组"),"open guide");
        Settle();
        var detail = Visible<ScrollViewer>().Single(v => v.Name == "PanHelpDetail");
        var folds = detail.GetVisualDescendants().OfType<MyCard>().ToArray();
        require(folds.Length == 6 && folds.All(c => !c.IsExpanded) && !Has("返回帮助列表"),
            "guide needs six collapsed sections and native navigation");
        click(Button("安装 Mod / 模组"));
        Wait(() => Has("安装 Mod"),"local link materialized");
        Settle();
        capture("help-resource-guide");
        click(Button("安装 Mod"));
        Wait(() => Has("如何选择 Mod 加载器？"),"read linked tutorial");
        Settle();
        capture("help-mod-detail");
        click(Button("返回"));
        Wait(() => detail.IsEffectivelyVisible && detail.IsAttachedToVisualTree() && Has("安装 Mod / 模组"),"back to guide");
        Settle();
        require(folds[0].IsExpanded && Has("安装 Mod"),"back lost expanded section");
        w.Back();
        Wait(() => result.IsEffectivelyVisible && search.IsAttachedToVisualTree() && Has("搜索结果"),"back to results");
        Settle();
        require(search.Text == "资源 安装指南" && guide.IsAttachedToVisualTree(),"back discarded search state");
        var list = result.GetVisualAncestors().OfType<ScrollViewer>().First();
        search.Text = "M";
        Wait(() => list.Extent.Height > list.Viewport.Height + 50 && Has("安装 Mod"),"long search results");
        list.Offset = new Vector(0,48);
        var target = Button("安装 Mod");
        target.BringIntoView();
        pump(120);
        double offset = list.Offset.Y;
        require(offset > 0,"search list did not scroll");
        click(target);
        Wait(() => Has("如何选择 Mod 加载器？"),"open from scrolled results");
        Settle();
        w.Back();
        Wait(() => Has("搜索结果"),"return to scrolled results");
        Settle();
        require(search.Text == "M" && Math.Abs(list.Offset.Y-offset) < 1,"back lost search position");
        list.Offset = default;
        search.Text = "手动选择 Java";
        Wait(() => Has("手动选择 Java"),"Java shortcut");
        pump(60);
        click(Button("手动选择 Java"));
        Wait(() => Visible<TextBlock>().Any(t => t.Text?.Contains("javaw.exe") == true),"built-in information dialog");
        click(Button("确定"));
        Settle();
        click(Visible<Button>().Single(b => b.Name == "BtnClear"));
        Wait(() => Has("资源安装指南") && !Has("搜索结果"),"clear search");
        Settle();
        w.ShowHome();
        Wait(() => Has("启动游戏"),"return home");
        Settle();
    }

    private static void CheckCatalog(MainWindow w, Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-help-");
        try
        {
            using var context = new DesktopContext(w,root.FullName);
            context.Http.Dispose();
            context.Settings.Language = "zh-CN";
            var catalog = HelpCatalog.Load(context);
            require(catalog.BundledArchiveAvailable && catalog.BuiltInCount > 20 &&
                    catalog.FindByPath(@"Minecraft\安装 Mod.json") != null,"bundled help missing");
            foreach (string path in new[] { "../Minecraft/安装 Mod.json", "/Minecraft/安装 Mod.json",
                @"C:\Minecraft\安装 Mod.json", "Minecraft/安装 Mod.exe", "file:///Minecraft/安装 Mod.json" })
                require(catalog.FindByPath(path) == null, "help followed an external or invalid path");
            Control Render(HelpItem item) => HelpRenderer.Render(item,catalog,context,
                _ => throw new InvalidOperationException("help opened a page without input"),
                _ => throw new InvalidOperationException("unexpected help action"));
            foreach (var item in catalog.Items.Where(i => i.BuiltIn && !i.IsEvent))
                require(Render(item) is StackPanel { Children.Count: > 0 }, "help failed to parse: " + item.Title);
            var restricted = Render(new HelpItem
            {
                Xaml = """
                    <local:MyButton Text="file" EventType="打开文件" EventData="untrusted.exe" />
                    <local:MyListItem Title="launch" EventType="启动游戏" EventData="untrusted" />
                    <local:MyImage Source="pack://application:,,,/images/Blocks/../../private.png" />
                    """
            });
            var controls = restricted.GetLogicalDescendants().ToList();
            require(controls.OfType<Button>().Count(b => !b.IsEnabled) == 2 && restricted is StackPanel { Children.Count: 2 },
                "unsafe help action or image escaped the allowlist");
        }
        finally { root.Delete(true); }
    }
}
