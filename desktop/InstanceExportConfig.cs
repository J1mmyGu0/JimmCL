using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using JimmCL.Desktop.Maintenance;
using JimmCL.Desktop.ResourcesUi;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Read the WPF text format, but resolve rules only against enumerated pack items.
    // Never accept external paths or extra files supplied by a preset.
    private Func<HashSet<string>> ExportConfig(StackPanel advanced, MyCard card, StackPanel tree,
        TextBox name, TextBox version, CheckBox offline, List<PackItem> items, Func<HashSet<string>> selected,
        CheckBox launcher, CheckBox custom, CheckBox modrinth)
    {
        HashSet<string>? preset = null;
        HashSet<string> Selection() => preset ?? selected();
        var reset = Click(T("重置", "Reset", "重設"), () =>
        {
            preset = null;
            tree.IsVisible = true;
        });
        reset.Height = 24;
        reset.Classes.Add("link");
        var badge = new Grid
        {
            Height = 39, Margin = new Thickness(0, 0, 15, 0), VerticalAlignment = VerticalAlignment.Top,
            IsVisible = false, ColumnDefinitions = new("*,Auto")
        };
        var note = D.Caption(T("从配置文件中读取", "From configuration", "從設定檔讀取"));
        note.HorizontalAlignment = HorizontalAlignment.Right;
        note.Margin = new Thickness(0, 0, 12, 0);
        badge.Children.Add(note);
        Cell(badge, reset, 0, 1);
        ((Grid)card.Child!).Children.Add(badge);
        reset.Click += (_, _) => badge.IsVisible = false;

        var read = ActionButton(T("读取配置", "Load config", "讀取設定"), async () =>
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("选择配置文件", "Choose a configuration", "選擇設定檔"), AllowMultiple = false,
                FileTypeFilter = [FilePickerFileTypes.TextPlain]
            });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || new FileInfo(path).Length > 512 * 1024)
                throw new InvalidDataException(T("无效的整合包导出配置", "Invalid export configuration", "無效的整合包匯出設定"));
            var data = ExportPreset.Read(await File.ReadAllTextAsync(path), items);
            name.Text = data.Name;
            version.Text = data.Version;
            offline.IsChecked = data.Offline;
            launcher.IsChecked = launcher.IsEnabled && data.Launcher;
            custom.IsChecked = data.Custom;
            modrinth.IsChecked = !data.Offline && data.Modrinth;
            preset = data.Selected;
            tree.IsVisible = false;
            badge.IsVisible = true;
        }, true);
        var save = ActionButton(T("保存配置", "Save config", "儲存設定"), async () =>
        {
            var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("选择文件位置", "Choose a file", "選擇檔案位置"), SuggestedFileName = "export_config.txt",
                DefaultExtension = "txt", FileTypeChoices = [FilePickerFileTypes.TextPlain]
            });
            if (picked?.TryGetLocalPath() is not { } path) return;
            if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(".txt");
            var data = new ExportPreset(name.Text ?? "", version.Text ?? "", offline.IsChecked == true, Selection(),
                launcher.IsChecked == true, custom.IsChecked == true, modrinth.IsChecked == true,
                items.Any(i => i.Section == PackSection.Java && Selection().Contains(i.Key)));
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            await using var writer = new StreamWriter(file);
            await writer.WriteAsync(data.Write());
        });
        var guide = ActionButton(T("整合包制作指南", "Modpack guide", "整合包製作指南"), async () =>
        {
            var catalog = await Task.Run(() => HelpCatalog.Load(ctx));
            void Show(HelpItem item)
            {
                var body = HelpRenderer.Render(item, catalog, ctx, Show, message => Report(message));
                ShowDetail(item.Title, new ScrollViewer { Content = body, Padding = new Thickness(25) });
            }
            if (catalog.FindByPath("指南/整合包制作 - Public.json") is { } entry) Show(entry);
            else OpenPage("help");
        });
        var actions = InstanceButtons(read, save, guide);
        actions.Margin = new Thickness(0, 12, 0, 0);
        advanced.Children.Add(actions);
        return Selection;
    }
}

internal sealed record ExportPreset(string Name, string Version, bool Offline, HashSet<string> Selected,
    bool Launcher = false, bool Custom = false, bool Modrinth = false, bool Java = false)
{
    private const string Separator = "==============================================================";
    internal string Write()
    {
        static string Escape(string key) => string.Concat(key.Select(c => c is '*' or '?' or '#' or '[' ? $"[{c}]" : c.ToString()));
        return string.Join("\r\n", [
            $"Name:{Name}", $"Version:{Version}", $"IncludeJava:{Java}", $"IncludeLauncher:{Launcher}", $"IncludeLauncherCustom:{Custom}",
            $"DontCheckHostedAssets:{Offline}", $"ModrinthUploadMode:{Modrinth}", "PackPath:", Separator,
            .. Selected.Order(StringComparer.Ordinal).Select(Escape), Separator, ""
        ]);
    }

    internal static ExportPreset Read(string text, List<PackItem> items)
    {
        var sections = text.Split(Separator);
        if (sections.Length < 2) throw new InvalidDataException("export_config.txt");
        var options = sections[0].Split('\n').Select(s => s.Trim().Split(':', 2))
            .Where(p => p.Length == 2 && !p[0].StartsWith('#')).ToDictionary(p => p[0], p => p[1].Trim());
        string Get(string key) => options.GetValueOrDefault(key, "");
        if (Get("Name").Length > 100 || Get("Version").Length > 100) throw new InvalidDataException("export_config.txt");
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in sections[1].Split('\n').Select(s => s.Trim().Replace('\\', '/')))
        {
            if (line == "" || line.StartsWith('#')) continue;
            bool exclude = line.StartsWith('!');
            string pattern = (exclude ? line[1..] : line).TrimEnd('/');
            if (pattern.Length > 500 || pattern.StartsWith('/') || pattern.Contains(':') || pattern.Split('/').Contains(".."))
                throw new InvalidDataException("export_config.txt");
            foreach (var item in items)
            {
                if (!Microsoft.VisualBasic.CompilerServices.LikeOperator.LikeString(item.Key, pattern, Microsoft.VisualBasic.CompareMethod.Text) &&
                    !item.Key.StartsWith(pattern + "/", StringComparison.OrdinalIgnoreCase)) continue;
                if (exclude) result.Remove(item.Key);
                else result.Add(item.Key);
            }
        }
        bool Enabled(string key) => bool.TryParse(Get(key), out bool value) && value;
        foreach (var java in items.Where(i => i.Section == PackSection.Java))
            if (Enabled("IncludeJava")) result.Add(java.Key);
            else result.Remove(java.Key);
        return new(Get("Name"), Get("Version"), Enabled("DontCheckHostedAssets"), result,
            Enabled("IncludeLauncher"), Enabled("IncludeLauncherCustom"), Enabled("ModrinthUploadMode"), Enabled("IncludeJava"));
    }
}
