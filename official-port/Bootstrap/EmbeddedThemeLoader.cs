using System;
using System.IO;
using System.Reflection;

namespace ThemePort
{
    // This type is copied into the launcher itself; it has no external dependencies.
    internal static class EmbeddedThemeLoader
    {
        private static Assembly cached;

        internal static void Register()
        {
            AppDomain.CurrentDomain.AssemblyResolve += new ResolveEventHandler(Resolve);
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            Assembly owner = typeof(EmbeddedThemeLoader).Assembly;
            var requested = new AssemblyName(args.Name);
            // An in-memory theme assembly must bind back to the already loaded
            // launcher, even when that EXE was renamed or loaded from another path.
            if (string.Equals(requested.FullName, owner.FullName, StringComparison.OrdinalIgnoreCase))
                return owner;
            if (!string.Equals(requested.Name, "PCL.ThemePort.Embedded.Runtime", StringComparison.Ordinal))
                return null;
            lock (typeof(EmbeddedThemeLoader))
            {
                if (cached != null) return cached;
                using (Stream input = owner.GetManifestResourceStream("PCL.ThemePort.Runtime.dll"))
                {
                    if (input == null) throw new FileNotFoundException("The embedded PCL theme module is missing.");
                    byte[] data = new byte[checked((int)input.Length)];
                    int offset = 0;
                    while (offset < data.Length)
                    {
                        int read = input.Read(data, offset, data.Length - offset);
                        if (read == 0) throw new EndOfStreamException("The embedded PCL theme module is incomplete.");
                        offset += read;
                    }
                    cached = Assembly.Load(data);
                    return cached;
                }
            }
        }
    }
}
