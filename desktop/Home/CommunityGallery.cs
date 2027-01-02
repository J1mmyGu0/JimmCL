using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal sealed record GalleryItem(string Title,string Summary,string Stats,string Tags,string Image,string Project);

    // The original MyCard overlays text, gradients, hit targets and art at fixed
    // coordinates. Read the matching elements from one card at a time, then let
    // Avalonia measure the text and columns at the user's actual width and scale.
    internal static IEnumerable<GalleryItem> GalleryItems(string kind,XElement root)
    {
        string pattern = kind switch
        {
            "daily-pack" => @"\Ahttps://sodamc\.com/pcl_sub_file_v2_go\?id=[0-9]{1,14}\z",
            "skin-picks" => @"\Ahttps://forgepixel\.com/pclview\.php\?tid=[0-9]{1,14}\z",
            "mod-picks" => @"\Ahttps://modrinth\.com/mod/[\w.-]{1,128}/?\z",
            _ => throw new InvalidDataException()
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in root.Descendants().Where(n => n.Name.LocalName == "MyCard"))
        {
            // Ignore banner buttons, duplicate overlay links, tracking pixels and
            // download instructions. Mod links always lead to a project page.
            var nodes = card.DescendantsAndSelf().Where(e => e == card ||
                e.Ancestors().FirstOrDefault(a => a.Name.LocalName == "MyCard") == card).ToArray();
            var link = nodes.Where(e => (string?)e.Attribute("EventType") == "打开网页")
                .Select(e => (string?)e.Attribute("EventData"))
                .FirstOrDefault(s => s is { Length: < 512 } && Regex.IsMatch(s,pattern));
            if (link == null || seen.Contains(link)) continue;
            var text = nodes.Where(e => e.Name.LocalName == "TextBlock")
                .Select(e => ((string?)e.Attribute("Text") ?? e.Value).ReplaceLineEndings(" ").Trim()).Take(4).ToArray();
            if (text.Length == 0 || text[0].Length is 0 or > 180) continue;
            var image = nodes.Select(e => e.Name.LocalName switch
            {
                "ImageBrush" => (string?)e.Attribute("ImageSource"),
                "Image" or "MyImage" => (string?)e.Attribute("Source"),
                _ => null
            }).FirstOrDefault(u => u is { Length: <= 1024 } && IsCommunityPictureUrl(u)) ?? "";
            string At(int i) => i < text.Length && text[i].Length <= 750 ? text[i] : "";
            seen.Add(link);
            yield return new(text[0],At(kind == "mod-picks" ? 3 : 1),
                kind == "mod-picks" ? At(1) : "",At(2),image,link);
            if (seen.Count >= 48) yield break;
        }
    }

    static LinearGradientBrush GalleryGradient(string from,string to) => new()
    {
        StartPoint = new RelativePoint(0,0,RelativeUnit.Relative),
        EndPoint = new RelativePoint(1,1,RelativeUnit.Relative),
        GradientStops = [new GradientStop(Color.Parse(from),0),new GradientStop(Color.Parse(to),1)]
    };

    Control? CommunityGallery(string kind,XElement root)
    {
        bool packs = kind == "daily-pack", skins = kind == "skin-picks";
        var items = GalleryItems(kind,root).ToArray();
        if (items.Length == 0) return null;
        // Keep a long feed from pushing every other home card below several screens.
        int take = skins ? 8 : 4;
        int pages = (items.Length + take - 1) / take;
        int page = 0;
        var grid = new UniformGrid { Name = "CommunityTiles", Columns = packs ? 1 : skins ? 4 : 2, Margin = new Thickness(-4,0) };
        if (!packs) grid.SizeChanged += (_,e) =>
        {
            int columns = skins ? e.NewSize.Width >= 416 ? 4 : e.NewSize.Width >= 208 ? 2 : 1
                : e.NewSize.Width >= 420 ? 2 : 1;
            if (columns != grid.Columns) grid.Columns = columns;
        };
        Control Tile(GalleryItem item)
        {
            var content = packs ? PackTile(item) : skins ? SkinTile(item) : ModTile(item);
            var button = D.Surface(content,() => ctx.Open(item.Project));
            button.Name = "CommunityProject";
            button.CornerRadius = new(5);
            button.VerticalAlignment = button.VerticalContentAlignment = VerticalAlignment.Stretch;
            HomeTip(button,item.Title + (item.Summary.Length == 0 ? "" : "\n" + item.Summary));
            var frame = new Border
            {
                Margin = new(4,4), CornerRadius = new(5), ClipToBounds = true, BorderThickness = new(1),
                BorderBrush = Ink("#E4EAF4"), Background = Ink(skins ? "#EDF3FB" : "#FBFCFE"),Child = button
            };
            return frame;
        }
        var credit = D.Caption(packs ? "SodaMC" : skins ? "ForgePixel" : "llsgllsg · CC BY-NC-SA 4.0",11.5,true);
        var index = D.Caption("",12,true);
        index.Margin = new(6,0);
        Button Step(bool next)
        {
            var button = D.Surface(D.Glyph(next ? "M2,1 L6,5 2,9" : "M6,1 L2,5 6,9",5,9),
                () => Show((page + (next ? 1 : pages-1)) % pages));
            button.Height = button.Width = 26;
            button.Name = next ? "NextGalleryPage" : "PreviousGalleryPage";
            HomeTip(button,next ? T("下一页","Next","下一頁") : T("上一页","Previous","上一頁"));
            return button;
        }
        void Show(int number)
        {
            page = number;
            index.Text = $"{page+1} / {pages}";
            grid.Children.Clear();
            foreach (var item in items.Skip(page * take).Take(take)) grid.Children.Add(Tile(item));
        }
        var pager = D.Line("Auto,Auto,Auto",Step(false),index,Step(true));
        pager.IsVisible = pages > 1;
        Show(0);
        return new StackPanel { Spacing = 3,Children = { grid,D.Line("*,Auto",credit,pager) } };
    }

    Control PackTile(GalleryItem item)
    {
        var summary = D.Caption(item.Summary,12,true);
        summary.TextWrapping = TextWrapping.Wrap;
        summary.MaxLines = 2;
        summary.LineHeight = 17;
        var more = D.Caption(T("查看整合包","View modpack","查看整合包"),12);
        more.Foreground = Blue;
        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center,Spacing = 3,
            Children = { CardHeading(item.Title,15),summary,more } };
        var row = D.Line("75,12,*",CommunityPicture(item.Image,"Blocks/CommandBlock",75),new Border(),details);
        row.Margin = new(9);
        return row;
    }

    Control SkinTile(GalleryItem item)
    {
        var label = CardHeading(item.Title,item.Title.Length > 12 ? 11.5 : 12.5);
        label.TextAlignment = TextAlignment.Center;
        label.Foreground = Ink("#123C57");
        var preview = CommunityPicture(item.Image,"Icons/NoIcon",96,true);
        preview.Margin = new Thickness(0,8);
        return new StackPanel { Children =
        {
            preview,
            new Border { Background = GalleryGradient("#68D5FF","#80F5DD"), Padding = new Thickness(4,4),
                Height = 31,Child = new Viewbox { StretchDirection = StretchDirection.DownOnly,Child = label } }
        }};
    }

    Control ModTile(GalleryItem item)
    {
        TextBlock Center(string value,double size,bool accent = false)
        {
            var text = D.Caption(value,size,true);
            text.TextAlignment = TextAlignment.Center;
            if (accent) text.Foreground = Blue;
            return text;
        }
        var title = CardHeading(item.Title,15);
        title.TextAlignment = TextAlignment.Center;
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxLines = 2;
        title.LineHeight = 19;
        title.Height = 38;
        var info = Center(item.Summary,12);
        info.TextWrapping = TextWrapping.Wrap;
        info.MaxLines = 2;
        info.LineHeight = 17;
        info.Height = 34;
        return new StackPanel
        {
            Margin = new(10,13,10,10),Spacing = 5,Children =
            {
                CommunityPicture(item.Image,"Blocks/Anvil",76,true),title,
                Center(item.Stats,12,true),Center(item.Tags,12),info,
                Center(T("在 Modrinth 查看","View on Modrinth","在 Modrinth 查看"),12,true)
            }
        };
    }
}
