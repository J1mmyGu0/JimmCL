namespace JimmCL.Desktop;

// Keep the portable .NET Framework content in place. WindowsHost extracts the
// Avalonia binaries to a cache, so paths must be relative to the actual EXE.
// Credentials, logs, executables and desktop settings always stay in Desktop.
internal static class LegacyDirectories
{
    internal static string Resolve(string data,string name) => Resolve(data,name,LocalState.ProgramFolder(data));

    internal static string Resolve(string data,string name,string? programFolder)
    {
        if (name is not ("Pictures" or "Musics" or "Help" or "skins" or "Servers" or ".horizionminecraft"
            or "Custom.xaml" or "hints.txt" or "Logo.png" or "CustomSkin.png"))
            throw new ArgumentException("Unknown JimmCL content location",nameof(name));
        string current = Path.Combine(data,name);
        if (programFolder == null || File.Exists(current)) return current;
        try
        {
            // A preview can create a Horizon download cache before installing
            // any instances. It must not mask a user's existing library.
            if (Directory.Exists(current) && Directory.EnumerateFileSystemEntries(current)
                .Any(path => name != ".horizionminecraft" || !Path.GetFileName(path).Equals("cache",StringComparison.OrdinalIgnoreCase)))
                return current;
            // The WPF Horizon directory was a sibling of JimmCL, not a child.
            if (name == ".horizionminecraft")
                return Usable(programFolder,name) ?? current;
            string? appData = Path.GetDirectoryName(data);
            if (name == "CustomSkin.png" && appData != null && Usable(appData,name) is { } skin) return skin;
            string portable = Path.Combine(programFolder,"JimmCL");
            return Usable(portable,name) ?? (appData == null ? null : Usable(appData,name)) ?? current;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return current; }
    }

    static string? Usable(string parent,string name)
    {
        if (!Directory.Exists(parent) || File.GetAttributes(parent).HasFlag(FileAttributes.ReparsePoint)) return null;
        var path = Path.Combine(parent,name);
        bool file = name is "Custom.xaml" or "hints.txt" or "Logo.png" or "CustomSkin.png";
        if (file ? !File.Exists(path) : !Directory.Exists(path)) return null;
        return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ? null : path;
    }

    internal static IEnumerable<string> Files(string root)
    {
        if (!Directory.Exists(root) || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)) return [];
        return Directory.EnumerateFiles(root,"*",new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 32, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden
        });
    }

    // Only called for a fresh desktop profile. Do not enable network home pages,
    // autoplay, commands or URLs from an older installation.
    internal static void ApplyPresentation(DesktopSettings settings,string data,string programFolder,
        IReadOnlyDictionary<string,string> preferences)
    {
        string? Get(string key) => preferences.GetValueOrDefault(key)?.Trim();
        string Content(string name) => Resolve(data,name,programFolder);
        if (Get("UiPresentationLanguage") is "zh-CN" or "zh-TW" or "en-US") settings.Language = Get("UiPresentationLanguage")!;
        if (Get("UiPresentationRegion") is "zh-CN" or "zh-TW" or "en-US" or "en-GB") settings.Region = Get("UiPresentationRegion")!;
        if (Get("UiLauncherTheme") is "0" or "42") settings.Theme = Get("UiLauncherTheme") == "0" ? 0 : 42;
        if (bool.TryParse(Get("UiLauncherLogo"),out var splash)) settings.ShowStartupLogo = splash;
        static bool Font(string name) => name.Length is > 0 and < 128 && name.IndexOfAny(['/', '\\', ':', '#']) < 0 &&
            !name.Any(char.IsControl);
        if (Get("UiGlobalFont") is { } font && Font(font)) settings.Font = font;
        if (Get("UiMotdFont") is { } motd && Font(motd)) settings.MotdFont = motd;
        if (Get("UiCustomType") == "1" && File.Exists(Content("Custom.xaml")))
        {
            settings.HomeMode = 1;
            settings.IncludeSavedHome();
        }
        if (Get("LaunchSkinType") == "4" && File.Exists(Content("CustomSkin.png")))
            settings.OfflineSkinPath = Content("CustomSkin.png");
        if (int.TryParse(Get("UiLogoType"),out int logo) && logo is >= 0 and <= 3)
        {
            if (logo == 3 && File.Exists(Content("Logo.png"))) settings.LogoImage = Content("Logo.png");
            if (logo == 2 && Get("UiLogoText") is { Length: > 0 and <= 128 } text) settings.LogoText = text;
            if (logo < 2 || settings.LogoImage.Length > 0 || settings.LogoText.Length > 0) settings.LogoMode = logo;
        }
        try
        {
            string? picture = Files(Content("Pictures")).FirstOrDefault(path =>
                Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp" &&
                new FileInfo(path).Length is > 0 and <= 67108864);
            if (picture != null) settings.Background = picture;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
