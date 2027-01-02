using JimmCL.Desktop;
using JimmCL.Desktop.Media;

internal static class LegacyMediaChecks
{
    public static void Run(Action<bool,string> require)
    {
        var sandbox = Directory.CreateTempSubdirectory("jimmcl-media-");
        try
        {
            var program = sandbox.CreateSubdirectory("Portable").FullName;
            var data = sandbox.CreateSubdirectory("AppData/JimmCL/Desktop").FullName;
            var old = Directory.CreateDirectory(Path.Combine(program,"JimmCL")).FullName;
            require(MainWindow.PicturesFolder(data,program) == Path.Combine(old,"Pictures") &&
                MainWindow.PicturesFolder(data,null) == Path.Combine(data,"Pictures"),
                "wallpapers belong beside the launcher or to the isolated test folder, never the extraction cache");
            string Make(string relative)
            {
                var file = Path.GetFullPath(Path.Combine(old,relative));
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file,"example");
                return file;
            }
            var image = Make("Pictures/海边/海边.png");
            var track = Make("Musics/album/demo.ogg");
            Make("Musics/album/notes.txt");
            Make("Help/My Guide.json");
            Make("Custom.xaml");
            Make("hints.txt");
            Make("Logo.png");
            Make("CustomSkin.png");
            string Resolve(string name) => LegacyDirectories.Resolve(data,name,program);
            var settings = new DesktopSettings();
            LegacyDirectories.ApplyPresentation(settings,data,program,new Dictionary<string,string>
            {
                ["UiLogoType"]="3",["UiCustomType"]="1",["UiPresentationLanguage"]="zh-TW",
                ["LaunchSkinType"]="4",["UiGlobalFont"]="Microsoft YaHei UI",["UiMotdFont"]="file:///untrusted"
            });
            require(settings.LogoMode == 3 && settings.LogoImage == Resolve("Logo.png") &&
                settings.HomeMode == 1 && settings.Background == image && settings.OfflineSkinPath == Resolve("CustomSkin.png"),
                "portable images and local home selection");
            require(settings.Language == "zh-TW" && settings.Font == "Microsoft YaHei UI" && settings.MotdFont == "",
                "allowlisted presentation settings");
            require(LocalPlaylist.Discover(Resolve("Musics")).SequenceEqual([track]) &&
                File.Exists(Path.Combine(Resolve("Help"),"My Guide.json")), "nested music or help ignored");
            var preferred = Path.Combine(data,"hints.txt");
            File.WriteAllText(preferred,"current");
            require(Resolve("hints.txt") == preferred && File.ReadAllText(Path.Combine(old,"hints.txt")) == "example",
                "desktop files take priority without changing portable content");
            require(LegacyDirectories.Resolve(data,"Musics",null) == Path.Combine(data,"Musics"),
                "isolated context consulted adjacent files");
        }
        finally { sandbox.Delete(true); }
    }
}
