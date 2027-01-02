namespace JimmCL.Desktop.Game;

internal sealed record CrashFinding(string Title, string Cause, string Advice, string Evidence, bool Specific);

// Classify the current run only. Do not copy log lines, paths, arbitrary names,
// JVM arguments or exception messages into the user-facing report.
internal static class CrashAnalysis
{
    // More specific causes take precedence over outer exceptions and exit codes.
    private enum Reason
    {
        Unknown, Native, ModSet, MissingClass, BinaryMismatch, Mixin, Libraries, Graphics, Driver,
        ModVersion, MissingMod, Conflict, Duplicate, JavaAccess, JavaVersion, Arguments, Heap, SystemMemory, Disk
    }

    internal static CrashFinding Analyze(string log, int exitCode, string language)
    {
        var reason = Reason.Unknown;
        string evidence = "", java = "", dependency = "";
        bool driverFrame = false;
        void Found(Reason kind, string marker)
        {
            if (kind <= reason) return;
            reason = kind;
            evidence = marker;
        }
        // A generic launcher code (including 1, -1 or 137) is insufficient to
        // identify a mod, a driver, or a memory problem.
        switch (unchecked((uint)exitCode))
        {
            case 0xC0000005: Found(Reason.Native, "0xC0000005"); break;
            case 0xC0000409: Found(Reason.Native, "0xC0000409"); break;
            case 0xC0000017: Found(Reason.SystemMemory, "0xC0000017"); break;
            case 0xC0000135: Found(Reason.Libraries, "0xC0000135"); break;
        }

        foreach (var line in log.AsSpan().EnumerateLines())
        {
            var text = line.TrimStart();
            if (text.IsEmpty || Informational(text)) continue;

            if (text.Has("No space left on device") || text.Has("not enough space on the disk") ||
                text.Has("Disk quota exceeded") || text.Has("磁盘空间不足") || text.Has("磁碟空間不足") ||
                text.Has("设备上没有空间") || text.Has("裝置上沒有空間"))
                Found(Reason.Disk, "Disk full");
            if (text.Has("Could not reserve enough space for") || text.Has("insufficient memory for the Java Runtime") ||
                text.Has("system is out of physical RAM") || text.Has("paging file is too small") ||
                text.Has("页面文件太小") || text.Has("分頁檔太小") || text.Has("cannot allocate memory") ||
                text.Has("Native memory allocation") && text.Has("failed") || text.Has("unable to create new native thread"))
                Found(Reason.SystemMemory, "JVM memory allocation failed");
            if (text.Has("OutOfMemoryError") || text.Has("Java heap space") || text.Has("GC overhead limit exceeded"))
                Found(Reason.Heap, "OutOfMemoryError");
            if (text.Has("Unrecognized VM option") || text.Has("Unrecognized option:") ||
                text.Has("Invalid maximum heap size") || text.Has("Invalid initial heap size") ||
                text.Has("Initial heap size set to a larger value") || text.Has("Improperly specified VM option"))
                Found(Reason.Arguments, "Invalid JVM option");

            if (text.Has("UnsupportedClassVersionError") || text.Has("Unsupported major.minor version") ||
                text.Has("compiled by a more recent version of the Java Runtime") ||
                text.Has("Unsupported class file major version") || text.Has("requires Java") &&
                (text.Has("or later") || text.Has("currently") || text.Has("but ")))
            {
                Found(Reason.JavaVersion, text.Has("UnsupportedClassVersionError") ? "UnsupportedClassVersionError" : "Java class version");
                if (java.Length == 0) java = JavaRequirement(text);
            }
            if (text.Has("InaccessibleObjectException") && text.Has("does not \"opens") ||
                text.Has("ClassCastException") && text.Has("AppClassLoader") && text.Has("URLClassLoader"))
                Found(Reason.JavaAccess, "Java module access");

            if (text.Has("Incompatible mods found!") || text.Has("Incompatible mod set!") || text.Has("ModResolutionException"))
                Found(Reason.ModSet, "Mod resolution");
            if (text.Has("NoClassDefFoundError") && !text.Has("Could not initialize class"))
                Found(Reason.MissingClass, "NoClassDefFoundError");
            if (text.Has("NoSuchMethodError") || text.Has("NoSuchFieldError") || text.Has("AbstractMethodError"))
                Found(Reason.BinaryMismatch, "Java linkage error");
            if (text.Has("MixinApplyError") || text.Has("MixinTransformerError") || text.Has("InvalidMixinException") ||
                text.Has("InvalidInjectionException") || text.Has("Critical injection failure") ||
                text.Has("Mixin apply for mod") && text.Has("failed"))
                Found(Reason.Mixin, "Mixin injection");
            if (text.Has("DuplicateModsFoundException") || text.Has("Found a duplicate mod") ||
                text.Has("Found duplicate mods") || text.Has("Duplicate mod ID"))
                Found(Reason.Duplicate, "Duplicate mod ID");
            if (text.Has("Found conflicting mods") || text.Has("Mod ") && (text.Has("is incompatible with") ||
                text.Has(" conflicts with ") || text.Has(" breaks ") && text.Has(" is present")))
                Found(Reason.Conflict, "Conflicting mods");

            bool requires = text.Has(" requires ") || text.Has("Could not find required mod");
            bool missing = requires && (text.Has("which is missing") || text.Has("not installed") ||
                text.Has("Could not find required mod")) || text.Has("Currently,") && text.Has("is not installed") ||
                text.Has("MissingModsException") || text.Has("Actual version: '[MISSING]'");
            bool mismatch = text.Has("Missing or unsupported mandatory dependencies") ||
                requires && (text.Has("wrong version") || text.Has("is present instead") || text.Has("but only") ||
                             text.Has("requires minecraft") || text.Has("requires version") && text.Has(" or above")) ||
                text.Has("Expected range:") && text.Has("Actual version:");
            if (missing || mismatch)
            {
                if (text.Has("of 'OpenJDK") || text.Has("of 'Java'") || text.Has("of 'Java Runtime'") || text.Has(" (java) "))
                    Found(Reason.JavaVersion, "Java version");
                else
                {
                    var kind = missing ? Reason.MissingMod : Reason.ModVersion;
                    if (kind > reason) dependency = "";
                    Found(kind, missing ? "Missing required mod" : "Mod dependency version");
                    if (kind == reason && dependency.Length == 0) dependency = KnownDependency(text);
                }
            }
            if (text.Has("UnsatisfiedLinkError") || text.Has("no lwjgl in java.library.path") ||
                text.Has("Failed to locate library:") && text.Has("lwjgl"))
                Found(Reason.Libraries, "Native library loading");
            if (text.Has("GLFW error 65542") || text.Has("GLFW error 65543") ||
                text.Has("driver does not appear to support OpenGL") || text.Has("Pixel format not accelerated") ||
                text.Has("GLX: Failed to create context") || text.Has("Couldn't set pixel format") ||
                text.Has("Failed to create OpenGL context") || text.Has("GLFW error 65544") && text.Has("display"))
                Found(Reason.Graphics, "GLFW / OpenGL");
            if (text.Has("EXCEPTION_ACCESS_VIOLATION") || text.Has("SIGSEGV") || text.Has("SIGBUS") ||
                text.Has("A fatal error has been detected by the Java Runtime Environment"))
                Found(Reason.Native, "JVM native crash");
            if (text.StartsWith("# C", StringComparison.Ordinal) && (text.Has("[nvoglv") ||
                text.Has("[atio") || text.Has("[ig9icd") || text.Has("[igxelpicd") || text.Has("[ig7icd")))
                driverFrame = true;
        }
        if (driverFrame && reason == Reason.Native) Found(Reason.Driver, "OpenGL driver frame");

        string T(string cn, string en, string tw) => language switch { "en-US" or "en" => en, "zh-TW" or "zh-Hant" => tw, _ => cn };
        CrashFinding Result(string title, string cause, string advice, string detail = "") =>
            new(title, cause, advice, detail.Length == 0 ? evidence : evidence + " · " + detail, reason != Reason.Unknown);
        return reason switch
        {
            Reason.Disk => Result(T("磁盘空间不足", "Disk full", "磁碟空間不足"),
                T("系统无法再写入游戏文件。", "The system could not write more game data.", "系統無法再寫入遊戲檔案。"),
                T("检查游戏目录和系统临时目录所在磁盘的可用空间及配额。", "Check free space and quotas on the game and temporary drives.",
                    "檢查遊戲目錄和系統暫存目錄所在磁碟的可用空間及配額。")),
            Reason.SystemMemory => Result(T("系统可用内存不足", "System memory allocation failed", "系統可用記憶體不足"),
                T("Java 无法从系统获得所需内存或线程。", "Java could not reserve memory or create a native thread.", "Java 無法從系統取得所需記憶體或執行緒。"),
                T("关闭占用内存较多的程序。若分配过高，请降低游戏内存上限，并检查虚拟内存。", "Close memory-heavy apps. Reduce an excessive heap limit and check virtual memory.",
                    "關閉佔用記憶體較多的程式。若分配過高，請降低遊戲記憶體上限，並檢查虛擬記憶體。")),
            Reason.Heap => Result(T("Java 内存耗尽", "Java ran out of memory", "Java 記憶體耗盡"),
                T("分给游戏的内存已经用完了。", "The game exhausted the memory available to Java.", "遊戲執行時耗盡了 Java 可用的記憶體。"),
                T("先降低视距或停用高清资源包。如果电脑还有空闲内存，可以在启动设置里给游戏多分一点。", "If RAM is available, raise the heap limit modestly. Try a shorter render distance or lighter packs.",
                    "若系統仍有餘裕，可適度增加遊戲記憶體。也可以降低視距，停用高解析度資源包。")),
            Reason.Arguments => Result(T("Java 参数无效", "Invalid Java options", "Java 參數無效"),
                T("Java 拒绝了启动参数或内存设置。", "Java rejected a startup option or heap setting.", "Java 拒絕了啟動參數或記憶體設定。"),
                T("检查实例和全局 JVM 参数，尝试恢复默认内存设置。", "Check instance and global JVM options. Try the default memory settings.",
                    "檢查實例和全域 JVM 參數，嘗試還原預設記憶體設定。")),
            Reason.JavaVersion or Reason.JavaAccess => Result(T("Java 版本不兼容", "Incompatible Java version", "Java 版本不相容"),
                T("当前 Java、加载器或 Mod 无法兼容相应的类文件或模块。", "The runtime, loader or a mod cannot use the required Java class or module.",
                    "目前的 Java、載入器或 Mod 無法相容對應的類別檔或模組。"),
                T("在实例设置中核对 Java 版本，同时检查游戏、加载器与 Mod 的版本要求。", "Check Java in instance settings against the requirements of the game, loader and mods.",
                    "在實例設定中核對 Java 版本，同時檢查遊戲、載入器與 Mod 的版本需求。"), java),
            Reason.Duplicate => Result(T("重复安装了 Mod", "Duplicate mods", "重複安裝了 Mod"),
                T("加载器发现多个文件声明了相同的 Mod ID。", "Several files declare the same mod ID.", "載入器發現多個檔案宣告了相同的 Mod ID。"),
                T("在 Mod 管理中检查重复项，只启用一个兼容版本。", "In Mod management, keep only one compatible version enabled.", "在 Mod 管理中檢查重複項目，只啟用一個相容版本。")),
            Reason.MissingMod => Result(T("缺少前置 Mod", "Missing required mod", "缺少前置 Mod"),
                dependency.Length > 0 ? T($"加载器找不到 {dependency}。", $"The loader could not find {dependency}.", $"載入器找不到 {dependency}。")
                    : T("加载器找不到必需的依赖项。", "The loader could not find a required dependency.", "載入器找不到必要的相依項目。"),
                T("检查已禁用的前置，或安装与当前 Minecraft 和加载器匹配的版本。", "Check disabled dependencies or install a version for this Minecraft release and loader.",
                    "檢查已停用的前置，或安裝與目前 Minecraft 和載入器相符的版本。"), dependency),
            Reason.ModVersion or Reason.ModSet => Result(T("Mod 依赖或版本不匹配", "Incompatible mod requirements", "Mod 相依項目或版本不符"),
                T("加载器无法满足这组 Mod 的要求。", "The loader could not resolve this combination of mods.", "載入器無法滿足這組 Mod 的需求。"),
                T("核对 Minecraft、加载器和前置 Mod 的版本范围，再检查最近修改的 Mod。", "Check Minecraft, loader and dependency version ranges, then review recent mod changes.",
                    "核對 Minecraft、載入器和前置 Mod 的版本範圍，再檢查最近修改的 Mod。"), dependency),
            Reason.Conflict or Reason.Mixin or Reason.BinaryMismatch => Result(T("可能存在 Mod 冲突", "Possible mod conflict", "可能存在 Mod 衝突"),
                reason == Reason.Mixin
                    ? T("Mixin 修改游戏代码时失败。", "A Mixin failed to apply to the game.", "Mixin 修改遊戲程式碼時失敗。")
                    : T("组件之间存在不兼容的声明或接口。", "Components declared conflicting requirements or used incompatible APIs.", "元件之間存在不相容的宣告或介面。"),
                T("先停用最近添加或更新的 Mod，确认能正常启动后再逐一启用。", "Disable recently added or updated mods, then re-enable them one at a time.",
                    "先停用最近新增或更新的 Mod，確認能正常啟動後再逐一啟用。")),
            Reason.MissingClass => Result(T("找不到所需的类", "Required class unavailable", "找不到所需的類別"),
                T("组件可能缺失，或加载了错误的版本。", "A component may be missing or the wrong version.", "元件可能缺失，或載入了錯誤的版本。"),
                T("检查前置 Mod、加载器版本和游戏文件完整性。", "Check dependencies, loader versions and game files.", "檢查前置 Mod、載入器版本和遊戲檔案完整性。")),
            Reason.Graphics or Reason.Driver => Result(T("显卡或图形环境异常", "Graphics initialization or driver failure", "顯示卡或圖形環境異常"),
                reason == Reason.Driver
                    ? T("Java 在图形驱动中发生原生崩溃。", "The JVM reported a native crash in a graphics driver.", "Java 在圖形驅動程式中發生原生崩潰。")
                    : T("游戏无法初始化所需的图形环境。", "The game could not initialize its graphics context.", "遊戲無法初始化所需的圖形環境。"),
                T("核对显卡驱动和 OpenGL 支持，使用本机图形环境并暂时停用光影。", "Check the driver and OpenGL support. Try a local display with shaders disabled.",
                    "核對顯示卡驅動程式和 OpenGL 支援，使用本機圖形環境並暫時停用光影。")),
            Reason.Libraries => Result(T("原生库加载失败", "Native library failed to load", "原生函式庫載入失敗"),
                T("Java 无法载入所需的平台组件。", "Java could not load a platform-specific component.", "Java 無法載入所需的平台元件。"),
                T("检查 Java 与系统架构是否匹配，并尝试补全游戏文件。", "Check the Java and system architectures, then repair missing game files.",
                    "檢查 Java 與系統架構是否相符，並嘗試補齊遊戲檔案。")),
            Reason.Native => Result(T("Java 进程发生原生崩溃", "Native process crash", "Java 處理程序發生原生崩潰"),
                T("系统或虚拟机报告了底层异常，尚不能确定具体组件。", "The process failed in native code. The component responsible is uncertain.",
                    "系統或虛擬機器回報了底層異常，尚無法判斷具體元件。"),
                T("检查本次 JVM 崩溃报告中的故障帧，并核对 Java 和驱动版本。", "Review the problematic frame in this run’s JVM crash report and check Java and driver versions.",
                    "檢查本次 JVM 崩潰報告中的故障框架，並核對 Java 和驅動程式版本。")),
            _ => Result(T("暂未确定崩溃原因", "Cause undetermined", "暫未確定崩潰原因"),
                T("本次退出没有足够明确的错误特征。", "There is not enough evidence to identify the cause.", "本次結束沒有足夠明確的錯誤特徵。"),
                T("查看本次游戏日志和崩溃报告，优先检查最后的异常以及最近的改动。", "Review the last exception in this run’s game log or crash report and check recent changes.",
                    "查看本次遊戲記錄和崩潰報告，優先檢查最後的例外狀況以及最近的變更。"))
        };
    }

