using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class HomeRowStabilityChecks
{
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    internal static void Run(Action<bool,string> require)
    {
        var dir = Directory.CreateTempSubdirectory("jimmcl-home-rows-");
        var previousClock = MainWindow.NavigationClockFixture;
        var previousMotion = MainWindow.GlassReducedMotionFixture;
        MainWindow? host = null;
        double clock = 0;
        int frame = 0;
        const double step = 1000d/60;
        string? frames = Environment.GetEnvironmentVariable("JIMMCL_HOME_DRAG_FRAMES");
        string? captures = Environment.GetEnvironmentVariable("JIMMCL_CAPTURE_DIR");
        try
        {
            var game = dir.CreateSubdirectory("game").FullName;
            var theme = MainWindow.BuiltInAppearance(true,true,18);
            var settings = new DesktopSettings
            {
                Language = "zh-CN", Root = game, OfflineName = "Player", LegacyFoldersScanned = true,
                Animations = true, ShowStartupLogo = false, UpdateMode = 2, UpdateRelease = false, UpdateSnapshot = false,
                Theme = 42, RoundedLayout = true, LayoutRadius = 18, CommunityTheme = theme, WindowShape = theme.WindowShape!,
                TwoColumnHome = true, CollapsedSidebars = ["home"],
                HomeCards = [new("shortcuts"),new("friends"),new("version"),new("playtime")]
            };
            File.WriteAllBytes(Path.Combine(dir.FullName,MainWindow.LauncherConsentFileName),[1]);
            var marker = Path.Combine(dir.FullName,"lunarclient.fixture");
            File.WriteAllBytes(marker,[]);
            File.WriteAllBytes(Path.Combine(dir.FullName,"clients-settings.json"),JsonSerializer.SerializeToUtf8Bytes(new { lunarLauncher = marker }));
            MainWindow.GlassReducedMotionFixture = () => false;
            MainWindow.NavigationClockFixture = () => clock;
            var w = host = new MainWindow(dir.FullName,settings,new Offline()) { Width = 831, Height = 500 };
            void Tick()
            {
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
                clock += step;
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
            }
            void Save(string? folder,string name)
            {
                if (string.IsNullOrWhiteSpace(folder)) return;
                Directory.CreateDirectory(folder);
                using var image = w.CaptureRenderedFrame()!;
                using var file = File.Create(Path.Combine(folder,name+".png"));
                image.Save(file,new PngBitmapEncoderOptions());
            }
            void Film(int count = 1)
            {
                for (int i=0; i<count; i++)
                {
                    Tick(); Tick();
                    Save(frames,$"frame-{frame++:000}");
                }
            }
            Rect Bounds(Control c) => new(c.TranslatePoint(default,w)!.Value,c.Bounds.Size);
            w.SetRenderScaling(1.5);
            w.Show();
            var entrance = w.WaitForWindowEntranceAsync(default);
            var timer = Stopwatch.StartNew();
            while ((!entrance.IsCompleted || timer.ElapsedMilliseconds < 900) && timer.ElapsedMilliseconds < 5000)
            { Tick(); Thread.Sleep(4); }
            var panel = w.GetVisualDescendants().OfType<HomeCardPanel>().Single(c => c.Name == "HomeCards");
            var board = panel.Children.Cast<MyCard>().ToArray();
            static string Kind(Control c) => ((HomeCardSpec)c.Tag!).Kind;
            require(entrance.IsCompletedSuccessfully && w.GlassFinish && panel.ColumnCount == 2 &&
                Math.Abs(w.Bounds.Width-831)<1 && Math.Abs(w.Bounds.Height-500)<1 && w.RenderScaling==1.5 &&
                w.GetVisualDescendants().OfType<Button>().Any(x => x.Name == "CompactLaunchGame" && x.IsEffectivelyVisible) &&
                board.Select(Kind).SequenceEqual(["shortcuts","friends","version","playtime"]),
                $"glass home starts in two rows at {w.Bounds.Size}, 150%, with a compact sidebar");
            var friends = board[1];
            var handle = friends.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "MoveHomeCard");
            var start = Bounds(handle).Center;
            var pickup = Bounds(friends).Size;
            var last = Bounds(board[3]);
            var end = new Point(last.Left + last.Width*.78,last.Top + last.Height*.71);
            var origin = Bounds(board[2]);
            var grab = start - Bounds(friends).Position;
            int detachments = 0;
            foreach (var card in board) card.DetachedFromVisualTree += (_,_) => detachments++;
            require(new Rect(w.Bounds.Size).Contains(end),"bottom right drop point is visible");
            w.MouseMove(start);
            Film(6);
            w.MouseDown(start,MouseButton.Left);
            var lift = start + new Vector(-8,8);
            w.MouseMove(lift,RawInputModifiers.LeftMouseButton);
            Film(5);
            require(friends.ZIndex > board[0].ZIndex && friends.IsAttachedToVisualTree() &&
                friends.Children.OfType<Border>().Any(b => b.BorderThickness.Top > 0 && b.BorderBrush != null && !b.IsHitTestVisible),
                "the original friends card is lifted with a visible outline");
            var slide = new List<double>();
            for (int i=1; i<=24; i++)
            {
                double t = .5 - .5 * Math.Cos(Math.PI*i/24);
                var point = new Point(lift.X+(end.X-lift.X)*t,lift.Y+(end.Y-lift.Y)*t);
                w.MouseMove(point,RawInputModifiers.LeftMouseButton);
                Film();
                var anchor = Bounds(friends).Position + grab;
                require(Math.Abs(anchor.X-point.X)<1.5 && Math.Abs(anchor.Y-point.Y)<1.5 && friends.Opacity>.95,
                    $"real card follows the pointer on drag frame {i}: {anchor} vs {point}");
                slide.Add(Bounds(board[2]).Left);
            }
            Film(7);
            require(Bounds(friends).Size == pickup && ToolTip.GetTip(handle) == null &&
                panel.ZIndex > w.GetVisualDescendants().OfType<MyCard>().Single(c => c.Name == "HomeAddCard").ZIndex,
                "a moving card retains its size and stays above Add cards with no tooltip");
            Save(captures,"home-rows-drag");
            var slid = Bounds(board[2]);
            require(slid.Top < origin.Top && slid.Left > origin.Left+100 &&
                slide.Count(x => x>origin.Left+1 && x<slid.Left-1) >= 2 && detachments == 0 &&
                settings.HomeCards[1].Kind == "friends","neighbour slides into the upper row without swapping the stored order early");
            w.MouseUp(end,MouseButton.Left);
            // Measure every render tick, not just the first and last snapshots.
            // A late size animation can restart indefinitely even at a fixed cursor.
            var samples = new List<Rect[]>();
            var expected = new[] { board[0],board[2],board[3],friends };
            timer.Restart();
            for (int i=1; i<=216; i++)
            {
                Tick();
                if (i <= 48 && i%2 == 0) Save(frames,$"frame-{frame++:000}");
                if (i>=27) samples.Add(expected.Select(Bounds).ToArray());
                int delay = (int)(i*step - timer.Elapsed.TotalMilliseconds);
                if (delay>0) Thread.Sleep(delay);
            }
            Save(captures,"home-rows-settled");
            static bool Same(double a,double b) => Math.Abs(a-b) < .25;
            static bool Aligned(Rect a,Rect b) => Same(a.Top,b.Top) && Same(a.Bottom,b.Bottom) && Same(a.Height,b.Height);
            // Collect all frames before the first assertion so a failing baseline
            // still shows the size range and how long the movement persisted.
            static string Span(IEnumerable<double> values) => $"{values.Min():0.##}..{values.Max():0.##}";
            Console.WriteLine($"Home after release, 450..3600 ms, {samples.Count} samples (DIP). " +
                $"Row 1 heights {Span(samples.Select(r=>r[0].Height))}, {Span(samples.Select(r=>r[1].Height))}. " +
                $"Row 2 top {Span(samples.Select(r=>r[2].Top))}, bottom {Span(samples.Select(r=>r[2].Bottom))}. " +
                $"Frames with uneven edges {samples.Count(r=> !Aligned(r[0],r[1]) || !Aligned(r[2],r[3]))}.");
            for (int i=0; i<samples.Count; i++)
            {
                var row = samples[i];
                require(Aligned(row[0],row[1]) && Aligned(row[2],row[3]) && row[0].Bottom < row[2].Top &&
                    row[0].Right < row[1].Left && row[2].Right < row[3].Left &&
                    row.Zip(samples[0],Aligned).All(v => v),
                    $"home row edges are uneven or shifted {(i+27)*step:0} ms after drop: {string.Join(" / ",row)}");
            }
            require(panel.Children.SequenceEqual(expected) && detachments == 0 && friends.ZIndex == board[0].ZIndex &&
                ToolTip.GetTip(handle) != null &&
                LocalState.Load(dir.FullName).HomeCards.Select(c => c.Kind).SequenceEqual(expected.Select(Kind)),
                "drop keeps the original controls and persists shortcuts, version, playtime, friends");
        }
        finally
        {
            MainWindow.NavigationClockFixture = previousClock;
            MainWindow.GlassReducedMotionFixture = previousMotion;
            if (host != null) { host.Hide(); host.Close(); Dispatcher.UIThread.RunJobs(); }
            dir.Delete(true);
        }
    }
}
