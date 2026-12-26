using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Xml;
using Avalonia.Controls;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class HomeChecks
{
    public static void Run(MainWindow w, double scale, bool motion, Action<string> capture, Action<int> pump,
        Action<Button> click, Action<bool,string> require)
    {
        var ctx = (DesktopContext)typeof(MainWindow).GetField("ctx", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        var relative = Path.GetRelativePath(AppContext.BaseDirectory, ctx.Data);
        string file = Path.Combine(ctx.Data, "Custom.xaml");
        if (!relative.StartsWith("isolated-", StringComparison.Ordinal) || relative != Path.GetFileName(relative) || File.Exists(file))
            throw new InvalidOperationException("Home checks require an isolated, fresh profile.");
        var s = ctx.Settings;
        var before = (s.HomeMode, s.HomePreset);
        string content = """
            <local:MyCard Title="Custom title"><TextBlock Text="Offline fixture"/></local:MyCard>
            <local:MyButton Text="Safe" EventType="打开网页" EventData="https://example.org/help"/>
            <local:MyButton Text="Unsafe" EventType="打开网页" EventData="http://example.org/help"/>
            <local:MyButton Text="Cmd" EventType="启动程序" EventData="cmd.exe"/>
            """;
        static string Read(string data, CancellationToken ct = default) =>
            MainWindow.ReadHomeAsync(new MemoryStream(Encoding.UTF8.GetBytes(data)), ct).GetAwaiter().GetResult();
        string page = Read(content);
        require(page.Contains("https://example.org/help") && !page.Contains("http://example.org/help") &&
            !page.Contains("cmd.exe") && !page.Contains("启动程序"), "home action policy");
        require(MainWindow.HomePresets.All(p => p.Id == 0 || MainWindow.IsHomeUrl(p.Url)) &&
            !MainWindow.IsHomeUrl("file:///a") && !MainWindow.IsHomeUrl("https://a:b@example.org/")
            && !MainWindow.IsHomeUrl("https://127.0.0.1/"), "home URL policy");
        foreach (var xml in new[] { "<!DOCTYPE x><x/>", new string('a', 512 * 1024 + 1),
            string.Concat(Enumerable.Repeat("<TextBlock/>", 513)) })
        {
            bool rejected = false;
            try { Read(xml); }
            catch (Exception ex) when (ex is InvalidDataException or XmlException) { rejected = true; }
            require(rejected, "unsafe or oversized home content");
        }
        bool canceled = false;
        try { Read(content, new CancellationToken(true)); }
        catch (OperationCanceledException) { canceled = true; }
        require(canceled, "home cancellation");
        try
        {
            s.HomeMode = 0;
            require(w.CustomHome() == null, "empty home");
            s.HomeMode = 3;
            s.HomePreset = 0;
            require(w.CustomHome() is ScrollViewer { Content: MyCard }, "local tip preset");
            s.HomeMode = 1;
            File.WriteAllText(file, content);
            var home = w.CustomHome()!;
            var mounted = w.SwitchPage(home, false, () => { });
            var clock = Stopwatch.StartNew();
            bool Loaded() => mounted.IsCompletedSuccessfully &&
                home.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Offline fixture");
            while (!Loaded() && clock.ElapsedMilliseconds < 3000) pump(16);
            require(Loaded(), "render local home");
            pump(motion ? 540 : 20);
            capture("custom-home");
        }
        finally
        {
            (s.HomeMode, s.HomePreset) = before;
            File.Delete(file);
            w.ShowHome();
            pump(motion ? 780 : 40);
        }
    }
}