    private static bool Has(this ReadOnlySpan<char> text, string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static bool Informational(ReadOnlySpan<char> line)
    {
        var prefix = line[..Math.Min(128, line.Length)];
        return prefix.Has("/WARN]") || prefix.Has("[WARN]") || prefix.Has("[WARNING]") || prefix.Has("/WARNING]") ||
            prefix.Has("/DEBUG]") || prefix.Has("[DEBUG]") || prefix.Has("/TRACE]") || prefix.Has("[TRACE]") ||
            (prefix.Has("/INFO]") || prefix.Has("[INFO]")) && !prefix.Has("[STDERR") ||
            prefix.StartsWith("WARNING:", StringComparison.OrdinalIgnoreCase) || prefix.StartsWith("WARN ", StringComparison.OrdinalIgnoreCase);
    }

    // Fixed labels only. A plausible-looking identifier from untrusted text
    // could also be a username, a token, or part of a private filesystem path.
    private static string KnownDependency(ReadOnlySpan<char> line)
    {
        int index = line.IndexOf(" requires ", StringComparison.OrdinalIgnoreCase);
        if (index >= 0) line = line[(index + 10)..];
        if (line.Has("fabric-api") || line.Has("Fabric API")) return "fabric-api";
        if (line.Has("fabricloader") || line.Has("Fabric Loader")) return "fabricloader";
        if (line.Has("neoforge")) return "neoforge";
        if (line.Has("minecraft")) return "minecraft";
        return "";
    }

    private static string JavaRequirement(ReadOnlySpan<char> line)
    {
        foreach (var marker in new[] { "class file version ", "class file major version ", "major.minor version " })
        {
            int start = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            var number = line[(start + marker.Length)..];
            if (number.Length < 2 || number.Length > 2 && char.IsAsciiDigit(number[2])) continue;
            return number[..2] switch
            {
                "52" => "Java 8", "55" => "Java 11", "60" => "Java 16", "61" => "Java 17",
                "65" => "Java 21", "69" => "Java 25", _ => ""
            };
        }
        return "";
    }
}
