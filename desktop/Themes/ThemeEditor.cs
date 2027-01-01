using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using JimmCL.Desktop.Themes;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    internal void OpenThemeEditor() => OpenThemeEditor(false);
    internal async Task ImportLayoutConfiguration(string path)
    {
        var package = await Task.Run(() => new CommunityThemeStore(ctx.Data).ReadPackage(path));
        if (disposed || current != "appearance") return;
        ValidateCommunityPresentation(package.Theme);
        OpenThemeEditor(true,package);
    }

    void OpenThemeEditor(bool advanced,ThemePackage? imported = null)
    {
        var store = new CommunityThemeStore(ctx.Data);
        ThemePackage draft;
        try
        {
            // Keep images already owned by the layout. Never copy a personal
            // backdrop from the local settings or Pictures into the draft.
            draft = imported ?? store.CapturePackage(S,includeBackground:false);
            if (!advanced && !GlassFinish)
            {
                var adjusted = ComposeAppearance(true,RoundedLayout,(int)LayoutRadius,S.CommunityTheme);
                adjusted.Cards = draft.Theme.Cards;
                adjusted.Font = draft.Theme.Font;
                adjusted.LogoAsset = draft.Theme.LogoAsset;
                draft = new(adjusted,draft.Assets);
            }
        }
        catch (Exception ex)
        {
            Report(T("当前外观无法完整复制，已打开官方预设。","Couldn't copy the current appearance. Opened the official preset.","目前外觀無法完整複製，已開啟官方預設。") + ex.Message,HintKind.Red);
            draft = OfficialGlassDraft(null);
        }
        bool quickAdjustment = !advanced;
        var undo = new List<ThemePackage>();
        var holder = new Border { Name = "CommunityThemeEditor" };
        ShowDetail(T("外观","Appearance","外觀"),holder);
        ThemePackage Copy(ThemePackage value) => new(CommunityThemeStore.Clone(value.Theme), new(value.Assets, StringComparer.OrdinalIgnoreCase));
        void Remember() { undo.Add(Copy(draft)); if (undo.Count > 30) undo.RemoveAt(0); }
        void Rebuild(int selected = -1)
        {
            if (selected == -1) selected = advanced ? 0 : 4;
            advanced = selected != 4;
            if (advanced) quickAdjustment = false;
            var theme = draft.Theme;
            var status = Text("",12); status.Name = "ThemeEditorStatus";
            status.MaxHeight = 45;
            var preview = new Border { Name = "ThemeLivePreview" };
            var previewInfo = Text("",12);
            var pages = new ComboBox { Name = "ThemePreviewPage", MinWidth = 120, ItemsSource = new[] { T("主页","Home","首頁") }.Concat(theme.Pages.Keys).ToArray(), SelectedIndex = 0 };
            var previewGrid = new Grid { RowDefinitions = new("Auto,*"), ColumnDefinitions = new("*,Auto"), Margin = new Thickness(12,4) };
            Cell(previewGrid,previewInfo,0); Cell(previewGrid,pages,0,1); Cell(previewGrid,preview,1); Grid.SetColumnSpan(preview,2);
            string generated = "";
            var code = new TextBox
            {
                Name = "ThemeConfiguration",
                AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas"),
                FontSize = 13, Margin = new Thickness(0,6), MinHeight = 0, MaxLength = CommunityThemeStore.MaxManifest,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch
            };
            ScrollViewer.SetVerticalScrollBarVisibility(code,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(code,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            void ShowError(Exception ex) { status.IsVisible = true; status.Text = T("请检查配置或文件。","Check your configuration or file. ","請檢查設定檔或檔案。") + ex.Message; status.Foreground = Brushes.Firebrick; }
            void RenderPreview()
            {
                previewInfo.Text = $"{theme.Name}   ·   {theme.Author}   ·   v{theme.Version}   ·   JimmCL ≥ {theme.MinimumLauncherVersion}";
                preview.Child = ThemePreview(draft,pages.SelectedIndex > 0 ? pages.SelectedItem as string : null);
            }
            pages.SelectionChanged += (_,_) => { if (pages.SelectedIndex >= 0) RenderPreview(); };
            void Refresh()
            {
                try
                {
                    generated = Encoding.UTF8.GetString(CommunityThemeStore.SerializeManifest(theme));
                    code.Text = generated;
                    CommunityThemeStore.ValidateDraft(draft); ValidateCommunityPresentation(theme);
                    if (advanced) RenderPreview();
                    status.IsVisible = advanced;
                    status.Text = T("导出包含布局素材和主页卡片，不包含 JimmCL/Pictures 中的背景图。",
                        "Exports include layout assets and home cards. Backgrounds in JimmCL/Pictures stay local.",
                        "匯出包含版面素材和首頁卡片，不含 JimmCL/Pictures 中的背景圖。");
                    status.Foreground = ThemeLayout.Brush("muted",theme.BaseTheme);
                }
                catch (Exception ex) { ShowError(ex); }
            }
            void Change(Action action) { Remember(); action(); Refresh(); }
            TextBox Entry(string label, string value, Action<string> save, StackPanel parent, int length = 100)
            {
                var field = Field(value); field.MaxLength = length;
                field.LostFocus += (_,_) => { if (field.Text != value) { value = field.Text ?? ""; Change(() => save(value)); } };
                parent.Children.Add(Column(Text(label,12),field)); return field;
            }
            ComboBox Choice(string label, string[] values, int selected, Action<int> save, StackPanel parent)
            {
                var box = new ComboBox { ItemsSource = values, SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch };
                box.SelectionChanged += (_,_) => { if (box.SelectedIndex >= 0) Change(() => save(box.SelectedIndex)); };
                parent.Children.Add(Column(Text(label,12),box)); return box;
            }
            void Number(string label, double value, double min, double max, double step, Action<double> save, StackPanel parent)
            {
                var number = new NumericUpDown { Value = (decimal)value, Minimum = (decimal)min, Maximum = (decimal)max,
                    Increment = (decimal)step, FormatString = step < 1 ? "0.00" : "0", HorizontalAlignment = HorizontalAlignment.Stretch };
                number.ValueChanged += (_,_) => { if (number.Value is { } next) Change(() => save((double)next)); };
                parent.Children.Add(Column(Text(label,12),number));
            }
            var metadata = new StackPanel { Spacing = 10 };
            Entry(T("作品名称","Name","作品名稱"),theme.Name,v => theme.Name = v,metadata,80);
            Entry(T("作者","Author","作者"),theme.Author,v => theme.Author = v,metadata,120);
            Entry(T("作品版本","Version","作品版本"),theme.Version,v => theme.Version = v,metadata,30);
            Entry(T("最低启动器版本","Minimum launcher version","最低啟動器版本"),theme.MinimumLauncherVersion,v => theme.MinimumLauncherVersion = v,metadata,30);
            Entry(T("字体（留空使用默认）","Font (blank for default)","字型（留空使用預設）"),theme.Font,v => theme.Font = v,metadata);
            Choice(T("蓝色配色","Blue palette","藍色配色"),[T("原版蓝","Original Blue","原版藍"),T("星空蓝","Star Blue","星空藍")],theme.BaseTheme == 0 ? 0 : 1,i => theme.BaseTheme = i == 0 ? 0 : 42,metadata);
            var layout = new StackPanel { Spacing = 10 };
            Choice(T("侧栏位置","Sidebar side","側欄位置"),[T("左侧","Left","左側"),T("右侧","Right","右側")],theme.Layout.SidebarSide == "left" ? 0 : 1,i => theme.Layout.SidebarSide = i == 0 ? "left" : "right",layout);
            Choice(T("主页卡片列数","Home card columns","首頁卡片欄數"),["1","2"],theme.Layout.HomeColumns-1,i => theme.Layout.HomeColumns = i+1,layout);
            Number(T("卡片间距","Card gap","卡片間距"),theme.Layout.CardGap,0,64,1,v => theme.Layout.CardGap = v,layout);
            var adaptive = Check(T("内容宽度自适应","Responsive content width","內容寬度自適應"),theme.Layout.ContentWidth == 0);
            layout.Children.Add(adaptive);
            var width = new NumericUpDown { Minimum = 480, Maximum = 1600, Value = (decimal)(theme.Layout.ContentWidth == 0 ? 960 : theme.Layout.ContentWidth),
                Increment = 20, IsEnabled = theme.Layout.ContentWidth != 0, HorizontalAlignment = HorizontalAlignment.Stretch };
            width.ValueChanged += (_,_) => { if (width.IsEnabled && width.Value is { } v) Change(() => theme.Layout.ContentWidth = (double)v); };
            adaptive.Click += (_,_) => { width.IsEnabled = adaptive.IsChecked != true; Change(() => theme.Layout.ContentWidth = width.IsEnabled ? (double)(width.Value ?? 960) : 0); };
            layout.Children.Add(Column(Text(T("最大宽度","Maximum width","最大寬度"),12),width));
            layout.Children.Add(Text(T("完整布局树、导航按钮和每页样式可在「配置」中编辑。主页卡片也能在首页拖动、编辑，再从这里导出。",
                "Edit full layout trees, navigation buttons and page styles in Configuration. Arrange and edit home cards on Home, then export here.",
                "完整配置樹、導覽按鈕和各頁樣式可在「設定檔」編輯。首頁卡片也能在首頁拖曳、編輯，再從這裡匯出。"),12));
            var material = new StackPanel { Spacing = 10 };
            Choice(T("卡片材质","Card material","卡片材質"),[T("实心","Solid","實心"),T("玻璃","Glass","玻璃")],theme.Material.Kind == "glass" ? 1 : 0,i => theme.Material.Kind = i == 1 ? "glass" : "solid",material);
            Number(T("表面不透明度","Surface opacity","表面不透明度"),theme.Material.Opacity,.05,1,.05,v => theme.Material.Opacity = v,material);
            Number(T("背景模糊","Backdrop blur","背景模糊"),theme.Material.Blur,0,32,1,v => theme.Material.Blur = v,material);
            Number(T("蓝色染色强度","Blue tint","藍色染色強度"),theme.Material.Tint,0,.3,.01,v => theme.Material.Tint = v,material);
            Number(T("玻璃高光","Highlight","玻璃高光"),theme.Material.Highlight,0,1,.05,v => theme.Material.Highlight = v,material);
            Number(T("磨砂颗粒","Grain","磨砂顆粒"),theme.Material.Noise,0,.2,.01,v => theme.Material.Noise = v,material);
            Number(T("圆角","Corner radius","圓角"),theme.Material.CornerRadius,0,32,1,v => theme.Material.CornerRadius = v,material);
            Number(T("边缘宽度","Edge width","邊緣寬度"),theme.Material.BorderWidth,0,3,.25,v => theme.Material.BorderWidth = v,material);
            Number(T("阴影","Shadow","陰影"),theme.Material.Shadow,0,32,1,v => theme.Material.Shadow = v,material);
            var pane = new StackPanel { Spacing = 10 };
            var glass = new StackPanel { Spacing = 10 };
            var edge = new StackPanel { Spacing = 10 };
            var window = theme.WindowMaterial ?? DefaultWindowGlass();
            var enabled = Check(T("单独设置窗口材质","Customize window material","單獨設定視窗材質"),theme.WindowMaterial != null);
            enabled.Name = "EnableWindowMaterial";
            pane.Children.Add(enabled);
            var desktop = Check(T("无图时透出并模糊桌面","Blur desktop if no image","無圖時透出並模糊桌面"),window.DesktopBlur);
            desktop.Name = "EnableDesktopBlur";
            pane.Children.Add(desktop);
            void UpdateWindowFields()
            {
                glass.IsEnabled = edge.IsEnabled = enabled.IsChecked == true;
                desktop.IsEnabled = glass.IsEnabled && window.Kind == "glass";
            }
            enabled.Click += (_,_) => { Change(() => theme.WindowMaterial = enabled.IsChecked == true ? window : null); UpdateWindowFields(); };
            desktop.Click += (_,_) => Change(() => window.DesktopBlur = desktop.IsChecked == true);
            pane.Children.Add(Text(GlassBackgroundHint,12));
            Choice(T("窗口底层","Window surface","視窗底層"),[T("实心","Solid","實心"),T("玻璃","Glass","玻璃")],window.Kind == "glass" ? 1 : 0,
                i => { window.Kind = i == 1 ? "glass" : "solid"; UpdateWindowFields(); },glass);
            Number(T("窗口材质不透明度","Surface opacity","視窗材質不透明度"),window.Opacity,.05,1,.05,v => window.Opacity = v,glass);
            Number(T("底层不透明度","Backdrop opacity","底層不透明度"),window.BackdropOpacity,0,1,.05,v => window.BackdropOpacity = v,glass);
            Number(T("本地背景模糊","Local backdrop blur","本機背景模糊"),window.Blur,0,32,1,v => window.Blur = v,glass);
            Number(T("边缘折射","Edge refraction","邊緣折射"),window.Refraction,0,1,.05,v => window.Refraction = v,glass);
            Number(T("蓝色染色强度","Blue tint","藍色染色強度"),window.Tint,0,.3,.01,v => window.Tint = v,glass);
            Number(T("窗口圆角","Window corner radius","視窗圓角"),window.CornerRadius,0,32,1,v => window.CornerRadius = v,edge);
            Number(T("边缘宽度","Edge width","邊緣寬度"),window.BorderWidth,0,3,.25,v => window.BorderWidth = v,edge);
            Number(T("边缘高光","Edge highlight","邊緣高光"),window.Highlight,0,1,.05,v => window.Highlight = v,edge);
            Number(T("磨砂颗粒","Grain","磨砂顆粒"),window.Noise,0,.2,.01,v => window.Noise = v,edge);
            Number(T("窗口阴影","Window shadow","視窗陰影"),window.Shadow,0,32,1,v => window.Shadow = v,edge);
            UpdateWindowFields();
            var windows = new Grid { ColumnDefinitions = new("*,18,*,18,*"), Margin = new Thickness(12) };
            Cell(windows,pane,0,0); Cell(windows,glass,0,2); Cell(windows,edge,0,4);
            async Task ChooseTitleIcon()
            {
                if (await ctx.ChooseFileAsync() is not { } path) return;
                try
                {
                    string extension = Path.GetExtension(path).ToLowerInvariant();
                    string name = "assets/logo" + extension;
                    // A legacy layout can reuse its icon for the background.
                    if (string.Equals(name,theme.BackgroundAsset,StringComparison.OrdinalIgnoreCase))
                        name = "assets/title" + extension;
                    byte[] bytes = await Task.Run(() => CommunityThemeStore.ReadImageAsset(path,name));
                    if (disposed || !holder.IsAttachedToVisualTree() || theme != draft.Theme) return;
                    Change(() => {
                        draft.Assets[name] = bytes;
                        theme.LogoAsset = name;
                        CommunityThemeStore.PruneUnusedAssets(draft);
                    });
                }
                catch (Exception ex) { ShowError(ex); }
            }
            metadata.Children.Add(SetupButtons(
                ActionButton(T("选择标题图标","Choose title icon","選擇標題圖示"),ChooseTitleIcon),
                Click(T("清除标题图标","Clear title icon","清除標題圖示"),() => Change(() =>
                {
                    theme.LogoAsset = "";
                    CommunityThemeStore.PruneUnusedAssets(draft);
                }))));
            var design = new Grid { ColumnDefinitions = new("*,18,*,18,*"), Margin = new Thickness(12) };
            Cell(design,metadata,0,0); Cell(design,layout,0,2); Cell(design,material,0,4);
            var parse = Click(T("校验并预览配置","Validate and preview configuration","驗證並預覽設定檔"),() =>
            {
                try
                {
                    var parsed = CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes(code.Text ?? ""));
                    var candidate = new ThemePackage(parsed,draft.Assets);
                    CommunityThemeStore.ValidateDraft(candidate); ValidateCommunityPresentation(parsed);
                    Remember(); draft = Copy(candidate); Rebuild(2);
                }
                catch (Exception ex) { ShowError(ex); }
            });
            parse.Name = "ThemeValidateConfiguration";
            var config = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new Thickness(12,4) };
            Cell(config,Text(T("Shell 控制窗口，Home 控制首页，Pages 控制各页。按 Ctrl+Shift+F12 恢复内置外观。",
                "Edit JSON and validate before saving. Shell composes header/navigation/page; Home composes launch/cards. Ctrl+Shift+F12 restores the built-in appearance.",
                "Shell 控制視窗，Home 控制首頁，Pages 控制各頁。按 Ctrl+Shift+F12 恢復內建外觀。"),12),0);
            Cell(config,code,1); Cell(config,parse,2);
            parse.HorizontalAlignment = HorizontalAlignment.Left;
            var tabs = new TabControl
            {
                Name = "ThemeEditorTabs", ItemsSource = new TabItem[]
                {
                    new() { Header = T("常用选项","Common options","常用選項"),Content = new ScrollViewer { Content = design } },
                    new() { Header = T("配置","Configuration","設定檔"),Content = config },
                    new() { Header = T("布局预览","Preview","配置預覽"),Content = previewGrid },
                    new() { Header = T("窗口材质","Window material","視窗材質"),Content = new ScrollViewer { Content = windows } }
                }, SelectedIndex = advanced ? selected : 0
            };
            tabs.SelectionChanged += (_,e) =>
            {
                if (e.Source != tabs || tabs.SelectedIndex == 1 || code.Text == generated) return;
                try { ReadPendingConfiguration(); Rebuild(tabs.SelectedIndex); }
                catch (Exception ex) { tabs.SelectedIndex = 1; ShowError(ex); }
            };
            var actions = new WrapPanel { ItemSpacing = 8,LineSpacing = 6 };
            var footer = new Grid { ColumnDefinitions = new("*,Auto"),Margin = new Thickness(0,12,0,0) };
            actions.VerticalAlignment = VerticalAlignment.Center;
            Cell(footer,actions,0);
            void ReadPendingConfiguration()
            {
                if (code.Text == generated) return;
                var candidate = new ThemePackage(CommunityThemeStore.ParseManifest(Encoding.UTF8.GetBytes(code.Text ?? "")),draft.Assets);
                CommunityThemeStore.ValidateDraft(candidate); ValidateCommunityPresentation(candidate.Theme);
                Remember(); draft = Copy(candidate);
            }
            void Action(string label, Func<Task> action,bool primary = false)
            {
                var button = ActionButton(label,async () =>
                {
                    if (!holder.IsEnabled) return;
                    holder.IsEnabled = false;
                    try { await action(); }
                    catch (Exception ex) { ShowError(ex); }
                    finally { holder.IsEnabled = true; }
                });
                StyleStudioButton(button,primary);
                if (primary) Cell(footer,button,0,1);
                else actions.Children.Add(button);
            }
            Action(advanced ? T("简洁模式","Simple","簡潔模式") : T("高级编辑","Advanced","進階編輯"),() =>
            {
                ReadPendingConfiguration(); Rebuild(advanced ? 4 : 0); return Task.CompletedTask;
            });
            Action(T("导入","Import","匯入"),async () =>
            {
                if (await ctx.ChooseFileAsync() is not { } path) return;
                var candidate = await Task.Run(() => store.ReadPackage(path));
                ValidateCommunityPresentation(candidate.Theme);
                Remember(); draft = candidate; Rebuild(2);
            });
            Action(T("撤销","Undo","復原"),() => { if (code.Text != generated) Rebuild(1); else if (undo.Count > 0) { draft = undo[^1]; undo.RemoveAt(undo.Count-1); Rebuild(); } return Task.CompletedTask; });
            if (advanced) Action(T("复制","Duplicate","複製"),() => { ReadPendingConfiguration(); Remember(); draft = Copy(draft); draft.Theme.Name = draft.Theme.Name[..Math.Min(73,draft.Theme.Name.Length)] + " (copy)"; draft.Theme.StoredId = ""; Rebuild(); return Task.CompletedTask; });
            Action(T("官方预设","Official preset","官方預設"),() => { Remember(); draft = advanced ? new(GlassThemeExample(),[]) : OfficialGlassDraft(draft); Rebuild(advanced ? 2 : 4); return Task.CompletedTask; });
            if (advanced) Action(T("导出","Export","匯出"),async () =>
            {
                ReadPendingConfiguration();
                CommunityThemeStore.ValidateDraft(draft); ValidateCommunityPresentation(draft.Theme);
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                { SuggestedFileName = "My-layout.jimmtheme",DefaultExtension = "jimmtheme",FileTypeChoices = [new FilePickerFileType("JimmCL layout") { Patterns = ["*.jimmtheme"] }] });
                if (file?.TryGetLocalPath() is not { } path) return;
                var snapshot = Copy(draft);
                CommunityThemeStore.PruneUnusedAssets(snapshot);
                await Task.Run(() => store.Export(path,snapshot)); status.IsVisible = true; status.Text = T("已导出。","Exported.","已匯出。");
            });
            Action(T("保存并应用","Save and apply","儲存並套用"),async () =>
            {
                ReadPendingConfiguration();
                ValidateCommunityPresentation(draft.Theme);
                if (quickAdjustment)
                {
                    SetAppearanceLayers(draft.Theme.WindowMaterial?.Kind == "glass",RoundedLayout,adjustment:draft.Theme);
                    return;
                }
                var snapshot = Copy(draft);
                CommunityThemeStore.PruneUnusedAssets(snapshot);
                var saved = await Task.Run(() => store.Save(snapshot));
                if (disposed || !holder.IsAttachedToVisualTree()) return;
                store.Apply(S,saved); ctx.Save(); ReloadSetup();
            },true);
            var grid = new Grid { RowDefinitions = new("*,Auto,Auto"),Margin = new Thickness(24,18,24,18) };
            if (advanced) Cell(grid,tabs,0);
            else Cell(grid,QuickGlassSettings(draft,Remember,() => Rebuild(4)),0);
            Cell(grid,footer,1); Cell(grid,status,2); holder.Child = grid;
            Refresh();
        }
        Rebuild(imported != null ? 2 : advanced ? 1 : 4);
    }

    static WindowMaterialOptions DefaultWindowGlass() => new()
    {
        Kind = "glass", DesktopBlur = true, BackdropOpacity = .12, Opacity = .23, Blur = 0, Tint = .03,
        Highlight = .85, Noise = 0, CornerRadius = 18, BorderWidth = 0, Shadow = 0,
        Refraction = .74
    };

    internal static CommunityTheme GlassThemeExample() => new()
    {
        Name = "JimmCL Glass", Author = "JimmCL", Version = "1.2.0", BaseTheme = 42,
        WindowShape = new() { RoundedLayout = true, CornerRadius = 18, FloatingSidebar = true },
        WindowMaterial = DefaultWindowGlass(),
        Material = new() { Kind = "glass",Opacity = .58, Blur = 17,Tint = .025,Highlight = .84,CornerRadius = 18,BorderWidth = 1,Shadow = 10 },
        Layout = new() { HomeColumns = 2, CardGap = 15, SidebarSide = "left", Backdrop = "desktop" },
        Cards = [new("version"),new("shortcuts"),new("tips")],
        Home = new() { Kind = "grid", Columns = "Auto,*",Children =
        [
            new() { Kind = "border",Margin = "18,20,0,20",
                Material = new() { Kind = "glass",Opacity = .57, Blur = 20,Highlight = .92,CornerRadius = 22,BorderWidth = 1,Shadow = 12 },
                Children = [new() { Kind = "slot", Slot = "launch" }] },
            new() { Kind = "slot",Slot = "cards",Column = 1 }
        ] }
    };
    // Build an inert scaled representation. Previewing never creates accounts,
    // network feeds, game tasks or page controllers.
    Control ThemePreview(ThemePackage package, string? pageId)
    {
        var t = package.Theme;
        var accent = ThemeLayout.Brush("accent",t.BaseTheme);
        var localBackground = t.Layout.Backdrop == "desktop" && externalWallpaper ? wallpaper : null;
        var backdrop = new Grid { Width = 920, Height = 525, ClipToBounds = true, IsHitTestVisible = false,
            Background = t.Layout.Backdrop == "ice" ? IceBackdrop.Create(t.BaseTheme) : Ink("#F5F5F5") };
        backdrop.Resources["JimmBlue"] = accent;
        // A plain draft must never pick up the live window's glass image.
        backdrop.SetValue(GlassLens.SceneProperty,null);
        backdrop.Resources["JimmDesktopFrost"] = t.Layout.Backdrop == "desktop" && localBackground == null && t.WindowMaterial?.Kind == "glass";
        backdrop.Resources["ColorObject2"] = ((ISolidColorBrush)accent).Color;
        double frameRadius = t.WindowShape?.CornerRadius ?? t.WindowMaterial?.CornerRadius ?? 6;
        backdrop.Clip = new RectangleGeometry { Rect = new Rect(0,0,920,525), RadiusX = frameRadius, RadiusY = frameRadius };
        if (t.WindowMaterial is { } window)
        {
            backdrop.Children.Add(new MaterialSurface(window with { CornerRadius = 0, Shadow = 0 },((ISolidColorBrush)accent).Color));
        }
        foreach (var (key,token) in new[] { ("ColorBrush8","surface"), ("ColorBrush5","muted"), ("ColorBrush1","text") })
            backdrop.Resources[key] = ThemeLayout.Brush(token,t.BaseTheme);
        MyCard Tile(string title,string body)
        {
            var card = new MyCard { Padding = new Thickness(19) };
            card.ApplyMaterial(t.Material);
            card.Child = new StackPanel { Spacing = 12,Children = {new TextBlock {Text = title,FontSize = 17,Foreground = accent,FontWeight = FontWeight.SemiBold},
                new TextBlock {Text = body,TextWrapping = TextWrapping.Wrap,Foreground = ThemeLayout.Brush("text",t.BaseTheme)} } };
            return card;
        }
        Bitmap? Image(string asset) => package.Assets.TryGetValue(asset,out var data) ? new Bitmap(new MemoryStream(data,false)) : null;
        void WhenVisible(string asset,Action<Bitmap?> assign)
        {
            if (asset.Length == 0) return;
            Bitmap? bitmap = null;
            backdrop.AttachedToVisualTree += (_,_) => assign(bitmap = Image(asset));
            backdrop.DetachedFromVisualTree += (_,_) => { assign(null); bitmap?.Dispose(); bitmap = null; };
        }
        Control view;
        if (pageId is not null && t.Pages.TryGetValue(pageId, out var template))
        {
            var section = groups.SelectMany(g => g.Pages).FirstOrDefault(p => p.Id == pageId);
            var content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Children = {
                Tile(section?.Label ?? pageId, T("原生页面内容","Native page content","原生頁面內容")),
                Tile("Minecraft","Java Edition") } };
            view = ThemeLayout.Build(template,new Dictionary<string,Control> { ["content"] = content },t.BaseTheme,_ => {},Image,t.Material);
        }
        else
        {
            var cards = new HomeCardPanel { Columns = t.Layout.HomeColumns, Gap = t.Layout.CardGap, Margin = new Thickness(24), VerticalAlignment = VerticalAlignment.Top };
            if (t.Layout.ContentWidth > 0) cards.MaxWidth = t.Layout.ContentWidth;
            foreach (var card in t.Cards.Where(c => !c.Hidden).Take(10))
            {
                var tile = Tile(card.Kind == "custom" ? card.Title : CardName(card.Kind), card.Kind switch
                {
                    "shortcuts" => T("下载游戏     Mod     整合包     世界","Download     Mod     Modpack     World","下載遊戲     Mod     整合包     世界"),
                    "tips" => T("在配置中调整卡片布局和材质。","Edit card layout and materials in Configuration.","在設定檔中調整卡片配置和材質。"),
                    _ => "Minecraft   ·   Java Edition"
                });
                tile.Name = "HomeCard_" + card.Kind;
                cards.Children.Add(tile);
            }
            if (cards.Children.Count == 0) cards.Children.Add(Tile(T("添加卡片","Add card","新增卡片"),"＋"));
            var parts = new Dictionary<string,Control>
            {
                ["modes"] = new TextBlock { Text = T("正版        离线","Microsoft       Offline","正版        離線"), Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                ["profile"] = new TextBlock { Text = "Player", FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                ["play"] = new Button { Content = T("启动游戏","Play","啟動遊戲"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Height = 54, Background = accent, Foreground = Brushes.White },
                ["versions"] = new Button { Content = T("版本选择","Select version","版本選擇"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Height = 35 }
            };
            var standard = new LayoutNode { Kind = "grid", Rows = "49,*,54,10,35", Margin = "20,0,20,20", Children =
            [
                new() { Kind = "slot", Slot = "modes" }, new() { Kind = "slot", Slot = "profile", Row = 1 },
                new() { Kind = "slot", Slot = "play", Row = 2 }, new() { Kind = "slot", Slot = "versions", Row = 4 }
            ] };
            var launch = new Border { Width = 300, Name = "PanLaunchLeft",
                Child = ThemeLayout.Build(t.Launch ?? standard,parts,t.BaseTheme,_ => {},Image,t.Material) };
            if (t.Home == null && t.WindowShape?.FloatingSidebar == true)
            {
                launch.Margin = new Thickness(12);
                launch.Width = 276;
                launch.Background = Brushes.White;
                launch.CornerRadius = new CornerRadius(16);
            }
            if (t.Home != null) view = ThemeLayout.Build(t.Home,new Dictionary<string,Control> { ["launch"] = launch,["cards"] = cards },t.BaseTheme,_ => {},Image,t.Material);
            else
            {
                var g = new Grid { ColumnDefinitions = new(t.Layout.SidebarSide == "right" ? "*,Auto" : "Auto,*") };
                Cell(g,launch,0,t.Layout.SidebarSide == "right" ? 1 : 0); Cell(g,cards,0,t.Layout.SidebarSide == "right" ? 0 : 1);
                view = g;
            }
        }
        var navigation = Tile(T("导航","Navigation","導覽"),T("版本\n\n资源\n\n社交\n\n设置","Versions\n\nResources\n\nSocial\n\nSettings","版本\n\n資源\n\n社交\n\n設定"));
        navigation.Width = 155; navigation.IsVisible = pageId != null;
        if (t.WindowShape?.FloatingSidebar == true) navigation.Margin = new Thickness(12);
        var logo = new Image { Width = 80, Height = 26, Stretch = Stretch.Uniform, IsVisible = t.LogoAsset.Length > 0 };
        var title = new Border { Height = 48,Background = accent,Padding = new Thickness(18,10),Child =
            new StackPanel { Spacing = 28, Orientation = Orientation.Horizontal, Children = { logo,
                new TextBlock { Text = (logo.IsVisible ? "" : "JimmCL       ") + T("启动       资源       社交       设置","Play       Resources       Social       Settings","啟動       資源       社交       設定"),
                    Foreground = Brushes.White,FontSize = 16,VerticalAlignment = VerticalAlignment.Center } } } };
        WhenVisible(t.LogoAsset,b => logo.Source = b);
        if (t.Shell != null) backdrop.Children.Add(ThemeLayout.Build(t.Shell,new Dictionary<string,Control>
            { ["header"] = title,["navigation"] = navigation,["page"] = view },t.BaseTheme,_ => {},Image,t.Material));
        else
        {
            bool right = t.Layout.SidebarSide == "right";
            var g = new Grid { RowDefinitions = new("48,*"), ColumnDefinitions = new(right ? "*,Auto" : "Auto,*") };
            Cell(g,title,0); Grid.SetColumnSpan(title,2);
            Cell(g,view,1,right ? 0 : 1); Cell(g,navigation,1,right ? 1 : 0);
            backdrop.Children.Add(g);
        }
        if (t.WindowMaterial is { Kind: "glass" } glass && (t.Layout.Backdrop == "desktop" || t.BackgroundAsset.Length != 0))
        {
            var liquid = new LiquidBackdrop();
            backdrop.Children.Insert(0,liquid);
            if (t.Layout.Backdrop == "desktop") liquid.Configure(localBackground,t.BaseTheme,glass);
            else WhenVisible(t.BackgroundAsset,b => liquid.Configure(b,t.BaseTheme,glass));
        }
        else if (t.Layout.Backdrop != "desktop") WhenVisible(t.BackgroundAsset,b => backdrop.Background = b == null ? null : new ImageBrush(b) { Stretch = Stretch.UniformToFill });
        if (t.Font.Length > 0) backdrop.SetValue(TextBlock.FontFamilyProperty,new FontFamily(t.Font));
        ThemeStyles.ApplyPreview(backdrop,t);
        return new Viewbox { Stretch = Stretch.Uniform, Child = backdrop, Margin = new Thickness(8) };
    }
}
