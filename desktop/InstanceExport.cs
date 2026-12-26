using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // PageInstanceExport.xaml. Keep the action outside the scroll viewer, with
    // 65 DIP of space after the last card to let the final row scroll clear of it.
    internal Control BuildInstanceExport(string id, Func<string, Task<string?>>? chooseOutput = null)
    {
        string instance = ctx.Instance;
        string original = DisplayName(id, ctx.For(id));
        var list = new StackPanel { Margin = new Thickness(25, 25, 25, 65), Spacing = 15 };
        var scroll = new ScrollViewer { Content = list };
        var start = InstallTransition.DownloadButton(T("开始导出", "Start export", "開始匯出"));
        var icon = (Avalonia.Controls.Shapes.Path)((StackPanel)start.Content!).Children[0];
        icon.Width = icon.Height = 19.8;
        icon.Data = Geometry.Parse("M511 995a128 128 0 0 1-57-13L70 791a126 126 0 0 1-70-113V311a126 126 0 0 1 15-60V248c1-2 3-5 5-8a127 127 0 0 1 49-42L454 13a128 128 0 0 1 112 0l383 190a126 126 0 0 1 72 113v360a126 126 0 0 1-70 115L568 984c-17 7-37 11-57 11z m42-470v370l360-178c14-7 23-21 23-38v-335L554 524zM85 330v347a42 42 0 0 0 23 38l360 178V523L85 330zM135 260l375 189 137-65L286 188 135 260z m245-118l363 197 150-71-365-180a42 42 0 0 0-37 0l-111 53z");
        start.IsVisible = false;
        var view = new Grid { Children = { scroll, start } };
        bool loaded = false;
        view.Loaded += async (_, _) =>
        {
            if (loaded) return;
            loaded = true;
            try
            {
                var items = await Task.Run(() => PackItem.Scan(instance));
                Populate(items);
                start.IsVisible = true;
            }
            catch (Exception ex) { list.Children.Add(D.Hint(D.HintText(ex.Message))); }
        };
        return view;

        void Populate(List<PackItem> items)
        {
            var profile = ResourceFiles.Profile(ctx);
            string mc = profile.Game;
            if (profile.Loader != "") mc += " · " + ctx.Loader + " " + profile.LoaderVersion;
            var fields = new Grid { ColumnDefinitions = new("Auto,*,Auto,0.3*"), Height = 28 };
            TextBox Input(int col, string title, string placeholder)
            {
                var label = D.Caption(title);
                label.Margin = new Thickness(col == 0 ? 0 : 30, 0, 20, 0);
                var box = new TextBox { PlaceholderText = placeholder, Height = 28, MinWidth = 0, MinHeight = 0, MaxLength = 100 };
                AutomationProperties.SetName(box, title);
                Cell(fields, label, 0, col);
                Cell(fields, box, 0, col + 1);
                return box;
            }
            var name = Input(0, T("整合包名称", "Modpack name", "整合包名稱"), original);
            var version = Input(2, T("整合包版本", "Modpack version", "整合包版本"), "1.0.0");
            name.GotFocus += (_, _) =>
            {
                if (!string.IsNullOrEmpty(name.Text)) return;
                name.Text = original;
                name.CaretIndex = original.Length;
            };
            list.Children.Add(D.Card(fields, new Thickness(22, 15, 25, 15)));

            var tree = new StackPanel();
            var boxes = new Dictionary<string, CheckBox>();
            CheckBox Choice(StackPanel parent, string title, string? tip = null, bool selected = true)
            {
                var box = Check(title, selected);
                box.Height = 26;
                AutomationProperties.SetName(box, title);
                if (tip != null)
                {
                    var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
                    text.Inlines!.Add(new Avalonia.Controls.Documents.Run(title));
                    text.Inlines.Add(new Avalonia.Controls.Documents.Run("   " + tip) { Foreground = D.Grey });
                    box.Content = text;
                }
                parent.Children.Add(box);
                return box;
            }
            CheckBox? Section(StackPanel parent, PackSection section, string title, string? tip = null, bool selected = true)
            {
                if (!items.Any(i => i.Section == section)) return null;
                var box = Choice(parent, title, tip, selected);
                foreach (var item in items.Where(i => i.Section == section)) boxes.Add(item.Key, box);
                return box;
            }
            StackPanel Branch(CheckBox owner)
            {
                var children = new StackPanel { Margin = new Thickness(30, 0, 0, 0), IsVisible = owner.IsChecked == true };
                owner.IsCheckedChanged += (_, _) => children.IsVisible = owner.IsChecked == true;
                tree.Children.Add(children);
                return children;
            }
            Choice(tree, T("游戏本体", "Base game", "遊戲本體"), mc).IsEnabled = false;
            var game = new StackPanel { Margin = new Thickness(30, 0, 0, 0) };
            tree.Children.Add(game);
            Section(game, PackSection.Game, T("游戏本体设置", "Game settings", "遊戲本體設定"),
                T("键位、音量、视频设置等", "Key bindings, volume, video settings, etc.", "按鍵、音量、視訊設定等"));
            Section(game, PackSection.OptiFine, T("OptiFine 设置", "OptiFine settings", "OptiFine 設定"));
            if (items.Any(i => i.Section is PackSection.Mods or PackSection.DisabledMods))
            {
                var mods = Section(tree, PackSection.Mods, "Mod", T("模组", "Mods", "模組")) ?? Choice(tree, "Mod");
                var children = Branch(mods);
                Section(children, PackSection.DisabledMods, T("已禁用的 Mod", "Disabled mods", "已停用的 Mod"), selected: false);
                Section(children, PackSection.Data, T("整合包重要数据", "Modpack data", "整合包重要資料"), T("数据包", "Data packs", "資料包"));
            }
            else Section(tree, PackSection.Data, T("数据包", "Data packs", "資料包"));
            void PacksBranch(PackSection section, string title, string? hint = null)
            {
                if (!items.Any(i => i.Section == section)) return;
                var content = Branch(Choice(tree, title, hint, section != PackSection.Worlds));
                if (section == PackSection.Shaders)
                    Section(content, PackSection.ShaderSettings, T("光影包设置", "Shader settings", "光影包設定"),
                        T("已选光影包的自定义设置", "Settings for the selected shaders", "已選光影包的自訂設定"));
                foreach (var item in items.Where(i => i.Section == section).OrderBy(i => i.Directory).ThenByDescending(i => i.Modified))
                {
                    string? tip = section == PackSection.Worlds ? item.Modified.ToString("yyyy'/'MM'/'dd HH':'mm") :
                        item.Directory ? T("文件夹", "Folder", "資料夾") : null;
                    boxes.Add(item.Key, Choice(content, item.Name, tip));
                }
            }
            PacksBranch(PackSection.Resources, T("资源包", "Resource packs", "資源包"), T("纹理包/材质包", "Texture packs", "紋理包/材質包"));
            PacksBranch(PackSection.Shaders, T("光影包", "Shader packs", "光影包"));
            PacksBranch(PackSection.Worlds, T("单人游戏存档", "Singleplayer saves", "單人遊戲存檔"), T("世界/地图", "Worlds/maps", "世界/地圖"));
            var contents = SetupCard(T("导出内容列表", "Export contents", "匯出內容清單"), tree, new Thickness(25, 38, 15, 15));
            list.Children.Add(contents);
            var advanced = new StackPanel { Margin = new Thickness(25, 0, 23, 20) };
            var warning = D.Hint(D.HintText(T("建议仅在无法稳定连接 CurseForge 或 Modrinth 时才打包资源文件。\n请不要公开发布含资源文件的整合包，这会违反部分 Mod 的使用协议！",
                "Bundle resources only if you cannot reach CurseForge or Modrinth reliably.\nSome mod licenses prohibit redistribution.",
                "建議僅在無法穩定連線至 CurseForge 或 Modrinth 時才打包資源檔案。\n公開發佈含資源檔案的整合包可能違反部分 Mod 的使用協議！")), true);
            warning.Margin = new Thickness(0, 2, 0, 8);
            warning.IsVisible = false;
            advanced.Children.Add(warning);
            var offline = Choice(advanced, T("打包资源文件，以避免在导入时下载", "Bundle resources to avoid downloads on import", "打包資源檔案，以避免匯入時下載"), selected: false);
            offline.IsCheckedChanged += (_, _) => warning.IsVisible = offline.IsChecked == true;
            HashSet<string> Selected() => boxes.Where(p => p.Value.IsEffectivelyVisible && p.Value.IsChecked == true)
                .Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            var selection = ExportConfig(advanced, contents, tree, name, version, offline, items, Selected);
            list.Children.Add(MyCard.Collapsible(T("高级选项", "Advanced options", "進階選項"), advanced));
            start.Click += async (_, _) =>
            {
                start.IsEnabled = false;
                try
                {
                    if (operation != null) { OpenTaskManager(); return; }
                    string title = string.IsNullOrWhiteSpace(name.Text) ? original : name.Text.Trim();
                    string number = version.Text?.Trim() ?? "";
                    string suggestion = Packs.SafeName(title + (number.Length == 0 ? "" : " " + number)) + ".mrpack";
                    var options = new PackExport(title, number.Length == 0 ? "1.0.0" : number, [], false, false, offline.IsChecked == true, selection());
                    if (await (chooseOutput ?? ChooseExportPath)(suggestion) is not { } path) return;
                    if (ctx.Version != id || ctx.Instance != instance) return;
                    await Run(ct => new Packs(ctx, new Catalog(ctx)).Export(Path.GetDirectoryName(path)!, options, ct, Path.GetFileName(path)));
                }
                catch (Exception ex) { Report(ex.Message, HintKind.Red); }
                finally { start.IsEnabled = true; }
            };
        }
    }

    private async Task<string?> ChooseExportPath(string suggestion)
    {
        var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("选择导出位置", "Choose export destination", "選擇匯出位置"),
            SuggestedFileName = suggestion, DefaultExtension = "mrpack",
            FileTypeChoices = [
                new FilePickerFileType(T("Modrinth 整合包文件", "Modrinth modpack", "Modrinth 整合包檔案")) { Patterns = ["*.mrpack"] },
                new FilePickerFileType(T("压缩文件", "ZIP archive", "壓縮檔案")) { Patterns = ["*.zip"] }
            ]
        });
        return target?.TryGetLocalPath();
    }
}
