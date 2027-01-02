#!/bin/sh
# Generated for the .NET 10 framework-dependent packages only. No managed code
# can run before this check. Keep the apphost in charge of starting Avalonia.
rid='@RID@'
arch=${rid#*-}
source_path=$0
while [ -L "$source_path" ]; do
    link=$(readlink "$source_path") || exit 1
    case "$link" in /*) source_path=$link ;; *) source_path=$(dirname "$source_path")/$link ;; esac
done
here=$(CDPATH= cd -P "$(dirname "$source_path")" && pwd -P) || exit 1
case "$here" in */Contents/Resources) here=${here%/Resources}/MacOS ;; esac

os=$(uname -s)
machine=$(uname -m)
case "$machine" in
    x86_64|amd64) cpu=x64 ;;
    arm64|aarch64) cpu=arm64 ;;
    *) cpu=$machine ;;
esac
case "$os" in
    Darwin)
        system=macOS
        platform=osx
        version=$(sw_vers -productVersion 2>/dev/null)
        suffix=dylib
        # Finder can launch the Intel package on Apple Silicon under Rosetta.
        if [ "$(sysctl -n hw.optional.arm64 2>/dev/null)" = 1 ]; then cpu=arm64; fi
        ;;
    Linux)
        system=Linux
        platform=linux
        version=$(sed -n 's/^PRETTY_NAME=//p' /etc/os-release 2>/dev/null | tr -d '"')
        suffix=so
        ;;
    *) printf 'JimmCL (%s) cannot run on %s %s.\n' "$rid" "$os" "$cpu" >&2; exit 1 ;;
esac

# Check the actual runtime, not the SDK version or just the presence of dotnet.
# On an Arm Mac an Intel runtime and an Arm runtime can coexist.
has_runtime() {
    [ -n "$1" ] && [ -d "$1/host/fxr" ] || return 1
    for fxr in "$1"/host/fxr/*/libhostfxr."$suffix"; do
        [ -r "$fxr" ] && break
    done
    [ -r "$fxr" ] || return 1
    for dir in "$1"/shared/Microsoft.NETCore.App/10.0.*; do
        case "${dir##*/}" in *-*) continue ;; esac
        lib="$dir/libcoreclr.$suffix"
        [ -r "$lib" ] && [ -r "$dir/libhostpolicy.$suffix" ] || continue
        if [ "$platform" = linux ]; then
            id=$(od -An -tu2 -j18 -N2 "$lib" 2>/dev/null | tr -d ' ')
        else
            id=$(od -An -tu4 -j4 -N4 "$lib" 2>/dev/null | tr -d ' ')
        fi
        case "$rid-$id" in
            linux-x64-62|linux-arm64-183|osx-x64-16777223|osx-arm64-16777228) return 0 ;;
        esac
    done
    return 1
}

issue=missing
case "$rid:$platform-$cpu" in
    linux-x64:linux-x64|linux-arm64:linux-arm64|osx-arm64:osx-arm64|osx-x64:osx-x64|osx-x64:osx-arm64) ;;
    *) issue=wrong ;;
esac
if [ "$platform" = linux ] && [ -e /etc/alpine-release ]; then issue=libc; fi
if [ "$issue" = missing ]; then
    if [ "$arch" = x64 ]; then specific=${DOTNET_ROOT_X64:-}; else specific=${DOTNET_ROOT_ARM64:-}; fi
    registered=$(head -n 1 "/etc/dotnet/install_location_$arch" 2>/dev/null)
    shared=$(head -n 1 /etc/dotnet/install_location 2>/dev/null)
    intel=
    if [ "$rid" = osx-x64 ]; then intel=/usr/local/share/dotnet/x64; fi
    user_root=
    if [ -n "${HOME:-}" ]; then user_root=$HOME/.dotnet; fi
    for root in "$specific" "${DOTNET_ROOT:-}" "$registered" "$shared" "$intel" \
        /usr/local/share/dotnet /usr/share/dotnet /usr/lib/dotnet /usr/lib64/dotnet "$user_root"; do
        if has_runtime "$root"; then
            if [ "$arch" = x64 ]; then export DOTNET_ROOT_X64="$root"; else export DOTNET_ROOT_ARM64="$root"; fi
            exec "$here/JimmCL.native" "$@"
        fi
    done
fi

lang=${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}
if [ "$os" = Darwin ]; then
    lang=$(defaults read -g AppleLocale 2>/dev/null || printf '%s' "$lang")
