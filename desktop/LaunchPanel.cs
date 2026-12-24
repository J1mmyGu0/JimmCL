using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using JimmCL.Desktop.Skins;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    static void Cell(Grid grid, Control child, int row, int column = 0)
    {
        Grid.SetRow(child,row);
        Grid.SetColumn(child,column);
        grid.Children.Add(child);
    }
    Control Home()
    {
        var external = clients.Selected();
        var ids = Game.Installed().ToArray();
        if (external == null && !ids.Contains(S.Version) && (S.Version.Length != 0 || ids.Length > 0))
            ctx.SelectVersion(ids.FirstOrDefault() ?? "");
        bool available = external != null || S.Version.Length > 0;
        string caption = external?.Name ?? (available ? DisplayName(S.Version,ctx.For(S.Version)) :
            T("未找到可用的游戏版本","No game version found","未找到可用的遊戲版本"));
        var view = new Grid { ColumnDefinitions = new("300,*") };
        var left = new Border { Background = Ink("#FCFEFEFE") };
        view.Children.Add(left);
        Cell(view,Divider(),0,1);
        var panel = new Grid { RowDefinitions = new("49,*,54,10,35,20"), Margin = new Thickness(20,0) };
        left.Child = panel;
        var ms = LoginTab("RadioLoginType5",T("正版","Microsoft","正版"));
        var offline = LoginTab("RadioLoginType0",T("离线","Offline","離線"));
        var modes = Line(10,ms,offline);
        modes.HorizontalAlignment = HorizontalAlignment.Center;
        modes.Margin = new Thickness(0,22,0,0);
        panel.Children.Add(modes);
        var profile = new Border { VerticalAlignment = VerticalAlignment.Center };
        Cell(panel,profile,1);
        var player = new AutoCompleteBox { ItemsSource = S.OfflineNames, Text = S.OfflineName, MinimumPrefixLength = 0,
            Height = 28, PlaceholderText = T("游戏用户名","Player name","遊戲使用者名稱") };
        var legacy = Column(Avatar(false),player);
        legacy.Spacing = 15;
        legacy.Margin = new Thickness(0,0,0,5);
        bool provider = ctx.Account.AuthServer != null;
        bool microsoft = !provider && (S.PreferMicrosoft ?? (S.Microsoft || (S.OfflineNames.Count == 0 && S.OfflineName == "Player")));
        void SelectMode(bool online, bool change)
        {
            if (change)
            {
                if (operation != null) return;
                try { ctx.Accounts.SelectMode(online); }
                catch (Exception ex) { Report(ex.Message); return; }
                provider = false;
            }
            microsoft = online;
            ms.Classes.Set("current",online);
            offline.Classes.Set("current",!online && !provider);
            if (provider || (online && S.Microsoft && S.ProfileName.Length != 0))
                profile.Child = SignedIn(provider ? ctx.Account.Name : S.ProfileName,!provider);
            else if (online) profile.Child = MicrosoftLogin();
            else
            {
                profile.Child = legacy;
            }
        }
        ms.Click += (_,_) => { if (!microsoft) SelectMode(true,true); };
        offline.Click += (_,_) => { if (microsoft || provider) SelectMode(false,true); };
        SelectMode(microsoft,false);
        var game = Text(available ? T("启动游戏","Launch game","啟動遊戲") : T("下载游戏","Download game","下載遊戲"));
        game.HorizontalAlignment = HorizontalAlignment.Center;
        var version = Text(caption,11);
        version.TextTrimming = TextTrimming.CharacterEllipsis;
        version.TextWrapping = TextWrapping.NoWrap;
        version.Foreground = Ink("#909090");
        version.HorizontalAlignment = HorizontalAlignment.Center;
        var label = Column(game,version);
        label.Spacing = 2;
        var launch = ActionButton(game.Text!,async () =>
        {
            if (!available) { await Navigate("install"); return; }
            if (operation != null) return;
            if (external?.Kind != "lunar")
            {
                if (!provider && !microsoft)
                {
                    ctx.Accounts.UseOffline(player.Text?.Trim() ?? "");
                }
                else if (microsoft && (!S.Microsoft || ctx.Account.Type != "msa"))
                {
                    Report(T("请在登录账号后再启动游戏！","Sign in before launching the game.","請先登入帳號再啟動遊戲！"));
                    return;
                }
            }
            await StartFromHome(left,panel,caption,external?.Kind);
        },true);
        launch.Content = label;
        launch.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        launch.HorizontalAlignment = HorizontalAlignment.Stretch;
        launch.Padding = new Thickness(12,0);
        launch.Height = 54;
        launch.UseLayoutRounding = false;
        launch.BorderBrush = S.Theme == 0 ? Blue : Ink("#203981");
        AutomationProperties.SetName(launch,game.Text!);
        ToolTip.SetTip(launch,caption);
        Cell(panel,launch,2);
        var select = ActionButton(T("版本选择","Select version","版本選擇"),() => Navigate("instances"));
        select.HorizontalAlignment = HorizontalAlignment.Stretch;
        select.Height = 35;
        select.UseLayoutRounding = false;
        var buttons = new Grid { UseLayoutRounding = false, ColumnDefinitions = new(available ? "*,10,*" : "*") };
        buttons.Children.Add(select);
        if (available)
        {
            var configure = ActionButton(T("版本设置","Version settings","版本設定"),() => Navigate("instance"));
            configure.Padding = select.Padding = new Thickness(4,0);
            configure.Height = 35;
            configure.UseLayoutRounding = false;
            configure.HorizontalAlignment = HorizontalAlignment.Stretch;
            Cell(buttons,configure,0,2);
        }
        Cell(panel,buttons,4);
        player.KeyDown += (_,e) =>
        {
            if (e.Key == Key.Enter && !player.IsDropDownOpen) { e.Handled = true; launch.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); }
        };
        return view;
    }
    Button LoginTab(string id,string name)
    {
        var label = Text(name,14);
        label.TextWrapping = TextWrapping.NoWrap;
        return Bare("pill",name,Line(6,Glyph(id,14),label));
    }
    async Task StartFromHome(Border left,Grid panel,string caption,string? kind)
    {
        var title = Text(T("正在启动游戏","Launching game","正在啟動遊戲"),16);
        title.Foreground = Blue;
        var version = Text(caption,13.5);
        launchPhase = Text(T("准备启动","Preparing","準備啟動"));
        var abort = Click(T("取消","Cancel","取消"),() => operation?.Cancel());
        abort.Width = 130;
        abort.Height = 35;
        var progress = Column(title,version,new ProgressBar { Height = 4, IsIndeterminate = true },launchPhase,abort);
        foreach (var child in new Control[]{ title,version,abort,launchPhase }) child.HorizontalAlignment = HorizontalAlignment.Center;
        progress.Spacing = 16;
        progress.Margin = new Thickness(30,0);
        progress.VerticalAlignment = VerticalAlignment.Center;
        hint.IsVisible = false;
        isLaunching = true;
        left.Child = progress;
        try { await Run(kind == null ? Launch : ct => clients.LaunchSelectedAsync(kind,ct)); }
        finally
        {
            left.Child = panel;
            isLaunching = false;
            launchPhase = null;
            ShowHint();
        }
    }
    Control SignedIn(string name,bool microsoft)
    {
        var data = new Grid { RowDefinitions = new("75,30,13,30,19"), Margin = new Thickness(0,60,0,5), Background = Brushes.Transparent };
        var face = Avatar(microsoft);
        face.VerticalAlignment = VerticalAlignment.Top;
        Cell(data,face,0);
        var user = Text(name);
        user.FontSize = 17;
        user.FontWeight = FontWeight.Normal;
        user.TextWrapping = TextWrapping.NoWrap;
        user.TextTrimming = TextTrimming.CharacterEllipsis;
        user.HorizontalAlignment = HorizontalAlignment.Center;
        Cell(data,user,1);
        Button IconAction(string key,string label,Func<Task> action)
        {
            var button = ActionButton(label,action);
            button.Content = Glyph(key,15);
            button.Classes.Add("flat");
            button.Width = button.Height = 24;
            ToolTip.SetTip(button,label);
            AutomationProperties.SetName(button,label);
            return button;
        }
        var actions = Line(9,
            IconAction("BtnSkin",T("皮肤衣柜","Wardrobe","皮膚衣櫃"),OpenWardrobe),
            IconAction("BtnEdit",T("账号管理","Accounts","帳號管理"),() => Navigate("accounts")),
            IconAction("BtnExit",T("退出登录","Sign out","登出"),async () =>
            {
                await ctx.Accounts.SignOut();
                S.PreferMicrosoft = true; ctx.Save(); ShowHome();
            }));
        var tray = new Border { CornerRadius = new CornerRadius(5), Background = Ink("#112B49B2"), Padding = new Thickness(10,3),
            Child = actions, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0, IsHitTestVisible = false };
        if (S.Animations) tray.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(140) }];
        data.PointerEntered += (_,_) => { tray.Opacity = 1; tray.IsHitTestVisible = true; };
        data.PointerExited += (_,_) => { tray.Opacity = 0; tray.IsHitTestVisible = false; };
        data.GotFocus += (_,_) => { tray.Opacity = 1; tray.IsHitTestVisible = true; };
        Cell(data,tray,3);
        return data;
    }
    async Task OpenWardrobe()
    {
        if (await AcceptTerms(true)) ShowDetail(T("皮肤衣柜","Wardrobe","皮膚衣櫃"),skins.Wardrobe());
    }
    Control Avatar(bool premium)
    {
        var host = new Grid { Width = 64, Height = 64, Effect = new DropShadowEffect { BlurRadius = 10, OffsetX = 0, OffsetY = 0, Color = Color.Parse("#243568"), Opacity = .2 } };
        var button = Bare("flat",T("皮肤衣柜","Wardrobe","皮膚衣櫃"),host);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Click += async (_,_) => { try { await OpenWardrobe(); } catch (Exception ex) { Report(ex.Message); } };
        string fallback = Path.Combine(AppContext.BaseDirectory,"Images","Skins","Steve.png");
        string active = premium ? S.ProfileSkin : ctx.OfflineSkinPath;
        Bitmap? texture = null;
        void Paint(string path)
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4194304) return;
            var bitmap = new Bitmap(path);
            int unit = bitmap.PixelSize.Width / 64;
            if (unit < 1 || bitmap.PixelSize.Height < unit * 16) { bitmap.Dispose(); return; }
            host.Children.Clear();
            texture?.Dispose();
            texture = bitmap;
            foreach (var (x,size) in new[]{ (8,48), (40,56) })
            {
                var image = new Image { Source = new CroppedBitmap(bitmap,new PixelRect(x*unit,8*unit,8*unit,8*unit)),
                    Width = size, Height = size, Stretch = Stretch.Fill, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                RenderOptions.SetBitmapInterpolationMode(image,BitmapInterpolationMode.None);
                host.Children.Add(image);
            }
        }
        CancellationTokenSource? loader = null;
        button.AttachedToVisualTree += async (_,_) =>
        {
            try
            {
                Paint(fallback);
                if (!premium) { Paint(active); return; }
                if (!Uri.TryCreate(active,UriKind.Absolute,out var url) || url.Scheme != "https" || url.Host != "textures.minecraft.net" ||
                    !url.AbsolutePath.StartsWith("/texture/",StringComparison.Ordinal)) return;
                var key = url.Segments.Last();
                if (key.Length is < 16 or > 64 || !key.All(Uri.IsHexDigit)) return;
                var folder = Path.Combine(ctx.Data,"avatars");
                string file = Path.Combine(folder,key + ".png");
                if (!File.Exists(file))
                {
                    loader = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                    var token = loader.Token;
                    using var response = await ctx.Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
                    response.EnsureSuccessStatusCode();
                    await response.Content.LoadIntoBufferAsync(4194304,token);
                    var bytes = await response.Content.ReadAsByteArrayAsync(token);
                    if (!SkinImage.IsJavaSkin(SkinImage.Decode(bytes))) return;
                    token.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(folder);
                    LocalState.Write(file,bytes);
                }
                Paint(file);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
        };
        button.DetachedFromVisualTree += (_,_) =>
        {
            loader?.Cancel(); loader?.Dispose(); loader = null;
            host.Children.Clear();
            texture?.Dispose(); texture = null;
        };
        return button;
    }
    Control MicrosoftLogin()
    {
        var logo = Glyph("MsLogo",40);
        logo.Foreground = Blue; logo.Opacity = .7;
        var options = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Height = 28, SelectedIndex = 0,
            ItemsSource = new[] { T("添加新账号","Add account","新增帳號"), T("外置登录","Other provider","外部登入") } };
        options.SelectedIndex = 0;
        var code = new SelectableTextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center };
        var login = ActionButton(T("登录","Sign in","登入"),async () =>
        {
            if (options.SelectedIndex == 1) { await Navigate("accounts"); return; }
            await Run(async ct =>
            {
                try
                {
                    await ctx.Accounts.ResolveAsync(ct,(url,challenge) =>
                    {
                        code.Text = T("在微软网页输入代码","Enter this code on the Microsoft page","在微軟網頁輸入代碼") + "   " + challenge;
                        code.IsVisible = true;
                        ctx.Open(url.AbsoluteUri);
                        return Task.CompletedTask;
                    });
                    ShowHome();
                }
                finally { code.IsVisible = false; code.Text = ""; }
            });
        },true);
        login.Width = ctx.Language == "en-US" ? 80 : 60;
        login.Padding = new Thickness(3,0);
        var credentials = new Grid { ColumnDefinitions = new("*,10,Auto"), Margin = new Thickness(0,25,0,10), Children = { options } };
        Cell(credentials,login,0,2);
        var buy = Click(T("»  购买正版","»  Buy Minecraft","»  購買正版"),() => ctx.Open("https://www.minecraft.net/store/minecraft-java-bedrock-edition-pc"));
        var site = Click(T("»  前往官网","»  Official website","»  前往官網"),() => ctx.Open("https://www.minecraft.net/"));
        buy.Classes.Add("link"); site.Classes.Add("link");
        var links = Line(30,buy,site);
        links.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Column(logo,credentials,links,code);
        body.Spacing = 0;
        return body;
    }
}
