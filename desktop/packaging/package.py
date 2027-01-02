"""Produce local desktop archives with Python 3.10+ and the .NET 10 SDK.

    python desktop/packaging/package.py
    python desktop/packaging/package.py --rid osx-arm64 --rid linux-x64
    python desktop/packaging/package.py --rid osx-arm64 --framework-dependent
    python desktop/packaging/package.py --windows-single
    python desktop/packaging/package.py --rid all --output ../JimmCL-packages

Windows and Linux have the launcher in the ZIP root. macOS has JimmCL.app.
For a localized --windows-single runtime prompt, build on Windows with
Visual Studio C++ tools for the target architecture and the Windows SDK.
Other builders use the .NET SDK's standard runtime download prompt.
A provisioned Windows builder requires both curseforge.dpapi and builder.dpapi
in its current-user JimmCL.Build distribution profile. Other builders can
still build without keys or pipe one distributable CurseForge key for all RIDs.
Packaged keys are extractable. Never use personal tokens or runtime credentials.
This command never publishes a release.
"""
from __future__ import annotations

import argparse
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import platform
import plistlib
import re
import shutil
import stat
import struct
import subprocess
import sys
import tempfile
import zlib
from urllib.request import urlopen
from xml.etree import ElementTree
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED


HERE = Path(__file__).resolve().parent
PROJECT = HERE.parent / "JimmCL.Desktop.csproj"
LOGO = HERE.parent.parent / "assets" / "jimmcl-logo.png"
RIDS = [f"{system}-{arch}" for system in ("win", "osx", "linux") for arch in ("x64", "arm64")]


@dataclass(frozen=True, repr=False)
class CatalogResources:
    curseforge: bytes
    builder: bytes | None


# Keep the single compressed CurseForge input accepted by older packaging callers.
CatalogInput = CatalogResources | bytes | None


def distribution_profile() -> Path | None:
    """Use only a dedicated build profile. Never read the launcher's account vault."""
    if os.name != "nt" or not os.environ.get("LOCALAPPDATA"):
        return None
    profile = Path(os.environ["LOCALAPPDATA"]) / "JimmCL.Build"
    try:
        profile.stat()
    except FileNotFoundError:
        return None
    if not (profile / "builder.dpapi").is_file():
        raise ValueError("Missing builder.dpapi in the provisioned JimmCL.Build distribution profile")
    return profile


def profile_key(profile: Path, provider: str) -> bytes:
    import ctypes
    from ctypes import wintypes

    class Blob(ctypes.Structure):
        _fields_ = [("size", wintypes.DWORD), ("data", ctypes.c_void_p)]

    try:
        sealed = (profile / f"{provider.lower()}.dpapi").read_bytes()
    except OSError:
        raise ValueError(f"Cannot read the local {provider} distribution profile") from None
    source = ctypes.create_string_buffer(sealed)
    encrypted = Blob(len(sealed), ctypes.addressof(source))
    plain = Blob()
    if not ctypes.windll.crypt32.CryptUnprotectData(
            ctypes.byref(encrypted), None, None, None, None, 1, ctypes.byref(plain)):
        raise ValueError(f"Cannot open the local {provider} distribution profile")
    try:
        return ctypes.string_at(plain.data, plain.size)
    finally:
        ctypes.memset(plain.data, 0, plain.size)
        ctypes.windll.kernel32.LocalFree(ctypes.c_void_p(plain.data))


def compressed_key(key: bytes, provider: str) -> bytes:
    if not re.fullmatch(rb"[!-~]{1,1024}", key):
        raise ValueError(f"Invalid {provider} distribution key input")
    return zlib.compress(key, level=9)


def catalog_resource(use_stdin: bool) -> CatalogResources | None:
    profile = distribution_profile()
    if use_stdin:
        if sys.stdin.isatty():
            raise ValueError("Provide the distribution key through a pipe")
        key = sys.stdin.buffer.read(1027).rstrip(b"\r\n")
    elif profile is not None:
        key = profile_key(profile, "CurseForge")
    else:
        return None
    curseforge = compressed_key(key, "CurseForge")
    builder = compressed_key(profile_key(profile, "Builder"), "Builder") if profile is not None else None
    return CatalogResources(curseforge, builder)


