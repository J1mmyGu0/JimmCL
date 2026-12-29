using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;

internal static class TriviaChecks
{
    internal static void Run(Action<bool,string> require)
    {
        const string endpoint = "https://mkss-services.awaeric.xyz/categories";
        const string a = endpoint + "/a_trivia", b = endpoint + "/b_issues";
        const string index = """["a_trivia","../other","b_issues","b_issues","c_wayback","d_official"]""";
        const string trivia = """
            {"name":"Powder Snow","logo":"../ignore","sources":[null,{"author":"Skip","title":42},
             {"title":"First","author":"Writer","content":"Line one\nLine two"},
             {"title":"Second","author":"Other","content":"<local:MyButton EventType='download'/>"}]}
            """;
        const string issue = """
            {"name":"Firefly Bush","sources":[{"title":"Quirk","author":"","content":"A single fact"}]}
            """;
        var folder = Directory.CreateTempSubdirectory("jimmcl-trivia-");
        var host = new Window { Width = 300, Height = 410 };
        var calls = new ConcurrentQueue<string>();
        var previous = MainWindow.CommunityFixture;
        MainWindow? main = null;
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            host.UpdateLayout();
        }
        void Wait(Func<bool> done,string reason)
        {
            var timer = Stopwatch.StartNew();
            do { Pump(); Thread.Sleep(5); }
            while (!done() && timer.Elapsed < TimeSpan.FromSeconds(4));
            require(done(),reason);
        }
        IEnumerable<T> Shown<T>() where T : Control =>
            host.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
        bool Has(string text) => Shown<TextBlock>().Any(t => t.Text == text);
        Button? Find(string name) => Shown<Button>().SingleOrDefault(b => b.Name == name);
        static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            int indexReads = 0, issueReads = 0;
            MainWindow.CommunityFixture = url =>
            {
                calls.Enqueue(url);
                return url switch
                {
                    endpoint => Interlocked.Increment(ref indexReads) == 1 ? """["../other"]""" : index,
                    a => trivia,
                    b => Interlocked.Increment(ref issueReads) == 1 ? new string(' ',65537) + issue : issue,
                    _ => throw new InvalidDataException()
                };
            };
            var settings = LocalState.Load(folder.FullName);
            settings.Animations = false;
            settings.UpdateMode = 2;
            settings.Language = "en-US";
            settings.HomeCards = [new("mc-facts",Hidden:true)];
            main = new MainWindow(folder.FullName,settings);
            host.Content = main.CommunityTrivia();
            host.Show();
            Pump();
            require(calls.IsEmpty,"hidden trivia settings suppress requests");
            settings.HomeCards[0] = new("mc-facts");
            var parent = new Border { Child = main.CommunityTrivia(), IsVisible = false };
            host.Content = parent;
            Pump();
            require(calls.IsEmpty,"a hidden trivia ancestor suppresses requests");
            parent.IsVisible = true;
            Wait(() => Find("RetryTrivia") != null,"unknown category keys offer retry without fetching their paths");
            Press(Find("RetryTrivia")!);
            Wait(() => Has("First") && Has("Writer") && Has("Line one\nLine two"),"show title, author and multiline fact");
            require(calls.SequenceEqual([endpoint,endpoint,a]) && Has("Powder Snow") && Has("awaEric233 · MKSS.Next"),
                "only the first category loads and source attribution is visible");
            var tabs = Shown<Button>().Where(x => x.Name?.StartsWith("Trivia_") == true).ToArray();
            require(tabs.Length == 4 && tabs.All(t => t.Bounds.Width > 0 && t.Bounds.Right <= 300),
                "unique category controls fit a narrow trivia card");
            Press(Find("NextTrivia")!);
            require(Has("Second") && Has("<local:MyButton EventType='download'/>") && calls.Count == 3,
                "Next displays literal text from memory without rendering downloaded markup");
            Press(Find("NextTrivia")!);
            require(Has("First"),"trivia wraps to the first item");
            Press(Find("Trivia_b_issues")!);
            Wait(() => Find("RetryTrivia") != null,"oversized trivia response offers retry");
            Press(Find("RetryTrivia")!);
            Wait(() => Has("Quirk") && Has("Anonymous") && Find("NextTrivia") == null,
                "keep anonymous contributions and omit a redundant Next action for a single fact");
            Press(Find("Trivia_a_trivia")!);
            require(Has("First") && calls.SequenceEqual([endpoint,endpoint,a,b,b]),"category switches reuse recent content");
            var detached = Find("Trivia_c_wayback")!;
            host.Content = null;
            Pump();
            Press(detached);
            host.Content = main.CommunityTrivia();
            Pump();
            require(Has("First") && calls.Count == 5,"detached trivia cannot fetch and remounts reuse the memory cache");
        }
        finally
        {
            host.Close();
            main?.Close();
            MainWindow.CommunityFixture = previous;
            Dispatcher.UIThread.RunJobs();
            folder.Delete(true);
        }
    }
}
