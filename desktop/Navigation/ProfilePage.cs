using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Themes;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Control ProfileIdentity()
    {
        var name = CardHeading("",15);
        name.Name = "ProfilePlayerName";
        name.Classes.Add("versionHeading");
        name.MaxWidth = 255;
        var status = D.Caption("",11);
        status.Name = "ProfileAccountType";
        status.Foreground = Blue;
        var badge = new Border { Background = Ink("#E3EAFA"), CornerRadius = new(9),
            Padding = new Thickness(7,1), VerticalAlignment = VerticalAlignment.Center, Child = status };
        var row = Line(7,name,badge);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        void DisplayAccount()
        {
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(DisplayAccount); return; }
            bool premium = ctx.Accounts.HasProfile;
            var external = ctx.Account is { AuthServer: not null } account ? account : null;
            name.Text = external?.Name ?? (premium ? S.ProfileName : S.OfflineName);
            name.IsVisible = !string.IsNullOrWhiteSpace(name.Text);
            status.Text = external != null ? T("外置","External","外部") :
                premium ? T("正版","Microsoft","正版") : T("离线","Offline","離線");
        }
        row.AttachedToVisualTree += (_,_) => { ctx.Accounts.ProfileChanged += DisplayAccount; DisplayAccount(); };
        row.DetachedFromVisualTree += (_,_) => ctx.Accounts.ProfileChanged -= DisplayAccount;
        var identity = new StackPanel { Spacing = 3, Children = { ProfilePortrait(),row } };
        if (!GlassFinish || S.CommunityTheme?.Material is not { Kind: "glass" } material) return identity;
        badge.Background = Ink("#B8FFFFFF");
        identity.Margin = new Thickness(20,0);
        var pane = new MaterialSurface(material,NavigationColor("ColorObject2",((ISolidColorBrush)Blue).Color))
        {
            Name = "ProfileIdentityGlass", Margin = new Thickness(0,-7)
        };
        return new Grid { MinWidth = 144, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { pane,identity } };
    }

    static Control ProfileHeading(Control glyph,string label) => Line(7,glyph,CardHeading(label));

    Control ProfilePage()
    {
        MyCard Tile(string key,Control body) => new()
        {
            Name = "ProfileCard" + key, Padding = new Thickness(16,12), Child = body
        };
        TextBlock Value(string key,double size)
        {
            var value = CardHeading("",size);
            value.Name = "Profile" + key;
            value.Classes.Add("versionHeading");
            return value;
        }
        Control Count(string title,string icon,TextBlock value) =>
            D.Line("*,Auto",Line(8,D.Icon(icon,18),D.Caption(title,14)),value);
        Control Duration(string key,string title,string art,TextBlock value)
        {
            var glyph = D.Glyph(art,16,16);
            glyph.Stroke = Blue;
            var grid = new Grid { RowDefinitions = new("Auto,*") };
            grid.Children.Add(ProfileHeading(glyph,title));
            var metric = new Viewbox { StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0,6,0,0), Child = value };
            Grid.SetRow(metric,1);
            grid.Children.Add(metric);
            return Tile(key,grid);
        }

        var launcher = Value("JimmCLStarts",16);
        var minecraft = Value("MinecraftStarts",16);
        var total = Value("TotalPlaytime",23);
        var year = Value("YearPlaytime",23);
        var launches = Tile("Launches",new StackPanel { Spacing = 7, Children =
        {
            ProfileHeading(CardSymbol("launches",16),T("启动次数","Launches","啟動次數")),
            Count("JimmCL","Branding/JimmCL",launcher),
            Count("Minecraft","Blocks/Grass",minecraft)
        } });
        var lifetime = Duration("Total",T("累计游玩时长","All time","累計遊玩時長"),
            "M2 10 A8 8 0 1 0 4 4 L2 6 M2 1 V6 M2 6 H7 M10 6 V10 L14 12",total);
        var annual = Duration("Year",T("今年游玩时长","This year","今年遊玩時長"),
            "M2 4 H18 V18 H2 Z M2 8 H18 M6 2 V6 M14 2 V6 M6 12 H8 M12 12 H14",year);
        var metrics = new Grid { ColumnDefinitions = new("*,15,*,15,*") };
        Cell(metrics,launches,0,0);
        Cell(metrics,lifetime,0,2);
        Cell(metrics,annual,0,4);
        var week = WeeklyPlaytimeChart(true,out var updateWeek);
        // Keep the whole identity together during the same entrance as the other pages.
        var identity = new Border { Background = Brushes.Transparent, Child = ProfileIdentity() };
        bool showGallery = !Hidden("global-gallery");
        var panel = new Grid { RowDefinitions = new(showGallery ? "*,Auto,*,Auto,15,Auto,12,Auto" : "*,Auto,*,Auto,15,Auto"),
            MaxWidth = 1000, MaxHeight = 480, VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(25,0) };
        panel.RowDefinitions[0].MinHeight = panel.RowDefinitions[2].MinHeight = 14;
        Cell(panel,identity,1,0);
        Cell(panel,Tile("Week",week),3,0);
        Cell(panel,metrics,5,0);
        if (showGallery) Cell(panel,ProfileGalleryEntry(),7,0);
        var view = new ScrollViewer { Name = "MyProfilePage", Content = panel };
        return StatisticsView(view,snapshot =>
        {
            updateWeek(snapshot);
            launcher.Text = snapshot.LauncherStarts.ToString();
            minecraft.Text = snapshot.GameStarts.ToString();
            total.Text = PlayDuration(snapshot.TotalPlaytime);
            year.Text = PlayDuration(snapshot.YearPlaytime);
        },calendar:true);
    }

    Control ProfileGalleryEntry()
    {
        const string galleryGlyphPath = "M19 3H5C3.9 3 3 3.9 3 5V19C3 20.1 3.9 21 5 21H19C20.1 21 21 20.1 21 19V5C21 3.9 20.1 3 19 3ZM19 19H5V5H19V19ZM9 13.5L11.5 16.5L15 12L18 17H6L9 13.5Z";
        var galleryGlyph = D.Glyph(galleryGlyphPath,20,20);
        galleryGlyph.Stroke = Blue;
        galleryGlyph.Margin = new Thickness(0,0,10,0);
        var galleryArrow = D.Glyph("M8 5 L15 12 L8 19",14,14);
        galleryArrow.Stroke = D.Grey;
        var galleryTitle = T("全局图库","Global gallery","全域圖庫");
        var gallerySubtitle = T("查看我的截图","View my screenshots","查看我的截圖");
        var galleryText = new StackPanel { Spacing = 2, Children = {
            CardHeading(galleryTitle,15), D.Caption(gallerySubtitle,12,muted: !GlassFinish)
        } };
        var galleryRow = new Grid { ColumnDefinitions = new("Auto,*,Auto") };
        galleryRow.Children.Add(galleryGlyph);
        Grid.SetColumn(galleryText,1);
        galleryRow.Children.Add(galleryText);
        Grid.SetColumn(galleryArrow,2);
        galleryRow.Children.Add(galleryArrow);
        var globalGallery = D.Surface(new Border { Padding = new Thickness(15,11), Child = galleryRow }, () =>
        {
            if (!Hidden("global-gallery")) ShowDetail(galleryTitle,GlobalScreenshotGalleryPage());
        });
        globalGallery.Name = "GlobalGalleryEntry";
        AutomationProperties.SetName(globalGallery,galleryTitle);
        // At minimum height a cursor-relative tip can flip back over the click point.
        ToolTip.SetPlacement(globalGallery,PlacementMode.Top);
        ToolTip.SetVerticalOffset(globalGallery,-6);
        ToolTip.SetTip(globalGallery,gallerySubtitle);
        if (!GlassFinish || S.CommunityTheme?.Material is not { } material)
        {
            var card = new MyCard { Name = "ProfileGalleryCard", Margin = new Thickness(0,0,0,12), Child = globalGallery };
            // The hover and pressed fills should follow the card, including custom material corners.
            if (globalGallery.Parent is Border surface)
                globalGallery.Bind(Button.CornerRadiusProperty,surface.GetObservable(Border.CornerRadiusProperty));
            return card;
        }
        // Keep the same card material behind the button in every pointer state.
        var pane = new MaterialSurface(material,NavigationColor("ColorObject2",((ISolidColorBrush)Blue).Color))
            { Name = "ProfileGalleryGlass" };
        globalGallery.CornerRadius = new CornerRadius(double.IsFinite(material.CornerRadius)
            ? Math.Clamp(material.CornerRadius,0,32) : 6);
        return new Grid { Children = { pane,globalGallery } };
    }
}
