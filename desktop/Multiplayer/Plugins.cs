using Avalonia.Controls;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;
using Plugin = JimmCL.Desktop.Multiplayer.Engine.JimmServerPlugins.Entry;

namespace JimmCL.Desktop.Multiplayer;

public sealed partial class MultiplayerPages
{
    private Control Plugins(Profile server)
    {
        string folder = store.PluginFolder(server);
        var search = Edit();
        search.PlaceholderText = T("搜索已安装插件", "Search installed plugins", "搜尋已安裝外掛程式");
        var items = Stack();
        var selection = new HashSet<Plugin>();
        List<Plugin> plugins = [];

        void Draw()
        {
            items.Children.Clear();
            var filter = search.Text?.Trim() ?? "";
            foreach (var plugin in plugins.Where(p => (p.Name + " " + p.FileName + " " + p.Author)
                         .Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
            {
                var selected = new CheckBox
                {
                    IsChecked = selection.Contains(plugin),
                    Content = Text($"{(plugin.Enabled ? "●" : "○")}  {plugin.Name}  {plugin.Version}  {plugin.Author}")
                };
                selected.IsCheckedChanged += (_, _) =>
                {
                    if (selected.IsChecked == true) selection.Add(plugin);
                    else selection.Remove(plugin);
                };
                var details = new Expander
                {
                    Header = Text(plugin.FileName, 13),
                    Content = Text(plugin.Description, 13)
                };
                items.Children.Add(Stack(selected, details));
            }
            if (items.Children.Count == 0)
                items.Children.Add(Text(T("暂无匹配的插件", "No matching plugins", "沒有符合的外掛程式")));
        }
        void Refresh()
        {
            selection.Clear();
            plugins = JimmServerPlugins.List(folder);
            Draw();
        }
        void RequireStopped()
        {
            if (store.IsRunning(server)) throw new InvalidOperationException(StopForChanges);
        }
        var install = ButtonFor(T("从文件安装", "Install from file", "從檔案安裝"), async () =>
        {
            RequireStopped();
            var file = await context.ChooseFileAsync();
            if (file == null) return;
            if (!await context.ConfirmAsync(T("仅安装可信的插件，确认安装此文件？",
                "Install this plugin only if you trust its source. Continue?", "只安裝可信的外掛程式，確定安裝此檔案？") + "\n" + Path.GetFileName(file))) return;
            RequireStopped();
            JimmServerPlugins.Install(folder, file);
            Refresh();
        });
        void Toggle(bool enabled)
        {
            RequireStopped();
            try
            {
                foreach (var plugin in selection) JimmServerPlugins.SetEnabled(folder, plugin, enabled);
            }
            finally { Refresh(); }
        }
        var archive = ButtonFor(T("移入存档", "Archive selected", "移至封存"), async () =>
        {
            RequireStopped();
            if (selection.Count == 0) return;
            var chosen = selection.ToArray();
            if (!await context.ConfirmAsync(T("将所选插件移至服务器的 PluginArchive 文件夹？",
                "Move selected plugins to this server’s PluginArchive folder?", "將選取的外掛程式移至伺服器的 PluginArchive 資料夾？") +
                "\n" + string.Join("\n", chosen.Select(p => p.FileName)))) return;
            RequireStopped();
            var directory = Directory.CreateDirectory(Path.Combine(store.Folder(server), "PluginArchive"));
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException(directory.FullName);
            var destination = directory.CreateSubdirectory(Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var plugin in chosen)
                {
                    var source = Path.Combine(store.PluginFolder(server), plugin.FileName);
                    if ((File.GetAttributes(source) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                        throw new IOException(plugin.FileName);
                    File.Move(source, Path.Combine(destination.FullName, plugin.FileName));
                }
                Status(destination.FullName);
            }
            finally { Refresh(); }
        });
        search.TextChanged += (_, _) => { selection.Clear(); Draw(); };
        Refresh();
        return Card(T("插件管理", "Plugins", "外掛程式管理"), search,
            Row(install, ActionButton(T("刷新", "Refresh", "重新整理"), Refresh),
                ActionButton(T("打开插件目录", "Open plugins folder", "開啟外掛程式目錄"), () => Open(folder))),
            Row(ActionButton(T("启用", "Enable", "啟用"), () => Toggle(true)),
                ActionButton(T("禁用", "Disable", "停用"), () => Toggle(false)), archive), items);
    }
}
