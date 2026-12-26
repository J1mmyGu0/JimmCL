using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Clients;

// Reads Lunar's local profiles.db through the platform SQLite runtime. The
// database schema matches the original LunarIntegration.vb query; no sqlite
// package or bundled native binary is required.
internal static class LunarSqlite
{
    private static readonly Regex VersionPattern =
        new(@"^\d+\.\d+[0-9A-Za-z._-]{0,45}$", RegexOptions.Compiled);
    private static readonly object Gate = new();
    private static bool initialized;
    private static SqliteApi? api;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int OpenV2Fn([MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr db,
        int flags, IntPtr vfs);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int BusyTimeoutFn(IntPtr db, int milliseconds);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PrepareV2Fn(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int nByte,
        out IntPtr statement, IntPtr tail);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StepFn(IntPtr statement);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ColumnText16Fn(IntPtr statement, int index);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FinalizeFn(IntPtr statement);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CloseFn(IntPtr db);

    private sealed class SqliteApi
    {
        public OpenV2Fn OpenDb = null!;
        public BusyTimeoutFn Busy = null!;
        public PrepareV2Fn Prepare = null!;
        public StepFn StepStatement = null!;
        public ColumnText16Fn ColumnText = null!;
        public FinalizeFn FinalizeStatement = null!;
        public CloseFn CloseDb = null!;
    }

    private static SqliteApi? EnsureApi()
    {
        lock (Gate)
        {
            if (initialized) return api;
            initialized = true;
            IEnumerable<string> libraries = OperatingSystem.IsWindows()
                ? new[] { "winsqlite3.dll", "sqlite3.dll" }
                : OperatingSystem.IsMacOS()
                    ? new[] { "libsqlite3.dylib", "/usr/lib/libsqlite3.dylib" }
                    : new[] { "libsqlite3.so.0", "libsqlite3.so", "sqlite3" };
            foreach (string library in libraries)
            {
                IntPtr handle = IntPtr.Zero;
                try
                {
                    if (!NativeLibrary.TryLoad(library, out handle)) continue;
                    if (TryExport<OpenV2Fn>(handle, "sqlite3_open_v2", out OpenV2Fn open) &&
                        TryExport<BusyTimeoutFn>(handle, "sqlite3_busy_timeout", out BusyTimeoutFn busy) &&
                        TryExport<PrepareV2Fn>(handle, "sqlite3_prepare_v2", out PrepareV2Fn prepare) &&
                        TryExport<StepFn>(handle, "sqlite3_step", out StepFn step) &&
                        TryExport<ColumnText16Fn>(handle, "sqlite3_column_text16", out ColumnText16Fn column) &&
                        TryExport<FinalizeFn>(handle, "sqlite3_finalize", out FinalizeFn finalize) &&
                        TryExport<CloseFn>(handle, "sqlite3_close", out CloseFn close))
                    {
                        api = new SqliteApi
                        {
                            OpenDb = open, Busy = busy, Prepare = prepare, StepStatement = step,
                            ColumnText = column, FinalizeStatement = finalize, CloseDb = close
                        };
                        return api;
                    }
                    NativeLibrary.Free(handle);
                }
                catch
                {
                    if (handle != IntPtr.Zero)
                    {
                        try { NativeLibrary.Free(handle); } catch { }
                    }
                }
            }
            return null;
        }
    }

    private static bool TryExport<T>(IntPtr handle, string name, out T value) where T : Delegate
    {
        value = null!;
        try
        {
            IntPtr pointer = NativeLibrary.GetExport(handle, name);
            if (pointer == IntPtr.Zero) return false;
            value = Marshal.GetDelegateForFunctionPointer<T>(pointer);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static List<LunarProfile> ReadProfiles(string? dbPath = null, DesktopContext? context = null)
    {
        string T(string zh, string en, string tw) => context?.T(zh, en, tw) ?? en;
        IOException Failure(int code) => new((code & 0xff) switch
        {
            5 or 6 => T("Lunar 版本库正忙，请稍后重试。", "Lunar profiles are busy. Try again later.", "Lunar 版本庫忙碌中，請稍後重試。"),
            3 or 8 or 10 or 14 or 23 => T("无法读取 Lunar 版本库，请检查访问权限。", "Cannot read Lunar profiles. Check access permissions.", "無法讀取 Lunar 版本庫，請檢查存取權限。"),
            1 => T("Lunar 版本库缺少所需的表或字段。", "The Lunar profile database is missing required fields.", "Lunar 版本庫缺少必要的資料表或欄位。"),
            _ => T("读取 Lunar 版本库失败。", "Could not read Lunar profiles.", "讀取 Lunar 版本庫失敗。") + $" (SQLite {code})"
        });
        if (dbPath is null)
        {
            try
            {
                dbPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".lunarclient", "db", "profiles.db");
            }
            catch
            {
                return new List<LunarProfile>();
            }
        }
        if (!File.Exists(dbPath)) return new List<LunarProfile>();
        SqliteApi? native = EnsureApi();
        if (native is null)
            throw new IOException(T("找不到 SQLite 运行库。","SQLite is unavailable.","找不到 SQLite 執行階段。"));
        var result = new List<LunarProfile>();
        IntPtr db = IntPtr.Zero;
        IntPtr statement = IntPtr.Zero;
        try
        {
            int opened = native.OpenDb(dbPath, out db, 1, IntPtr.Zero);
            if (opened != 0) throw Failure(opened);
            native.Busy(db, 1500);
            const string query =
                "SELECT id, name, game_version, lunar_module, mods_directory FROM profiles WHERE type = 'lunar' AND temporary_of IS NULL ORDER BY last_played_at DESC, name COLLATE NOCASE LIMIT 300";
            int prepared = native.Prepare(db, query, -1, out statement, IntPtr.Zero);
            if (prepared != 0) throw Failure(prepared);
            int status = native.StepStatement(statement);
            while (status == 100)
            {
                string idText = Column(native, statement, 0);
                string version = Column(native, statement, 2);
                if (Guid.TryParseExact(idText, "D", out Guid id) && VersionPattern.IsMatch(version))
                {
                    result.Add(new LunarProfile(id, Column(native, statement, 1), version,
                        Column(native, statement, 3), Column(native, statement, 4)));
                }
                status = native.StepStatement(statement);
            }
            if (status != 101) throw Failure(status);
        }
        finally
        {
            if (statement != IntPtr.Zero)
            {
                try { native.FinalizeStatement(statement); } catch { }
            }
            if (db != IntPtr.Zero)
            {
                try { native.CloseDb(db); } catch { }
            }
        }
        return result;
    }

    private static string Column(SqliteApi native, IntPtr statement, int index)
    {
        IntPtr pointer = native.ColumnText(statement, index);
        return pointer == IntPtr.Zero ? "" : Marshal.PtrToStringUni(pointer) ?? "";
    }
}
