using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class LayoutTests
{
    private static int checks;
    [STAThread]
    public static void Main()
    {
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        {
            UseHeadlessDrawing = false
        }).SetupWithoutStarting();
        foreach (var scale in new[] {1.0,1.5}) Inspect(scale);
        Console.WriteLine($"PASS {checks} geometry and input assertions");
    }

    private static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        checks++;
    }

    private static void Inspect(double scale)
    {
        // Exercise the actual Opened/Closed path on a virtual screen. Nothing is copied
        // from the user's installations, and no login, download or game launch is needed.
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"isolated-"+Guid.NewGuid().ToString("N")));
        var settings = LocalState.Load(root.FullName);
        settings.UpdateMode = 2;
        settings.Language = "zh-CN";
        settings.Animations = scale == 1.5;
        settings.Microsoft = true;
        settings.ProfileName = "Demo";
        settings.Version = "Test-1";
        var directory = Directory.CreateDirectory(Path.Combine(settings.Root,"versions",settings.Version));
        File.WriteAllText(Path.Combine(directory.FullName,"Test-1.json"),"{\"id\":\"Test-1\",\"type\":\"release\",\"libraries\":[]}");
        LocalState.Save(root.FullName,settings);
        var w = new MainWindow(root.FullName);
        w.SetRenderScaling(scale);
        w.Show();
        IEnumerable<T> Visible<T>() where T : Control => w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        Button ButtonNamed(string name) => Visible<Button>().OrderByDescending(b => b.Classes.Contains("chrome")).First(c => c.Content as string == name || AutomationProperties.GetName(c) == name);
        TextBlock Label(string value) => Visible<TextBlock>().First(t => t.Text == value);
        bool Has(string value) => Visible<TextBlock>().Any(t => t.Text == value);
        void Pump(int minimum = 16)
        {
            var watch = Stopwatch.StartNew();
            do
            {
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Thread.Sleep(4);
            } while (watch.ElapsedMilliseconds < minimum);
        }
        void WaitFor(Func<bool> test,string step)
        {
            var watch = Stopwatch.StartNew();
            while (!test() && watch.ElapsedMilliseconds < 3500) Pump();
            if (!test()) Console.WriteLine($"{scale}x {step}: {string.Join(" | ",Visible<TextBlock>().Take(14).Select(t=>t.Text))}");
            Require(test(),step);
        }
        void Click(Control control)
        {
            var p = control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),w)!.Value;
            w.MouseMove(p);
            if (control is Button button && button.Classes.Contains("chrome"))
            {
                Pump(260);
                p = control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),w)!.Value;
                w.MouseMove(p);
            }
            w.MouseDown(p,MouseButton.Left);
            w.MouseUp(p,MouseButton.Left);
            w.MouseMove(new Point(w.Width-65,110));
            Pump();
        }
        void CheckButton(string name,double x,double y,double width,double height)
        {
            var button = ButtonNamed(name);
            var position = button.TranslatePoint(default,w)!.Value;
            Require(Math.Abs(position.X-x) <= 1 && Math.Abs(position.Y-y) <= 1 &&
                    Math.Abs(button.Bounds.Width-width) <= 1 && Math.Abs(button.Bounds.Height-height) <= 1,
                $"{name} misaligned at {scale}x: {position} {button.Bounds.Size}");
        }
        try
        {
            WaitFor(() => Has("已阅读并同意"),"first-run prompt");
            Click(ButtonNamed("已阅读并同意"));
            WaitFor(() => Has("启动游戏"),"launch panel");
            Require(w.WindowDecorations == WindowDecorations.None,"system caption duplicated");
            Require(!Has("Java Edition") && !Has("其他客户端"),"dashboard remnants");
            CheckButton("启动游戏",30,426,260,54);
            CheckButton("版本选择",30,490,125,35);
            CheckButton("版本设置",165,490,125,35);
            CheckButton("启动",w.Width/2 - 100,20.5,32,27);
            var tab = ButtonNamed("启动");
            w.MouseMove(tab.TranslatePoint(new Point(16,13),w)!.Value);
            WaitFor(()=>tab.Bounds.Width > 50,"hover expansion");
            Require(tab.Presenter?.Background is Avalonia.Media.ISolidColorBrush bg && bg.Color == Avalonia.Media.Colors.White,"Fluent hover palette leaked onto active tab");
            w.MouseMove(new Point(690,210));
            WaitFor(()=>Math.Abs(tab.Bounds.Width-32)<.1,"hover collapse");
            Require(Visible<Image>().Any(i=>Math.Abs(i.Bounds.Width-56)<.01),"avatar overlay missing");
            for (int i=0; i<3; i++)
            {
                Click(ButtonNamed("离线"));
                Require(Visible<AutoCompleteBox>().Count()==1,"offline name entry");
                Click(ButtonNamed("正版"));
                Require(Has("Demo") && !Visible<AutoCompleteBox>().Any(),"profile switch");
            }
            Click(ButtonNamed("版本选择"));
            WaitFor(()=>Has("文件夹列表"),"folder list");
            Click(ButtonNamed("返回"));
            WaitFor(()=>Has("启动游戏"),"return to home");
            Click(ButtonNamed("版本设置"));
            WaitFor(()=>Has("概览"),"instance overview");
            Click(ButtonNamed("返回"));
            Click(ButtonNamed("设置"));
            WaitFor(()=>Has("启动选项"),"settings tab");
            var title = Label("离线皮肤");
            var card = title.GetVisualAncestors().OfType<MyCard>().First();
            Require(Math.Abs(card.Bounds.Height - 40)<.9 && !card.IsExpanded,"folded height");
            Click(title);
            WaitFor(()=>card.IsExpanded && double.IsNaN(card.Height) && card.Bounds.Height>40,"expand");
            Click(title);
            WaitFor(()=>!card.IsExpanded && Math.Abs(card.Bounds.Height-40)<.9 && card.Height==40,"collapse");
            Click(Label("语言"));
            Require(Has("区域格式"),"language tab");
            Click(ButtonNamed("启动"));
            WaitFor(()=>Has("启动游戏"),"home");
            Click(ButtonNamed("资源"));
            WaitFor(()=>Has("资源条款"),"resource consent");
            Click(ButtonNamed("取消"));
            WaitFor(()=>!Has("资源条款"),"dismiss");
            Require(!File.Exists(Path.Combine(root.FullName,"resources-consent.v1")) && Has("启动游戏"),"cancel changed destination");
            using var bitmap = w.CaptureRenderedFrame();
            Require(bitmap?.PixelSize.Width >= 830*scale,"headless render");
        }
        finally
        {
            w.Close();
            root.Delete(true);
        }
    }
}
