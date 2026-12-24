using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    Grid Setting(string name,Control input)
    {
        var row = new Grid { ColumnDefinitions = new(ctx.Language == "en-US" ? "160,*" : "122,*") };
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.Children.Add(Text(name));
        Cell(row,input,0,1);
        return row;
    }
    ComboBox Choice(string[] items, int index, Action<int> save)
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = Math.Clamp(index,0,items.Length-1), Height = 28 };
        box.SelectionChanged += (_,_) =>
        {
            if (box.SelectedIndex < 0) return;
            try { save(box.SelectedIndex); ctx.Save(); }
            catch (Exception ex) { Report(ex.Message); }
        };
        return box;
    }
    static MyCard Options(string title,params Control[] rows)
    {
        var content = Column(rows);
        content.Spacing = 16;
        content.Margin = new Thickness(10,9,10,10);
        return Card(Text(title,18),content);
    }
    static MyCard Fold(string title,params Control[] rows)
    {
        var body = Column(rows);
        body.Margin = new Thickness(25,0,25,22);
        return MyCard.Collapsible(title,body);
    }
    void ReloadSetup()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (disposed) return;
            ApplyPresentation();
            OpenPage(current);
        });
    }
    Control Preferences()
    {
        var isolation = Choice([
            T("关闭","Off","關閉"),T("隔离可安装 Mod 的版本","Modded versions","隔離可安裝 Mod 的版本"),
            T("隔离非正式版","Previews","隔離非正式版"),T("隔离可安装 Mod 的版本与非正式版","Modded versions and previews","隔離可安裝 Mod 的版本與非正式版"),
            T("隔离所有版本","All versions","隔離所有版本")],S.IsolationMode ?? (S.Isolate ? 4 : 0),
            i => { S.IsolationMode = i; S.Isolate = i == 4; cached.Clear(); });
        var visibility = Choice([
            T("游戏启动后立即关闭","Close after launch","遊戲啟動後立即關閉"),
            T("游戏启动后隐藏，游戏退出后自动关闭","Hide and close when the game exits","遊戲啟動後隱藏，遊戲退出後自動關閉"),
            T("游戏启动后隐藏，游戏退出后重新打开","Hide until the game exits","遊戲啟動後隱藏，遊戲退出後重新開啟"),
            T("游戏启动后最小化","Minimize after launch","遊戲啟動後最小化"),
            T("游戏启动后仍保持不变","Keep visible","遊戲啟動後仍保持不變")],S.VisibilityMode ?? (S.HideDuringPlay ? 2 : 4),
            i => { S.VisibilityMode = i; S.HideDuringPlay = i == 2; });
        var w = Number(S.LaunchWidth,320,32768);
        var h = Number(S.LaunchHeight,240,32768);
        w.ValueChanged += (_,_) => { if (w.Value != null) { S.LaunchWidth = (int)w.Value; ctx.Save(); } };
        h.ValueChanged += (_,_) => { if (h.Value != null) { S.LaunchHeight = (int)h.Value; ctx.Save(); } };
        var custom = Setting(T("自定义大小","Custom size","自訂大小"),Line(8,w,Text("×"),h));
        custom.IsVisible = S.WindowMode == 2;
        var size = Choice([T("默认","Default","預設"),T("全屏","Full screen","全螢幕"),T("自定义","Custom size","自訂")],
            S.WindowMode,i => { S.WindowMode = i; custom.IsVisible = i == 2; });
        var java = Field(ctx.JavaPath,T("自动选择 Java","Automatic Java selection","自動選擇 Java"));
        java.LostFocus += (_,_) => { S.JavaPath = java.Text?.Trim() ?? ""; ctx.Save(); };
        var installed = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
        void SetJava(string path) { java.Text = S.JavaPath = path; ctx.Save(); }
        installed.SelectionChanged += (_,_) => { if (installed.SelectedItem is string path) SetJava(path); };
        int javaVersion = 21;
        int[] versions = [8,16,17,21,25];
        var releases = Choice(versions.Select(v => "Java " + v).ToArray(),3,i => javaVersion = versions[i]);
        var memory = Number(S.MemoryMb,512,1048576,256);
        var slider = new Slider { Minimum = 512, Maximum = Math.Max(S.MemoryMb, Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576,4096,1048576)),
            Value = S.MemoryMb, TickFrequency = 256, IsSnapToTickEnabled = true };
        slider.ValueChanged += (_,_) => memory.Value = (decimal)slider.Value;
        memory.ValueChanged += (_,_) =>
        {
            if (memory.Value == null) return;
            S.MemoryMb = (int)memory.Value;
            slider.Maximum = Math.Max(slider.Maximum,S.MemoryMb);
            slider.Value = S.MemoryMb;
            ctx.Save();
        };
        var vm = Field(S.Jvm);
        vm.LostFocus += (_,_) => { S.Jvm = vm.Text ?? ""; ctx.Save(); };
        var args = Field(S.Arguments);
        args.LostFocus += (_,_) => { S.Arguments = args.Text ?? ""; ctx.Save(); };
        return Scroll(
            Options(T("启动选项","Launch options","啟動選項"),
                Setting(T("默认版本隔离","Version isolation","預設版本隔離"),isolation),
                Setting(T("启动器可见性","Launcher visibility","啟動器可見性"),visibility),
                Setting(T("窗口大小","Window size","視窗大小"),size),custom),
            Options(T("内存分配","Memory allocation","記憶體分配"),
                Setting(T("自定义","Custom","自訂"),Line(8,memory,Text("MiB"))),slider),
            Fold(T("离线皮肤","Offline skin","離線皮膚"),
                Row(ActionButton(T("打开皮肤衣柜","Open wardrobe","開啟皮膚衣櫃"),OpenWardrobe),
                Click(T("恢复默认皮肤","Use default skin","恢復預設皮膚"),() => ctx.OfflineSkinPath = ""))),
            Fold(T("高级选项","Advanced options","進階選項"),
                Setting(T("Java 虚拟机参数","JVM arguments","Java 虛擬機參數"),vm),
                Setting(T("游戏参数","Game arguments","遊戲參數"),args),
                Setting(T("Java 列表","Java runtimes","Java 清單"),java),
                Row(Click(T("自动选择","Automatic","自動選擇"),() => SetJava("")),
                    ActionButton(T("手动导入","Import Java","手動匯入"),async () => SetJava(await ctx.ChooseFileAsync() ?? S.JavaPath)),
                    ActionButton(T("搜索 Java","Scan for Java","搜尋 Java"),async () =>
                    {
                        var found = await Task.Run(() => GameEngine.JavaCandidates().Distinct().ToArray());
                        installed.ItemsSource = found;
                        installed.IsVisible = found.Length > 0;
                        Report("Java · " + found.Length);
                    })),installed,
                Row(releases,ActionButton(T("下载 Java","Download Java","下載 Java"),() => Run(async ct =>
                    SetJava(await Game.EnsureJavaAsync(javaVersion,new Progress<string>(ctx.Status),ct)))))));
    }
    Control LanguageSettings()
    {
        string[] languages = ["","zh-CN","zh-TW","en-US"];
        var language = Choice([T("跟随系统语言","System language","跟隨系統語言"),"简体中文","繁體中文","English"],
            Array.IndexOf(languages,S.Language),i => { S.Language = languages[i]; ReloadSetup(); });
        var locales = new[] { "" }.Concat(CultureInfo.GetCultures(CultureTypes.SpecificCultures).Select(c => c.Name))
            .Append(S.Region).Distinct().ToArray();
        var region = Choice(locales.Select(x => x == "" ? T("跟随系统区域格式","System regional format","跟隨系統區域格式") :
            CultureInfo.GetCultureInfo(x).DisplayName + " (" + x + ")").ToArray(),Array.IndexOf(locales,S.Region),
            i => { S.Region = locales[i]; ReloadSetup(); });
        return Scroll(Options(T("语言","Language","語言"),Setting(T("界面语言","Display language","介面語言"),language),
            Setting(T("区域格式","Regional format","區域格式"),region)));
    }
    Control LinkSettings()
    {
        var name = Field(S.LinkPlayerName,T("可选","Optional","選填"));
        name.LostFocus += (_,_) => { S.LinkPlayerName = name.Text?.Trim() ?? ""; ctx.Save(); cached.Remove("rooms"); };
        return Scroll(Options(T("联机","Multiplayer","連線"),Setting(T("联机昵称","Nickname","連線暱稱"),name),
            Row(ActionButton(T("联机任务","Multiplayer tasks","連線工作"),() =>
            { ShowDetail(T("联机任务","Multiplayer tasks","連線工作"),network.Tasks()); return Task.CompletedTask; }))));
    }
    Control Appearance()
    {
        var theme = Choice([T("星空蓝","Star blue","星空藍"),T("原版蓝","Original blue","原版藍")],S.Theme == 0 ? 1 : 0,
            i => { S.Theme = i == 1 ? 0 : 42; ReloadSetup(); });
        var font = Field(S.Font,T("系统字体","System font","系統字型"));
        var motdFont = Field(S.MotdFont,T("系统字体","System font","系統字型"));
        var background = Field(S.Background);
        background.IsReadOnly = true;
        var animations = Check(T("导航动画","Navigation animation","導覽動畫"),S.Animations);
        var compact = Check(T("紧凑导航","Compact navigation","精簡導覽"),S.Compact);
        var rooms = Check(T("联机","Multiplayer","連線"),S.HideRooms);
        var servers = Check(T("服务器","Servers","伺服器"),S.HideServers);
        void SaveAppearance()
        {
            S.Font = font.Text?.Trim() ?? ""; S.MotdFont = motdFont.Text?.Trim() ?? "";
            S.Background = background.Text ?? "";
            S.Animations = animations.IsChecked == true; S.Compact = compact.IsChecked == true;
            S.HideRooms = rooms.IsChecked == true; S.HideServers = servers.IsChecked == true;
            ctx.Save(); ReloadSetup();
        }
        foreach (var check in new[]{animations,compact,rooms,servers}) check.Click += (_,_) => SaveAppearance();
        return Scroll(Options(T("基础","General","基礎"),Setting(T("主题","Theme","主題"),theme),
                Setting(T("启动器字体","Launcher font","啟動器字型"),font),Setting(T("MOTD 字体","MOTD font","MOTD 字型"),motdFont),
                Row(Click(T("应用字体","Apply fonts","套用字型"),SaveAppearance),
                    Click(T("恢复默认字体","Reset fonts","還原預設字型"),() => { font.Text = motdFont.Text = ""; SaveAppearance(); }),
                    Click(T("获取 PCL 快照版","PCL Snapshot","取得 PCL 快照版"),() => ctx.Open("https://meloong.com/afd/a/LTCat")))),
            Fold(T("背景图片","Background image","背景圖片"),background,
                Row(ActionButton(T("选择背景","Choose image","選擇背景"),async () =>
                {
                    if (await ctx.ChooseFileAsync() is string path) { background.Text = path; SaveAppearance(); }
                }),Click(T("清除背景","Clear","清除背景"),() => { background.Text = ""; SaveAppearance(); }))),
            Fold(T("背景音乐","Background music","背景音樂"),Click(T("管理本地音乐","Local music","管理本機音樂"),
                () => ShowDetail(T("背景音乐","Background music","背景音樂"),playlist.Panel()))),
            Fold(T("标题栏","Title bar","標題列"),Row(animations,compact)),
            Fold(T("功能隐藏","Hide features","功能隱藏"),Row(rooms,servers)));
    }
    Control SystemSettings()
    {
        var curse = Field("","CurseForge API");
        var builder = Field("",T("构筑者 API","Builder API","構築者 API"));
        curse.PasswordChar = builder.PasswordChar = '●';
        return Scroll(Options(T("启动器","Launcher","啟動器"),Row(
                Click(T("任务记录","Activity","工作記錄"),() => ShowDetail(T("任务记录","Activity","工作記錄"),Activity())),
                Click(T("账号管理","Accounts","帳號管理"),() => ShowDetail(T("账号管理","Accounts","帳號管理"),AccountPage())))),
            Fold(T("资源来源","Resource providers","資源來源"),curse,builder,
                Text(T("留空保留已有配置。","Leave blank to keep existing settings.","留空以保留現有設定。")),
                ActionButton(T("保存","Save","儲存"),async () =>
                {
                    await ctx.StoreSourceAsync(false,curse.Text?.Trim() ?? "");
                    await ctx.StoreSourceAsync(true,builder.Text?.Trim() ?? "");
                    curse.Text = builder.Text = "";
                    Report(T("已保存","Saved","已儲存"));
                })));
    }
}
