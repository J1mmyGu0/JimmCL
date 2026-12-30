using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class CommunityPageChecks
{
    internal static void Run(Action<bool,string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-preset-");
        var settings = LocalState.Load(root.FullName);
        settings.Animations = false;
        settings.UpdateMode = 2;
        var main = new MainWindow(root.FullName,settings);
        var host = new Window { Width=310,Height=590 };
        void Pump() { Dispatcher.UIThread.RunJobs(); host.UpdateLayout(); }
        IEnumerable<T> Shown<T>() where T : Control =>
            host.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        bool Has(string value) => Shown<TextBlock>().Any(t => t.Text?.Contains(value) == true);
        void Press(string name)
        {
            Shown<Button>().Single(b => b.Name == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        static XElement Fragment(string text) => XElement.Parse("<root xmlns:local='urn:pcl'>" + text + "</root>");
        try
        {
            require(MainWindow.IsCommunityPictureUrl("https://forgepixel.com/preview/42?height=150&png")
                && !MainWindow.IsCommunityPictureUrl("https://forgepixel.com.evil.invalid/preview/42")
                && !MainWindow.IsCommunityPictureUrl("https://forgepixel.com:1777/a")
                && !MainWindow.IsCommunityPictureUrl("file:///local.png"),"community artwork origins");
            host.SetRenderScaling(1.5);
            host.Show();
            foreach (var (kind,address) in new[] { ("daily-pack","https://sodamc.com/pcl_sub_file_v2_go?id="),
                ("skin-picks","https://forgepixel.com/pclview.php?tid="),("mod-picks","https://modrinth.com/mod/sample") })
            {
                string Entry(int i) => $"""
                    <local:MyCard Grid.Column="1">
                    <Image Source="https://example.invalid/ignored.png"/>
                    <TextBlock FontSize="9999" Margin="-2000" Text="Item {i}"/>
                    <TextBlock Text="Info"/>
                    <local:MyButton EventType="下载文件" EventData="https://example.invalid/file.jar"/>
                    <local:MyButton EventType="打开网页" EventData="{address}{i}"/>
                    </local:MyCard>
                    """;
                var pages = Fragment(string.Concat(Enumerable.Range(1,12).Select(Entry)) + Entry(2) +
                    Entry(13).Replace("https://","https://example.invalid/"));
                var models = MainWindow.GalleryItems(kind,pages).ToArray();
                require(models.Length == 12 && models.All(e=>e.Image == "" && e.Project.StartsWith(address)),
                    "ignore untrusted pictures, executable instructions and duplicate entries: " + kind);
                host.Content = main.RenderCommunityPage(kind,pages);
                Pump();
                var grid = Shown<UniformGrid>().Single();
                require(Has("Item 1") && grid.Columns == (kind == "skin-picks" ? 2 : 1) &&
                    grid.Children.Count == (kind == "skin-picks" ? 8 : 4),"compact gallery: " + kind);
                Press("NextGalleryPage");
                require(!Shown<TextBlock>().Any(t=>t.Text=="Item 1") && Has(kind == "skin-picks" ? "Item 9" : "Item 5"),
                    "paging populates only the selected items: " + kind);
                Press("PreviousGalleryPage");
                host.Width = 660;
                Pump();
                require(Has("Item 1") && grid.Columns == (kind == "daily-pack" ? 1 : kind == "skin-picks" ? 4 : 2),
                    "resize preserves selection: " + kind);
                host.Width = 310;
                Pump();
            }
            foreach (var (kind,markup) in new[]
            {
                ("headlines","""<local:MyListItem Title="Actual" EventData="https://view.inews.qq.com/a/ArticleOne"/>"""),
                ("magazine","""<TabControl><TabItem Header="Wiki"><FlowDocument><Paragraph><Run Text="Actual"/></Paragraph></FlowDocument></TabItem></TabControl>"""),
                ("community-log","""<local:MyCard Title="Log"><FlowDocument><Section><Paragraph>Actual</Paragraph></Section></FlowDocument></local:MyCard>"""),
                ("pcl-features","""<local:MyCard Title="Guide" IsSwaped="False"><TextBlock Text="Actual"/></local:MyCard>"""),
                ("pcl-digest","""<local:MyCard Title="Updates"><local:MyCard Title="Fixes"><TextBlock Text="Actual"/></local:MyCard></local:MyCard>""")
            })
            {
                host.Content = main.RenderCommunityPage(kind,Fragment(markup +
                    """<StackPanel.Resources><TextBlock Text="Unexpected"/></StackPanel.Resources>"""));
                Pump();
                require(Has("Actual") && !Has("Unexpected") && Shown<TextBlock>().Count(t=>t.Text=="Actual")==1,
                    "only display article data once: " + kind);
            }
            bool rejected = false;
            try { main.RenderCommunityPage("daily-pack",Fragment("<html>Invalid</html>")); }
            catch (InvalidDataException) { rejected = true; }
            require(rejected,"a website error cannot become a cached gallery");
            host.Content = main.RenderCommunityPage("pcl-features",Fragment("""
                <local:MyCard Title="Help"><TextBlock Text="Intro"/>
                    <local:MyListItem EventType="打开帮助" EventData="Minecraft/安装 Mod.json"/>
                    <local:MyListItem EventType="打开帮助" EventData="../Minecraft/安装 Mod.json"/>
                    <local:MyListItem EventType="打开帮助" EventData="file:///config.json"/>
                </local:MyCard>
                """));
            Pump();
            require(Shown<Button>().Count(b=>b.Name=="CommunityTutorial")==1,"only approved guide targets are exposed");
        }
        finally
        {
            host.Close();
            main.Close();
            Dispatcher.UIThread.RunJobs();
            root.Delete(true);
        }
    }
}
