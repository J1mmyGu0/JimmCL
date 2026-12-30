using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // PageInstanceExport.xaml. Keep the action outside the scroll viewer, with
    // 15 DIP after the advanced card plus the scroll panel's 65 DIP footer.
    internal Control BuildInstanceExport(string id, Func<string, Task<string?>>? chooseOutput = null, bool? canBundleLauncher = null)
    {
        string instance = ctx.Instance;
        string javaPath = ctx.UsesIsolation(id) ? ctx.For(id).JavaPath : "";
        string original = DisplayName(id, ctx.For(id));
        var list = new StackPanel { Margin = new Thickness(25, 25, 25, 80), Spacing = 15 };
        var scroll = new ScrollViewer { Content = list };
        var start = InstallTransition.DownloadButton(T("开始导出", "Start export", "開始匯出"));
        var icon = (Avalonia.Controls.Shapes.Path)((StackPanel)start.Content!).Children[0];
        icon.Width = icon.Height = 19.8;
        icon.Data = Geometry.Parse("M511 995a128 128 0 0 1-57-13L70 791a126 126 0 0 1-70-113V311a126 126 0 0 1 15-60V248c1-2 3-5 5-8a127 127 0 0 1 49-42L454 13a128 128 0 0 1 112 0l383 190a126 126 0 0 1 72 113v360a126 126 0 0 1-70 115L568 984c-17 7-37 11-57 11z m42-470v370l360-178c14-7 23-21 23-38v-335L554 524zM85 330v347a42 42 0 0 0 23 38l360 178V523L85 330zM135 260l375 189 137-65L286 188 135 260z m245-118l363 197 150-71-365-180a42 42 0 0 0-37 0l-111 53z");
        start.IsEnabled = false;
        var view = new Grid { Children = { scroll, start } };
        // PageMotion snapshots its targets after the first layout. Mount all three
        // cards now, as PageInstanceExport.xaml does, and fill only their bodies
        // when the scan completes. A late result must never restart page motion.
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
        var tree = new StackPanel();
        var exportBody = new StackPanel { Spacing = 12 };
        exportBody.Children.Add(BuildInstanceBackupCard(id, instance));
        exportBody.Children.Add(tree);
        var contents = SetupCard(T("导出内容列表", "Export contents", "匯出內容清單"), exportBody, new Thickness(25, 38, 15, 15));
        var advanced = new StackPanel { Margin = new Thickness(25, 0, 23, 20) };
        var optionsCard = MyCard.Collapsible(T("高级选项", "Advanced options", "進階選項"), advanced);
        optionsCard.IsEnabled = false;
        list.Children.Add(D.Card(fields, new Thickness(22, 15, 25, 15)));
        list.Children.Add(contents);
        list.Children.Add(optionsCard);
        bool loaded = false;
        view.AttachedToVisualTree += async (_, _) =>
        {
            if (loaded) return;
            loaded = true;
            try
            {
                var (items, profile, loader) = await Task.Run(() =>
                    (PackItem.Scan(instance, javaPath), ResourceFiles.Profile(ctx), ctx.Loader));
                if (disposed || !view.IsAttachedToVisualTree() || ctx.Version != id || ctx.Instance != instance)
                {
                    loaded = false;
                    return;
                }
                Populate(items, profile, loader);
                optionsCard.IsEnabled = start.IsEnabled = true;
            }
            catch (Exception ex) { tree.Children.Add(D.Hint(D.HintText(ex.Message))); }
        };
        return view;

        void Populate(List<PackItem> items, (string Game, string Loader, string LoaderVersion) profile, string loader)
        {
            string mc = (Version.TryParse(profile.Game, out _) ? T("正式版 ", "Release ", "正式版 ") : "") + profile.Game;
            if (profile.Loader != "") mc += ", " + loader + " " + profile.LoaderVersion;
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
                    text.Inlines.Add(new Avalonia.Controls.Documents.Run("   " + tip) { Foreground = Ink("#CCCCCC") });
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
            Section(game, PackSection.Personal, T("游戏本体个人信息","Personal game data","遊戲本體個人資訊"),
                T("命令历史、已保存的快捷栏","Command history and saved hotbars","指令歷史、已儲存的快捷欄"), false);
            Section(game, PackSection.OptiFine, T("OptiFine 设置", "OptiFine settings", "OptiFine 設定"));
            if (profile.Loader.Length != 0 && items.Any(i => i.Section is PackSection.Mods or PackSection.DisabledMods or PackSection.ModSettings or PackSection.Maps or PackSection.Data or PackSection.Jei or PackSection.Emi or PackSection.Patchouli or PackSection.Paintings))
            {
                var mods = Section(tree, PackSection.Mods, "Mod", T("模组", "Mods", "模組")) ?? Choice(tree, "Mod");
                var children = Branch(mods);
                Section(children, PackSection.DisabledMods, T("已禁用的 Mod", "Disabled mods", "已停用的 Mod"), selected: false);
                Section(children, PackSection.Data, T("整合包重要数据", "Modpack data", "整合包重要資料"),
                    T("脚本文件、内置资源包、数据包等", "Scripts, built-in resource packs, data packs, etc.", "指令碼檔案、內建資源包、資料包等"));
                Section(children, PackSection.ModSettings, T("Mod 设置","Mod settings","Mod 設定"));
                Section(children, PackSection.Paintings, T("已上传的沉浸画","Uploaded immersive paintings","已上傳的沉浸畫"));
                Section(children, PackSection.Maps, T("已绘制的地图","Explored maps","已繪製的地圖"),
                    T("地图类 Mod 为现有的存档、服务器记录的地图、路标点等","Maps and waypoints recorded by map mods for saves and servers","地圖類 Mod 為現有存檔、伺服器記錄的地圖、路標點等"), false);
                Section(children, PackSection.Jei, T("JEI 个人信息","JEI personal data","JEI 個人資訊"), T("物品收藏夹等","Item bookmarks, etc.","物品收藏夾等"), false);
                Section(children, PackSection.Emi, T("EMI 个人信息","EMI personal data","EMI 個人資訊"), T("物品收藏夹、默认配方、合成历史记录等","Bookmarks, recipes and crafting history","物品收藏夾、預設配方、合成歷史記錄等"), false);
                Section(children, PackSection.Patchouli, T("帕秋莉手册个人信息","Patchouli personal data","帕秋莉手冊個人資訊"), T("教程书的已读记录、书签、阅读历史记录等","Read status, bookmarks and history","教學書的已讀記錄、書籤、閱讀歷史記錄等"), false);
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
            if (profile.Loader.Length != 0 || items.Any(i => i.Section == PackSection.OptiFine))
                PacksBranch(PackSection.Shaders, T("光影包", "Shader packs", "光影包"));
            Section(tree, PackSection.Screenshots, T("截图","Screenshots","截圖"), selected:false);
            Section(tree, PackSection.Structures, T("导出的结构","Exported structures","匯出的結構"), T("schematics 文件夹","schematics folder","schematics 資料夾"), false);
            PacksBranch(PackSection.Worlds, T("单人游戏存档", "Singleplayer saves", "單人遊戲存檔"), T("世界/地图", "Worlds/maps", "世界/地圖"));
            Section(tree, PackSection.License, T("协议","License","協議"), T("Licence 文件","Licence files","Licence 檔案"));
            Section(tree, PackSection.Servers, T("多人游戏服务器列表","Multiplayer server list","多人遊戲伺服器清單"), selected:false);
            if (items.FirstOrDefault(i => i.Section == PackSection.Java) is { } java)
                Section(tree, PackSection.Java, T("版本文件夹中的 Java","Java in the version folder","版本資料夾中的 Java"),
                    (java.JavaVersion is { } v ? $"Java {v.Split('.')[0]} ({v})" + T("：",": ","：") : "") +
                    Path.Combine("versions", id, java.Key.Replace('/', Path.DirectorySeparatorChar)));
            var launcher = Choice(tree, T("JimmCL 启动器程序","JimmCL launcher","JimmCL 啟動器程式"),
                T("打包当前 JimmCL，以便没有启动器的玩家安装整合包","Include this JimmCL so players can install the pack","打包目前 JimmCL，以便沒有啟動器的玩家安裝整合包"));
            if (!(canBundleLauncher ?? ExportLauncher.Available))
                launcher.IsChecked = launcher.IsEnabled = false;
            var custom = Choice(Branch(launcher), T("JimmCL 个性化内容","JimmCL personalization","JimmCL 個人化內容"),
                T("功能隐藏设置、主页、背景音乐和图片等","Hidden features, homepage, music and pictures","功能隱藏設定、首頁、背景音樂和圖片等"));
            var warning = D.Hint(D.HintText(T("建议仅在无法稳定连接 CurseForge 或 Modrinth 时才打包资源文件。\n请不要公开发布含资源文件的整合包，这会违反部分 Mod 的使用协议！",
                "Bundle resources only if you cannot reach CurseForge or Modrinth reliably.\nSome mod licenses prohibit redistribution.",
                "建議僅在無法穩定連線至 CurseForge 或 Modrinth 時才打包資源檔案。\n公開發佈含資源檔案的整合包可能違反部分 Mod 的使用協議！")), true);
            warning.Margin = new Thickness(0, 2, 0, 8);
            warning.IsVisible = false;
            advanced.Children.Add(warning);
            var diffOnly = Choice(advanced, T("只导出与上次导出不同的文件", "Only export files changed since the last export", "只匯出自上次匯出後變更的檔案"), selected: false);
            var offline = Choice(advanced, T("打包资源文件，以避免在导入时下载", "Bundle resources to avoid downloads on import", "打包資源檔案，以避免匯入時下載"), selected: false);
            var modrinth = Choice(advanced, T("仅从 Modrinth 下载资源文件","Download resources only from Modrinth","僅從 Modrinth 下載資源檔案"), selected:false);
            var hint = D.Hint(D.HintText(T("若不勾选 “JimmCL 启动器程序”，导出时才能在 “保存类型” 中选择 .mrpack 格式！",
                "Uncheck JimmCL launcher to save as .mrpack.","取消勾選「JimmCL 啟動器程式」後才能以 .mrpack 格式儲存！")), true);
            hint.IsVisible = false;
            advanced.Children.Add(hint);
            void RefreshFormat() => hint.IsVisible = modrinth.IsChecked == true && launcher.IsChecked == true;
            launcher.IsCheckedChanged += (_, _) => RefreshFormat();
            modrinth.IsCheckedChanged += (_, _) => RefreshFormat();
            offline.IsCheckedChanged += (_, _) =>
            {
                warning.IsVisible = offline.IsChecked == true;
                modrinth.IsEnabled = !warning.IsVisible;
                if (warning.IsVisible) modrinth.IsChecked = false;
            };
            HashSet<string> Selected() => boxes.Where(p => p.Value.IsEffectivelyVisible && p.Value.IsChecked == true)
                .Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            var selection = ExportConfig(advanced, contents, tree, name, version, offline, items, Selected, launcher, custom, modrinth);
            start.Click += async (_, _) =>
            {
                start.IsEnabled = false;
                try
                {
                    if (operation != null) { OpenTaskManager(); return; }
                    string title = string.IsNullOrWhiteSpace(name.Text) ? original : name.Text.Trim();
                    string number = version.Text?.Trim() ?? "";
                    bool includeLauncher = launcher.IsChecked == true;
                    bool preferModrinth = !includeLauncher && modrinth.IsChecked == true;
                    string suggestion = Packs.SafeName(title + (number.Length == 0 ? "" : " " + number)) + (preferModrinth ? ".mrpack" : ".zip");
                    var options = new PackExport(title, number.Length == 0 ? "1.0.0" : number, [], false, false, offline.IsChecked == true,
                        selection(), includeLauncher, includeLauncher && custom.IsChecked == true, diffOnly.IsChecked == true);
                    if (await (chooseOutput != null ? chooseOutput(suggestion) : ChooseExportPath(suggestion, includeLauncher, preferModrinth)) is not { } path) return;
                    if (ctx.Version != id || ctx.Instance != instance) return;
                    await Run(ct => new Packs(ctx, new Catalog(ctx)).Export(Path.GetDirectoryName(path)!, options, ct, Path.GetFileName(path)));
                }
                catch (Exception ex) { Report(ex.Message, HintKind.Red); }
                finally { start.IsEnabled = true; }
            };
        }
    }

    private async Task<string?> ChooseExportPath(string suggestion, bool launcher, bool preferModrinth)
    {
        var zip = new FilePickerFileType(T("压缩文件", "ZIP archive", "壓縮檔案")) { Patterns = ["*.zip"] };
        var mrpack = new FilePickerFileType(T("Modrinth 整合包文件", "Modrinth modpack", "Modrinth 整合包檔案")) { Patterns = ["*.mrpack"] };
        var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("选择导出位置", "Choose export destination", "選擇匯出位置"),
            SuggestedFileName = suggestion, DefaultExtension = preferModrinth ? "mrpack" : "zip",
            FileTypeChoices = launcher ? [zip] : preferModrinth ? [mrpack, zip] : [zip, mrpack]
        });
        return target?.TryGetLocalPath();
    }
}
