using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Themes;

internal static class ThemeStyleChecks
{
    sealed class ClassicDialog : Border;
    internal static void Run(Action<bool, string> require)
    {
        ThemeStyleRule Rule(string selector, string key, string value) => new() { Selector = selector, Setters = new() { [key] = value } };
        void Reject(ThemeStyleRule rule)
        {
            try { ThemeStyles.Validate([rule]); require(false, "unsafe theme style accepted"); }
            catch (InvalidDataException) { require(true, "unsafe theme style rejected"); }
        }
        Reject(Rule("Button", "IsVisible", "false")); Reject(Rule("Button", "IsEnabled", "false"));
        Reject(Rule("Button", "Foreground", "#ff0000")); Reject(Rule("Button", "Background", "url(https://example.org/x)"));
        Reject(Rule("Button /template/ Border", "Margin", "2")); Reject(Rule("Process", "Margin", "2"));
        Reject(Rule("Button", "Opacity", "0")); Reject(Rule("Button", "FontSize", "NaN"));
        Reject(Rule("Button", "Margin", "-100")); Reject(Rule("Button", "MaxWidth", "1"));
        Reject(Rule("Button", "FontWeight", "Execute"));
        var button = new Button { Name = "ThemeFixture", Content = "Preview", Padding = new Thickness(7), FontSize = 13 };
        var protectedButton = new Button { Content = "Confirm", Padding = new Thickness(9) };
        var cardButton = new Button { Content = "Card content", Padding = new Thickness(5) };
        var card = new MyCard { Child = cardButton, Padding = new Thickness(11) };
        card.ApplyMaterial(new MaterialOptions { Kind = "glass" });
        var panel = new StackPanel { Children = { button, card, new ClassicDialog { Child = protectedButton } } };
        var window = new Window { Width = 500, Height = 400, Content = panel };
        void Pump()
        {
            var timer = Stopwatch.StartNew();
            do { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(3); }
            while (timer.ElapsedMilliseconds < 70);
        }
        try
        {
            window.Show(); Pump();
            var cardSurface = card.GetVisualDescendants().OfType<Border>().Single(c => c.GetType().Name == "CardSurface");
            var materialBackground = cardSurface.Background;
            var theme = new CommunityTheme { Styles = [Rule("Button", "Padding", "20,10"), Rule("Button#ThemeFixture", "FontSize", "19"),
                Rule("Button.primary", "BorderBrush", "accent"), Rule("StackPanel", "Spacing", "18"), Rule("MyCard", "Padding", "16"),
                Rule("Border", "Background", "white")] };
            ThemeStyles.Apply(window, theme); Pump();
            require(button.Padding == new Thickness(20, 10) && button.FontSize == 19 && panel.Spacing == 18, "theme rules affect code-created controls with existing local values");
            require(protectedButton.Padding == new Thickness(9), "theme cannot restyle confirmation dialog actions");
            require(cardButton.Padding == new Thickness(20, 10) && card.Padding == new Thickness(16), "card contents and explicit card padding remain customizable");
            require(ReferenceEquals(cardSurface.Background, materialBackground), "broad border rules preserve the dedicated card material surface");
            try { ThemeStyles.Apply(window, new CommunityTheme { Styles = [Rule("Button", "Opacity", "0")] }); }
            catch (InvalidDataException) { }
            require(button.FontSize == 19, "invalid preview keeps the previous active style");
            button.Classes.Add("primary"); Pump();
            require(ReferenceEquals(button.BorderBrush, Application.Current!.Resources["JimmBlue"]), "class selector uses the active blue palette token");
            var previewAccent = new SolidColorBrush(Color.Parse("#203981"));
            window.Resources["JimmBlue"] = previewAccent;
            ThemeStyles.Apply(window, theme); Pump();
            require(ReferenceEquals(button.BorderBrush, previewAccent), "palette tokens honor the current window's preview palette");
            var later = new Button { Content = "New page", Padding = new Thickness(4) };
            panel.Children.Add(later); Pump();
            require(later.Padding == new Thickness(20, 10), "new page controls receive active styles");
            button.Padding = new Thickness(12); // local binding/value can keep changing under the preview
            ThemeStyles.Apply(window, null); Pump();
            require(button.Padding == new Thickness(12) && button.FontSize == 13 && later.Padding == new Thickness(4) && panel.Spacing == 0,
                "reset restores underlying current values, not stale snapshots");
            require(card.Padding == new Thickness(11) && cardButton.Padding == new Thickness(5), "reset restores card and nested control padding");
            ThemeStyles.Apply(window, new CommunityTheme { Styles = [Rule("Button#ThemeFixture", "Padding", "24")] }); Pump();
            require(later.Padding == new Thickness(4) && button.Padding == new Thickness(24), "changing themes removes previous broad selectors");
            panel.Children.Remove(button); Pump();
            require(button.Padding == new Thickness(12), "detached controls release theme overrides");
            var editorButton = new Button { Content = "Editor action", Padding = new Thickness(9) };
            var previewButton = new Button { Content = "Preview action", Padding = new Thickness(6), FontSize = 13 };
            var previewRoot = new StackPanel { Children = { previewButton } };
            var editor = new StackPanel { Name = "CommunityThemeEditor", Children = { editorButton, previewRoot } };
            ThemeStyles.Apply(window, new CommunityTheme { Styles = [Rule("Button", "Padding", "21")] });
            ThemeStyles.ApplyPreview(previewRoot, new CommunityTheme { Styles = [Rule("Button", "Padding", "28"), Rule("Button", "FontSize", "18")] });
            panel.Children.Add(new ClassicDialog { Child = editor }); Pump();
            require(later.Padding == new Thickness(21) && editorButton.Padding == new Thickness(9) &&
                previewButton.Padding == new Thickness(28) && previewButton.FontSize == 18,
                "preview styles stay inside their attached root and live theme styles cannot overwrite editor controls");
            var laterPreview = new Button { Content = "Later preview", Padding = new Thickness(8) };
            previewRoot.Children.Add(laterPreview); Pump();
            require(laterPreview.Padding == new Thickness(28), "new preview controls receive only the scoped draft style");
            editor.Children.Remove(previewRoot); Pump();
            require(previewButton.Padding == new Thickness(6) && previewButton.FontSize == 13 && laterPreview.Padding == new Thickness(8),
                "detaching a preview releases all draft overrides");
            editor.Children.Add(previewRoot); Pump();
            require(previewButton.Padding == new Thickness(28), "a retained preview resumes its scoped style when reattached");
            ThemeStyles.ApplyPreview(previewRoot, new CommunityTheme { Styles = [Rule("Button", "FontSize", "22")] }); Pump();
            require(previewButton.FontSize == 22 && previewButton.Padding == new Thickness(6) && editorButton.Padding == new Thickness(9),
                "replacing preview styles removes old overrides without changing editor actions");
            var nestedButton = new Button { Content = "Nested draft", Padding = new Thickness(7), FontSize = 13 };
            var nestedPreview = new StackPanel { Children = { nestedButton } };
            ThemeStyles.ApplyPreview(nestedPreview, new CommunityTheme { Styles = [Rule("Button", "Padding", "30")] });
            previewRoot.Children.Add(nestedPreview); Pump();
            require(nestedButton.Padding == new Thickness(30) && nestedButton.FontSize == 13 && previewButton.FontSize == 22,
                "nested preview roots keep independent rules without inheriting outer draft overrides");
            var attachedButton = new Button { Content = "Attached preview", Padding = new Thickness(10) };
            var attachedPreview = new StackPanel { Children = { attachedButton } };
            panel.Children.Add(attachedPreview); Pump();
            require(attachedButton.Padding == new Thickness(21), "an ordinary attached control initially receives the live window theme");
            ThemeStyles.ApplyPreview(attachedPreview, new CommunityTheme());
            require(attachedButton.Padding == new Thickness(10), "an empty attached draft immediately releases previous live theme overrides");
            panel.Opacity = .31;
            ThemeStyles.Apply(window, new CommunityTheme { Styles = [Rule("Control", "Opacity", ".8")] }); Pump();
            require(panel.Opacity == .31 && later.Opacity == .8,
                "theme opacity leaves the window motion surface available while styling ordinary content");
            panel.Opacity = .12;
            require(panel.Opacity == .12,"window entrance and exit can still update the protected opacity");
        }
        finally { ThemeStyles.Apply(window, null); window.Close(); Pump(); }
    }
}
