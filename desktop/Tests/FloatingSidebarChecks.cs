using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class FloatingSidebarChecks
{
    internal static void Run(Action<bool,string> require)
    {
        foreach(double scale in new[]{1d,1.5d}) Check(scale,require);
    }
    static void Check(double scale,Action<bool,string> require)
    {
        var folder=Directory.CreateTempSubdirectory("jimmcl-floating-side-");
        var settings=new DesktopSettings { Language="en-US", Root=Path.Combine(folder.FullName,"game"), Animations=false,
            ShowStartupLogo=false,UpdateMode=2,WindowShape=new(){FloatingSidebar=true},
            HomeCards=[new("custom","Content","<TextBlock Text=\"Native page content\"/>")] };
        Directory.CreateDirectory(settings.Root);
        File.WriteAllBytes(Path.Combine(folder.FullName,MainWindow.LauncherConsentFileName),[1]);
        var window=new MainWindow(folder.FullName,settings);
        window.SetRenderScaling(scale);
        void Pump(int milliseconds=80)
        {
            var clock=Stopwatch.StartNew();
            do { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(3); }
            while(clock.ElapsedMilliseconds<milliseconds);
        }
        T Named<T>(string name) where T:Control => window.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name && c.IsEffectivelyVisible);
        Border Frame()=>Named<Border>("FloatingSidebarFrame");
        void Click(string name)
        {
            var button=Named<Button>(name);
            var point=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;
            window.MouseMove(point); window.MouseDown(point,MouseButton.Left); window.MouseUp(point,MouseButton.Left); Pump();
        }
        void CheckFrame(string stage)
        {
            var frame=Frame(); var pane=(Control)frame.Parent!;
            var arrow=Named<Button>("BtnToggleSidebar");
            require(arrow.Bounds.Width>arrow.Bounds.Height && arrow.CornerRadius.TopLeft<arrow.Bounds.Height/2 &&
                arrow.Bounds.Left>=frame.Bounds.Left+5 && arrow.Bounds.Right<=frame.Bounds.Right-5 &&
                arrow.Bounds.Top>=frame.Bounds.Top+5 && arrow.Bounds.Bottom<=50-5,
                "rectangular toggle fits inside the floating header: "+stage+" "+arrow.Bounds+" in "+frame.Bounds);
            require(frame.CornerRadius==new CornerRadius(window.LayoutRadius) && frame.Background is ISolidColorBrush { Color.A:255 },"floating sidebar is an opaque four-corner card independent of glass");
            require(frame.Bounds.X>=8 && frame.Bounds.Y>=8 && frame.Bounds.Right<=pane.Bounds.Width-8+.5 && frame.Bounds.Bottom<=pane.Bounds.Height-8+.5,
                "sidebar surface is separated from all four outer edges without increasing its column");
            require(!window.GetVisualDescendants().OfType<Border>().Single(c=>c.Name=="RectLeftBackground").IsVisible,
                "flush sidebar backing stays hidden behind the independent card");
            if(Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is {Length:>0} output)
            {
                Directory.CreateDirectory(output);
                using var image=window.CaptureRenderedFrame()!;
                using var file=File.Create(Path.Combine(output,$"floating-sidebar-{scale*100:0}-{stage}.png")); image.Save(file,new PngBitmapEncoderOptions());
            }
        }
        try
        {
            window.Show(); Pump(150);
            require(settings.CommunityTheme==null,"floating sidebar works with the ordinary blue theme");
            CheckFrame("home");
            var wide=((Control)Frame().Parent!).Bounds.Width;
            Click("BtnToggleSidebar"); CheckFrame("home-compact");
            foreach(string action in new[]{"CompactLaunchGame","CompactVersions"})
            {
                var button=Named<Button>(action);
                require(button.Width==button.Height && button.CornerRadius==new CornerRadius(button.Height/2),"compact action hit targets are circular in floating mode: "+action);
            }
            require(((Control)Frame().Parent!).Bounds.Width==72,"home collapse preserves the existing 72 DIP column");
            Click("BtnToggleSidebar");
            require(Math.Abs(((Control)Frame().Parent!).Bounds.Width-wide)<1,"home expansion restores its original width");
            window.OpenPage("language"); Pump(); CheckFrame("settings");
            require(Named<ComboBox>("PresentationLanguage").IsEffectivelyEnabled,"native language page remains usable beside the floating navigation");
            Click("NavigationItem_appearance"); require(Named<Button>("NavigationItem_appearance").Classes.Contains("current"),"floating sidebar retains actual navigation click targets");
            Click("BtnToggleSidebar"); CheckFrame("settings-compact");
            var arrow=Named<Button>("BtnToggleSidebar");
            var first=window.GetVisualDescendants().OfType<Button>().Where(b=>b.IsEffectivelyVisible &&
                b.Name?.StartsWith("NavigationItem_")==true).Min(b=>b.TranslatePoint(default,window)!.Value.Y);
            require(arrow.TranslatePoint(new Point(0,arrow.Bounds.Height),window)!.Value.Y<=first-4,
                "collapsed arrow stays centred inside its header with space above the first item");
            ThemeStyles.Apply(window,new CommunityTheme { Styles=[new() { Selector="Button#BtnToggleSidebar",
                Setters=new() { ["MinHeight"]="44", ["CornerRadius"]="32", ["Margin"]="0" } }] });
            Pump(); CheckFrame("settings-styled");
            ThemeStyles.Apply(window,null);
            Click("NavigationItem_language"); require(Named<Button>("NavigationItem_language").Classes.Contains("current"),"collapsed floating icons still navigate");
            Click("BtnToggleSidebar"); window.Width=810; window.Height=470; Pump(); CheckFrame("minimum");
            var page=window.GetVisualDescendants().OfType<JimmCL.Desktop.Navigation.PageViewport>().Single();
            require(Frame().TranslatePoint(new Point(Frame().Bounds.Width,0),window)!.Value.X <= page.TranslatePoint(default,window)!.Value.X,
                "floating sidebar never overlaps the page at the minimum window size");
            window.KeyPressQwerty(PhysicalKey.F12,RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.F12,RawInputModifiers.None); Pump();
            CheckFrame("f12");
            settings.WindowShape.FloatingSidebar=false; window.ResetPage("appearance"); Pump();
            require(!window.GetVisualDescendants().OfType<Border>().Any(c=>c.Name=="FloatingSidebarFrame" && c.IsEffectivelyVisible),"reset restores the built-in flush sidebar");
        }
        finally {window.Close(); Pump(); folder.Delete(true);}
    }
}
