using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using PCL;

internal static class Program
{
    private static readonly Type Theme = typeof(FormMain).Assembly.GetType("PCL.ModSecret", true);
    private static readonly BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static int checks;

    private static object Field(string name) => Theme.GetField(name, Flags).GetValue(null);
    private static void Refresh(int id = -1) => Theme.GetMethod("ThemeRefresh", Flags).Invoke(null, new object[] { id });
    private static void Check(bool result, string label)
    {
        if (!result) throw new Exception("FAILED: " + label);
        checks++;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            MeloongCore.Main.Init("PCLThemePortTests");
            // Initialize real application resources without invoking startup,
            // login, game discovery or any game launch code.
            var app = (System.Windows.Application)Activator.CreateInstance(typeof(PCL.Application), true);
            typeof(PCL.Application).GetMethod("InitializeComponent").Invoke(app, null);
            if (args.Length > 0 && args[0] == "--read-persisted")
            {
                Check(Settings.Get<int>("UiLauncherTheme") == 14, "theme survives a fresh process");
                Check(Settings.Get<int>("UiLauncherHue") == 317, "hue survives a fresh process");
                Check(Settings.Get<int>("UiLauncherSat") == 63, "saturation survives a fresh process");
                Check(Settings.Get<int>("UiLauncherLight") == 27, "lightness survives a fresh process");
                Check(Settings.Get<int>("UiLauncherDelta") == 155, "gradient survives a fresh process");
                Refresh(Settings.Get<int>("UiLauncherTheme"));
                Check((int)Field("ColorHue") == 317 && (int)Field("ColorLightAdjust") == 7, "startup applies saved palette");
            }
            else
            {
                Settings.Set("UiLauncherTheme", 0);
                // HSL parameters recovered from the supplied Beta's ThemeRefresh.
                int[,] palettes = {
                    {0,210,85,0}, {1,180,50,0}, {2,130,40,0}, {3,75,50,0},
                    {4,35,30,0}, {5,225,10,-20}, {6,345,70,15}, {7,285,50,0},
                    {8,50,65,10}, {9,25,75,5}, {10,5,70,-5}, {11,230,60,-5},
                    {13,290,50,0}, {42,225,60,-15}
                };
                for (int row = 0; row < palettes.GetLength(0); row++)
                {
                    int id = palettes[row, 0];
                    Refresh(id);
                    Check((int)Field("ThemeNow") == id, "theme ID " + id);
                    Check((int)Field("ColorHue") == palettes[row, 1], "hue " + id);
                    Check((int)Field("ColorSat") == palettes[row, 2], "saturation " + id);
                    Check((int)Field("ColorLightAdjust") == palettes[row, 3], "lightness " + id);
                    for (int color = 1; color <= 8; color++)
                    {
                        var brush = (SolidColorBrush)app.Resources["ColorBrush" + color];
                        Check(brush.Color == (Color)app.Resources["ColorObject" + color], "brush/object synchronization " + id + "/" + color);
                        Check(brush.Color.A == 255, "opaque palette " + id + "/" + color);
                    }
                }
                foreach (int id in new[] {5,6,7,8,9,10,11,12,13,42})
                {
                    var resource = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Plain Craft Launcher 2;component/Images/Themes/" + id + ".png"));
                    Check(resource != null && resource.Stream.Length > 100, "embedded title texture " + id);
                    resource.Stream.Dispose();
                }
                Refresh(12);
                int before = (int)Field("ColorHue");
                for (int i = 0; i < 200; i++)
                {
                    Refresh();
                    int hue = (int)Field("ColorHue");
                    Check(hue >= 0 && hue < 360, "animated hue wraps correctly");
                }
                Check((int)Field("ColorHue") != before, "animated palette changes");
                Settings.Set("UiLauncherHue", 317);
                Settings.Set("UiLauncherSat", 63);
                Settings.Set("UiLauncherLight", 27);
                Settings.Set("UiLauncherDelta", 155);
                Settings.Set("UiLauncherTheme", 14);
                Refresh();
                Check((int)Field("ColorHue") == 317 && (int)Field("ColorSat") == 63 && (int)Field("ColorLightAdjust") == 7, "custom HSL");
                Check(((MeloongCore.OneOf<int, int[]>)Field("ColorHueTopbarDelta")).AsT1() == 65, "custom gradient");
                Refresh(12);
                Check(((MeloongCore.OneOf<int, int[]>)Field("ColorHueTopbarDelta")).AsT1() == 0, "custom gradient does not leak into animated theme");
                Refresh(999);
                Check((int)Field("ThemeNow") == 0 && (int)Field("ColorHue") == 210, "invalid theme fallback");
                Refresh(14);
            }
            Console.WriteLine("PASS: " + checks + " checks");
            app.Shutdown();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