def catalog_entries(resource: CatalogInput):
    if isinstance(resource, bytes):
        resource = CatalogResources(resource, None)
    yield "CurseForge", "JimmCLCatalogResource", "catalog.zlib", resource.curseforge if resource else None
    yield "Builder", "JimmCLBuilderResource", "builder.zlib", resource.builder if resource else None


def catalog_flags(temp: Path, resource: CatalogInput) -> list[str]:
    flags = []
    for _, prop, filename, data in catalog_entries(resource):
        if data is not None:
            # Only the paths, never the keys, reach MSBuild's command line.
            path = temp / filename
            path.write_bytes(data)
            flags.append(f"-p:{prop}={path}")
    return flags


def verify_catalog(target: Path, resource: CatalogInput) -> None:
    assembly = (target / "JimmCL.dll").read_bytes()
    forbidden = set()
    plaintext = []
    for provider, _, filename, data in catalog_entries(resource):
        name = f"JimmCL.{provider}.zlib"
        forbidden.update((filename, name.lower()))
        present = name.encode("ascii") in assembly
        if present != (data is not None) or (
                data is not None and struct.pack("<I", len(data)) + data not in assembly):
            raise ValueError(f"Unexpected {provider} resource in desktop publish output")
        if data is not None:
            key = zlib.decompress(data)
            # Short synthetic inputs can occur naturally in runtime assemblies.
            if len(key) >= 8:
                plaintext.extend((key, key.decode("ascii").encode("utf-16le")))
    # Scan in bounded chunks, including a match spanning a chunk boundary.
    overlap = max(map(len, plaintext), default=1) - 1
    for path in target.rglob("*"):
        if path.is_symlink() or path.name.lower() in forbidden or path.suffix.lower() == ".dpapi":
            raise ValueError("Unexpected distribution file or link in desktop publish output")
        if plaintext and path.is_file():
            with path.open("rb") as stream:
                previous = b""
                while chunk := stream.read(1024 * 1024):
                    block = previous + chunk
                    if any(value in block for value in plaintext):
                        raise ValueError("Uncompressed distribution key in desktop publish output")
                    previous = block[-overlap:]


def include_pcl_help(output: Path) -> None:
    """Reuse the pinned help archive from bootstrap.ps1 without running the Windows build."""
    archive = output / "Resources" / "Help.zip"
    checksum = "88de9c0d7a981a3885b404bbdd6592c516b13219d81f2c5d77d72cb83b42dd9d"
    if not archive.exists():
        url = ("https://raw.githubusercontent.com/Meloong-Git/PCL/"
               "827f9a387edb6b54df53ed1edc0c1e07504c7b93/Plain%20Craft%20Launcher%202/Resources/Help.zip")
        with urlopen(url, timeout=45) as src:
            contents = src.read(8 * 1024 * 1024)
        archive.parent.mkdir(parents=True, exist_ok=True)
        archive.write_bytes(contents)
    if hashlib.sha256(archive.read_bytes()).hexdigest() != checksum:
        raise ValueError("Unexpected PCL Help.zip")


def host_rid() -> str:
    os_name = {"Darwin": "osx", "Linux": "linux", "Windows": "win"}.get(platform.system())
    arch = {"x86_64": "x64", "amd64": "x64", "aarch64": "arm64", "arm64": "arm64"}.get(platform.machine().lower())
    if not os_name or not arch:
        raise SystemExit("Unknown target platform. Specify --rid explicitly.")
    return f"{os_name}-{arch}"


