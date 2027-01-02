using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop.ResourcesUi;

public sealed partial class ResourcePages
{
    // One inline picker at a time. Closing a picker never clears its selections.
    private sealed class FilterGroup
    {
        private readonly Dictionary<string,CheckBox> choices = new(StringComparer.OrdinalIgnoreCase);
        private readonly WrapPanel list = new() { ItemSpacing = 12, LineSpacing = 3 };
        private readonly TextBlock caption;
        private readonly string title;
        private readonly Action changed;
        private bool resetting;
        internal Button Toggle { get; }
        internal StackPanel Body { get; } = new() { Spacing = 8 };
        internal string[] Values => choices.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToArray();

        internal FilterGroup(string id,string label,IEnumerable<(string Name,string Value)> items,
            string resetLabel, Action changed)
        {
            this.changed = changed;
            title = label;
            caption = D.Caption(label);
            Toggle = new Button
            {
                Name = id, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(11,0),
                Height = 30, Content = D.Line("*,Auto",caption,D.Glyph("M0,0 L5,5 L10,0",10,5))
            };
            AutomationProperties.SetName(Toggle,label);
            var reset = new Button { Content = resetLabel, Height = 24, Padding = new Thickness(6,0) };
            reset.Classes.Add("flat");
            reset.Click += (_,_) => Set();
            Body.Children.Add(D.Line("*,Auto",D.Caption(label,13,true),reset));
            Body.Children.Add(new ScrollViewer { MaxHeight = 150, Content = list,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
            foreach (var item in items) Add(item.Name,item.Value);
        }

        private void Add(string label,string key)
        {
            if (choices.ContainsKey(key)) return;
            var check = new CheckBox { Content = label, Tag = key, MinHeight = 26 };
            choices.Add(key,check);
            list.Children.Add(check);
            check.IsCheckedChanged += (_,_) => { if (!resetting) Update(); };
        }

        private void Update()
        {
            var labels = choices.Values.Where(c => c.IsChecked == true).Select(c => c.Content as string).ToArray();
            caption.Text = labels.Length == 0 ? title : string.Join("、",labels);
            caption.Foreground = labels.Length == 0 ? D.Ink : Application.Current?.Resources["ColorBrush3"] as IBrush;
            ToolTip.SetTip(Toggle,caption.Text);
            changed();
        }

        internal void Set(string? value = null)
        {
            resetting = true;
            if (!string.IsNullOrWhiteSpace(value)) Add(value,value);
            foreach (var item in choices) item.Value.IsChecked = string.Equals(item.Key,value,StringComparison.OrdinalIgnoreCase);
            resetting = false;
            Update();
        }

        internal void AllowManualVersion(string hint,string addTitle)
        {
            var input = new TextBox { Name = "ResourceCustomVersion",PlaceholderText = hint,MaxLength = 64,MinHeight = 28 };
            var add = new Button { Content = addTitle, Height = 28, MinWidth = 72, Margin = new Thickness(10,0,0,0) };
            void Commit()
            {
                string value = input.Text?.Trim() ?? "";
                if (value.Length == 0 || value.Any(c => !char.IsAsciiLetterOrDigit(c) && !"._-+ ".Contains(c))) return;
                Add(value,value);
                choices[value].IsChecked = true;
                input.Text = "";
            }
            add.Click += (_,_) => Commit();
            input.KeyDown += (_,e) => { if (e.Key == Key.Enter) { e.Handled = true; Commit(); } };
            Body.Children.Add(D.Line("*,Auto",input,add));
        }
    }

    private static Border FilterMenu(params FilterGroup[] groups)
    {
        var translate = new TranslateTransform();
        var host = new Border { Name = "ResourceFilterMenu", IsVisible = false, RenderTransform = translate,
            Padding = new Thickness(4,8,4,12) };
        int generation = 0;
        void Show(FilterGroup? group)
        {
            int current = ++generation;
            if (group != null)
            {
                host.Child = group.Body;
                host.IsVisible = true;
            }
            foreach (var item in groups) item.Toggle.Classes.Set("primary",item == group);
            host.IsHitTestVisible = group != null;
            void Draw(double t)
            {
                double value = group == null ? 1-t : t;
                host.Opacity = value;
                translate.Y = -6 * (1-value);
                if (group == null && t == 1) { host.IsVisible = false; host.Child = null; }
            }
            if (TopLevel.GetTopLevel(host) is not { } clock || (host.TryFindResource("JimmMotion",out var motion) && motion is false))
            { Draw(1); return; }
            var watch = Stopwatch.StartNew();
            void Frame(TimeSpan time)
            {
                if (generation != current) return;
                if (TopLevel.GetTopLevel(host) != clock) { Draw(1); return; }
                double progress = Math.Clamp(watch.Elapsed.TotalMilliseconds / (group == null ? 95 : 165),0,1);
                Draw(1 - Math.Pow(1-progress,3));
                if (progress < 1) clock.RequestAnimationFrame(Frame);
            }
            Draw(0);
            clock.RequestAnimationFrame(Frame);
        }
        foreach (var group in groups)
            group.Toggle.Click += (_,_) => Show(host.Child == group.Body && host.IsHitTestVisible ? null : group);
        host.KeyDown += (_,e) =>
        {
            if (e.Key != Key.Escape) return;
            groups.FirstOrDefault(g => g.Body == host.Child)?.Toggle.Focus();
            Show(null);
            e.Handled = true;
        };
        return host;
    }
}
