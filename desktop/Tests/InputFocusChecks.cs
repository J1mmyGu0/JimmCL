using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class InputFocusChecks
{
    public static void Run(Action<bool,string> require)
    {
        void Pump(Window host)
        {
            Dispatcher.UIThread.RunJobs();
            host.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        void Wait(Window host,Func<bool> ready,string message)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 3000) { Pump(host); Thread.Sleep(5); }
            require(ready(),message);
        }
        void Press(Window host,Point point,MouseButton button = MouseButton.Left)
        {
            host.MouseMove(point);
            host.MouseDown(point,button);
            host.MouseUp(point,button);
            Pump(host);
        }
        var home = Directory.CreateTempSubdirectory("input-focus-");
        MainWindow? main = null;
        try
        {
            File.WriteAllText(Path.Combine(home.FullName,"launcher-consent.v1"),"1");
            main = new MainWindow(home.FullName,new DesktopSettings { UpdateMode = 2, Animations = false });
            main.Show();
            var prompt = main.AskInstanceText("Folder","Example");
            Pump(main);
            var card = main.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PanBorder");
            var input = card.GetVisualDescendants().OfType<TextBox>().Single();
            input.SelectAll();
            Press(main,card.TranslatePoint(new Point(12,card.Bounds.Height-15),main)!.Value);
            require(!input.IsFocused && input.SelectionStart == input.SelectionEnd,"clicking dialog padding releases its input");
            main.KeyPressQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            main.KeyReleaseQwerty(PhysicalKey.Enter,RawInputModifiers.None);
            Wait(main,() => prompt.IsCompletedSuccessfully && prompt.Result == "Example","Enter still submits an unfocused dialog field");
        }
        finally
        {
            main?.Close();
            home.Delete(true);
        }

        var field = new TextBox { Text = "Select this text" };
        var next = new TextBox { Text = "Another field" };
        var blank = new Border { Height = 40, Background = Brushes.Transparent };
        var click = new Button { Content = "Apply" };
        int clicks = 0;
        click.Click += (_,_) => clicks++;
        var scroll = new ScrollViewer { Height = 50, Content = new Border { Height = 300, Background = Brushes.White } };
        var window = new Window
        {
            Width = 368, Height = 270, Content = new StackPanel
            {
                Margin = new Thickness(12), Spacing = 8, Children = { field,next,click,blank,scroll }
            }
        };
        Point At(Control c,double x = 12) => c.TranslatePoint(new Point(x,c.Bounds.Height/2),window)!.Value;
        try
        {
            window.Show();
            window.SetRenderScaling(1.5);
            Pump(window);
            var border = field.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_BorderElement");
            var editor = field.GetVisualDescendants().OfType<TextPresenter>().Single();
            var origin = editor.TranslatePoint(default,window);
            var bounds = field.Bounds;
            Press(window,At(field));
            field.SelectAll();
            window.MouseMove(At(blank));
            Pump(window);
            var accent = (ISolidColorBrush)Application.Current!.Resources["JimmBlue"]!;
            require(field.IsFocused && border.BorderBrush is ISolidColorBrush ink && ink.Color == accent.Color &&
                ink.Opacity == 1 && border.BorderThickness == new Thickness(2),"selected input keeps a solid accent outline away from the pointer");
            require(field.Bounds == bounds && editor.TranslatePoint(default,window) == origin,"focus leaves field and text positions unchanged");
            window.MouseWheel(At(scroll),new Vector(0,-1),RawInputModifiers.None);
            Pump(window);
            require(scroll.Offset.Y > 0 && field.IsFocused && field.SelectedText == field.Text,"scrolling preserves selection");
            Press(window,At(blank));
            require(!field.IsFocused && field.SelectionStart == field.SelectionEnd && border.BorderThickness == new Thickness(1),
                "clicking blank space clears focus and selection");
            window.MouseMove(At(field));
            window.MouseDown(At(field),MouseButton.Left);
            window.MouseMove(At(field,100),RawInputModifiers.LeftMouseButton);
            window.MouseUp(At(field,100),MouseButton.Left);
            Pump(window);
            require(field.IsFocused && field.SelectionStart != field.SelectionEnd,"drag selection still works");
            Press(window,At(next));
            require(next.IsFocused && !field.IsFocused && field.SelectionStart == field.SelectionEnd,"switch editors in one press");
            next.SelectAll();
            Press(window,At(click));
            require(clicks == 1 && !next.IsFocused && next.SelectionStart == next.SelectionEnd,"button handles its click once");
            field.Focus();
            field.SelectAll();
            Press(window,At(field,32),MouseButton.Right);
            require(field.ContextFlyout?.IsOpen == true && field.SelectedText == field.Text,"text menu keeps its selection");
            field.ContextFlyout?.Hide();
        }
        finally { window.Close(); }
    }
}