def mac_bundle(app: Path, version: str) -> None:
    # The repository's existing 256-pixel PNG is an ICNS ic08 payload.
    image = LOGO.read_bytes()
    if image[:8] != b"\x89PNG\r\n\x1a\n" or struct.unpack(">II", image[16:24]) != (256, 256):
        raise ValueError("JimmCL needs a 256×256 PNG icon")
    resources = app / "Contents" / "Resources"
    resources.mkdir(exist_ok=True)
    icon = struct.pack(">4sI4sI", b"icns", len(image) + 16, b"ic08", len(image) + 8) + image
    (resources / "JimmCL.icns").write_bytes(icon)
    info = {
        "CFBundleDevelopmentRegion": "en",
        "CFBundleDisplayName": "Jimm Craft Launcher",
        "CFBundleName": "Jimm Craft Launcher",
        "CFBundleExecutable": "JimmCL",
        "CFBundleIconFile": "JimmCL.icns",
        "CFBundleIdentifier": "io.github.j1mmygu0.jimmcl.desktop",
        "CFBundleInfoDictionaryVersion": "6.0",
        "CFBundleLocalizations": ["en", "zh-Hans", "zh-Hant"],
        "CFBundlePackageType": "APPL",
        "CFBundleShortVersionString": version,
        "CFBundleVersion": version,
        # Both native apphosts and AvaloniaNative target macOS 12.0.
        "LSMinimumSystemVersion": "12.0",
        "LSApplicationCategoryType": "public.app-category.games",
        "NSHighResolutionCapable": True,
        "NSHumanReadableCopyright": "JimmCL by 叶满径, derived from PCL by 龙腾猫跃",
    }
    (app / "Contents" / "Info.plist").write_bytes(plistlib.dumps(info))


def select_mac_arch(target: Path, rid: str) -> None:
    """Keep the matching signed slice from universal NuGet dependencies."""
    arch = {"osx-arm64": 0x0100000C, "osx-x64": 0x01000007}[rid]
    for path in (target / "JimmCL", *target.glob("*.dylib")):
        data = path.read_bytes()
        magic, count = struct.unpack_from(">II", data)
        if magic in (0xCAFEBABE, 0xCAFEBABF):
            fmt = ">IIIII" if magic == 0xCAFEBABE else ">IIQQII"
            if count > 32:
                raise ValueError(f"Invalid Mach-O table: {path.name}")
            entries = struct.iter_unpack(fmt, data[8:8 + count * struct.calcsize(fmt)])
            matches = [entry for entry in entries if entry[0] == arch]
            if len(matches) != 1:
                raise ValueError(f"Expected one {rid} slice in {path.name}")
            offset, size = matches[0][2:4]
            if offset + size > len(data):
                raise ValueError(f"Incomplete Mach-O slice: {path.name}")
            data = data[offset:offset + size]
        if struct.unpack_from("<II", data) != (0xFEEDFACF, arch):
            raise ValueError(f"Expected {rid} executable: {path.name}")
        if path.stat().st_size != len(data):
            # Replace the file, never modify a link to a shared package in place.
            path.unlink()
            path.write_bytes(data)
            if os.name != "nt":
                path.chmod(0o755)


def linux_desktop(root: Path) -> None:
    shutil.copyfile(LOGO, root / "JimmCL.png")
    for name in ("JimmCL.desktop", "install-desktop.sh"):
        source = HERE / name
        (root / name).write_text(source.read_text(encoding="utf-8"), encoding="utf-8", newline="\n")


def unix_runtime_prompt(target: Path, rid: str, signing: bool) -> None:
    """Keep the SDK host alongside a runtime-independent entry point."""
    host = target / "JimmCL"
    native = host.rename(target / "JimmCL.native")
    script = (HERE / "unix-runtime.sh").read_text(encoding="utf-8").replace("@RID@", rid)
    if signing:
        # Use a native main executable so the bundle signature survives ZIP.
        # A script as the main executable would require extended attributes.
        resource = target.parent / "Resources" / "unix-runtime.sh"
        resource.write_text(script, encoding="utf-8", newline="\n")
        arch = {"osx-x64": "x86_64", "osx-arm64": "arm64"}[rid]
        subprocess.run(["xcrun", "clang", "-arch", arch, "-mmacosx-version-min=12.0",
                        "-Os", str(HERE / "mac-runtime.c"), "-o", str(host)], check=True)
        subprocess.run(["codesign", "--force", "--sign", "-", str(native)], check=True)
    else:
        host.write_text(script, encoding="utf-8", newline="\n")
    if os.name != "nt":
        host.chmod(0o755)


def executable_file(file: Path) -> bool:
    return bool(file.name in {"JimmCL", "JimmCL.native", "createdump", "install-desktop.sh"}
                or file.suffix in {".dylib", ".so"}
                or (os.name != "nt" and file.stat().st_mode & 0o111))


