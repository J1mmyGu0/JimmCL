using System.IO.Compression;
using System.Text;
using System.Text.Json;
using JimmCL.Desktop.ResourcesUi;
using SkiaSharp;

internal static class ModIconChecks
{
    private static byte[] Png(int size, SKColor color)
    {
        using var bitmap = new SKBitmap(size, size);
        bitmap.Erase(color);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    public static void Run(Action<bool, string> require) => Task.Run(async () =>
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-mod-icons-");
        try
        {
            void Jar(string name, params (string Path, byte[] Data)[] entries)
            {
                using var zip = ZipFile.Open(Path.Combine(root.FullName, name), ZipArchiveMode.Create);
                foreach (var (path, data) in entries)
                {
                    using var entry = zip.CreateEntry(path).Open();
                    entry.Write(data);
                }
            }
            static (string, byte[]) Fabric(object icon) => ("fabric.mod.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1, id = "demo", name = "Demo", version = "1.2", description = "Fixture",
                authors = new[] { "Alex" }, icon
            }));

            var blue = Png(192, SKColors.Blue);
            var red = Png(32, SKColors.Red);
            Jar("fabric.jar.disabled", Fabric("assets/demo/badge.png"), ("icon.png", red), ("assets/demo/badge.png", blue));
            var multiline = "{\n// \"comment\n\"id\":\"grass\", \"description\":\"First \\\"line\\\"\r\nNext\tline\"," +
                "/* \" */ \"icon\":\"assets/grass/logo.png\",}";
            Jar("multiline.jar", ("fabric.mod.json", Encoding.UTF8.GetBytes(multiline)), ("assets/grass/logo.png", blue));
            Jar("sizes.jar", Fabric(new Dictionary<int, string>
            {
                [48] = "small.png", [128] = "large.png", [80] = "medium.png"
            }), ("small.png", Png(48, SKColors.Red)), ("large.png", Png(128, SKColors.Red)),
                ("medium.png", Png(80, SKColors.Blue)));
            Jar("quilt.jar", ("quilt.mod.json", """{"quilt_loader":{"id":"quilt","metadata":{"icon":"q.png"}}}"""u8.ToArray()),
                ("q.png", blue));
            foreach (string loader in new[] { "forge", "neoforge" })
            {
                var manifest = loader == "forge" ? "META-INF/mods.toml" : "META-INF/neoforge.mods.toml";
                var text = $"[[mods]]\nmodId = '{loader}'\ndisplayName = 'Demo'\nlogoFile = \"brand.png\"";
                Jar(loader + ".jar", (manifest, Encoding.UTF8.GetBytes(text)), ("brand.png", blue));
            }
            Jar("legacy.jar", ("mcmod.info", """[{"modid":"legacy","logoFile":"logo_legacy.png"}]"""u8.ToArray()),
                ("logo_legacy.png", blue));
            Jar("plain.jar", ("icon.png", red));
            Jar("nested.jar", ("assets/nested/icon.png", blue));
            Jar("malformed.jar", Fabric(new Dictionary<int, int> { [64] = 42 }), ("assets/demo/icon.png", red));
            Jar("unsafe.jar", Fabric(new Dictionary<int, string>
            {
                [64] = "../escape.png", [80] = "/absolute.png", [96] = "https://example.invalid/logo.png"
            }), ("../escape.png", blue), ("/absolute.png", blue), ("https://example.invalid/logo.png", blue));
            Jar("missing.jar", Fabric("missing.png"), ("assets/other/texture.png", red));
            Jar("corrupt.jar", Fabric("broken.png"), ("broken.png", "invalid image"u8.ToArray()));
            File.WriteAllText(Path.Combine(root.FullName, "broken.jar"), "invalid archive");

            var mods = ResourceFiles.EnumerateMods(root.FullName, default).ToDictionary(m => m.Name);
            async Task CheckIcon(string file, string entry, SKColor color)
            {
                var mod = mods[file];
                require(mod.IconEntries.FirstOrDefault() == entry, $"{file} should prefer {entry}");
                var bytes = await mod.ReadIconAsync(default);
                require(bytes is [137, 80, 78, 71, 13, 10, 26, 10, ..], $"{file} missing PNG thumbnail");
                using var bitmap = SKBitmap.Decode(bytes!);
                require(bitmap is { Width: > 0 and <= 96, Height: > 0 and <= 96 } &&
                    bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2) == color, $"{file} wrong thumbnail size or image");
            }
            require(mods["fabric.jar.disabled"] is { Enabled: false, ActiveName: "fabric.jar", ModId: "demo",
                Title: "Demo", Version: "1.2", Description: "Fixture", Authors: "Alex" }, "disabled Fabric metadata");
            await CheckIcon("fabric.jar.disabled", "assets/demo/badge.png", SKColors.Blue);
            await CheckIcon("multiline.jar", "assets/grass/logo.png", SKColors.Blue);
            require(mods["multiline.jar"] is { ModId: "grass", Description: "First \"line\"\r\nNext\tline" },
                "preserve literal newlines, tabs and escaped quotes in Fabric descriptions");
            require(mods["sizes.jar"].IconEntries.Take(3).SequenceEqual(["medium.png", "large.png", "small.png"]),
                "Fabric should prefer the smallest size at least 64 pixels, then larger and finally smaller icons");
            await CheckIcon("sizes.jar", "medium.png", SKColors.Blue);
            await CheckIcon("quilt.jar", "q.png", SKColors.Blue);
            await CheckIcon("forge.jar", "brand.png", SKColors.Blue);
            await CheckIcon("neoforge.jar", "brand.png", SKColors.Blue);
            await CheckIcon("legacy.jar", "logo_legacy.png", SKColors.Blue);
            await CheckIcon("plain.jar", "icon.png", SKColors.Red);
            await CheckIcon("nested.jar", "assets/nested/icon.png", SKColors.Blue);
            await CheckIcon("malformed.jar", "assets/demo/icon.png", SKColors.Red);
            require(mods["malformed.jar"] is { ModId: "demo", Title: "Demo", Description: "Fixture", Version: "1.2" },
                "invalid icon descriptor damaged mod metadata");
            require(mods["unsafe.jar"].IconEntries.Length == 0, "unsafe icon paths accepted");
            foreach (var file in new[] { "unsafe.jar", "missing.jar", "corrupt.jar", "broken.jar" })
                require(await mods[file].ReadIconAsync(default) is null, $"{file} should have no thumbnail");
            require(mods["corrupt.jar"] is { Title: "Demo", Description: "Fixture", Version: "1.2" },
                "bad image damaged mod metadata");
            foreach (var file in root.GetFiles())
            {
                using var unlocked = file.Open(FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
        }
        finally { root.Delete(true); }
    }).GetAwaiter().GetResult();
}
