using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace JimmCL.Desktop.Themes;

// A small, data-only styling vocabulary. No XAML, bindings, event handlers,
// arbitrary type loading, remote brushes or executable content are accepted.
internal static class ThemeStyles
{
    static readonly ConditionalWeakTable<Window, Session> Sessions = new();
    static readonly ConditionalWeakTable<Control, PreviewScope> Previews = new();
    static readonly Dictionary<string, Type> Types = new(StringComparer.Ordinal)
    {
        ["Control"] = typeof(Control), ["Button"] = typeof(Button), ["TextBlock"] = typeof(TextBlock),
        ["TextBox"] = typeof(TextBox), ["ComboBox"] = typeof(ComboBox), ["Border"] = typeof(Border),
        ["StackPanel"] = typeof(StackPanel), ["Grid"] = typeof(Grid), ["WrapPanel"] = typeof(WrapPanel),
        ["ScrollViewer"] = typeof(ScrollViewer), ["CheckBox"] = typeof(CheckBox), ["RadioButton"] = typeof(RadioButton),
        ["MyCard"] = typeof(MyCard)
    };
    static readonly Regex SelectorPattern = new(@"\A([A-Za-z]+)(?:([#.])([A-Za-z_][A-Za-z0-9_-]{0,63}))?\z", RegexOptions.CultureInvariant);
    static readonly HashSet<string> Properties = new(StringComparer.Ordinal)
    {
        "Padding", "Margin", "MinWidth", "MaxWidth", "MinHeight", "MaxHeight", "FontSize", "FontWeight",
        "CornerRadius", "BorderThickness", "HorizontalAlignment", "VerticalAlignment", "Spacing",
        "Background", "Foreground", "BorderBrush", "Opacity"
    };
    internal static void Validate(IReadOnlyList<ThemeStyleRule> rules)
    {
        if (rules is null || rules.Count > 64) throw new InvalidDataException("A theme supports at most 64 control styles.");
        foreach (var rule in rules)
        {
            if (rule is null || rule.Selector is null || rule.Selector.Length > 96 || rule.Setters is null || rule.Setters.Count is < 1 or > 18)
                throw new InvalidDataException("Invalid control style.");
            ParseSelector(rule.Selector);
            foreach (var (property, value) in rule.Setters)
            {
                if (!Properties.Contains(property) || value is null || value.Length > 96)
                    throw new InvalidDataException("Unsupported theme property: " + property);
                ParseValue(property, value);
            }
        }
    }

    internal static void Apply(Window window, CommunityTheme? theme)
    {
        if (theme is not null) Validate(theme.Styles);
        if (Sessions.TryGetValue(window, out var old)) { old.Dispose(); Sessions.Remove(window); }
        if (theme is null || theme.Styles.Count == 0) return;
        var session = new Session(window, theme.Styles);
        Sessions.Add(window, session);
        session.Refresh();
    }

    internal static void ApplyPreview(Control root, CommunityTheme theme)
    {
        Validate(theme.Styles);
        if (Previews.TryGetValue(root, out var old)) { old.Dispose(); Previews.Remove(root); }
        var scope = new PreviewScope(root, theme.Styles);
        Previews.Add(root, scope);
        scope.StartIfAttached();
    }

    sealed class PreviewScope : IDisposable
    {
        readonly Control root;
        readonly ThemeStyleRule[] rules;
        Session? session;
        internal PreviewScope(Control owner, IReadOnlyList<ThemeStyleRule> styles)
        {
            root = owner;
            rules = styles.Select(rule => new ThemeStyleRule { Selector = rule.Selector,
                Setters = new(rule.Setters, StringComparer.Ordinal) }).ToArray();
            root.AttachedToVisualTree += Attached;
            root.DetachedFromVisualTree += Detached;
        }
        void Attached(object? sender, VisualTreeAttachmentEventArgs e) => StartIfAttached();
        void Detached(object? sender, VisualTreeAttachmentEventArgs e) { session?.Dispose(); session = null; }
        internal void StartIfAttached()
        {
            if (!root.IsAttachedToVisualTree() || session != null) return;
            session = new Session(root, rules, preview: true);
            // Registering an already-attached preview must release any live or
            // outer draft values even when the new draft contains no setters.
            foreach (var ancestor in root.GetVisualAncestors())
            {
                if (ancestor is Control control && Previews.TryGetValue(control, out var outer)) outer.session?.Refresh();
                if (ancestor is Window window && Sessions.TryGetValue(window, out var active)) active.Refresh();
            }
            session.Refresh();
        }
        public void Dispose()
        {
            root.AttachedToVisualTree -= Attached; root.DetachedFromVisualTree -= Detached;
            session?.Dispose(); session = null;
        }
    }

