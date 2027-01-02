using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class StartupLogChecks
{
    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool, string> require)
    {
        require(!new DesktopSettings().SaveStartupLog, "New profiles default to no startup logging");
        Check(1);
        Check(1.5);

        void Check(double scale)
        {
            var data = Directory.CreateTempSubdirectory("jimmcl-startup-log-");
            MainWindow? host = null;
            try
            {
                string root = data.FullName;
                File.WriteAllText(Path.Combine(root, "desktop.json"), """{"LegacyFoldersScanned":true}""");
                var settings = LocalState.Load(root);
                require(!settings.SaveStartupLog, "An existing profile without the setting stays opted out");
                settings.Language = "zh-CN";
                settings.Animations = false;
                settings.UpdateMode = 2;
                settings.UpdateRelease = settings.UpdateSnapshot = false;
                settings.PreferMicrosoft = false;
                settings.OfflineName = "LocalFixture";
                settings.HomeCards = [];
                if (scale == 1.5)
                {
                    settings.RoundedLayout = true;
                    settings.CommunityTheme = MainWindow.BuiltInAppearance(true, true, 18);
                    settings.WindowShape = settings.CommunityTheme.WindowShape!;
                }
                LocalState.Save(root, settings);
                File.WriteAllBytes(Path.Combine(root, MainWindow.LauncherConsentFileName), [1]);
                string marker = Path.Combine(root, "lunarclient.fixture");
                File.WriteAllBytes(marker, []);
                File.WriteAllBytes(Path.Combine(root, "clients-settings.json"),
                    JsonSerializer.SerializeToUtf8Bytes(new { lunarLauncher = marker }));

                string folder = StartupTrace.LogFolder(root);
                string relative = Path.GetRelativePath(root, folder);
                require(!Path.IsPathRooted(relative) && relative != "." && !relative.StartsWith("..", StringComparison.Ordinal),
                    "Startup logs stay inside the isolated profile");
                string[] Files() => Directory.Exists(folder) ? Directory.GetFiles(folder) : [];
                void Launch()
                {
                    StartupTrace.Begin();
                    try
                    {
                        StartupTrace.Step("platform");
                        StartupTrace.Configure(root, LocalState.Load(root).SaveStartupLog);
                        StartupTrace.Step("opened");
                        try { throw new InvalidOperationException("PRIVATE_INNER " + root); }
                        catch (InvalidOperationException error)
                        {
                            StartupTrace.Failure(new Exception("PRIVATE_OUTER LocalFixture", error));
                        }
                    }
                    finally { StartupTrace.Finish(); }
                }
                Launch();
                require(Files().Length == 0, "Disabled logging writes no file, including on a startup failure");

                var window = host = new MainWindow(root, settings, new Offline())
                    { Width = 924, Height = scale == 1.5 ? 578 : 603 };
                void Pump(int ms = 30)
                {
                    var clock = Stopwatch.StartNew();
                    do
                    {
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Thread.Sleep(3);
                    } while (clock.ElapsedMilliseconds < ms);
                }
                void Wait(Func<bool> condition, string step)
                {
                    var timer = Stopwatch.StartNew();
                    do { Pump(16); } while (!condition() && timer.ElapsedMilliseconds < 4500);
                    require(condition(), $"Startup log settings {scale}x {step}");
                }
                IEnumerable<T> Visible<T>() where T : Control =>
                    window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
                bool Home() => Visible<Button>().Any(b => b.Content as string == "版本选择");
                ToggleButton OpenSettings()
                {
                    window.OpenPage("system");
                    Wait(() => Visible<ToggleButton>().Any(b => b.Name == "SaveStartupLog"), "open Other settings");
                    var toggle = Visible<ToggleButton>().Single(b => b.Name == "SaveStartupLog");
                    toggle.GetVisualAncestors().OfType<ScrollViewer>().First().ScrollToEnd();
                    Pump(100);
                    return toggle;
                }
                void Click(ToggleButton toggle, bool expected)
                {
                    var point = toggle.TranslatePoint(new Point(10, toggle.Bounds.Height / 2), window)!.Value;
                    window.MouseMove(point);
                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                    window.MouseMove(new Point(18, 20));
                    Wait(() => toggle.IsChecked == expected && settings.SaveStartupLog == expected, "toggle " + expected);
                    require(LocalState.Load(root).SaveStartupLog == expected, "The change survives a reload from disk");
                }

                window.SetRenderScaling(scale);
                window.Show();
                Wait(Home, "launch page ready");
                var toggle = OpenSettings();
                require(toggle.IsChecked == false && toggle.IsEffectivelyEnabled && window.GlassFinish == (scale == 1.5),
                    "The default checkbox is clear in standard and glass settings");
                Click(toggle, true);
                require(Files().Length == 0, "Opting in applies to the next launch");
                Launch();
                string first = Files().Single();
                string text = File.ReadAllText(first);
                int platform = text.IndexOf("platform", StringComparison.Ordinal);
                require(platform >= 0 && text.IndexOf("opened", StringComparison.Ordinal) > platform &&
                    text.Contains(nameof(InvalidOperationException)), "Early stages and the exception type are flushed before Finish returns");
                require(!text.Contains("PRIVATE_") && !text.Contains("LocalFixture") && !text.Contains(root, StringComparison.OrdinalIgnoreCase),
                    "Exception messages, account names and profile paths stay out of the startup log");
                Launch();
                var prior = Files().ToDictionary(p => p, File.ReadAllText);
                require(prior.Count == 2 && prior[first] == text && prior.Values.All(s => s.Contains("opened") && !s.Contains("PRIVATE_")),
                    "Consecutive launches produce separate files and leave the first log intact");

                window.ShowHome();
                Wait(Home, "leave settings");
                toggle = OpenSettings();
                require(toggle.IsChecked == true, "Reopening settings restores the persisted opt-in");
                var open = Visible<Button>().Single(b => b.Name == "OpenStartupLogs");
                var card = toggle.GetVisualAncestors().OfType<MyCard>().First();
                var export = card.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "导出设置");
                double Y(Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), window)!.Value.Y;
                require(open.GetVisualAncestors().Contains(card) && open.IsEffectivelyEnabled &&
                    Math.Abs(Y(toggle) - Y(open)) < 4 && Y(toggle) > 42 && Y(open) < Y(export) && Y(export) < window.Bounds.Height,
                    "The startup-log toggle and folder button share a visible row above settings export");
                if (Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR") is { Length: > 0 } output)
                {
                    Directory.CreateDirectory(output);
                    using var frame = window.CaptureRenderedFrame()!;
                    using var file = File.Create(Path.Combine(output, $"startup-log-settings-{scale * 100:0}.png"));
                    frame.Save(file, new PngBitmapEncoderOptions());
                }

                Click(toggle, false);
                Launch();
                require(Files().Length == prior.Count && prior.All(p => File.ReadAllText(p.Key) == p.Value),
                    "Turning logging off creates no new file and preserves all existing logs");
            }
            finally
            {
                host?.Close();
                Dispatcher.UIThread.RunJobs();
                data.Delete(true);
            }
        }
    }
}
