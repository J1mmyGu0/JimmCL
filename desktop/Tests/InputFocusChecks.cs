using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
            File.WriteAllText(Path.Combine(home.FullName,"launcher-consent.v2"),"1");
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

        foreach (double scale in new[] { 1.0, 1.5 })
            CheckEditableCombo(scale,require);
    }

    static void CheckEditableCombo(double scale, Action<bool,string> require)
    {
        var combo = new ComboBox
        {
            IsEditable = true, IsTextSearchEnabled = false, Text = "Player",
            ItemsSource = new[] { "Player", "Maple" }, Height = 28,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
        };
        var window = new Window
        {
            Width = 288, Height = 60, Background = Brushes.White,
            Content = new Border { Padding = new Thickness(14,16), Child = combo }
        };
        try
        {
            window.Show();
            window.SetRenderScaling(scale);
            window.UpdateLayout();
            using var initial = window.CaptureRenderedFrame();
            var editor = combo.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "PART_EditableTextBox");
            // Inspect the final brushes independently of the headless animation clock.
            editor.Transitions = null;
            var text = combo.TranslatePoint(new Point(30,14),window)!.Value;
            var arrow = combo.TranslatePoint(new Point(combo.Bounds.Width-12,14),window)!.Value;
            window.MouseMove(text);
            CheckOutline("text");
            require(editor.IsPointerOver && !editor.IsFocused,"hover reaches the player name without focusing");
            window.MouseMove(arrow);
            CheckOutline("arrow");
            require(combo.IsPointerOver && !editor.IsPointerOver,"hover moves from the editor to the arrow");
            window.MouseMove(text);
            window.MouseDown(text,MouseButton.Left);
            window.MouseUp(text,MouseButton.Left);
            window.MouseMove(new Point(2,2));
            editor.SelectAll();
            window.KeyTextInput("Maple");
            CheckOutline("focus");
            require(combo.Text == "Maple","typing updates the player name");
            require(editor.IsFocused && !combo.IsPointerOver,"player name keeps keyboard focus after pointer exit");
            window.MouseMove(arrow);
            window.MouseDown(arrow,MouseButton.Left);
            window.MouseUp(arrow,MouseButton.Left);
            require(combo.IsDropDownOpen,"arrow still opens the name list");
        }
        finally { window.Close(); }

        void CheckOutline(string state)
        {
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("missing combo frame");
            if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
                using var file = File.Create(Path.Combine(folder,$"combo-{state}-{scale*100}.png"));
                frame.Save(file,new PngBitmapEncoderOptions());
            }
            using var buffer = frame.Lock();
            var origin = combo.TranslatePoint(default,window)!.Value;
            int Pixel(double x, double y) => Marshal.ReadInt32(buffer.Address,
                (int)((origin.Y+y)*scale)*buffer.RowBytes + (int)((origin.X+x)*scale)*4);
            // The arrow strip is outside the editor. Compare both the edge and
            // the row just inside it to catch a missing edge or a second frame.
            double middle = combo.Bounds.Width/2, right = combo.Bounds.Width-12;
            foreach (bool top in new[] { true, false })
            {
                double edge = top ? 0.5 : combo.Bounds.Height-0.5;
                double inside = top ? 1.75 : combo.Bounds.Height-1.75;
                require(Pixel(middle,edge) == Pixel(right,edge) && Pixel(middle,edge) != Pixel(middle,5) &&
                    Pixel(middle,inside) == Pixel(right,inside),
                    $"editable combo outline mismatch at {state}, {scale}x, y={edge}");
            }
        }
    }
}
