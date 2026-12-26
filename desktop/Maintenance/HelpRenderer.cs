using System.Diagnostics;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;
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
            var panel = new StackPanel { Name = "PanCustom" };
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
            "MyListItem" => BuildListItem(element),
            "MyHint" => BuildHint(element),
            "MyButton" or "MyTextButton" or "MyExtraTextButton" or "MyIconTextButton" => BuildButton(element),
            "StackPanel" or "Grid" or "DockPanel" or "Canvas" or "Panel" => BuildStack(element, depth),
            "WrapPanel" => BuildWrap(element, depth),
            "TextBlock" => BuildTextBlock(element),
            "Run" or "Span" or "Bold" or "Italic" => BuildTextBlock(element, inline: true),
            "LineBreak" => new Border { Height = 6 },
            "MyImage" or "Image" => BuildImage(element),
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

    private Control BuildCard(XElement element, int depth)
    {
        string title = catalog.LocalizeText(element.Attribute("Title")?.Value, item.BuiltIn);
        var body = new StackPanel();
        void Populate()
        {
            AddChildren(body,element,depth);
            // WPF draws the header over the first 40 pixels of its content.
            // Avalonia stacks it above, so consume the original top inset once.
            if (title.Length > 0 && body.Children.FirstOrDefault() is { } child && child.Margin.Top >= 40)
                child.Margin = new Thickness(child.Margin.Left,child.Margin.Top - 40,child.Margin.Right,child.Margin.Bottom);
        }
        MyCard card;
        if (bool.TryParse(element.Attribute("CanSwap")?.Value,out bool folds) && folds)
        {
            card = MyCard.Collapsible(title,body,populate:Populate);
            string? collapsed = element.Attribute("IsSwapped")?.Value;
            card.Expand(!(bool.TryParse(collapsed,out bool closed) && closed) && collapsed != "{variable:TutorialCardSwap:True}");
        }
        else
        {
            Populate();
            if (title.Length > 0)
                body.Children.Insert(0, new TextBlock
                {
                    Text = title, FontSize = 13, FontWeight = FontWeight.Bold, Height = 40, LineHeight = 40,
                    Margin = new Thickness(15,0), TextTrimming = TextTrimming.CharacterEllipsis
                });
            card = D.Card(body,default(Thickness));
        }
        card.Margin = MarginOf(element,"Margin",new Thickness(0,0,0,15));
        ApplyLayout(card,element,keepMargin:true);
        return card;
    }

    private Control? BuildHint(XElement element)
    {
        string text = catalog.LocalizeText(element.Attribute("Text")?.Value ?? InlineText(element,0),item.BuiltIn);
        if (string.IsNullOrWhiteSpace(text)) return null;
        var label = D.HintText(text);
        var hint = D.Hint(label,element.Attribute("Theme")?.Value == "Yellow");
        if (element.Attribute("Theme")?.Value == "Blue" ||
            string.Equals(element.Attribute("IsWarn")?.Value,"False",StringComparison.OrdinalIgnoreCase))
        {
            hint.Background = Brush.Parse("#D9ECFF");
            hint.BorderBrush = Brush.Parse("#1172D4");
            label.Foreground = Brush.Parse("#0F64B8");
        }
        ApplyLayout(hint,element);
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

    // ModMain.HelpEntry.SetToListItem uses 42px rows and three default block icons.
    internal static Button EntryButton(HelpItem entry, HelpCatalog catalog, DesktopContext context,
        Action<HelpItem> navigate, Action<string> status)
    {
        var renderer = new HelpRenderer(entry,catalog,context,navigate,status);
        return renderer.Row(entry,entry.Title,entry.Description);
    }

    private Button Row(HelpItem entry,string title,string description)
    {
        string block = !entry.IsEvent ? "Grass" : entry.EventType == "弹出窗口" ? "GrassPath" : "CommandBlock";
        var labels = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(D.Caption(title,14));
        if (description.Length > 0) labels.Children.Add(D.Caption(description,12,true));
        var content = D.Line("42,*",D.Icon("Blocks/" + block,32),labels);
        content.Margin = new Thickness(3,0,8,0);
        var button = new Button
        {
            Content = content, Height = 42, Padding = default, BorderThickness = default,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Classes = { "flat","surface" }
        };
        AutomationProperties.SetName(button,title);
        Wire(button,entry);
        return button;
    }

    private Control? BuildListItem(XElement element)
    {
        var action = Event(element);
        string title = catalog.LocalizeText(element.Attribute("Title")?.Value,item.BuiltIn);
        string info = catalog.LocalizeText(element.Attribute("Info")?.Value,item.BuiltIn);
        if (action.EventType == "打开帮助" && catalog.FindByPath(action.EventData.Split('|',2)[0]) is { } target)
        {
            action = target;
            if (title.Length == 0) title = target.Title;
            if (info.Length == 0) info = target.Description;
        }
        if (title.Length == 0) return null;
        var button = Row(action,title,info);
        ApplyLayout(button,element);
        return button;
    }

    private HelpItem Event(XElement element) => new()
    {
        IsEvent = true, BuiltIn = item.BuiltIn,
        EventType = element.Attribute("EventType")?.Value.Trim() ?? "",
        EventData = element.Attribute("EventData")?.Value ?? ""
    };

    private Control? BuildButton(XElement element)
    {
        string? text = element.Attribute("Text")?.Value ?? element.Attribute("Content")?.Value;
        if (string.IsNullOrWhiteSpace(text)) text = InlineText(element, 0);
        if (string.IsNullOrWhiteSpace(text)) return null;
        var button = new Button
        {
            Content = catalog.LocalizeText(text.Trim(),item.BuiltIn),
            MinHeight = 32,
            Margin = MarginOf(element,"Margin",new Thickness(0,0,6,6)),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        if (element.Name.LocalName == "MyTextButton") button.Classes.Add("link");
        Wire(button,Event(element));
        ApplyLayout(button,element,keepMargin:true);
        return button;
    }

    private void Wire(Button button, HelpItem entry)
    {
        if (entry.IsEvent && entry.EventType is not ("打开网页" or "打开帮助" or "复制文本" or "弹出窗口"))
        {
            button.IsEnabled = false;
            ToolTip.SetTip(button,context.T("此操作在桌面版帮助中不可用。",
                "This action is unavailable in desktop help.", "此操作在桌面版說明中不可用。"));
            return;
        }
        button.Click += (_,_) =>
        {
            try { Activate(entry,button); }
            catch (Exception) { status(context.T("无法执行此帮助操作。","Could not perform this help action.","無法執行此說明操作。")); }
        };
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

    private Control? BuildImage(XElement element)
    {
        const string blocks = "pack://application:,,,/images/Blocks/";
        if (element.Attribute("Source")?.Value is { } source && source.StartsWith(blocks,StringComparison.OrdinalIgnoreCase)
            && source.EndsWith(".png",StringComparison.OrdinalIgnoreCase) && source.Length > blocks.Length + 4)
        {
            string block = source[blocks.Length..^4];
            if (block == "Cobblestone") block = "CobbleStone"; // Help.zip and Images differ on case-sensitive hosts.
            if (block.Length <= 64 && block.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                var image = D.Icon("Blocks/" + block,32);
                ApplyLayout(image,element);
                if (image.Source != null) return image;
            }
        }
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

    private void Activate(HelpItem entry, Control anchor, int depth = 0)
    {
        if (!entry.IsEvent) { navigate(entry); return; }
        string data = entry.EventData;
        switch (entry.EventType)
        {
            case "打开网页":
                OpenWeb(data);
                break;
            case "打开帮助":
                string target = data.Split('|',2)[0].Trim();
                if (catalog.TryGetReference(target,out var reference)) navigate(reference);
                else if (depth < 4 && catalog.FindByPath(target) is { } next) Activate(next,anchor,depth + 1);
                else status(context.T("未找到帮助条目。","The help entry was not found.","找不到說明項目。"));
                break;
            case "复制文本":
                _ = CopyTextAsync(data,anchor);
                break;
            case "弹出窗口":
                var parts = data.Split('|',2);
                _ = context.Window.PromptAsync(catalog.LocalizeText(parts[^1],entry.BuiltIn),
                    catalog.LocalizeText(parts.Length == 2 ? parts[0] : entry.Title,entry.BuiltIn),
                    context.T("确定","OK","確定"),[],singleButton:true);
                break;
            default:
                status(context.T("此操作在桌面版帮助中不可用。","This action is unavailable in desktop help.",
                    "此操作在桌面版說明中不可用。"));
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