    static (Type Type, char Kind, string Value) ParseSelector(string selector)
    {
        var match = SelectorPattern.Match(selector);
        if (!match.Success || !Types.TryGetValue(match.Groups[1].Value, out var type))
            throw new InvalidDataException("Use a supported control type, optionally followed by #name or .class.");
        return (type, match.Groups[2].Success ? match.Groups[2].Value[0] : '\0', match.Groups[3].Value);
    }

    static double Number(string text, double minimum, double maximum)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
            !double.IsFinite(number) || number < minimum || number > maximum)
            throw new InvalidDataException($"Use a number between {minimum.ToString(CultureInfo.InvariantCulture)} and {maximum.ToString(CultureInfo.InvariantCulture)}.");
        return number;
    }
    static double[] Quad(string text, double maximum)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length is not (1 or 2 or 4)) throw new InvalidDataException("Use one, two or four comma-separated dimensions.");
        return parts.Select(p => Number(p, 0, maximum)).ToArray();
    }
    static T EnumValue<T>(string text) where T : struct, Enum => Enum.TryParse<T>(text, true, out var value) &&
        Enum.IsDefined(value) && !text.All(char.IsDigit) ? value : throw new InvalidDataException("Invalid theme alignment.");

    static object ParseValue(string property, string text) => property switch
    {
        "Margin" or "Padding" or "BorderThickness" => ThicknessValue(text, property == "BorderThickness" ? 8 : 64),
        "CornerRadius" => RadiusValue(text),
        "MinWidth" or "MaxWidth" => Number(text, property == "MinWidth" ? 0 : 24, 1600),
        "MinHeight" or "MaxHeight" => Number(text, property == "MinHeight" ? 0 : 24, 1000),
        "FontSize" => Number(text, 10, 28),
        "Spacing" => Number(text, 0, 48),
        "Opacity" => Number(text, .65, 1),
        "FontWeight" => text.ToLowerInvariant() switch { "normal" => FontWeight.Normal, "medium" => FontWeight.Medium,
            "semibold" => FontWeight.SemiBold, "bold" => FontWeight.Bold, _ => throw new InvalidDataException("Use Normal, Medium, SemiBold or Bold.") },
        "HorizontalAlignment" => EnumValue<HorizontalAlignment>(text),
        "VerticalAlignment" => EnumValue<VerticalAlignment>(text),
        "Background" or "Foreground" or "BorderBrush" => text.ToLowerInvariant() is "accent" or "surface" or "text" or "muted" or "transparent" or "white"
            ? text.ToLowerInvariant() : throw new InvalidDataException("Theme brushes use accent, surface, text, muted, transparent or white."),
        _ => throw new InvalidDataException("Unsupported theme property: " + property)
    };

    static Thickness ThicknessValue(string text, double limit)
    {
        var values = Quad(text, limit);
        return values.Length switch { 1 => new(values[0]), 2 => new(values[0], values[1]), _ => new(values[0], values[1], values[2], values[3]) };
    }
    static CornerRadius RadiusValue(string text)
    {
        var values = Quad(text, 40);
        return values.Length switch { 1 => new(values[0]), 2 => new(values[0], values[1], values[0], values[1]),
            _ => new(values[0], values[1], values[2], values[3]) };
    }
    static IBrush Brush(Control control, string token) => token switch
    {
        "transparent" => Brushes.Transparent, "white" => Brushes.White,
        _ => PaletteBrush(control, token switch { "accent" => "JimmBlue", "surface" => "ColorBrush8", "muted" => "ColorBrush5", _ => "ColorBrush1" })
    };
    static IBrush PaletteBrush(Control control, string key) => control.TryFindResource(key, out var value) && value is IBrush brush
        ? brush : (IBrush)Application.Current!.Resources[key]!;

    sealed record Rule(Type Type, char Kind, string Value, Dictionary<string, object> Setters)
    {
        internal bool Matches(Control control) => Type.IsAssignableFrom(control.GetType()) && (Kind switch
        { '#' => control.Name == Value, '.' => control.Classes.Contains(Value), _ => true });
    }

    sealed class Session : IDisposable
    {
        readonly Control root;
        readonly bool preview;
        readonly Rule[] rules;
        readonly Dictionary<Control, (string Signature, List<IDisposable> Values)> applied = [];
        bool queued, disposed, refreshing;
        internal Session(Control owner, IReadOnlyList<ThemeStyleRule> styles, bool preview = false)
        {
            root = owner;
            this.preview = preview;
            rules = styles.Select(rule =>
            {
                var selector = ParseSelector(rule.Selector);
                return new Rule(selector.Type, selector.Kind, selector.Value,
                    rule.Setters.ToDictionary(x => x.Key, x => ParseValue(x.Key, x.Value), StringComparer.Ordinal));
            }).ToArray();
            root.LayoutUpdated += LayoutUpdated;
            if (root is Window window) window.Closed += Closed;
        }
        void Closed(object? sender, EventArgs e) { Dispose(); if (root is Window window) Sessions.Remove(window); }
        void LayoutUpdated(object? sender, EventArgs e)
        {
            if (queued || disposed || refreshing) return;
            queued = true;
            Dispatcher.UIThread.Post(() => { queued = false; if (!disposed) Refresh(); }, DispatcherPriority.Background);
        }
        bool Protected(Control control)
        {
            if (control.GetType().Name is "CardSurface" or "CardShadow") return true;
            foreach (var ancestor in control.GetSelfAndVisualAncestors())
            {
                if (ancestor.GetType().Name == "ClassicDialog" || ancestor is MaterialSurface ||
                    ancestor is Control { Name: "FileDropOverlay" } ||
                    !preview && ancestor is Control { Name: "CommunityThemeEditor" } ||
                    ancestor is Control scope && !ReferenceEquals(scope, root) && Previews.TryGetValue(scope, out _)) return true;
                // A draft may itself be hosted inside an editor dialog or another preview.
                // Its ancestors outside this root cannot alter its scope or suppress its styles.
                if (ReferenceEquals(ancestor, root)) break;
            }
            return false;
        }
        internal void Refresh()
        {
            if (disposed || refreshing) return;
            refreshing = true;
            try
            {
                var controls = root.GetVisualDescendants().OfType<Control>().Where(c => !Protected(c)).ToHashSet();
                if (preview && !Protected(root)) controls.Add(root);
                foreach (var control in applied.Keys.Where(c => !controls.Contains(c)).ToArray()) Remove(control);
                foreach (var control in controls)
                {
                    string signature = (control.Name ?? "") + ":" + string.Join("|", control.Classes);
                    if (applied.TryGetValue(control, out var previous) && previous.Signature == signature) continue;
                    Remove(control);
                    var values = new List<IDisposable>();
                    applied[control] = (signature, values);
                    foreach (var rule in rules.Where(r => r.Matches(control)))
                        foreach (var (property, value) in rule.Setters)
                            if (Set(control, property, value) is { } assignment) values.Add(assignment);
                }
            }
            finally { refreshing = false; }
        }
        void Remove(Control control)
        {
            if (!applied.Remove(control, out var previous)) return;
            for (int i = previous.Values.Count - 1; i >= 0; i--) previous.Values[i].Dispose();
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            root.LayoutUpdated -= LayoutUpdated;
            if (root is Window window) window.Closed -= Closed;
            foreach (var control in applied.Keys.ToArray()) Remove(control);
        }
    }

    // Disposable animation-priority values override code-created local values,
    // while leaving their bindings and underlying values intact for reset.
    static IDisposable? Set(Control control, string property, object value)
    {
        IDisposable? Assign<T>(StyledProperty<T> prop, T v) => control.SetValue(prop, v, BindingPriority.Animation);
        // The sidebar header owns the toggle's bounds and radius in both modes.
        // Broad button rules can still supply its colors and border.
        if (control is Button { Name: "BtnToggleSidebar" } && property is
            "CornerRadius" or "Margin" or "Padding" or "MinWidth" or "MaxWidth" or "MinHeight" or "MaxHeight" or
            "HorizontalAlignment" or "VerticalAlignment") return null;
        // These wrappers must reach zero opacity while navigation mounts the
        // next page and while a native window enters/exits. Style only content.
        if (property == "Opacity" && TopLevel.GetTopLevel(control) is Window window &&
            (ReferenceEquals(window.Content,control) || window is MainWindow main && main.IsThemeMotionSurface(control))) return null;
        return property switch
        {
            "Margin" => Assign(Layoutable.MarginProperty, (Thickness)value),
            "MinWidth" => Assign(Layoutable.MinWidthProperty, (double)value),
            "MaxWidth" => Assign(Layoutable.MaxWidthProperty, (double)value),
            "MinHeight" => Assign(Layoutable.MinHeightProperty, (double)value),
            "MaxHeight" => Assign(Layoutable.MaxHeightProperty, (double)value),
            "HorizontalAlignment" => Assign(Layoutable.HorizontalAlignmentProperty, (HorizontalAlignment)value),
            "VerticalAlignment" => Assign(Layoutable.VerticalAlignmentProperty, (VerticalAlignment)value),
            "Opacity" => Assign(Visual.OpacityProperty, (double)value),
            "Spacing" when control is StackPanel => Assign(StackPanel.SpacingProperty, (double)value),
            "Padding" when control is MyCard card => card.SetThemePadding((Thickness)value),
            "Padding" when control is Border => Assign(Border.PaddingProperty, (Thickness)value),
            "Padding" when control is TemplatedControl => Assign(TemplatedControl.PaddingProperty, (Thickness)value),
            "FontSize" when control is TextBlock => Assign(TextBlock.FontSizeProperty, (double)value),
            "FontSize" when control is TemplatedControl => Assign(TemplatedControl.FontSizeProperty, (double)value),
            "FontWeight" when control is TextBlock => Assign(TextBlock.FontWeightProperty, (FontWeight)value),
            "FontWeight" when control is TemplatedControl => Assign(TemplatedControl.FontWeightProperty, (FontWeight)value),
            "CornerRadius" when control is Border => Assign(Border.CornerRadiusProperty, (CornerRadius)value),
            "CornerRadius" when control is TemplatedControl => Assign(TemplatedControl.CornerRadiusProperty, (CornerRadius)value),
            "BorderThickness" when control is Border => Assign(Border.BorderThicknessProperty, (Thickness)value),
            "BorderThickness" when control is TemplatedControl => Assign(TemplatedControl.BorderThicknessProperty, (Thickness)value),
            "Background" when control is Border => Assign(Border.BackgroundProperty, Brush(control, (string)value)),
            "Background" when control is Panel => Assign(Panel.BackgroundProperty, Brush(control, (string)value)),
            "Background" when control is TemplatedControl => Assign(TemplatedControl.BackgroundProperty, Brush(control, (string)value)),
            "Foreground" when control is TextBlock => Assign(TextBlock.ForegroundProperty, Brush(control, (string)value)),
            "Foreground" when control is TemplatedControl => Assign(TemplatedControl.ForegroundProperty, Brush(control, (string)value)),
            "BorderBrush" when control is Border => Assign(Border.BorderBrushProperty, Brush(control, (string)value)),
            "BorderBrush" when control is TemplatedControl => Assign(TemplatedControl.BorderBrushProperty, Brush(control, (string)value)),
            _ => null
        };
    }
}
