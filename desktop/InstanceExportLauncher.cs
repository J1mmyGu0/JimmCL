using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop.ResourcesUi;

internal static class ExportLauncher
{
    // WindowsHost changes EntryAssembly and BaseDirectory to the extracted UI.
    // Only its own loaded single-file module identifies the original EXE, even after a rename.
    internal static bool Available => OperatingSystem.IsWindows() &&
        Assembly.GetEntryAssembly() == typeof(MainWindow).Assembly &&
        AppDomain.CurrentDomain.GetAssemblies().Any(a => !a.IsDynamic && a.GetName().Name == "JimmCL.WindowsHost" &&
            a.Location.Length == 0 && a.GetManifestResourceInfo("JimmCL.Desktop.zip") != null) &&
        Environment.ProcessPath is { } path && path.EndsWith(".exe", IgnoreCase) &&
        new FileInfo(path) is { Exists: true, LinkTarget: null, Length: > 1048576 };

    internal static FileStream OpenCurrent()
    {
        if (!Available) throw new InvalidOperationException("JimmCL.exe");
        return File.OpenRead(Environment.ProcessPath!);
    }

    internal static bool PrivateText(string text) => Regex.IsMatch(text,
        @"(?i)lastserver|password|passwd|token|account|session[_-]?id|secret|credential|api[\s_-]?key|authorization|bearer |webhook|cookie|private key|client[_-]?id|/users/|\\users\\|/home/|https?://[^\s/]+@");

    internal static async Task<bool> SafeContent(string path, PackSection section, long size, CancellationToken ct)
    {
        if (section is not (PackSection.ModSettings or PackSection.Jei or PackSection.Emi or PackSection.Patchouli
            or PackSection.Data or PackSection.Maps or PackSection.License or PackSection.Java)) return true;
        if (Path.GetExtension(path).ToLowerInvariant() is not (".ini" or ".cfg" or ".txt" or ".md" or ".json" or ".json5"
            or ".yaml" or ".yml" or ".conf" or ".js" or ".zs" or ".mcfunction" or ".toml" or ".properties")) return true;
        if (size > 4194304) return false;
        string text = await File.ReadAllTextAsync(path, ct);
        return !text.Contains('\0') && !PrivateText(text);
    }

    internal static async Task Wrap(string outer, Stream host, Stream pack, DesktopContext context, bool custom, CancellationToken ct)
    {
        using var archive = ZipFile.Open(outer, ZipArchiveMode.Create);
        async Task Add(string name, Stream source)
        {
            await using var output = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
            await source.CopyToAsync(output, ct);
        }
        await Add("JimmCL.exe", host);
        await Add("modpack.mrpack", pack);
        if (!custom) return;
        // Build a new settings document from presentation values only. Never copy a
        // profile, path, arbitrary homepage, OAuth cache, vault, or adjacent file.
        var settings = context.Settings;
        await using (var stream = archive.CreateEntry("JimmCL/Setup.ini").Open())
        await using (var writer = new StreamWriter(stream))
        {
            await writer.WriteLineAsync($"UiLauncherTheme:{(settings.Theme == 0 ? 0 : 42)}");
            await writer.WriteLineAsync($"UiLauncherLogo:{settings.ShowStartupLogo}");
            await writer.WriteLineAsync($"UiCustomType:{(settings.HomeMode == 3 ? 3 : 0)}");
            await writer.WriteLineAsync($"UiCustomPreset:{settings.HomePreset}");
            foreach (var (key, setting) in new (string Key, string Setting)[]
            {
                ("top-install","UiHiddenPageDownload"), ("top-rooms","UiHiddenPageLink"), ("top-settings","UiHiddenPageSetup"),
                ("top-help","UiHiddenPageOther"), ("settings","UiHiddenSetupLaunch"), ("link-settings","UiHiddenSetupLink"),
                ("appearance","UiHiddenSetupUi"), ("system","UiHiddenSetupSystem"), ("help","UiHiddenOtherHelp"),
                ("about","UiHiddenOtherAbout"), ("tools","UiHiddenOtherTest"), ("mail","UiLauncherEmail"),
                ("version","UiHiddenFunctionSelect"), ("mod-update","UiHiddenFunctionModUpdate"),
                ("hiding","UiHiddenFunctionHidden"), ("modify","UiHiddenFunctionInstanceModify")
            })
                if (settings.HiddenPages?.Contains(key) == true) await writer.WriteLineAsync($"{setting}:True");
        }
        foreach (var folder in new[] { "Pictures", "Musics" })
        {
            var root = new DirectoryInfo(Path.Combine(context.Data, folder));
            if (!root.Exists || !PackItem.Eligible(root)) continue;
            foreach (var file in root.EnumerateFiles().Where(PackItem.Eligible))
            {
                ct.ThrowIfCancellationRequested();
                bool allowed = folder == "Pictures" ? file.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" :
                    file.Extension.ToLowerInvariant() is ".ogg" or ".mp3" or ".wav" or ".flac";
                if (!allowed || file.Length > 256L * 1024 * 1024) continue;
                string key = folder + "/" + file.Name;
                await using var input = File.OpenRead(Resolve(context.Data, key));
                await Add("JimmCL/" + key, input);
            }
        }
    }
}