def portable_manifest(tree: Path, target: Path, host: Path, rid: str, signing: bool) -> None:
    """Inventory only the clean publish tree, before any user has run the application."""
    manifest = target / "JimmCL.portable.json"
    entries = []
    for file in sorted(tree.rglob("*")):
        if file.is_symlink():
            raise ValueError(f"Unsupported link in published files: {file.name}")
        if not file.is_file():
            continue
        name = file.relative_to(tree).as_posix()
        if file == manifest or file.name.lower().startswith("vault-") or file.name.lower() in {
            "desktop.json", "setup.ini", "accounts.json", "launcher_accounts.json"
        } or file.suffix.lower() in {".log", ".bin", ".tmp", ".part", ".pdb"}:
            raise ValueError(f"Unexpected file in clean publish tree: {name}")
        # Outer-bundle signing changes the Mach-O apphost and adds CodeResources.
        # Signing the manifest itself makes post-sign hashes circular.
        digest = None
        if not (file == host and signing):
            hasher = hashlib.sha256()
            with file.open("rb") as stream:
                for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                    hasher.update(chunk)
            digest = hasher.hexdigest()
        entries.append({"path": name, "executable": executable_file(file), "sha256": digest})
    if signing:
        entries.append({"path": "JimmCL.app/Contents/_CodeSignature/CodeResources", "executable": False})
    inventory = {"format": 1, "rid": rid, "signed": signing, "files": entries}
    manifest.write_text(json.dumps(inventory, ensure_ascii=False, indent=2), encoding="utf-8", newline="\n")


def zip_tree(source: Path, archive: Path) -> None:
    # Explicit Unix attributes preserve executable files even when publishing on Windows.
    with ZipFile(archive, "w", compression=ZIP_DEFLATED, compresslevel=6) as out:
        for file in sorted(source.rglob("*")):
            if file.is_symlink():
                raise ValueError(f"Unexpected link in publish directory: {file.name}")
            if not file.is_file():
                continue
            info = ZipInfo.from_file(file, file.relative_to(source).as_posix())
            info.create_system = 3
            info.external_attr = (stat.S_IFREG | (0o755 if executable_file(file) else 0o644)) << 16
            info.compress_type = ZIP_DEFLATED
            with file.open("rb") as src, out.open(info, "w") as dest:
                shutil.copyfileobj(src, dest, 1024 * 1024)


def package(rid: str, output: Path, version: str, label: str, framework_dependent: bool = False,
            catalog: CatalogInput = None) -> None:
    suffix = "-lite" if framework_dependent else ""
    name = f"JimmCL-v{label}-{rid}{suffix}.zip"
    with tempfile.TemporaryDirectory(prefix="jimmcl-", dir=output) as work:
        temp = Path(work)
        tree = temp / "bundle"
        target = tree / "JimmCL.app" / "Contents" / "MacOS" if rid.startswith("osx-") else tree
        subprocess.run([
            "dotnet", "publish", str(PROJECT), "-c", "Release", "-r", rid,
            "--self-contained", str(not framework_dependent).lower(), "--artifacts-path", str(temp / "obj"),
            "--output", str(target), "-p:UseAppHost=true", "-p:PublishTrimmed=false",
            "-p:DebugType=None", "-p:DebugSymbols=false", "-p:PublishSingleFile=false",
            *catalog_flags(temp, catalog)
        ], cwd=PROJECT.parent, check=True)
        verify_catalog(target, catalog)
        # Skia and HarfBuzz ship native symbols as runtime assets even with DebugSymbols=false.
        for symbol in ("libHarfBuzzSharp.pdb", "libSkiaSharp.pdb"):
            (target / symbol).unlink(missing_ok=True)
        include_pcl_help(target)
        host = target / ("JimmCL.exe" if rid.startswith("win-") else "JimmCL")
        if not host.is_file():
            raise FileNotFoundError(host)
        runtime = json.loads((target / "JimmCL.runtimeconfig.json").read_bytes())["runtimeOptions"]
        if framework_dependent != ("framework" in runtime):
            raise ValueError("Unexpected .NET runtime mode")
        if os.name != "nt":
            host.chmod(0o755)
        if rid.startswith("osx-"):
            select_mac_arch(target, rid)
            if not framework_dependent:
                for lib in ("libhostfxr.dylib", "libhostpolicy.dylib", "libcoreclr.dylib", "System.Private.CoreLib.dll"):
                    if not (target / lib).is_file():
                        raise FileNotFoundError(lib)
            mac_bundle(tree / "JimmCL.app", version)
        elif rid.startswith("linux-"):
            linux_desktop(tree)
        signing = rid.startswith("osx-") and platform.system() == "Darwin"
        if framework_dependent and rid.startswith(("osx-", "linux-")):
            if runtime["framework"] != {"name": "Microsoft.NETCore.App", "version": "10.0.0"}:
                raise ValueError("Update the Unix runtime prompt to match this framework")
            unix_runtime_prompt(target, rid, signing)
        portable_manifest(tree, target, host, rid, signing)
        if signing:
            # Ad hoc signing is for local testing. Keep the inventory inside the sealed bundle.
            subprocess.run(["codesign", "--force", "--sign", "-", str(tree / "JimmCL.app")], check=True)
        archive = temp / name
        zip_tree(tree, archive)
        digest = hashlib.sha256()
        with archive.open("rb") as stream:
            for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(chunk)
        checksum = temp / f"{name}.sha256"
        checksum.write_text(f"{digest.hexdigest()}  {name}\n", encoding="ascii", newline="\n")
        archive.replace(output / name)
        checksum.replace(output / checksum.name)
        print(output / name)


