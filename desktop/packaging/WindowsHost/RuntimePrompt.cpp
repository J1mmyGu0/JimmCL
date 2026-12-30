// Native Windows entry point for the framework-dependent, single-file build.
// There is no managed code available when the shared framework is missing.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#define UNICODE
#define NETHOST_USE_AS_STATIC
#include <windows.h>
#include <commctrl.h>
#include <shellapi.h>
#include <nethost.h>
#include <hostfxr.h>
#include <filesystem>
#include <string>

namespace {
// .NET SDK apphost ABI. CreateAppHost fills the UTF-8 name and the SDK
// single-file bundler sets the offset immediately before the bundle marker.
// Keep the placeholders live even in optimized builds.
volatile char entryName[1025] =
    "c3ab8ff13720e8ad9047dd39466b3c8974e592c2fa383d4a3960714caef0c4f2";
volatile struct BundleMarker {
    int64_t offset;
    unsigned char signature[32];
} bundle = { 0, {
    0x8b,0x12,0x02,0xb9,0x6a,0x61,0x20,0x38,0x72,0x7b,0x93,0x02,0x14,0xd7,0xa0,0x32,
    0x13,0xf5,0xb9,0xe6,0xef,0xae,0x33,0x18,0xee,0x3b,0x2d,0xce,0x24,0xb3,0x6a,0xae
} };

#if defined(_M_ARM64)
constexpr auto arch = L"Arm64";
constexpr auto download = L"https://aka.ms/dotnet/10.0/dotnet-runtime-win-arm64.exe";
#elif defined(_M_X64)
constexpr auto arch = L"x64";
constexpr auto download = L"https://aka.ms/dotnet/10.0/dotnet-runtime-win-x64.exe";
#else
#error Unsupported Windows architecture
#endif

bool allowDialog()
{
    wchar_t value[2]{};
    return GetEnvironmentVariableW(L"DOTNET_DISABLE_GUI_ERRORS", value, 2) != 1 || value[0] != L'1';
}

// Report the operating system separately from the runtime this executable
// requires. An x64 build under Windows on Arm still needs an x64 runtime.
std::wstring systemLabel()
{
    std::wstring result = L"Windows";
    using ReadVersion = LONG (WINAPI *)(OSVERSIONINFOW*);
    const auto read = reinterpret_cast<ReadVersion>(
        GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion"));
    OSVERSIONINFOW info{};
    info.dwOSVersionInfoSize = sizeof(info);
    if (read && read(&info) == 0)
    {
        if (info.dwMajorVersion == 10 && info.dwBuildNumber >= 22000) result += L" 11";
        else result += L" " + std::to_wstring(info.dwMajorVersion);
        result += L" (" + std::to_wstring(info.dwBuildNumber) + L")";
    }
    using Architecture = BOOL (WINAPI *)(HANDLE, USHORT*, USHORT*);
    const auto query = reinterpret_cast<Architecture>(
        GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "IsWow64Process2"));
    USHORT process = 0, native = 0;
    if (query && query(GetCurrentProcess(), &process, &native))
    {
        if (native == IMAGE_FILE_MACHINE_ARM64) result += L" · Arm64";
        if (native == IMAGE_FILE_MACHINE_AMD64) result += L" · x64";
    }
    return result;
}

void showDownload()
{
    const LANGID lang = GetUserDefaultUILanguage();
    const bool chinese = PRIMARYLANGID(lang) == LANG_CHINESE;
    const bool traditional = chinese && (SUBLANGID(lang) == SUBLANG_CHINESE_TRADITIONAL ||
        SUBLANGID(lang) == SUBLANG_CHINESE_HONGKONG || SUBLANGID(lang) == SUBLANG_CHINESE_MACAU);
    const wchar_t* title = !chinese ? L"JimmCL needs a compatible .NET runtime" :
        traditional ? L"找不到可用的 .NET 10 執行階段" : L"找不到可用的 .NET 10 运行时";
    const std::wstring component = std::wstring(L".NET 10 Runtime (Windows ") + arch + L")";
    const std::wstring text = systemLabel() + L"\n" + component + L"\n\n" + (!chinese ?
        L"Download the installer from Microsoft, run it, then reopen JimmCL. You don't need the SDK." :
        traditional ? L"請從微軟下載並執行安裝程式，安裝或修復後重新開啟 JimmCL。無需安裝 SDK。" :
                      L"请从微软下载并运行安装程序，安装或修复后重新打开 JimmCL。无需安装 SDK。");
    const TASKDIALOG_BUTTON buttons[] = {
        { IDYES, !chinese ? L"Download .NET 10" : traditional ? L"下載 .NET 10" : L"下载 .NET 10" },
        { IDCANCEL, chinese ? L"取消" : L"Cancel" }
    };
    TASKDIALOGCONFIG dialog{};
    dialog.cbSize = sizeof(dialog);
    dialog.dwFlags = TDF_ALLOW_DIALOG_CANCELLATION;
    dialog.pszWindowTitle = L"JimmCL";
    dialog.pszMainIcon = TD_WARNING_ICON;
    dialog.pszMainInstruction = title;
    dialog.pszContent = text.c_str();
    dialog.cButtons = ARRAYSIZE(buttons);
    dialog.pButtons = buttons;
    dialog.nDefaultButton = IDYES;
    int action = IDCANCEL;
    if (FAILED(TaskDialogIndirect(&dialog, &action, nullptr, nullptr)))
    {
        const std::wstring question = std::wstring(title) + L"\n\n" + text + L"\n\n" + buttons[0].pszButtonText + L"?";
        action = MessageBoxW(nullptr, question.c_str(), L"JimmCL", MB_ICONWARNING | MB_YESNO);
    }
    if (action != IDYES) return;
    // Open only the fixed Microsoft HTTPS link. Never run the installer here.
    if (reinterpret_cast<INT_PTR>(ShellExecuteW(nullptr, L"open", download, nullptr, nullptr, SW_SHOWNORMAL)) <= 32)
    {
        const auto hint = !chinese ? L"Open this address in your browser" :
            traditional ? L"請在瀏覽器中開啟以下網址" : L"请在浏览器中打开以下网址";
        MessageBoxW(nullptr, (std::wstring(hint) + L"\n\n" + download).c_str(), L"JimmCL", MB_ICONINFORMATION);
    }
}

int run(int argc, const wchar_t** argv)
{
    // Let Microsoft's resolver handle per-architecture DOTNET_ROOT overrides,
    // registered installations and framework selection. No registry version guesses.
    wchar_t fxr[32768];
    size_t length = ARRAYSIZE(fxr);
    const int status = get_hostfxr_path(fxr, &length, nullptr);
    if (status != 0) return status;
    HMODULE module = LoadLibraryExW(fxr, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!module) return 0x80008082;
    auto start = reinterpret_cast<hostfxr_main_bundle_startupinfo_fn>(
        GetProcAddress(module, "hostfxr_main_bundle_startupinfo"));
    if (!start) return 0x80008084;

    // nethost returns <root>/host/fxr/<version>/hostfxr.dll.
    std::filesystem::path root(fxr);
    for (int i = 0; i < 4; ++i) root = root.parent_path();
    wchar_t exe[32768], managed[1025];
    const DWORD count = GetModuleFileNameW(nullptr, exe, ARRAYSIZE(exe));
    if (!count || count >= ARRAYSIZE(exe)) return 0x80008085;
    if (bundle.offset <= 0 || !MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS,
        const_cast<const char*>(entryName), -1, managed, ARRAYSIZE(managed))) return 0x80008095;
    const auto app = std::filesystem::path(exe).parent_path() / managed;
    return start(argc, argv, exe, root.c_str(), app.c_str(), bundle.offset);
}
} // namespace

int wmain(int argc, const wchar_t** argv)
{
    const int status = run(argc, argv);
    if (!allowDialog()) return status;
    // Preserve hostfxr status codes. Only diagnose missing/invalid host or
    // framework components here. Managed errors have their own dialog.
    const auto code = static_cast<unsigned>(status);
    if ((code >= 0x80008082 && code <= 0x80008084) || code == 0x80008087 ||
        code == 0x80008088 || code == 0x80008096)
        showDownload();
    else if (code >= 0x80008081 && code <= 0x800080ff)
    {
        wchar_t message[128];
        swprintf_s(message, PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_CHINESE ?
            L"JimmCL 启动失败 (0x%08X)" : L"JimmCL could not start (0x%08X)", code);
        MessageBoxW(nullptr, message, L"JimmCL", MB_ICONERROR);
    }
    return status;
}
