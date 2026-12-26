using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;

// The SDK's framework-dependent WinExe supplies the standard .NET install
// dialog before Main. Only JimmCL and its private dependencies are archived.
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var desktop = LoadDesktop();
            return (int)desktop.EntryPoint!.Invoke(null,[args])!;
        }
        catch (Exception ex)
        {
            MessageBox(IntPtr.Zero, ex.GetBaseException().Message, "JimmCL", 0x10);
            return 1;
        }
    }

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int MessageBox(IntPtr owner, string text, string caption, uint options);

    internal static Assembly LoadDesktop()
    {
        var host = typeof(Program).Assembly;
        using var stream = host.GetManifestResourceStream("JimmCL.Desktop.zip")
            ?? throw new InvalidDataException("Missing JimmCL desktop files.");
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var root = Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
        if (string.IsNullOrEmpty(root) || !Path.IsPathFullyQualified(root))
            root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var cache = Path.Combine(root,"JimmCL","DesktopBundles",host.ManifestModule.ModuleVersionId.ToString("N"));
        var folder = Prepare(zip,cache);
        // Keep the real EXE as ProcessPath, including after a rename. The same
        // desktop assembly, entry point and relative content paths run in-process.
        AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", folder + Path.DirectorySeparatorChar);
        string entry = Path.Combine(folder,"JimmCL.dll");
        var resolver = new AssemblyDependencyResolver(entry);
        var context = AssemblyLoadContext.Default;
        context.Resolving += (loader, name) => resolver.ResolveAssemblyToPath(name) is { } path
            ? loader.LoadFromAssemblyPath(path) : null;
        context.ResolvingUnmanagedDll += (_, name) => resolver.ResolveUnmanagedDllToPath(name) is { } path
            ? NativeLibrary.Load(path) : IntPtr.Zero;
        var desktop = context.LoadFromAssemblyPath(entry);
        Assembly.SetEntryAssembly(desktop);
        return desktop;
    }

    static string Prepare(ZipArchive zip,string cache)
    {
        // A warm launch verifies the cached files against the embedded archive.
        // Never load adjacent DLLs or mix two builds, even after an interrupted copy.
        bool Matches(string folder)
        {
            if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                return false;
            // A stray executable or a junction in a subdirectory must not
            // participate in assembly or native-library resolution.
            var pending = new Stack<string>();
            pending.Push(folder);
            int count = 0;
            while (pending.TryPop(out var current))
            {
                foreach (var child in new DirectoryInfo(current).EnumerateFileSystemInfos())
                {
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                    if (child is DirectoryInfo) pending.Push(child.FullName);
                    else if (++count > zip.Entries.Count) return false;
                }
            }
            if (count != zip.Entries.Count) return false;
            foreach (var entry in zip.Entries)
            {
                var file = new FileInfo(Path.Combine(folder,entry.FullName));
                if (!file.Exists || file.Length != entry.Length || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                    return false;
                using var input = file.OpenRead();
                if (Convert.ToHexString(SHA256.HashData(input)) != entry.Comment) return false;
            }
            return true;
        }

        if (Matches(cache)) return cache;
        string stage = cache + "." + Guid.NewGuid().ToString("N");
        try
        {
            zip.ExtractToDirectory(stage);
            if (!Matches(stage)) throw new InvalidDataException("Incomplete JimmCL installation.");
            if (Directory.Exists(cache))
            {
                if (Matches(cache)) return cache;
                Directory.Move(cache, cache + ".incomplete-" + Guid.NewGuid().ToString("N"));
            }
            try { Directory.Move(stage,cache); }
            catch (IOException) when (Matches(cache)) { } // Concurrent first launch.
            return cache;
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage,recursive:true);
        }
    }
}