def runtime_prompt_flags(rid: str) -> list[str]:
    """Select the native Windows toolchain only on builders that have it."""
    if os.name == "nt":
        where = Path(os.environ["ProgramFiles(x86)"]) / "Microsoft Visual Studio/Installer/vswhere.exe"
        arm = rid == "win-arm64"
        component = "ARM64" if arm else "x86.x64"
        if where.is_file():
            install = subprocess.check_output([
                str(where), "-latest", "-products", "*", "-requires",
                "Microsoft.VisualStudio.Component.VC.Tools." + component,
                "-property", "installationPath", "-utf8"
            ], encoding="utf-8-sig").strip()
            vcvars = Path(install) / "VC/Auxiliary/Build/vcvarsall.bat"
            if install and vcvars.is_file():
                return [f"-p:JimmCLVcVars={vcvars}", "-p:JimmCLVcArch=" + ("x64_arm64" if arm else "x64")]
    print(f"{rid} MSVC tools unavailable. Using the standard .NET runtime download dialog.")
    return []


def windows_single(rid: str, output: Path, version: str, label: str, *,
                   catalog: CatalogInput = None, online_only: bool = False) -> None:
    """One Windows GUI executable. Requires the matching .NET 10 Runtime."""
    with tempfile.TemporaryDirectory(prefix="jimmcl-", dir=output) as work:
        temp = Path(work)
        tree, host, payload = temp / "app", temp / "host", temp / "desktop.zip"
        flags = ["-c", "Release", "-r", rid, "--self-contained", "false",
                 "--artifacts-path", str(temp / "obj"), "-p:PublishTrimmed=false",
                 "-p:DebugType=None", "-p:DebugSymbols=false"]
        desktop_flags = [f"-p:JimmCLOnlineOnly={str(online_only).lower()}"]
        if online_only:
            label = version + "r"
        desktop_flags.extend(catalog_flags(temp, catalog))
        subprocess.run(["dotnet", "publish", str(PROJECT), *flags, *desktop_flags, "--output", str(tree),
                        "-p:PublishSingleFile=false", "-p:UseAppHost=false"], check=True)
        verify_catalog(tree, catalog)
        include_pcl_help(tree)
        # The SDK's normal framework-dependent apphost cannot read compressed
        # bundle entries. Compress only private application files, never .NET.
        runtime = json.loads((tree / "JimmCL.runtimeconfig.json").read_bytes())["runtimeOptions"]
        framework = runtime.get("framework", {})
        if framework.get("name") != "Microsoft.NETCore.App" or not framework.get("version", "").startswith("10.0."):
            raise ValueError("Update the Windows runtime prompt for this framework before packaging")
        with ZipFile(payload, "w") as archive:
            for file in sorted(tree.rglob("*")):
                if file.is_symlink():
                    raise ValueError("Unexpected symbolic link")
                if not file.is_file() or file.suffix.lower() == ".pdb":
                    continue
                if file.name.lower() in {"desktop.json", "accounts.json", "setup.ini", "coreclr.dll",
                                         "hostfxr.dll", "system.private.corelib.dll"} or file.suffix.lower() in {
                        ".exe", ".tmp", ".log", ".part"}:
                    raise ValueError(f"Unexpected file in desktop publish tree: {file.name}")
                entry = ZipInfo(file.relative_to(tree).as_posix())
                data = file.read_bytes()
                entry.comment = hashlib.sha256(data).hexdigest().upper().encode("ascii")
                archive.writestr(entry, data, compress_type=ZIP_DEFLATED, compresslevel=9)
        prompt = runtime_prompt_flags(rid)
        assembly_version = ElementTree.parse(PROJECT).findtext("PropertyGroup/AssemblyVersion") or version
        subprocess.run(["dotnet", "publish", str(HERE / "WindowsHost/WindowsHost.csproj"),
                        *flags, *prompt, "--output", str(host), f"-p:Version={version}",
                        f"-p:AssemblyVersion={assembly_version}", f"-p:FileVersion={assembly_version}",
                        f"-p:InformationalVersion={label}", f"-p:DesktopPayload={payload}"], check=True)
        built = host / "JimmCL.WindowsHost.exe"
        if prompt:
            # Fail if a new SDK silently skips our apphost target or the
            # compiler produced a launcher for the wrong architecture.
            url = f"https://aka.ms/dotnet/10.0/dotnet-runtime-{rid}.exe"
            if url.encode("utf-16-le") not in built.read_bytes():
                raise ValueError(f"Missing the {rid} runtime download link in the Windows host")
        target = output / (f"JimmCL-v{label}.exe" if online_only else "JimmCL.exe")
        built.replace(target)
        print(target, target.stat().st_size, hashlib.sha256(target.read_bytes()).hexdigest())


