using JimmCL.Desktop.Game;

internal static class CrashAnalysisChecks
{
    internal static void Run(Action<bool, string> require)
    {
        CrashFinding Check(string log, string marker, int code = 1)
        {
            var result = CrashAnalysis.Analyze(log, code, "en-US");
            require(result.Specific && result.Evidence == marker && result.Title.Length > 0 &&
                result.Cause.Length > 0 && result.Advice.Length > 0, "crash diagnosis " + marker);
            foreach (string language in new[] { "zh-CN", "zh-TW" })
            {
                var localized = CrashAnalysis.Analyze(log, code, language);
                require(localized.Specific && localized.Evidence == result.Evidence && localized.Title != result.Title &&
                    localized.Cause != result.Cause && localized.Advice != result.Advice, "localized crash diagnosis " + marker);
            }
            return result;
        }

        var heap = Check("Caused by: java.lang.OutOfMemoryError: Java heap space", "OutOfMemoryError");
        var reserve = Check("Error occurred during initialization of VM\r\nCould not reserve enough space for 4194304KB object heap",
            "JVM memory allocation failed");
        require(heap.Advice != reserve.Advice, "heap exhaustion and allocation failure need different suggestions");
        Check("java.lang.OutOfMemoryError: unable to create new native thread", "JVM memory allocation failed");
        Check("# A fatal error has been detected by the Java Runtime Environment:\n# Native memory allocation (malloc) failed to allocate 1024 bytes",
            "JVM memory allocation failed");
        Check("Invalid maximum heap size: -XmxINVALID\nError: Could not create the Java Virtual Machine.", "Invalid JVM option");
        Check("java.lang.UnsupportedClassVersionError: example/Main (class file version 65.0), this version of the Java Runtime only recognizes class file versions up to 61.0",
            "UnsupportedClassVersionError · Java 21");
        Check("Caused by: java.lang.IllegalArgumentException: Unsupported class file major version 61", "Java class version · Java 17");
        Check("Caused by: java.lang.reflect.InaccessibleObjectException: module java.base does not \"opens java.lang\"",
            "Java module access");

        Check("Incompatible mods found!\n - Mod 'Fixture' (fixture) 1.0 requires any version of fabric-api, which is missing!",
            "Missing required mod · fabric-api");
        Check("Missing or unsupported mandatory dependencies:\n Mod ID: 'example', Requested by: 'other', Expected range: '[1,)', Actual version: '[MISSING]'",
            "Missing required mod");
        Check("Mod 'Fixture' (fixture) 1.0 requires version 1.21 of 'Minecraft' (minecraft), but only the wrong version is present: 1.20.1!",
            "Mod dependency version · minecraft");
        Check("Mod 'Fixture' (fixture) 1.0 requires version 21 or later of 'OpenJDK 64-Bit Server VM' (java), but only the wrong version is present!",
            "Java version");
        Check("Incompatible mod set!\nModResolutionException: Found conflicting mods: test conflicts with other", "Conflicting mods");
        Check("Found duplicate mods:\nMod ID: 'example'", "Duplicate mod ID");
        Check("org.spongepowered.asm.mixin.transformer.throwables.MixinApplyError: failed", "Mixin injection");
        Check("Caused by: java.lang.NoClassDefFoundError: example/api/Core", "NoClassDefFoundError");
        Check("Caused by: java.lang.NoSuchMethodError: example/api/Core", "Java linkage error");

        Check("GLFW error 65542: WGL: The driver does not appear to support OpenGL", "GLFW / OpenGL");
        Check("org.lwjgl.LWJGLException: Pixel format not accelerated", "GLFW / OpenGL");
        Check("java.lang.UnsatisfiedLinkError: Failed to locate library: lwjgl.dll", "Native library loading");
        Check("# SIGSEGV (0xb) at pc=0x000000\n# Problematic frame:\n# C  [libunknown.so+0x0]", "JVM native crash");
        Check("# EXCEPTION_ACCESS_VIOLATION\n# Problematic frame:\n# C  [nvoglv64.dll+0x01]", "OpenGL driver frame");
        Check("", "0xC0000005", unchecked((int)0xC0000005));
        Check("java.io.IOException: No space left on device", "Disk full");
        Check("[main/ERROR]: java.io.IOException: 磁盘空间不足。", "Disk full");

        foreach (var (log, code) in new[]
        {
            ("", 1), ("Process killed", 137), ("Unknown exception", -1), ("", 0),
            ("[10:34:18] [main/WARN]: Found duplicate mods\n[Render thread/INFO]: Java heap space = 4G", 1),
            ("[main/WARN] Mixin apply for mod optional failed\n[main/DEBUG] GLFW error 65542", 1),
            ("[main/WARN] Warnings were found!\n - Mod 'A' recommends any version of 'B', which is missing!", 1),
            ("[Render thread/WARN]: OpenGL Error: 1282\n[main/INFO]: Loaded mods\n# C  [nvoglv64.dll+0x01]", -1),
            ("java.lang.RuntimeException: Something happened\nCaused by: java.lang.NoClassDefFoundError: Could not initialize class Example", 1)
        })
        {
            var result = CrashAnalysis.Analyze(log, code, "zh-CN");
            require(!result.Specific && result.Evidence.Length == 0 && result.Advice.Length > 0,
                "normal warnings, generic exceptions or exit codes alone do not imply a specific cause");
        }
        Check("[main/WARN] Found duplicate mods\n[main/ERROR] java.lang.OutOfMemoryError: GC overhead limit exceeded", "OutOfMemoryError");
        const string hostile = """
            C:\Users\PrivateNickname\mods\PrivateJar.jar --accessToken private-token-value
            Mod 'PrivateNickname' (privateid) 2.0 requires version 1.0 of 'PrivateJar' (privatejar), which is missing!
            Authorization: Bearer PrivateBearer
            """;
        foreach (var language in new[] { "zh-CN", "zh-TW", "en-US" })
        {
            var finding = CrashAnalysis.Analyze(hostile, 1, language);
            require(finding.Specific && finding.Evidence == "Missing required mod" &&
                !finding.ToString().Contains("private", StringComparison.OrdinalIgnoreCase) &&
                !finding.ToString().Contains("Users") && !finding.ToString().Contains("accessToken"),
                "crash findings must not echo log paths, tokens, account names or arbitrary mod identifiers");
        }
    }
}
