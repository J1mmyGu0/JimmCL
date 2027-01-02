using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;
using Icons = JimmCL.Desktop.Clients.InstanceIcons;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    InstancePresentation? display;
    readonly GameEngine.InstalledVersions installedVersions = new();
#if SOCIAL_HEADLESS_TESTS
    internal Func<string, CancellationToken, Task<string>>? VersionRepairFixture { get; set; }
#endif
    InstancePresentation VersionDisplay => display ??= new(ctx);
    IBrush InstanceAccent => Application.Current?.Resources["JimmBlue"] as IBrush ?? UiKit.Accent;

    static readonly Dictionary<string,Geometry> instancePaths = [];
    static Control InstanceGlyph(string data, IBrush brush, int size = 16)
    {
        if (!instancePaths.TryGetValue(data, out var shape))
        {
            try { shape = Geometry.Parse(data); }
            catch (FormatException) { shape = Geometry.Parse("M0,0 H16 V16 H0 Z M2,2 V14 H14 V2 Z"); }
            instancePaths[data] = shape;
        }
        return new Avalonia.Controls.Shapes.Path
        {
            Width = size, Height = size, Data = shape, Fill = brush, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
    }

    internal Control VersionIcon(string name, int size = 32)
    {
        if (name == "Lunar") return InstanceGlyph(Icons.Lunar, Brushes.Black, size);
        if (name == "Horizon") return new PathIcon
        {
            Data = Icons.Horizon, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center
        };
        if (!Path.IsPathFullyQualified(name)) return DownloadStyle.Icon("Blocks/" + name, size);
        try
        {
            if (!icons.TryGetValue(name, out var icon) && File.Exists(name))
            {
                using var source = File.OpenRead(name);
                icon = Bitmap.DecodeToWidth(source, 96);
                icons[name] = icon;
            }
            if (icon != null)
            {
                var image = new Image { Source = icon, Width = size, Height = size, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
                return image;
            }
        }
        catch (Exception) { /* An obsolete custom icon should not block game selection. */ }
        return InstanceGlyph(Icons.Overview, InstanceAccent, size);
    }

    static string DefaultIcon(string loader) => loader switch
    {
        "Fabric" or "Quilt" or "LegacyFabric" => "Fabric", "Forge" or "Cleanroom" => "Anvil", "NeoForge" => "NeoForge", _ => "Grass"
    };

    internal string JavaIconName(string id)
    {
        var saved = VersionDisplay.Get(Path.Combine(ctx.Root, "versions", id)).Icon;
        return string.IsNullOrWhiteSpace(saved) ? DefaultIcon(ctx.Describe(id).Loader) : saved;
    }

    static Control VersionSplit(int width, Control menu, Control content, bool folders = false)
        => new SplitPage(width,new ScrollViewer
        {
            Name = "PanVersionLeft", Content = menu,
            Margin = folders ? new Thickness(0,0,0,5) : default
        },content,scaleLeft:false,key:folders ? "folders" : "instance");

    static int VersionLabelWidth(string value, int size)
    {
        var label = TrimLabel(value,size);
        label.Measure(Size.Infinity);
        return (int)Math.Ceiling(label.DesiredSize.Width);
    }

    static TextBlock TrimLabel(string value, int size = 13) => new()
    {
        Text = value, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    static Control PairLabel(string title, string hint)
    {
        var line = TrimLabel(hint, 12);
        line.Classes.Add("secondary");
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { TrimLabel(title, 14), line } };
    }

    static void FlatButton(Button b)
    {
        b.Classes.Add("flat");
        b.BorderThickness = new Thickness(0);
        b.CornerRadius = new CornerRadius(3);
        b.Padding = default;
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
    }

    Button VersionRepairTool(string title, Func<Task> click)
    {
        var b = ActionButton(title, click);
        FlatButton(b);
        AutomationProperties.SetName(b,title);
        b.Width = b.Height = 25;
        b.MinHeight = b.MinWidth = 0;
        var colors = Application.Current!.Resources;
        var normal = (IBrush)colors["ColorBrush4"]!;
        b.Background = Brushes.Transparent;
        b.Foreground = normal;
        b.Content = ResourceGlyph.Create("wrench",16.5);
        b.UseLayoutRounding = false;
        b.PointerEntered += (_,_) => b.Foreground = (IBrush)colors["ColorBrush2"]!;
        b.PointerExited += (_,_) => b.Foreground = normal;
        ToolTip.SetTip(b,title);
        return b;
    }

    Button VersionTool(string title, string path, Func<Task> click, bool inline = false)
    {
        var b = ActionButton(title, click);
        FlatButton(b);
        AutomationProperties.SetName(b,title);
        b.Width = b.Height = inline ? 25 : 30;
        b.MinHeight = b.MinWidth = 0;
        if (inline)
        {
            var colors = Application.Current!.Resources;
            var normal = (IBrush)colors["ColorBrush4"]!;
            var glyph = (Avalonia.Controls.Shapes.Path)InstanceGlyph(path, normal);
            glyph.Width = glyph.Height = 16.5;
            glyph.UseLayoutRounding = b.UseLayoutRounding = false;
            b.Background = Brushes.Transparent;
            b.Content = glyph;
            b.PointerEntered += (_,_) => glyph.Fill = (IBrush)colors["ColorBrush2"]!;
            b.PointerExited += (_,_) => glyph.Fill = normal;
        }
        else b.Content = InstanceGlyph(path, Brushes.DimGray, 15);
        ToolTip.SetTip(b, title);
        return b;
    }

    async Task RepairVersion(GameEngine.InstalledVersion source, string id, Action refresh)
    {
        if (runningGames != 0)
        {
            Report(T("请先关闭游戏并等待任务完成。", "Close the game and finish active tasks first.",
                "請先關閉遊戲並等候工作完成。"), HintKind.Red);
            return;
        }
        await Run(async ct =>
        {
            if (!await ctx.WarnAsync(
                    T("我们将按照预设错误类型进行修复，建议修复前先备份，以防是未知的需要特殊修复步骤的版本，若要继续进行修复请点击继续按钮，若要退出修复请点击取消",
                        "We will repair this version according to the preset error type. Back up the files first in case this is an unknown error that needs special repair steps. To continue repairing, click Continue; to exit, click Cancel.",
                        "我們將依照預設錯誤類型進行修復，建議修復前先備份，以防是未知且需要特殊修復步驟的版本，若要繼續進行修復請點擊繼續按鈕，若要退出修復請點擊取消"),
                    T("修复版本", "Repair version", "修復版本"), T("继续", "Continue", "繼續"))) return;
            VersionRepairResult result;
#if SOCIAL_HEADLESS_TESTS
            if (VersionRepairFixture != null)
                result = new(VersionRepairStatus.Repaired, await VersionRepairFixture(id, ct));
            else
#endif
                result = await ctx.RepairVersionAsync(source, ct);
            if (result.Status != VersionRepairStatus.Repaired)
            {
                ctx.Status(RepairFailureText(result), HintKind.Red);
                return;
            }
            refresh();
            ctx.Status(string.Format(T("已修复版本元数据。原文件已备份到：{0}",
                "Version metadata repaired. The original file is backed up at: {0}",
                "已修復版本中繼資料。原檔案已備份到：{0}"), result.BackupPath), HintKind.Green);
        });
    }

    string RepairFailureText(VersionRepairResult result) => result.Status switch
    {
        VersionRepairStatus.SourceUnavailable => T(
            "无法获取 Mojang 官方修复文件，请检查网络后重试。",
            "Could not fetch Mojang's official repair file. Check the network and try again.",
            "無法取得 Mojang 官方修復檔案，請檢查網路後重試。"),
        VersionRepairStatus.SourceInvalid => T(
            "Mojang 官方版本清单没有可用的该版本数据，未修改版本文件。",
            "Mojang's official version manifest has no usable data for this version. The version file was not changed.",
            "Mojang 官方版本清單沒有可用的該版本資料，未修改版本檔案。"),
        VersionRepairStatus.FileChanged => T(
            "版本文件在修复前发生了变化，请刷新后重试。",
            "The version file changed before the repair completed. Refresh and try again.",
            "版本檔案在修復前發生了變化，請重新整理後重試。"),
        VersionRepairStatus.Failed when !string.IsNullOrWhiteSpace(result.BackupPath) => string.Format(T(
            "修复版本时写入失败。原文件已备份到：{0}",
            "Could not write the repaired version file. The original file is backed up at: {0}",
            "修復版本時寫入失敗。原檔案已備份到：{0}"), result.BackupPath),
        VersionRepairStatus.Failed => T("修复版本时写入失败，原文件未更改。",
            "Could not write the repaired version file. The original file was not changed.",
            "修復版本時寫入失敗，原檔案未變更。"),
        _ => T("该版本不再符合可自动修复的条件，未修改版本文件。",
            "This version no longer matches a repair this launcher can perform. The version file was not changed.",
            "此版本不再符合可自動修復的條件，未修改版本檔案。")
    };

    Button VersionNav(string name, Func<Task> activate, List<SideEntry>? entries = null,
        string? key = null, string sub = "", Control? icon = null, int height = 36, GlassMenuPresenter? glass = null)
    {
        var accent = new Border
        {
            Name = "RectCheck", Width = 5, Height = 0, Opacity = 0, Background = InstanceAccent,
            Margin = new Thickness(FloatingSidebar ? 8 : -1,0,0,0), CornerRadius = new CornerRadius(2), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
        };
        bool folder = icon == null;
        bool inset = glass != null && FloatingSidebar;
        var inner = new Grid
        {
            ColumnDefinitions = new("Auto,*"),
            Margin = new Thickness(inset ? 19 : 14,0,
                height == 36 ? (inset ? 22 : 35) : folder ? (inset ? 44 : 30) : 6,0)
        };
        var content = new Grid { Children = { accent, inner } };
        var b = Bare("side",name,content);
        var entry = new SideEntry(key ?? name,b,accent,glass);
        icon ??= CompactFolderSymbol(b,entry,name + "\n" + sub);
        var symbol = new Grid
        {
            Width = height == 40 ? 24 : 20, Margin = new Thickness(0,0,10,0), IsVisible = !folder,
            Children = { icon }
        };
        inner.Children.Add(symbol);
        var text = string.IsNullOrEmpty(sub) ? TrimLabel(name,14) : PairLabel(name,sub);
        Grid.SetColumn(text,1);
        inner.Children.Add(text);
        b.Height = height;
        var margin = inner.Margin;
        OnSidebarMode(b,compact =>
        {
            symbol.IsVisible = compact || !folder;
            symbol.Margin = compact ? default : new Thickness(0,0,10,0);
            text.IsVisible = !compact;
            inner.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            inner.Margin = compact ? default : margin;
            if (sub.Length == 0) ToolTip.SetTip(b,compact ? name : null);
        });
        entry.Attach(content,TabMotion);
        if (glass != null) _ = new GlassMenuFeedback(this,b,inner);
        entries?.Add(entry);
        b.Click += async (_,_) =>
        {
            if (folder && b.GetValue(SidebarCollapsedProperty) && b.Classes.Contains("current"))
            {
                b.ContextMenu?.Open(b);
                return;
            }
            try { await activate(); }
            catch (Exception ex) { Report(ex.Message,HintKind.Red); }
        };
        if (sub.Length > 0) ToolTip.SetTip(b, name + "\n" + sub);
        return b;
    }

    Control CompactFolderSymbol(Button button, SideEntry entry, string folderTip)
    {
        var folder = DownloadStyle.Glyph(FolderIconPath,19,16.5);
        folder.Name = "VersionFolderIcon";
        folder.StrokeThickness = 1.8;
        folder[!Avalonia.Controls.Shapes.Shape.StrokeProperty] = button[!Button.ForegroundProperty];
        var gear = InstanceGlyph(Icons.Setup,InstanceAccent,18);
        gear.Name = "VersionFolderGear";
        var scale = new ScaleTransform();
        var slot = new Border
        {
            Width = 24, Height = 24, Child = folder, IsHitTestVisible = false,
            RenderTransform = scale, RenderTransformOrigin = RelativePoint.Center
        };
        var track = new TitleTrack();
        void Refresh()
        {
            bool compact = button.GetValue(SidebarCollapsedProperty);
            bool settings = compact && button.Classes.Contains("current") && button.IsPointerOver;
            Control next = settings ? gear : folder;
            ToolTip.SetPlacement(button,compact ? PlacementMode.Right : PlacementMode.Pointer);
            if (slot.Child == next) return;
            // A single hit target and a single glyph prevent the menu from
            // stealing the pointer or extending past the rail, even mid-swap.
            slot.Child = next;
            ToolTip.SetIsOpen(button,false);
            ToolTip.SetTip(button,settings ? T("文件夹设置","Folder options","資料夾設定") : folderTip);
            track.Run(slot,compact && TabMotion,120,ms =>
                scale.ScaleX = scale.ScaleY = TitleMix(.78,1,TabSlideEase.Ease(ms / 120)));
        }
        entry.SelectionChanged = Refresh;
        OnSidebarMode(button,_ => Refresh());
        button.PointerEntered += (_,_) => Refresh();
        button.PointerExited += (_,_) => Refresh();
        return slot;
    }

    internal async Task<string?> AskInstanceText(string title, string value, int length = 80)
    {
        var box = Field(value);
        box.MaxLength = length;
        box.CaretIndex = value.Length;
        return await PromptAsync("",title,T("确定","OK","確定"),[],content:box) ? box.Text?.Trim() ?? "" : null;
    }

    sealed record VersionChoice(string Title, string Info, string Image, string Category, bool Favorite,
        Action Activate, Func<Task> Settings, Action Star, Action? Folder = null, Func<Task>? Delete = null,
        string Loader = "", bool Invalid = false, Func<Task>? Repair = null);

    Task OpenVersionDetails()
    {
        var title = clients.Selected()?.Name ?? DisplayName(ctx.Version,ctx.For(ctx.Version));
        ShowDetail(InstanceTitle(title),InstanceOptions());
        return Task.CompletedTask;
    }

    void VersionTools(Grid row, Control tools, Border? back = null, Grid? strip = null)
    {
        // MyListItem.RefreshColor delays the button strip by 30% of the
        // 120 ms hover, then hides it over 40% of the 180 ms leave.
        var track = new TitleTrack();
        tools.Opacity = 0;
        tools.IsHitTestVisible = false;
        var scale = back?.RenderTransform as ScaleTransform;
        bool visible = false;
        void Refresh()
        {
            bool show = row.IsPointerOver || row.IsKeyboardFocusWithin;
            if (show == visible) return;
            visible = show;
            tools.IsHitTestVisible = show;
            double start = tools.Opacity;
            double alpha = back?.Opacity ?? 0, size = scale?.ScaleX ?? 1;
            if (back != null) back.BorderThickness = new Thickness(1 / RenderScaling);
            if (strip != null && tools is StackPanel buttons)
                strip.ColumnDefinitions[3].Width = new GridLength(show ? 5 + 25 * buttons.Children.Count : 4);
            track.Run(row,S.Animations,back == null ? (show ? 120 : 72) : (show ? 192 : 180),ms =>
            {
                tools.Opacity = show ? TitleMix(start,1,(ms-36)/84) : TitleMix(start,0,ms/72);
                if (back == null || scale == null) return;
                back.Opacity = show ? TitleMix(alpha,1,TabSlideEase.Ease(Math.Min(ms/120,1))) : TitleMix(alpha,0,ms/180);
                scale.ScaleX = scale.ScaleY = !show && ms >= 180 ? .75 :
                    TitleMix(size,show ? 1 : .996,TabSlideEase.Ease(ms/(show ? 192 : 180)));
            });
        }
        row.PointerEntered += (_,_) => Refresh();
        row.PointerExited += (_,_) => Refresh();
        row.GotFocus += (_,_) => Refresh();
        row.LostFocus += (_,_) => Refresh();
        row.DetachedFromVisualTree += (_,_) =>
        {
            visible = tools.IsHitTestVisible = false;
            tools.Opacity = 0;
            if (back != null) back.Opacity = 0;
            if (strip != null) strip.ColumnDefinitions[3].Width = new GridLength(4);
        };
    }

    const double VersionRowHeight = 42;
    Control VersionRow(VersionChoice entry, Action refresh)
    {
        // MyListItem puts RectBack behind BOTH the selectable face and its sibling actions.
        var colors = Application.Current!.Resources;
        var grid = new Grid { Name = "VersionRow", Height = VersionRowHeight, Background = Brushes.Transparent };
        var back = new Border
        {
            Name = "RectBack", CornerRadius = new(6), Background = (IBrush)colors["ColorBrushBg1"]!,
            BorderBrush = (IBrush)colors["ColorBrush6"]!, IsHitTestVisible = false, Opacity = 0,
            RenderTransform = new ScaleTransform(.8,.8), RenderTransformOrigin = RelativePoint.Center
        };
        grid.Children.Add(back);
        var strip = new Grid { ColumnDefinitions = new("2,38,*,4"), Height = VersionRowHeight };
        var icon = VersionIcon(entry.Image,entry.Image == "Lunar" ? 23 : 32);
        Grid.SetColumn(icon,1);
        strip.Children.Add(icon);
        var label = PairLabel(entry.Title,entry.Info);
        label.Margin = new Thickness(4,0,0,0);
        Grid.SetColumn(label,2);
        strip.Children.Add(label);
        var choice = Click(entry.Title, entry.Activate);
        FlatButton(choice);
        choice.Content = strip;
        choice.Background = Brushes.Transparent;
        choice.Foreground = (IBrush)colors["ColorBrush1"]!;
        choice.PropertyChanged += (_,e) =>
        {
            if (e.Property == Button.IsPressedProperty)
                back.Background = (IBrush)colors[choice.IsPressed ? "ColorBrush6" : "ColorBrushBg1"]!;
        };
        AutomationProperties.SetName(choice,entry.Title);
        grid.Children.Add(choice);
        var tools = new StackPanel
        {
            Name = "ButtonStack", Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,0,5,0), UseLayoutRounding = false
        };
        Button AddTool(string title, string path, Func<Task> action)
        {
            var tool = VersionTool(title,path,action,inline:true);
            tools.Children.Add(tool);
            return tool;
        }
        AddTool(entry.Favorite ? T("取消收藏","Unfavorite","取消收藏") : T("收藏","Favorite","收藏"),
            entry.Favorite ? Icons.LikeFill : Icons.LikeLine, () => { entry.Star(); refresh(); return Task.CompletedTask; });
        if (entry.Folder != null && entry.Delete != null)
            AddTool(T("删除版本","Delete version","刪除版本"),Icons.Delete,entry.Delete);
        var setup = entry.Invalid ? null : AddTool(T("版本设置","Version settings","版本設定"), Icons.Setup,entry.Settings);
        if (entry.Folder is { } folder)
        {
            // PageSelectRight.McInstanceListContent: right-click a valid Java row for
            // settings, or inspect its files if its metadata failed validation.
            var target = setup ?? AddTool(T("打开文件夹","Open folder","開啟資料夾"),
                "M0 3 H9 L12 6 H24 V8 H6 L1 21 H0 Z M7 10 H27 L23 22 H2 Z", () => { folder(); return Task.CompletedTask; });
            choice.PointerReleased += (_,e) =>
            {
                if (e.InitialPressMouseButton != MouseButton.Right) return;
                if (target.IsEffectivelyEnabled) target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                e.Handled = true;
            };
        }
        else if (entry.Delete != null)
            AddTool(T("删除版本","Delete version","刪除版本"),Icons.Delete,entry.Delete);
        if (entry.Repair != null)
        {
            var repair = VersionRepairTool(T("修复", "Repair", "修復"), entry.Repair);
            tools.Children.Add(repair);
        }
        grid.Children.Add(tools);
        VersionTools(grid,tools,back,strip);
        return grid;
    }

    Grid VersionStrip(string name, string info, string icon)
    {
        var strip = new Grid { ColumnDefinitions = new("46,*"), Height = 42 };
        strip.Children.Add(VersionIcon(icon, icon == "Lunar" ? 23 : 32));
        var label = PairLabel(name,info);
        Grid.SetColumn(label,1);
        strip.Children.Add(label);
        return strip;
    }

    Control VersionGroup(string title, VersionChoice[] choices, bool collapsed, Action refresh)
    {
        var section = new DownloadStyle.Fold(title, list =>
        {
            // Use the same PCL-CE VirtualizedRows pattern as the mod list. The
            // outer page owns scrolling, and each group keeps its full height.
            list.Children.Add(new ItemsControl
            {
                Name = "VersionRows", Height = choices.Length * VersionRowHeight,
                ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel()),
                ItemTemplate = new FuncDataTemplate<VersionChoice>((entry, _) =>
                    entry == null ? null : VersionRow(entry,refresh)),
                ItemsSource = choices
            });
        });
        section.Expand(!collapsed);
        return section.View;
    }

    Control EmptyVersions()
    {
        var title = TrimLabel(T("无可用版本","No versions available","無可用版本"),19);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Foreground = InstanceAccent;
        var download = ActionButton(T("下载游戏","Download game","下載遊戲"), () => Navigate("install"));
        download.HorizontalAlignment = HorizontalAlignment.Center;
        download.Foreground = download.BorderBrush = InstanceAccent;
        download.MinWidth = 140;
        download.Height = 35;
        var hint = Text(T("未找到任何版本的游戏，请先下载任意版本的游戏。\n若有已存在的游戏，请在左边的列表中选择“添加已有文件夹”，选择 .minecraft 文件夹将其导入。",
            "Download a Minecraft version to get started.\nIf you already have the game, choose Add existing folder on the left and select its .minecraft folder.",
            "未找到任何版本的遊戲，請先下載任意版本的遊戲。\n若已有遊戲，請在左邊的清單中選擇「新增現有資料夾」，選擇 .minecraft 資料夾將其匯入。"));
        hint.Margin = new Thickness(10,5);
        var card = Card(title,new Border { Height = 2, Background = InstanceAccent },hint,download);
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.Margin = new Thickness(40);
        card.Padding = new Thickness(20,17);
        return card;
    }

    string FolderName(string folder)
    {
        if (folder == Path.Combine(ctx.Data,".minecraft")) return T("当前文件夹","Current folder","目前資料夾");
        var info = new DirectoryInfo(folder);
        return info.Name == ".minecraft" ? info.Parent?.Name ?? info.Name : info.Name;
    }

    void SelectGameFolder(string path)
    {
        if (operation != null) throw new InvalidOperationException(T("请等待任务完成。","Wait for active tasks to finish.","請等候工作完成。"));
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        if (path != ctx.Root)
        {
            var first = Maintenance.LegacyGameFolders.SelectedVersion(path,null) ?? new GameEngine(path).Installed().FirstOrDefault() ?? "";
            S.Root = path;
            S.Version = first;
        }
        clients.SelectJava();
        ctx.Save();
        cached.Clear();
    }

    async Task AddGameFolder(bool create)
    {
        if (operation != null || await ctx.ChooseFolderAsync() is not { } folder) return;
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Path.GetFileName(target).Equals(".minecraft",StringComparison.OrdinalIgnoreCase) &&
            (create || (!Directory.Exists(Path.Combine(target,"versions")) && Directory.Exists(Path.Combine(target,".minecraft")))))
            target = Path.Combine(target,".minecraft");
        var name = await AskInstanceText(T("文件夹名称","Folder name","資料夾名稱"), FolderName(target));
        if (name == null) return;
        if (create) Directory.CreateDirectory(target);
        SelectGameFolder(target);
        VersionDisplay.Get(target).Label = name;
        VersionDisplay.Save();
        RefreshPage();
    }

    async Task ImportGameArchive()
    {
        if (!await AcceptTerms(true) || await ctx.ChooseFileAsync() is not { } path) return;
        await Run(ct => ImportGameArchive(path, ct));
    }

    // A single pack dropped on the launcher is the same action as picking
    // it in the instance manager. Only a completed import changes pages.
    async Task<bool> ImportGameArchive(string path, CancellationToken ct)
    {
        if (!await new Packs(ctx, new Catalog(ctx)).Install(path, ct)) return false;
        clients.SelectJava();
        cached.Clear();
        ShowHome();
        return true;
    }

    Control FolderEntry(string path, List<SideEntry> entries, Action switchFolder, Action refresh, GlassMenuPresenter? glass)
    {
        var info = VersionDisplay.Get(path);
        var name = string.IsNullOrWhiteSpace(info.Label) ? FolderName(path) : info.Label;
        var entry = VersionNav(name, () => { switchFolder(); return Task.CompletedTask; },entries,path,path,height:40,glass:glass);
        var menu = new ContextMenu();
        void Option(string title, Func<Task> action)
        {
            var item = new MenuItem { Header = title };
            item.Click += async (_,_) =>
            {
                try { await action(); }
                catch (Exception ex) { Report(ex.Message, HintKind.Red); }
            };
            menu.Items.Add(item);
        }
        Option(T("重命名","Rename","重新命名"), async () =>
        {
            if (await AskInstanceText(T("文件夹名称","Folder name","資料夾名稱"),name) is not { } value) return;
            info.Label = value;
            VersionDisplay.Save();
            refresh();
        });
        Option(T("打开","Open","開啟"), () => { ctx.Open(path); return Task.CompletedTask; });
        Option(T("刷新","Refresh","重新整理"), () => { refresh(); return Task.CompletedTask; });
        if (S.Folders.Count > 1)
            Option(T("移出列表","Remove from list","移出清單"),async () =>
            {
                if (!await ctx.ConfirmAsync(T("将此文件夹移出列表？磁盘上的游戏文件将保留。","Remove this folder from the list? Files on disk will be kept.","將此資料夾移出清單？磁碟上的遊戲檔案會保留。") + "\n" + path)) return;
                if (ctx.Root == path) SelectGameFolder(S.Folders.First(f => f != path && Directory.Exists(f)));
                S.Folders.Remove(path);
                ctx.Save();
                RefreshPage();
            });
        entry.ContextMenu = menu;
        var options = VersionTool(T("文件夹设置","Folder options","資料夾設定"), Icons.Setup,() => { menu.Open(entry); return Task.CompletedTask; });
        var grid = new Grid();
        grid.Children.Add(entry);
        options.HorizontalAlignment = HorizontalAlignment.Right;
        options.Name = "VersionFolderOptions";
        if (glass != null && FloatingSidebar) options.Margin = new Thickness(0,0,12,0);
        OnSidebarMode(options,compact => options.IsVisible = !compact);
        grid.Children.Add(options);
        VersionTools(grid,options);
        return grid;
    }

    static TextBlock FolderGroup(string name)
    {
        var title = TrimLabel(name,12);
        title.Margin = new Thickness(13,18,5,4);
        title.Classes.Add("secondary");
        OnSidebarMode(title,compact => title.IsVisible = !compact);
        return title;
    }

    Control Instances()
    {
        int inset = GlassNavigation && FloatingSidebar ? 4 : 0;
        var menu = new StackPanel { Margin = new Thickness(inset,0,inset,10) };
        var glass = GlassNavigation ? new GlassMenuPresenter(this,menu,false,prefix:"GlassFolders") : null;
        var body = new InstancePane(this);
        string view = clients.Selected()?.Kind ?? "java";
        var preferences = clients.Preferences;
        bool hidden = false;
        int revision = 0;
        CancellationTokenSource? activeScan = null;
        string ViewKey() => view == "java" ? ctx.Root : view;
        var entries = new List<SideEntry>();
        void SelectView(string key)
        {
            if (ViewKey() == key && !hidden) return;
            if (key is "lunar" or "horizon") view = key;
            else
            {
                SelectGameFolder(key);
                view = "java";
            }
            hidden = false;
            var current = ViewKey();
            bool motion = TabMotion;
            foreach (var entry in entries) entry.Select(current,motion);
            Render();
        }
        void BuildMenu()
        {
            glass?.ResetSelection();
            entries.Clear();
            menu.Children.Clear();
            menu.Children.Add(FolderGroup(T("文件夹列表","Folders","資料夾清單")));
            foreach (string path in S.Folders.ToArray())
                menu.Children.Add(FolderEntry(path,entries,() => SelectView(path),() => { BuildMenu(); LoadList(true); },glass));
            if (clients.LunarClient.FindLauncher(preferences.LunarLauncherPath) != null || view == "lunar")
                menu.Children.Add(VersionNav(T("Lunar 版本","Lunar versions","Lunar 版本"),
                    () => { SelectView("lunar"); return Task.CompletedTask; },entries,"lunar",icon:VersionIcon("Lunar",22),height:40,glass:glass));
            if (clients.Store.HasInstalledBuild() || view == "horizon")
                menu.Children.Add(VersionNav(T("Horizon 版本","Horizon versions","Horizon 版本"),
                    () => { SelectView("horizon"); return Task.CompletedTask; },entries,"horizon",
                    ".horizionminecraft",VersionIcon("Horizon",23),40,glass));
            menu.Children.Add(FolderGroup(T("添加或导入","Add or import","新增或匯入")));
            void ActionRow(string title, string glyph, Func<Task> click) =>
                menu.Children.Add(VersionNav(title,click,icon:new PathIcon { Data = Geometry.Parse(glyph), Width = 18, Height = 18 },height:34,glass:glass));
            ActionRow(T("新建 .minecraft 文件夹","New .minecraft folder","新增 .minecraft 資料夾"),Icons.Create,() => AddGameFolder(true));
            ActionRow(T("添加已有文件夹","Add existing folder","新增現有資料夾"),Icons.Add,() => AddGameFolder(false));
            ActionRow(T("导入整合包","Import modpack","匯入整合包"),Icons.Import,ImportGameArchive);
            foreach (var entry in entries) entry.Select(ViewKey(),false);
        }
        BuildMenu();
        var width = S.Folders.Select(path => VersionLabelWidth(path,12) + 44).DefaultIfEmpty(250).Max();
        var screen = VersionSplit(Math.Clamp(width,250,300),glass ?? (Control)menu,body,folders:true);
        void HotKey(object? sender,KeyEventArgs e)
        {
            if (!screen.IsEffectivelyEnabled || changingPage || OverlayHost.Children.Count != 1) return;
            if (e.Key == Key.F5)
            {
                e.Handled = true;
                BuildMenu();
                LoadList(true);
                return;
            }
            if (view != "java" || e.Key != Key.F11) return;
            e.Handled = true;
            hidden = !hidden;
            Render();
        }
        screen.AttachedToVisualTree += (_,_) =>
        {
            AddHandler(KeyDownEvent,HotKey,RoutingStrategies.Tunnel);
            Render();
        };
        screen.DetachedFromVisualTree += (_,_) =>
        {
            RemoveHandler(KeyDownEvent,HotKey);
            revision++;
            activeScan?.Cancel();
        };

        void Render() => LoadList(false);
        async void LoadList(bool force)
        {
            int currentRevision = ++revision;
            activeScan?.Cancel();
            using var stop = new CancellationTokenSource();
            activeScan = stop;
            var token = stop.Token;
            try
            {
                string pageKey = ViewKey() + (hidden ? "\0hidden" : "");
                body.BeginLoad();
                if (OperatingSystem.IsMacOS() && clients.LunarClient.FindLauncher(preferences.LunarLauncherPath) == null)
                {
                    if (await clients.LunarClient.DiscoverLauncherAsync(preferences.LunarLauncherPath, token) != null &&
                        revision == currentRevision) BuildMenu();
                    token.ThrowIfCancellationRequested();
                }
                async Task<TList> Read<TList>(Func<TList> read)
                {
                    // As in PageSelectRight's loader, don't flash a loading card
                    // on a fast local scan. A superseded request never mounts.
                    var pending = Task.Run(read,token);
                    if (await Task.WhenAny(pending,Task.Delay(200)) != pending && revision == currentRevision)
                    {
                        var loading = new MyLoading
                        {
                            Text = T("正在获取版本列表","Loading versions","正在取得版本清單"), Foreground = Blue
                        };
                        await body.Switch("loading",loading.CreateCard());
                    }
                    return await pending;
                }
                Task Show(Control next) => body.Switch(pageKey,next,refresh:true);
                var items = new List<VersionChoice>();
                var favorites = T("收藏夹","Favorites","收藏夾");
                string groupName;
                if (view == "lunar")
                {
                    groupName = T("Lunar 版本","Lunar versions","Lunar 版本");
                    var profiles = await Read(clients.LunarClient.ReadProfiles);
                    if (revision != currentRevision) return;
                    foreach (var lunar in profiles)
                    {
                        bool star = preferences.IsLunarFavorite(lunar.Id);
                        void Select() => preferences.Select(profile:lunar.Id);
                        items.Add(new(lunar.Name, lunar.GameVersion, "Lunar", groupName,star,
                            () => { Select(); ShowHome(); }, () => { Select(); return OpenVersionDetails(); },
                            () => preferences.SetLunarFavorite(lunar.Id,!star)));
                    }
                    if (items.Count == 0)
                    {
                        await Show(Scroll(Card(Text(groupName,17),Text(T("请先打开 Lunar Client 以初始化版本列表。",
                            "Open Lunar Client once to initialize its profile list.","請先開啟 Lunar Client 以初始化版本清單。")),
                            ActionButton(T("打开 Lunar Client","Open Lunar Client","開啟 Lunar Client"), () => OpenLunar(null)))));
                        return;
                    }
                }
                else if (view == "horizon")
                {
                    groupName = T("Horizon 版本","Horizon versions","Horizon 版本");
                    var builds = await Read(clients.Store.GetInstalledBuilds);
                    if (revision != currentRevision) return;
                    foreach (var build in builds)
                    {
                        bool star = preferences.IsHorizonFavorite(build.Tag);
                        var info = "Minecraft " + build.MinecraftVersion + " · " + (build.BuildTag == build.Tag ?
                            ".horizionminecraft" : T("同版本实例","Additional instance","同版本實例"));
                        void Select() => preferences.Select(build.Tag);
                        items.Add(new(build.Name, info, "Horizon", groupName,star,
                            () => { Select(); ShowHome(); }, () => { Select(); return OpenVersionDetails(); },
                            () => preferences.SetHorizonFavorite(build.Tag,!star),
                            Delete: async () => { if (await RemoveHorizon(build)) RefreshPage(); }));
                    }
                    if (items.Count == 0)
                    {
                        await Show(Scroll(Card(Text(groupName,17),ActionButton(T("下载 Horizon","Download Horizon","下載 Horizon"), () => Navigate("horizon")))));
                        return;
                    }
                }
                else
                {
                    string folder = ctx.Root;
                    var metadata = await Read(() => installedVersions.Scan(folder,force,token));
                    if (revision != currentRevision || folder != ctx.Root) return;
                    foreach (var entry in metadata)
                    {
                        var id = entry.Id;
                        var path = Path.Combine(folder,"versions",id);
                        var custom = VersionDisplay.Get(path);
                        var settings = ctx.For(id);
                        var (image, description, category) = VersionSummary(entry);
                        if (custom.Category == 1 || (!entry.Invalid && custom.Category is >= 2 and <= 5))
                            category = custom.Category;
                        if ((category == 1) != hidden) continue;
                        if (!string.IsNullOrWhiteSpace(custom.Description)) description = custom.Description;
                        if (!string.IsNullOrWhiteSpace(custom.Icon)) image = custom.Icon;
                        items.Add(new(DisplayName(id,settings),description,image,category.ToString(),settings.Favorite,
                            () => { if (entry.Invalid) ctx.Open(path); else Activate(id); },() =>
                            {
                                clients.SelectJava(); ctx.SelectVersion(id); cached.Clear();
                                return OpenVersionDetails();
                            },
                            () => { settings.Favorite = !settings.Favorite; ctx.Save(); },() => ctx.Open(path),
                            () => ArchiveVersion(path,id,fromList:true),entry.Loader,entry.Invalid,
                            entry.RepairKey is null ? null : (Func<Task>)(() => RepairVersion(entry,id,Render))));
                    }
                    if (items.Count == 0)
                    {
                        await Show(hidden ? Scroll(Card(Text(T("没有隐藏的版本。按 F11 返回。","No hidden versions. Press F11 to return.","沒有隱藏的版本。按 F11 返回。")))) : EmptyVersions());
                        return;
                    }
                }
                var groups = items.GroupBy(i => i.Category).OrderBy(g => g.Key).ToArray();
                var panels = new List<Control>();
                if (items.Any(x => x.Favorite) && !hidden)
                    panels.Add(VersionGroup(favorites,items.Where(x => x.Favorite).ToArray(),false,Render));
                foreach (var group in groups)
                {
                    var title = group.Key switch
                    {
                        "1" => T("隐藏的版本","Hidden versions","隱藏的版本"),
                        "2" => T("可安装 Mod","Modded versions","可安裝 Mod"),
                        "3" => T("常规版本","Regular versions","常規版本"),
                        "4" => T("不常用版本","Infrequent versions","不常用版本"),
                        "5" => T("愚人节版本","April Fools’ versions","愚人節版本"),
                        "6" => T("错误的版本","Invalid versions","錯誤的版本"),
                        _ => group.Key
                    };
                    if (group.Key == "2" && group.Select(x => x.Loader).Distinct().Count() == 1)
                    {
                        string loader = group.First().Loader;
                        if (loader == "LegacyFabric") loader = "Legacy Fabric";
                        if (loader != "") title = loader + T(" 版本"," versions"," 版本");
                    }
                    if (view == "java") title += " (" + group.Count() + ")";
                    panels.Add(VersionGroup(title,group.ToArray(),groups.Length > 1 && group.Key is "4" or "5" or "6",Render));
                }
                await Show(Scroll(panels.ToArray()));
            }
            catch (Exception ex)
            {
                if (revision == currentRevision)
                    await body.Switch("error",Scroll(Card(Text(ex.Message),Click(T("重试","Retry","重試"),Render))),refresh:true);
            }
            finally
            {
                if (activeScan == stop) activeScan = null;
            }
        }
        return screen;
    }

    (string Image, string Info, int Category) VersionSummary(GameEngine.InstalledVersion entry)
    {
        if (entry.Error != null) return ("RedstoneBlock",entry.Error,6);
        if (!entry.HasMainClass) return ("RedstoneBlock",T("版本 JSON 中没有 mainClass 项！",
            "The version JSON has no mainClass.", "版本 JSON 中沒有 mainClass 項！"),6);
        string info = "Minecraft " + entry.Minecraft;
        if (entry.Loader.Length > 0) return (DefaultIcon(entry.Loader),info + " · " + (entry.Loader == "LegacyFabric" ? "Legacy Fabric" : entry.Loader),2);
        if (entry.Type is "snapshot" or "special" or "old_beta" or "old_alpha")
        {
            var version = new GameVersion(entry.Minecraft,entry.Type);
            int category = Classify(version) switch { ReleaseGroup.April => 5, ReleaseGroup.Ancient => 4, _ => 3 };
            return (BlockFor(version).Split('/').Last(),info,category);
        }
        return (DefaultIcon(""),info,3);
    }

    Control InstanceOptions() => InstanceOptions(false);
    Control InstanceOptions(bool setup)
    {
        int inset = GlassNavigation && FloatingSidebar ? 4 : 0;
        var menu = new StackPanel { Margin = new Thickness(inset,0) };
        var glass = GlassNavigation ? new GlassMenuPresenter(this,menu,false,prefix:"GlassInstance") : null;
        var host = new InstancePane(this);
        var prefs = clients.Preferences;
        var horizon = clients.Store.GetInstalledBuild(prefs.HorizonSelectedTag);
        var lunar = prefs.LunarSelectedProfileId is { } profileId ? clients.LunarClient.ReadProfiles().FirstOrDefault(p => p.Id == profileId) : null;
        string id = ctx.Version;
        bool java = horizon == null && lunar == null;
        if (java && id.Length == 0) return EmptyVersions();
        string overview = T("概览","Overview","概覽");
        string settings = T("设置","Settings","設定");
        string mods = T("Mod 管理","Mods","Mod 管理");
        string change = T("修改","Modify","修改");
        string export = T("导出","Export","匯出");
        string gallery = T("图库","Gallery","圖庫");
        string saves = T("存档","Saves","存檔");
        var active = setup && java ? settings : overview;
        var entries = new List<SideEntry>();
        int revision = 0;
        host.DetachedFromVisualTree += (_,_) => revision++;
        // Keep the page controls scoped to this instance, never another game folder.
        Control? overviewPage = null, settingsPage = null, modsPage = null, galleryPage = null, savesPage = null;
        if (java && S.Animations)
        {
            // Build the empty controls during idle time after the overview
            // settles. Files and event handlers are only opened on attachment.
            host.Loaded += async (_, _) =>
            {
                int ticket = revision;
                await Task.Delay(550);
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (ticket == revision && !disposed && !changingPage && host.IsLoaded &&
                        ctx.Version == id && File.Exists(Path.Combine(ctx.Data, "resources-consent.v1")))
                        modsPage ??= resources.Manage();
                }, Avalonia.Threading.DispatcherPriority.Background);
            };
        }
        void ResetSettings()
        {
            // Reset replaces the profile object captured by the pages.
            overviewPage = settingsPage = modsPage = galleryPage = savesPage = null;
            if (active == settings) _ = host.Switch(active,Build,refresh:true);
        }
        Control Build()
        {
            if (active == mods)
                return horizon != null ? clients.InstalledHorizonMods() : lunar != null ? clients.LunarMods(lunar) : (modsPage ??= resources.Manage());
            if (active == saves) return savesPage ??= InstanceSaves();
            if (active == gallery)
                return galleryPage ??= ScreenshotGalleryPage(Path.Combine(ctx.Instance,"screenshots"),DisplayName(id,ctx.For(id)));
            if (horizon != null) return overviewPage ??= HorizonOverview(horizon,updated =>
            {
                horizon = updated;
                ShowTitle(InstanceTitle(ClientPages.BuildTitle(updated.Name)));
            });
            if (lunar != null) return LunarOverview(lunar);
            if (active == settings) return settingsPage ??= JavaSettings(id,ResetSettings);
            if (active == export) return ExportVersion(id);
            if (active == change) return InstanceModify(id);
            return overviewPage ??= JavaOverview(id);
        }
        void Select(string label)
        {
            active = label;
            bool motion = TabMotion;
            foreach (var entry in entries) entry.Select(active,motion);
        }
        void Tab(string label, string path)
        {
            Control icon = label == saves ? ResourceGlyph.Create("globe") :
                new PathIcon { Data = Geometry.Parse(path), Width = 19, Height = 19 };
            menu.Children.Add(VersionNav(label, async () =>
            {
                int request = ++revision;
                if (active == label) return;
                if (label != overview && label != settings && label != gallery && label != saves && !await AcceptTerms(true)) return;
                if (label == mods && !java) await ctx.LoadCatalogKeysAsync();
                if (request != revision || disposed || changingPage) return;
                // Read local metadata during the outgoing page's animation.
                using var modScan = label == mods && java ? resources.PrepareMods() : null;
                Select(label);
                try { await host.Switch(label,Build); }
                catch
                {
                    if (host.Mounted != null) Select(host.Mounted);
                    throw;
                }
            },entries,icon:icon,glass:glass));
        }
        Tab(overview,Icons.Overview);
        if (java) { Tab(settings,Icons.Settings); if (!Hidden("modify")) Tab(change,Icons.Change); }
        Tab(mods,Icons.Mods);
        if (java)
        {
            Tab(export,Icons.Export);
            var heading = new TextBlock { Text = T("游戏资源","Game resources","遊戲資源"),
                Margin = new Thickness(13,16,4,4), FontSize = 12, Classes = { "secondary" } };
            OnSidebarMode(heading,compact => heading.IsVisible = !compact);
            menu.Children.Add(heading);
            Tab(saves,"");
            Tab(gallery,Icons.Gallery);
        }
        foreach (var entry in entries) entry.Select(active,false);
        _ = host.Switch(active,Build());
        int width = java ? new[] { overview,settings,change,mods,export,gallery,saves }.Max(label => VersionLabelWidth(label,14)) + 79 :
            lunar == null ? 140 : 155;
        return VersionSplit(width,glass ?? (Control)menu,host);
    }

    static MyCard InstanceActions(string title, params Control[] lines)
    {
        var contents = Column(lines);
        contents.Margin = new Thickness(10,2,10,0);
        return Card(Text(title,17),contents);
    }

    static WrapPanel InstanceButtons(params Button[] buttons)
    {
        var panel = new WrapPanel();
        foreach (var b in buttons)
        {
            b.MinWidth = 140;
            b.MinHeight = 35;
            b.Margin = new Thickness(0,0,20,5);
            panel.Children.Add(b);
        }
        return panel;
    }

    Button RemoveVersionButton(Func<Task> action)
    {
        var button = ActionButton(T("删除版本","Delete version","刪除版本"),action);
        button.Foreground = button.BorderBrush = UiKit.Danger;
        return button;
    }

    static MyCard VersionHeader(Control strip) => new() { Child = strip, Padding = new Thickness(10,7) };

    string FavoriteCommand(bool marked) => marked ? T("从收藏夹中移除","Remove favorite","從收藏夾中移除") : T("加入收藏夹","Add favorite","加入收藏夾");

    Button FavoriteButton(Func<bool> read, Action<bool> save)
    {
        Button? button = null;
        button = Click(FavoriteCommand(read()),() =>
        {
            save(!read());
            button!.Content = FavoriteCommand(read());
        });
        return button;
    }

    async Task<bool> RemoveHorizon(HorizonBuild build)
    {
        if (operation != null) return false;
        if (!await ctx.WarnAsync(T("确定要删除此 Horizon 版本吗？版本文件和已准备的资源会被删除，存档与 Horizon Mod 会保留。",
            "Delete this Horizon version? Version files and prepared resources will be removed. Worlds and Horizon mods will be kept.",
            "確定要刪除此 Horizon 版本嗎？版本檔案與已準備的資源將被刪除，存檔與 Horizon Mod 會保留。") + "\n" + build.Name + "\n" + build.VersionDir)) return false;
        var removed = false;
        await Run(async ct => removed = await Task.Run(() => clients.Store.DeleteBuild(build.Tag),ct));
        if (!removed) return false;
        if (clients.Preferences.HorizonSelectedTag == build.Tag) clients.SelectJava();
        clients.Preferences.SetHorizonFavorite(build.Tag,false);
        return true;
    }

    Control HorizonOverview(HorizonBuild build,Action<HorizonBuild> refresh)
    {
        var prefs = clients.Preferences;
        string tag = build.Tag;
        Control Strip() => VersionStrip(ClientPages.BuildTitle(build.Name),"Horizon · Minecraft " + build.MinecraftVersion +
            (tag == build.BuildTag ? "" : " · " + build.BuildTag),"Horizon");
        var header = VersionHeader(Strip());
        var favorite = FavoriteButton(() => prefs.IsHorizonFavorite(tag),value => prefs.SetHorizonFavorite(tag,value));
        var renameText = T("修改版本名","Rename version","修改版本名稱");
        var rename = ActionButton(renameText,async () =>
        {
            if (await AskInstanceText(renameText,build.Name,70) is not { Length: > 0 } value) return;
            build = clients.Store.SetDisplayName(tag,value);
            header.Child = Strip();
            refresh(build);
        });
        return Scroll(header,
            InstanceActions(T("个性化","Personalization","個人化"), InstanceButtons(rename,favorite)),
            InstanceActions(T("快捷方式","Shortcuts","捷徑"),InstanceButtons(
                Click(T("版本文件夹","Version folder","版本資料夾"),() => ctx.Open(build.VersionDir)),
                Click(T("打开游戏文件夹","Open game folder","開啟遊戲資料夾"),() => OpenFolder(build.GameDir)),
                ActionButton(T("浏览 Horizon Mod","Browse Horizon mods","瀏覽 Horizon Mod"),() => Navigate("horizon-mod")))),
            InstanceActions(T("高级管理","Advanced","進階管理"),InstanceButtons(RemoveVersionButton(async () =>
            {
                if (await RemoveHorizon(build)) await Navigate("instances");
            }))));
    }

    Task OpenLunar(LunarProfile? profile)
    {
        string? exe = clients.LunarClient.FindLauncher(clients.Preferences.LunarLauncherPath);
        if (exe == null) return Navigate("lunar");
        if (profile == null) clients.LunarClient.OpenVersions(exe);
        else clients.LunarClient.OpenProfileMods(exe,profile.Id);
        return Task.CompletedTask;
    }

    Control LunarOverview(LunarProfile lunar)
    {
        var notes = new StackPanel { Spacing = 8 };
        var detail = Card(notes);
        detail.IsVisible = false;
        detail.AttachedToVisualTree += async (_,_) =>
        {
            try
            {
                var definition = await clients.LunarClient.GetVersionDefinitionAsync(lunar,closing.Token);
                notes.Children.Clear();
                if (definition.GroupDescription.Length != 0)
                {
                    notes.Children.Add(Text(definition.GroupName,17));
                    notes.Children.Add(Text(definition.GroupDescription));
                }
                if (definition.ModuleDescription.Length != 0)
                {
                    notes.Children.Add(Text(definition.ModuleName,17));
                    notes.Children.Add(Text(definition.ModuleDescription));
                }
                detail.IsVisible = notes.Children.Count != 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { ctx.Status(ex.Message); }
            catch (OperationCanceledException) { }
        };
        var buttons = InstanceButtons(ActionButton(T("打开 Lunar 版本设置","Lunar versions","開啟 Lunar 版本設定"),() => OpenLunar(null)),
            ActionButton(T("在 Lunar 中管理 Mod","Manage mods in Lunar","在 Lunar 中管理 Mod"),() => OpenLunar(lunar)));
        if (clients.LunarClient.ModsFolderFor(lunar) is { } folder)
            buttons.Children.Add(Click(T("Mod 文件夹","Mods folder","Mod 資料夾"),() => OpenFolder(folder)));
        return Scroll(Card(Text(T("概览","Overview","概覽"),17),VersionStrip(lunar.Name,"Minecraft " + lunar.GameVersion,"Lunar")),
            detail, InstanceActions(T("快捷方式","Shortcuts","捷徑"),buttons));
    }

    static Grid VersionSetting(string name, Control field, int labelWidth = 120)
    {
        var line = new Grid { ColumnDefinitions = new($"{labelWidth},*") };
        line.Children.Add(Text(name));
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(field,1);
        line.Children.Add(field);
        return line;
    }

    static ComboBox VersionSelect(int index, params string[] values) =>
        new() { ItemsSource = values, SelectedIndex = Math.Clamp(index,0,values.Length-1), MinHeight = 30 };

    Control JavaOverview(string id)
    {
        var path = Path.Combine(ctx.Root,"versions",id);
        var profile = ctx.For(id);
        var detail = VersionDisplay.Get(path);
        var (mc,loader) = ctx.Describe(id);
        Control Strip() => VersionStrip(DisplayName(id,profile),
            string.IsNullOrWhiteSpace(detail.Description) ? "Minecraft " + mc + (loader.Length == 0 ? "" : " · " + loader) : detail.Description,
            string.IsNullOrWhiteSpace(detail.Icon) ? DefaultIcon(loader) : detail.Icon);
        var header = VersionHeader(Strip());
        var favorite = FavoriteButton(() => profile.Favorite,value => { profile.Favorite = value; ctx.Save(); });
        string auto = T("自动","Automatic","自動");
        string[] icons = ["","Custom","CobbleStone","CommandBlock","GoldBlock","Grass","GrassPath","Anvil","RedstoneBlock","RedstoneLampOn","RedstoneLampOff","Egg","Fabric","NeoForge"];
        int IconIndex() => Path.IsPathFullyQualified(detail.Icon) ? 1 : Math.Max(0,Array.IndexOf(icons,detail.Icon));
        var image = VersionSelect(IconIndex(),
            auto,T("自定义…","Custom…","自訂…"),T("圆石","Cobblestone","鵝卵石"),T("命令方块","Command block","指令方塊"),
            T("金块","Gold block","金磚"),T("草方块","Grass","草地"),T("土径","Dirt path","土徑"),T("铁砧","Anvil","鐵砧"),
            T("红石块","Redstone block","紅石方塊"),T("红石灯（开）","Redstone lamp (lit)","紅石燈（開）"),
            T("红石灯（关）","Redstone lamp (off)","紅石燈（關）"),T("鸡蛋","Egg","雞蛋"),T("布料（Fabric）","Fabric","布料（Fabric）"),
            T("狐狸（NeoForge）","NeoForge","狐狸（NeoForge）"));
        var type = VersionSelect(detail.Category,auto,T("从版本列表中隐藏","Hide from list","從版本清單隱藏"),
            T("可安装 Mod 的版本","Modded versions","可安裝 Mod 的版本"),T("常规版本","Regular versions","常規版本"),
            T("不常用版本","Infrequent versions","不常用版本"),T("愚人节版本","April Fools’ versions","愚人節版本"));
        type.SelectionChanged += (_,_) =>
        {
            if (type.SelectedIndex < 0) return;
            detail.Category = type.SelectedIndex;
            VersionDisplay.Save();
            if (detail.Category == 1) Report(T("在版本选择页按 F11 可以显示隐藏的版本。","Press F11 in version selection to show hidden versions.","在版本選擇頁按 F11 可以顯示隱藏的版本。"));
        };
        image.SelectionChanged += async (_,_) =>
        {
            if (image.SelectedIndex < 0 || image.SelectedIndex == IconIndex()) return;
            try
            {
                var value = icons[image.SelectedIndex];
                if (value == "Custom")
                {
                    if (await ctx.ChooseFileAsync() is not { } file) return;
                    using var stream = File.OpenRead(file);
                    using var decoded = Bitmap.DecodeToWidth(stream,96);
                    value = file;
                }
                detail.Icon = value;
                VersionDisplay.Save();
                header.Child = Strip();
            }
            catch (Exception ex) { Report(ex.Message, HintKind.Red); }
            finally { image.SelectedIndex = IconIndex(); }
        };
        var renameText = T("修改版本名","Rename version","修改版本名稱");
        var descriptionText = T("修改版本描述","Change description","修改版本描述");
        var rename = ActionButton(renameText,async () =>
        {
            if (await AskInstanceText(renameText,DisplayName(id,profile)) is not { } name) return;
            profile.Name = name == id ? "" : name;
            ctx.Save();
            ShowTitle(InstanceTitle(DisplayName(id,profile)));
            header.Child = Strip();
        });
        var describe = ActionButton(descriptionText,async () =>
        {
            if (await AskInstanceText(descriptionText,detail.Description,220) is not { } desc) return;
            detail.Description = desc;
            VersionDisplay.Save();
            header.Child = Strip();
        });
        return Scroll(header,
            InstanceActions(T("个性化","Personalization","個人化"),
                VersionSetting(T("图标","Icon","圖示"),image,75),VersionSetting(T("分类","Category","分類"),type,75),
                InstanceButtons(rename,describe,favorite)),
            InstanceActions(T("快捷方式","Shortcuts","捷徑"),InstanceButtons(
                Click(T("版本文件夹","Version folder","版本資料夾"),() => ctx.Open(path)),
                Click(T("存档文件夹","Worlds","存檔資料夾"),() => OpenFolder(Path.Combine(ctx.Instance,"saves"))),
                Click(T("Mod 文件夹","Mods folder","Mod 資料夾"),() => OpenFolder(Path.Combine(ctx.Instance,"mods"))),
                Click(T("截图文件夹","Screenshots","螢幕截圖資料夾"),() => OpenFolder(Path.Combine(ctx.Instance,"screenshots"))))),
            InstanceActions(T("高级管理","Advanced","進階管理"),InstanceButtons(
                ActionButton(T("补全文件","Repair files","補全檔案"),() => Run(async ct =>
                {
                    await ctx.InstallAsync(id,ct);
                    ctx.Status(T("已补全游戏文件。","Game files repaired.","已補全遊戲檔案。"), HintKind.Green);
                })),RemoveVersionButton(() => ArchiveVersion(path,id)))));
    }

    async Task ArchiveVersion(string path, string id, bool fromList = false)
    {
        string selected = ctx.Version;
        if ((!fromList && id != selected) || path != Path.Combine(ctx.Root,"versions",id)) return;
        if (runningGames != 0 || operation != null) throw new InvalidOperationException(T("请先关闭游戏并等待任务完成。","Close the game and finish active tasks first.","請先關閉遊戲並等候工作完成。"));
        var archive = Path.Combine(ctx.Root,".jimmcl-removed",id + "-" + DateTime.UtcNow.Ticks);
        if (!await ctx.WarnAsync(T("从版本列表移除此版本？版本目录和其中的存档将移到以下位置，依赖此版本的其他实例可能需要补全文件。",
            "Remove this version? Its directory and saves will be moved here. Other versions that depend on it may need repair.",
            "從版本清單移除此版本？版本目錄與其中的存檔將移到下列位置，依賴此版本的其他實例可能需要補全檔案。") + "\n" + archive)) return;
        if (runningGames != 0 || operation != null || selected != ctx.Version || path != Path.Combine(ctx.Root,"versions",id)) return;
        var destination = Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
        if (((destination.Attributes | File.GetAttributes(path) | File.GetAttributes(Path.GetDirectoryName(path)!)) & FileAttributes.ReparsePoint) != 0)
            throw new IOException(T("无法移动链接目录。","Cannot move linked folders.","無法移動連結目錄。"));
        Directory.Move(path,archive);
        if (S.Instances.Remove(path,out var old)) S.Instances[archive] = old;
        if (selected == id) S.Version = Game.Installed().FirstOrDefault() ?? "";
        ctx.Save();
        VersionDisplay.Move(path,archive);
        cached.Clear();
        await Navigate("instances");
    }

    Control JavaSettings(string id,Action refresh)
    {
        var instance = ctx.For(id);
        var inherit = T("跟随全局设置","Use global settings","跟隨全域設定");
        var following = instance.Isolate == null ? inherit + (ctx.UsesIsolation(id) ? T("（开启）"," (separate)","（開啟）") : T("（关闭）"," (shared)","（關閉）")) : inherit;
        var isolation = VersionSelect(instance.Isolate == null ? 0 : instance.Isolate == true ? 1 : 2,
            following,T("开启版本隔离","Separate game folder","開啟版本隔離"),T("关闭版本隔离","Shared game folder","關閉版本隔離"));
        var java = Field(instance.JavaPath,inherit);
        var memory = Number(instance.MemoryMb > 0 ? instance.MemoryMb : S.MemoryMb,256,1048576,256);
        var memoryMode = VersionSelect(instance.MemoryMb > 0 ? 1 : 0,inherit,T("自定义","Custom","自訂"));
        var slider = new Slider
        {
            Minimum = 256, Maximum = Math.Max((double)memory.Value!,Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576,4096,1048576)),
            Value = (double)memory.Value!, TickFrequency = 256, IsSnapToTickEnabled = true
        };
        var memoryRow = Setting(T("自定义","Custom","自訂"),Line(8,memory,Text("MiB")));
        memoryRow.IsVisible = slider.IsVisible = memoryMode.SelectedIndex == 1;
        var width = Number(instance.Width,320,32768);
        var height = Number(instance.Height,240,32768);
        var windowMode = VersionSelect(instance.WindowMode ?? (instance.FullScreen ? 1 : instance.Width != 960 || instance.Height != 540 ? 2 : 0),
            inherit,T("全屏","Full screen","全螢幕"),T("自定义窗口大小","Custom window size","自訂視窗大小"));
        var resolution = VersionSetting(T("分辨率","Resolution","解析度"),Row(width,Text("×"),height));
        resolution.IsVisible = windowMode.SelectedIndex == 2;
        var jvm = Field(instance.Jvm,inherit);
        var args = Field(instance.Arguments,inherit);
        var server = Field(instance.Server,T("留空则不自动进入服务器","Leave blank to start at the main menu","留空則不自動進入伺服器"));
        void Save()
        {
            instance.Isolate = isolation.SelectedIndex switch { 1 => true, 2 => false, _ => null };
            instance.JavaPath = java.Text?.Trim() ?? "";
            instance.MemoryMb = memoryMode.SelectedIndex == 1 ? (int)(memory.Value ?? S.MemoryMb) : 0;
            instance.Width = (int)(width.Value ?? 960);
            instance.Height = (int)(height.Value ?? 540);
            instance.WindowMode = windowMode.SelectedIndex;
            instance.FullScreen = instance.WindowMode == 1;
            instance.Jvm = jvm.Text?.Trim() ?? "";
            instance.Arguments = args.Text?.Trim() ?? "";
            instance.Server = server.Text?.Trim() ?? "";
            ctx.Save();
        }
        foreach (var box in new[] { java,jvm,args,server }) box.LostFocus += (_,_) => Save();
        foreach (var number in new[] { width,height }) number.ValueChanged += (_,_) => Save();
        memoryMode.SelectionChanged += (_,_) =>
        {
            memoryRow.IsVisible = slider.IsVisible = memoryMode.SelectedIndex == 1;
            Save();
        };
        slider.ValueChanged += (_,_) => memory.Value = (decimal)slider.Value;
        memory.ValueChanged += (_,_) =>
        {
            if (memory.Value == null) return;
            slider.Maximum = Math.Max(slider.Maximum,(double)memory.Value);
            slider.Value = (double)memory.Value;
            Save();
        };
        windowMode.SelectionChanged += (_,_) => { resolution.IsVisible = windowMode.SelectedIndex == 2; Save(); };
        isolation.SelectionChanged += (_,_) => { Save(); cached.Clear(); };
        var locate = ActionButton(T("手动导入","Import Java","手動匯入"),async () =>
        {
            if (await ctx.ChooseFileAsync() is { } exe) { java.Text = exe; Save(); }
        });
        var reset = ActionButton(T("初始化","Reset","初始化"),async () =>
        {
            if (!await ctx.WarnAsync(T("是否要初始化该版本的版本独立设置？该操作不可撤销。",
                "Initialize this version's per-instance settings? This cannot be undone.",
                "是否要初始化該版本的版本獨立設定？此操作無法復原。"))) return;
            S.Instances[Path.Combine(ctx.Root,"versions",id)] = new() { Name = instance.Name, Favorite = instance.Favorite };
            ctx.Save();
            refresh();
        });
        var installed = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
        installed.SelectionChanged += (_,_) =>
        {
            if (installed.SelectedItem is string path) { java.Text = path; Save(); }
        };
        var scan = ActionButton(T("搜索 Java","Scan for Java","搜尋 Java"),async () =>
        {
            var found = await Task.Run(() => GameEngine.JavaCandidates().Distinct().ToArray());
            installed.ItemsSource = found;
            installed.IsVisible = found.Length > 0;
            Report("Java · " + found.Length);
        });
        int[] releases = [8,16,17,21,25];
        var release = VersionSelect(3,releases.Select(v => "Java " + v).ToArray());
        var download = ActionButton(T("下载 Java","Download Java","下載 Java"), () => Run(async ct =>
        {
            var exe = await Game.EnsureJavaAsync(releases[release.SelectedIndex],TaskProgress(),ct);
            if (id != ctx.Version || !ReferenceEquals(instance,ctx.For(id))) return;
            java.Text = exe;
            Save();
        }));
        return Scroll(Options(T("启动选项","Launch options","啟動選項"),
                Setting(T("版本隔离","Isolation","版本隔離"),isolation),
                Setting(T("游戏窗口大小","Window size","遊戲視窗大小"),windowMode),resolution,
                Setting("Java",java),
                Row(Click(inherit,() => { java.Text = ""; Save(); }),locate,scan),installed),
            Options(T("内存分配","Memory allocation","記憶體分配"),
                Setting(T("分配内存","Memory limit","分配記憶體"),memoryMode),memoryRow,slider),
#if !JIMMCL_ONLINE_ONLY
            ProviderOptions(instance),
#endif
            Fold(T("高级选项","Advanced options","進階選項"),
                Setting(T("自动进入服务器","Join server","自動進入伺服器"),server),
                Setting(T("Java 虚拟机参数","JVM arguments","Java 虛擬機參數"),jvm),
                Setting(T("游戏参数","Game arguments","遊戲參數"),args),
                Row(release,download),
                InstanceButtons(reset)));
    }

    Control ExportVersion(string id) => BuildInstanceExport(id);
}