def main() -> None:
    parser = argparse.ArgumentParser(description="Package local JimmCL desktop build(s)")
    parser.add_argument("--windows-single", action="store_true", help="Windows EXE requiring .NET 10 Runtime")
    parser.add_argument("--online-only", action="store_true",
                        help="Build the Microsoft-only edition (Windows EXE only)")
    parser.add_argument("--curseforge-key-stdin", action="store_true",
                        help="Read one redistributable key from a pipe for all requested packages (extractable)")
    parser.add_argument("--framework-dependent", action="store_true", help="Lite ZIP requiring .NET 10 Runtime")
    parser.add_argument("--rid", action="append", choices=["native", "all", *RIDS])
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.online_only and not args.windows_single:
        parser.error("--online-only requires --windows-single")
    catalog = catalog_resource(args.curseforge_key_stdin)
    default = (Path.home() / "Documents" / "JimmCL 本地构建" / "Desktop" if catalog is not None
               else PROJECT.parent / "bin" / "packages")
    output = (args.output or default).resolve()
    if catalog is not None and (output.is_relative_to(HERE.parent.parent) or
                                any((folder / ".git").exists() for folder in (output, *output.parents))):
        parser.error("Select an --output directory outside the source tree for a keyed build")
    output.mkdir(parents=True, exist_ok=True)
    project = ElementTree.parse(PROJECT)
    version = project.findtext("PropertyGroup/Version", "")
    label = project.findtext("PropertyGroup/InformationalVersion", version)
    if not re.fullmatch(r"\d+\.\d+\.\d+", version) or not re.fullmatch(r"[\w.+-]+", label):
        parser.error("Invalid desktop project version")
    if args.windows_single:
        targets = args.rid or ["win-x64"]
        if len(targets) != 1 or targets[0] not in {"win-x64", "win-arm64"}:
            parser.error("--windows-single requires a single Windows RID")
        windows_single(targets[0], output, version, label, catalog=catalog,
                       online_only=args.online_only)
        return
    requested = args.rid or ["native"]
    targets = RIDS if "all" in requested else [host_rid() if r == "native" else r for r in requested]
    for target in dict.fromkeys(targets):
        package(target, output, version, label, args.framework_dependent, catalog)


if __name__ == "__main__":
    main()
