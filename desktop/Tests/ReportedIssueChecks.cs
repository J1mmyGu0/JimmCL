using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using JimmCL.Desktop;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.ResourcesUi;

internal static class ReportedIssueChecks
{
    internal static void Run(Action<bool,string> require)
    {
        var folder = Directory.CreateTempSubdirectory("jimmcl-lunar-path-");
        try
        {
            var exe = Path.Combine(folder.FullName, "Lunar Client.exe");
            File.WriteAllBytes(exe, []);
            require(LunarService.ResolveLauncherPath(folder.FullName, false) == exe,
                "Locate Lunar in a custom Windows folder");

            var bundle = Path.Combine(folder.FullName, "Lunar Client.app");
            var binaryFolder = Directory.CreateDirectory(Path.Combine(bundle, "Contents", "MacOS"));
            var binary = Path.Combine(binaryFolder.FullName, "LunarClientHost");
            File.WriteAllBytes(binary, []);
            File.WriteAllText(Path.Combine(bundle, "Contents", "Info.plist"),
                "<plist><dict><key>CFBundleExecutable</key><string>LunarClientHost</string></dict></plist>");
            require(LunarService.ResolveLauncherPath(bundle, true) == binary &&
                LunarService.ResolveLauncherPath(folder.FullName, true) == binary &&
                LunarService.ResolveLauncherPath(binaryFolder.FullName, false) == null,
                "Resolve the executable declared by the Mac bundle from either folder entry");
        }
        finally { folder.Delete(true); }

        string sha = new('a', 64);
        var projects = HorizonStore.ParseModCatalog($$$"""
            {"projects":[{"id":"demo","kind":"mod","name":"Demo","versions":[
                {"version":"1.0","game":"26.3","file":{"name":"demo.hmod","url":"https://example.invalid/demo","sha256":"{{{sha}}}","size":1}},
                {"version":"2.0","game":"26.4.2","file":{"name":"demo.hmod","url":"https://example.invalid/demo","sha256":"{{{sha}}}","size":1}},
                {"version":"2.1","file":{"name":"demo.hmod","url":"https://example.invalid/demo","sha256":"{{{sha}}}","size":1}}
            ]}]}
            """);
        require(projects.Single().Versions.Select(version => version.Game).SequenceEqual(["26.3", "26.4.2", ""]),
            "Keep newer Mod records and leave missing compatibility metadata unspecified");
        HorizonRelease[] releases =
        [
            new("future","Future","26.10","","","",0,false,false,"",true),
            new("duplicate","Duplicate","26.4.2","","","",0,false,false,"",true)
        ];
        require(HorizonPage.ModGameVersions(releases, projects).SequenceEqual(["26.10", "26.4.2", "26.3"]),
            "Version filters combine releases and Mods, remove duplicates and use numeric order");

        Image icon = DownloadStyle.Icon("Blocks/Grass");
        require(icon.Source is Bitmap { PixelSize: { Width: 64, Height: 64 } } &&
            icon.Width == 32 && icon.Height == 32 && icon.Stretch == Stretch.Uniform &&
            RenderOptions.GetBitmapInterpolationMode(icon) == BitmapInterpolationMode.HighQuality,
            "Version icons keep the full source bitmap, correct aspect ratio and filtered scaling");
    }
}