fi
case "$lang" in
    zh*TW*|zh*HK*|zh*MO*|zh*Hant*) locale=tw ;;
    zh*) locale=cn ;;
    *) locale=en ;;
esac
say() { case "$locale" in cn) printf '%s' "$1" ;; tw) printf '%s' "$2" ;; *) printf '%s' "$3" ;; esac; }
cancel=$(say '取消' '取消' 'Cancel')
accept=$(say '下载 .NET 10' '下載 .NET 10' 'Download .NET 10')
url=
case "$issue" in
    wrong)
        text=$(say "当前是 $rid 版，请改用 $platform-$cpu 版 JimmCL。" "目前是 $rid 版，請改用 $platform-$cpu 版 JimmCL。" "This is the $rid build. Use JimmCL for $platform-$cpu instead.")
        ;;
    libc)
        text=$(say '此版本需要使用 glibc 的 Linux 系统。仅安装 .NET 无法在 Alpine 上运行。' '此版本需要使用 glibc 的 Linux 系統。只安裝 .NET 無法在 Alpine 上執行。' 'This build requires glibc Linux. Installing .NET alone will not work on Alpine.')
        ;;
    missing)
        text=$(say '找不到兼容的运行时' '找不到相容的執行階段' 'Compatible runtime not found')" · .NET 10 Runtime ($system $arch)"
        if [ "$platform" = osx ]; then
            file=pkg
            tip=$(say '请运行微软的安装包，完成后重新打开 JimmCL。' '請執行微軟的安裝程式，完成後重新開啟 JimmCL。' 'Run the Microsoft installer, then reopen JimmCL.')
        else
            file=tar.gz
            tip=$(say '请将微软的压缩包解压到主目录下的 .dotnet 文件夹，再打开 JimmCL。也可以用系统包管理器安装 dotnet-runtime-10.0。' '請將微軟的壓縮檔解壓縮至家目錄下的 .dotnet 資料夾，再開啟 JimmCL。也可以使用系統套件管理員安裝 dotnet-runtime-10.0。' 'Extract the Microsoft archive into ~/.dotnet, then reopen JimmCL. You can also install dotnet-runtime-10.0 with your package manager.')
        fi
        url="https://aka.ms/dotnet/10.0/dotnet-runtime-$rid.$file"
        text="$text

$tip"
        ;;
esac
message="$system $version · $cpu

$text"
printf '%s\n' "$message" >&2
if [ -n "$url" ]; then printf '%s\n' "$url" >&2; fi
[ "${DOTNET_DISABLE_GUI_ERRORS:-}" != 1 ] || exit 1

# Only open a fixed Microsoft link after explicit confirmation. Never execute a download.
if [ "$platform" = osx ]; then
    if [ -z "$url" ]; then
        osascript -e 'on run a' -e 'display alert "JimmCL" message (item 1 of a)' -e 'end run' "$message"
    elif osascript -e 'on run a' -e 'display dialog (item 1 of a) with title "JimmCL" buttons {item 2 of a, item 3 of a} default button 2 cancel button 1 with icon caution' -e 'end run' "$message" "$cancel" "$accept" >/dev/null; then
        open "$url" || osascript -e 'on run a' -e 'display alert "JimmCL" message (item 1 of a)' -e 'end run' "$url"
    fi
elif [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
    if command -v zenity >/dev/null 2>&1; then
        if [ -z "$url" ]; then zenity --error --no-markup --title=JimmCL --text="$message"; exit 1; fi
        zenity --question --no-markup --title=JimmCL --text="$message" --ok-label="$accept" --cancel-label="$cancel" || exit 1
    elif command -v kdialog >/dev/null 2>&1; then
        if [ -z "$url" ]; then kdialog --title JimmCL --error "$message"; exit 1; fi
        kdialog --title JimmCL --yes-label "$accept" --no-label "$cancel" --yesno "$message" || exit 1
    elif command -v xmessage >/dev/null 2>&1; then
        if [ -z "$url" ]; then xmessage -title JimmCL -center "$message"; exit 1; fi
        xmessage -title JimmCL -center -buttons "$accept:0,$cancel:1" "$message" || exit 1
    else
        if command -v notify-send >/dev/null 2>&1; then notify-send JimmCL "$message
$url"; fi
        exit 1
    fi
    xdg-open "$url" || gio open "$url" || notify-send JimmCL "$url"
fi
exit 1
