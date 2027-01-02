using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class LayoutOptionsChecks
{
    internal static void Run(Action<bool,string> require)
    {
        var temp = Directory.CreateTempSubdirectory("jimmcl-layout-");
        var settings = new DesktopSettings { Language = "zh-CN", Root = Path.Combine(temp.FullName,"game"),
            Animations = false, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
            Theme = 42, Version = "Fabric", HomeCards = [new("version"),new("shortcuts"),new("friends"),new("tips")] };
        var items = settings.HomeCards.ToArray();
        var version = Directory.CreateDirectory(Path.Combine(settings.Root, "versions", "Fabric")).FullName;
        File.WriteAllText(Path.Combine(version,"Fabric.json"),
            """{"id":"Fabric","clientVersion":"1.20.1","mainClass":"net.fabricmc.loader.impl.launch.knot.KnotClient","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.0"}]}""");
        settings.Instances[version] = new() { Isolate = true };
        File.WriteAllBytes(Path.Combine(temp.FullName,MainWindow.LauncherConsentFileName),[1]);
        var w = new MainWindow(temp.FullName,settings) { Width = 1000, Height = 640 };
        void Pump()
        {
            var timer = Stopwatch.StartNew();
            do { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(4); }
            while (timer.ElapsedMilliseconds < 100);
        }
        IEnumerable<T> Visible<T>() where T : Control => w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        T Named<T>(string id) where T : Control => Visible<T>().Single(c => c.Name == id);
        void Click(Control control)
        {
            control.BringIntoView(); Pump();
            var pos = control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),w)!.Value;
            w.MouseMove(pos); w.MouseDown(pos, MouseButton.Left); w.MouseUp(pos, MouseButton.Left);
            w.MouseMove(new Point(180,30)); Pump();
        }
        void Save(string name,Window? window=null)
        {
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is not { Length: >0 } output) return;
            Directory.CreateDirectory(output);
            using var image=(window ?? w).CaptureRenderedFrame()!;
            using var file=File.Create(Path.Combine(output,"layout-"+name+".png"));
            image.Save(file,new PngBitmapEncoderOptions());
        }
        void Appearance()
        {
            w.OpenPage("appearance"); Pump();
            require(Named<ToggleSwitch>("TwoColumnHomeSwitch").IsChecked == settings.TwoColumnHome &&
                Named<ToggleSwitch>("RoundedLayoutSwitch").IsChecked == settings.RoundedLayout,"settings show both saved options");
        }
        void Home(bool two, bool rounded, string stage)
        {
            w.ShowHome(); Pump();
            var panel=Named<HomeCardPanel>("HomeCards");
            require(panel.ColumnCount==(two?2:1) && panel.Children.Count==4,"actual card layout "+stage);
            require((panel.Children[1].Bounds.Y == 0) == two,"second card row "+stage);
            WindowChromeChecks.CheckRadius(w,rounded?settings.LayoutRadius:6,require,stage);
            require(Visible<Border>().Any(c=>c.Name=="FloatingSidebarFrame")==rounded &&
                Visible<Border>().Any(c=>c.Name=="RectLeftBackground")!=rounded,"solid sidebar "+stage);
            var arrow=Named<Button>("BtnToggleSidebar");
            require(arrow.Bounds.Width>arrow.Bounds.Height && arrow.CornerRadius.TopLeft<arrow.Bounds.Height/2,
                "arrow never becomes circular "+stage);
            var card=panel.Children[0].GetVisualDescendants().OfType<Border>().First(b=>b.GetType().Name=="CardSurface");
            require(card.CornerRadius == new CornerRadius(rounded?settings.LayoutRadius:5),"card radius "+stage);
            require(settings.Theme==42 && settings.HomeCards.SequenceEqual(items),"retain choice and card order");
            Save(stage);
        }
        try
        {
            w.SetRenderScaling(1.5); w.Show(); Pump();
            Home(false,false,"classic");
            Appearance(); Click(Named<ToggleSwitch>("TwoColumnHomeSwitch")); Home(true,false,"two");
            Appearance(); Click(Named<ToggleSwitch>("RoundedLayoutSwitch")); Save("settings");
            var slider=Named<Slider>("LayoutRadius");
            slider.Value=8; Pump();
            WindowChromeChecks.CheckRadius(w,8,require,"live radius");
            require(Named<Button>("BtnToggleSidebar").CornerRadius.TopLeft<6,"radius changes in place");
            slider.Value=32; Pump();
            WindowChromeChecks.CheckRadius(w,32,require,"maximum radius");
            Save("max");
            slider.Value=18; Pump();
            Home(true,true,"both");
            w.Width=831; w.Height=555; Pump();
            require(Named<HomeCardPanel>("HomeCards").ColumnCount==1,"narrow layout fallback");
            Click(Named<Button>("BtnToggleSidebar"));
            require(Named<HomeCardPanel>("HomeCards").ColumnCount==2,"compact sidebar restores columns");
            var toggle=Named<Button>("BtnToggleSidebar");
            require(toggle.Bounds.Width==44 && toggle.Bounds.Height==30 && toggle.Bounds.Y>=13 &&
                toggle.CornerRadius.TopLeft<=10,"compact rectangular arrow fits the header");
            foreach (var name in new[]{"CompactLaunchGame","CompactVersions","CompactVersionSettings"})
                require(Named<Button>(name).CornerRadius==new CornerRadius(22),"compact action circle "+name);
            require(Named<Button>("BtnHideAddHomeCard").CornerRadius==new CornerRadius(12),"rounded hide control");
            Save("compact");
            Click(Named<Button>("BtnAddHomeCard"));
            var palette=w.OwnedWindows.Single(c=>c.Name=="HomeCardWindow");
            palette.SetRenderScaling(1.5); Pump();
            WindowChromeChecks.CheckRadius(palette,18,require,"card palette");
            require(palette.Classes.Contains("rounded"),"palette inherits corners"); Save("palette",palette);
            palette.Close(); Pump(); Click(Named<Button>("BtnToggleSidebar"));
            w.Width=1000; w.Height=640; Pump();
            var saved=LocalState.Load(temp.FullName);
            require(saved.TwoColumnHome && saved.RoundedLayout && saved.LayoutRadius==18,"preferences persisted");
            Appearance(); Click(Named<ToggleSwitch>("TwoColumnHomeSwitch")); Home(false,true,"rounded");
            Appearance(); w.ResetPage("appearance"); Pump();
            Home(false,false,"reset");
        }
        finally { w.Close(); Pump(); temp.Delete(true); }
    }
}
