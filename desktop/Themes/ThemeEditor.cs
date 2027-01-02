using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using JimmCL.Desktop.Themes;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Presets transfer only the two glass materials. They cannot change the
    // active palette, fonts, cards, layout or local paths.
    internal static ThemePackage GlassPreset(CommunityTheme theme)
    {
        if (theme.WindowMaterial is not { Kind: "glass" } material || theme.Material.Kind != "glass")
            throw new InvalidDataException("The preset requires window and card glass.");
        return new(new CommunityTheme
        {
            Name = "JimmCL Glass", Author = "JimmCL", Layout = new() { Backdrop = "desktop" },
            Material = theme.Material with { }, WindowMaterial = material with { }
        },[]);
    }

    void OpenThemeEditor()
    {
        var store = new CommunityThemeStore(ctx.Data);
        var draft = GlassPreset(ComposeAppearance(true,RoundedLayout,(int)LayoutRadius,S.CommunityTheme));
        var undo = new List<ThemePackage>();
        var holder = new Border { Name = "GlassEditor" };
        void Remember()
        {
            undo.Add(new(CommunityThemeStore.Clone(draft.Theme),[]));
            if (undo.Count > 30) undo.RemoveAt(0);
        }
        void Rebuild()
        {
            var grid = new Grid { RowDefinitions = new("*,Auto,Auto"), Margin = new Thickness(24,16) };
            Cell(grid,QuickGlassSettings(draft,Remember,Rebuild),0);
            var hint = Text(GlassBackgroundHint,12);
            hint.Margin = new Thickness(0,10,0,12);
            Cell(grid,hint,1);
            var actions = Line(8);
            var buttons = new Grid { ColumnDefinitions = new("*,Auto") };
            Cell(buttons,actions,0);
            Button Add(string label,Func<Task> action,bool primary = false)
            {
                var button = ActionButton(label,async () =>
                {
                    if (!holder.IsEnabled) return;
                    holder.IsEnabled = false;
                    try { await action(); }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        Report(T("无法使用此玻璃预设。","Unable to use this glass preset.","無法使用此玻璃預設。") + " " + e.Message,HintKind.Red);
                    }
                    finally { holder.IsEnabled = true; }
                });
                StyleStudioButton(button,primary);
                if (primary) Cell(buttons,button,0,1);
                else actions.Children.Add(button);
                return button;
            }
            Add(T("撤销","Undo","復原"),() =>
            {
                if (undo.Count > 0) { draft = undo[^1]; undo.RemoveAt(undo.Count-1); Rebuild(); }
                return Task.CompletedTask;
            });
            Add(T("官方预设","Official preset","官方預設"),() =>
            {
                Remember();
                draft = GlassPreset(GlassThemeExample());
                Rebuild();
                return Task.CompletedTask;
            });
            Add(T("导入预设","Import","匯入預設"),async () =>
            {
                if (await ctx.ChooseFileAsync() is not { } path) return;
                var candidate = await Task.Run(() => GlassPreset(store.ReadPackage(path).Theme));
                if (disposed || !holder.IsAttachedToVisualTree()) return;
                Remember(); draft = candidate; Rebuild();
            });
            Add(T("导出预设","Export","匯出預設"),async () =>
            {
                var snapshot = GlassPreset(draft.Theme);
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    SuggestedFileName = "JimmCL-Glass.json", DefaultExtension = "json",
                    FileTypeChoices = [new FilePickerFileType("JimmCL Glass") { Patterns = ["*.json"] }]
                });
                if (file?.TryGetLocalPath() is not { } path) return;
                await Task.Run(() => store.Export(path,snapshot));
                Report(T("已导出玻璃预设。","Glass preset exported.","已匯出玻璃預設。"));
            }).IsEnabled = draft.Theme.WindowMaterial != null;
            Add(T("保存并应用","Save and apply","儲存並套用"),() =>
            {
                CommunityThemeStore.ValidateDraft(draft);
                SetAppearanceLayers(draft.Theme.WindowMaterial?.Kind == "glass",RoundedLayout,adjustment:draft.Theme);
                return Task.CompletedTask;
            },true);
            Cell(grid,buttons,2);
            holder.Child = grid;
        }
        Rebuild();
        ShowDetail(T("液态玻璃","Liquid Glass","液態玻璃") + " · Beta",holder);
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
}
