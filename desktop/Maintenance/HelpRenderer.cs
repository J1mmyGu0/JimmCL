using System.Diagnostics;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace JimmCL.Desktop.Maintenance;

internal sealed class HelpRenderer
{
    private readonly HelpCatalog catalog;
    private readonly DesktopContext context;
    private readonly HelpItem item;
    private readonly Action<HelpItem> navigate;
    private readonly Action<string> status;

    private HelpRenderer(HelpItem item, HelpCatalog catalog, DesktopContext context,
        Action<HelpItem> navigate, Action<string> status)
    {
        this.item = item;
        this.catalog = catalog;
        this.context = context;
        this.navigate = navigate;
        this.status = status;
    }

    public static Control Render(HelpItem item, HelpCatalog catalog, DesktopContext context,
        Action<HelpItem> navigate, Action<string> status)
    {
        try
        {
            string content = item.BuiltIn ? catalog.PrepareBuiltInXaml(item.Xaml) : item.Xaml;
            if (string.IsNullOrWhiteSpace(content))
                return EmptyLabel(context.T("此帮助页面没有内容。", "This help page has no content.", "此說明頁面沒有內容。"));
            if (content.Length > 4_500_000) throw new XmlException("Help page is too large.");
            content = StripXmlDeclaration(content);
            string wrapped =
                "<Root xmlns:local=\"urn:jimmcl-help\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
                "xmlns:sys=\"urn:sys\" xmlns:core=\"urn:core\" xmlns:corewpf=\"urn:corewpf\" " +
                "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
                "xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\" " +
                "xmlns:my=\"urn:jimmcl-help\">" + content + "</Root>";
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 4_500_000,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
            };
            XDocument document;
            using (var text = new StringReader(wrapped))
            using (var reader = XmlReader.Create(text, settings))
                document = XDocument.Load(reader, LoadOptions.None);
            var renderer = new HelpRenderer(item, catalog, context, navigate, status);
            var panel = new StackPanel { Spacing = 10 };
            if (document.Root is not null) renderer.AddChildren(panel, document.Root, 0);
            if (panel.Children.Count == 0)
                panel.Children.Add(EmptyLabel(context.T("此帮助页面没有可显示的内容。",
                    "This help page has no supported content to display.", "此說明頁面沒有可顯示的內容。")));
            return panel;
        }
        catch (Exception)
        {
            return EmptyLabel(context.T("无法显示此帮助页面，内容可能不受支持或格式无效。",
                "This help page could not be displayed. Its content may be unsupported or invalid.",
                "無法顯示此說明頁面，內容可能不受支援或格式無效。"));
        }
    }

    private static string StripXmlDeclaration(string content)
    {
        content = content.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (!content.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)) return content;
        int end = content.IndexOf("?>", StringComparison.Ordinal);
        return end >= 0 ? content[(end + 2)..].TrimStart() : content;
    }

    private static TextBlock EmptyLabel(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 14
    };

    private void AddChildren(Panel parent, XElement container, int depth)
    {
        if (depth > 48) return;
        foreach (var node in container.Nodes())
        {
            if (node is XText text)
            {
                if (string.IsNullOrWhiteSpace(text.Value)) continue;
                string localized = catalog.LocalizeText(text.Value.Trim(), item.BuiltIn);
                if (localized.Length > 0)
                    parent.Children.Add(new TextBlock
                    {
                        Text = localized,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 6)
                    });
            }
            else if (node is XElement element)
            {
                var control = Build(element, depth + 1);
                if (control is not null) parent.Children.Add(control);
            }
        }
    }

    private Control? Build(XElement element, int depth)
    {
        if (depth > 48) return null;
        string tag = element.Name.LocalName;
        return tag switch
        {
            "MyCard" => BuildCard(element, depth),
            "MyHint" => BuildHint(element, depth),
            "MyButton" or "MyTextButton" or "MyExtraTextButton" or "MyIconTextButton" => BuildButton(element, depth),
            "StackPanel" or "Grid" or "DockPanel" or "Canvas" or "Panel" => BuildStack(element, depth),
            "WrapPanel" => BuildWrap(element, depth),
            "TextBlock" => BuildTextBlock(element),
            "Run" or "Span" or "Bold" or "Italic" => BuildTextBlock(element, inline: true),
            "LineBreak" => new Border { Height = 6 },
            "MyImage" or "Image" => BuildImagePlaceholder(element),
            "MyTextBox" or "MyComboBox" or "MyCheckBox" or "MyRadioBox" or "MySlider" => BuildStaticField(element),
            "Root" => BuildStack(element, depth),
            _ => BuildGenericContainer(element, depth)
        };
    }

    private Control? BuildStack(XElement element, int depth)
    {
        var panel = new StackPanel { Spacing = 6 };
        if (string.Equals(element.Attribute("Orientation")?.Value, "Horizontal",
                StringComparison.OrdinalIgnoreCase))
            panel.Orientation = Orientation.Horizontal;
        AddChildren(panel, element, depth);
        ApplyLayout(panel, element);
        return panel.Children.Count == 0 ? null : panel;
    }

    private Control? BuildWrap(XElement element, int depth)
    {
        var panel = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        AddChildren(panel, element, depth);
        ApplyLayout(panel, element);
        return panel.Children.Count == 0 ? null : panel;
    }

    private Control? BuildGenericContainer(XElement element, int depth)
    {
        // Unknown controls are never instantiated. Only their safe child content is shown.
        var panel = new StackPanel { Spacing = 6 };
        AddChildren(panel, element, depth);
        string? fallbackText = element.Attribute("Text")?.Value;
        if (panel.Children.Count == 0 && !string.IsNullOrWhiteSpace(fallbackText))
        {
            string localized = catalog.LocalizeText(fallbackText, item.BuiltIn);
            panel.Children.Add(new TextBlock { Text = localized, TextWrapping = TextWrapping.Wrap });
        }
        ApplyLayout(panel, element);
        return panel.Children.Count == 0 ? null : panel;
    }

    private Control? BuildCard(XElement element, int depth)
    {
        var content = new StackPanel { Spacing = 8 };
        string title = catalog.LocalizeText(element.Attribute("Title")?.Value, item.BuiltIn);
        if (!string.IsNullOrWhiteSpace(title))
            content.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 16,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
        var body = new StackPanel { Spacing = 4 };
        AddChildren(body, element, depth);
        if (body.Children.Count > 0) content.Children.Add(body);
        if (content.Children.Count == 0) return null;
        var border = new Border
        {
            Child = content,
            Padding = new Thickness(14, 12),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(55, 85, 137, 189)),
            Background = new SolidColorBrush(Color.FromArgb(16, 85, 137, 189)),
            Margin = MarginOf(element, "Margin", new Thickness(0, 0, 0, 10))
        };
        ApplyLayout(border, element, keepMargin: true);
        return border;
    }

    private Control? BuildHint(XElement element, int depth)
    {
        string text = catalog.LocalizeText(element.Attribute("Text")?.Value, item.BuiltIn);
        if (string.IsNullOrWhiteSpace(text))
        {
            var collected = new StackPanel { Spacing = 4 };
            AddChildren(collected, element, depth);
            if (collected.Children.Count == 0) return null;
            var border = new Border
            {
                Child = collected,
                Padding = new Thickness(12, 10),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 85, 137, 189)),
                Background = new SolidColorBrush(Color.FromArgb(28, 85, 137, 189)),
                Margin = MarginOf(element, "Margin", new Thickness(0, 0, 0, 10))
            };
            ApplyLayout(border, element, keepMargin: true);
            return border;
        }
        bool warn = !string.Equals(element.Attribute("IsWarn")?.Value, "False", StringComparison.OrdinalIgnoreCase);
        Color tint = warn ? Color.FromArgb(55, 235, 168, 52) : Color.FromArgb(55, 85, 137, 189);
        Color borderColor = warn ? Color.FromArgb(150, 210, 140, 35) : Color.FromArgb(150, 85, 137, 189);
        var hint = new Border
        {
            Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            Padding = new Thickness(12, 10),
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(borderColor),
            Background = new SolidColorBrush(tint),
            Margin = MarginOf(element, "Margin", new Thickness(0, 0, 0, 10))
        };
        ApplyLayout(hint, element, keepMargin: true);
        return hint;
    }

    private Control? BuildTextBlock(XElement element, bool inline = false)
    {
        string? text = element.Attribute("Text")?.Value;
        if (string.IsNullOrEmpty(text)) text = InlineText(element, 0);
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (inline && element.Attribute("Text") is null && element.Parent is not null)
        {
            // Inline elements are normally consumed by their parent TextBlock.
            return new TextBlock
            {
                Text = catalog.LocalizeText(text, item.BuiltIn),
                TextWrapping = TextWrapping.Wrap
            };
        }
        var block = new TextBlock
        {
            Text = catalog.LocalizeText(text, item.BuiltIn),
            TextWrapping = TextWrapping.Wrap,
            FontSize = ParseDouble(element.Attribute("FontSize")?.Value, 8, 48) ?? 14,
            Margin = MarginOf(element, "Margin", new Thickness(0, 0, 0, 6))
        };
        string weight = element.Attribute("FontWeight")?.Value ?? "";
        if (weight.Contains("Bold", StringComparison.OrdinalIgnoreCase) ||
            weight.Contains("SemiBold", StringComparison.OrdinalIgnoreCase))
            block.FontWeight = FontWeight.SemiBold;
        ApplyLayout(block, element, keepMargin: true);
        return block;
    }

    private static string InlineText(XElement element, int depth)
    {
        if (depth > 32) return "";
        var builder = new System.Text.StringBuilder();
        foreach (var node in element.Nodes())
        {
            if (node is XText text) builder.Append(text.Value);
            else if (node is XElement child)
            {
                string tag = child.Name.LocalName;
                if (tag == "LineBreak") builder.Append('\n');
                else if (child.Attribute("Text")?.Value is { } value) builder.Append(value);
                else builder.Append(InlineText(child, depth + 1));
            }
        }
        return builder.ToString();
    }

    private Control? BuildButton(XElement element, int depth)
    {
        string? text = element.Attribute("Text")?.Value ?? element.Attribute("Content")?.Value;
        if (string.IsNullOrWhiteSpace(text)) text = InlineText(element, 0);
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = catalog.LocalizeText(text.Trim(), item.BuiltIn);
        string eventType = element.Attribute("EventType")?.Value?.Trim() ?? "";
        string eventData = element.Attribute("EventData")?.Value ?? "";
        bool safe = eventType is "打开网页" or "打开帮助" or "复制文本";
        var button = new Button
        {
            Content = text,
            MinHeight = 32,
            Margin = MarginOf(element, "Margin", new Thickness(0, 0, 6, 6)),
            IsEnabled = safe,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        if (safe)
        {
            button.Click += (_, _) =>
            {
                try
                {
                    ExecuteEvent(eventType, eventData, button);
                }
                catch (Exception)
                {
                    status(context.T("无法执行此帮助操作。", "Could not perform this help action.",
                        "無法執行此說明操作。"));
                }
            };
        }
        else if (eventType.Length > 0)
        {
            ToolTip.SetTip(button, context.T("此操作在桌面版帮助中不可用。",
                "This action is unavailable in desktop help.", "此操作在桌面版說明中不可用。"));
        }
        ApplyLayout(button, element, keepMargin: true);
        return button;
    }

    private Control? BuildStaticField(XElement element)
    {
        string text = element.Attribute("Text")?.Value ?? element.Attribute("HintText")?.Value ??
                      element.Attribute("Content")?.Value ?? "";
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = catalog.LocalizeText(text, item.BuiltIn);
        var field = new Border
        {
            Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.9 },
            Padding = new Thickness(10, 7),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(45, 85, 137, 189)),
            Margin = MarginOf(element, "Margin", new Thickness(0, 0, 0, 6))
        };
        ApplyLayout(field, element, keepMargin: true);
        return field;
    }

    private Control? BuildImagePlaceholder(XElement element)
    {
        string value = element.Attribute("ToolTip")?.Value ?? element.Attribute("Alt")?.Value ??
                       element.Attribute("Logo")?.Value ?? "";
        if (string.IsNullOrWhiteSpace(value)) return null;
        string name = Path.GetFileName(value.Replace('\\', '/'));
        if (name.Length == 0) name = "image";
        var label = new Border
        {
            Child = new TextBlock
            {
                Text = context.T("图片：", "Image: ", "圖片：") + name,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.8
            },
            Padding = new Thickness(8, 5),
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 85, 137, 189)),
            Margin = MarginOf(element, "Margin", new Thickness(0, 0, 0, 6))
        };
        ApplyLayout(label, element, keepMargin: true);
        return label;
    }

    private void ExecuteEvent(string type, string data, Control anchor)
    {
        switch (type)
        {
            case "打开网页":
                OpenWeb(data);
                break;
            case "打开帮助":
                OpenHelpTarget(data.Split('|', 2)[0]);
                break;
            case "复制文本":
                _ = CopyTextAsync(data, anchor);
                break;
        }
    }

    private void OpenWeb(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        string url = raw.Trim().Replace('\\', '/');
        if (catalog.TryGetReference(url, out var reference))
        {
            navigate(reference);
            return;
        }
        string resolved = catalog.ResolveUrl(url);
        if (!Uri.TryCreate(resolved, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            status(context.T("帮助中的链接无效。", "The help link is invalid.", "說明中的連結無效。"));
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            status(context.T("无法打开网页。", "Could not open the website.", "無法開啟網頁。"));
        }
    }

    private void OpenHelpTarget(string target)
    {
        target = target.Trim();
        if (target.Length == 0) return;
        if (catalog.TryGetReference(target, out var reference))
        {
            navigate(reference);
            return;
        }
        if (catalog.FindByPath(target) is { } found)
        {
            if (found.IsEvent)
            {
                if (found.EventType is "打开网页" or "打开帮助" or "复制文本")
                {
                    if (found.EventType == "打开网页") OpenWeb(found.EventData);
                    else if (found.EventType == "打开帮助") OpenHelpTarget(found.EventData.Split('|', 2)[0]);
                }
                else
                    status(context.T("此操作在桌面版帮助中不可用。",
                        "This action is unavailable in desktop help.", "此操作在桌面版說明中不可用。"));
            }
            else navigate(found);
            return;
        }
        status(context.T("未找到帮助条目。", "The help entry was not found.", "找不到說明項目。"));
    }

    private async Task CopyTextAsync(string text, Control anchor)
    {
        try
        {
            if (TopLevel.GetTopLevel(anchor)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(text);
                status(context.T("已复制文本。", "Text copied.", "已複製文字。"));
            }
        }
        catch (Exception)
        {
            status(context.T("无法复制文本。", "Could not copy text.", "無法複製文字。"));
        }
    }

    private void ApplyLayout(Control control, XElement element, bool keepMargin = false)
    {
        if (!keepMargin && element.Attribute("Margin") is not null &&
            TryThickness(element.Attribute("Margin")!.Value, out var margin))
            control.Margin = margin;
        if (ParseDouble(element.Attribute("Height")?.Value, 0, 4000) is { } height && height > 0)
            control.Height = height;
        if (ParseDouble(element.Attribute("Width")?.Value, 0, 4000) is { } width && width > 0)
            control.Width = width;
        if (ParseDouble(element.Attribute("MinHeight")?.Value, 0, 4000) is { } minHeight)
            control.MinHeight = minHeight;
        if (ParseDouble(element.Attribute("MinWidth")?.Value, 0, 4000) is { } minWidth)
            control.MinWidth = minWidth;
        if (string.Equals(element.Attribute("IsVisible")?.Value, "False", StringComparison.OrdinalIgnoreCase))
            control.IsVisible = false;
        if (string.Equals(element.Attribute("IsEnabled")?.Value, "False", StringComparison.OrdinalIgnoreCase))
            control.IsEnabled = false;
    }

    private static Thickness MarginOf(XElement element, string name, Thickness fallback)
    {
        string? value = element.Attribute(name)?.Value;
        return value is not null && TryThickness(value, out var thickness) ? thickness : fallback;
    }

    private static bool TryThickness(string value, out Thickness thickness)
    {
        thickness = default;
        string[] parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length is < 1 or > 4) return false;
        var numbers = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ||
                !double.IsFinite(number)) return false;
            numbers[i] = Math.Clamp(number, 0, 4000);
        }
        thickness = numbers.Length switch
        {
            1 => new Thickness(numbers[0]),
            2 => new Thickness(numbers[0], numbers[1], numbers[0], numbers[1]),
            3 => new Thickness(numbers[0], numbers[1], numbers[2], numbers[1]),
            _ => new Thickness(numbers[0], numbers[1], numbers[2], numbers[3])
        };
        return true;
    }

    private static double? ParseDouble(string? text, double min, double max)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
            !double.IsFinite(value)) return null;
        return Math.Clamp(value, min, max);
    }
}
